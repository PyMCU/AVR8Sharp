using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>SS driven low while PRSPI is set: no mode fault, SPCR and SPSR stay as they are.</summary>
[TestFixture]
public class SpiPowerReductionPins : AvrTestBase
{
	const int PRR = PowerReductionPeripheral.MegaPrr;
	const int PRSPI = 0x04;
	const int SPCR = 0x4c;
	const int SPSR = 0x4d;
	const int SPE = 0x40;
	const int MSTR = 0x10;
	const int SPIF = 0x80;
	const byte SS = 2;

	private GpioPort _portB = null!;
	private SpiPeripheral _spi = null!;

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		_spi = new SpiPeripheral (Cpu, SpiPeripheral.SpiConfig, DefaultFreq);
		_ = new PowerReductionPeripheral (Cpu, PowerReductionPeripheral.MegaPrr,
			null, null, _spi.ClockGate, null, null, null, null, null);
	}

	[Test (Description = "\"The current state of the peripheral is frozen and the I/O registers can not be read or written\": SS pulled low with PRSPI set must not clear MSTR nor set SPIF")]
	public void ModeFaultUnderPrspiChangesNothing ()
	{
		_portB.SetPinValue (SS, true);
		Cpu.WriteData (SPCR, SPE | MSTR); // SS is an input: a low level on it is a mode fault
		Cpu.WriteData (PRR, PRSPI);
		_portB.SetPinValue (SS, false);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.EqualTo (MSTR), "MSTR frozen");
			Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.Zero, "SPIF frozen");
		});

		// "it must be held high to ensure Master SPI operation": SS is still low when the clock comes back
		Cpu.WriteData (PRR, 0);
		PassCycles (1);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.Zero, "the mode fault, once the clock runs");
			Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF));
		});
	}

	[Test (Description = "SS low and high again while PRSPI is set: nothing happens, then or when the bit is cleared")]
	public void PulseUnderPrspiIsNotSeen ()
	{
		_portB.SetPinValue (SS, true);
		Cpu.WriteData (SPCR, SPE | MSTR);
		Cpu.WriteData (PRR, PRSPI);
		_portB.SetPinValue (SS, false);
		_portB.SetPinValue (SS, true);
		Cpu.WriteData (PRR, 0);
		PassCycles (1);
		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.EqualTo (MSTR));
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.Zero);
	}
}
