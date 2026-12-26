using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The store handlers of Opcodes.cs (STS, ST and STD through X, Y and Z) and the interrupt entry of Interrupt.cs:
/// the cycle of each store's write, the 16-bit wrap of the pointers and of a displacement, the reading taken for
/// the combinations the manual calls undefined, and the stack limit, the vector base and SREG at the entry.
/// </summary>
[TestFixture(typeof(SwitchDecoder))]
[TestFixture(typeof(LutDecoder))]
[TestFixture(typeof(NativeLutDecoder))]
public class Audit6OpcodesStoresAndInterruptEntryTests<TDecoder> where TDecoder : struct, IInstructionDecoder
{
    private const ushort Target = 0x40;

    // opcode with r16, pointer register, pointer value that makes the access reach Target, second word
    public static IEnumerable<TestCaseData> Stores()
    {
        yield return new TestCaseData((ushort)0x9300, 0, 0, (int)Target).SetName("STS r16 writes in its second cycle");
        yield return new TestCaseData((ushort)0x930C, 26, (int)Target, -1).SetName("ST X writes in its second cycle");
        yield return new TestCaseData((ushort)0x930D, 26, (int)Target, -1).SetName("ST X+ writes in its second cycle");
        yield return new TestCaseData((ushort)0x930E, 26, Target + 1, -1).SetName("ST -X writes in its second cycle");
        yield return new TestCaseData((ushort)0x8308, 28, (int)Target, -1).SetName("ST Y writes in its second cycle");
        yield return new TestCaseData((ushort)0x9309, 28, (int)Target, -1).SetName("ST Y+ writes in its second cycle");
        yield return new TestCaseData((ushort)0x930A, 28, Target + 1, -1).SetName("ST -Y writes in its second cycle");
        yield return new TestCaseData((ushort)0x8309, 28, Target - 1, -1).SetName("STD Y+1 writes in its second cycle");
        yield return new TestCaseData((ushort)0x8300, 30, (int)Target, -1).SetName("ST Z writes in its second cycle");
        yield return new TestCaseData((ushort)0x9301, 30, (int)Target, -1).SetName("ST Z+ writes in its second cycle");
        yield return new TestCaseData((ushort)0x9302, 30, Target + 1, -1).SetName("ST -Z writes in its second cycle");
        yield return new TestCaseData((ushort)0x8301, 30, Target - 1, -1).SetName("STD Z+1 writes in its second cycle");
    }

    private static void SetWord(AvrCpu cpu, int address, int value)
    {
        cpu.Mmio.Data[address] = (byte)value;
        cpu.Mmio.Data[address + 1] = (byte)(value >> 8);
    }

    private static int Word(AvrCpu cpu, int address) => cpu.Mmio.Data[address] | cpu.Mmio.Data[address + 1] << 8;

    [TestCaseSource(nameof(Stores))]
    [Description("ATmega328P 8.3.1, Figure 8-4 (On-chip Data SRAM Access Cycles): the write in T2; docs/compat/index.md, The model of time: \"LD, LDD, LDS, ST, STD and STS take two and make their access in the second\"")]
    public void EachStoreHandlerWritesInItsSecondCycle(ushort opcode, int pointer, int value, int word2)
    {
        var cpu = new AvrCpu(new ushort[0x4000], 2048);
        cpu.ProgramMemory[0] = opcode;
        if (word2 >= 0) cpu.ProgramMemory[1] = (ushort)word2;
        if (pointer != 0) SetWord(cpu, pointer, value);
        cpu.Mmio.Data[16] = 0x5A;
        ulong hookCycles = 0, hookEventCycle = 0;
        cpu.Mmio.RegisterWrite(Target, (_, _, _, _) => { hookCycles = cpu.Cycles; hookEventCycle = cpu.EventCycle; return false; });
        // A clock event at the start of the second cycle is served before the access made in that cycle
        cpu.ScheduleClockEvent(() => cpu.Mmio.Data[Target] = 0x11, 1);
        var start = cpu.Cycles;
        Assert.That(start, Is.EqualTo(0UL));

        new TDecoder().Decode(cpu);

        Assert.Multiple(() =>
        {
            Assert.That(hookCycles - start, Is.EqualTo(1UL), "the write is made in cycle 1, counted from 0");
            Assert.That(hookEventCycle - start, Is.EqualTo(2UL), "and is in effect from cycle 2");
            Assert.That(cpu.Mmio.Data[Target], Is.EqualTo(0x5A), "the event of cycle 1 came first, the write after it");
            Assert.That(cpu.Cycles - start, Is.EqualTo(2UL));
            Assert.That(cpu.Pc, Is.EqualTo(word2 >= 0 ? 2u : 1u));
        });
    }

    // A data space of a full 64 KB, as the ATmega2560's with the external memory interface: 0xFFFF exists
    private static AvrCpu FullDataSpace() => new(new ushort[0x4000], 0x10000 - 0x100);

    [TestCase((ushort)0x930D, 26, TestName = "ST X+ from 0xFFFF stores at 0xFFFF and wraps X to 0x0000")]
    [TestCase((ushort)0x9309, 28, TestName = "ST Y+ from 0xFFFF stores at 0xFFFF and wraps Y to 0x0000")]
    [TestCase((ushort)0x9301, 30, TestName = "ST Z+ from 0xFFFF stores at 0xFFFF and wraps Z to 0x0000")]
    [Description("ISM DS40002198A, ST sections: \"Memory access is limited to the current data segment of 64 KB\"; (ii) \"DS(X) <- Rr, X <- X+1\"")]
    public void PostIncrementWrapsAtTheTopOfTheDataSpace(ushort opcode, int pointer)
    {
        var cpu = FullDataSpace();
        cpu.ProgramMemory[0] = opcode;
        SetWord(cpu, pointer, 0xFFFF);
        cpu.Mmio.Data[16] = 0xA5;
        new TDecoder().Decode(cpu);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.Mmio.Data[0xFFFF], Is.EqualTo(0xA5));
            Assert.That(Word(cpu, pointer), Is.EqualTo(0x0000));
        });
    }

    [TestCase((ushort)0x930E, 26, TestName = "ST -X from 0x0000 wraps X to 0xFFFF and stores there")]
    [TestCase((ushort)0x930A, 28, TestName = "ST -Y from 0x0000 wraps Y to 0xFFFF and stores there")]
    [TestCase((ushort)0x9302, 30, TestName = "ST -Z from 0x0000 wraps Z to 0xFFFF and stores there")]
    [Description("ISM DS40002198A, ST sections: \"Memory access is limited to the current data segment of 64 KB\"; (iii) \"X <- X - 1, DS(X) <- Rr\"")]
    public void PreDecrementWrapsAtTheBottomOfTheDataSpace(ushort opcode, int pointer)
    {
        var cpu = FullDataSpace();
        cpu.ProgramMemory[0] = opcode;
        SetWord(cpu, pointer, 0x0000);
        cpu.Mmio.Data[16] = 0xA5;
        new TDecoder().Decode(cpu);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.Mmio.Data[0xFFFF], Is.EqualTo(0xA5));
            Assert.That(Word(cpu, pointer), Is.EqualTo(0xFFFF));
        });
    }

    [TestCase((ushort)0xA208, 28, TestName = "STD Y+32 from Y = 0xFFF0 stores into r16")]
    [TestCase((ushort)0xA200, 30, TestName = "STD Z+32 from Z = 0xFFF0 stores into r16")]
    [Description("ISM DS40002198A, ST (STD) sections: \"Memory access is limited to the current data segment of 64 KB\": Y + q is taken modulo 64 KB")]
    public void DisplacementWrapsAtSixteenBits(ushort opcode, int pointer)
    {
        var cpu = new AvrCpu(new ushort[0x4000], 2048);
        cpu.ProgramMemory[0] = opcode; // STD Ptr+32, r0
        SetWord(cpu, pointer, 0xFFF0);
        cpu.Mmio.Data[0] = 0xC3;
        new TDecoder().Decode(cpu);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.Mmio.Data[16], Is.EqualTo(0xC3));
            Assert.That(Word(cpu, pointer), Is.EqualTo(0xFFF0), "the pointer is unchanged");
        });
    }

    // ISM DS40002198A, ST sections: "The result of these combinations is undefined: ST X+, r26 ... ST -X, r27" and the
    // same for Y and Z. The emulator stores the register's value from before the pointer changes, then leaves the
    // pointer incremented or decremented.
    [TestCase((ushort)0x93AD, 26, 0x0200, 0x0200, 0x00, 0x0201, TestName = "ST X+, r26 stores the old r26 and leaves X + 1")]
    [TestCase((ushort)0x93BD, 26, 0x02FF, 0x02FF, 0x02, 0x0300, TestName = "ST X+, r27 stores the old r27 and leaves X + 1")]
    [TestCase((ushort)0x93AE, 26, 0x0200, 0x01FF, 0x00, 0x01FF, TestName = "ST -X, r26 stores the old r26 and leaves X - 1")]
    [TestCase((ushort)0x93BE, 26, 0x0300, 0x02FF, 0x03, 0x02FF, TestName = "ST -X, r27 stores the old r27 and leaves X - 1")]
    [TestCase((ushort)0x93C9, 28, 0x0200, 0x0200, 0x00, 0x0201, TestName = "ST Y+, r28 stores the old r28 and leaves Y + 1")]
    [TestCase((ushort)0x93CA, 28, 0x0200, 0x01FF, 0x00, 0x01FF, TestName = "ST -Y, r28 stores the old r28 and leaves Y - 1")]
    [TestCase((ushort)0x93E1, 30, 0x0200, 0x0200, 0x00, 0x0201, TestName = "ST Z+, r30 stores the old r30 and leaves Z + 1")]
    [TestCase((ushort)0x93E2, 30, 0x0200, 0x01FF, 0x00, 0x01FF, TestName = "ST -Z, r30 stores the old r30 and leaves Z - 1")]
    [Description("The reading taken for the combinations the ISM calls undefined (no datasheet of the five says more)")]
    public void UndefinedCombinationsStoreTheOldRegister(ushort opcode, int pointer, int before, int address, int stored, int after)
    {
        var cpu = new AvrCpu(new ushort[0x4000], 2048);
        cpu.ProgramMemory[0] = opcode;
        SetWord(cpu, pointer, before);
        cpu.Mmio.Data[address] = 0xEE;
        new TDecoder().Decode(cpu);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.Mmio.Data[address], Is.EqualTo(stored));
            Assert.That(Word(cpu, pointer), Is.EqualTo(after));
            Assert.That(cpu.Cycles, Is.EqualTo(2UL));
        });
    }

    [TestCase(false, 0x101, false, TestName = "Interrupt entry, 16-bit PC: SP one above the limit pushes both bytes")]
    [TestCase(false, 0x100, true, TestName = "Interrupt entry, 16-bit PC: SP at the limit is an overflow")]
    [TestCase(true, 0x102, false, TestName = "Interrupt entry, 22-bit PC: SP two above the limit pushes three bytes")]
    [TestCase(true, 0x101, true, TestName = "Interrupt entry, 22-bit PC: SP one above the limit is an overflow")]
    [Description("ATmega328P 7.5: \"the Stack Pointer must be set to point above start of the SRAM\"; the documented reading: a push below StackLowLimit stops the run with AvrStackOverflowException and changes nothing")]
    public void InterruptEntryHonoursTheStackLowLimit(bool pc22, int sp, bool overflows)
    {
        var cpu = new AvrCpu(new ushort[pc22 ? 0x20000 : 0x4000], 2048);
        Assert.That(cpu.Pc22Bits, Is.EqualTo(pc22));
        cpu.StackLowLimit = 0x100;
        cpu.Pc = 0x123;
        SetWord(cpu, 93, sp);
        cpu.Mmio.Data[95] = 0x80;
        if (overflows)
        {
            Assert.Throws<AvrStackOverflowException>(() => Interrupt.DoInterrupt(cpu, 2));
            Assert.Multiple(() =>
            {
                Assert.That(Word(cpu, 93), Is.EqualTo(sp));
                Assert.That(cpu.Pc, Is.EqualTo(0x123u));
                Assert.That(cpu.Mmio.Data[95], Is.EqualTo(0x80));
                Assert.That(cpu.Cycles, Is.EqualTo(0UL));
            });
            return;
        }
        Interrupt.DoInterrupt(cpu, 2);
        Assert.Multiple(() =>
        {
            Assert.That(Word(cpu, 93), Is.EqualTo(sp - (pc22 ? 3 : 2)));
            Assert.That(cpu.Mmio.Data[sp], Is.EqualTo(0x23), "the low byte at SP");
            Assert.That(cpu.Mmio.Data[sp - 1], Is.EqualTo(0x01));
            Assert.That(cpu.Pc, Is.EqualTo(2u));
        });
    }

    [Test(Description = "With StackLowLimit left at 0 a stack pointer at 0x0000 cannot take the two bytes of the return address: the entry stops the run with AvrStackOverflowException, not an array index error")]
    public void InterruptEntryWithTheStackPointerAtZeroIsAnOverflow()
    {
        var cpu = new AvrCpu(new ushort[0x4000], 2048);
        SetWord(cpu, 93, 0);
        Assert.Throws<AvrStackOverflowException>(() => Interrupt.DoInterrupt(cpu, 2));
    }

    [Test(Description = "ATmega328P 7.7: \"When an interrupt occurs, the Global Interrupt Enable I-bit is cleared\"; the entry clears I and nothing else of SREG")]
    public void InterruptEntryClearsOnlyTheIBit()
    {
        var cpu = new AvrCpu(new ushort[0x4000], 2048);
        SetWord(cpu, 93, 0x8FF);
        cpu.Mmio.Data[95] = 0xFF;
        cpu._sregArith = 0x3F;
        Interrupt.DoInterrupt(cpu, 2);
        Assert.That(cpu.Sreg, Is.EqualTo(0x7F));
    }

    [Test(Description = "ATmega328P 12.4, Table 12-6 note 2: \"When the IVSEL bit in MCUCR is set, Interrupt Vectors will be moved to the start of the Boot Flash Section. The address of each Interrupt Vector will then be the address in this table added to the start address of the Boot Flash Section\"")]
    public void InterruptEntryAddsTheVectorBase()
    {
        var cpu = new AvrCpu(new ushort[0x4000], 2048);
        SetWord(cpu, 93, 0x8FF);
        cpu._vectorBase = 0x3800;
        Interrupt.DoInterrupt(cpu, 0x1A);
        Assert.That(cpu.Pc, Is.EqualTo(0x381Au));
    }
}
