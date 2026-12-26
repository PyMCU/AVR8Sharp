using AVR8Sharp.Core.Peripherals;
using AVR8Sharp.Core.Utils;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>ATmega328P Table 14-6, PB3: "PVOE = SPE • MSTR + OC2A ENABLE", "PVOV = SPI MSTR OUTPUT + OC2A".</summary>
[TestFixture]
public class Mega328Pb3Override : AvrTestBase
{
	const int PINB = 0x23, DDRB = 0x24;
	const int SPCR = 0x4c, SPDR = 0x4e;
	const int TCCR2A = 0xb0, TCCR2B = 0xb1;

	protected override int FlashByteCount => 0x4000;

	protected override void SetupPeripherals ()
	{
		_ = new GpioPort (Cpu, GpioPort.PortBConfig);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer2Config);
		_ = new SpiPeripheral (Cpu, SpiPeripheral.SpiConfig, DefaultFreq);
		ReservedBits.Apply (Cpu.Mmio, ReservedBits.ATmega328P);
	}

	// From the audit of chapters 12 to 14, as written there
	[Test (Description = "Table 14-5, PB3/MOSI/OC2/PCINT3: \"PVOE = SPE • MSTR + OC2A ENABLE\", \"PVOV = SPI MSTR OUTPUT + OC2A\": " +
		"with the SPI master and OC2A both enabled the pin drives MOSI OR OC2A")]
	public void Pb3DrivesMosiOrOc2a ()
	{
		// MOSI, SCK and SS outputs (SS an output keeps the master a master)
		Cpu.WriteData (DDRB, (1 << 3) | (1 << 5) | (1 << 2));
		// SPI master at fosc/4; send 0x00 so that MOSI is left low
		Cpu.WriteData (SPCR, 0x50);
		Cpu.WriteData (SPDR, 0x00);
		PassCycles (40);
		PassCycles (2);
		Assert.That (Cpu.Mmio.Data[PINB] & 0x08, Is.Zero, "MOSI low, OC2A not connected");

		// Timer 2 stopped, COM2A1:0 = 11 (set on compare match), FOC2A forces the match: OC2A goes high
		Cpu.WriteData (TCCR2A, 0xc0);
		Cpu.WriteData (TCCR2B, 0x80);
		PassCycles (2);

		Assert.That (Cpu.Mmio.Data[PINB] & 0x08, Is.EqualTo (0x08), "PB3 = MOSI (0) OR OC2A (1)");
	}

	[Test (Description = "And the other way round: OC2A low leaves MOSI the pin; the SPI off leaves OC2A")]
	public void Pb3FollowsEachSourceAlone ()
	{
		Cpu.WriteData (DDRB, (1 << 3) | (1 << 5) | (1 << 2));
		Cpu.WriteData (TCCR2A, 0x80);   // COM2A = 10: clear on match
		Cpu.WriteData (TCCR2B, 0x80);   // FOC2A: OC2A = 0
		Cpu.WriteData (SPCR, 0x50);
		Cpu.WriteData (SPDR, 0x80);     // MSB first: MOSI high for the first bit
		PassCycles (1);
		Assert.That (Cpu.Mmio.Data[PINB] & 0x08, Is.EqualTo (0x08), "MOSI (1) OR OC2A (0)");
		PassCycles (40);
		Cpu.WriteData (SPCR, 0x00);
		Cpu.WriteData (TCCR2A, 0xc0);
		Cpu.WriteData (TCCR2B, 0x80);   // OC2A = 1
		PassCycles (2);
		Assert.That (Cpu.Mmio.Data[PINB] & 0x08, Is.EqualTo (0x08), "OC2A alone");
	}
}
