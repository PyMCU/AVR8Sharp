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

/// <summary>
/// What the port does depends on the cycles its pins change in, not on the instructions that run meanwhile: a clock
/// event served late, after an instruction of several cycles, acts on its own date.
/// </summary>
[TestFixture]
public class PortEventDates
{
	const int PCIFR = 0x3b;
	const int PCMSK0 = 0x6b;

	[Test (Description = "Figure 13-1: a second pin change on its way when the first one's flag event is served late still sets PCIF on its own cycle, not a cycle after the late event")]
	public void SecondPinChangeFlagOnItsOwnCycle ()
	{
		var cpu = new AvrCpu (new ushort[0x400]);
		var port = new GpioPort (cpu, GpioPort.PortBConfig);
		cpu.WriteData (PCMSK0, 0x01);
		cpu.Cycles = 100;
		port.SetPinValue (0, true);    // PINB from 101, PCIF on 103
		cpu.Cycles = 101;
		port.SetPinValue (0, false);   // PCIF on 104
		cpu.Cycles = 106;              // an instruction of several cycles ran over both
		cpu.Tick ();
		Assert.That (cpu.Mmio.Data[PCIFR] & 1, Is.EqualTo (1), "PCIF0 after the late events");
		cpu.Mmio.Data[PCIFR] = 0;      // read as cleared by the firmware at 106
		cpu.Cycles = 107;
		cpu.Tick ();
		Assert.That (cpu.Mmio.Data[PCIFR] & 1, Is.Zero, "no flag comes after 104");
	}
}
