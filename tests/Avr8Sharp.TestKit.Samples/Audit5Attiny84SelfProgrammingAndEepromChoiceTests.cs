using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapters 5, 18 and 19: what the emulator does where the datasheet leaves room, and the
/// statements no ledger line had, run by firmware on the ATtiny84 preset (fifth audit).
/// </summary>
[TestFixture]
public class Audit5Attiny84SelfProgrammingAndEepromChoiceTests
{
    static string Z(int byteAddress) => $"ldi r30, 0x{byteAddress & 0xFF:X2}\nldi r31, 0x{byteAddress >> 8:X2}\n";
    static string Data(int word) => $"ldi r16, 0x{word & 0xFF:X2}\nmov r0, r16\nldi r16, 0x{word >> 8:X2}\nmov r1, r16\n";
    static string Spm(int command) => $"ldi r17, 0x{command:X2}\nout 0x37, r17\nspm\n";
    static string Load(int byteAddress, int word) => Z(byteAddress) + Data(word) + Spm(0x01);

    static ATtinyX4Simulation Programmable()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.ExtendedFuse = 0xFE;
        return sim;
    }

    static void Fill(AvrTestSimulation sim, int fromWord, int words, ushort value)
    {
        for (var i = 0; i < words; i++) sim.Cpu.ProgramMemory[fromWord + i] = value;
    }

    [Test(Description = "5.5.4 Table 5-1: EEPM = 11 \"Reserved for future use\" (a choice: no erase, no write, EEPE reads zero after it; Eeprom.cs, " +
                        "\"EEPM=11 is reserved/undefined ... treat as no-op\")")]
    public void ReservedProgrammingModeWritesNothing()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.Eeprom.Backend.WriteMemory(9, 0x11);
        sim.WithAsm("ldi r16, 9\nout 0x1E, r16\nldi r16, 0x5A\nout 0x1D, r16\nldi r16, 0x30\nout 0x1C, r16\nsbi 0x1C, 2\nsbi 0x1C, 1\n" +
                    "in r20, 0x1C\nbreak");
        sim.RunToBreak();
        sim.RunMilliseconds(5);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Mmio.Data[20] & 0x02, Is.Zero, "EEPE");
            Assert.That(sim.Eeprom.Backend.ReadMemory(9), Is.EqualTo(0x11));
        });
    }

    [Test(Description = "18.9.1: RSIG \"Issuing an LPM instruction within three cycles after RSIG and SPMEN bits have been set ... will return the " +
                        "selected data ... from the device signature imprint table\" and RFLB \"An LPM instruction within three cycles after RFLB and " +
                        "SPMEN are set ... will read either the Lock bits or the Fuse bits\" both claim the LPM after SPMCSR = 0x29 (a choice: the " +
                        "signature row; SelfProgramming.cs, commit b1fe5ad)")]
    public void RsigWithRflbReadsTheSignature()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(Z(0) + "ldi r17, 0x29\nout 0x37, r17\nlpm r20, Z\nbreak");
        sim.RunToBreak();
        Assert.That(sim.Cpu.Mmio.Data[20], Is.EqualTo(0x1E));
    }

    [Test(Description = "18.9.1 PGERS \"If this bit is written to one at the same time as SPMEN, the next SPM instruction within four clock cycles " +
                        "executes Page Erase\": the ATtiny24/44/84 says nothing of a write of 0x00 in between (a choice: a combination with no " +
                        "meaning leaves the armed command, as the megas' \"will have no effect\"; SelfProgramming.cs, commit c0275fd)")]
    public void WriteOfZeroLeavesTheArmedErase()
    {
        var sim = Programmable();
        sim.WithAsm(Z(0x1000) + "ldi r17, 0x03\nldi r18, 0x00\nout 0x37, r17\nout 0x37, r18\nin r20, 0x37\nspm\nbreak");
        Fill(sim, 0x800, 32, 0x0000);
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Mmio.Data[20], Is.EqualTo(0x03), "SPMCSR still reads the command");
            Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo((ushort)0xFFFF), "the SPM erases");
        });
    }

    [Test(Description = "18.8 Table 18-1 times \"write Lock bits by SPM\", but chapter 18 gives the ATtiny24/44/84 no way to start one (RFLB only " +
                        "reads, 18.6.1; 19.1 \"The lock bits can only be erased to \"1\" with the Chip Erase command\"): a choice, an SPM after RFLB " +
                        "and SPMEN with R0 = 0xFC changes nothing and does not halt (SelfProgramming.cs, \"ATtinies: RFLB only reads\")")]
    public void SpmAfterRflbWritesNoLockBits()
    {
        var sim = Programmable();
        sim.WithAsm(Z(1) + "ldi r16, 0xFC\nmov r0, r16\nldi r17, 0x09\nout 0x37, r17\nspm\nin r21, 0x37\nldi r17, 0x09\nout 0x37, r17\nlpm r20, Z\nbreak");
        sim.RunInstructions(6);
        var beforeSpm = sim.Cpu.Cycles;
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Mmio.Data[20], Is.EqualTo(0xFF), "lock bits as LPM reads them");
            Assert.That(sim.SelfProgramming.LockBits, Is.EqualTo(0xFF));
            Assert.That(sim.Cpu.Mmio.Data[21], Is.Zero, "RFLB and SPMEN cleared by the SPM");
            Assert.That(sim.Cpu.Cycles - beforeSpm, Is.LessThan(20), "no halt");
        });
    }

    [Test(Description = "18: \"Before programming a page with the data stored in the temporary page buffer, the page must be erased\" names no " +
                        "result for a page written without its erase (a choice: each word becomes the AND of the old word and the buffer, as " +
                        "programming only clears bits; SelfProgramming.cs Complete)")]
    public void PageWriteWithoutEraseAndsTheWords()
    {
        var sim = Programmable();
        sim.WithAsm(Load(0x1000, 0x0FF0) + Z(0x1000) + Spm(0x05) + "break");
        Fill(sim, 0x800, 32, 0x3C3C);
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo((ushort)0x0C30), "0x3C3C AND 0x0FF0");
            Assert.That(sim.Cpu.ProgramMemory[0x801], Is.EqualTo((ushort)0x3C3C), "an unloaded word of the buffer is 0xFFFF");
        });
    }

    [Test(Description = "18: \"The temporary page buffer can be accessed in a random sequence\"; 18.3 \"The data in R1 and R0 is ignored\" (page " +
                        "write); 18.4 \"Note that the Page Erase and Page Write operations are addressed independently\": words loaded last to " +
                        "first, page A erased, page B written with R1:R0 = 0xDEAD")]
    public void BufferInAnyOrderAndEraseAndWriteAddressedApart()
    {
        var sim = Programmable();
        sim.WithAsm(Load(0x103E, 0x3333) + Load(0x1002, 0x2222) + Load(0x1000, 0x1111) +
                    Z(0x1040) + Spm(0x03) + Data(0xDEAD) + Z(0x1000) + Spm(0x05) + "break");
        Fill(sim, 0x800, 32, 0xFFFF);
        Fill(sim, 0x820, 32, 0x0000);
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo((ushort)0x1111));
            Assert.That(sim.Cpu.ProgramMemory[0x801], Is.EqualTo((ushort)0x2222));
            Assert.That(sim.Cpu.ProgramMemory[0x81F], Is.EqualTo((ushort)0x3333));
            Assert.That(sim.Cpu.ProgramMemory[0x802], Is.EqualTo((ushort)0xFFFF), "not loaded; R1:R0 not written");
            Assert.That(sim.Cpu.ProgramMemory[0x820], Is.EqualTo((ushort)0xFFFF), "the other page, erased");
        });
    }

    [Test(Description = "18.6 \"It is possible for firmware to read device fuse and lock bits\" (no fuse condition, unlike SPM): with SELFPRGEN " +
                        "unprogrammed, RFLB and SPMEN then LPM read the high fuse")]
    public void FuseReadNeedsNoSelfprgen()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        Assert.That(sim.SelfProgramming.ExtendedFuse & 1, Is.EqualTo(1), "precondition: SELFPRGEN unprogrammed");
        sim.WithAsm(Z(3) + "ldi r17, 0x09\nout 0x37, r17\nlpm r20, Z\nbreak");
        sim.RunToBreak();
        Assert.That(sim.Cpu.Mmio.Data[20], Is.EqualTo(0xDF));
    }

    [TestCase("lds r16, 0x0260")]
    [TestCase("sts 0x0260, r16")]
    [Description("5.2 \"The direct addressing reaches the entire data space\", which Figure 5-2 ends at 0x025F on the ATtiny84: the first address " +
                 "past it is outside the data space (a choice: the run stops with an exception; docs/compat/index.md \"The data space ends at " +
                 "RAMEND on every preset\")")]
    public void FirstAddressPastRamendStopsTheRun(string access)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        Assert.That(sim.Cpu.RamEnd, Is.EqualTo(0x25F), "precondition");
        sim.WithAsm(access + "\nbreak");
        Assert.That(() => sim.RunToBreak(), Throws.InstanceOf<Exception>());
    }
}
