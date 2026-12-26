using AVR8Sharp.Core;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

[TestFixture]
public class InterruptFlagRaisedTests
{
	const int FLAGS = 0x35;
	const int ENABLE = 0x6e;

	[Test (Description = "Raised when the flag goes from clear to set, with the interrupt disabled too, and not again while it stays set")]
	public void RaisedOnTheRisingEdgeOnly ()
	{
		var cpu = new AvrCpu (new ushort[0x100], 512);
		var flag = new InterruptConfig (0x10, ENABLE, 1, FLAGS, 0x02);
		var raised = new List<InterruptConfig> ();
		cpu.InterruptFlagRaised += raised.Add;

		cpu.SetInterruptFlag (flag);
		cpu.SetInterruptFlag (flag);
		Assert.That (raised, Is.EqualTo (new[] { flag }));

		cpu.ClearInterrupt (flag);
		cpu.SetInterruptFlag (flag);
		Assert.That (raised, Has.Count.EqualTo (2));
	}

	[Test (Description = "A flag that is set when its bit is zero is raised when the bit clears")]
	public void InverseFlag ()
	{
		var cpu = new AvrCpu (new ushort[0x100], 512);
		var flag = new InterruptConfig (0x10, ENABLE, 1, FLAGS, 0x02, inverseFlag: true);
		var raised = 0;
		cpu.InterruptFlagRaised += _ => raised++;

		cpu.SetInterruptFlag (flag); // the bit was already zero: the flag was set
		Assert.That (raised, Is.Zero);

		cpu.Mmio.Data[FLAGS] = 0x02;
		cpu.SetInterruptFlag (flag);
		Assert.That (raised, Is.EqualTo (1));
	}
}
