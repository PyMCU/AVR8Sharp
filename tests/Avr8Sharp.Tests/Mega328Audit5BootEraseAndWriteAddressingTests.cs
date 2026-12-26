using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>ATmega328P (DS40002061B) 27.7: the page erase and the page write each take the page Z gives them.</summary>
[TestFixture]
public class Mega328Audit5BootEraseAndWriteAddressingTests
{
	private const ushort Break = 0x9598;

	[Test (Description = "27.7: \"Note that the Page Erase and Page Write operations are addressed independently\": an erase of the page at word 0x80 and a write to the page at word 0xC0 erase the first and write the buffer over the second, which was not erased, so it holds the AND of both")]
	public void The_Erase_And_The_Write_Take_Their_Own_Page ()
	{
		var cpu = new AvrCpu (new ushort[0x4000], 2048);
		_ = new SelfProgrammingPeripheral (cpu, SelfProgrammingPeripheral.Atmega328PConfig);
		for (var i = 0; i < 0x3f00; i++) cpu.ProgramMemory[i] = 0x1234;
		new AsmProgram (@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			out 0x37, r16
			spm
		w1:	in r17, 0x37
			sbrc r17, 0
			rjmp w1
			ldi r16, 0x0f
			mov r0, r16
			ldi r16, 0xf0
			mov r1, r16
			ldi r16, 0x01
			out 0x37, r16
			spm
			ldi r31, 0x01
			ldi r30, 0x80
			ldi r16, 0x05
			out 0x37, r16
			spm
		w2:	in r17, 0x37
			sbrc r17, 0
			rjmp w2
			ldi r16, 0x11
			out 0x37, r16
			spm
			break").Compile ().Program.CopyTo (cpu.ProgBytes[0x7e00..]);
		cpu.Pc = 0x3f00;
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 2_000_000 && cpu.ProgramMemory[cpu.Pc] != Break; i++) {
			decoder.Decode (cpu);
			cpu.Tick ();
		}
		Assert.Multiple (() => {
			Assert.That (cpu.ProgramMemory[cpu.Pc], Is.EqualTo (Break), "ran to the end");
			Assert.That (cpu.ProgramMemory[0x80], Is.EqualTo (0xffff), "the erased page");
			Assert.That (cpu.ProgramMemory[0xc0], Is.EqualTo (0x1234 & 0xf00f), "the written page, not erased first");
			Assert.That (cpu.ProgramMemory[0xc1], Is.EqualTo (0x1234), "the rest of the written page");
		});
	}
}
