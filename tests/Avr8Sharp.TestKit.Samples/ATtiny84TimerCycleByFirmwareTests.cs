using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The cycle counts of chapters 11, 12 and 13 of the ATtiny24/44/84 datasheet (Atmel-8006K) pinned by firmware on the
/// preset, at the cycle before, the cycle of and the cycle after each effect. Each register write is made in cycle C, by
/// OUT (in its only cycle) and by STS (in its second, "The internal data SRAM access is performed in two clkCPU cycles",
/// 5.3.1), and each register is read once per run, by IN in cycle C + k or by LDS whose second cycle is C + k. A write
/// lands at the end of its cycle; a clock event dated T is seen by a read in T (docs/compat/index.md, "The model of time").
/// I/O addresses: TCCR0A 0x30, TCCR0B 0x33, TCNT0 0x32, OCR0A 0x36, OCR0B 0x3C, TIFR0 0x38, GTCCR 0x23, TCCR1A 0x2F,
/// TCCR1B 0x2E, TCCR1C 0x22, TCNT1H/L 0x2D/0x2C, OCR1AH/L 0x2B/0x2A, OCR1BL 0x28, ICR1H/L 0x25/0x24, TIFR1 0x0B, PINA
/// 0x19, DDRA 0x1A, PORTA 0x1B, PINB 0x16, DDRB 0x17.
/// </summary>
[TestFixture]
public class ATtiny84TimerCycleByFirmwareTests
{
    private static string Nops(int n) => string.Concat(Enumerable.Repeat("        nop\n", n));

    // The write of r16 to an I/O register, its access in the last cycle of the pair (cycle C)
    private static string Write(bool sts, int io) => sts ? $"        sts 0x{io + 0x20:x2}, r16\n" : $"        nop\n        out 0x{io:x2}, r16\n";

    // Runs setup, then the write, then one read of io in cycle C + k into r20 (and of io2 by IN right after, into r21)
    private static (byte, byte) Probe(string setup, bool sts, int writeIo, int k, bool lds, int io, int io2 = -1)
    {
        var pad = k - (lds ? 2 : 1);
        Assert.That(pad, Is.GreaterThanOrEqualTo(0), "the read cannot come that early");
        var read = lds ? $"        lds r20, 0x{io + 0x20:x2}\n" : $"        in r20, 0x{io:x2}\n";
        if (io2 >= 0) read += $"        in r21, 0x{io2:x2}\n";
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("        rjmp main\n.org 0x40\nmain:\n" + setup + Write(sts, writeIo) + Nops(pad) + read + "hang:   rjmp hang\n");
        sim.RunCycles(800);
        return (sim.Data[20], sim.Data[21]);
    }

    // The reads at each k (LDS from k = 2), masked, against what each should give
    private static void Series(string setup, int writeIo, int io, int mask, (int K, int Value)[] expected, bool sts, bool lds)
    {
        var got = new List<string>();
        var want = new List<string>();
        foreach (var (k, value) in expected)
        {
            if (lds && k < 2) continue;
            got.Add($"C+{k}: {Probe(setup, sts, writeIo, k, lds, io).Item1 & mask:X2}");
            want.Add($"C+{k}: {value & mask:X2}");
        }
        Assert.That(got, Is.EqualTo(want), $"{(sts ? "STS" : "OUT")} write, {(lds ? "LDS" : "IN")} read");
    }

    private const string Clk1T0 = "        ldi r16, 1\n        out 0x33, r16\n";
    private const string Clk1T1 = "        ldi r16, 1\n        out 0x2e, r16\n";
    // Clears every flag of TIFR0 and TIFR1 (the counters start at 0 = OCRnx at reset, which sets OCFnx)
    private const string ClearFlags = "        ldi r16, 0xff\n        out 0x38, r16\n        out 0x0b, r16\n";

    // ---- 11.4 / 12.4: a CPU write has priority over the count ----

    [Test(Description = "11.4: \"A CPU write overrides (has priority over) all counter clear or count operations\"; 11.7.1 \"a new " +
                        "counter value can be written anytime\". TCNT0 = 0x40 written in C at clk/1 reads 0x40 in C + 1, 0x41 in " +
                        "C + 2, 0x42 in C + 3")]
    public void Tcnt0WriteHoldsThroughTheNextCycle([Values] bool sts, [Values] bool lds) =>
        Series(Clk1T0 + "        ldi r16, 0x40\n", 0x32, 0x32, 0xff, [(1, 0x40), (2, 0x41), (3, 0x42), (4, 0x43)], sts, lds);

    [Test(Description = "12.4: \"A CPU write overrides (has priority over) all counter clear or count operations\"; \"TCNT1H is " +
                        "updated with the temporary register value when TCNT1L is written\": TCNT1 = 0x0140 (TCNT1L written in C) " +
                        "at clk/1 reads 0x40 in C + 1, 0x41 in C + 2")]
    public void Tcnt1WriteHoldsThroughTheNextCycle([Values] bool sts, [Values] bool lds) =>
        Series(Clk1T1 + "        ldi r16, 0x01\n        out 0x2d, r16\n        ldi r16, 0x40\n", 0x2c, 0x2c, 0xff,
            [(1, 0x40), (2, 0x41), (3, 0x42), (4, 0x43)], sts, lds);

    [Test(Description = "12.4: \"TCNT1H is updated with the temporary register value when TCNT1L is written\": the high byte is in " +
                        "the counter from the landing of the TCNT1L write in C; TCNT1L read in C + 1, then TCNT1H, give 0x40 and 0x01")]
    public void Tcnt1HighByteLandsWithTheLowByte([Values] bool sts) =>
        Assert.That(Probe(Clk1T1 + "        ldi r16, 0x01\n        out 0x2d, r16\n        ldi r16, 0x40\n", sts, 0x2c, 1, false, 0x2c, 0x2d),
            Is.EqualTo(((byte)0x40, (byte)0x01)));

    [Test(Description = "12.4: \"This allows the CPU to read or write the entire 16-bit counter value within one clock cycle via " +
                        "the 8-bit data bus\"; 12.10: \"the high byte of the 16-bit register is copied into the temporary register " +
                        "in the same clock cycle as the low byte is read\". TCNT1 = 0x00FE written in C at clk/1: TCNT1L read in " +
                        "C + 2 gives 0xFF and the TCNT1H read after it 0x00, though the count is 0x0100 by then; read in C + 3 " +
                        "gives 0x00 and 0x01")]
    public void Tcnt1LowByteReadTakesTheHighByteOfItsCycle([Values] bool sts, [Values] bool lds)
    {
        var setup = Clk1T1 + "        ldi r16, 0x00\n        out 0x2d, r16\n        ldi r16, 0xfe\n";
        Assert.Multiple(() =>
        {
            Assert.That(Probe(setup, sts, 0x2c, 2, lds, 0x2c, 0x2d), Is.EqualTo(((byte)0xff, (byte)0x00)), "C + 2");
            Assert.That(Probe(setup, sts, 0x2c, 3, lds, 0x2c, 0x2d), Is.EqualTo(((byte)0x00, (byte)0x01)), "C + 3");
        });
    }

    [Test(Description = "Table 11-9 and 13.1: the timer started by TCCR0B = clk/1 written in C counts first on the clock of C + 2 " +
                        "(\"from 1 to N+1 system clock cycles\" from the enabling to the first count, N = 1)")]
    public void Tccr0bStartCountsFirstOnTheCycleAfterTheLanding([Values] bool sts, [Values] bool lds) =>
        Series("        ldi r16, 1\n", 0x33, 0x32, 0xff, [(1, 0), (2, 1), (3, 2), (4, 3)], sts, lds);

    [Test(Description = "Table 12-6 and 13.1: Timer/Counter1 started by TCCR1B = clk/1 written in C counts first on the clock of C + 2")]
    public void Tccr1bStartCountsFirstOnTheCycleAfterTheLanding([Values] bool sts, [Values] bool lds) =>
        Series("        ldi r16, 1\n", 0x2e, 0x2c, 0xff, [(1, 0), (2, 1), (3, 2), (4, 3)], sts, lds);

    // ---- 11.5 / 12.6: the flag at the next timer clock; blocking by a TCNTn write ----

    private static IEnumerable<TestCaseData> CompareUnits()
    {
        // name, setup (clock running at clk/1, OCRnx = 0x40), TCNT io, TIFR io, flag
        yield return new TestCaseData("OCF0A", Clk1T0 + "        ldi r16, 0x40\n        out 0x36, r16\n" + ClearFlags, 0x32, 0x38, 2).SetName("{m}(OCF0A)");
        yield return new TestCaseData("OCF0B", Clk1T0 + "        ldi r16, 0x40\n        out 0x3c, r16\n" + ClearFlags, 0x32, 0x38, 4).SetName("{m}(OCF0B)");
        yield return new TestCaseData("OCF1A", Clk1T1 + "        ldi r16, 0x40\n        out 0x2a, r16\n" + ClearFlags, 0x2c, 0x0b, 2).SetName("{m}(OCF1A)");
        yield return new TestCaseData("OCF1B", Clk1T1 + "        ldi r16, 0x40\n        out 0x28, r16\n" + ClearFlags, 0x2c, 0x0b, 4).SetName("{m}(OCF1B)");
    }

    [TestCaseSource(nameof(CompareUnits))]
    [Description("11.5: \"A match will set the Output Compare Flag (OCF0A or OCF0B) at the next timer clock cycle\"; 12.6 the same " +
                 "for OCF1x; Figure 12-10 (no prescaling): OCFnx is set on the clock where TCNTn goes from OCRnx to OCRnx + 1. " +
                 "TCNTn = OCRnx - 1 written in C at clk/1: TCNTn is OCRnx in C + 2 and the flag reads set from C + 3")]
    public void CompareFlagAtTheNextTimerClock(string name, string setup, int tcnt, int tifr, int flag)
    {
        foreach (var sts in new[] { false, true })
        foreach (var lds in new[] { false, true })
            Series(setup + "        ldi r16, 0x3f\n", tcnt, tifr, flag, [(1, 0), (2, 0), (3, flag), (4, flag)], sts, lds);
    }

    [TestCaseSource(nameof(CompareUnits))]
    [Description("11.5.2 / 12.6.2: \"All CPU write operations to the TCNT0 Register will block any Compare Match that occur in the " +
                 "next timer clock cycle\"; 11.5.3: \"If the value written to TCNT0 equals the OCR0x value, the Compare Match will " +
                 "be missed\". TCNTn = OCRnx written in C at clk/1: no flag through C + 6")]
    public void TcntWriteOfTheCompareValueMissesTheMatch(string name, string setup, int tcnt, int tifr, int flag)
    {
        foreach (var sts in new[] { false, true })
        foreach (var lds in new[] { false, true })
            Series(setup + "        ldi r16, 0x40\n", tcnt, tifr, flag, [(1, 0), (2, 0), (3, 0), (4, 0), (6, 0)], sts, lds);
    }

    [Test(Description = "11.5.2: \"All CPU write operations to the TCNT0 Register will block any Compare Match that occur in the next " +
                        "timer clock cycle, even when the timer is stopped\": TCNT0 = OCR0A = 0x40 written in C while stopped, " +
                        "the clock started by the next instruction (it would have set OCF0A in C + 3): no OCF0A through C + 8")]
    public void TcntWriteWhileStoppedBlocksTheFirstTimerClock([Values] bool lds)
    {
        foreach (var k in new[] { 3, 4, 5, 8 })
        {
            var sim = ATtinyX4Simulation.ATtiny84();
            var read = lds ? "        lds r20, 0x58\n" : "        in r20, 0x38\n";
            sim.WithAsm("        rjmp main\n.org 0x40\nmain:\n        ldi r16, 0x40\n        out 0x36, r16\n        ldi r17, 1\n" +
                        "        out 0x32, r16\n        out 0x33, r17\n" + Nops(k - (lds ? 3 : 2)) + read + "hang:   rjmp hang\n");
            sim.RunCycles(400);
            Assert.That(sim.Data[20] & 2, Is.Zero, $"C + {k}");
        }
    }

    // ---- 11.7.1 / 12.8.1: TOV with the count that becomes zero; Figures 11-8 and 12-12 ----

    [Test(Description = "11.7.1: \"the Timer/Counter Overflow Flag (TOV0) will be set in the same timer clock cycle as the TCNT0 " +
                        "becomes zero\"; Figure 11-8. TCNT0 = 0xFE written in C at clk/1: 0xFF in C + 2, 0x00 and TOV0 in C + 3")]
    public void Tov0WithTheCountThatBecomesZero([Values] bool sts, [Values] bool lds)
    {
        Series(Clk1T0 + "        ldi r16, 0xfe\n", 0x32, 0x38, 1, [(1, 0), (2, 0), (3, 1), (4, 1)], sts, lds);
        Series(Clk1T0 + "        ldi r16, 0xfe\n", 0x32, 0x32, 0xff, [(2, 0xff), (3, 0x00)], sts, lds);
    }

    [Test(Description = "12.8.1: \"the Timer/Counter Overflow Flag (TOV1) will be set in the same timer clock cycle as the TCNT1 " +
                        "becomes zero\". TCNT1 = 0xFFFE written in C at clk/1: TOV1 reads set from C + 3")]
    public void Tov1WithTheCountThatBecomesZero([Values] bool sts, [Values] bool lds) =>
        Series(Clk1T1 + "        ldi r16, 0xff\n        out 0x2d, r16\n        ldi r16, 0xfe\n", 0x2c, 0x0b, 1,
            [(1, 0), (2, 0), (3, 1), (4, 1)], sts, lds);

    // ---- Figures 11-9, 11-10, 11-11, 12-11, 12-13: clk/8, the timers released from TSM in C count first on C + 9 ----

    // GTCCR = TSM | PSR10, then the timer's setup and clock select clk/8, then GTCCR = 0 written in C
    private static string UnderTsm(string timer) => "        ldi r16, 0x81\n        out 0x23, r16\n" + timer + "        ldi r16, 0\n";

    [Test(Description = "Figure 11-9: with clkI/O/8, TCNT0 goes from MAX to BOTTOM and TOV0 is set on the same system clock. " +
                        "TCNT0 = 0xFF under TSM, released in C (13.3.1): the count and TOV0 read in C + 9, not in C + 8")]
    public void Figure11_9([Values] bool sts, [Values] bool lds)
    {
        var setup = UnderTsm("        ldi r16, 0xff\n        out 0x32, r16\n        ldi r16, 2\n        out 0x33, r16\n");
        Series(setup, 0x23, 0x32, 0xff, [(8, 0xff), (9, 0x00), (10, 0x00)], sts, lds);
        Series(setup, 0x23, 0x38, 1, [(8, 0), (9, 1), (10, 1)], sts, lds);
    }

    [Test(Description = "Figure 11-10: with clkI/O/8, OCF0x is set on the system clock where TCNT0 goes from OCR0x to OCR0x + 1. " +
                        "OCR0A = OCR0B = 0x40, TCNT0 = 0x3F under TSM, released in C: 0x40 from C + 9, 0x41 and both flags from C + 17")]
    public void Figure11_10([Values] bool sts, [Values] bool lds)
    {
        var setup = UnderTsm("        ldi r16, 0x40\n        out 0x36, r16\n        out 0x3c, r16\n        ldi r16, 0x3f\n        out 0x32, r16\n" +
                             "        ldi r16, 2\n        out 0x33, r16\n");
        Series(setup, 0x23, 0x32, 0xff, [(8, 0x3f), (9, 0x40), (16, 0x40), (17, 0x41)], sts, lds);
        Series(setup, 0x23, 0x38, 6, [(9, 0), (16, 0), (17, 6), (18, 6)], sts, lds);
    }

    [Test(Description = "Figure 11-11: \"the setting of OCF0A and the clearing of TCNT0 in CTC mode and fast PWM mode where OCR0A " +
                        "is TOP\", with clkI/O/8, on the same system clock (TOP to BOTTOM); 11.7.3: in fast PWM \"The counter is then " +
                        "cleared at the following timer clock cycle\" and TOV0 \"is set each time the counter reaches TOP\" (Figure 11-6: " +
                        "with the clear). OCR0A = 0x40, TCNT0 = 0x3F under TSM, released in C: 0x40 from C + 9, 0x00 and OCF0A (and " +
                        "TOV0 in mode 7, not in CTC) from C + 17")]
    public void Figure11_11([Values(2, 7)] int mode, [Values] bool sts, [Values] bool lds)
    {
        // OCR0A written in Normal mode, where it is not buffered, then the mode
        var setup = UnderTsm($"        ldi r16, 0x40\n        out 0x36, r16\n        ldi r16, {(mode == 2 ? 2 : 3)}\n        out 0x30, r16\n        ldi r16, 0x3f\n" +
                             $"        out 0x32, r16\n        ldi r16, {(mode == 2 ? 2 : 0x0a)}\n        out 0x33, r16\n");
        Series(setup, 0x23, 0x32, 0xff, [(16, 0x40), (17, 0x00)], sts, lds);
        Series(setup, 0x23, 0x38, 3, [(16, 0), (17, mode == 2 ? 2 : 3)], sts, lds);
    }

    [Test(Description = "11.7.4: in phase correct PWM \"The TCNT0 value will be equal to TOP for one timer clock cycle\"; Figure 11-7: " +
                        "OCF0A set at TOP (mode 5, OCR0A as TOP) and TOV0 at BOTTOM, on the clock leaving it as Figure 12-12 has it " +
                        "renamed. OCR0A = 0x40, TCNT0 = 0x3E written in C at clk/1: TOP in C + 3, 0x3F and OCF0A in C + 4, BOTTOM in " +
                        "C + 67, 0x01 and TOV0 in C + 68")]
    public void Timer0PhaseCorrectTopAndBottom([Values] bool sts, [Values] bool lds)
    {
        var setup = "        ldi r16, 1\n        out 0x30, r16\n        ldi r16, 0x40\n        out 0x36, r16\n        ldi r16, 9\n        out 0x33, r16\n" +
                    ClearFlags + "        ldi r16, 0x3e\n";
        Series(setup, 0x32, 0x32, 0xff, [(2, 0x3f), (3, 0x40), (4, 0x3f), (66, 0x01), (67, 0x00), (68, 0x01)], sts, lds);
        Series(setup, 0x32, 0x38, 3, [(3, 0), (4, 2), (67, 2), (68, 3)], sts, lds);
    }

    [Test(Description = "Figure 12-11: with clkI/O/8, OCF1x is set on the system clock where TCNT1 goes from OCR1x to OCR1x + 1. " +
                        "OCR1A = OCR1B = 0x40, TCNT1 = 0x3F under TSM, released in C: both flags from C + 17")]
    public void Figure12_11([Values] bool sts, [Values] bool lds)
    {
        var setup = UnderTsm("        ldi r16, 0x40\n        out 0x2a, r16\n        out 0x28, r16\n        ldi r16, 0x3f\n        out 0x2c, r16\n" +
                             "        ldi r16, 2\n        out 0x2e, r16\n");
        Series(setup, 0x23, 0x2c, 0xff, [(8, 0x3f), (9, 0x40), (16, 0x40), (17, 0x41)], sts, lds);
        Series(setup, 0x23, 0x0b, 6, [(16, 0), (17, 6)], sts, lds);
    }

    [Test(Description = "Figure 12-13: with clkI/O/8, in fast PWM with ICR1 as TOP (mode 14) TOV1 and ICF1 are set on the clock " +
                        "TCNT1 goes from TOP to BOTTOM; in phase correct PWM (mode 10) TCNT1 goes from TOP to TOP - 1 and ICF1 is set " +
                        "on that clock. ICR1 = 0x40, TCNT1 = 0x3F under TSM, released in C: TOP from C + 9, the change and the " +
                        "flags from C + 17")]
    public void Figure12_13([Values(14, 10)] int mode, [Values] bool sts, [Values] bool lds)
    {
        var tccr1b = mode == 14 ? 0x1a : 0x12;
        var setup = UnderTsm("        ldi r16, 2\n        out 0x2f, r16\n" + $"        ldi r16, {tccr1b & 0x18}\n        out 0x2e, r16\n" +
                             "        ldi r16, 0x40\n        out 0x24, r16\n        ldi r16, 0x3f\n        out 0x2c, r16\n" +
                             $"        ldi r16, {tccr1b}\n        out 0x2e, r16\n");
        Series(setup, 0x23, 0x2c, 0xff, [(9, 0x40), (16, 0x40), (17, mode == 14 ? 0x00 : 0x3f)], sts, lds);
        Series(setup, 0x23, 0x0b, 0x21, [(16, 0), (17, mode == 14 ? 0x21 : 0x20)], sts, lds);
    }

    // ---- Figure 12-12, no prescaling ----

    private static string IcrTop(int tccr1b) => "        ldi r16, 2\n        out 0x2f, r16\n" + $"        ldi r16, {tccr1b & 0x18}\n        out 0x2e, r16\n" +
                                                "        ldi r16, 0x40\n        out 0x24, r16\n" + $"        ldi r16, {tccr1b}\n        out 0x2e, r16\n";

    [Test(Description = "Figure 12-12 (no prescaling): fast PWM, ICR1 = 0x40 as TOP (mode 14), TCNT1 = 0x3E written in C: TOP in " +
                        "C + 3, BOTTOM with TOV1 and ICF1 in C + 4; phase correct (mode 10): TOP in C + 3, TOP - 1 with ICF1 in C + 4, " +
                        "TOP - 2 in C + 5")]
    public void Figure12_12([Values(14, 10)] int mode, [Values] bool sts, [Values] bool lds)
    {
        var setup = IcrTop(mode == 14 ? 0x19 : 0x11) + "        ldi r16, 0x3e\n";
        Series(setup, 0x2c, 0x2c, 0xff, mode == 14 ? [(2, 0x3f), (3, 0x40), (4, 0x00), (5, 0x01)] : [(2, 0x3f), (3, 0x40), (4, 0x3f), (5, 0x3e)], sts, lds);
        Series(setup, 0x2c, 0x0b, 0x21, [(3, 0), (4, mode == 14 ? 0x21 : 0x20), (5, mode == 14 ? 0x21 : 0x20)], sts, lds);
    }

    [Test(Description = "Figure 12-12: \"OCRnx (Update at TOP)\": the old value is in effect up to the clock TCNT1 goes from TOP to " +
                        "BOTTOM and the new one from it (12.8.3: \"The OCR1x Register is updated ... at the same timer clock cycle as " +
                        "the TCNT1 is cleared and the TOV1 Flag is set\"). Mode 14, ICR1 = 0x40, OCR1B 0 at reset and 0x3F written " +
                        "to its buffer, TCNT1 = 0x3E written in C: no OCF1B for TCNT1 = 0x3F (old value) nor for BOTTOM in C + 4 " +
                        "(new value), and OCF1B one period later, in C + 68; with 0 written instead OCF1B comes from BOTTOM, in C + 5")]
    public void Figure12_12BufferedUpdate([Values] bool sts, [Values] bool lds)
    {
        const string clear = "        ldi r16, 0xff\n        out 0x0b, r16\n        ldi r16, 0x3e\n";
        var withNew = IcrTop(0x19) + "        ldi r16, 0x3f\n        out 0x28, r16\n" + clear;
        Series(withNew, 0x2c, 0x0b, 4, [(3, 0), (4, 0), (5, 0), (6, 0), (67, 0), (68, 4)], sts, lds);
        var withOld = IcrTop(0x19) + clear;
        Series(withOld, 0x2c, 0x0b, 4, [(4, 0), (5, 4)], sts, lds);
    }

    [Test(Description = "12.8.4 and Figure 12-12 renamed for BOTTOM (\"The same renaming applies for modes that set the TOV1 flag at " +
                        "BOTTOM\"): phase correct (mode 10) and phase and frequency correct (mode 8), ICR1 = 0x40, TCNT1 = 0x3E written " +
                        "in C: TOP in C + 3, BOTTOM in C + 67, TOV1 with BOTTOM + 1 in C + 68")]
    public void DualSlopeTov1OnTheClockLeavingBottom([Values(10, 8)] int mode, [Values] bool sts, [Values] bool lds)
    {
        var setup = (mode == 10 ? IcrTop(0x11) : IcrTop(0x11).Replace("ldi r16, 2\n        out 0x2f", "ldi r16, 0\n        out 0x2f")) +
                    "        ldi r16, 0x3e\n";
        Series(setup, 0x2c, 0x2c, 0xff, [(66, 0x01), (67, 0x00), (68, 0x01)], sts, lds);
        Series(setup, 0x2c, 0x0b, 1, [(67, 0), (68, 1)], sts, lds);
    }

    // ---- Force output compare and the compare output on the pin ----

    private static IEnumerable<TestCaseData> Forces()
    {
        // setup (direction, COM = set), force register io, value, PIN io, bit
        yield return new TestCaseData("        ldi r16, 4\n        out 0x17, r16\n        ldi r16, 0xc0\n        out 0x30, r16\n", 0x33, 0x80, 0x16, 4).SetName("{m}(FOC0A_PB2)");
        yield return new TestCaseData("        ldi r16, 0x80\n        out 0x1a, r16\n        ldi r16, 0x30\n        out 0x30, r16\n", 0x33, 0x40, 0x19, 0x80).SetName("{m}(FOC0B_PA7)");
        yield return new TestCaseData("        ldi r16, 0x40\n        out 0x1a, r16\n        ldi r16, 0xc0\n        out 0x2f, r16\n", 0x22, 0x80, 0x19, 0x40).SetName("{m}(FOC1A_PA6)");
        yield return new TestCaseData("        ldi r16, 0x20\n        out 0x1a, r16\n        ldi r16, 0x30\n        out 0x2f, r16\n", 0x22, 0x40, 0x19, 0x20).SetName("{m}(FOC1B_PA5)");
    }

    [TestCaseSource(nameof(Forces))]
    [Description("11.9.2 / 12.11.3: \"Writing a logical one to the FOC0x bit, an immediate Compare Match is forced on the Waveform " +
                 "Generation unit\"; the OC pin moves at the landing of the write in C and reads in PINx from C + 2, as a PORTx write " +
                 "(Figure 10-4 of the port chapter)")]
    public void ForceMovesThePinAtTheLanding(string setup, int io, int value, int pin, int bit)
    {
        foreach (var sts in new[] { false, true })
        foreach (var lds in new[] { false, true })
            Series(setup + $"        ldi r16, {value}\n", io, pin, bit, [(1, 0), (2, bit), (3, bit)], sts, lds);
    }

    [Test(Description = "Figure 11-5 and 11.7.2: in CTC mode with COM0A = 1 OC0A toggles on the compare match, on the clock OCF0A " +
                        "is set; 12.8.2 the same for OC1A in mode 4. TCNTn = 0x3F (OCRnA = 0x40) written in C at clk/1: the flag " +
                        "from C + 3, the pin in PINx from C + 4")]
    public void CtcTogglesThePinWithTheFlag([Values(0, 1)] int timer, [Values] bool sts, [Values] bool lds)
    {
        var setup = timer == 0
            ? "        ldi r16, 4\n        out 0x17, r16\n        ldi r16, 0x42\n        out 0x30, r16\n        ldi r16, 0x40\n        out 0x36, r16\n" + Clk1T0
            : "        ldi r16, 0x40\n        out 0x1a, r16\n        out 0x2f, r16\n        out 0x2a, r16\n        ldi r16, 9\n        out 0x2e, r16\n";
        setup += "        ldi r16, 0x3f\n";
        var (tcnt, pin, bit) = timer == 0 ? (0x32, 0x16, 4) : (0x2c, 0x19, 0x40);
        Series(setup, tcnt, timer == 0 ? 0x38 : 0x0b, 2, [(2, 0), (3, 2)], sts, lds);
        Series(setup, tcnt, pin, bit, [(2, 0), (3, 0), (4, bit), (5, bit)], sts, lds);
    }

    // ---- Flags cleared by writing a one ----

    [Test(Description = "11.9.7 / 12.11.9: TOVn \"can be cleared by writing a logic one to the flag\": TOV0 and TOV1, set by an " +
                        "overflow, are written one in C and read cleared from C + 1")]
    public void FlagClearedFromTheLanding([Values(0, 1)] int timer, [Values] bool sts, [Values] bool lds)
    {
        var prefix = (timer == 0 ? Clk1T0 + "        ldi r16, 0xfe\n        out 0x32, r16\n"
                        : Clk1T1 + "        ldi r16, 0xff\n        out 0x2d, r16\n        ldi r16, 0xfe\n        out 0x2c, r16\n") + Nops(5);
        var tifr = timer == 0 ? 0x38 : 0x0b;
        Assert.That(Probe(prefix + "        ldi r16, 0\n", sts, tifr, 2, lds, tifr).Item1 & 1, Is.EqualTo(1),
            "the flag is set without the write");
        Series(prefix + "        ldi r16, 1\n", tifr, tifr, 1, [(1, 0), (2, 0), (3, 0)], sts, lds);
    }

    // ---- 12.5: input capture from the firmware's own write of the ICP1 port ----

    [Test(Description = "12.5.1: \"An Input Capture can be triggered by software by controlling the port of the ICP1 pin\"; ICP1 is " +
                        "\"sampled using the same technique as for the T1 pin\" (13.2: a delay of 2.5 to 3.5 system clocks, three " +
                        "whole clocks by the half-cycle rule), and 12.5.2: \"the noise canceler introduces an additional delay of " +
                        "four system clock cycles\"; 12.5: \"The Input Capture Flag (ICF1) is set at the same system clock as the " +
                        "TCNT1 value is copied into ICR1\". PORTA7 raised in C (pin changes at the landing): ICF1 and ICR1 change " +
                        "together in C + 4, in C + 8 with ICNC1")]
    public void CaptureFromTheFirmwaresPortWrite([Values] bool icnc, [Values] bool sts, [Values] bool lds)
    {
        var setup = "        ldi r16, 0x80\n        out 0x1a, r16\n" + $"        ldi r16, {(icnc ? 0xc1 : 0x41)}\n        out 0x2e, r16\n" + Nops(20) +
                    "        ldi r16, 0x80\n";
        var at = icnc ? 8 : 4;
        Series(setup, 0x1b, 0x0b, 0x20, [(at - 1, 0), (at, 0x20), (at + 1, 0x20)], sts, lds);
        var before = Probe(setup, sts, 0x1b, at - 1, lds, 0x24).Item1;
        var on = Probe(setup, sts, 0x1b, at, lds, 0x24).Item1;
        var tcnt = Probe(setup, sts, 0x1b, at, lds, 0x2c).Item1;
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero, "ICR1 before the capture");
            Assert.That(on, Is.Not.Zero, "ICR1 on the cycle of the flag");
            Assert.That(on, Is.EqualTo(tcnt).Or.EqualTo(tcnt - 1), "ICR1 holds the count of the capture's cycle");
        });
    }

    // ---- 13.2: Tn from the firmware's own port write ----

    [Test(Description = "13.2: \"The synchronization and edge detector logic introduces a delay of 2.5 to 3.5 system clock cycles " +
                        "from an edge has been applied to the Tn pin to the counter is updated\" (three whole clocks by the " +
                        "half-cycle rule); 11.9.2: \"transitions on the T0 pin will clock the counter even if the pin is configured " +
                        "as an output\". T0 (PA3) or T1 (PA4) raised, or lowered, by a PORTA write in C: the count in C + 4")]
    public void TnEdgeFromTheFirmwaresPortWrite([Values(0, 1)] int timer, [Values] bool rising, [Values] bool sts, [Values] bool lds)
    {
        var bit = timer == 0 ? 0x08 : 0x10;
        var setup = $"        ldi r16, {bit}\n        out 0x1a, r16\n" + (rising ? "" : $"        out 0x1b, r16\n") +
                    $"        ldi r16, {(rising ? 7 : 6)}\n        out 0x{(timer == 0 ? 0x33 : 0x2e):x2}, r16\n" + Nops(5) +
                    $"        ldi r16, {(rising ? bit : 0)}\n";
        Series(setup, 0x1b, timer == 0 ? 0x32 : 0x2c, 0xff, [(2, 0), (3, 0), (4, 1), (5, 1)], sts, lds);
    }

    // ---- 13.1 and 13.3.1: the prescaler ----

    [Test(Description = "13.3.1: PSR10 \"is normally cleared immediately by hardware, except if the TSM bit is set\"; TSM \"In this " +
                        "mode, the value that is written to the PSR10 bit is kept\". GTCCR = PSR10 written in C reads 0 from C + 1; " +
                        "GTCCR = TSM | PSR10 reads both from C + 1")]
    public void Psr10ReadsClearedFromTheLanding([Values] bool tsm, [Values] bool sts, [Values] bool lds) =>
        Series($"        ldi r16, {(tsm ? 0x81 : 0x01)}\n", 0x23, 0x23, 0xff, [(1, tsm ? 0x81 : 0), (2, tsm ? 0x81 : 0), (3, tsm ? 0x81 : 0)], sts, lds);

    [Test(Description = "13.1: \"The number of system clock cycles from when the timer is enabled to the first count occurs can be " +
                        "from 1 to N+1 system clock cycles\". PSR10 written in C0 restarts the prescaler; TCCR0B = clk/8 written in " +
                        "C0 + 7 counts first one clock after its landing (read in C + 2), written in C0 + 8 N + 1 clocks after it " +
                        "(read in C + 9), and LDS reads it as IN does")]
    public void FirstPrescaledCountFromOneToNPlusOneClocks([Values] bool late, [Values] bool sts, [Values] bool lds)
    {
        // OUT GTCCR in C0, then the TCCR0B write ending in C0 + 7 or C0 + 8
        var setup = "        ldi r16, 1\n        out 0x23, r16\n" + Nops(late ? 5 : 4) + "        ldi r16, 2\n";
        Series(setup, 0x33, 0x32, 0xff, late ? [(2, 0), (8, 0), (9, 1), (10, 1)] : [(1, 0), (2, 1), (3, 1), (9, 1), (10, 2)], sts, lds);
    }

    [Test(Description = "13.3.1: \"When the TSM bit is written to zero, the PSR10 bit is cleared by hardware, and the Timer/Counter " +
                        "start counting\": Timer/Counter0 and Timer/Counter1 at clk/8 held by TSM and released in C count first on " +
                        "the clock of C + 9, read by LDS as by IN")]
    public void TsmReleaseFirstCountByLds([Values(0, 1)] int timer, [Values] bool sts, [Values] bool lds)
    {
        var setup = UnderTsm("        ldi r16, 2\n        out 0x33, r16\n        out 0x2e, r16\n");
        Series(setup, 0x23, timer == 0 ? 0x32 : 0x2c, 0xff, [(8, 0), (9, 1), (16, 1), (17, 2)], sts, lds);
    }

    // ---- Normal mode: OCRnx written takes effect at once (Table 11-8, Table 12-5 "Immediate") ----

    [Test(Description = "Tables 11-8 and 12-5: in Normal mode OCRnx is updated \"Immediate\" (11.5: \"For the normal and Clear Timer " +
                        "on Compare (CTC) modes of operation, the double buffering is disabled\"). TCNTn = 0x30 written in C0 at " +
                        "clk/1, OCRnA = 0x34 written in C = C0 + 3 (TCNTn is 0x33 in C + 1): TCNTn is 0x34 in C + 2 and OCFnA reads " +
                        "set from C + 3; OCRnA = 0x33 written instead, OCFnA from C + 2")]
    public void NormalModeOcrTakesEffectAtOnce([Values(0, 1)] int timer, [Values] bool sts, [Values] bool lds)
    {
        var (tcnt, ocr, tifr, clk) = timer == 0 ? (0x32, 0x36, 0x38, Clk1T0) : (0x2c, 0x2a, 0x0b, Clk1T1);
        // OUT TCNTn in C0; LDI and the write pair end in C0 + 3
        var setup = clk + ClearFlags + $"        ldi r16, 0x30\n        out 0x{tcnt:x2}, r16\n        ldi r16, 0x34\n";
        Series(setup, ocr, tifr, 2, [(1, 0), (2, 0), (3, 2)], sts, lds);
        Series(setup, ocr, tcnt, 0xff, [(1, 0x33), (2, 0x34), (3, 0x35)], sts, lds);
        // OCRnA = 0x33, the count of C + 1: compared from the landing ("compared with the Timer/Counter value at all times"),
        // the match is in C + 1 and the flag reads set from C + 2
        Series(setup.Replace("ldi r16, 0x34", "ldi r16, 0x33"), ocr, tifr, 2, [(1, 0), (2, 2)], sts, lds);
    }

    [Test(Description = "12.8.5: in phase and frequency correct PWM \"The OCR1x Register is updated by the OCR1x Buffer Register\" at " +
                        "BOTTOM and \"The Timer/Counter Overflow Flag (TOV1) is set at the same timer clock cycle as the OCR1x " +
                        "Registers are updated with the double buffer value (at BOTTOM)\"; Figure 12-12 renamed for BOTTOM: on the " +
                        "clock leaving it. Mode 8, ICR1 = 0x40, OCR1B = 0x30 in effect, a new OCR1B in the buffer, TCNT1 = 0x3E written " +
                        "in C (TOV1 in C + 68, BOTTOM in C + 67), the flags cleared in between: with 1 the match is in C + 68 and " +
                        "OCF1B reads from C + 69; with 0 there is none for the BOTTOM of C + 67")]
    public void PfcUpdateWithTov1OnTheClockLeavingBottom([Values(0, 1)] int value, [Values] bool sts, [Values] bool lds)
    {
        // OCR1B = 0x30 written in Normal mode, where it is not buffered, then mode 8, ICR1 and the clock
        var setup = "        ldi r16, 0x30\n        out 0x28, r16\n        ldi r16, 0x10\n        out 0x2e, r16\n        ldi r16, 0x40\n" +
                    "        out 0x24, r16\n        ldi r16, 0x11\n        out 0x2e, r16\n" + Nops(3) +
                    $"        ldi r16, {value}\n        out 0x28, r16\n        ldi r16, 0x3e\n";
        var expected = value == 1 ? new[] { (67, 0), (68, 0), (69, 4), (70, 4) } : new[] { (67, 0), (68, 0), (69, 0), (70, 0) };
        foreach (var (k, flag) in expected)
        {
            var sim = ATtinyX4Simulation.ATtiny84();
            var read = lds ? "        lds r20, 0x2b\n" : "        in r20, 0x0b\n";
            // 40 NOPs, then TIFR1 cleared by C + 43, then the read in C + k
            sim.WithAsm("        rjmp main\n.org 0x40\nmain:\n" + setup + Write(sts, 0x2c) + Nops(40) +
                        "        ldi r17, 0xff\n        out 0x0b, r17\n" + Nops(k - 42 - (lds ? 2 : 1)) + read + "hang:   rjmp hang\n");
            sim.RunCycles(800);
            Assert.That(sim.Data[20] & 4, Is.EqualTo(flag), $"OCF1B in C + {k}, {(sts ? "STS" : "OUT")}, {(lds ? "LDS" : "IN")}");
        }
    }

    [Test(Description = "13.3.1 TSM: \"This ensures that the Timer/Counter is halted\", also on T0 (CS0 = 7); 13.2: the edge reaches " +
                        "the counter three clocks after it is applied. T0 (PA3) raised by a PORTA write in cycle e reaches the counter " +
                        "on the clock of e + 4: GTCCR = TSM | PSR10 written in e + 3 lands before it and halts it (no count), written " +
                        "in e + 4 lands after it (one count); TSM released in e + 3 lets it count, released in e + 4 does not")]
    public void TsmAgainstAT0EdgeOnTheClockItReachesTheCounter([Values] bool release, [Values(3, 4)] int w, [Values] bool sts, [Values] bool lds)
    {
        var setup = "        ldi r16, 0x08\n        out 0x1a, r16\n        ldi r17, 7\n        out 0x33, r17\n" +
                    (release ? "        ldi r17, 0x81\n        out 0x23, r17\n" : "") + Nops(5) +
                    "        out 0x1b, r16\n" + $"        ldi r16, {(release ? 0 : 0x81)}\n" + Nops(w - 3);
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("        rjmp main\n.org 0x40\nmain:\n" + setup + Write(sts, 0x23) + Nops(10) +
                    (lds ? "        lds r20, 0x52\n" : "        in r20, 0x32\n") + "hang:   rjmp hang\n");
        sim.RunCycles(400);
        var counted = release ? w == 3 : w == 4;
        Assert.That(sim.Data[20], Is.EqualTo(counted ? 1 : 0));
    }

    [Test(Description = "13.2: the synchroniser and edge detector run whatever CS02:0 selects and the edge reaches the counter " +
                        "three clocks after it is applied; Table 11-9 CS02:0 = 7 \"Clock on rising edge\". T0 (PA3) raised by a " +
                        "PORTA write in cycle e reaches the counter on the clock of e + 4: TCCR0B = 7 written in e + 3 lands before " +
                        "it (one count), written in e + 4 after it (none); TCCR0B = 0 written in e + 3 stops the timer before it " +
                        "(none), in e + 4 after it (one count)")]
    public void ClockSelectAgainstAT0EdgeOnTheClockItReachesTheCounter([Values] bool deselect, [Values(3, 4)] int w, [Values] bool sts, [Values] bool lds)
    {
        var setup = "        ldi r16, 0x08\n        out 0x1a, r16\n" + (deselect ? "        ldi r17, 7\n        out 0x33, r17\n" : "") + Nops(5) +
                    "        out 0x1b, r16\n" + $"        ldi r16, {(deselect ? 0 : 7)}\n" + Nops(w - 3);
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("        rjmp main\n.org 0x40\nmain:\n" + setup + Write(sts, 0x33) + Nops(10) +
                    (lds ? "        lds r20, 0x52\n" : "        in r20, 0x32\n") + "hang:   rjmp hang\n");
        sim.RunCycles(400);
        var counted = deselect ? w == 4 : w == 3;
        Assert.That(sim.Data[20], Is.EqualTo(counted ? 1 : 0));
    }

    [Test(Description = "11.9.7: TOV0 \"is set when an overflow occurs\" and \"cleared by writing a logic one to the flag\"; the two " +
                        "at one instant are decided by the rule of docs/compat/index.md (a write in cycle C lands before the clock " +
                        "event of C + 1). TCNT0 = 0xFE written in C0 at clk/1 overflows on the clock of C0 + 3: TOV0 = 1 written in " +
                        "C0 + 2 lands first and the overflow sets it again; written in C0 + 3 it clears it")]
    public void Tov0ClearAgainstTheOverflowOfItsLanding([Values(2, 3)] int at, [Values] bool sts, [Values] bool lds)
    {
        // OUT TCNT0 in C0, then the write pair (NOP and OUT, or STS) ends in C0 + at
        var program = Clk1T0 + "        ldi r17, 1\n        ldi r16, 0xfe\n        out 0x32, r16\n" + Nops(at - 2) +
                      (sts ? "        sts 0x58, r17\n" : "        nop\n        out 0x38, r17\n") + Nops(3) +
                      (lds ? "        lds r20, 0x58\n" : "        in r20, 0x38\n");
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("        rjmp main\n.org 0x40\nmain:\n" + program + "hang:   rjmp hang\n");
        sim.RunCycles(400);
        Assert.That(sim.Data[20] & 1, Is.EqualTo(at == 2 ? 1 : 0));
    }

    [Test(Description = "11.5.3 / 12.6.3: \"Changing the COM0x1:0 bits will take effect immediately\"; 11.6: \"The general I/O port " +
                        "function is overridden by the Output Compare (OC0x) from the Waveform Generator if either of the COM0x1:0 bits " +
                        "are set\". OC0A (PB2) or OC1A (PA6) set to 1 by a forced match, COM back to 0 so that PORTx (0) drives the " +
                        "pin, then COM = 3 written in C: the pin takes the OC register's 1 at the landing and PINx reads it from C + 2")]
    public void ComWriteHandsThePinToTheOcRegisterAtTheLanding([Values(0, 1)] int timer, [Values] bool sts, [Values] bool lds)
    {
        var (ddr, ddrValue, tccra, foc, pin, bit) = timer == 0 ? (0x17, 4, 0x30, 0x33, 0x16, 4) : (0x1a, 0x40, 0x2f, 0x22, 0x19, 0x40);
        var setup = $"        ldi r16, {ddrValue}\n        out 0x{ddr:x2}, r16\n        ldi r16, 0xc0\n        out 0x{tccra:x2}, r16\n" +
                    $"        ldi r16, 0x80\n        out 0x{foc:x2}, r16\n        ldi r16, 0\n        out 0x{tccra:x2}, r16\n" + Nops(3) +
                    "        ldi r16, 0xc0\n";
        Series(setup, tccra, pin, bit, [(1, 0), (2, bit), (3, bit)], sts, lds);
    }
}
