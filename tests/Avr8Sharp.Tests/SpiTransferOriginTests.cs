using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Where an SPI master's transfer starts: at the landing of the SPDR write, the end of the cycle of an OUT (or of the
/// second cycle of an STS). At fosc/2 SPIF comes 16 cycles later; measured on an ATmega328P, a byte written 16 cycles
/// after the previous one is lost and one written 17 cycles after it goes out (J. Levine, "SPI with a Blindfold On",
/// 2015, https://wp.josh.com/2015/09/29/bare-metal-fast-spi-on-avr/).
/// </summary>
[TestFixture]
public class SpiTransferOrigin
{
	const int DDRB = 0x24, PORTB = 0x25, SPCR = 0x4c, SPSR = 0x4d, SPDR = 0x4e;
	const byte SS = 2, MOSI = 3, SCK = 5;

	static ushort Ldi (int d, int k) => (ushort)(0xE000 | ((k & 0xF0) << 4) | ((d - 16) << 4) | (k & 0x0F));
	static ushort Io (bool write, int dataAddress, int r)
	{
		var a = dataAddress - 0x20;
		return (ushort)((write ? 0xB800 : 0xB000) | ((a & 0x30) << 5) | (r << 4) | (a & 0x0F));
	}
	static ushort[] Mem (bool write, int dataAddress, int r) => [(ushort)((write ? 0x9200 : 0x9000) | (r << 4)), (ushort)dataAddress];

	// LDI r17, 0x5A before the count starts; then accesses, each (cycle of the access, write, register, two-cycle form)
	static (AvrCpu Cpu, List<(ulong, bool)> Sck) Run (int spcr, params (int At, bool Write, int Address, bool TwoCycle)[] accesses)
	{
		var words = new List<ushort> { Ldi (17, 0x5A) };
		var cycle = 0;
		foreach (var (at, write, address, twoCycle) in accesses) {
			for (; cycle < (twoCycle ? at - 1 : at); cycle++) words.Add (0x0000);
			if (twoCycle) words.AddRange (Mem (write, address, write ? 17 : 16));
			else words.Add (Io (write, address, write ? 17 : 16));
			cycle = at + 1;
		}
		var flash = new ushort[1024];
		words.CopyTo (flash);
		var cpu = new AvrCpu (flash, 8192);
		var port = new GpioPort (cpu, GpioPort.PortBConfig);
		_ = new SpiPeripheral (cpu, SpiPeripheral.SpiConfig, 16_000_000);
		var dec = new NativeLutDecoder ();
		dec.Decode (cpu);
		cpu.Cycles = 0;
		cpu.WriteData (DDRB, (1 << SS) | (1 << MOSI) | (1 << SCK));
		cpu.WriteData (PORTB, 1 << SS);
		cpu.WriteData (SPCR, (byte)spcr);
		cpu.WriteData (SPSR, 1); // SPI2X: fosc / 2
		var sck = new List<(ulong, bool)> ();
		port.AddPinInputListener (SCK, l => sck.Add ((cpu.EventCycle, l)));
		while (cpu.Cycles < 200) {
			dec.Decode (cpu);
			cpu.Tick ();
		}
		return (cpu, sck);
	}

	[TestCase (26, 0, false, Description = "OUT SPDR in cycle 10: SPIF is due 16 cycles after its landing (11), at 27; IN reading in 26 sees it clear")]
	[TestCase (27, 0x80, false, Description = "IN reading in 27 sees SPIF set")]
	[TestCase (28, 0x80, false, Description = "IN reading in 28 sees SPIF set")]
	[TestCase (26, 0, true, Description = "LDS reading in its second cycle, 26: clear")]
	[TestCase (27, 0x80, true, Description = "LDS reading in 27: set")]
	[TestCase (28, 0x80, true, Description = "LDS reading in 28: set")]
	public void SpifSixteenCyclesAfterTheLanding (int read, int spif, bool lds)
	{
		var (cpu, _) = Run (0x50, (10, true, SPDR, false), (read, false, SPSR, lds));
		Assert.That (cpu.Mmio.Data[16] & 0x80, Is.EqualTo (spif));
	}

	[TestCase (false, false)]
	[TestCase (false, true)]
	[TestCase (true, false)]
	[TestCase (true, true)]
	[Description ("The first write by OUT or STS lands at 11 either way; the second written 16 cycles after the first is a write collision, 17 cycles after it starts the next byte (the measured figure)")]
	public void SecondWrite_SixteenCyclesCollides_SeventeenGoesOut (bool firstSts, bool secondSts)
	{
		var (at16, sck16) = Run (0x50, (10, true, SPDR, firstSts), (26, true, SPDR, secondSts));
		var (at17, sck17) = Run (0x50, (10, true, SPDR, firstSts), (27, true, SPDR, secondSts));
		Assert.Multiple (() => {
			Assert.That (at16.Mmio.Data[SPSR] & 0x40, Is.EqualTo (0x40), "WCOL 16 cycles after");
			Assert.That (sck16, Has.Count.EqualTo (16), "one byte");
			Assert.That (at17.Mmio.Data[SPSR] & 0x40, Is.Zero, "no WCOL 17 cycles after");
			Assert.That (sck17, Has.Count.EqualTo (32), "two bytes back to back");
		});
	}

	[TestCase (0x54, Description = "Mode 1 (CPHA = 1): the first SCK edge at the landing of OUT SPDR in cycle 10, at 11, and a full half period (1 cycle at fosc/2) before the next")]
	[TestCase (0x50, Description = "Mode 0 (CPHA = 0): MOSI at the landing, the first SCK edge half a period after it, at 12")]
	public void FirstSckEdgeCountsFromTheLanding (int spcr)
	{
		var (_, sck) = Run (spcr, (10, true, SPDR, false));
		var first = (spcr & 0x04) != 0 ? 11UL : 12UL;
		Assert.That (sck.Take (4), Is.EqualTo (new[] { (first, true), (first + 1, false), (first + 2, true), (first + 3, false) }));
	}
}
