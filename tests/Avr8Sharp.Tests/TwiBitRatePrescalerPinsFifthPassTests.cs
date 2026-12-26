using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P 22.5.2 Bit Rate Generator Unit: "SCL frequency = CPU Clock frequency / (16 + 2(TWBR) · (PrescalerValue))", with
/// PrescalerValue 1, 4, 16 or 64 for TWPS 0 to 3 (Table 22-7); ATmega2560 24.5.2 and Table 24-7 the same. The period of SCL on
/// the pin, every prescaler value, both megas. Fifth datasheet audit.
/// </summary>
[TestFixture]
public class TwiBitRatePrescalerPinsFifthPass
{
	const int TWBR = 0xb8, TWSR = 0xb9, TWDR = 0xbb, TWCR = 0xbc;
	const int TWINT = 0x80, TWSTA = 0x20, TWEN = 0x04;

	[TestCase (false, 5, 0, 16 + 2 * 5 * 1)]
	[TestCase (false, 5, 1, 16 + 2 * 5 * 4)]
	[TestCase (false, 5, 2, 16 + 2 * 5 * 16)]
	[TestCase (false, 5, 3, 16 + 2 * 5 * 64)]
	[TestCase (false, 0, 3, 16)]
	[TestCase (true, 7, 0, 16 + 2 * 7 * 1)]
	[TestCase (true, 7, 2, 16 + 2 * 7 * 16)]
	[TestCase (true, 7, 3, 16 + 2 * 7 * 64)]
	public void SclPeriodOfAnAddressByte (bool mega2560, int twbr, int twps, int period)
	{
		var cpu = new AvrCpu (new ushort[0x100], 8192);
		var port = new GpioPort (cpu, mega2560 ? GpioPort.Mega2560PortDConfig : GpioPort.PortCConfig);
		var config = mega2560 ? TwiPeripheral.Mega2560TwiConfig : TwiPeripheral.TwiConfig;
		_ = new TwiPeripheral (cpu, config, 16_000_000);
		port.SetPinValue (config.SdaPin, true);
		port.SetPinValue (config.SclPin, true);
		var rises = new List<ulong> ();
		port.AddPinInputListener (config.SclPin, l => { if (l) rises.Add (cpu.EventCycle); });
		void UntilTwint ()
		{
			for (var i = 0; i < 100_000 && (cpu.Mmio.Data[TWCR] & TWINT) == 0; i++) {
				cpu.Cycles++;
				cpu.Tick ();
			}
			Assert.That (cpu.Mmio.Data[TWCR] & TWINT, Is.EqualTo (TWINT), "TWINT rose");
		}

		cpu.WriteData (TWBR, (byte)twbr);
		cpu.WriteData (TWSR, (byte)twps);
		cpu.WriteData (TWCR, TWINT | TWSTA | TWEN);
		UntilTwint ();
		rises.Clear ();
		cpu.WriteData (TWDR, 0x00);
		cpu.WriteData (TWCR, TWINT | TWEN);
		UntilTwint ();

		Assert.That (rises, Has.Count.EqualTo (9), "nine SCL pulses: eight bits and the acknowledge");
		var periods = rises.Zip (rises.Skip (1), (a, b) => (int)(b - a));
		Assert.That (periods, Is.All.EqualTo (period));
	}
}
