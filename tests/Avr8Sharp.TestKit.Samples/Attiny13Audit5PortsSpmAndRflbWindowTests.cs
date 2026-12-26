using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) chapter 16, the windows in clock cycles that follow a write of SPMCSR, with firmware on the
/// ATtiny13 preset: the SPM within four cycles (16.1, 16.2), the command bits' auto-clear after four cycles (16.9.1) and
/// the LPM within three cycles of RFLB (16.6.1). The write is made by OUT in cycle c and by STS, whose write is in its
/// second cycle; "within four clock cycles" takes the SPM up to cycle c + 4 (docs/compat/index.md).
/// </summary>
[TestFixture]
public class Attiny13Audit5PortsSpmAndRflbWindowTests
{
    static ATtiny13Simulation Programmer(string asm)
    {
        var sim = new ATtiny13Simulation();
        sim.SelfProgramming.HighFuse = 0xEF;     // SELFPRGEN programmed
        sim.WithAsm(asm);
        return sim;
    }

    static string Nops(int count) => string.Concat(Enumerable.Repeat("nop\n", count));

    [TestCase("out 0x37, r17", 3, true, TestName = "Page erase: OUT SPMCSR in c, SPM in c + 4 erases")]
    [TestCase("out 0x37, r17", 4, false, TestName = "Page erase: OUT SPMCSR in c, SPM in c + 5 does nothing")]
    [TestCase("sts 0x57, r17", 3, true, TestName = "Page erase: STS SPMCSR writing in c, SPM in c + 4 erases")]
    [TestCase("sts 0x57, r17", 4, false, TestName = "Page erase: STS SPMCSR writing in c, SPM in c + 5 does nothing")]
    [TestCase("out 0x37, r17", 0, true, TestName = "Page erase: OUT SPMCSR in c, SPM in c + 1 erases")]
    [Description("16.1: \"To execute Page Erase, set up the address in the Z-pointer, write \"00000011\" to SPMCSR and execute SPM " +
                 "within four clock cycles after writing SPMCSR.\" 16.9.1 PGERS: \"the next SPM instruction within four clock cycles " +
                 "executes Page Erase\"")]
    public void PageEraseTakesAnSpmWithinFourCycles(string write, int nops, bool erased)
    {
        var sim = Programmer($"""
                ldi r30, 0x00
                ldi r31, 0x02       ; word 0x100
                ldi r17, 0x03
                {write}
                {Nops(nops)}spm
                break
            """);
        sim.Cpu.ProgramMemory[0x100] = 0x1234;
        sim.RunToBreak();
        Assert.That(sim.Cpu.ProgramMemory[0x100], Is.EqualTo(erased ? 0xFFFF : 0x1234));
    }

    [TestCase("out 0x37, r17", 3, true, TestName = "Page load: OUT SPMCSR in c, SPM in c + 4 loads the word")]
    [TestCase("out 0x37, r17", 4, false, TestName = "Page load: OUT SPMCSR in c, SPM in c + 5 loads nothing")]
    [TestCase("sts 0x57, r17", 3, true, TestName = "Page load: STS SPMCSR writing in c, SPM in c + 4 loads the word")]
    [TestCase("sts 0x57, r17", 4, false, TestName = "Page load: STS SPMCSR writing in c, SPM in c + 5 loads nothing")]
    [Description("16.2: \"To write an instruction word, set up the address in the Z-pointer and data in R1:R0, write \"00000001\" " +
                 "to SPMCSR and execute SPM within four clock cycles after writing SPMCSR.\" The page is then erased and written")]
    public void PageLoadTakesAnSpmWithinFourCycles(string write, int nops, bool loaded)
    {
        var sim = Programmer($"""
                ldi r30, 0x00
                ldi r31, 0x02
                ldi r16, 0x5A
                mov r0, r16
                mov r1, r16
                ldi r17, 0x01
                {write}
                {Nops(nops)}spm
                ldi r17, 0x03
                out 0x37, r17
                spm
                ldi r17, 0x05
                out 0x37, r17
                spm
                break
            """);
        sim.RunToBreak();
        Assert.That(sim.Cpu.ProgramMemory[0x100], Is.EqualTo(loaded ? 0x5A5A : 0xFFFF));
    }

    [TestCase("out 0x37, r17", 3, true, TestName = "Page write: OUT SPMCSR in c, SPM in c + 4 writes the page")]
    [TestCase("out 0x37, r17", 4, false, TestName = "Page write: OUT SPMCSR in c, SPM in c + 5 writes nothing")]
    [TestCase("sts 0x57, r17", 3, true, TestName = "Page write: STS SPMCSR writing in c, SPM in c + 4 writes the page")]
    [TestCase("sts 0x57, r17", 4, false, TestName = "Page write: STS SPMCSR writing in c, SPM in c + 5 writes nothing")]
    [Description("16.3: \"To execute Page Write, set up the address in the Z-pointer, write \"00000101\" to SPMCSR and execute SPM " +
                 "within four clock cycles after writing SPMCSR.\" A word is loaded and the page erased first")]
    public void PageWriteTakesAnSpmWithinFourCycles(string write, int nops, bool written)
    {
        var sim = Programmer($"""
                ldi r30, 0x00
                ldi r31, 0x02
                ldi r16, 0x5A
                mov r0, r16
                mov r1, r16
                ldi r17, 0x01
                out 0x37, r17
                spm
                ldi r17, 0x03
                out 0x37, r17
                spm
                ldi r17, 0x05
                {write}
                {Nops(nops)}spm
                break
            """);
        sim.RunToBreak();
        Assert.That(sim.Cpu.ProgramMemory[0x100], Is.EqualTo(written ? 0x5A5A : 0xFFFF));
    }

    [TestCase(0x01, "out 0x37, r17", "in r20, 0x37", 3, true, TestName = "SELFPRGEN: OUT in c, IN in c + 4 reads it set")]
    [TestCase(0x01, "out 0x37, r17", "in r20, 0x37", 4, false, TestName = "SELFPRGEN: OUT in c, IN in c + 5 reads it clear")]
    [TestCase(0x01, "out 0x37, r17", "lds r20, 0x57", 2, true, TestName = "SELFPRGEN: OUT in c, LDS reading in c + 4 reads it set")]
    [TestCase(0x01, "out 0x37, r17", "lds r20, 0x57", 3, false, TestName = "SELFPRGEN: OUT in c, LDS reading in c + 5 reads it clear")]
    [TestCase(0x01, "sts 0x57, r17", "in r20, 0x37", 3, true, TestName = "SELFPRGEN: STS writing in c, IN in c + 4 reads it set")]
    [TestCase(0x01, "sts 0x57, r17", "in r20, 0x37", 4, false, TestName = "SELFPRGEN: STS writing in c, IN in c + 5 reads it clear")]
    [TestCase(0x03, "out 0x37, r17", "in r20, 0x37", 3, true, TestName = "PGERS: OUT in c, IN in c + 4 reads it set")]
    [TestCase(0x03, "out 0x37, r17", "in r20, 0x37", 4, false, TestName = "PGERS: OUT in c, IN in c + 5 reads it clear")]
    [TestCase(0x05, "out 0x37, r17", "lds r20, 0x57", 2, true, TestName = "PGWRT: OUT in c, LDS reading in c + 4 reads it set")]
    [TestCase(0x05, "out 0x37, r17", "lds r20, 0x57", 3, false, TestName = "PGWRT: OUT in c, LDS reading in c + 5 reads it clear")]
    [Description("16.9.1 SELFPRGEN: \"This bit enables the SPM instruction for the next four clock cycles ... The SELFPRGEN bit will " +
                 "auto-clear upon completion of an SPM instruction, or if no SPM instruction is executed within four clock cycles\"; " +
                 "PGERS and PGWRT: \"will auto-clear upon completion of a Page Erase, or if no SPM instruction is executed within four " +
                 "clock cycles\". SELFPRGEN fuse unprogrammed, no SPM")]
    public void CommandBitsReadSetForFourCycles(int command, string write, string read, int nops, bool set)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm($"""
                ldi r17, {command}
                {write}
                {Nops(nops)}{read}
                break
            """);
        sim.RunToBreak();
        Assert.That(sim.Data[20], Is.EqualTo(set ? command : 0));
    }

    [TestCase("out 0x37, r16", 2, true, TestName = "RFLB: OUT in c, LPM in c + 3 reads the low fuse")]
    [TestCase("out 0x37, r16", 3, false, TestName = "RFLB: OUT in c, LPM in c + 4 reads the flash")]
    [TestCase("sts 0x57, r16", 2, true, TestName = "RFLB: STS writing in c, LPM in c + 3 reads the low fuse")]
    [TestCase("sts 0x57, r16", 3, false, TestName = "RFLB: STS writing in c, LPM in c + 4 reads the flash")]
    [Description("16.6.1: \"Issuing an LPM instruction within three CPU cycles after RFLB and SELFPRGEN bits have been set in SPMCSR " +
                 "will return lock bit values in the destination register ... When RFLB and SELFPRGEN are cleared, LPM functions " +
                 "normally\"; 16.6.2: Z = 0x0000 reads the Fuse Low Byte (0x7A on the preset); 16.9.1 RFLB: \"An LPM instruction " +
                 "within three cycles after RFLB and SELFPRGEN are set\"")]
    public void RflbTakesAnLpmWithinThreeCycles(string write, int nops, bool fuse)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm($"""
                ldi r30, 0x00
                ldi r31, 0x00
                ldi r16, 0x09
                {write}
                {Nops(nops)}lpm r20, Z
                break
            """);
        sim.RunToBreak();
        Assert.That(sim.Data[20], Is.EqualTo(fuse ? 0x7A : sim.Cpu.ProgramMemory[0] & 0xFF));
    }

    [Test(Description = "16.1/16.3 notes: \"The CPU is halted during the Page Erase operation\", \"during the Page Write operation\"; " +
                        "16.9.1: \"During Page Erase and Page Write, the SELFPRGEN bit remains high until the operation is completed\"; " +
                        "16.8 Table 16-1: 3.7 to 4.5 ms per operation. The instruction after each SPM runs after the operation and " +
                        "reads SPMCSR cleared")]
    public void PageEraseAndWriteHaltTheCpuForTheirTime()
    {
        var sim = Programmer("""
                ldi r30, 0x00
                ldi r31, 0x02
                ldi r17, 0x03
                out 0x37, r17
                spm
                in r20, 0x37
                ldi r17, 0x05
                out 0x37, r17
                spm
                in r21, 0x37
                break
            """);
        var cpu = sim.Cpu;
        sim.RunToWordAddress(4);                 // the SPM of the erase
        var erase = cpu.Cycles;
        sim.RunToWordAddress(5);
        var eraseCycles = cpu.Cycles - erase;
        sim.RunToWordAddress(8);                 // the SPM of the write
        var write = cpu.Cycles;
        sim.RunToWordAddress(9);
        var writeCycles = cpu.Cycles - write;
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(eraseCycles / 9600.0, Is.InRange(3.7, 4.5), "page erase, ms at 9.6 MHz");
            Assert.That(writeCycles / 9600.0, Is.InRange(3.7, 4.5), "page write, ms at 9.6 MHz");
            Assert.That(sim.Data[20], Is.Zero, "SPMCSR after the erase");
            Assert.That(sim.Data[21], Is.Zero, "SPMCSR after the write");
        });
    }

    [TestCase(0x10, TestName = "CTPB written alone clears the buffer at the write, and stores nothing")]
    [TestCase(0x11, TestName = "CTPB with SELFPRGEN clears the buffer at the write, with no SPM after it")]
    [Description("16.9.1 CTPB: \"If the CTPB bit is written while filling the temporary page buffer, the temporary page buffer will " +
                 "be cleared and the data will be lost\"; against it, SELFPRGEN: \"If written to one together with either CTPB, RFLB, " +
                 "PGWRT, or PGERS, the following SPM instruction will have a special meaning\" and \"Writing any other combination " +
                 "than ... will have no effect\". The reading the emulator takes (a choice): the write of CTPB clears the buffer")]
    public void CtpbClearsTheBufferAtTheWrite(int value)
    {
        var sim = Programmer($"""
                ldi r30, 0x00
                ldi r31, 0x02
                ldi r16, 0x5A
                mov r0, r16
                mov r1, r16
                ldi r17, 0x01
                out 0x37, r17
                spm
                ldi r17, {value}
                out 0x37, r17
                in r20, 0x37
                nop
                nop
                nop
                nop
                ldi r17, 0x03
                out 0x37, r17
                spm
                ldi r17, 0x05
                out 0x37, r17
                spm
                break
            """);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo(value == 0x10 ? 0 : 0x11), "SPMCSR after the write");
            Assert.That(sim.Cpu.ProgramMemory[0x100], Is.EqualTo(0xFFFF), "the loaded word is lost");
        });
    }
}
