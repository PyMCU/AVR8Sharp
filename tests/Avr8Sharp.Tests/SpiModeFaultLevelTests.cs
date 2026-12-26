using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The mode fault of an SPI master when SS reads low before the outside drives it low, so the drive is no edge on the
/// pin (from the third datasheet audit of the serial chapters).
/// </summary>
[TestFixture]
public class SpiModeFaultLevel : AvrTestBase
{
	const int DDRB = 0x24;
	const int SPCR = 0x4c;
	const int SPSR = 0x4d;
	const int SPE = 0x40;
	const int MSTR = 0x10;
	const int SPIF = 0x80;
	const byte SS = 2;
	const byte MOSI = 3;
	const byte SCK = 5;

	private GpioPort _portB = null!;

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		_ = new SpiPeripheral (Cpu, SpiPeripheral.SpiConfig, DefaultFreq);
	}

	[Test (Description = "SPI 19.3.2 Master Mode: \"If the SS pin is driven low by peripheral circuitry when the SPI is configured as a Master with the SS pin defined as an input ... The MSTR bit in SPCR is cleared ... The SPIF Flag in SPSR is set\": SS an input left floating, then driven low from outside")]
	public void FloatingSsThenDrivenLow_IsAModeFault ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI));
		Cpu.WriteData (SPCR, SPE | MSTR);
		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.EqualTo (MSTR), "floating: no fault (the emulator's rule)");

		_portB.SetPinValue (SS, false);

		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.Zero, "MSTR cleared");
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF), "SPIF set");
	}

	[Test (Description = "SPI 19.3.2 Master Mode: \"If the SS pin is driven low by peripheral circuitry when the SPI is configured as a Master with the SS pin defined as an input\": SS an output driving low while the outside drives it low too, then made an input by DDRB")]
	public void SsMadeAnInputWhileDrivenLow_IsAModeFault ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI) | (1 << SS));
		Cpu.WriteData (SPCR, SPE | MSTR);
		_portB.SetPinValue (SS, false);
		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.EqualTo (MSTR), "an output: no fault");

		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI));

		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.Zero, "MSTR cleared");
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF), "SPIF set");
	}
}
