using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Dated levels (GpioPort.SetPinValue with a cycle) against levels set at once: a level whose cycle has passed takes
/// effect at once ("A cycle that has passed takes effect at once"), and a dated level that is due is applied before a
/// level set now, which is later than it, whatever the clock events have served so far.
/// </summary>
[TestFixture]
public class DatedLevelOrder
{
	const int PINB = 0x23;

	static (AvrCpu Cpu, GpioPort Port) Build ()
	{
		var cpu = new AvrCpu (new ushort[0x400]);
		var port = new GpioPort (cpu, GpioPort.PortBConfig);
		cpu.Cycles = 100;
		return (cpu, port);
	}

	[Test (Description = "A level dated in the past takes effect at once, also while a later level waits")]
	public void PastLevelAtOnceWhileOthersWait ()
	{
		var (cpu, port) = Build ();
		port.SetPinValue (1, true, 200);
		port.SetPinValue (0, true, 90);
		Assert.That (cpu.Mmio.Data[PINB] & 1, Is.EqualTo (1), "PINB0 right after the call");
	}

	[Test (Description = "A dated level that is due comes before a level set now on the same pin")]
	public void DueLevelBeforeAnUndatedOne ()
	{
		var (cpu, port) = Build ();
		port.SetPinValue (1, true, 500);
		port.SetPinValue (0, true, 105);
		cpu.Cycles = 110;   // due, not served yet
		port.SetPinValue (0, false);
		cpu.Tick ();
		Assert.That (cpu.Mmio.Data[PINB] & 1, Is.Zero, "PINB0: the level set at cycle 110 is the latest");
	}

	[Test (Description = "A dated level that is due comes before ReleasePin on the same pin")]
	public void DueLevelBeforeARelease ()
	{
		var (cpu, port) = Build ();
		port.SetPinValue (1, true, 500);
		port.SetPinValue (0, true, 105);
		cpu.Cycles = 110;
		port.ReleasePin (0);
		cpu.Tick ();
		Assert.That (cpu.Mmio.Data[PINB] & 1, Is.Zero, "PINB0: released, no pull-up");
	}
}
