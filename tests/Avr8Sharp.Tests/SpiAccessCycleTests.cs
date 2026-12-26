using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Reads and writes of the SPI's registers against the cycle the instruction makes them in (ATmega328P datasheet, Data
/// Memory Access Times, Figure 8-4: the access is "performed in two clkCPU cycles", in the second). IN and OUT access in
/// their only cycle, LDS and STS in their second: placed one cycle earlier they access on the same cycle, and must see and
/// do the same, also on the cycle a transfer ends, where clock events wait for the end of the instruction.
/// </summary>
[TestFixture]
public class SpiAccessCycle
{
	const int DDRB = 0x24, PORTB = 0x25, SPCR = 0x4c, SPSR = 0x4d, SPDR = 0x4e;
	const byte SS = 2, MOSI = 3, MISO = 4, SCK = 5;
	const int SPE = 0x40, MSTR = 0x10;

	static ushort In (int d, int dataAddress)
	{
		var a = dataAddress - 0x20;
		return (ushort)(0xB000 | ((a & 0x30) << 5) | (d << 4) | (a & 0x0F));
	}
	static ushort[] Lds (int d, int dataAddress) => [(ushort)(0x9000 | (d << 4)), (ushort)dataAddress];
	static ushort Out (int dataAddress, int r)
	{
		var a = dataAddress - 0x20;
		return (ushort)(0xB800 | ((a & 0x30) << 5) | (r << 4) | (a & 0x0F));
	}
	static ushort[] Sts (int dataAddress, int r) => [(ushort)(0x9200 | (r << 4)), (ushort)dataAddress];
	static ushort Ldi (int d, int k) => (ushort)(0xE000 | ((k & 0xF0) << 4) | ((d - 16) << 4) | (k & 0x0F));

	// The access in cycle `at`: IN or OUT after at NOPs, or LDS or STS after at - 1 NOPs (its second cycle is `at`).
	// A write's value is loaded into r17 before the cycle count starts (the program begins with LDI r17 and the host
	// moves the count back to 0 after it).
	static ushort[] Program (bool twoCycle, bool write, int address, int at)
	{
		var words = new List<ushort> { Ldi (17, address == SPCR ? 0x00 : 0xC3) };
		for (var i = 0; i < (twoCycle ? at - 1 : at); i++) words.Add (0x0000);
		if (write) words.AddRange (twoCycle ? Sts (address, 17) : [Out (address, 17)]);
		else words.AddRange (twoCycle ? Lds (16, address) : [In (16, address)]);
		var flash = new ushort[2048];
		words.CopyTo (flash);
		return flash;
	}

	sealed class Run
	{
		public readonly AvrCpu Cpu;
		public readonly GpioPort Port;
		public readonly SpiPeripheral Spi;
		public readonly List<(ulong, char, bool)> Edges = new ();

		public Run (ushort[] flash, bool master, bool pins)
		{
			Cpu = new AvrCpu (flash, 8192);
			Port = new GpioPort (Cpu, GpioPort.PortBConfig);
			var config = SpiPeripheral.SpiConfig;
			if (!pins) config = new SpiConfig { SpiInterrupt = config.SpiInterrupt, SPCR = config.SPCR, SPSR = config.SPSR, SPDR = config.SPDR };
			Spi = new SpiPeripheral (Cpu, config, 16_000_000);
			// LDI r17 first, then the count starts at 0 on the instruction after it
			new NativeLutDecoder ().Decode (Cpu);
			Cpu.Cycles = 0;
			if (master) {
				Cpu.WriteData (DDRB, (1 << SS) | (1 << MOSI) | (1 << SCK));
				Cpu.WriteData (PORTB, 1 << SS);
				Port.SetPinValue (MISO, true);
				Cpu.WriteData (SPCR, SPE | MSTR);
				Cpu.WriteData (SPDR, 0x5A); // the transfer ends at 8 x 4 = 32
				Port.AddPinInputListener (SCK, l => Edges.Add ((Cpu.EventCycle, 'C', l)));
				Port.AddPinInputListener (MOSI, l => Edges.Add ((Cpu.EventCycle, 'D', l)));
			} else {
				Cpu.WriteData (DDRB, 1 << MISO);
				Port.SetPinValue (SS, false);
				Port.SetPinValue (SCK, false);
				Port.SetPinValue (MOSI, true);
				Cpu.WriteData (SPCR, SPE);
				Cpu.WriteData (SPDR, 0x3C);
				Port.AddPinInputListener (MISO, l => Edges.Add ((Cpu.EventCycle, 'Q', l)));
				// An external master: SCK edges dated every 2 cycles from cycle 4, the eighth sampling (rising) edge at 32
				for (var e = 0; e < 16; e++) Port.SetPinValue (SCK, (e & 1) == 0, 4 + (ulong)(2 * e));
			}
		}

		public void To (ulong cycles)
		{
			var dec = new NativeLutDecoder ();
			while (Cpu.Cycles < cycles) {
				dec.Decode (Cpu);
				Cpu.Tick ();
			}
		}
	}

	static IEnumerable<TestCaseData> ReadCases ()
	{
		foreach (var (master, pins, name) in new[] { (true, true, "Master"), (true, false, "MasterByteLevel"), (false, true, "Slave") })
		foreach (var register in new[] { SPSR, SPDR })
		foreach (var at in new[] { 31, 32, 33 })
			yield return new TestCaseData (master, pins, register, at).SetName ($"Read_{name}_{(register == SPSR ? "SPSR" : "SPDR")}_At{at}");
	}

	[TestCaseSource (nameof (ReadCases))]
	public void InAndLdsOnTheSameCycleReadTheSame (bool master, bool pins, int register, int at)
	{
		var byIn = new Run (Program (false, false, register, at), master, pins);
		var byLds = new Run (Program (true, false, register, at), master, pins);
		byIn.To (100);
		byLds.To (100);
		Assert.Multiple (() => {
			Assert.That (byLds.Cpu.Mmio.Data[16], Is.EqualTo (byIn.Cpu.Mmio.Data[16]), "the value read");
			Assert.That (byLds.Cpu.Mmio.Data[SPSR], Is.EqualTo (byIn.Cpu.Mmio.Data[SPSR]), "SPSR afterwards");
			Assert.That (byLds.Edges, Is.EqualTo (byIn.Edges));
		});
	}

	static IEnumerable<TestCaseData> WriteCases ()
	{
		foreach (var pins in new[] { true, false })
		foreach (var at in new[] { 31, 32, 33 })
			yield return new TestCaseData (pins, at).SetName ($"WriteSpdr_Master{(pins ? "" : "ByteLevel")}_At{at}");
	}

	[TestCaseSource (nameof (WriteCases))]
	public void OutAndStsOnTheSameCycle_SpdrDecidesTheSame (bool pins, int at)
	{
		var byOut = new Run (Program (false, true, SPDR, at), true, pins);
		var bySts = new Run (Program (true, true, SPDR, at), true, pins);
		byOut.To (200);
		bySts.To (200);
		Assert.Multiple (() => {
			Assert.That (bySts.Cpu.Mmio.Data[SPSR], Is.EqualTo (byOut.Cpu.Mmio.Data[SPSR]), "SPIF and WCOL");
			Assert.That (bySts.Edges, Is.EqualTo (byOut.Edges), "a second transfer or none");
			Assert.That (bySts.Cpu.Mmio.Data[SPDR], Is.EqualTo (byOut.Cpu.Mmio.Data[SPDR]));
		});
		// On the cycle the transfer ends and after it, SPDR starts a new transfer: no write collision
		Assert.That (byOut.Cpu.Mmio.Data[SPSR] & 0x40, Is.EqualTo (at < 32 ? 0x40 : 0));
	}

	[TestCase (31)]
	[TestCase (32)]
	[TestCase (33)]
	[Description ("SPCR cleared (SPE off) by OUT or by STS on the same cycle: before the transfer ends the byte is lost and SPIF stays clear; on the cycle it ends and after, the byte is in and SPIF set")]
	public void OutAndStsOnTheSameCycle_SpcrDecidesTheSame (int at)
	{
		var byOut = new Run (Program (false, true, SPCR, at), true, true);
		var bySts = new Run (Program (true, true, SPCR, at), true, true);
		byOut.To (100);
		bySts.To (100);
		Assert.That (bySts.Cpu.Mmio.Data[SPSR], Is.EqualTo (byOut.Cpu.Mmio.Data[SPSR]));
		Assert.That (byOut.Cpu.Mmio.Data[SPSR] & 0x80, Is.EqualTo (at < 32 ? 0 : 0x80));
	}
}
