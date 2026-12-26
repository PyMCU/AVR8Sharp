using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// XCK of a synchronous master as a free-running clock. In the clock generation logic (ATmega328P datasheet, Figure
/// 20-2) xcko, the "Clock output to XCK pin ... Used for synchronous master operation", comes from the baud rate
/// generator through UCPOL, selected by DDR_XCKn and UMSELn; nothing in that path depends on the transmitter or the
/// receiver. "The XCKn pin is only active when using synchronous mode."
/// </summary>
[TestFixture]
public class UsartSyncClock : AvrTestBase
{
	const int UCSR0A = 0xc0;
	const int UCSR0B = 0xc1;
	const int UCSR0C = 0xc2;
	const int UBRR0L = 0xc4;
	const int UBRR0H = 0xc5;
	const int UDR0 = 0xc6;
	const int RXC = 0x80;
	const int TXC = 0x40;
	const int RXEN = 0x10;
	const int TXEN = 0x08;
	const int UMSEL_SYNC = 0x40;
	const int UCSZ_8BIT = 0x06;
	const int UCPOL = 0x01;

	const int DDRD = 0x2a;
	const int PORTD = 0x2b;
	const byte RXD = 0;
	const byte TXD = 1;
	const byte XCK = 4;

	private GpioPort _portD = null!;
	private UsartPeripheral _usart = null!;
	private readonly List<(ulong Cycle, bool Level)> _xck = new ();
	private readonly List<(ulong Cycle, bool Level)> _txd = new ();
	private bool _record;

	protected override void SetupPeripherals ()
	{
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
		_xck.Clear ();
		_txd.Clear ();
		_record = true;
		_portD.AddListener ((value, previous) => {
			if (!_record) return;
			if (((value ^ previous) & (1 << XCK)) != 0) _xck.Add ((Cpu.Cycles, (value & (1 << XCK)) != 0));
			if (((value ^ previous) & (1 << TXD)) != 0) _txd.Add ((Cpu.Cycles, (value & (1 << TXD)) != 0));
		});
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	// Edges every `half` cycles from `first`, the first one rising when `rising`
	private static IEnumerable<(ulong, bool)> Clock (ulong first, int half, int count, bool rising) =>
		Enumerable.Range (0, count).Select (i => (first + (ulong)(i * half), ((i & 1) == 0) == rising));

	[TestCase (false, Description = "Synchronous master, UCPOL = 0: XCK runs at fosc / (2 (UBRR + 1)) from the moment the mode is selected, with the transmitter and the receiver off; the first edge is a rising one")]
	[TestCase (true, Description = "Synchronous master, UCPOL = 1: XCK runs at fosc / (2 (UBRR + 1)) from the moment the mode is selected, with the transmitter and the receiver off; the first edge is a falling one")]
	public void FreeRunning_FromTheModeOn (bool ucpol)
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UBRR0L, 2); // the baud rate generator ticks every 3 cycles from here
		var baud = Cpu.Cycles;
		Run (4);
		Cpu.WriteData (UCSR0C, (byte)(UMSEL_SYNC | UCSZ_8BIT | (ucpol ? UCPOL : 0)));
		Assert.That (_portD.GetPinState (XCK), Is.EqualTo (ucpol ? PinState.High : PinState.Low), "at the UCPOL level");
		_xck.Clear ();
		Run (30);

		Assert.That (_xck, Is.EqualTo (Clock (baud + 6, 3, 10, !ucpol)), "an edge on every tick of the baud rate generator");
	}

	[Test (Description = "Synchronous master: leaving the mode, or clearing DDRD4 (slave), stops XCK and gives the pin back to PORTD4 or to the external clock")]
	public void FreeRunning_StopsWithTheModeOrTheDirection ()
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Run (10);
		Assert.That (_xck, Is.Not.Empty);

		Cpu.WriteData (UCSR0C, UCSZ_8BIT);
		Cpu.WriteData (PORTD, 1 << XCK);
		_xck.Clear ();
		Run (20);
		Assert.That (_xck, Is.Empty, "asynchronous mode: a general output");
		Assert.That (_portD.GetPinState (XCK), Is.EqualTo (PinState.High));

		Cpu.WriteData (PORTD, 0);
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Run (10);
		Cpu.WriteData (DDRD, 0);
		_xck.Clear ();
		Run (20);
		Assert.That (_xck, Is.Empty, "slave: XCK is an input");
		Assert.That (_portD.GetPinState (XCK), Is.EqualTo (PinState.Input));

		Cpu.WriteData (DDRD, 1 << XCK);
		Run (10);
		Assert.That (_xck, Is.Not.Empty, "master again");
	}

	[Test (Description = "Synchronous master: a UBRR0L write reloads the down-counter, so the next edge comes UBRR + 1 cycles after it; a UBRR0H write takes effect when the counter next reaches zero")]
	public void FreeRunning_FollowsUbrr ()
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UBRR0L, 3);
		var baud = Cpu.Cycles;
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Run (9); // edges at +4 and +8
		Cpu.WriteData (UBRR0L, 1);
		var reload = Cpu.Cycles;
		Run (8);
		Assert.That (_xck, Is.EqualTo (new[] {
			(baud + 4, true), (baud + 8, false), (reload + 2, true), (reload + 4, false), (reload + 6, true), (reload + 8, false),
		}));

		_xck.Clear ();
		Run (1); // the counter reached zero at reload + 8: next tick at reload + 10
		Cpu.WriteData (UBRR0H, 1); // UBRR = 257
		Run (1 + 258);
		Assert.That (_xck, Is.EqualTo (new[] { (reload + 10, true), (reload + 10 + 258, false) }));
	}

	[Test (Description = "Synchronous master with only RXEN: the receiver samples RXD on the falling edges of the free-running XCK and takes a frame although nothing is sent")]
	public void Receiver_WorksWithoutTheTransmitter ()
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Cpu.WriteData (UCSR0B, RXEN);
		_portD.SetPinValue (RXD, true);
		// A slave sets its data up on the rising edges: idle, a start bit, 0xC3 least significant bit first, a stop bit
		int[] wire = [1, 1, 1, 0, 1, 1, 0, 0, 0, 0, 1, 1, 1, 1];
		var bit = 0;
		_portD.AddPinInputListener (XCK, level => {
			if (level) _portD.SetPinValue (RXD, bit >= wire.Length || wire[bit++] != 0);
		});

		Run (4 * wire.Length + 4);

		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.EqualTo (RXC));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0xC3));
		Assert.That (_txd, Is.Empty);
	}

	[Test (Description = "Synchronous master: a frame starts on the first rising edge after the UDR0 write, TXC comes on the rising edge after the stop bit, and XCK goes on after it")]
	public void Transmitter_OnTheRunningClock ()
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UBRR0L, 1);
		var baud = Cpu.Cycles;
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Cpu.WriteData (UCSR0B, TXEN);
		Run (5); // rising edges at +2, +6, ...
		_txd.Clear ();

		Cpu.WriteData (UDR0, 0x35); // wire: 0 1010 1100, stop 1
		var start = baud + 6;
		Run (1 + 40 - 1);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.Zero);
		Run (1);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC));
		Assert.That (Cpu.Cycles, Is.EqualTo (start + 40));
		Assert.That (_txd, Is.EqualTo (new[] {
			(start, false), (start + 4, true), (start + 8, false), (start + 12, true), (start + 16, false),
			(start + 20, true), (start + 28, false), (start + 36, true),
		}));

		_xck.Clear ();
		Run (8);
		Assert.That (_xck, Is.EqualTo (Clock (start + 42, 2, 4, false)));
	}

	[Test (Description = "Synchronous master: frames written back to back follow each other on consecutive rising edges, and the receiver takes the frame looped back from TXD to RXD")]
	public void BackToBack_AndLoopedBack ()
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Cpu.WriteData (UCSR0B, TXEN | RXEN);
		_portD.SetPinValue (RXD, true);
		_portD.AddPinInputListener (TXD, level => _portD.SetPinValue (RXD, level));
		var sent = new List<byte> ();
		_usart.OnByteTransmit = sent.Add;

		Cpu.WriteData (UDR0, 0x5A);
		// The first byte waits in the buffer, UDRE clear, until the next rising edge takes it to the shift register
		for (var i = 0; i < 8 && (Cpu.Mmio.Data[UCSR0A] & 0x20) == 0; i++) Run (1);
		Cpu.WriteData (UDR0, 0xA5);
		Run (4 * 22);

		Assert.That (sent, Is.EqualTo (new byte[] { 0x5A, 0xA5 }));
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x5A));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0xA5));
	}

	[Test (Description = "Allocations: the free-running XCK and the frames on it do not allocate")]
	public void FreeRunning_DoesNotAllocate ()
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Cpu.WriteData (UCSR0B, TXEN | RXEN);
		Run (10);
		_record = false;
		Allocations.AssertNoAllocations (() => {
			Cpu.WriteData (UDR0, 0x55);
			Run (44);
			Cpu.ReadData (UDR0);
		});
	}
}
