using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) 5.2.1, Figure 5-3: "The internal data SRAM access is performed in two clkCPU cycles", the address
/// valid in the second, where the write and the read take place. Seen through TCNT0 at clk/1, whose written value holds through
/// the cycle after the write (docs/compat/index.md, "Half clock cycles"). Also the ends of the spaces of 5.1 and 5.2 on the preset.
/// </summary>
[TestFixture]
public class Attiny13Audit5CpuDataAccessCycleAndBoundsTests
{
    const string Setup = "ldi r16, 0x01\nout 0x33, r16\nldi r16, 0x40\nldi r26, 0x52\nldi r27, 0\nldi r28, 0x50\nldi r29, 0\n";

    // The write is in cycle C; TCNT0 holds 0x40 in C + 1 and counts from C + 2
    [TestCase("out 0x32, r16", "in r20, 0x32", 0x40, TestName = "OutThenIn_ReadsTheWrittenValue")]
    [TestCase("out 0x32, r16", "nop\nin r20, 0x32", 0x41, TestName = "OutNopThenIn_ReadsOneMore")]
    [TestCase("sts 0x52, r16", "in r20, 0x32", 0x40, TestName = "StsThenIn_ReadsTheWrittenValue_TheStoreWritesInItsSecondCycle")]
    [TestCase("sts 0x52, r16", "nop\nin r20, 0x32", 0x41, TestName = "StsNopThenIn_ReadsOneMore")]
    [TestCase("st X, r16", "in r20, 0x32", 0x40, TestName = "StXThenIn_ReadsTheWrittenValue_TheStoreWritesInItsSecondCycle")]
    [TestCase("std Y+2, r16", "in r20, 0x32", 0x40, TestName = "StdThenIn_ReadsTheWrittenValue_TheStoreWritesInItsSecondCycle")]
    [TestCase("out 0x32, r16", "lds r20, 0x52", 0x41, TestName = "OutThenLds_ReadsInTheLoadsSecondCycle")]
    [TestCase("out 0x32, r16", "ld r20, X", 0x41, TestName = "OutThenLdX_ReadsInTheLoadsSecondCycle")]
    [TestCase("out 0x32, r16", "ldd r20, Y+2", 0x41, TestName = "OutThenLdd_ReadsInTheLoadsSecondCycle")]
    [TestCase("sts 0x52, r16", "lds r20, 0x52", 0x41, TestName = "StsThenLds_ReadsOneMore")]
    [Description("5.2.1: \"The internal data SRAM access is performed in two clkCPU cycles as described in Figure 5-3\": the figure has " +
                 "the address valid and the write strobe in T2, the read in T2, so a store writes and a load reads in its second cycle")]
    public void AccessInTheSecondCycle(string write, string read, int expected)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(Setup + write + "\n" + read + "\nbreak");
        sim.RunToBreak();
        Assert.That(sim.Data[20], Is.EqualTo(expected));
    }

    [TestCase("lds r20, 0xA0", TestName = "LdsAt0xA0_StopsTheRun")]
    [TestCase("sts 0xA0, r20", TestName = "StsAt0xA0_StopsTheRun")]
    [TestCase("ldi r26, 0xA0\nldi r27, 0\nld r20, X", TestName = "LdXAt0xA0_StopsTheRun")]
    [TestCase("ldi r28, 0x9F\nldi r29, 0\nstd Y+1, r20", TestName = "StdAt0xA0_StopsTheRun")]
    [Description("5.2 Figure 5-2: the data memory ends at 0x009F. The datasheet says nothing of an address above it; the emulator's rule " +
                 "(docs/compat/index.md, Known limitations): an access beyond the internal RAM stops the run with an exception")]
    public void AnAccessBeyond0x9FStopsTheRun(string asm)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(asm + "\nbreak");
        Assert.Catch<Exception>(() => sim.RunToBreak());
    }

    [Test(Description = "5.2: \"The direct addressing reaches the entire data space\": LDS and STS at 0x9F, the last byte, work")]
    public void LdsAndStsReachTheLastByte()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("ldi r16, 0x5C\nsts 0x9F, r16\nlds r20, 0x9F\nbreak");
        sim.RunToBreak();
        Assert.That(sim.Data[20], Is.EqualTo(0x5C));
    }

    [Test(Description = "5.1: \"The ATtiny13A Program Counter (PC) is nine bits wide, thus addressing the 512 Program memory locations\"; 4.1: " +
                        "\"the return address Program Counter (PC) is stored on the Stack\": RCALL in word 0x1FF stores the return address 0")]
    public void RcallInTheLastWordStoresReturnAddressZero()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                break
                .org 0x100
            sub:
                break
                .org 0x3FE
                rcall sub");
        sim.Cpu.Pc = 0x1FF;
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Pc, Is.EqualTo(0x80u), "in the subroutine");
            Assert.That(sim.Data[0x5D], Is.EqualTo(0x9D));
            Assert.That(sim.Data[0x9E] << 8 | sim.Data[0x9F], Is.Zero, "return address word 0");
        });
    }

    [Test(Description = "5.1: the PC is nine bits wide: LDS in word 0x1FF takes its address from word 0, the word after it")]
    public void LdsInTheLastWordTakesWordZeroAsItsAddress()
    {
        var sim = new ATtiny13Simulation();
        // Word 0 is the address 0x0070 (a reserved opcode, never run here); word 1 is BREAK
        sim.WithProgram(new byte[] { 0x70, 0x00, 0x98, 0x95 });
        sim.Cpu.ProgramMemory[0x1FF] = 0x9140;          // LDS r20, k
        sim.Cpu.Pc = 0x1FF;
        sim.Cpu.WriteData(0x70, 0xA7);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo(0xA7));
            Assert.That(sim.Cpu.Pc, Is.EqualTo(1u), "the PC wrapped past word 0");
        });
    }
}
