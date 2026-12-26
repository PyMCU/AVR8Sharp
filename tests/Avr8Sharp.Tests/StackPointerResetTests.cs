// A fixture in this namespace is called Cpu
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

[TestFixture]
public class StackPointerReset
{
	const int SPL = 0x5D;
	const int SPH = 0x5E;

	[TestCase (64, 0x9F, TestName = "ATtiny13: 64 bytes from 0x60")]
	[TestCase (128, 0xDF, TestName = "ATtiny24: 128 bytes from 0x60")]
	[TestCase (256, 0x15F, TestName = "ATtiny44: 256 bytes from 0x60")]
	[TestCase (512, 0x25F, TestName = "ATtiny85: 512 bytes from 0x60")]
	public void SramFrom0x60_ResetsToRamEnd (int sramBytes, int ramEnd)
	{
		var cpu = new AvrCpu (new ushort[0x400], sramBytes) { RamStart = 0x60 };

		Assert.That (cpu.Sp, Is.EqualTo (ramEnd), "after the board set RAMSTART");
		cpu.Mmio.Data[SPL] = 0x70;
		cpu.Mmio.Data[SPH] = 0;
		cpu.Reset ();
		Assert.That (cpu.Sp, Is.EqualTo (ramEnd), "after a reset");
		Assert.That (cpu.RamEnd, Is.EqualTo (ramEnd));
	}

	[Test (Description = "ATmega328P: 2 KB from 0x100 end at 0x8FF, as before")]
	public void SramFrom0x100_ResetsToTheEndOfTheDataSpace ()
	{
		var cpu = new AvrCpu (new ushort[0x4000], 0x800) { RamStart = 0x100 };

		Assert.That (cpu.Sp, Is.EqualTo (0x8FF));
	}

	[Test (Description = "ATmega2560: the data space passed in covers the extended I/O, RAMEND is 0x21FF")]
	public void SramFrom0x200_ResetsToTheEndOfTheDataSpace ()
	{
		var cpu = new AvrCpu (new ushort[0x20000], 0x2100) { RamStart = 0x200 };

		Assert.That (cpu.Sp, Is.EqualTo (0x21FF));
	}

	[Test (Description = "A board that changes RAMSTART on a running CPU does not move the stack under the firmware")]
	public void RamStartSetWhileRunning_LeavesSpAlone ()
	{
		var cpu = new AvrCpu (new ushort[0x400], 64);
		cpu.Cycles = 10;
		cpu.Mmio.Data[SPL] = 0x90;
		cpu.Mmio.Data[SPH] = 0;

		cpu.RamStart = 0x60;

		Assert.That (cpu.Sp, Is.EqualTo (0x90));
	}
}
