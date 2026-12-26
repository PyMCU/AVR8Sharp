using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// TWDR (ATmega328P datasheet): "While data is shifted out, data on the bus is simultaneously shifted in. TWDR always
/// contains the last byte present on the bus, except after a wake up from a sleep mode by the TWI interrupt."
/// </summary>
[TestFixture]
public class TwiDataRegister : AvrTestBase
{
	const int TWAR = 0xba;
	const int TWDR = 0xbb;
	const int TWCR = 0xbc;
	const int TWEN = 0x04;
	const int TWEA = 0x40;
	const int TWGCE = 0x01;

	private TwiPeripheral _twi = null!;

	protected override void SetupPeripherals ()
	{
		_twi = new TwiPeripheral (Cpu, TwiPeripheral.TwiConfig, 16_000_000);
	}

	[TestCase (true, 0x84, TestName = "OwnSlaWLeavesTheAddressInTwdr")]
	[TestCase (false, 0x85, TestName = "OwnSlaRLeavesTheAddressInTwdr")]
	[Description ("The own SLA+W (0x60) or SLA+R (0xA8) just received is the last byte on the bus (from the datasheet audit of the serial chapters)")]
	public void OwnAddressLeavesTheAddressInTwdr (bool isWrite, int expected)
	{
		Cpu.WriteData (TWAR, 0x42 << 1);
		Cpu.WriteData (TWCR, TWEN | TWEA);
		Assert.That (_twi.SimulateIncomingAddress (0x42, isWrite), Is.True);
		Assert.That (Cpu.ReadData (TWDR), Is.EqualTo (expected));
	}

	[Test (Description = "A general call (0x70) leaves 0x00 in TWDR")]
	public void GeneralCallLeavesZeroInTwdr ()
	{
		Cpu.WriteData (TWAR, (0x42 << 1) | TWGCE);
		Cpu.WriteData (TWCR, TWEN | TWEA);
		Assert.That (_twi.SimulateIncomingAddress (0, true), Is.True);
		Assert.That (Cpu.ReadData (TWDR), Is.Zero);
	}
}

[TestFixture]
public class TwiDataRegisterPins : AvrTestBase
{
	const byte SDA = 4;
	const byte SCL = 5;
	const int TWSR = 0xb9;
	const int TWAR = 0xba;
	const int TWDR = 0xbb;
	const int TWCR = 0xbc;
	const int TWEN = 0x04;
	const int TWEA = 0x40;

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

	[Test (Description = "On the pins: the own SLA+W shifted in from SDA is in TWDR with 0x60")]
	public void OwnSlaWFromThePins ()
	{
		Set (SDA, true);
		Set (SCL, true);
		Cpu.WriteData (TWAR, 0x84);
		Cpu.WriteData (TWCR, TWEN | TWEA);
		Set (SDA, false);
		Set (SCL, false);
		for (var bit = 0; bit < 8; bit++) {
			Set (SDA, ((0x84 << bit) & 0x80) != 0);
			Set (SCL, true);
			Set (SCL, false);
		}
		Set (SDA, true); // released: the slave pulls it for its ACK
		Set (SCL, true);
		Set (SCL, false);

		Assert.That (Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo (0x60));
		Assert.That (Cpu.Mmio.Data[TWDR], Is.EqualTo (0x84));
	}
}
