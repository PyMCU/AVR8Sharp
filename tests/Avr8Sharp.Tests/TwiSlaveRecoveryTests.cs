using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// TWSTO in slave mode on the pins (ATmega328P datasheet, TWCR bit 4): "In Slave mode, setting the TWSTO bit can be
/// used to recover from an error condition. This will not generate a STOP condition, but the TWI returns to a
/// well-defined unaddressed Slave mode and releases the SCL and SDA lines to a high impedance state."
/// </summary>
[TestFixture]
public class TwiSlaveRecovery : AvrTestBase
{
	const byte SDA = 4;
	const byte SCL = 5;
	const int TWSR = 0xb9;
	const int TWAR = 0xba;
	const int TWDR = 0xbb;
	const int TWCR = 0xbc;
	const int TWEN = 0x04;
	const int TWSTO = 0x10;
	const int TWEA = 0x40;
	const int TWINT = 0x80;

	private GpioPort _portC = null!;

	protected override void SetupPeripherals ()
	{
		_portC = new GpioPort (Cpu, GpioPort.PortCConfig);
		_ = new TwiPeripheral (Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
	}

	private void Set (byte pin, bool level)
	{
		_portC.SetPinValue (pin, level);
		for (var i = 0; i < 4; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	// One bit clocked by the bus master; returns SDA as read while SCL is high
	private bool Bit (bool level)
	{
		Set (SDA, level);
		Set (SCL, true);
		var read = (Cpu.Mmio.Data[0x26] & (1 << SDA)) != 0;
		Set (SCL, false);
		return read;
	}

	// Eight bits and the ninth with SDA released: true when the byte was acknowledged
	private bool Byte (int value)
	{
		for (var i = 7; i >= 0; i--) Bit (((value >> i) & 1) != 0);
		return !Bit (true);
	}

	private void Addressed (int slaByte)
	{
		Set (SDA, true);
		Set (SCL, true);
		Cpu.WriteData (TWAR, 0x84);
		Cpu.WriteData (TWCR, TWEN | TWEA);
		Set (SDA, false); // START
		Set (SCL, false);
		Assert.That (Byte (slaByte), Is.True, "own address acknowledged");
	}

	[Test (Description = "After 0x60, TWINT with TWSTO: the master's next data byte is neither acknowledged nor reported (from the datasheet audit of the serial chapters)")]
	public void TwstoInSlaveModeLeavesTheSlaveUnaddressed ()
	{
		Addressed (0x84);
		Assert.That (Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo (0x60));

		Cpu.WriteData (TWCR, TWINT | TWSTO | TWEA | TWEN);
		var acked = Byte (0x22);
		Assert.Multiple (() => {
			Assert.That (acked, Is.False, "the unaddressed slave leaves SDA high in the ACK cycle");
			Assert.That (Cpu.Mmio.Data[TWCR] & (TWINT | TWSTO), Is.Zero, "nothing to report, and TWSTO cleared");
		});
	}

	[Test (Description = "After 0xA8, TWINT with TWSTO: the slave transmitter does not put TWDR on SDA, and the next START and own address are answered again")]
	public void TwstoAsSlaveTransmitter_ReleasesSdaAndListensAgain ()
	{
		Addressed (0x85);
		Assert.That (Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo (0xA8));
		Cpu.WriteData (TWDR, 0x00);
		Cpu.WriteData (TWCR, TWINT | TWSTO | TWEA | TWEN);
		var read = 0;
		for (var i = 0; i < 8; i++) read = (read << 1) | (Bit (true) ? 1 : 0);
		Assert.That (read, Is.EqualTo (0xFF), "SDA released: the master reads ones");
		Bit (false); // the master's NACK

		Set (SDA, false);
		Set (SCL, true);
		Set (SDA, true); // STOP
		Set (SDA, false); // START
		Set (SCL, false);
		Assert.That (Byte (0x84), Is.True, "addressed again after the next START");
		Assert.That (Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo (0x60));
	}
}
