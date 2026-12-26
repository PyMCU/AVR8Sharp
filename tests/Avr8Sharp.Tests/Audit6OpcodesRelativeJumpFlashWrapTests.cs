using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;

namespace Avr8Sharp.Tests;

/// <summary>
/// RJMP and RCALL that leave the flash at either end, and the RET back, on the flash sizes of the five chips: 512
/// words (ATtiny13A), 4K (ATtiny85, ATtiny84), 16K (ATmega328P) and 128K (ATmega2560, 22-bit program counter).
/// </summary>
[TestFixture (typeof (SwitchDecoder))]
[TestFixture (typeof (LutDecoder))]
[TestFixture (typeof (NativeLutDecoder))]
public class Audit6OpcodesRelativeJumpFlashWrapTests<TDecoder> where TDecoder : struct, IInstructionDecoder
{
	private const ushort Ret = 0x9508;
	private const int Sp = 0x4ff;
	private static ushort Rjmp (int k) => (ushort)(0xc000 | (k & 0xfff));
	private static ushort Rcall (int k) => (ushort)(0xd000 | (k & 0xfff));

	private static AvrCpu NewCpu (int words)
	{
		var cpu = new AvrCpu (new ushort[words]);
		cpu.Mmio.Data[0x5d] = Sp & 0xff;
		cpu.Mmio.Data[0x5e] = Sp >> 8;
		return cpu;
	}

	[TestCase (512)]
	[TestCase (4096)]
	[TestCase (16384)]
	[TestCase (131072)]
	[Test (Description = "ATtiny13A 5.1: \"The ATtiny13A Program Counter (PC) is nine bits wide, thus addressing the 512 Program memory locations\" (ATmega328P: 14 bits, 16K); Instruction Set Summary: \"RJMP k: PC <- PC + k + 1\", 2 clocks; the address is taken modulo the flash, so a jump past either end lands at the other")]
	public void Rjmp_WrapsAtBothEnds (int words)
	{
		var cpu = NewCpu (words);
		cpu.ProgramMemory[words - 1] = Rjmp (1);
		cpu.Pc = (uint)(words - 1);
		new TDecoder ().Decode (cpu);
		Assert.That ((cpu.Pc, cpu.Cycles), Is.EqualTo ((1u, 2UL)), "forward from the last word");

		cpu.ProgramMemory[0] = Rjmp (-2048);
		cpu.Pc = 0;
		new TDecoder ().Decode (cpu);
		Assert.That ((cpu.Pc, cpu.Cycles), Is.EqualTo (((uint)((words - 2047) % words + words) % (uint)words, 4UL)), "back from word 0");
	}

	[TestCase (512)]
	[TestCase (4096)]
	[TestCase (16384)]
	[TestCase (131072)]
	[Test (Description = "\"RCALL k: PC <- PC + k + 1, STACK <- PC + 1\", 3 clocks (4 in the ATmega2560 summary, whose \"three-byte program counter is pushed and popped\"); \"RET: PC <- STACK\", 4 clocks (5 on the ATmega2560). An RCALL from word 0 back past the start lands at the end and its RET returns to word 1")]
	public void RcallBackFromWordZero_AndRet (int words)
	{
		var cpu = NewCpu (words);
		var wide = words > 0x10000;
		Assert.That (cpu.Pc22Bits, Is.EqualTo (wide));
		cpu.ProgramMemory[0] = Rcall (-2);
		cpu.ProgramMemory[words - 1] = Ret;
		new TDecoder ().Decode (cpu);
		var bytes = wide ? 3 : 2;
		Assert.Multiple (() => {
			Assert.That (cpu.Pc, Is.EqualTo ((uint)(words - 1)));
			Assert.That (cpu.Cycles, Is.EqualTo (wide ? 4UL : 3UL));
			Assert.That (cpu.Mmio.Data[0x5d] | cpu.Mmio.Data[0x5e] << 8, Is.EqualTo (Sp - bytes));
			Assert.That ((cpu.Mmio.Data[Sp], cpu.Mmio.Data[Sp - 1]), Is.EqualTo (((byte)1, (byte)0)), "PC + 1 = 1, low byte first");
		});
		new TDecoder ().Decode (cpu);
		Assert.Multiple (() => {
			Assert.That (cpu.Pc, Is.EqualTo (1u));
			Assert.That (cpu.Cycles, Is.EqualTo (wide ? 9UL : 7UL));
			Assert.That (cpu.Mmio.Data[0x5d] | cpu.Mmio.Data[0x5e] << 8, Is.EqualTo (Sp));
		});
	}

	[TestCase (512)]
	[TestCase (4096)]
	[TestCase (16384)]
	[TestCase (131072)]
	[Test (Description = "An RCALL in the last word forward past the end lands at word 1 and stores the wrapped return address 0, which its RET returns to")]
	public void RcallForwardFromTheLastWord_AndRet (int words)
	{
		var cpu = NewCpu (words);
		cpu.ProgramMemory[words - 1] = Rcall (1);
		cpu.ProgramMemory[1] = Ret;
		cpu.Pc = (uint)(words - 1);
		new TDecoder ().Decode (cpu);
		Assert.That (cpu.Pc, Is.EqualTo (1u));
		Assert.That ((cpu.Mmio.Data[Sp], cpu.Mmio.Data[Sp - 1], cpu.Mmio.Data[Sp - 2]), Is.EqualTo (((byte)0, (byte)0, (byte)0)));
		new TDecoder ().Decode (cpu);
		Assert.That (cpu.Pc, Is.EqualTo (0u));
	}
}
