using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Sixth audit, code ledger of Usart.cs region C (StartXck to the end): the reset in every mode, the host's byte path
/// with the clock stopped and in multi-processor mode, and the overrun rule on a frame that MPCM then ignores.
/// </summary>
[TestFixture]
public class UsartCodeLedgerC : AvrTestBase
{
	const int DDRD = 0x2a;
	const int PRR = PowerReductionPeripheral.MegaPrr;
	const int PRUSART0 = 0x02;
	const int UCSR0A = 0xc0;
	const int UCSR0B = 0xc1;
	const int UCSR0C = 0xc2;
	const int UBRR0L = 0xc4;
	const int UBRR0H = 0xc5;
	const int UDR0 = 0xc6;
	const int RXC = 0x80;
	const int FE = 0x10;
	const int DOR = 0x08;
	const int MPCM = 0x01;
	const int RXEN = 0x10;
	const int TXEN = 0x08;
	const int UMSEL_SYNC = 0x40;
	const int UMSEL_MSPI = 0xc0;
	const int UCSZ_8BIT = 0x06;
	const int USBS = 0x08;

	const byte RXD = 0;
	const byte TXD = 1;
	const byte XCK = 4;

	private GpioPort _portD = null!;
	private UsartPeripheral _usart = null!;

	protected override void SetupPeripherals ()
	{
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
		_ = new PowerReductionPeripheral (Cpu, PowerReductionPeripheral.MegaPrr,
			null, _usart.ClockGate, null, null, null, null, null, null);
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	public enum Activity { AsyncTransmit, AsyncReceive, SyncMasterFreeXck, SyncSlaveEdgesInTheDelayLine, MasterSpiMidByte }

	private void Start (Activity activity)
	{
		_portD.SetPinValue (RXD, true);
		_portD.AddPinInputListener (TXD, _ => { });
		Cpu.WriteData (UBRR0H, 0x00);
		Cpu.WriteData (UBRR0L, 3);
		switch (activity) {
		case Activity.AsyncTransmit:
			Cpu.WriteData (UCSR0B, TXEN | RXEN);
			Cpu.WriteData (UDR0, 0x55);
			Cpu.WriteData (UDR0, 0xAA);
			Run (200);
			break;
		case Activity.AsyncReceive:
			Cpu.WriteData (UCSR0B, RXEN);
			Run (5);
			_portD.SetPinValue (RXD, false);
			Run (100);
			Assert.That (_usart.RxBusy, Is.True, "a frame on its way on RXD");
			break;
		case Activity.SyncMasterFreeXck:
			Cpu.WriteData (DDRD, 1 << XCK);
			Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
			Cpu.WriteData (UCSR0B, TXEN | RXEN);
			Cpu.WriteData (UDR0, 0x55);
			Cpu.WriteData (UDR0, 0xAA);
			Run (30);
			break;
		case Activity.SyncSlaveEdgesInTheDelayLine:
			_portD.SetPinValue (XCK, false);
			Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
			Cpu.WriteData (UCSR0B, TXEN | RXEN);
			Cpu.WriteData (UDR0, 0x55);
			Cpu.WriteData (UDR0, 0xAA);
			for (var i = 0; i < 6; i++) {
				_portD.SetPinValue (XCK, i % 2 == 0);
				Run (3);
			}
			_portD.SetPinValue (XCK, true); // this edge is still in the synchroniser and the edge detector at the reset
			Run (1);
			break;
		case Activity.MasterSpiMidByte:
			Cpu.WriteData (DDRD, 1 << XCK);
			Cpu.WriteData (UCSR0C, UMSEL_MSPI);
			_portD.AddPinInputListener (XCK, _ => { });
			Cpu.WriteData (UCSR0B, TXEN | RXEN);
			Cpu.WriteData (UDR0, 0x55);
			Cpu.WriteData (UDR0, 0xAA);
			Run (20);
			break;
		}
	}

	[Test (Description = "UCSRnA/B/C and UBRRnH/L Initial Value (0x20, 0x00, 0x06, 0, 0) and 20.6.4/20.7.6: a reset in the middle of every kind of activity leaves the reset values, no pin driven, and nothing that completes afterwards (no TXC, RXC, edge on TXD or XCK), with the reset sequence run once or twice (a held reset)")]
	public void Reset_InEveryMode_NothingSurvives ([Values] Activity activity, [Values (0, 100)] int holdCycles)
	{
		Start (activity);
		Cpu.ResetDelayCycles = holdCycles;
		Cpu.Reset ();
		Assert.That (Cpu.InReset, Is.False, "the hold has passed");

		var edges = new List<string> ();
		_portD.AddPinInputListener (TXD, level => edges.Add ($"TXD {level} at {Cpu.Cycles}"));
		_portD.AddPinInputListener (XCK, level => edges.Add ($"XCK {level} at {Cpu.Cycles}"));
		if (activity == Activity.SyncSlaveEdgesInTheDelayLine) _portD.SetPinValue (XCK, true);
		Run (3000);

		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[UCSR0A], Is.EqualTo (0x20), "UCSR0A: UDRE only, no TXC, RXC or error flag");
			Assert.That (Cpu.Mmio.Data[UCSR0B], Is.EqualTo (0x00));
			Assert.That (Cpu.Mmio.Data[UCSR0C], Is.EqualTo (0x06));
			Assert.That (Cpu.Mmio.Data[UBRR0L], Is.Zero);
			Assert.That (Cpu.Mmio.Data[UBRR0H], Is.Zero);
			Assert.That (_portD.GetPinState (TXD), Is.EqualTo (PinState.Input), "TXD released");
			Assert.That (_portD.GetPinState (XCK), Is.EqualTo (PinState.Input), "XCK released");
			Assert.That (edges, Is.Empty, "no edge on TXD or XCK after the reset");
			Assert.That (_usart.RxBusy, Is.False);
			Assert.That (Cpu.ReadData (UDR0), Is.Zero, "nothing received");
		});

		// And it works from the reset state: an asynchronous byte goes out on the first tick of txclk, UBRR = 0
		var sent = new List<byte> ();
		_usart.OnByteTransmit = sent.Add;
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UDR0, 0x42);
		Run (16 * 10 + 20);
		Assert.That (sent, Is.EqualTo (new byte[] { 0x42 }));
		Assert.That (Cpu.Mmio.Data[UCSR0A] & 0x60, Is.EqualTo (0x60), "TXC and UDRE");
	}

	[Test (Description = "20.3.3 after a reset that came while an edge was in the synchroniser and the edge detector: a new synchronous slave acts on its first edge two CPU clocks after it reaches the pin, once or twice reset")]
	public void Reset_WithAnEdgeInTheDelayLine_NextSlaveStartsClean ([Values (0, 100)] int holdCycles)
	{
		Start (Activity.SyncSlaveEdgesInTheDelayLine);
		Cpu.ResetDelayCycles = holdCycles;
		Cpu.Reset ();

		var txd = new List<(ulong, bool)> ();
		_portD.SetPinValue (XCK, false);
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UDR0, 0x00);
		_portD.AddPinInputListener (TXD, level => txd.Add ((Cpu.Cycles, level)));
		Run (10);
		var t = Cpu.Cycles;
		_portD.SetPinValue (XCK, true);
		Run (3);
		Assert.That (txd, Is.EqualTo (new[] { (t + 2, false) }), "the start bit, two clocks after the rising edge");
	}

	[Test (Description = "Power Reduction Register, PRUSART0: \"The current state of the peripheral is frozen\"; the host's byte path refuses a frame with PRUSART0 set, as RXD would")]
	public void WriteByte_RefusedWithPrusartSet ()
	{
		Cpu.WriteData (UCSR0B, RXEN);
		Cpu.WriteData (PRR, PRUSART0);
		Assert.That (_usart.WriteByte (0x41, immediate: true), Is.False);
		Assert.That (_usart.WriteByte (0x41), Is.False);
		Cpu.WriteData (PRR, 0);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero);
		Assert.That (_usart.WriteByte (0x41, immediate: true), Is.True);
	}

	[Test (Description = "20.9: \"If the Receiver is set up to receive frames that contain 5 to 8 data bits, then the first stop bit indicates if the frame contains data or address information ... When the frame type bit is zero the frame is a data frame\": the host's byte path with MPCM, 8 data bits")]
	public void Mpcm_EightBits_FirstStopBitIsTheTypeBit_ByteLevel ()
	{
		Cpu.WriteData (UCSR0C, UCSZ_8BIT | USBS);
		Cpu.WriteData (UCSR0B, RXEN);
		Cpu.WriteData (UCSR0A, MPCM);
		Assert.That (_usart.WriteByte (0x11, immediate: true, frameError: true), Is.True);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero, "a first stop bit of zero: a data frame, ignored");
		Assert.That (_usart.WriteByte (0x22, immediate: true), Is.True);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | FE), Is.EqualTo (RXC), "a first stop bit of one: an address, received, no FE");
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x22));
	}

	// A frame on RXD from cycle t, UBRR 0 (16 cycles a bit): start bit, 8 data bits LSB first, a first stop bit, then idle
	private void FrameOnRxd (ulong t, byte data, bool firstStop)
	{
		_portD.SetPinValue (RXD, false, t);
		for (var i = 0; i < 8; i++) _portD.SetPinValue (RXD, (data >> i & 1) != 0, t + (ulong)(16 * (i + 1)));
		_portD.SetPinValue (RXD, firstStop, t + 16 * 9);
		_portD.SetPinValue (RXD, true, t + 16 * 10);
	}

	[Test (Description = "20.9 on the pins: with MPCM and 8 data bits a frame whose first stop bit is zero is a data frame, ignored and not put in the receive buffer; one whose first stop bit is one is an address, received")]
	public void Mpcm_EightBits_FirstStopBitIsTheTypeBit_OnRxd ()
	{
		_portD.SetPinValue (RXD, true);
		Cpu.WriteData (UBRR0L, 0);
		Cpu.WriteData (UCSR0C, UCSZ_8BIT | USBS);
		Cpu.WriteData (UCSR0B, RXEN);
		Cpu.WriteData (UCSR0A, MPCM);
		Run (10);
		FrameOnRxd (Cpu.Cycles + 5, 0x11, false);
		Run (16 * 12);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero, "data frame ignored");
		FrameOnRxd (Cpu.Cycles + 5, 0x22, true);
		Run (16 * 12);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | FE), Is.EqualTo (RXC));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x22));
	}

	[Test (Description = "20.7.4: \"A Data OverRun occurs when the receive buffer is full (two characters), it is a new character waiting in the Receive Shift Register, and a new start bit is detected\": the start bit of a frame MPCM then ignores still overruns the waiting character, and DOR comes with the next frame read")]
	public void Dor_StartBitOfAFrameMpcmIgnores ()
	{
		Cpu.WriteData (UCSR0B, RXEN);
		for (var i = 1; i <= 3; i++) _usart.WriteByte ((ushort)i, immediate: true);
		Cpu.WriteData (UCSR0A, MPCM);
		_usart.WriteByte (0x44, immediate: true, frameError: true); // a data frame: ignored
		Assert.That (Cpu.Mmio.Data[UCSR0A] & DOR, Is.Zero, "frames 1 and 2 were received before the loss");
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (1));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (2));
		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero, "frame 3 was lost, the ignored frame not stored");
		_usart.WriteByte (0x55, immediate: true); // an address
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | DOR), Is.EqualTo (RXC | DOR), "a frame was lost between the last read and this one");
	}
}
