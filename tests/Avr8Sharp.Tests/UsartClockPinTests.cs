using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// XCK, the clock pin of the USART: synchronous mode as master and slave ("Synchronous Clock Operation") and
/// master SPI mode ("USART in SPI Mode") on XCK, TXD and RXD. Every edge is checked at its exact cycle.
/// </summary>
[TestFixture]
public class UsartClockPins : AvrTestBase
{
	const int UCSR0A = 0xc0;
	const int UCSR0B = 0xc1;
	const int UCSR0C = 0xc2;
	const int UBRR0L = 0xc4;
	const int UDR0 = 0xc6;
	const int RXC = 0x80;
	const int TXC = 0x40;
	const int UDRE = 0x20;
	const int FE = 0x10;
	const int UPE = 0x04;
	const int RXEN = 0x10;
	const int TXEN = 0x08;
	const int UMSEL_SYNC = 0x40;
	const int UMSEL_SPI = 0xc0;
	const int UPM1 = 0x20;
	const int UCSZ_8BIT = 0x06;
	const int UDORD = 0x04;
	const int UCPHA = 0x02;
	const int UCPOL = 0x01;

	const int PIND = 0x29;
	const int DDRD = 0x2a;
	const int PORTD = 0x2b;
	const byte RXD = 0;
	const byte TXD = 1;
	const byte XCK = 4;

	private GpioPort _portD = null!;
	private UsartPeripheral _usart = null!;
	private readonly List<(ulong Cycle, bool Level)> _xck = new ();
	private readonly List<(ulong Cycle, bool Level)> _txd = new ();

	protected override void SetupPeripherals ()
	{
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
		_xck.Clear ();
		_txd.Clear ();
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	private void RecordPins ()
	{
		_portD.AddListener ((value, previous) => {
			if (((value ^ previous) & (1 << XCK)) != 0) _xck.Add ((Cpu.Cycles, (value & (1 << XCK)) != 0));
			if (((value ^ previous) & (1 << TXD)) != 0) _txd.Add ((Cpu.Cycles, (value & (1 << TXD)) != 0));
		});
	}

	// Start bit, data least significant first, even parity when asked, one stop bit
	private static int[] Frame (int data, bool parity, bool wrongParity = false, int stop = 1)
	{
		var levels = new List<int> { 0 };
		for (var i = 0; i < 8; i++) levels.Add ((data >> i) & 1);
		if (parity) levels.Add ((System.Numerics.BitOperations.PopCount ((uint)data) & 1) ^ (wrongParity ? 1 : 0));
		levels.Add (stop);
		return levels.ToArray ();
	}

	private bool Txd => (Cpu.Mmio.Data[PIND] & (1 << TXD)) != 0;

	// ── XCK direction ────────────────────────────────────────────────────────

	[Test (Description = "XCK: in asynchronous mode PD4 follows DDRD4 and PORTD4; in synchronous mode the USART sets its level, idle at UCPOL, and DDRD4 its direction")]
	public void Xck_DirectionAndIdleLevel ()
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (PORTD, 1 << XCK);
		Assert.That (_portD.GetPinState (XCK), Is.EqualTo (PinState.High), "a general output");

		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Assert.That (_portD.GetPinState (XCK), Is.EqualTo (PinState.Low), "idle at UCPOL = 0");
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT | UCPOL);
		Assert.That (_portD.GetPinState (XCK), Is.EqualTo (PinState.High), "idle at UCPOL = 1");
		Cpu.WriteData (UCSR0C, UMSEL_SPI);
		Assert.That (_portD.GetPinState (XCK), Is.EqualTo (PinState.Low), "master SPI mode, UCPOL = 0");

		Cpu.WriteData (DDRD, 0);
		Assert.That (_portD.GetPinState (XCK), Is.EqualTo (PinState.InputPullup), "DDRD4 clear: an input, PORTD4 the pull-up");

		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (PORTD, 0);
		Cpu.WriteData (UCSR0C, UCSZ_8BIT | UCPOL);
		Cpu.WriteData (PORTD, 1 << XCK);
		Assert.That (_portD.GetPinState (XCK), Is.EqualTo (PinState.High), "back to PORTD4");
	}

	[Test (Description = "XCK in the built-in configurations: PD4 on the ATmega328P; PE2, PD5, PH2 and PJ2 for USART0 to USART3 of the ATmega2560")]
	public void Xck_BuiltInConfigurations ()
	{
		Assert.That (new[] {
			UsartPeripheral.Usart0Config, UsartPeripheral.Mega2560Usart0Config, UsartPeripheral.Mega2560Usart1Config,
			UsartPeripheral.Mega2560Usart2Config, UsartPeripheral.Mega2560Usart3Config,
		}.Select (c => (c.XckPort, c.XckPin)), Is.EqualTo (new (ushort, byte)[] {
			(0x2b, 4), (0x2e, 2), (0x2b, 5), (0x102, 2), (0x105, 2),
		}));
	}

	// ── Master SPI mode ──────────────────────────────────────────────────────

	[TestCase (0, false, Description = "Master SPI mode 0, MSB first: XCK at fosc / (2 (UBRR + 1)), TXD set up and RXD sampled on the edges of Table 21-2")]
	[TestCase (1, false, Description = "Master SPI mode 1, MSB first: XCK at fosc / (2 (UBRR + 1)), TXD set up and RXD sampled on the edges of Table 21-2")]
	[TestCase (2, false, Description = "Master SPI mode 2, MSB first: XCK at fosc / (2 (UBRR + 1)), TXD set up and RXD sampled on the edges of Table 21-2")]
	[TestCase (3, false, Description = "Master SPI mode 3, MSB first: XCK at fosc / (2 (UBRR + 1)), TXD set up and RXD sampled on the edges of Table 21-2")]
	[TestCase (0, true, Description = "Master SPI mode 0, LSB first: XCK at fosc / (2 (UBRR + 1)), TXD set up and RXD sampled on the edges of Table 21-2")]
	[TestCase (1, true, Description = "Master SPI mode 1, LSB first: XCK at fosc / (2 (UBRR + 1)), TXD set up and RXD sampled on the edges of Table 21-2")]
	[TestCase (2, true, Description = "Master SPI mode 2, LSB first: XCK at fosc / (2 (UBRR + 1)), TXD set up and RXD sampled on the edges of Table 21-2")]
	[TestCase (3, true, Description = "Master SPI mode 3, LSB first: XCK at fosc / (2 (UBRR + 1)), TXD set up and RXD sampled on the edges of Table 21-2")]
	public void MasterSpi_EdgesAndDataOrder (int mode, bool lsbFirst)
	{
		var cpol = (mode & 2) != 0;
		var cpha = (mode & 1) != 0;
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UCSR0C, (byte)(UMSEL_SPI | (lsbFirst ? UDORD : 0) | (cpha ? UCPHA : 0) | (cpol ? UCPOL : 0)));
		Cpu.WriteData (UCSR0B, RXEN | TXEN);
		Cpu.WriteData (UBRR0L, 1); // half a period is 2 cycles
		// The slave sets MISO up on the edges the master does: on its sampling edges the master reads 0x3C
		const int reply = 0x3C;
		var replyBit = 0;
		var txdAtSample = new List<bool> ();
		int ReplyMask (int bit) => lsbFirst ? 1 << bit : 0x80 >> bit;
		if (!cpha) _portD.SetPinValue (RXD, (reply & ReplyMask (replyBit++)) != 0);
		_portD.AddListener ((value, previous) => {
			if (((value ^ previous) & (1 << XCK)) == 0) return;
			var leading = ((value & (1 << XCK)) != 0) != cpol;
			if (leading == cpha) {
				if (replyBit < 8) _portD.SetPinValue (RXD, (reply & ReplyMask (replyBit++)) != 0);
			} else {
				txdAtSample.Add ((value & (1 << TXD)) != 0);
			}
		});
		RecordPins ();
		Run (3);
		// The byte starts on the next tick of txclk, every 4 cycles from the UBRR0L write ("USART in SPI Mode": the clock
		// generation of the synchronous master, whose transmitter divides the baud rate generator output by 2)
		var start = Cpu.Cycles + 1;

		Cpu.WriteData (UDR0, 0xA6);
		Run (32);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | TXC), Is.Zero, "not before the eighth period");
		Run (1);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | TXC), Is.EqualTo (RXC | TXC));

		var expected = Enumerable.Range (0, 16).Select (e => (start + (ulong)(2 * (cpha ? e : e + 1)), ((e & 1) == 0) != cpol));
		Assert.That (_xck, Is.EqualTo (expected));
		var sent = Enumerable.Range (0, 8).Select (i => (0xA6 & ReplyMask (i)) != 0);
		Assert.That (txdAtSample, Is.EqualTo (sent));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (reply), "no byte-level handler: shifted in from RXD");
	}

	[Test (Description = "Master SPI mode: a byte-level handler supplies the byte received, and the pins still move while a host watches them")]
	public void MasterSpi_HandlerWithPins ()
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UCSR0C, UMSEL_SPI);
		Cpu.WriteData (UCSR0B, RXEN | TXEN);
		Cpu.WriteData (UBRR0L, 1);
		_usart.OnSpiTransfer = _ => 0x42;
		RecordPins ();

		Cpu.WriteData (UDR0, 0x00);
		// The byte waits for the first tick of txclk, 4 cycles after the UBRR0L write ("A clock is generated each time the
		// counter reaches zero", Internal Clock Generation)
		Run (4 + 32);

		Assert.That (_xck, Has.Count.EqualTo (16));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x42));
	}

	[Test (Description = "Master SPI mode with a byte-level handler and nothing listening to the port: one event per byte, XCK stays idle")]
	public void MasterSpi_NotObserved_OneEventPerByte ()
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UCSR0C, UMSEL_SPI);
		Cpu.WriteData (UCSR0B, RXEN | TXEN);
		Cpu.WriteData (UBRR0L, 1);
		_usart.OnSpiTransfer = _ => 0x42;

		Cpu.WriteData (UDR0, 0x11);
		// The byte waits for the first tick of txclk, 4 cycles after the UBRR0L write ("A clock is generated each time the
		// counter reaches zero", Internal Clock Generation)
		Run (4);
		var xckHigh = 0;
		for (var i = 0; i < 31; i++) {
			Run (1);
			xckHigh |= Cpu.Mmio.Data[PIND] & (1 << XCK);
		}
		Assert.That (xckHigh, Is.Zero);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero);
		Run (1);
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x42));
	}

	[Test (Description = "Master SPI mode with XCK an input: \"only internal clock generation (i.e. master operation) is supported\", so the byte waits for edges on XCK")]
	public void MasterSpi_XckInput_WaitsForAnExternalClock ()
	{
		_portD.SetPinValue (XCK, false);
		Cpu.WriteData (UCSR0C, UMSEL_SPI);
		Cpu.WriteData (UCSR0B, RXEN | TXEN);
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UDR0, 0x81);

		Run (1000);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | TXC), Is.Zero, "no clock, no transfer");
		Assert.That (_portD.GetPinState (XCK), Is.EqualTo (PinState.Input));

		var miso = 0;
		for (var i = 0; i < 8; i++) {
			if (Txd) miso |= 0x80 >> i;
			_portD.SetPinValue (RXD, (0x5A & (0x80 >> i)) != 0);
			_portD.SetPinValue (XCK, true);
			_portD.SetPinValue (XCK, false);
		}

		Assert.That (miso, Is.EqualTo (0x81));
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | TXC), Is.EqualTo (RXC | TXC));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x5A));
	}

	[Test (Description = "Master SPI mode transmitting only (RXEN clear, no handler, nothing listening): nothing to drive or sample, so one event per byte and XCK stays idle")]
	public void MasterSpi_TransmitOnly_NotObserved_OneEventPerByte ()
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UCSR0C, UMSEL_SPI);
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UBRR0L, 1);

		Cpu.WriteData (UDR0, 0x5A);
		// The byte waits for the first tick of txclk, 4 cycles after the UBRR0L write ("A clock is generated each time the
		// counter reaches zero", Internal Clock Generation)
		Run (4);
		var xckHigh = 0;
		for (var i = 0; i < 31; i++) {
			Run (1);
			xckHigh |= Cpu.Mmio.Data[PIND] & (1 << XCK);
		}
		Assert.That (xckHigh, Is.Zero);
		Run (1);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC));
	}

	// ── Synchronous master ───────────────────────────────────────────────────

	[TestCase (false, Description = "Synchronous master, UCPOL = 0: XCK starts low, TXD changes on the rising edge, a bit is 2 (UBRR + 1) cycles, TXC at the end of the stop bit")]
	[TestCase (true, Description = "Synchronous master, UCPOL = 1: XCK starts high, TXD changes on the falling edge, a bit is 2 (UBRR + 1) cycles, TXC at the end of the stop bit")]
	public void SyncMaster_FrameOnTxdAndXck (bool ucpol)
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UBRR0L, 1); // 4 cycles a bit
		Cpu.WriteData (UCSR0C, (byte)(UMSEL_SYNC | UCSZ_8BIT | UPM1 | (ucpol ? UCPOL : 0)));
		Cpu.WriteData (UCSR0B, TXEN);
		RecordPins ();
		Run (1);
		// XCK runs from the UCSR0C write on (Figure 20-2): the frame starts on its next leading edge, one cycle on
		var start = Cpu.Cycles + 1;

		Cpu.WriteData (UDR0, 0x35); // wire: 0 1010 1100, even parity 0, stop 1
		Run (44);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.Zero);
		Run (1);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC));

		var expected = Enumerable.Range (0, 23).Select (e => (start + (ulong)(2 * e), ((e & 1) == 0) != ucpol));
		Assert.That (_xck, Is.EqualTo (expected));
		Assert.That (_txd, Is.EqualTo (new[] {
			(start, false), (start + 4, true), (start + 8, false), (start + 12, true), (start + 16, false),
			(start + 20, true), (start + 28, false), (start + 40, true),
		}));
	}

	[TestCase (false, Description = "Synchronous master, UCPOL = 0: RXD is sampled on the falling edges of its own clock, with UPE and FE")]
	[TestCase (true, Description = "Synchronous master, UCPOL = 1: RXD is sampled on the rising edges of its own clock, with UPE and FE")]
	public void SyncMaster_ReceivesOnItsOwnClock (bool ucpol)
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0C, (byte)(UMSEL_SYNC | UCSZ_8BIT | UPM1 | (ucpol ? UCPOL : 0)));
		Cpu.WriteData (UCSR0B, TXEN | RXEN);
		_portD.SetPinValue (RXD, true);
		// A slave sets its bits up on the leading edges: a good frame, one with a wrong parity bit, one with a low stop bit
		int[] wire = [.. Frame (0xA5, true), .. Frame (0x0F, true, wrongParity: true), .. Frame (0x81, true, stop: 0)];
		var bit = 0;
		var rxcAt = new List<ulong> ();
		_portD.AddListener ((value, previous) => {
			if (((value ^ previous) & (1 << XCK)) == 0 || ((value & (1 << XCK)) != 0) == ucpol) return;
			_portD.SetPinValue (RXD, bit >= wire.Length || wire[bit++] != 0);
		});
		var start = Cpu.Cycles;

		for (var frame = 0; frame < 3; frame++) {
			Cpu.WriteData (UDR0, 0xFF);
			for (var i = 0; i < 44; i++) {
				Run (1);
				if ((Cpu.Mmio.Data[UCSR0A] & RXC) != 0 && rxcAt.Count == frame) rxcAt.Add (Cpu.Cycles);
			}
		}

		var received = new List<(int, int)> ();
		while ((Cpu.Mmio.Data[UCSR0A] & RXC) != 0) received.Add ((Cpu.Mmio.Data[UCSR0A] & (FE | UPE), Cpu.ReadData (UDR0)));
		Assert.That (received, Is.EqualTo (new[] { (0, 0xA5), (UPE, 0x0F), (FE, 0x81) }));
		// XCK runs from the UCSR0C write: its first leading edge, where the slave sets up the start bit, is at start + 2
		Assert.That (rxcAt[0], Is.EqualTo (start + 44), "RXC on the sampling edge of the stop bit");
	}

	[Test (Description = "Synchronous master with nothing listening to the port: XCK runs all the same (Figure 20-2), and the frame ends on the leading edge after its stop bit")]
	public void SyncMaster_NotObserved_XckRuns ()
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Cpu.WriteData (UCSR0B, TXEN);
		var sent = new List<byte> ();
		_usart.OnByteTransmit = sent.Add;

		Cpu.WriteData (UDR0, 0x00);
		var xckHigh = 0;
		for (var i = 0; i < 41; i++) {
			Run (1);
			xckHigh |= Cpu.Mmio.Data[PIND] & (1 << XCK);
		}
		Assert.That (xckHigh, Is.Not.Zero);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.Zero);
		Run (1);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC));
		Assert.That (sent, Is.EqualTo (new byte[] { 0x00 }));
	}

	[Test (Description = "Synchronous master with RXEN and nothing listening to the port: its receiver still samples RXD driven by the host")]
	public void SyncMaster_ReceivesWithoutAWatcher ()
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UBRR0L, 1); // 4 cycles a bit, sampled in mid-bit on the falling edge
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Cpu.WriteData (UCSR0B, TXEN | RXEN);
		_portD.SetPinValue (RXD, true);
		var start = Cpu.Cycles;
		var wire = Frame (0x96, false);
		for (var i = 0; i < wire.Length; i++) _portD.SetPinValue (RXD, wire[i] != 0, start + (ulong)(4 * i + 1));

		Cpu.WriteData (UDR0, 0xFF);
		Run (40);

		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | FE), Is.EqualTo (RXC));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x96));
	}

	// ── Synchronous slave ────────────────────────────────────────────────────

	[TestCase (false, Description = "Synchronous slave, UCPOL = 0: with XCK an input the frame waits for the clock, TXD changes on rising edges and RXD is sampled on falling ones")]
	[TestCase (true, Description = "Synchronous slave, UCPOL = 1: with XCK an input the frame waits for the clock, TXD changes on falling edges and RXD is sampled on rising ones")]
	public void SyncSlave_ShiftsOnTheEdgesItSees (bool ucpol)
	{
		_portD.SetPinValue (XCK, ucpol);
		_portD.SetPinValue (RXD, true);
		Cpu.WriteData (UCSR0C, (byte)(UMSEL_SYNC | UCSZ_8BIT | UPM1 | (ucpol ? UCPOL : 0)));
		Cpu.WriteData (UCSR0B, TXEN | RXEN);
		Cpu.WriteData (UDR0, 0x35);
		Cpu.WriteData (UDR0, 0x36);

		Run (1000);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[UCSR0A] & (TXC | UDRE), Is.Zero, "both frames wait for the clock");
			Assert.That (Txd, Is.True);
			Assert.That (_portD.GetPinState (XCK), Is.EqualTo (PinState.Input));
		});

		// One bit: the leading edge changes data, the trailing edge samples it, each two clocks after it is on the pin
		// ("a two CPU clock period delay", External Clock)
		List<int> Exchange (int[] toSlave)
		{
			var fromSlave = new List<int> ();
			foreach (var level in toSlave) {
				_portD.SetPinValue (XCK, !ucpol);
				_portD.SetPinValue (RXD, level != 0);
				Run (2);
				fromSlave.Add (Txd ? 1 : 0);
				_portD.SetPinValue (XCK, ucpol);
				Run (2);
			}
			return fromSlave;
		}

		Assert.That (Exchange (Frame (0xA5, true)), Is.EqualTo (Frame (0x35, true)));
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (TXC | UDRE | RXC), Is.EqualTo (UDRE | RXC), "the second frame moved to the shift register");
		Assert.That (Exchange (Frame (0x0F, true, wrongParity: true)), Is.EqualTo (Frame (0x36, true)));
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC), "on the sampling edge of the stop bit");
		Exchange (Frame (0x81, true, stop: 0));
		Exchange ([1, 1]);

		var received = new List<(int, int)> ();
		while ((Cpu.Mmio.Data[UCSR0A] & RXC) != 0) received.Add ((Cpu.Mmio.Data[UCSR0A] & (FE | UPE), Cpu.ReadData (UDR0)));
		Assert.That (received, Is.EqualTo (new[] { (0, 0xA5), (UPE, 0x0F), (FE, 0x81) }));
	}

	[Test (Description = "Synchronous slave: a stopped clock (PRUSART0) does not see the edges on XCK")]
	public void SyncSlave_NoEdgesWithoutItsClock ()
	{
		_portD.SetPinValue (XCK, false);
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UDR0, 0x00);
		_usart.ClockGate.PowerReduced = true;

		_portD.SetPinValue (XCK, true);
		Run (2);
		Assert.That (Txd, Is.True, "the start bit is not set up");
		_portD.SetPinValue (XCK, false);
		_usart.ClockGate.PowerReduced = false;
		_portD.SetPinValue (XCK, true);
		Run (2); // "a two CPU clock period delay" (External Clock)
		Assert.That (Txd, Is.False, "the start bit");
	}

	[Test (Description = "Synchronous slave: a frame waiting for XCK goes out on the baud rate generator when DDRD4 makes this USART the master, and the transmitter takes the next byte")]
	public void SyncSlave_FrameGoesOutWhenXckBecomesAnOutput ()
	{
		Cpu.WriteData (UBRR0L, 1); // a frame of 10 bits in 40 cycles
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UDR0, 0x55);
		Run (100);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.Zero, "waiting for the clock");

		// XCK starts running: the frame goes out from its first leading edge, two cycles on
		Cpu.WriteData (DDRD, 1 << XCK);
		Run (41);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.Zero);
		Run (1);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC));

		Cpu.WriteData (UDR0, 0x66);
		Run (44);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (TXC | UDRE), Is.EqualTo (TXC | UDRE));
	}

	[Test (Description = "Synchronous slave: a frame waiting for XCK goes out when the firmware switches to asynchronous mode (Serial.begin), and so do the bytes after it")]
	public void SyncSlave_FrameGoesOutInAsynchronousMode ()
	{
		var sent = new List<byte> ();
		_usart.OnByteTransmit = sent.Add;
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UDR0, 0x55);
		Run (100);

		Cpu.WriteData (UBRR0L, 16);
		Cpu.WriteData (UCSR0A, 0x02); // U2X
		Cpu.WriteData (UCSR0C, UCSZ_8BIT);
		Cpu.WriteData (UCSR0B, 0);
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UDR0, 0x41);
		Run (2 * 10 * 17 * 8);

		Assert.That (Cpu.Mmio.Data[UCSR0A] & (TXC | UDRE), Is.EqualTo (TXC | UDRE));
		Assert.That (sent, Is.EqualTo (new byte[] { 0x55, 0x41 }));
	}

	[Test (Description = "Synchronous slave: a frame half received when the firmware switches to asynchronous mode is dropped, and the asynchronous receiver takes the next one")]
	public void SyncSlave_HalfFrameDroppedOnModeChange ()
	{
		_portD.SetPinValue (XCK, false);
		_portD.SetPinValue (RXD, false);
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Cpu.WriteData (UCSR0B, RXEN);
		for (var i = 0; i < 4; i++) {
			_portD.SetPinValue (XCK, true);
			_portD.SetPinValue (XCK, false);
		}
		Run (2); // "a two CPU clock period delay" (External Clock)
		Assert.That (_usart.RxBusy, Is.True, "a start bit and three data bits in");

		Cpu.WriteData (UCSR0C, UCSZ_8BIT);
		Assert.Multiple (() => {
			Assert.That (_usart.RxBusy, Is.False);
			Assert.That (_usart.WriteByte (0x41, immediate: true), Is.True);
		});
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x41));

		Cpu.WriteData (UBRR0L, 1); // 32 cycles a bit
		_portD.SetPinValue (RXD, true);
		Run (100);
		var start = Cpu.Cycles + 1;
		var wire = Frame (0x5A, false);
		for (var i = 0; i < wire.Length; i++) _portD.SetPinValue (RXD, wire[i] != 0, start + (ulong)(32 * i));
		_portD.SetPinValue (RXD, true, start + (ulong)(32 * wire.Length));
		Run (32 * 12);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | FE), Is.EqualTo (RXC));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x5A));
	}

	// ── Allocations ──────────────────────────────────────────────────────────

	[Test (Description = "Allocations: a synchronous master frame and a master SPI byte bit by bit, and a slave frame clocked on XCK, do not allocate")]
	public void ClockedFrames_DoNotAllocate ()
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		Cpu.WriteData (UCSR0B, TXEN | RXEN);
		var edges = 0;
		_portD.AddListener ((_, _) => edges++);
		Allocations.AssertNoAllocations (() => {
			Cpu.WriteData (UDR0, 0x55);
			Run (44);
		});
		Assert.That (edges, Is.GreaterThanOrEqualTo (20 * 1064));

		Cpu.WriteData (UCSR0C, UMSEL_SPI);
		Allocations.AssertNoAllocations (() => {
			Cpu.WriteData (UDR0, 0x5A);
			Run (32);
			Cpu.ReadData (UDR0);
		});

		Cpu.WriteData (DDRD, 0);
		Cpu.WriteData (UCSR0C, UMSEL_SYNC | UCSZ_8BIT);
		var frames = 0;
		Allocations.AssertNoAllocations (() => {
			Cpu.WriteData (UDR0, 0x55);
			for (var i = 0; i < 10; i++) {
				_portD.SetPinValue (XCK, true);
				_portD.SetPinValue (XCK, false);
			}
			Run (2); // "a two CPU clock period delay" (External Clock)
			if ((Cpu.Mmio.Data[UCSR0A] & TXC) != 0) frames++;
			Cpu.WriteData (UCSR0A, TXC);
		});
		Assert.That (frames, Is.EqualTo (1064));
	}
}
