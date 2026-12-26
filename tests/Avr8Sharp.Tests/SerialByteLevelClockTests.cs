using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The byte-level entry points of the serial peripherals with the peripheral's clock stopped, by a sleep mode deeper than
/// idle (Table 11-1: "Other I/O" wakes from idle only) or by its PRR bit: what needs clkI/O is refused, as on the pins;
/// the TWI's address match, which runs on the bus clock, is not.
/// </summary>
[TestFixture]
public class SerialByteLevelClock : AvrTestBase
{
	const int SPCR = 0x4c, SPSR = 0x4d, TWAR = 0xba, TWCR = 0xbc, TWSR = 0xb9, UCSR0A = 0xc0, UCSR0B = 0xc1;

	[TestCase (false, Description = "Asleep, clkI/O stopped (from the fifth audit: the byte woke the chip in the five deep modes)")]
	[TestCase (true, Description = "PRSPI set")]
	public void Spi_SimulatedMasterByteRefused (bool prr)
	{
		var spi = new SpiPeripheral (Cpu, SpiPeripheral.SpiConfig, DefaultFreq);
		Cpu.WriteData (SPCR, 0xC0); // SPIE, SPE: a slave
		if (prr) spi.ClockGate.PowerReduced = true; else spi.ClockGate.SetStoppedBySleep (true);
		Assert.That (spi.SimulateMasterTransfer (0x5A, out var reply), Is.False);
		Assert.That ((reply, Cpu.Mmio.Data[SPSR] & 0x80), Is.EqualTo (((byte)0xFF, 0)));
	}

	[Test (Description = "USART: WriteByte refuses a frame while the clock is stopped by sleep, as before")]
	public void Usart_WriteByteRefusedAsleep ()
	{
		var usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
		Cpu.WriteData (UCSR0B, 0x10);
		usart.ClockGate.SetStoppedBySleep (true);
		Assert.That (usart.WriteByte (0x41, immediate: true), Is.False);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & 0x80, Is.Zero);
	}

	[Test (Description = "TWI asleep: the own address is matched (the address match needs no clock), a data byte and an acknowledge are refused")]
	public void Twi_AddressMatchedAsleep_DataRefused ()
	{
		var twi = new TwiPeripheral (Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
		Cpu.WriteData (TWAR, 0x84);
		Cpu.WriteData (TWCR, 0x44);
		twi.ClockGate.SetStoppedBySleep (true);
		Assert.That (twi.SimulateIncomingAddress (0x42, true), Is.True, "the address match wakes the chip");
		Assert.That (Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo (0x60));
		Cpu.WriteData (TWCR, 0xC4); // TWINT written: still asleep
		Assert.That (twi.SimulateIncomingData (0x11), Is.False, "the data bits need clkI/O");
		Assert.That (Cpu.Mmio.Data[TWCR] & 0x80, Is.Zero);
		twi.ClockGate.SetStoppedBySleep (false);
		Assert.That (twi.SimulateIncomingData (0x11), Is.True);
	}

	[Test (Description = "TWI asleep: a slave transmitter's acknowledge from the master is refused")]
	public void Twi_AckRefusedAsleep ()
	{
		var twi = new TwiPeripheral (Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
		Cpu.WriteData (TWAR, 0x84);
		Cpu.WriteData (TWCR, 0x44);
		Assert.That (twi.SimulateIncomingAddress (0x42, false), Is.True);
		Cpu.WriteData (TWCR, 0xC4);
		twi.ClockGate.SetStoppedBySleep (true);
		twi.SimulateIncomingAck (true);
		Assert.That (Cpu.Mmio.Data[TWCR] & 0x80, Is.Zero, "nothing raised");
		twi.ClockGate.SetStoppedBySleep (false);
		twi.SimulateIncomingAck (true);
		Assert.That (Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo (0xB8));
	}
}
