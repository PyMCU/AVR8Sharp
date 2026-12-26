using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// What a serial peripheral does is a function of its own clock, of the cycles its registers are written in and of the
/// cycles its pins change in, not of the instructions that run meanwhile. The same set-up at cycle 0 and the same levels
/// dated from outside, with filler of each kind running after it, give the same pin edges (dated with Cpu.EventCycle),
/// the same callbacks on the same cycles and the same registers at the end.
/// </summary>
[TestFixture]
public class SerialFillerIndependence
{
	public enum Filler { Nop, Rjmp, Lpm, RcallRet, InterruptReti, LdsSts, SleepIdle }

	static ushort[] Flash (Filler filler)
	{
		var flash = new ushort[4096];
		switch (filler) {
			case Filler.Nop: break;
			case Filler.Rjmp: Array.Fill (flash, (ushort)0xC000); break; // RJMP .+0, two cycles
			case Filler.Lpm: Array.Fill (flash, (ushort)0x95C8); break; // LPM, three cycles
			case Filler.RcallRet: flash[0] = 0xD001; flash[1] = 0xCFFE; flash[2] = 0x9508; break; // RCALL +1, RJMP -2, RET
			case Filler.InterruptReti: flash[0] = 0xCFFF; flash[1] = 0x0000; flash[2] = 0x9518; break; // RJMP self; vector 2: RETI
			case Filler.LdsSts: flash[0] = 0x9000; flash[1] = 0x0100; flash[2] = 0x9200; flash[3] = 0x0100; flash[4] = 0xCFFB; break;
			case Filler.SleepIdle: flash[0] = 0x9588; flash[1] = 0xCFFE; break; // SLEEP, RJMP -2
		}
		return flash;
	}

	sealed class Bench
	{
		public readonly AvrCpu Cpu;
		public readonly List<string> Trace = new ();

		public Bench (Filler filler)
		{
			Cpu = new AvrCpu (Flash (filler), 8192);
			Cpu.WriteData (0x5d, 0xff); // SP
			Cpu.WriteData (0x5e, 0x08);
			if (filler == Filler.SleepIdle) Cpu.WriteData (0x53, 0x01); // SE, idle
			if (filler == Filler.InterruptReti) {
				// A request of its own on vector 2, always pending: an entry and a RETI around every main instruction
				var request = new InterruptConfig (2, 0x3f, 0x01, 0x3e, 0x01, constant: true);
				Cpu.Mmio.Data[0x3f] = 0x01;
				Cpu.SetInterruptFlag (request);
				Cpu.Mmio.Data[0x5f] = 0x80; // I
			}
		}

		public void Watch (GpioPort port, string name, params byte[] pins)
		{
			foreach (var pin in pins) {
				var p = pin;
				port.AddPinInputListener (p, l => Trace.Add ($"{Cpu.EventCycle} {name}{p}={(l ? 1 : 0)}"));
			}
		}

		public void Note (string what) => Trace.Add ($"{Cpu.EventCycle} {what}");

		public void Run (ulong cycles) => new NativeLutDecoder ().RunUntil (Cpu, cycles);
	}

	static void Same (Func<Bench, Func<string>> scenario, ulong cycles)
	{
		List<string>? reference = null;
		foreach (var filler in Enum.GetValues<Filler> ()) {
			var bench = new Bench (filler);
			var end = scenario (bench);
			bench.Run (cycles + 20);
			// The last instruction may run a few cycles past the end: what it dates later is left out
			bench.Trace.RemoveAll (t => !t.StartsWith ("end") && ulong.Parse (t.Split (' ')[0]) > cycles);
			bench.Trace.Add ("end " + end ());
			if (reference == null) {
				reference = bench.Trace;
				Assert.That (reference.Count, Is.GreaterThanOrEqualTo (3), "something happened");
				continue;
			}
			Assert.That (bench.Trace, Is.EqualTo (reference), $"filler {filler} against NOPs");
		}
	}

	// ── USART ──

	const int UCSR0A = 0xc0, UCSR0B = 0xc1, UCSR0C = 0xc2, UBRR0L = 0xc4, UDR0 = 0xc6, DDRD = 0x2a;

	static UsartPeripheral Usart (Bench b, out GpioPort portD)
	{
		portD = new GpioPort (b.Cpu, GpioPort.PortDConfig);
		var usart = new UsartPeripheral (b.Cpu, UsartPeripheral.Usart0Config, 16_000_000);
		var bench = b;
		usart.OnByteTransmit = v => bench.Note ($"tx {v:X2}");
		var u = usart;
		usart.OnRxComplete = () => bench.Note ($"rxc {bench.Cpu.Mmio.Data[UCSR0A]:X2}");
		return usart;
	}

	static void RxdFrame (GpioPort port, byte pin, ulong start, int bitCycles, int value)
	{
		int[] wire = [0, .. Enumerable.Range (0, 8).Select (i => (value >> i) & 1), 1];
		for (var i = 0; i < wire.Length; i++) port.SetPinValue (pin, wire[i] != 0, start + (ulong)(i * bitCycles));
	}

	[TestCase (0, Description = "Asynchronous, UBRR 0: two frames sent, one received")]
	[TestCase (3, Description = "Asynchronous, UBRR 3")]
	public void UsartAsynchronous (int ubrr) => Same (b => {
		var usart = Usart (b, out var portD);
		portD.SetPinValue (0, true);
		b.Watch (portD, "D", 1);
		b.Cpu.WriteData (UBRR0L, (byte)ubrr);
		b.Cpu.WriteData (UCSR0B, 0x18);
		b.Cpu.WriteData (UDR0, 0x55);
		b.Cpu.WriteData (UDR0, 0xA3);
		RxdFrame (portD, 0, 21, 16 * (ubrr + 1), 0x96);
		return () => $"{b.Cpu.Mmio.Data[UCSR0A]:X2} {b.Cpu.ReadData (UDR0):X2}";
	}, 2000);

	[TestCase (0, Description = "Synchronous master, UBRR 0: XCK an edge every cycle, a frame sent and one received")]
	[TestCase (2, Description = "Synchronous master, UBRR 2")]
	public void UsartSynchronousMaster (int ubrr) => Same (b => {
		var usart = Usart (b, out var portD);
		portD.SetPinValue (0, true);
		b.Watch (portD, "D", 1, 4);
		b.Cpu.WriteData (DDRD, 1 << 4);
		b.Cpu.WriteData (UBRR0L, (byte)ubrr);
		b.Cpu.WriteData (UCSR0C, 0x46);
		b.Cpu.WriteData (UCSR0B, 0x18);
		b.Cpu.WriteData (UDR0, 0x5A);
		// A slave's frame on RXD, changing between the master's sampling edges
		RxdFrame (portD, 0, 7, 2 * (ubrr + 1), 0xC3);
		return () => $"{b.Cpu.Mmio.Data[UCSR0A]:X2} {b.Cpu.ReadData (UDR0):X2}";
	}, 400);

	[Test (Description = "Synchronous slave: XCK and RXD from outside, a frame each way")]
	public void UsartSynchronousSlave () => Same (b => {
		var usart = Usart (b, out var portD);
		portD.SetPinValue (0, true);
		portD.SetPinValue (4, false);
		b.Watch (portD, "D", 1);
		b.Cpu.WriteData (UCSR0C, 0x46);
		b.Cpu.WriteData (UCSR0B, 0x18);
		b.Cpu.WriteData (UDR0, 0x3C);
		var levels = new List<(ulong Cycle, byte Pin, bool Level)> ();
		int[] wire = [0, 1, 0, 1, 0, 0, 1, 0, 1, 1];
		for (var i = 0; i < wire.Length; i++) {
			levels.Add ((10 + (ulong)(8 * i), 4, true)); // the leading edge, where data changes
			levels.Add ((11 + (ulong)(8 * i), 0, wire[i] != 0));
			levels.Add ((14 + (ulong)(8 * i), 4, false)); // the sampling edge
		}
		foreach (var (cycle, pin, level) in levels.OrderBy (l => l.Cycle)) portD.SetPinValue (pin, level, cycle);
		return () => $"{b.Cpu.Mmio.Data[UCSR0A]:X2} {b.Cpu.ReadData (UDR0):X2}";
	}, 400);

	[TestCase (0)]
	[TestCase (1)]
	[Description ("Master SPI mode, UBRR 0 and 1: two bytes, MISO from outside")]
	public void UsartMasterSpi (int ubrr) => Same (b => {
		var usart = Usart (b, out var portD);
		portD.SetPinValue (0, true);
		b.Watch (portD, "D", 1, 4);
		b.Cpu.WriteData (DDRD, 1 << 4);
		b.Cpu.WriteData (UCSR0C, 0xc0);
		b.Cpu.WriteData (UCSR0B, 0x18);
		b.Cpu.WriteData (UBRR0L, (byte)ubrr);
		b.Cpu.WriteData (UDR0, 0xA5);
		b.Cpu.WriteData (UDR0, 0x0F);
		for (var i = 0; i < 12; i++) portD.SetPinValue (0, (i & 1) == 0, 5 + (ulong)(7 * i));
		return () => $"{b.Cpu.Mmio.Data[UCSR0A]:X2} {b.Cpu.ReadData (UDR0):X2} {b.Cpu.ReadData (UDR0):X2}";
	}, 400);

	// ── SPI ──

	const int DDRB = 0x24, PORTB = 0x25, SPCR = 0x4c, SPSR = 0x4d, SPDR = 0x4e;

	static IEnumerable<TestCaseData> SpiCases ()
	{
		foreach (var mode in new[] { 0, 1, 2, 3 }) {
			yield return new TestCaseData (mode, true).SetName ($"SpiMaster_Mode{mode}");
			yield return new TestCaseData (mode, false).SetName ($"SpiSlave_Mode{mode}");
		}
	}

	[TestCaseSource (nameof (SpiCases))]
	public void Spi (int mode, bool master) => Same (b => {
		var portB = new GpioPort (b.Cpu, GpioPort.PortBConfig);
		var spi = new SpiPeripheral (b.Cpu, SpiPeripheral.SpiConfig, 16_000_000);
		var bench = b;
		spi.OnSlaveTransfer = v => bench.Note ($"slave {v:X2}");
		var modeBits = ((mode & 2) != 0 ? 0x08 : 0) | ((mode & 1) != 0 ? 0x04 : 0);
		if (master) {
			b.Watch (portB, "B", 3, 5);
			b.Cpu.WriteData (DDRB, (1 << 2) | (1 << 3) | (1 << 5));
			b.Cpu.WriteData (PORTB, 1 << 2);
			b.Cpu.WriteData (SPCR, (byte)(0x50 | modeBits));
			b.Cpu.WriteData (SPSR, 1); // fosc / 2
			for (var i = 0; i < 9; i++) portB.SetPinValue (4, (i & 1) == 0, 3 + (ulong)(3 * i)); // MISO
			b.Cpu.WriteData (SPDR, 0x96);
		} else {
			b.Watch (portB, "B", 4);
			b.Cpu.WriteData (DDRB, 1 << 4);
			portB.SetPinValue (2, false);
			var cpol = (mode & 2) != 0;
			portB.SetPinValue (5, cpol);
			b.Cpu.WriteData (SPCR, (byte)(0x40 | modeBits));
			b.Cpu.WriteData (SPDR, 0x3C);
			var levels = new List<(ulong, byte, bool)> ();
			for (var e = 0; e < 16; e++) levels.Add ((6 + (ulong)(3 * e), 5, ((e & 1) == 0) != cpol));
			for (var i = 0; i < 8; i++) levels.Add ((5 + (ulong)(6 * i), 3, ((0xA5 << i) & 0x80) != 0));
			foreach (var (cycle, pin, level) in levels.OrderBy (l => l.Item1)) portB.SetPinValue (pin, level, cycle);
		}
		return () => $"{b.Cpu.Mmio.Data[SPSR]:X2} {b.Cpu.Mmio.Data[SPDR]:X2}";
	}, 200);

	// ── TWI ──

	const int TWBR = 0xb8, TWSR = 0xb9, TWAR = 0xba, TWCR = 0xbc;

	[TestCase (0)]
	[TestCase (2)]
	[Description ("TWI master on the pins: START, the bus as the pull-ups leave it; edges until TWINT")]
	public void TwiMasterStart (int twbr) => Same (b => {
		var portC = new GpioPort (b.Cpu, GpioPort.PortCConfig);
		_ = new TwiPeripheral (b.Cpu, TwiPeripheral.TwiConfig, 16_000_000);
		portC.SetPinValue (4, true);
		portC.SetPinValue (5, true);
		b.Watch (portC, "C", 4, 5);
		b.Cpu.WriteData (TWBR, (byte)twbr);
		b.Cpu.WriteData (TWCR, 0xA4); // TWINT, TWSTA, TWEN
		return () => $"{b.Cpu.Mmio.Data[TWCR]:X2} {b.Cpu.Mmio.Data[TWSR]:X2}";
	}, 200);

	[Test (Description = "TWI slave on the pins: a START and its own SLA+W dated from outside; the ACK and TWINT")]
	public void TwiSlaveAddress () => Same (b => {
		var portC = new GpioPort (b.Cpu, GpioPort.PortCConfig);
		_ = new TwiPeripheral (b.Cpu, TwiPeripheral.TwiConfig, 16_000_000);
		portC.SetPinValue (4, true);
		portC.SetPinValue (5, true);
		b.Watch (portC, "C", 4, 5);
		b.Cpu.WriteData (TWAR, 0x84);
		b.Cpu.WriteData (TWCR, 0x44); // TWEA, TWEN
		var levels = new List<(ulong, byte, bool)> { (10, 4, false), (14, 5, false) };
		for (var i = 0; i < 9; i++) {
			var t = 18 + (ulong)(12 * i);
			levels.Add ((t, 4, i == 8 || ((0x84 << i) & 0x80) != 0));
			levels.Add ((t + 4, 5, true));
			levels.Add ((t + 8, 5, false));
		}
		foreach (var (cycle, pin, level) in levels) portC.SetPinValue (pin, level, cycle);
		return () => $"{b.Cpu.Mmio.Data[TWCR]:X2} {b.Cpu.Mmio.Data[TWSR]:X2}";
	}, 300);
}
