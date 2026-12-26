using AVR8Sharp.Core;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// SLEEP reads its configuration's register through the core's unchecked pointer, so no configuration may name a
/// register outside the data array: on a Cpu whose data space ends at RAMEND (first SRAM address 0x60, 64 bytes of SRAM,
/// an array of 0xA0 bytes) a register at 0xA0 or above is refused where the configuration is set.
/// </summary>
[TestFixture]
public class SleepConfigBoundsTests
{
	[Test]
	public void RegisterOutsideTheDataArrayIsRefused ()
	{
		var cpu = new AvrCpu (new ushort[0x200], 64, 0x60);
		var inside = new SleepConfig (0x9F, 0x20, 3, [SleepMode.Idle, SleepMode.AdcNoiseReduction, SleepMode.PowerDown, null]);
		var outside = new SleepConfig (0xA0, 0x20, 3, [SleepMode.Idle, SleepMode.AdcNoiseReduction, SleepMode.PowerDown, null]);
		Assert.Multiple (() => {
			Assert.That (() => cpu.SleepConfig = inside, Throws.Nothing);
			Assert.That (() => cpu.SleepConfig = outside, Throws.InstanceOf<ArgumentOutOfRangeException> ());
			Assert.That (cpu.SleepConfig, Is.SameAs (inside), "the refused configuration is not taken");
			Assert.That (() => cpu.SleepConfig = SleepConfig.McucrTiny, Throws.Nothing);
		});
	}
}
