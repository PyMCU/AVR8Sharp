using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ICALL and EICALL on a part with a 22-bit program counter (the ATmega2560's 128K words): the return address of a call
/// in the last word is the wrapped PC, three bytes of it are pushed, and the clocks are those of the ATmega2560's
/// Instruction Set Summary. Then the emulator's stack limit (<see cref="AvrCpu.StackLowLimit"/>) for ICALL with a 16-bit
/// and a 22-bit PC and for CALL with a 22-bit PC: the lowest byte the push writes is what is checked.
/// </summary>
[TestFixture(typeof(SwitchDecoder))]
[TestFixture(typeof(LutDecoder))]
[TestFixture(typeof(NativeLutDecoder))]
public class Audit6OpcodesIndirectCallWrapAndStackLimitTests<TDecoder> where TDecoder : struct, IInstructionDecoder
{
    private const ushort Icall = 0x9509, Eicall = 0x9519, Call = 0x940E;

    [TestCase(Icall, 4UL, TestName = "ICALL at 0x1FFFF")]
    [TestCase(Eicall, 4UL, TestName = "EICALL at 0x1FFFF")]
    [Description("ATmega640/1280/1281/2560/2561 (2549Q) 34, Instruction Set Summary: ICALL \"PC <- Z\" 4 clocks, EICALL \"PC <- (EIND:Z)\" " +
                 "4 clocks; 7.2 \"During interrupts and subroutine calls, the return address Program Counter (PC) is stored on the Stack\"; " +
                 "the 256K-byte flash is 128K words, so the PC after the last word 0x1FFFF is 0x00000 and that is the return address, " +
                 "three bytes of it")]
    public void IndirectCallFromTheLastWord_PushesTheWrappedThreeBytePc(ushort opcode, ulong clocks)
    {
        var cpu = new AvrCpu(new ushort[0x20000]) { Pc = 0x1FFFF };
        cpu.ProgramMemory[0x1FFFF] = opcode;
        cpu.Mmio.Data[0x5C] = 0; // EIND
        cpu.SetReg16(30, 0x0123);
        cpu.SetReg16(93, 0x1000);
        cpu.Mmio.Data[0x1000] = 0xAA; cpu.Mmio.Data[0x0FFF] = 0xAA; cpu.Mmio.Data[0x0FFE] = 0xAA;
        new TDecoder().Decode(cpu);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.Pc, Is.EqualTo(0x0123u));
            Assert.That(cpu.Cycles, Is.EqualTo(clocks));
            Assert.That(cpu.Mmio.Data[0x1000], Is.EqualTo(0x00), "PC7:0");
            Assert.That(cpu.Mmio.Data[0x0FFF], Is.EqualTo(0x00), "PC15:8");
            Assert.That(cpu.Mmio.Data[0x0FFE], Is.EqualTo(0x00), "PC21:16: bit 17 is no bit of the PC");
            Assert.That(cpu.Sp, Is.EqualTo(0x0FFD));
        });
    }

    [TestCase(0x4000, Icall, 0x101, false, TestName = "ICALL, 16-bit PC, SP = limit + 1: the push ends at the limit")]
    [TestCase(0x4000, Icall, 0x100, true, TestName = "ICALL, 16-bit PC, SP = limit: the push reaches limit - 1")]
    [TestCase(0x20000, Icall, 0x102, false, TestName = "ICALL, 22-bit PC, SP = limit + 2: the push ends at the limit")]
    [TestCase(0x20000, Icall, 0x101, true, TestName = "ICALL, 22-bit PC, SP = limit + 1: the push reaches limit - 1")]
    [TestCase(0x20000, Call, 0x102, false, TestName = "CALL, 22-bit PC, SP = limit + 2: the push ends at the limit")]
    [TestCase(0x20000, Call, 0x101, true, TestName = "CALL, 22-bit PC, SP = limit + 1: the push reaches limit - 1")]
    [Description("The emulator's stack limit (Cpu.StackLowLimit, AvrStackOverflowException): a call whose return address would be written " +
                 "below it stops the run, one that ends exactly on it does not; two bytes with a 16-bit PC, three with a 22-bit PC")]
    public void CallAtTheStackLimit(int flashWords, ushort opcode, int sp, bool throws)
    {
        var cpu = new AvrCpu(new ushort[flashWords]) { StackLowLimit = 0x100 };
        cpu.ProgramMemory[0] = opcode;
        cpu.ProgramMemory[1] = 0x0040;
        cpu.SetReg16(30, 0x0040);
        cpu.SetReg16(93, (ushort)sp);
        if (throws)
        {
            var ex = Assert.Throws<AvrStackOverflowException>(() => new TDecoder().Decode(cpu));
            Assert.That((ex!.Address, cpu.Sp), Is.EqualTo((0xFF, (ushort)sp)));
        }
        else
        {
            new TDecoder().Decode(cpu);
            Assert.That((cpu.Pc, cpu.Sp), Is.EqualTo((0x40u, (ushort)(sp - (flashWords > 0x10000 ? 3 : 2)))));
        }
    }
}
