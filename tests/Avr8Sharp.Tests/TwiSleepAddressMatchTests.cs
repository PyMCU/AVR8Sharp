using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega2560 datasheet, Address Match Unit: "If another interrupt (for example, INT0) occurs during TWI Power-down
/// address match and wakes up the CPU, the TWI aborts operation and return to it's idle state." The ATmega328P's
/// Address Match Unit has no such sentence.
/// </summary>
[TestFixture]
public class TwiSleepAddressMatch : AvrTestBase
{
	const int TWAR = 0xba;
	const int TWCR = 0xbc;
	const int TWSR = 0xb9;
	const int TWEN = 0x04;
	const int TWEA = 0x40;
	const int TWINT = 0x80;

	private GpioPort _port = null!;
	private TwiPeripheral _twi = null!;
	private byte _sda;
	private byte _scl;
	private int _pin;

	private void Chip (bool mega)
	{
		_port = new GpioPort (Cpu, mega ? GpioPort.Mega2560PortDConfig : GpioPort.PortCConfig);
		_twi = new TwiPeripheral (Cpu, mega ? TwiPeripheral.Mega2560TwiConfig : TwiPeripheral.TwiConfig, DefaultFreq);
		(_sda, _scl, _pin) = mega ? ((byte)1, (byte)0, 0x29) : ((byte)4, (byte)5, 0x26);
	}

	private void Set (byte pin, bool level)
	{
		_port.SetPinValue (pin, level);
		for (var i = 0; i < 4; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	private bool Bit (bool level)
	{
		Set (_sda, level);
		Set (_scl, true);
		var read = (Cpu.Mmio.Data[_pin] & (1 << _sda)) != 0;
		Set (_scl, false);
		return read;
	}

	// A START and three bits of SLA+W 0x84 asleep, a wake-up by something else, the rest awake; true when acknowledged
	private bool AddressAcrossAnotherWakeUp ()
	{
		Set (_sda, true);
		Set (_scl, true);
		Cpu.WriteData (TWAR, 0x84);
		Cpu.WriteData (TWCR, TWEN | TWEA);
		_twi.ClockGate.SetStoppedBySleep (true); // power-down
		Set (_sda, false); // START
		Set (_scl, false);
		const int slaW = 0x84;
		for (var i = 7; i >= 5; i--) Bit (((slaW >> i) & 1) != 0);
		_twi.ClockGate.SetStoppedBySleep (false); // another interrupt wakes the CPU in the middle of the address
		for (var i = 4; i >= 0; i--) Bit (((slaW >> i) & 1) != 0);
		return !Bit (true);
	}

	[Test (Description = "ATmega2560: the address match is aborted, nothing is acknowledged or reported (from the datasheet audit of the serial chapters)")]
	public void WakeByAnotherInterruptDuringTheAddressMatchAbortsIt ()
	{
		Chip (mega: true);
		var acked = AddressAcrossAnotherWakeUp ();
		Assert.Multiple (() => {
			Assert.That (acked, Is.False, "the aborted address match does not acknowledge");
			Assert.That (Cpu.Mmio.Data[TWCR] & TWINT, Is.Zero);
		});

		// Idle again: the next START and address are answered
		Set (_sda, false);
		Set (_scl, true);
		Set (_sda, true); // STOP
		Set (_sda, false); // START
		Set (_scl, false);
		for (var i = 7; i >= 0; i--) Bit (((0x84 >> i) & 1) != 0);
		Assert.That (Bit (true), Is.False, "acknowledged");
		Assert.That (Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo (0x60));
	}

	[Test (Description = "ATmega328P: its datasheet has no such rule, so the address is acknowledged across the wake-up")]
	public void Mega328_AddressMatchGoesOn ()
	{
		Chip (mega: false);
		Assert.That (AddressAcrossAnotherWakeUp (), Is.True);
		Assert.That (Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo (0x60));
	}
}
