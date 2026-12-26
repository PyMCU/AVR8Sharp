using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) 5.3 and 5.5.3, the EEPROM's cycle counts, written by OUT, STS and SBI and observed by IN and LDS:
/// the halts of a read (4) and a write (2), measured through TCNT0 at clk/1; the EEMPE window, at the cycle before, of and
/// after its end; the end of EEPE, at the cycle of the landing of the EEPE write plus the Table 5-1 time and the one after.
/// A write in cycle C lands at the end of C (docs/compat/index.md, "The model of time").
/// </summary>
[TestFixture]
public class Attiny13Audit5CpuEepromCycleTests
{
    const string StartTimer = "ldi r22, 0x01\nout 0x33, r22\n";      // TCCR0B: clk/1

    static ATtiny13Simulation Run(string asm)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(asm + "\nbreak");
        sim.RunToBreak();
        return sim;
    }

    [TestCase("out 0x1C, r16", "in", 1 + 4 + 1)]
    [TestCase("out 0x1C, r16", "lds", 1 + 4 + 2)]
    [TestCase("sts 0x3C, r16", "in", 2 + 4 + 1)]
    [TestCase("sts 0x3C, r16", "lds", 2 + 4 + 2)]
    [TestCase("sbi 0x1C, 0", "in", 2 + 4 + 1)]
    [TestCase("sbi 0x1C, 0", "lds", 2 + 4 + 2)]
    [Description("5.3.1: \"When the EEPROM is read, the CPU is halted for four clock cycles before the next instruction is executed\"; 5.5.3 " +
                 "EERE: \"The EEPROM read access takes one instruction, and the requested data is available immediately\": the strobe by " +
                 "OUT, STS or SBI, TCNT0 read before and after by IN or by LDS; EEDR read by the next instruction holds the byte")]
    public void ReadHaltsTheCpuFourCycles(string strobe, string read, int expected)
    {
        var (r0, r1) = read == "in" ? ("in r20, 0x32", "in r21, 0x32") : ("lds r20, 0x52", "lds r21, 0x52");
        var sim = new ATtiny13Simulation();
        sim.Eeprom.Backend.WriteMemory(7, 0x5A);
        sim.WithAsm(StartTimer + $@"
                ldi r16, 7
                out 0x1E, r16       ; EEARL
                ldi r16, 0x01       ; EERE
                {r0}
                {strobe}
                {r1}
                break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That((byte)(sim.Data[21] - sim.Data[20]), Is.EqualTo(expected), "the strobe, four cycles of halt, the read");
            Assert.That(sim.Data[0x3D], Is.EqualTo(0x5A), "EEDR");
        });
    }

    [TestCase("out 0x1C, r16", "in r23, 0x1D")]
    [TestCase("sts 0x3C, r16", "lds r23, 0x3D")]
    [TestCase("sbi 0x1C, 0", "in r23, 0x1D")]
    [Description("5.5.3 EERE: \"the requested data is available immediately\": the instruction right after the strobe reads the byte")]
    public void ReadDataIsThereForTheNextInstruction(string strobe, string read)
    {
        var sim = new ATtiny13Simulation();
        sim.Eeprom.Backend.WriteMemory(9, 0xC3);
        sim.WithAsm($"ldi r16, 9\nout 0x1E, r16\nldi r16, 0x01\n{strobe}\n{read}\nbreak");
        sim.RunToBreak();
        Assert.That(sim.Data[23], Is.EqualTo(0xC3));
    }

    [TestCase("out 0x1C, r17", "in", 1 + 2 + 1)]
    [TestCase("out 0x1C, r17", "lds", 1 + 2 + 2)]
    [TestCase("sts 0x3C, r17", "in", 2 + 2 + 1)]
    [TestCase("sts 0x3C, r17", "lds", 2 + 2 + 2)]
    [TestCase("sbi 0x1C, 1", "in", 2 + 2 + 1)]
    [TestCase("sbi 0x1C, 1", "lds", 2 + 2 + 2)]
    [Description("5.3.1: \"When the EEPROM is written, the CPU is halted for two clock cycles before the next instruction is executed\"; 5.5.3 " +
                 "EEPE: \"When EEPE has been set, the CPU is halted for two cycles before the next instruction is executed\"")]
    public void WriteHaltsTheCpuTwoCycles(string strobe, string read, int expected)
    {
        var (r0, r1) = read == "in" ? ("in r20, 0x32", "in r21, 0x32") : ("lds r20, 0x52", "lds r21, 0x52");
        var sim = Run(StartTimer + $@"
                ldi r16, 0x04       ; EEMPE
                ldi r17, 0x02       ; EEPE
                out 0x1C, r16
                {r0}
                {strobe}
                {r1}
                in r24, 0x1C");
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[24] & 0x02, Is.EqualTo(0x02), "the write started");
            Assert.That((byte)(sim.Data[21] - sim.Data[20]), Is.EqualTo(expected), "the strobe, two cycles of halt, the read");
        });
    }

    // EEMPE written in cycle C lands at the end of C; the four cycles are C + 1 to C + 4. `gap` is the number of single-cycle
    // instructions between the two writes, so with OUT the EEPE write is in cycle C + 1 + gap, with STS in its second cycle
    [TestCase("out 0x1C, r16", "out 0x1C, r17", 2, true, TestName = "EepeByOutInTheThirdCycleAfterEempeByOut_IsTaken")]
    [TestCase("out 0x1C, r16", "out 0x1C, r17", 3, true, TestName = "EepeByOutInTheFourthCycleAfterEempeByOut_IsTaken")]
    [TestCase("out 0x1C, r16", "out 0x1C, r17", 4, false, TestName = "EepeByOutInTheFifthCycleAfterEempeByOut_IsRefused")]
    [TestCase("sts 0x3C, r16", "out 0x1C, r17", 3, true, TestName = "EepeByOutInTheFourthCycleAfterEempeBySts_IsTaken")]
    [TestCase("sts 0x3C, r16", "out 0x1C, r17", 4, false, TestName = "EepeByOutInTheFifthCycleAfterEempeBySts_IsRefused")]
    [TestCase("out 0x1C, r16", "sts 0x3C, r17", 1, true, TestName = "EepeByStsInTheThirdCycleAfterEempeByOut_IsTaken")]
    [TestCase("out 0x1C, r16", "sts 0x3C, r17", 2, true, TestName = "EepeByStsInTheFourthCycleAfterEempeByOut_IsTaken")]
    [TestCase("out 0x1C, r16", "sts 0x3C, r17", 3, false, TestName = "EepeByStsInTheFifthCycleAfterEempeByOut_IsRefused")]
    [TestCase("sbi 0x1C, 2", "sbi 0x1C, 1", 0, true, TestName = "EepeBySbiInTheSecondCycleAfterEempeBySbi_IsTaken")]
    [TestCase("sbi 0x1C, 2", "sbi 0x1C, 1", 2, true, TestName = "EepeBySbiInTheFourthCycleAfterEempeBySbi_IsTaken")]
    [TestCase("sbi 0x1C, 2", "sbi 0x1C, 1", 3, false, TestName = "EepeBySbiInTheFifthCycleAfterEempeBySbi_IsRefused")]
    [Description("5.5.3 EEMPE: \"When EEMPE is set, setting EEPE within four clock cycles will program the EEPROM at the selected address. " +
                 "If EEMPE is zero, setting EEPE will have no effect\"; 5.3.2: \"writing EEPE (within four cycles after EEMPE is written) " +
                 "will trigger the erase/write operation\". The project's reading takes the second write up to the fourth cycle after " +
                 "the landing of the first (docs/compat/index.md, \"Within four clock cycles\")")]
    public void EempeWindow(string first, string second, int gap, bool taken)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm($@"
                ldi r16, 3
                out 0x1E, r16
                ldi r16, 0x66
                out 0x1D, r16
                ldi r16, 0x04
                ldi r17, 0x02
                {first}
                {string.Concat(Enumerable.Repeat("nop\n", gap))}
                {second}
                in r20, 0x1C
                break");
        sim.RunToBreak();
        sim.RunCycles(40_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20] & 0x02, Is.EqualTo(taken ? 0x02 : 0), "EEPE");
            Assert.That(sim.Eeprom.Backend.ReadMemory(3), Is.EqualTo(taken ? 0x66 : 0xFF));
        });
    }

    [TestCase("out 0x1C, r16", "in r20, 0x1C", 3, 0x04, TestName = "EempeReadByInInTheFourthCycle_IsOne")]
    [TestCase("out 0x1C, r16", "in r20, 0x1C", 4, 0x00, TestName = "EempeReadByInInTheFifthCycle_IsZero")]
    [TestCase("out 0x1C, r16", "lds r20, 0x3C", 2, 0x04, TestName = "EempeReadByLdsInTheFourthCycle_IsOne")]
    [TestCase("out 0x1C, r16", "lds r20, 0x3C", 3, 0x00, TestName = "EempeReadByLdsInTheFifthCycle_IsZero")]
    [TestCase("sts 0x3C, r16", "in r20, 0x1C", 3, 0x04, TestName = "EempeByStsReadByInInTheFourthCycle_IsOne")]
    [TestCase("sts 0x3C, r16", "in r20, 0x1C", 4, 0x00, TestName = "EempeByStsReadByInInTheFifthCycle_IsZero")]
    [Description("5.5.3 EEMPE: \"When EEMPE has been written to one by software, hardware clears the bit to zero after four clock cycles\": " +
                 "it reads one through the fourth cycle after the landing of its write and zero from the fifth")]
    public void EempeIsClearedAfterFourCycles(string write, string read, int gap, int expected)
    {
        var sim = Run($"ldi r16, 0x04\n{write}\n{string.Concat(Enumerable.Repeat("nop\n", gap))}{read}");
        Assert.That(sim.Data[20] & 0x04, Is.EqualTo(expected));
    }

    // 3.4 ms at 9.6 MHz (Table 5-1, the preset's clock): 32640 cycles from the landing of the EEPE write
    const int Atomic = 32640;

    // The EEPE write in cycle C (OUT, or the second cycle of STS), the halt in C + 1 and C + 2, then a delay, then `extra`
    // NOPs, then the two reads; the first instruction after the NOPs starts in cycle C + 32636 + extra
    static string EndOfWrite(string strobe, string reads, int extra)
    {
        // From C + 3: LDI, LDI (2), then 8158 rounds of SBIW, BRNE (4 each, the last 3): 32633 cycles, to C + 32635
        return $@"
                ldi r16, 0x04
                ldi r17, 0x02
                out 0x1C, r16
                {strobe}
                ldi r24, lo8(8158)
                ldi r25, hi8(8158)
            delay:
                sbiw r24, 1
                brne delay
                {string.Concat(Enumerable.Repeat("nop\n", extra))}
                {reads}";
    }

    [TestCase("out 0x1C, r17", "in r20, 0x1C\nin r21, 0x1C", 4, TestName = "EepeByOut_ReadByIn_ClearsAtLandingPlusTable51Time")]
    [TestCase("out 0x1C, r17", "lds r20, 0x3C\nin r21, 0x1C", 3, TestName = "EepeByOut_ReadByLds_ClearsAtLandingPlusTable51Time")]
    [TestCase("sts 0x3C, r17", "in r20, 0x1C\nin r21, 0x1C", 4, TestName = "EepeBySts_ReadByIn_ClearsAtLandingPlusTable51Time")]
    [TestCase("sts 0x3C, r17", "in r20, 0x1C\nlds r21, 0x3C", 4, TestName = "EepeBySts_ReadByInThenLds_ClearsAtLandingPlusTable51Time")]
    [Description("5.3.2: \"The EEPE bit remains set until the erase and write operations are completed\"; 5.5.3 EEPE: \"When the write access " +
                 "time has elapsed, the EEPE bit is cleared by hardware\"; Table 5-1: 3.4 ms. Counted from the landing of the EEPE write " +
                 "(by the rule): written in cycle C, EEPE reads one in cycle C + 32640 and zero in C + 32641")]
    public void EepeClearsWhenTheProgrammingTimeHasElapsed(string strobe, string reads, int extra)
    {
        var sim = Run(EndOfWrite(strobe, reads, extra));
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20] & 0x02, Is.EqualTo(0x02), "cycle C + 32640: still set");
            Assert.That(sim.Data[21] & 0x02, Is.Zero, "cycle C + 32641: cleared");
        });
    }

    [Test(Description = "4.7: the code example \"in r16, SREG / cli / sbi EECR, EEMPE / sbi EECR, EEPE / out SREG, r16\" starts the write " +
                        "(SBI writes in its second cycle, so EEPE lands two cycles after EEMPE), and restores I")]
    public void TheCodeExampleOf47StartsTheWrite()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                ldi r16, 0x11
                out 0x1E, r16
                ldi r16, 0x42
                out 0x1D, r16
                sei
                in r16, 0x3F
                cli
                sbi 0x1C, 2
                sbi 0x1C, 1
                out 0x3F, r16
                in r20, 0x1C
                in r21, 0x3F
                break");
        sim.RunToBreak();
        sim.RunCycles(40_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20] & 0x02, Is.EqualTo(0x02), "EEPE set");
            Assert.That(sim.Data[21] & 0x80, Is.EqualTo(0x80), "I restored");
            Assert.That(sim.Eeprom.Backend.ReadMemory(0x11), Is.EqualTo(0x42));
        });
    }

    [Test(Description = "5.5.3 EEPE: \"The EEMPE bit must be written to one before a logical one is written to EEPE, otherwise no EEPROM " +
                        "write takes place\": EEMPE and EEPE in one OUT start nothing, and there is no halt")]
    public void EempeAndEepeInOneWriteStartNothing()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(StartTimer + @"
                ldi r16, 0x05
                out 0x1E, r16
                ldi r16, 0x06
                in r20, 0x32
                out 0x1C, r16
                in r21, 0x32
                in r22, 0x1C
                break");
        sim.RunToBreak();
        sim.RunCycles(40_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[22] & 0x02, Is.Zero, "EEPE");
            Assert.That((byte)(sim.Data[21] - sim.Data[20]), Is.EqualTo(2), "no halt");
            Assert.That(sim.Eeprom.Backend.ReadMemory(5), Is.EqualTo(0xFF));
        });
    }

    [Test(Description = "5.5.3 Table 5-1: EEPM1:0 = 11 \"Reserved for future use\", with no programming time. The emulator's choice: EEPE " +
                        "written in the window starts nothing, reads zero, and the CPU is not halted (the halt is \"When EEPE has been set\")")]
    public void ReservedModeWritesNothing()
    {
        var sim = new ATtiny13Simulation();
        sim.Eeprom.Backend.WriteMemory(5, 0xAB);
        sim.WithAsm(StartTimer + @"
                ldi r16, 0x05
                out 0x1E, r16
                ldi r16, 0x00
                out 0x1D, r16
                ldi r16, 0x34       ; EEPM 11, EEMPE
                ldi r17, 0x32       ; EEPM 11, EEPE
                out 0x1C, r16
                in r20, 0x32
                out 0x1C, r17
                in r21, 0x32
                in r22, 0x1C
                break");
        sim.RunToBreak();
        sim.RunCycles(40_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[22] & 0x02, Is.Zero, "EEPE");
            Assert.That((byte)(sim.Data[21] - sim.Data[20]), Is.EqualTo(2), "no halt");
            Assert.That(sim.Eeprom.Backend.ReadMemory(5), Is.EqualTo(0xAB), "nothing erased or written");
        });
    }

    [Test(Description = "5.5.3 EERE: \"If a write operation is in progress, it is neither possible to read the EEPROM, nor to change the " +
                        "EEARL Register\", written by STS and read by LDS as well as by OUT and IN")]
    public void NoReadAndNoAddressChangeDuringAWriteByStsAndLds()
    {
        var sim = new ATtiny13Simulation();
        sim.Eeprom.Backend.WriteMemory(1, 0x11);
        sim.WithAsm(@"
                ldi r16, 0
                sts 0x3E, r16
                ldi r16, 0x44
                sts 0x3D, r16
                ldi r16, 0x04
                sts 0x3C, r16
                ldi r16, 0x02
                sts 0x3C, r16       ; write of 0x44 at 0
                ldi r16, 1
                sts 0x3E, r16       ; refused
                lds r20, 0x3E
                ldi r16, 0x01
                sts 0x3C, r16       ; refused: EEDR keeps 0x44
                lds r21, 0x3D
                break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.Zero, "EEARL");
            Assert.That(sim.Data[21], Is.EqualTo(0x44), "EEDR");
        });
    }
}
