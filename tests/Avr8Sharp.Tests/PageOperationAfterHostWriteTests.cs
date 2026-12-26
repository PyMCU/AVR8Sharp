using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// HostWritesFlash completes the RWW page operation in flight, but the clock event that would have completed it stays
/// scheduled: it completes the next page operation the boot loader starts, long before its 4.1 ms are over.
/// </summary>
[TestFixture]
public class PageOperationAfterHostWrite
{
	[Test]
	public void SecondRwwErase_AfterHostWrite_LastsItsFullTime ()
	{
		var cpu = new AvrCpu (new ushort[0x4000], 2048);
		var spm = new SelfProgrammingPeripheral (cpu, SelfProgrammingPeripheral.Atmega328PConfig, 16_000_000);
		const string erase = "ldi r30, 0\n ldi r31, 1\n ldi r16, 3\n out 0x37, r16\n spm\n spin: rjmp spin";
		new AsmProgram (erase).Compile ().Program.CopyTo (cpu.ProgBytes[0x7e00..]);
		new AsmProgram (erase).Compile ().Program.CopyTo (cpu.ProgBytes[0x7e40..]);
		var decoder = new NativeLutDecoder ();

		cpu.Pc = spm.BootStart;
		decoder.RunUntil (cpu, 50);
		Assert.That (spm.Busy, Is.True, "first erase in flight");
		var firstEnd = 50 + (ulong)(16_000_000 * SelfProgrammingPeripheral.ProgrammingTimeSeconds);

		cpu.SetProgramWord (0x10, 0x1234);    // the host writes the flash: the first erase completes now
		Assert.That (spm.Busy, Is.False, "completed by the host's write");

		decoder.RunUntil (cpu, 30_000);
		cpu.Pc = spm.BootStart + 0x20;        // the boot loader erases again
		decoder.RunUntil (cpu, 30_050);
		Assert.That (spm.Busy, Is.True, "second erase in flight");

		decoder.RunUntil (cpu, firstEnd + 1000);
		Assert.That (spm.Busy, Is.True, "the second erase started at cycle 30,000 must still be busy at cycle " + (firstEnd + 1000));
	}
}
