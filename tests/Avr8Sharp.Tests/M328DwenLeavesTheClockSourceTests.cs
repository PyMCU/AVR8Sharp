using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.Tests;

/// <summary>ATmega328P (DS40002061B) 25.3: the DWEN fuse leaves the clock to the CKSEL fuses.</summary>
[TestFixture]
public class M328DwenLeavesTheClockSourceTests
{
	[TestCase (0x62, 6, TestName = "Internal RC: 6 CK with DWEN programmed")]
	[TestCase (0xff, 16384, TestName = "Crystal: 16K CK with DWEN programmed")]
	[Description ("25.3: \"The system clock is not affected by debugWIRE and will always be the clock source selected by the CKSEL Fuses\": with DWEN (high fuse bit 6) programmed, the start-up time is still the one CKSEL and SUT give, and the fuse reads back")]
	public void Dwen_Programmed_Keeps_The_Cksel_Clock (int lowFuse, int startUp)
	{
		var cpu = new AvrCpu (new ushort[0x4000], 2048);
		var spm = new SelfProgrammingPeripheral (cpu, SelfProgrammingPeripheral.Atmega328PConfig);
		spm.HighFuse = 0x9f;   // DWEN programmed, BOOTRST unprogrammed
		spm.LowFuse = (byte)lowFuse;
		cpu.Reset ();
		Assert.Multiple (() => {
			Assert.That (cpu.OscillatorStartUpCycles, Is.EqualTo (startUp));
			Assert.That (cpu.Pc, Is.Zero);
			Assert.That (spm.HighFuse, Is.EqualTo (0x9f));
		});
	}
}
