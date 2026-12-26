using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The pins of the USART and the SPI: the port overrides of "Alternate Port Functions", TXD and RXD bit by bit,
/// SCK, MOSI and MISO in master and slave mode, and SS. Every edge is checked at its exact cycle.
/// </summary>
[TestFixture]
public class SerialPins : AvrTestBase
{
	// ATmega328P USART0
	const int UCSR0A = 0xc0;
	const int UCSR0B = 0xc1;
	const int UCSR0C = 0xc2;
	const int UBRR0L = 0xc4;
	const int UDR0 = 0xc6;
	const int RXC = 0x80;
	const int UDRE = 0x20;
	const int FE = 0x10;
	const int UPE = 0x04;
	const int U2X = 0x02;
	const int RXEN = 0x10;
	const int TXEN = 0x08;
	const int UCSZ2 = 0x04;
	const int TXB8 = 0x01;
	const int UPM1 = 0x20;
	const int UPM0 = 0x10;
	const int USBS = 0x08;
	const int UCSZ_8BIT = 0x06;

	// Ports B and D
	const int PINB = 0x23;
	const int DDRB = 0x24;
	const int PORTB = 0x25;
	const int PIND = 0x29;
	const int DDRD = 0x2a;
	const int PORTD = 0x2b;
	const byte RXD = 0;
	const byte TXD = 1;
	const byte SS = 2;
	const byte MOSI = 3;
	const byte MISO = 4;
	const byte SCK = 5;

	// SPI
	const int SPCR = 0x4c;
	const int SPSR = 0x4d;
	const int SPDR = 0x4e;
	const int SPIE = 0x80;
	const int SPE = 0x40;
	const int DORD = 0x20;
	const int MSTR = 0x10;
	const int CPOL = 0x08;
	const int CPHA = 0x04;
	const int SPR0 = 0x01;
	const int SPIF = 0x80;

	private GpioPort _portB = null!;
	private GpioPort _portD = null!;
	private UsartPeripheral _usart = null!;
	private SpiPeripheral _spi = null!;
	private readonly List<(ulong Cycle, bool Level)> _edges = new ();

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
		_spi = new SpiPeripheral (Cpu, SpiPeripheral.SpiConfig, DefaultFreq);
		_edges.Clear ();
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	private void Record (GpioPort port, byte pin)
	{
		var mask = 1 << pin;
		port.AddListener ((value, previous) => {
			if (((value ^ previous) & mask) != 0) _edges.Add ((Cpu.Cycles, (value & mask) != 0));
		});
	}

	// Drives a pin with levels that last bitCycles each, the first from start, applied before the clock events of their cycle
	private void Drive (GpioPort port, byte pin, ulong start, int bitCycles, int[] levels, int extraCycles = 0)
	{
		var end = start + (ulong)(levels.Length * bitCycles + extraCycles);
		while (Cpu.Cycles < end) {
			Cpu.Cycles++;
			if (Cpu.Cycles >= start && (Cpu.Cycles - start) % (ulong)bitCycles == 0) {
				var index = (int)((Cpu.Cycles - start) / (ulong)bitCycles);
				port.SetPinValue (pin, index >= levels.Length || levels[index] != 0);
			}
			Cpu.Tick ();
		}
	}

	// Start bit, data bits least significant first, optional parity, then the stop bit
	private static int[] Frame (int data, int bits = 8, int parity = -1, int stop = 1)
	{
		var levels = new List<int> { 0 };
		for (var i = 0; i < bits; i++) levels.Add ((data >> i) & 1);
		if (parity >= 0) levels.Add (parity);
		levels.Add (stop);
		return levels.ToArray ();
	}

	// ── USART ────────────────────────────────────────────────────────────────

	[Test (Description = "USART: with TXEN set TXD is an output driven high whatever DDRD1 and PORTD1 hold, and TXEN cleared releases it")]
	public void Usart_TxEnable_OverridesTxdDirection ()
	{
		Assert.That (_portD.GetPinState (TXD), Is.EqualTo (PinState.Input));

		Cpu.WriteData (UCSR0B, TXEN);
		Assert.That (_portD.GetPinState (TXD), Is.EqualTo (PinState.High));
		Assert.That (Cpu.Mmio.Data[PIND] & (1 << TXD), Is.Not.Zero, "PIND1 reads the idle line");

		Cpu.WriteData (UCSR0B, 0);
		Assert.That (_portD.GetPinState (TXD), Is.EqualTo (PinState.Input));
	}

	[Test (Description = "USART: with RXEN set RXD is an input whatever DDRD0 holds, and PORTD0 still selects the pull-up")]
	public void Usart_RxEnable_OverridesRxdDirection ()
	{
		Cpu.WriteData (DDRD, 1 << RXD);
		Cpu.WriteData (PORTD, 1 << RXD);
		Assert.That (_portD.GetPinState (RXD), Is.EqualTo (PinState.High));

		Cpu.WriteData (UCSR0B, RXEN);
		Assert.That (_portD.GetPinState (RXD), Is.EqualTo (PinState.InputPullup));
		Assert.That (Cpu.Mmio.Data[PIND] & (1 << RXD), Is.Not.Zero);

		Cpu.WriteData (PORTD, 0);
		Assert.That (_portD.GetPinState (RXD), Is.EqualTo (PinState.Input));
		Assert.That (Cpu.Mmio.Data[PIND] & (1 << RXD), Is.Zero);
	}

	[Test (Description = "USART: a configuration without pins leaves TXD and RXD to DDR and PORT")]
	public void Usart_ConfigWithoutPins_LeavesThePortAlone ()
	{
		var cpu = new AVR8Sharp.Core.Cpu (new ushort[512], 2048);
		var port = new GpioPort (cpu, GpioPort.PortDConfig);
		_ = new UsartPeripheral (cpu, new UsartConfig {
			RxCompleteInterrupt = 0x24, DataRegisterEmptyInterrupt = 0x26, TxCompleteInterrupt = 0x28,
			UCSRA = 0xc0, UCSRB = 0xc1, UCSRC = 0xc2, UBRRL = 0xc4, UBRRH = 0xc5, UDR = 0xc6,
		}, DefaultFreq);

		cpu.WriteData (DDRD, 1 << RXD);
		cpu.WriteData (UCSR0B, TXEN | RXEN);

		Assert.That (port.GetPinState (TXD), Is.EqualTo (PinState.Input));
		Assert.That (port.GetPinState (RXD), Is.EqualTo (PinState.Low));
	}

	[Test (Description = "USART: TXD carries the start bit, the data least significant first and the stop bit at the bit time, from the UDR write")]
	public void Usart_Transmit_FrameOnTxd ()
	{
		Cpu.WriteData (UBRR0L, 1); // 32 cycles per bit
		Cpu.WriteData (UCSR0B, TXEN);
		Record (_portD, TXD);
		Run (10);
		// "The Transmitter divides the baud rate generator clock output by 2, 8 or 16" (Internal Clock Generation): the frame
		// starts on the next tick of txclk, every 32 cycles from the UBRR0L write at cycle 0
		var start = Cpu.Cycles + 22;

		Cpu.WriteData (UDR0, 0x35); // wire: 0 1010 1100 1
		Run (400);

		Assert.That (_edges, Is.EqualTo (new[] {
			(start, false), (start + 32, true), (start + 64, false), (start + 96, true),
			(start + 128, false), (start + 160, true), (start + 224, false), (start + 288, true),
		}));
	}

	[Test (Description = "USART: nine data bits from TXB8, even parity and two stop bits, and the buffered frame starts when the first one ends")]
	public void Usart_Transmit_NineBitsParityTwoStopBitsBackToBack ()
	{
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0C, UCSZ_8BIT | UPM1 | USBS);
		Cpu.WriteData (UCSR0B, TXEN | UCSZ2 | TXB8);
		Record (_portD, TXD);
		Run (10);
		// "The Transmitter divides the baud rate generator clock output by 2, 8 or 16" (Internal Clock Generation): the frame
		// starts on the next tick of txclk, every 32 cycles from the UBRR0L write at cycle 0
		var start = Cpu.Cycles + 22;

		Cpu.WriteData (UDR0, 0x00); // data 0x100: 0, eight 0, 1, parity 1, stop 1 1
		Cpu.WriteData (UCSR0B, TXEN | UCSZ2);
		Run (22); // UDRE: "cleared when the transmit buffer contains data ... not yet been moved into the Shift Register"
		Cpu.WriteData (UDR0, 0x01); // data 0x001: 0, 1, eight 0, parity 1, stop 1 1
		Run (1000);

		const int Frame = 13 * 32;
		Assert.That (_edges, Is.EqualTo (new[] {
			(start, false), (start + 9 * 32, true),
			(start + Frame, false), (start + Frame + 32, true), (start + Frame + 64, false), (start + Frame + 10 * 32, true),
		}));
	}

	[Test (Description = "USART: with nothing listening to the port TXD stays at the idle level, and a transmitter disabled during a frame lets go of TXD when the frame ends")]
	public void Usart_Transmit_NoListenerAndDisableDuringFrame ()
	{
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UDR0, 0x00);
		// The frame starts on the first tick of txclk, 32 cycles after the UBRR0L write ("A clock is generated each time the
		// counter reaches zero", Internal Clock Generation)
		Run (32 + 32);
		Assert.That (Cpu.Mmio.Data[PIND] & (1 << TXD), Is.Not.Zero, "no per-bit events without a listener");

		Cpu.WriteData (UCSR0B, 0);
		Assert.That (_portD.GetPinState (TXD), Is.EqualTo (PinState.High), "the frame still goes out");
		Run (10 * 32 - 33);
		Assert.That (_portD.GetPinState (TXD), Is.EqualTo (PinState.High));
		Run (1);
		Assert.That (_portD.GetPinState (TXD), Is.EqualTo (PinState.Input));
	}

	[Test (Description = "USART: a stopped clock (PRUSART0) holds the frame on TXD where it is, and it carries on when the clock runs again")]
	public void Usart_Transmit_FrozenByItsClock ()
	{
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0B, TXEN);
		Record (_portD, TXD);
		Run (10);
		// "The Transmitter divides the baud rate generator clock output by 2, 8 or 16" (Internal Clock Generation): the frame
		// starts on the next tick of txclk, every 32 cycles from the UBRR0L write at cycle 0
		var start = Cpu.Cycles + 22;

		Cpu.WriteData (UDR0, 0x01); // wire: 0 1 0000000 1
		Run (22 + 40);
		_usart.ClockGate.PowerReduced = true;
		Run (1000);
		_usart.ClockGate.PowerReduced = false;
		Run (400);

		Assert.That (_edges, Is.EqualTo (new[] { (start, false), (start + 32, true), (start + 1000 + 64, false), (start + 1000 + 288, true) }));
	}

	[Test (Description = "USART: a frame driven on RXD lands in UDR; RXC rises on sample 10 of 16 of the stop bit")]
	public void Usart_Receive_FrameFromRxd ()
	{
		Cpu.WriteData (UBRR0L, 1); // a sample every 2 cycles, 32 per bit
		Cpu.WriteData (UCSR0B, RXEN);
		_portD.SetPinValue (RXD, true);
		Run (5);
		var start = Cpu.Cycles + 1;

		// Up to one cycle before sample 10 of the stop bit (frame cycle 9 * 32 + 18)
		Drive (_portD, RXD, start, 32, Frame (0xA5), extraCycles: -(32 - 17));
		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero);
		Run (1);
		Assert.That (Cpu.Cycles, Is.EqualTo (start + 9 * 32 + 18));
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | FE | UPE), Is.EqualTo (RXC));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0xA5));
		Assert.That (_usart.RxBusy, Is.False);
	}

	[TestCase (46, 48, 0x00, Description = "USART: one high sample of three (sample 8) does not change a data bit")]
	[TestCase (46, 50, 0x01, Description = "USART: two high samples of three (samples 8 and 9) make a data bit one")]
	[TestCase (48, 52, 0x01, Description = "USART: samples 9 and 10 high make a data bit one")]
	[TestCase (44, 46, 0x00, Description = "USART: a glitch before sample 8 is not seen")]
	[TestCase (50, 52, 0x00, Description = "USART: a glitch on sample 10 alone is outvoted")]
	public void Usart_Receive_MajorityOfThreeSamples (int glitchStart, int glitchEnd, int expected)
	{
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0B, RXEN);
		_portD.SetPinValue (RXD, true);
		Run (5);
		var start = Cpu.Cycles + 1;

		// Byte 0x00: bit 0 spans frame cycles 32 to 63, its samples 8, 9 and 10 fall on 46, 48 and 50
		var levels = new int[11 * 32];
		Array.Fill (levels, 1, 9 * 32, 2 * 32);
		for (var c = glitchStart; c < glitchEnd; c++) levels[c] = 1;
		Drive (_portD, RXD, start, 1, levels);

		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | FE), Is.EqualTo (RXC));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (expected));
	}

	[TestCase (14, false, Description = "USART: a start bit low on samples 1 to 7 only is rejected as noise")]
	[TestCase (16, false, Description = "USART: a start bit low up to sample 8 only is rejected as noise")]
	[TestCase (18, true, Description = "USART: a start bit low on samples 8 and 9 is accepted")]
	public void Usart_Receive_StartBitNoiseRejection (int lowCycles, bool accepted)
	{
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0B, RXEN);
		_portD.SetPinValue (RXD, true);
		Run (5);

		var levels = new int[400];
		Array.Fill (levels, 1);
		Array.Fill (levels, 0, 0, lowCycles);
		Drive (_portD, RXD, Cpu.Cycles + 1, 1, levels);

		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.EqualTo (accepted ? RXC : 0));
		if (accepted) Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0xFF));
		Assert.That (_usart.RxBusy, Is.False);

		// The receiver looks for the next falling edge
		Drive (_portD, RXD, Cpu.Cycles + 1, 32, Frame (0x3C));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x3C));
	}

	[Test (Description = "USART: with U2X the receiver votes on samples 4, 5 and 6 of 8, and RXC rises on sample 6 of the stop bit")]
	public void Usart_Receive_DoubleSpeedSamples ()
	{
		Cpu.WriteData (UCSR0A, U2X);
		Cpu.WriteData (UBRR0L, 1); // a sample every 2 cycles, 16 per bit
		Cpu.WriteData (UCSR0B, RXEN);
		_portD.SetPinValue (RXD, true);
		Run (5);
		var start = Cpu.Cycles + 1;

		// Byte 0x00 with bit 0 high on its samples 4 and 5 only (frame cycles 22 and 24)
		var levels = new int[9 * 16 + 9];
		Array.Fill (levels, 1, 9 * 16, 9);
		levels[22] = levels[23] = levels[24] = levels[25] = 1;
		Drive (_portD, RXD, start, 1, levels);
		Assert.That (Cpu.Cycles, Is.EqualTo (start + 9 * 16 + 9));
		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero, "one cycle before sample 6 of the stop bit");
		Run (1);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.EqualTo (RXC));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x01));
	}

	[Test (Description = "USART: a low stop bit sets FE and a wrong parity bit sets UPE, and the frame is still received")]
	public void Usart_Receive_FrameAndParityErrors ()
	{
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0C, UCSZ_8BIT | UPM1 | UPM0); // odd parity
		Cpu.WriteData (UCSR0B, RXEN);
		_portD.SetPinValue (RXD, true);
		Run (5);

		Drive (_portD, RXD, Cpu.Cycles + 1, 32, Frame (0x03, parity: 1, stop: 0), extraCycles: 64);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | FE | UPE), Is.EqualTo (RXC | FE));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x03));

		Drive (_portD, RXD, Cpu.Cycles + 1, 32, Frame (0x03, parity: 0));
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | FE | UPE), Is.EqualTo (RXC | UPE));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x03));
	}

	[Test (Description = "USART: clearing RXEN during a frame on RXD drops it")]
	public void Usart_Receive_DisabledDuringFrame ()
	{
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0B, RXEN);
		_portD.SetPinValue (RXD, true);
		Run (5);

		Drive (_portD, RXD, Cpu.Cycles + 1, 32, Frame (0x42)[..4]);
		Cpu.WriteData (UCSR0B, 0);
		Assert.That (_usart.RxBusy, Is.False);
		Cpu.WriteData (UCSR0B, RXEN);
		Drive (_portD, RXD, Cpu.Cycles + 1, 32, [1, 1, 1, 1, 1, 1, 1, 1]);

		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero);
	}

	[TestCase (16, true, Description = "USART: two chips talk through TXD and RXD forwarded by pin listeners at 115200 baud")]
	[TestCase (103, false, Description = "USART: two chips talk through TXD and RXD forwarded by pin listeners at 9600 baud")]
	public void Usart_TwoChips_TalkThroughThePins (int ubrr, bool doubleSpeed)
	{
		var a = new Chip ();
		var b = new Chip ();
		var forceLowB = false;
		var txdA = true;
		a.Port.AddListener ((value, _) => {
			txdA = (value & (1 << TXD)) != 0;
			if (!forceLowB) b.Port.SetPinValue (RXD, txdA);
		});
		b.Port.AddListener ((value, _) => a.Port.SetPinValue (RXD, (value & (1 << TXD)) != 0));
		foreach (var chip in new[] { a, b }) {
			chip.Cpu.WriteData (UCSR0A, (byte)(doubleSpeed ? U2X : 0));
			chip.Cpu.WriteData (UBRR0L, (byte)ubrr);
			chip.Cpu.WriteData (UCSR0C, UCSZ_8BIT | UPM1); // even parity
			chip.Cpu.WriteData (UCSR0B, TXEN | RXEN);
		}

		byte[] fromA = [0x55, 0xA3, 0x01, 0x7E, 0xC4];
		byte[] fromB = [0x12, 0x80, 0xFF];
		var bitCycles = (ubrr + 1) * (doubleSpeed ? 8 : 16);
		var frameCycles = 11 * bitCycles;
		// The first frame starts on the first tick of txclk after the UDR0 write of cycle 1: one bit after the UBRR0L write
		// ("The Transmitter divides the baud rate generator clock output by 2, 8 or 16", Internal Clock Generation)
		var firstFrame = a.Cpu.Cycles + (ulong)bitCycles;
		// The test forces the middle half of a bit low: the parity bit of 0x01 (a one) and the stop bit of 0x7E
		(ulong From, ulong To) Window (int frame, int bit) => (
			firstFrame + (ulong)(frame * frameCycles + bit * bitCycles + bitCycles / 4),
			firstFrame + (ulong)(frame * frameCycles + (bit + 1) * bitCycles - bitCycles / 4));
		var windows = new[] { Window (2, 9), Window (3, 10) };
		int sentA = 0, sentB = 0;
		var end = firstFrame + (ulong)((fromA.Length + 2) * frameCycles);
		while (a.Cpu.Cycles < end) {
			foreach (var chip in new[] { a, b }) {
				chip.Cpu.Cycles++;
				chip.Cpu.Tick ();
			}
			var inWindow = windows.Any (w => a.Cpu.Cycles >= w.From && a.Cpu.Cycles < w.To);
			if (inWindow != forceLowB) {
				forceLowB = inWindow;
				b.Port.SetPinValue (RXD, !forceLowB && txdA);
			}
			if (sentA < fromA.Length && (a.Cpu.Mmio.Data[UCSR0A] & UDRE) != 0) a.Cpu.WriteData (UDR0, fromA[sentA++]);
			if (sentB < fromB.Length && (b.Cpu.Mmio.Data[UCSR0A] & UDRE) != 0) b.Cpu.WriteData (UDR0, fromB[sentB++]);
			a.Poll ();
			b.Poll ();
		}

		Assert.That (b.Received, Is.EqualTo (new[] { (0x55, 0), (0xA3, 0), (0x01, UPE), (0x7E, FE), (0xC4, 0) }));
		Assert.That (a.Received, Is.EqualTo (fromB.Select (x => ((int)x, 0)).ToArray ()));
	}

	[TestCase (0, 0, Description = "USART: a sender 5.05 % fast, seen on a sample of the receiver as it falls, still gets its stop bit through")]
	[TestCase (50, FE, Description = "USART: a sender 5.05 % fast, its start bit seen 54 cycles late on the next sample, has its stop bit read in the next start bit (Rfast 104.58 %)")]
	public void Usart_Receive_StartBitSeenOnTheSampleGrid (int phase, int errors)
	{
		Cpu.WriteData (UBRR0L, 103); // a sample every 104 cycles from this write
		var grid = Cpu.Cycles;
		Cpu.WriteData (UCSR0B, RXEN);
		_portD.SetPinValue (RXD, true);

		// The sender at UBRR 98, 1584 cycles a bit, sends 0x55 and starts its next frame right away
		Drive (_portD, RXD, grid + 10 * 104 + (ulong)phase, 1584, [.. Frame (0x55), 0, 0]);

		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | FE), Is.EqualTo (RXC | errors));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x55));
	}

	[TestCase (0, Description = "USART: a sender at the same baud rate is received cleanly with its start bit 0 cycles after a sample of the receiver")]
	[TestCase (1, Description = "USART: a sender at the same baud rate is received cleanly with its start bit 1 cycles after a sample of the receiver")]
	[TestCase (52, Description = "USART: a sender at the same baud rate is received cleanly with its start bit 52 cycles after a sample of the receiver")]
	[TestCase (103, Description = "USART: a sender at the same baud rate is received cleanly with its start bit 103 cycles after a sample of the receiver")]
	public void Usart_Receive_SameBaudRateAtEveryPhase (int phase)
	{
		Cpu.WriteData (UBRR0L, 103);
		var grid = Cpu.Cycles;
		Cpu.WriteData (UCSR0B, RXEN);
		_portD.SetPinValue (RXD, true);

		Drive (_portD, RXD, grid + 10 * 104 + (ulong)phase, 1664, [.. Frame (0x55), .. Frame (0xA3), 1]);

		// Both frames wait in the two-level receive buffer
		var received = new List<(int, int)> ();
		while ((Cpu.Mmio.Data[UCSR0A] & RXC) != 0) {
			var status = Cpu.Mmio.Data[UCSR0A] & (FE | UPE);
			received.Add ((Cpu.ReadData (UDR0), status));
		}
		Assert.That (received, Is.EqualTo (new[] { (0x55, 0), (0xA3, 0) }));
	}

	private sealed class Chip
	{
		public readonly AVR8Sharp.Core.Cpu Cpu = new (new ushort[512], 2048);
		public readonly GpioPort Port;
		public readonly List<(int Data, int Errors)> Received = new ();

		public Chip ()
		{
			Port = new GpioPort (Cpu, GpioPort.PortDConfig);
			_ = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
			Port.SetPinValue (RXD, true);
		}

		public void Poll ()
		{
			var status = Cpu.Mmio.Data[UCSR0A];
			if ((status & RXC) == 0) return;
			Received.Add ((Cpu.ReadData (UDR0), status & (FE | UPE)));
		}
	}

	// ── SPI ──────────────────────────────────────────────────────────────────

	[Test (Description = "SPI master: MISO is an input whatever DDRB4 holds, MOSI and SCK follow DDRB, SCK idles at CPOL")]
	public void Spi_Master_PinDirections ()
	{
		Cpu.WriteData (DDRB, (1 << MISO) | (1 << MOSI));
		Cpu.WriteData (SPCR, SPE | MSTR | CPOL);

		Assert.That (_portB.GetPinState (MISO), Is.EqualTo (PinState.Input));
		Assert.That (_portB.GetPinState (MOSI), Is.EqualTo (PinState.Low));
		Assert.That (_portB.GetPinState (SCK), Is.EqualTo (PinState.Input), "SCK follows DDRB5");

		Cpu.WriteData (DDRB, (1 << MISO) | (1 << MOSI) | (1 << SCK) | (1 << SS));
		Assert.That (_portB.GetPinState (SCK), Is.EqualTo (PinState.High), "idle at CPOL = 1");
		Assert.That (_portB.GetPinState (SS), Is.EqualTo (PinState.Low), "SS is a general output: PORTB2");

		Cpu.WriteData (SPCR, SPE | MSTR);
		Assert.That (_portB.GetPinState (SCK), Is.EqualTo (PinState.Low), "idle at CPOL = 0");

		Cpu.WriteData (SPCR, 0);
		Assert.That (_portB.GetPinState (MISO), Is.EqualTo (PinState.Low), "back to DDRB4 and PORTB4");
	}

	[Test (Description = "SPI slave: MOSI, SCK and SS are inputs; MISO follows DDRB4 while SS is low and is an input while SS is high")]
	public void Spi_Slave_PinDirections ()
	{
		Cpu.WriteData (DDRB, 0x3c);
		_portB.SetPinValue (SS, true);
		Cpu.WriteData (SPCR, SPE);

		Assert.That (_portB.GetPinState (MOSI), Is.EqualTo (PinState.Input));
		Assert.That (_portB.GetPinState (SCK), Is.EqualTo (PinState.Input));
		Assert.That (_portB.GetPinState (SS), Is.EqualTo (PinState.Input));
		Assert.That (_portB.GetPinState (MISO), Is.EqualTo (PinState.Input));

		_portB.SetPinValue (SS, false);
		Assert.That (_portB.GetPinState (MISO), Is.EqualTo (PinState.Low));

		Cpu.WriteData (DDRB, 0x2c);
		Assert.That (_portB.GetPinState (MISO), Is.EqualTo (PinState.Input), "DDRB4 clear");
	}

	[Test (Description = "SPI master, mode 0: MOSI is set up at the SPDR write, SCK rises in mid-bit and falls at its end, SPIF after eight periods")]
	public void Spi_Master_Mode0_EdgesAtTheClockRate ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI) | (1 << SS));
		Cpu.WriteData (SPCR, SPE | MSTR); // f/4: 4 cycles per bit
		var mosiAtRise = new List<bool> ();
		_portB.AddListener ((value, previous) => {
			if (((value ^ previous) & (1 << SCK)) == 0) return;
			_edges.Add ((Cpu.Cycles, (value & (1 << SCK)) != 0));
			if ((value & (1 << SCK)) != 0) mosiAtRise.Add ((value & (1 << MOSI)) != 0);
		});
		Run (3);
		var start = Cpu.Cycles;

		Cpu.WriteData (SPDR, 0xA5);
		Assert.That (_portB.GetPinState (MOSI), Is.EqualTo (PinState.High), "bit 7 before the first edge");
		Run (31);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.Zero);
		Run (1);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF));

		var expected = Enumerable.Range (0, 8).SelectMany (i => new[] { (start + (ulong)(4 * i + 2), true), (start + (ulong)(4 * i + 4), false) });
		Assert.That (_edges, Is.EqualTo (expected));
		Assert.That (mosiAtRise, Is.EqualTo (new[] { true, false, true, false, false, true, false, true }));
		Assert.That (Cpu.Mmio.Data[SPDR], Is.EqualTo (0x00), "no device: shifted in from a floating MISO");
	}

	[Test (Description = "SPI master, mode 3, LSB first: SCK idles high, falls at the SPDR write and rises in mid-bit, SPIF half a period after the last edge")]
	public void Spi_Master_Mode3_LsbFirst ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI) | (1 << SS));
		Record (_portB, SCK);
		Cpu.WriteData (SPCR, SPE | MSTR | CPOL | CPHA | DORD);
		Assert.That (_edges, Is.EqualTo (new[] { (Cpu.Cycles, true) }), "SCK goes to its idle level");
		_edges.Clear ();
		_spi.OnTransfer = _ => 0x3C;
		var mosiAtRise = new List<bool> ();
		_portB.AddListener ((value, previous) => {
			if (((value ^ previous) & (1 << SCK)) != 0 && (value & (1 << SCK)) != 0) mosiAtRise.Add ((value & (1 << MOSI)) != 0);
		});
		Run (3);
		var start = Cpu.Cycles;

		Cpu.WriteData (SPDR, 0x35);
		Run (31);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.Zero);
		Run (1);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF));

		var expected = Enumerable.Range (0, 8).SelectMany (i => new[] { (start + (ulong)(4 * i), false), (start + (ulong)(4 * i + 2), true) });
		Assert.That (_edges, Is.EqualTo (expected));
		Assert.That (mosiAtRise, Is.EqualTo (new[] { true, false, true, false, true, true, false, false }));
		Assert.That (Cpu.Mmio.Data[SPDR], Is.EqualTo (0x3C), "the byte-level device answers");
	}

	[Test (Description = "SPI master without a byte-level device: the byte is shifted in from MISO on the sampling edges")]
	public void Spi_Master_ShiftsInFromMiso ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI) | (1 << SS));
		Cpu.WriteData (SPCR, SPE | MSTR | SPR0);
		const int reply = 0x96;
		var bit = 0;
		_portB.SetPinValue (MISO, (reply & 0x80) != 0);
		// The device sets up its next bit on the trailing (falling) edge
		_portB.AddListener ((value, previous) => {
			if (((value ^ previous) & (1 << SCK)) != 0 && (value & (1 << SCK)) == 0 && ++bit < 8)
				_portB.SetPinValue (MISO, (reply & (0x80 >> bit)) != 0);
		});

		Cpu.WriteData (SPDR, 0x00);
		Run (_spi.TransferCycles);

		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF));
		Assert.That (Cpu.Mmio.Data[SPDR], Is.EqualTo (reply));
	}

	[Test (Description = "SPI master with a byte-level device and nothing listening to the port: one event per byte, SCK stays idle")]
	public void Spi_Master_NotObserved_OneEventPerByte ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI) | (1 << SS));
		Cpu.WriteData (SPCR, SPE | MSTR);
		_spi.OnTransfer = _ => 0x42;

		Cpu.WriteData (SPDR, 0x11);
		Run (2);
		Assert.That (Cpu.Mmio.Data[PINB] & (1 << SCK), Is.Zero);
		Run (_spi.TransferCycles - 3);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.Zero);
		Run (1);

		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF));
		Assert.That (Cpu.Mmio.Data[SPDR], Is.EqualTo (0x42));
	}

	[Test (Description = "SPI master: a stopped clock (PRSPI) holds SCK where it is, and the byte carries on when the clock runs again")]
	public void Spi_Master_FrozenByItsClock ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI) | (1 << SS));
		Cpu.WriteData (SPCR, SPE | MSTR);
		Record (_portB, SCK);
		Run (3);
		var start = Cpu.Cycles;

		Cpu.WriteData (SPDR, 0xFF);
		Run (3);
		_spi.ClockGate.PowerReduced = true;
		Run (100);
		_spi.ClockGate.PowerReduced = false;
		Run (29);

		Assert.That (_edges[0], Is.EqualTo ((start + 2, true)));
		Assert.That (_edges[1], Is.EqualTo ((start + 100 + 4, false)));
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF));
		Assert.That (_edges[^1], Is.EqualTo ((start + 100 + 32, false)));
	}

	[Test (Description = "SPI master: SS as an input driven low clears MSTR and sets SPIF, also during a transfer, which is dropped")]
	public void Spi_Master_ModeFault ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI));
		_portB.SetPinValue (SS, true);
		Cpu.WriteData (SPCR, SPE | MSTR);
		Cpu.WriteData (SPDR, 0x55);
		Run (5);

		_portB.SetPinValue (SS, false);

		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.Zero);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF));
		Assert.That (_portB.GetPinState (SCK), Is.EqualTo (PinState.Input), "a slave: SCK and MOSI become inputs");
		Assert.That (_portB.GetPinState (MOSI), Is.EqualTo (PinState.Input));
		Cpu.ReadData (SPSR);
		Cpu.ReadData (SPDR);
		Run (_spi.TransferCycles);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.Zero, "the dropped transfer does not complete");

		// Setting MSTR again while SS is held low faults again at once
		Cpu.WriteData (SPCR, SPE | MSTR);
		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.Zero);
	}

	[Test (Description = "SPI master: SS as an output, or an input nothing drives, does not affect the SPI")]
	public void Spi_Master_NoModeFault ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI) | (1 << SS));
		Cpu.WriteData (SPCR, SPE | MSTR);
		_portB.SetPinValue (SS, false);
		Cpu.WriteData (PORTB, 0);
		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.EqualTo (MSTR));

		_portB.ReleasePin (SS);
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI));
		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.EqualTo (MSTR), "floating, not driven low");
	}

	[Test (Description = "SPI slave on the pins: with SS low, SCK edges from outside shift MOSI in and MISO out, SPIF after eight bits, and a high SS drops a partial byte")]
	public void Spi_Slave_ClockedFromThePins ()
	{
		Cpu.WriteData (DDRB, 1 << MISO);
		_portB.SetPinValue (SS, true);
		_portB.SetPinValue (SCK, false);
		var selects = new List<byte> ();
		_spi.OnSlaveSelect = level => selects.Add (level);
		Cpu.WriteData (SPCR, SPE | SPIE);
		Cpu.WriteData (SPDR, 0xC3);

		int Exchange (int mosi, int bits = 8)
		{
			var miso = 0;
			for (var i = 0; i < bits; i++) {
				_portB.SetPinValue (MOSI, (mosi & (0x80 >> i)) != 0);
				if ((Cpu.Mmio.Data[PINB] & (1 << MISO)) != 0) miso |= 0x80 >> i;
				_portB.SetPinValue (SCK, true); // leading edge: sample
				_portB.SetPinValue (SCK, false); // trailing edge: set up
			}
			return miso;
		}

		_portB.SetPinValue (SS, false);
		Assert.That (Exchange (0x5A, 7), Is.EqualTo (0xC2));
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.Zero);
		Exchange (0, 1);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF));
		Assert.That (Cpu.Mmio.Data[SPDR], Is.EqualTo (0x5A));

		Exchange (0xFF, 3);
		_portB.SetPinValue (SS, true);
		Assert.That (_portB.GetPinState (MISO), Is.EqualTo (PinState.Input), "MISO released");
		_portB.SetPinValue (SS, false);
		Assert.That (Exchange (0x11), Is.EqualTo (0x5A), "the byte received before, as the byte-level slave sends");
		Assert.That (Cpu.Mmio.Data[SPDR], Is.EqualTo (0x11), "the three bits before SS went high were dropped");
		Assert.That (selects, Is.EqualTo (new byte[] { 0, 1, 0 }));

		_portB.SetPinValue (SS, true);
		Assert.That (Exchange (0x22), Is.Zero, "a deselected slave ignores the clock");
		Assert.That (Cpu.Mmio.Data[SPDR], Is.EqualTo (0x11));
	}

	[Test (Description = "SPI slave: an SPDR write while a byte is partly shifted is refused and sets WCOL, which the SPSR-then-SPDR sequence clears")]
	public void Spi_Slave_WriteDuringTransferSetsWcol ()
	{
		const int WCOL = 0x40;
		Cpu.WriteData (DDRB, 1 << MISO);
		_portB.SetPinValue (SCK, false);
		_portB.SetPinValue (MOSI, false);
		_portB.SetPinValue (SS, false);
		Cpu.WriteData (SPCR, SPE);
		Cpu.WriteData (SPDR, 0xF0);
		var miso = 0;
		for (var i = 0; i < 8; i++) {
			if (i == 4) Cpu.WriteData (SPDR, 0x0F);
			if ((Cpu.Mmio.Data[PINB] & (1 << MISO)) != 0) miso |= 0x80 >> i;
			_portB.SetPinValue (SCK, true);
			_portB.SetPinValue (SCK, false);
		}

		Assert.That (miso, Is.EqualTo (0xF0), "the byte being shifted out is not changed");
		Assert.That (Cpu.Mmio.Data[SPSR] & (SPIF | WCOL), Is.EqualTo (SPIF | WCOL));
		Cpu.ReadData (SPSR);
		Cpu.ReadData (SPDR);
		Assert.That (Cpu.Mmio.Data[SPSR] & (SPIF | WCOL), Is.Zero);
		Cpu.WriteData (SPDR, 0x3C);
		Assert.That (Cpu.Mmio.Data[SPSR] & WCOL, Is.Zero, "between bytes the write is taken");
		Assert.That (Cpu.Mmio.Data[PINB] & (1 << MISO), Is.Zero, "bit 7 of 0x3C on MISO");
	}

	[Test (Description = "SPI: a configuration without pins leaves SS, SCK, MOSI and MISO to DDRB and PORTB")]
	public void Spi_ConfigWithoutPins_LeavesThePortAlone ()
	{
		var cpu = new AVR8Sharp.Core.Cpu (new ushort[512], 2048);
		var port = new GpioPort (cpu, GpioPort.PortBConfig);
		_ = new SpiPeripheral (cpu, new SpiConfig { SpiInterrupt = 0x22, SPCR = 0x4c, SPSR = 0x4d, SPDR = 0x4e }, DefaultFreq);

		cpu.WriteData (DDRB, 1 << MISO);
		cpu.WriteData (SPCR, SPE | MSTR | CPOL);

		Assert.That (port.GetPinState (MISO), Is.EqualTo (PinState.Low));
		Assert.That (cpu.Mmio.Data[SPCR] & MSTR, Is.EqualTo (MSTR));
	}

	// ── Open drain ───────────────────────────────────────────────────────────

	[Test (Description = "Open drain: a high output that releases the line reads what the bus holds, high from the pull-up or low from a device that pulls it")]
	public void OpenDrain_ReleasedOutputReadsTheBus ()
	{
		Cpu.WriteData (DDRB, 1 << 0);
		Cpu.WriteData (PORTB, 1 << 0);
		var levels = new List<bool> ();
		_portB.AddPinInputListener (0, levels.Add);
		_portB.OpenCollector = 1 << 0;
		_portB.SetPinValue (0, false);

		Assert.That (Cpu.Mmio.Data[PINB] & 1, Is.Zero, "another device pulls the line low");
		Assert.That (_portB.GetPinState (0), Is.EqualTo (PinState.Input), "released, no pull-up of its own");
		_portB.ReleasePin (0);
		Assert.That (Cpu.Mmio.Data[PINB] & 1, Is.EqualTo (1), "the bus pull-up");
		Cpu.WriteData (PORTB, 0);
		Assert.That (Cpu.Mmio.Data[PINB] & 1, Is.Zero, "pulling low itself");
		Assert.That (_portB.GetPinState (0), Is.EqualTo (PinState.Low));
		_portB.SetPinValue (0, true);
		Assert.That (Cpu.Mmio.Data[PINB] & 1, Is.Zero, "a wired AND: low wins");
		Assert.That (levels, Is.EqualTo (new[] { false, true, false }));
	}

	// ── MCUCR ────────────────────────────────────────────────────────────────

	[TestCase (true, Description = "MCUCR: the port stores PUD alone, so a hook registered after it that keeps bits 1:0 itself wins them")]
	[TestCase (false, Description = "MCUCR: the port stores PUD alone, so a hook registered before it that keeps bits 1:0 itself wins them")]
	public void Mcucr_PortWritesOnlyPud (bool ownerAfterPort)
	{
		const ushort MCUCR = 0x55;
		const int PUD = 0x10;
		var cpu = new AVR8Sharp.Core.Cpu (new ushort[512], 2048);
		bool Owner (byte value, byte oldValue, ushort address, byte mask)
		{
			// Keeps bit 0 as written and bit 1 always clear, and vetoes the default write
			cpu.Mmio.Data[address] = (byte)((cpu.Mmio.Data[address] & ~0x03) | (value & 0x01));
			return true;
		}
		if (!ownerAfterPort) cpu.Mmio.RegisterWrite (MCUCR, Owner);
		var port = new GpioPort (cpu, GpioPort.PortBConfig);
		if (ownerAfterPort) cpu.Mmio.RegisterWrite (MCUCR, Owner);
		cpu.WriteData (PORTB, 1);

		cpu.WriteData (MCUCR, PUD | 0x03);

		Assert.That (cpu.Mmio.Data[MCUCR], Is.EqualTo (PUD | 0x01));
		Assert.That (cpu.Mmio.Data[PINB] & 1, Is.Zero, "the pull-up is disabled");
		cpu.WriteData (MCUCR, 0x02);
		Assert.That (cpu.Mmio.Data[MCUCR], Is.Zero);
		Assert.That (cpu.Mmio.Data[PINB] & 1, Is.EqualTo (1));
	}

	// ── Allocations ──────────────────────────────────────────────────────────

	[Test (Description = "Allocations: TXD bit by bit with a listener, and a frame received from RXD, do not allocate")]
	public void Usart_PinFrames_DoNotAllocate ()
	{
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0B, TXEN | RXEN);
		var edges = 0;
		_portD.AddListener ((_, _) => edges++);
		_portD.SetPinValue (RXD, true);
		var frame = Frame (0x5A);
		var received = 0;

		Allocations.AssertNoAllocations (() => {
			Cpu.WriteData (UDR0, 0x55);
			Drive (_portD, RXD, Cpu.Cycles + 1, 32, frame, extraCycles: 32);
			if (Cpu.ReadData (UDR0) == 0x5A) received++;
		});

		Assert.That (received, Is.EqualTo (1064));
		Assert.That (edges, Is.EqualTo (10 * 1064), "ten edges for a frame of 0x55");
	}

	[Test (Description = "Allocations: an SPI master byte bit by bit and a slave byte clocked on the pins do not allocate")]
	public void Spi_PinTransfers_DoNotAllocate ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI) | (1 << SS));
		Cpu.WriteData (SPCR, SPE | MSTR);
		var edges = 0;
		_portB.AddListener ((_, _) => edges++);
		Allocations.AssertNoAllocations (() => {
			Cpu.WriteData (SPDR, 0x5A);
			Run (_spi.TransferCycles);
		});
		Assert.That (edges, Is.GreaterThanOrEqualTo (16 * 1064));

		Cpu.WriteData (DDRB, 1 << MISO);
		Cpu.WriteData (SPCR, SPE);
		_portB.SetPinValue (SS, false);
		var bytes = 0;
		_spi.OnSlaveTransfer = _ => bytes++;
		Allocations.AssertNoAllocations (() => {
			for (var i = 0; i < 8; i++) {
				_portB.SetPinValue (MOSI, (i & 1) != 0);
				_portB.SetPinValue (SCK, true);
				_portB.SetPinValue (SCK, false);
			}
		});
		Assert.That (bytes, Is.EqualTo (1064));
	}
}
