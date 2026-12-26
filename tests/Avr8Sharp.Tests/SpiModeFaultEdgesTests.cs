using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The edges of the mode fault fix (an SS input that becomes driven low without an edge), from the fourth datasheet
/// audit of the serial chapters: SPE and MSTR set on an SS already driven low, a CBI on DDRB, PRSPI and a reset.
/// </summary>
[TestFixture]
public class SpiModeFaultEdges : AvrTestBase
{
	const int DDRB = 0x24;
	const int SPCR = 0x4c;
	const int SPSR = 0x4d;
	const int SPE = 0x40;
	const int MSTR = 0x10;
	const int SPIF = 0x80;
	const int PRR = PowerReductionPeripheral.MegaPrr;
	const int PRSPI = 0x04;
	const byte SS = 2;
	const byte MOSI = 3;
	const byte SCK = 5;

	private GpioPort _portB = null!;
	private SpiPeripheral _spi = null!;

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		_spi = new SpiPeripheral (Cpu, SpiPeripheral.SpiConfig, DefaultFreq);
		_ = new PowerReductionPeripheral (Cpu, PRR, null, null, _spi.ClockGate, null, null, null, null, null);
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	[Test (Description = "SPI 19.3.2 Master Mode: \"If the SS pin is driven low by peripheral circuitry when the SPI is configured as a Master with the SS pin defined as an input ... The MSTR bit in SPCR is cleared ... The SPIF Flag in SPSR is set\": SS an input already driven low when SPCR sets SPE and MSTR")]
	public void MasterEnabledOnAnSsDrivenLow_IsAModeFault ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI));
		_portB.SetPinValue (SS, false);
		Cpu.WriteData (SPCR, SPE | MSTR);
		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.Zero, "MSTR cleared");
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF), "SPIF set");
	}

	[Test (Description = "SPI 19.3.2 Master Mode, the same condition reached by CBI DDRB,2 (a write of one bit) on an SS output that the outside drives low")]
	public void CbiOnDdrbMakesAnSsDrivenLowAnInput_IsAModeFault ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI) | (1 << SS));
		Cpu.WriteData (SPCR, SPE | MSTR);
		_portB.SetPinValue (SS, false);
		Cpu.WriteData (DDRB, 0, 1 << SS);
		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.Zero, "MSTR cleared");
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF), "SPIF set");
	}

	[Test (Description = "Power Reduction Register: \"the current state of the peripheral is frozen\": SS driven low on a floating input while PRSPI is set changes nothing; once PRSPI is cleared the master finds SS driven low and has its mode fault")]
	public void DrivenLowWhilePrspiSet_FaultWhenTheClockRunsAgain ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI));
		Cpu.WriteData (SPCR, SPE | MSTR);
		Cpu.WriteData (PRR, PRSPI);
		_portB.SetPinValue (SS, false);
		Run (10);
		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.EqualTo (MSTR), "frozen");
		Cpu.WriteData (PRR, 0);
		Run (10);
		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.Zero, "MSTR cleared");
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF), "SPIF set");
	}

	[Test (Description = "SPCR initial value 0: after a reset the SPI is off, so an SS input driven low, and a later change of DDRB or of the drive, is no mode fault and sets no SPIF")]
	public void AfterAReset_NoFault ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI) | (1 << SS));
		Cpu.WriteData (SPCR, SPE | MSTR);
		_portB.SetPinValue (SS, false);
		Cpu.Reset ();
		Cpu.WriteData (DDRB, 0);
		_portB.SetPinValue (SS, true);
		_portB.SetPinValue (SS, false);
		Assert.That (Cpu.Mmio.Data[SPCR], Is.Zero);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.Zero);
	}
}
