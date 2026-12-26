using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Register writes of the serial peripherals made by firmware, against the cycle the instruction makes them in
/// (ATmega328P datasheet, Data Memory Access Times, Figure 8-4: "The internal data SRAM access is performed in two clkCPU
/// cycles", the write in the second). OUT writes in its only cycle; STS, which writes in its second, placed one cycle
/// earlier writes on the same cycle, and the peripheral must not tell them apart.
/// </summary>
[TestFixture]
public class SerialStoreCycle
{
	const int DDRB = 0x24;
	const int PORTB = 0x25;
	const int SPCR = 0x4c;
	const int SPSR = 0x4d;
	const int SPDR = 0x4e;
	const byte SS = 2, MOSI = 3, MISO = 4, SCK = 5;

	static ushort Ldi (int d, int k) => (ushort)(0xE000 | ((k & 0xF0) << 4) | ((d - 16) << 4) | (k & 0x0F));
	static ushort Out (int dataAddress, int r)
	{
		var a = dataAddress - 0x20;
		return (ushort)(0xB800 | ((a & 0x30) << 5) | (r << 4) | (a & 0x0F));
	}
	static ushort[] Sts (int dataAddress, int r) => [(ushort)(0x9200 | (r << 4)), (ushort)dataAddress];

	// LDI r16..r18, then SPSR, SPCR and SPDR written by NOP + OUT or by STS, then a NOP sled
	static ushort[] Program (bool sts, int spsr, int spcr, int data)
	{
		var words = new List<ushort> { Ldi (16, spsr), Ldi (17, spcr), Ldi (18, data) };
		foreach (var (address, r) in new[] { (SPSR, 16), (SPCR, 17), (SPDR, 18) }) {
			if (sts) words.AddRange (Sts (address, r));
			else words.AddRange ([0x0000, Out (address, r)]);
		}
		var flash = new ushort[16384]; // a sled longer than the run: the program does not start again
		words.CopyTo (flash);
		return flash;
	}

	static IInstructionDecoder Decoder (string name) => name switch {
		"native" => new NativeLutDecoder (),
		"lut" => new LutDecoder (),
		_ => new SwitchDecoder (),
	};

	// The pins' edges, the cycle SPIF rises and the byte received, over 3000 cycles
	static (List<(ulong, char, bool)> Edges, ulong Spif, byte Received) Trace (bool sts, bool master, int spcr, int spsr, string decoder)
	{
		var cpu = new AvrCpu (Program (sts, spsr, spcr, 0x96), 8192);
		var port = new GpioPort (cpu, GpioPort.PortBConfig);
		_ = new SpiPeripheral (cpu, SpiPeripheral.SpiConfig, 16_000_000);
		var edges = new List<(ulong, char, bool)> ();
		if (master) {
			cpu.WriteData (DDRB, (1 << SS) | (1 << MOSI) | (1 << SCK));
			cpu.WriteData (PORTB, 1 << SS);
			port.SetPinValue (MISO, false);
			port.AddPinInputListener (SCK, l => edges.Add ((cpu.EventCycle, 'C', l)));
			port.AddPinInputListener (MOSI, l => edges.Add ((cpu.EventCycle, 'D', l)));
		} else {
			cpu.WriteData (DDRB, 1 << MISO);
			port.SetPinValue (SS, false);
			var cpol = (spcr & 0x08) != 0;
			port.SetPinValue (SCK, cpol);
			port.SetPinValue (MOSI, false);
			port.AddPinInputListener (MISO, l => edges.Add ((cpu.EventCycle, 'Q', l)));
			// An external master: SCK every 8 cycles from cycle 40, MOSI 0xA5 changed 2 cycles before each leading edge
			var levels = new List<(ulong Cycle, byte Pin, bool Level)> ();
			for (var e = 0; e < 16; e++) levels.Add ((40 + (ulong)(8 * e), SCK, ((e & 1) == 0) != cpol));
			for (var b = 0; b < 8; b++) levels.Add ((38 + (ulong)(16 * b), MOSI, ((0xA5 << b) & 0x80) != 0));
			foreach (var (cycle, pin, level) in levels.OrderBy (l => l.Cycle)) port.SetPinValue (pin, level, cycle);
		}
		var dec = Decoder (decoder);
		ulong spif = 0;
		while (cpu.Cycles < 3000) {
			if (spif == 0 && (cpu.Mmio.Data[SPSR] & 0x80) != 0) spif = cpu.Cycles;
			dec.Decode (cpu);
			cpu.Tick ();
		}
		return (edges, spif, cpu.Mmio.Data[SPDR]);
	}

	static IEnumerable<TestCaseData> Cases ()
	{
		foreach (var decoder in new[] { "native", "lut", "switch" })
		foreach (var mode in new[] { 0, 1, 2, 3 }) {
			var modeBits = ((mode & 2) != 0 ? 0x08 : 0) | ((mode & 1) != 0 ? 0x04 : 0);
			yield return new TestCaseData (false, 0x40 | modeBits, 0, decoder).SetName ($"Slave_Mode{mode}_{decoder}");
			for (var spr = 0; spr < 4; spr++)
			foreach (var spi2x in new[] { 0, 1 })
				yield return new TestCaseData (true, 0x50 | modeBits | spr, spi2x, decoder).SetName ($"Master_Mode{mode}_Spr{spr}_X{spi2x}_{decoder}");
		}
	}

	[TestCaseSource (nameof (Cases))]
	public void SpiWrittenByOutOrBySts_SameCycle_SameBehaviour (bool master, int spcr, int spsr, string decoder)
	{
		var byOut = Trace (false, master, spcr, spsr, decoder);
		var bySts = Trace (true, master, spcr, spsr, decoder);
		Assert.Multiple (() => {
			Assert.That (bySts.Edges, Is.EqualTo (byOut.Edges), "SCK, MOSI or MISO edges");
			Assert.That (bySts.Spif, Is.EqualTo (byOut.Spif), "SPIF");
			Assert.That (bySts.Received, Is.EqualTo (byOut.Received), "the byte received");
			Assert.That (byOut.Spif, Is.Not.Zero, "a transfer took place");
			// Sixteen clock edges, after the move to the idle level when CPOL = 1 makes SCK high
			if (master) Assert.That (byOut.Edges.Count (e => e.Item2 == 'C'), Is.EqualTo (16 + ((spcr & 0x08) != 0 ? 1 : 0)));
			else Assert.That (byOut.Received, Is.EqualTo (0xA5));
		});
	}

	// ── USART and TWI: the first edge after an STS write, which writes in its second cycle ──

	const int UCSR0B = 0xc1, UBRR0L = 0xc4, UDR0 = 0xc6;

	// LDI r16, value, then `nops` NOPs, then STS address, r16: the STS begins at cycle 1 + nops and writes at 2 + nops
	static AvrCpu WithSts (int address, int value, int nops)
	{
		var flash = new ushort[1024];
		var words = new List<ushort> { Ldi (16, value) };
		for (var i = 0; i < nops; i++) words.Add (0x0000);
		words.AddRange (Sts (address, 16));
		words.CopyTo (flash);
		return new AvrCpu (flash, 8192);
	}

	// By the rule a write lands at the end of its cycle, where a clock event dated on the next cycle happens: txclk ticks
	// every 16 cycles at UBRR = 0 from the UBRR0L write by the host at 0 (16, 32, ...)
	[TestCase (13, 16UL, Description = "STS UDR0 written in cycle 15: it lands at 16, on the tick, which takes it")]
	[TestCase (14, 32UL, Description = "STS UDR0 written in cycle 16: it lands at 17, after the tick at 16, so the frame starts on the next one, 32")]
	[TestCase (15, 32UL, Description = "STS UDR0 written in cycle 17: the frame starts at 32")]
	public void Usart_FrameStartsOnTheFirstTickAtOrAfterTheStsWrite (int nops, ulong start)
	{
		var cpu = WithSts (UDR0, 0x55, nops);
		var usart = new UsartPeripheral (cpu, UsartPeripheral.Usart0Config, 16_000_000);
		cpu.WriteData (UBRR0L, 0);
		cpu.WriteData (UCSR0B, 0x08); // TXEN
		var starts = new List<ulong> ();
		usart.OnByteTransmit = _ => starts.Add (cpu.EventCycle);
		var dec = new NativeLutDecoder ();
		while (cpu.Cycles < 100) {
			dec.Decode (cpu);
			cpu.Tick ();
		}
		Assert.That (starts, Is.EqualTo (new[] { start }));
	}

	static ushort[] Lds (int d, int a) => [(ushort)(0x9000 | (d << 4)), (ushort)a];

	// LDI r16, 0 and LDI r17, 0x55 before the count starts, then STS UBRR0L (r16) written in cycle 9, STS UDR0 (r17)
	// written in cycle `udr` and LDS r18, UCSR0A reading in cycle `read`, NOPs between them
	static AvrCpu UbrrThenUdr (int udr, int read)
	{
		var words = new List<ushort> { Ldi (16, 0), Ldi (17, 0x55) };
		var cycle = 0;
		void At (int access, ushort[] instruction)
		{
			for (; cycle < access - 1; cycle++) words.Add (0x0000);
			words.AddRange (instruction);
			cycle = access + 1;
		}
		At (9, Sts (UBRR0L, 16));
		At (udr, Sts (UDR0, 17));
		At (read, Lds (18, 0xc0));
		var flash = new ushort[1024];
		words.CopyTo (flash);
		var cpu = new AvrCpu (flash, 8192);
		var dec = new NativeLutDecoder ();
		dec.Decode (cpu);
		dec.Decode (cpu);
		cpu.Cycles = 0;
		return cpu;
	}

	[TestCase (24, 26UL, Description = "UBRR0L written in cycle 9 lands at 10, where the down-counter is loaded: txclk ticks at 26, 42 ... A UDR0 write landing at 25 waits for 26")]
	[TestCase (25, 26UL, Description = "A UDR0 write landing at 26, on the tick, goes with it")]
	[TestCase (26, 42UL, Description = "A UDR0 write landing at 27 waits for 42")]
	public void Usart_TxclkCountsFromTheUbrrlLanding (int udr, ulong start)
	{
		var cpu = UbrrThenUdr (udr, udr + 30);
		var usart = new UsartPeripheral (cpu, UsartPeripheral.Usart0Config, 16_000_000);
		cpu.WriteData (UCSR0B, 0x08);
		var starts = new List<ulong> ();
		usart.OnByteTransmit = _ => starts.Add (cpu.EventCycle);
		var dec = new NativeLutDecoder ();
		while (cpu.Cycles < 100) {
			dec.Decode (cpu);
			cpu.Tick ();
		}
		Assert.That (starts, Is.EqualTo (new[] { start }));
	}

	[TestCase (25, 0, Description = "UDR0 written in cycle 20 waits for the tick at 26: LDS reading in cycle 25 sees UDRE clear")]
	[TestCase (26, 0x20, Description = "Reading in cycle 26, the tick: UDRE set")]
	[TestCase (27, 0x20, Description = "Reading in cycle 27: set")]
	public void Usart_UdreSetOnTheTickAfterTheLandings (int read, int udre)
	{
		var cpu = UbrrThenUdr (20, read);
		_ = new UsartPeripheral (cpu, UsartPeripheral.Usart0Config, 16_000_000);
		cpu.WriteData (UCSR0B, 0x08);
		var dec = new NativeLutDecoder ();
		while (cpu.Cycles < 60) {
			dec.Decode (cpu);
			cpu.Tick ();
		}
		Assert.That (cpu.Mmio.Data[18] & 0x20, Is.EqualTo (udre));
	}

	[TestCase (5, Description = "STS TWCR (TWINT | TWSTA | TWEN) begun at cycle 6: written in its second cycle, 7; the TWI acts on it the cycle after, and SDA falls at 8")]
	[TestCase (6, Description = "The same one cycle later: SDA falls at 9")]
	public void Twi_StartFollowsTheStsWrite (int nops)
	{
		const int TWCR = 0xbc;
		var cpu = WithSts (TWCR, 0xA4, nops);
		var port = new GpioPort (cpu, GpioPort.PortCConfig);
		_ = new TwiPeripheral (cpu, TwiPeripheral.TwiConfig, 16_000_000);
		port.SetPinValue (4, true);
		port.SetPinValue (5, true);
		var sdaFalls = new List<ulong> ();
		port.AddPinInputListener (4, l => { if (!l) sdaFalls.Add (cpu.EventCycle); });
		var dec = new NativeLutDecoder ();
		while (cpu.Cycles < 40) {
			dec.Decode (cpu);
			cpu.Tick ();
		}
		Assert.That (sdaFalls, Is.EqualTo (new[] { (ulong)(nops + 3) }));
	}
}
