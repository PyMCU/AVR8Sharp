using AVR8Sharp.Core.Decoders;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P (DS40002061B) 7.1 and 8.2: the return address a call stores is the Program Counter, and the PC is 14 bits
/// wide. A call from the last words of the flash must store the wrapped PC, 0x0000, not 0x4000.
/// </summary>
[TestFixture(typeof(SwitchDecoder))]
[TestFixture(typeof(LutDecoder))]
[TestFixture(typeof(NativeLutDecoder))]
public class FlashEndWrapTests<TDecoder> where TDecoder : struct, IInstructionDecoder
{
    [TestCase(0x3FFF, new ushort[] { 0xD000 }, TestName = "RCALL .+0 at 0x3FFF")]
    [TestCase(0x3FFF, new ushort[] { 0x9509 }, TestName = "ICALL at 0x3FFF")]
    [TestCase(0x3FFE, new ushort[] { 0x940E, 0x0000 }, TestName = "CALL 0 at 0x3FFE")]
    [Description("7.1: \"During interrupts and subroutine calls, the return address Program Counter (PC) is stored on the Stack\"; 8.2: " +
                 "\"ATmega...328/P Program Counter (PC) is ... 14 bits wide, thus addressing the ... 16K program memory locations\": " +
                 "the PC after a call in the last words is 0x0000, and that is what goes on the stack")]
    public void CallFromTheLastWords_StoresTheFourteenBitPc(int at, ushort[] words)
    {
        var cpu = new AvrCpu(new ushort[0x4000], 2048) { Pc = (uint)at };
        for (var i = 0; i < words.Length; i++) cpu.ProgramMemory[at + i] = words[i];
        cpu.Mmio.Data[30] = 0; cpu.Mmio.Data[31] = 0; // Z = 0 for ICALL
        cpu.SetReg16(93, 0x8FF);
        new TDecoder().Decode(cpu);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.Pc, Is.EqualTo(0u));
            Assert.That(cpu.Mmio.Data[0x8FF], Is.EqualTo(0x00), "PCL");
            Assert.That(cpu.Mmio.Data[0x8FE], Is.EqualTo(0x00), "PCH: bit 14 is no bit of the PC");
        });
    }

    [TestCase(new ushort[] { 0x940C, 0x0123 }, 0x0123u, TestName = "JMP at 0x3FFF takes its address from word 0")]
    [TestCase(new ushort[] { 0x940E, 0x0123 }, 0x0123u, TestName = "CALL at 0x3FFF takes its address from word 0")]
    [Description("8.2: the 14-bit PC addresses 16K locations, so the word after 0x3FFF is 0x0000 (as the PC wraps after any instruction " +
                 "there): a two-word instruction in the last word reads its second word at 0x0000")]
    public void TwoWordInstructionInTheLastWord_ReadsItsSecondWordAtZero(ushort[] words, uint target)
    {
        var cpu = new AvrCpu(new ushort[0x4000], 2048) { Pc = 0x3FFF };
        cpu.ProgramMemory[0x3FFF] = words[0];
        cpu.ProgramMemory[0] = words[1];
        cpu.SetReg16(93, 0x8FF);
        new TDecoder().Decode(cpu);
        Assert.That(cpu.Pc, Is.EqualTo(target));
    }

    [TestCase(0x9100, TestName = "LDS r16 at 0x3FFF takes its address from word 0")]
    [TestCase(0x9300, TestName = "STS r16 at 0x3FFF takes its address from word 0")]
    [Description("8.2: as above, for LDS and STS: the address in word 0x0000, the next instruction at 0x0001")]
    public void LdsStsInTheLastWord_ReadItsSecondWordAtZero(int opcode)
    {
        var cpu = new AvrCpu(new ushort[0x4000], 2048) { Pc = 0x3FFF };
        cpu.ProgramMemory[0x3FFF] = (ushort)opcode;
        cpu.ProgramMemory[0] = 0x0200;
        cpu.Mmio.Data[16] = 0x5A;
        cpu.Mmio.Data[0x200] = 0xA5;
        new TDecoder().Decode(cpu);
        Assert.That((cpu.Pc, cpu.Mmio.Data[16], cpu.Mmio.Data[0x200]), Is.EqualTo(opcode == 0x9100 ? (1u, (byte)0xA5, (byte)0xA5) : (1u, (byte)0x5A, (byte)0x5A)));
    }

    [Test(Description = "8.2 and 37 SBRC (\"if (Rr(b)=0) PC <- PC + 2 or 3\"): a skip in the last word over a two-word instruction at 0x0000 lands at 0x0002")]
    public void SkipInTheLastWord_OverATwoWordInstructionAtZero()
    {
        var cpu = new AvrCpu(new ushort[0x4000], 2048) { Pc = 0x3FFF };
        cpu.ProgramMemory[0x3FFF] = 0xFC00; // SBRC r0, 0 with r0 = 0
        cpu.ProgramMemory[0] = 0x940C; cpu.ProgramMemory[1] = 0x0123; // JMP 0x123
        new TDecoder().Decode(cpu);
        Assert.That((cpu.Pc, cpu.Cycles), Is.EqualTo((2u, 3UL)));
    }
}
