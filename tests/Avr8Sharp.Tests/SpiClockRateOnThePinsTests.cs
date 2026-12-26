using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Table 19-5 (SCK and the oscillator frequency) and the master's next byte, on the SCK pin rather than the
/// SpiFrequency property (fourth datasheet audit of the serial chapters).
/// </summary>
[TestFixture]
public class SpiClockRateOnThePins : AvrTestBase
{
	const int DDRB = 0x24;
	const int SPCR = 0x4c;
	const int SPSR = 0x4d;
	const int SPDR = 0x4e;
	const int SPE = 0x40;
	const int MSTR = 0x10;
	const int SPIF = 0x80;
	const int SPI2X = 0x01;
	const byte SS = 2;
	const byte MOSI = 3;
	const byte SCK = 5;

	private GpioPort _portB = null!;
	private readonly List<(ulong Cycle, bool High)> _edges = new ();

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		_ = new SpiPeripheral (Cpu, SpiPeripheral.SpiConfig, DefaultFreq);
		_edges.Clear ();
		_portB.AddListener ((value, previous) => {
			if (((value ^ previous) & (1 << SCK)) != 0) _edges.Add ((Cpu.Cycles, (value & (1 << SCK)) != 0));
		});
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	[TestCase (0, 0, 0, 4)]
	[TestCase (0, 0, 1, 16)]
	[TestCase (0, 1, 0, 64)]
	[TestCase (0, 1, 1, 128)]
	[TestCase (1, 0, 0, 2)]
	[TestCase (1, 0, 1, 8)]
	[TestCase (1, 1, 0, 32)]
	[TestCase (1, 1, 1, 64)]
	[Description ("SPCR/SPSR, Table 19-5 \"Relationship Between SCK and the Oscillator Frequency\" (SPI2X, SPR1, SPR0: fosc/4, /16, /64, /128, /2, /8, /32, /64); SPI2X: \"the minimum SCK period will be two CPU clock periods\". In mode 0 the master's SCK rises in mid-bit and falls at its end, eight periods per byte, SPIF after the eighth")]
	public void SckPeriodOnThePin (int spi2x, int spr1, int spr0, int divisor)
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI) | (1 << SS));
		Cpu.WriteData (SPSR, (byte)spi2x);
		Cpu.WriteData (SPCR, (byte)(SPE | MSTR | (spr1 << 1) | spr0));
		Run (3);
		var start = Cpu.Cycles;
		Cpu.WriteData (SPDR, 0xA5);
		Run (8 * divisor - 1);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.Zero, "SPIF before eight periods");
		Run (1);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF), "SPIF at eight periods");
		var expected = Enumerable.Range (0, 8).SelectMany (i => new[] {
			(start + (ulong)(divisor * i + divisor / 2), true), (start + (ulong)(divisor * (i + 1)), false) });
		Assert.That (_edges, Is.EqualTo (expected));
	}

	[Test (Description = "SPI 19.2: \"After shifting one byte, the SPI clock generator stops, setting the end of Transmission Flag (SPIF) ... The Master may continue to shift the next byte by writing it into SPDR\": a second SPDR write after SPIF clocks a second byte, eight more periods")]
	public void MasterShiftsTheNextByteWrittenAfterSpif ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI) | (1 << SS));
		Cpu.WriteData (SPCR, SPE | MSTR);
		Cpu.WriteData (SPDR, 0x12);
		Run (32);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF));
		_ = Cpu.ReadData (SPSR);
		var start = Cpu.Cycles;
		Cpu.WriteData (SPDR, 0x34);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.Zero, "the SPSR read and the SPDR write cleared SPIF");
		_edges.Clear ();
		Run (32);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF));
		Assert.That (_edges, Has.Count.EqualTo (16));
		Assert.That (_edges[^1], Is.EqualTo ((start + 32, false)));
	}
}
