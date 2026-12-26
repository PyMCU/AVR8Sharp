using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The delay of an external XCK (ATmega328P datasheet, External Clock): "External clock input from the XCKn pin is
/// sampled by a synchronization register ... The output from the synchronization register must then pass through an
/// edge detector before it can be used by the Transmitter and Receiver. This process introduces a two CPU clock period
/// delay". A level the host applies at the start of cycle t reads in PINx from t + 1, the output of the
/// synchronisation register; the edge detector adds one clock, so the slave's shift registers act on it at t + 2.
/// </summary>
[TestFixture]
public class UsartSlaveClockDelay : AvrTestBase
{
	const int UCSR0A = 0xc0;
	const int UCSR0B = 0xc1;
	const int UCSR0C = 0xc2;
	const int UDR0 = 0xc6;
	const int RXC = 0x80;
	const int TXC = 0x40;
	const int RXEN = 0x10;
	const int TXEN = 0x08;
	const int UMSEL_SYNC = 0x40;
	const int UCSZ_8BIT = 0x06;

	const byte RXD = 0;
	const byte TXD = 1;
	const byte XCK = 4;

	private GpioPort _portD = null!;
	private readonly List<(ulong Cycle, bool Level)> _txd = new ();

	protected override void SetupPeripherals ()
	{
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_ = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
		_txd.Clear ();
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	// A synchronous slave, UCPOL = 0 (data changes on the rising edge, sampled on the falling one), with XCK low
	private void Slave (int ucsrb)
	{
		_portD.SetPinValue (XCK, false);
		_portD.SetPinValue (RXD, true);
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Cpu.WriteData (UCSR0B, (byte)ucsrb);
		_portD.AddPinInputListener (TXD, level => _txd.Add ((Cpu.Cycles, level)));
	}

	[Test (Description = "One rising edge on XCK at the start of cycle t: TXD shows the start bit from t + 2")]
	public void OneEdge_TxdTwoClocksLater ()
	{
		Slave (TXEN);
		Cpu.WriteData (UDR0, 0x00);
		Run (10);
		var t = Cpu.Cycles;

		_portD.SetPinValue (XCK, true);
		Run (1);
		Assert.That (_txd, Is.Empty, "t + 1: PINx shows the edge, the edge detector not yet");
		Run (1);
		Assert.That (_txd, Is.EqualTo (new[] { (t + 2, false) }));
	}

	[Test (Description = "Edges two cycles apart, and two edges one cycle apart: each acts two clocks after it reached the pin, in order, on its own cycle")]
	public void CloseEdges_EachOnItsOwnCycle ()
	{
		Slave (TXEN);
		Cpu.WriteData (UDR0, 0x01); // wire: 0, 1, 0 ...
		Run (10);
		var t = Cpu.Cycles;
		// Rising at t, falling at t + 2, rising at t + 4, falling at t + 5, rising at t + 6
		_portD.SetPinValue (XCK, true);
		Run (2);
		_portD.SetPinValue (XCK, false);
		Run (2);
		_portD.SetPinValue (XCK, true);
		Run (1);
		_portD.SetPinValue (XCK, false);
		Run (1);
		_portD.SetPinValue (XCK, true);
		Run (4);

		// The start bit at t + 2, bit 0 (1) at t + 6, bit 1 (0) at t + 8; the falling edges between them sample
		Assert.That (_txd, Is.EqualTo (new[] { (t + 2, false), (t + 6, true), (t + 8, false) }));
	}

	[Test (Description = "An edge dated for cycle c with SetPinValue reaches the pin then and the transmitter at c + 2")]
	public void DatedEdge ()
	{
		Slave (TXEN);
		Cpu.WriteData (UDR0, 0x00);
		Run (10);
		var c = Cpu.Cycles + 5;

		_portD.SetPinValue (XCK, true, c);
		Run (10);
		Assert.That (_txd, Is.EqualTo (new[] { (c + 2, false) }));
	}

	[Test (Description = "Receiver: the bit is the level RXD had when the sampling edge was on the pin, and RXC comes two clocks after the stop bit's sampling edge")]
	public void Receiver_LevelAtThePinEdge_RxcTwoClocksLater ()
	{
		Slave (RXEN);
		// Start bit, 0xA5 least significant bit first, stop bit. Each bit is set up a cycle before the falling edge,
		// and changed to its opposite the cycle after it, before the edge has reached the receiver.
		int[] wire = [0, 1, 0, 1, 0, 0, 1, 0, 1, 1];
		ulong rxcAt = 0;
		ulong lastSample = 0;
		foreach (var bit in wire) {
			_portD.SetPinValue (XCK, true);
			Run (2);
			_portD.SetPinValue (RXD, bit != 0);
			Run (1);
			lastSample = Cpu.Cycles;
			_portD.SetPinValue (XCK, false);
			Run (1);
			if (rxcAt == 0 && (Cpu.Mmio.Data[UCSR0A] & RXC) != 0) rxcAt = Cpu.Cycles;
			_portD.SetPinValue (RXD, bit == 0);
			for (var i = 0; i < 3; i++) {
				Run (1);
				if (rxcAt == 0 && (Cpu.Mmio.Data[UCSR0A] & RXC) != 0) rxcAt = Cpu.Cycles;
			}
		}

		Assert.That (rxcAt, Is.EqualTo (lastSample + 2), "the stop bit's falling edge on the pin at the start of s: RXC at s + 2");
		Assert.That (Cpu.Mmio.Data[UCSR0A] & 0x10, Is.Zero, "no frame error: the stop bit was high at its edge");
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0xA5));
	}

	[Test (Description = "Transmitter: TXC on the sampling edge of the stop bit, two clocks after that edge reached the pin")]
	public void Transmitter_TxcTwoClocksLater ()
	{
		Slave (TXEN);
		Cpu.WriteData (UDR0, 0x55);
		Run (10);
		ulong lastFall = 0;
		ulong txcAt = 0;
		for (var bit = 0; bit < 10; bit++) {
			_portD.SetPinValue (XCK, true);
			Run (4);
			lastFall = Cpu.Cycles;
			_portD.SetPinValue (XCK, false);
			for (var i = 0; i < 4; i++) {
				Run (1);
				if (txcAt == 0 && (Cpu.Mmio.Data[UCSR0A] & TXC) != 0) txcAt = Cpu.Cycles;
			}
		}

		Assert.That (txcAt, Is.EqualTo (lastFall + 2));
	}
}
