using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Bus errors on the pins (ATmega328P datasheet, Miscellaneous States): "A bus error occurs when a START or STOP
/// condition occurs at an illegal position in the format frame. Examples of such illegal positions are during the
/// serial transfer of an address byte, a data byte, or an acknowledge bit. When a bus error occurs, TWINT is set."
/// </summary>
[TestFixture]
public class TwiBusError : AvrTestBase
{
	const byte SDA = 4;
	const byte SCL = 5;
	const int TWSR = 0xb9;
	const int TWAR = 0xba;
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

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	private void Set (byte pin, bool level)
	{
		_portC.SetPinValue (pin, level);
		Run (4);
	}

	private bool Twint => (Cpu.Mmio.Data[TWCR] & TWINT) != 0;
	private int Status => Cpu.Mmio.Data[TWSR] & 0xf8;

	private void Listening (int twcr)
	{
		Set (SDA, true);
		Set (SCL, true);
		Cpu.WriteData (TWAR, 0x84);
		Cpu.WriteData (TWCR, (byte)twcr);
	}

	private void Start ()
	{
		Set (SDA, false);
		Set (SCL, false);
	}

	private void Bits (int value, int count)
	{
		for (var bit = 0; bit < count; bit++) {
			Set (SDA, ((value << bit) & 0x80) != 0);
			Set (SCL, true);
			Set (SCL, false);
		}
	}

	private void Stop ()
	{
		Set (SDA, false);
		Set (SCL, true);
		Set (SDA, true);
	}

	[Test (Description = "A STOP after two bits of an address byte: TWINT with 0x00 (from the datasheet audit of the serial chapters)")]
	public void StopInsideAnAddressByteIsABusError ()
	{
		Listening (TWEN | TWEA);
		Start ();
		Bits (0x80, 2);
		Stop ();

		Assert.That (Twint, Is.True, "TWINT is set on the bus error");
		Assert.That (Status, Is.EqualTo (0x00));
	}

	[Test (Description = "Recovery: \"the TWSTO Flag must set and TWINT must be cleared ... the SDA and SCL lines are released, and no STOP condition is transmitted\"; the next address is recognised")]
	public void RecoveryFromAnAddressByteError ()
	{
		Listening (TWEN | TWEA);
		Start ();
		Bits (0x80, 3);
		Set (SDA, true);
		Set (SCL, true);
		Set (SDA, false); // a START where the fourth bit should be
		Assert.That ((Twint, Status), Is.EqualTo ((true, 0x00)));

		Cpu.WriteData (TWCR, TWINT | TWSTO | TWEN | TWEA);
		Run (10);
		Assert.Multiple (() => {
			Assert.That ((Twint, Status), Is.EqualTo ((false, 0xf8)));
			Assert.That (Cpu.Mmio.Data[TWCR] & TWSTO, Is.Zero);
			Assert.That (_portC.GetPinState (SDA), Is.Not.EqualTo (PinState.Low));
			Assert.That (_portC.GetPinState (SCL), Is.Not.EqualTo (PinState.Low));
		});

		Set (SCL, true);
		Stop ();
		Start ();
		Bits (0x84, 8);
		Assert.That (_portC.GetPinState (SDA), Is.EqualTo (PinState.Low), "ACK of the own address");
		Set (SCL, true);
		Set (SCL, false);
		Assert.That ((Twint, Status), Is.EqualTo ((true, 0x60)));
	}

	[Test (Description = "With TWEA clear the device is \"virtually disconnected\": it does not follow the address byte and raises nothing")]
	public void TweaClear_NoError ()
	{
		Listening (TWEN);
		Start ();
		Bits (0x80, 2);
		Stop ();
		Assert.That (Twint, Is.False);
	}

	[Test (Description = "Legal places: a STOP and a repeated START after another device's address and its acknowledge raise nothing")]
	public void ConditionsInTheirPlaces_NoError ()
	{
		Listening (TWEN | TWEA);
		Start ();
		Bits (0xA0, 8);
		Set (SDA, false); // the other device's ACK
		Set (SCL, true);
		Set (SCL, false);
		Set (SDA, true);
		Set (SCL, true);
		Set (SDA, false); // repeated START
		Set (SCL, false);
		Bits (0xA1, 8);
		Set (SCL, true);
		Set (SCL, false);
		Stop ();
		Assert.That (Twint, Is.False);
	}
}
