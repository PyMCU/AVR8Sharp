using System.Text;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The cycle counts of the ATtiny25/45/85's Timer/Counter1 chapters (12 and 13), pinned by firmware: the write by OUT in
/// cycle W, or by STS whose second cycle is W; the read by IN in cycle R, or by LDS whose second cycle reads in R. A write
/// lands at the end of its cycle and a read samples at the end of its cycle (docs/compat/index.md, "The model of time").
/// Figure 12-2 on the system clock: "1/2 CK Delay", "1 CK Delay" through the input synchronisation, "1 CK Delay",
/// "1/2 CK Delay" back through the output synchronisation.
/// </summary>
[TestFixture]
public class Attiny85Timer1CycleCountsByFirmwareTests
{
    const int TCCR1 = 0x30, TCNT1 = 0x2f, OCR1A = 0x2e, GTCCR = 0x2c, TIFR = 0x38, PINB = 0x16, DDRB = 0x17;

    // setup, then `ldi r16, value` and the write: OUT in W, or STS in W - 1 and W. Then reads in W + after, one per entry,
    // into r20, r21, ...; all reads by LDS or all by IN. With lead set, the setup ends `lead` cycles before W whatever
    // the writer, so that a timer started in it has the same phase at W
    private static byte[] Run(bool sts, bool lds, int io, int value, int readIo, int[] after, string? setup = null,
        Action<ATtiny85Simulation>? board = null, int? lead = null)
    {
        var src = new StringBuilder();
        if (setup != null) src.AppendLine(setup);
        if (lead != null)
        {
            // the ldi and the writer's first cycles come after the padding: OUT is W, STS is W - 1 and W
            var pad = lead.Value - 1 - (sts ? 2 : 1);
            Assert.That(pad, Is.GreaterThanOrEqualTo(0), "lead too short");
            for (var i = 0; i < pad; i++) src.AppendLine("nop");
        }
        src.AppendLine($"ldi r16, {value}");
        src.AppendLine(sts ? $"sts {io + 0x20}, r16" : $"out {io}, r16");
        var at = 0;
        for (var n = 0; n < after.Length; n++)
        {
            // the next instruction starts in W + 1 + at; a read by IN is in its cycle, by LDS in its second
            var gap = after[n] - 1 - at - (lds ? 1 : 0);
            Assert.That(gap, Is.GreaterThanOrEqualTo(0), "reads too close together");
            for (var i = 0; i < gap; i++) src.AppendLine("nop");
            src.AppendLine(lds ? $"lds r{20 + n}, {readIo + 0x20}" : $"in r{20 + n}, {readIo}");
            at = after[n];
        }
        src.AppendLine("loop: rjmp loop");
        var sim = new ATtiny85Simulation();
        board?.Invoke(sim);
        sim.WithAsm(src.ToString());
        sim.RunCycles(after[^1] + (lead ?? 0) + 3000);
        return Enumerable.Range(0, after.Length).Select(n => sim.Cpu.Mmio.Data[20 + n]).ToArray();
    }

    // Starts Timer/Counter1 at CK/1 from TCNT1 = 0 by OUT in cycle S: the count is 1 from the clock of S + 4, so k on the
    // clock of S + 3 + k (Tccr1StartCountsFromTheClockOfW4). Pad the rest with `lead`
    const string StartAtCk1 = "ldi r17, 1\nout 0x30, r17";

    [Test, Description("12.2: \"The Timer/Counter1 register values go through the internal synchronization registers, which cause the " +
                       "input synchronization delay, before affecting the counter operation\"; Figure 12-2 SYNC: 1/2 CK + 1 CK in, " +
                       "1 CK + 1/2 CK out. The figure does not say whether the counter clock the new TCCR1 reaches it with (W + 3 in " +
                       "the model's rounding, where a written TCNT1 is loaded) counts with the old or the new clock select; the " +
                       "emulator counts first on the clock of W + 4, which TCNT1 reads from W + 5 (a choice, pinned here)")]
    public void Tccr1StartCountsFromTheClockOfW4([Values(false, true)] bool sts, [Values(false, true)] bool lds)
    {
        var reads = Run(sts, lds, TCCR1, 1, TCNT1, lds ? [4, 6] : [3, 4, 5, 6]);
        Assert.That(reads, Is.EqualTo(lds ? new byte[] { 0, 2 } : new byte[] { 0, 0, 1, 2 }));
    }

    [Test, Description("12.3.3: \"Timer/Counter1 data written into Timer/Counter1 is delayed by one and half CPU clock cycles in " +
                       "synchronous mode\"; Figure 12-2: TCNT1 reads back through 1 CK + 1/2 CK. On a counter running at CK/1, TCNT1 " +
                       "written in W reads the old count in W + 3, the written value in W + 4 and one more in W + 5")]
    public void TcntWrittenWhileRunningReadsFromW4([Values(false, true)] bool sts, [Values(false, true)] bool lds)
    {
        // S = the OUT TCCR1; W = S + 20: the count on the clock of W + 2 is 19
        var reads = Run(sts, lds, TCNT1, 0x80, TCNT1, lds ? [3, 5] : [3, 4, 5], StartAtCk1, lead: 20);
        Assert.That(reads, Is.EqualTo(lds ? new byte[] { 19, 0x81 } : new byte[] { 19, 0x80, 0x81 }));
    }

    [Test, Description("12.3.4, 12.2: an OCR1A written in W goes through the input synchronisation (1/2 CK + 1 CK) before the " +
                       "comparator uses it: a match on the clock of W + 3 or later sets OCF1A, a value the counter reached on the " +
                       "clock of W + 2 or before gives none (\"A software write that sets TCNT1 and OCR1A to the same value does not " +
                       "generate a compare match\")")]
    public void OcrWriteIsComparedFromTheClockOfW3([Values(false, true)] bool sts, [Values(1, 2, 3, 4)] int clock)
    {
        // OCR1A = 0xF0 at first; the counter at CK/1 started in S has 17 + k on the clock of W + k, W = S + 20
        var setup = "ldi r17, 0xf0\nout 0x2e, r17\nnop\nnop\nnop\nnop\n" + StartAtCk1;
        var tifr = Run(sts, false, OCR1A, 17 + clock, TIFR, [12], setup, lead: 20)[0];
        Assert.That(tifr & 0x40, Is.EqualTo(clock >= 3 ? 0x40 : 0));
    }

    [Test, Description("12.3.4: \"A compare match will set the compare interrupt flag OCF1A after a synchronization delay following " +
                       "the compare event\"; Figure 12-2: OCF1A comes back through OCF1A_SO, 1 CK + 1/2 CK. A match on the clock of T " +
                       "reads in TIFR from T + 1, by IN and by LDS")]
    public void Ocf1aReadsFromTheCycleAfterTheMatch([Values(false, true)] bool lds, [Values(-1, 0, 1, 2)] int offset)
    {
        // OCR1A = 30, started at CK/1 in S: the count is 30 on the clock of T = S + 33. A dummy write to an unused bit of
        // TIFR (bit 0, reserved) stands in as W = S + 20; read in T + offset = W + 13 + offset
        var setup = "ldi r17, 30\nout 0x2e, r17\nnop\nnop\nnop\nnop\n" + StartAtCk1;
        var tifr = Run(false, lds, TIFR, 0x01, TIFR, [13 + offset], setup, lead: 20)[0];
        Assert.That(tifr & 0x40, Is.EqualTo(offset >= 1 ? 0x40 : 0));
    }

    [Test, Description("12.3.1 CTC1: \"Timer/Counter1 is reset to $00 in the CPU clock cycle after a compare match with OCR1C\": " +
                       "at CK/1 with OCR1C = 5, IN TCNT1 on consecutive cycles reads 5 once and 0 in the next cycle")]
    public void CtcResetsInTheCycleAfterTheMatch()
    {
        var src = new StringBuilder("ldi r16, 5\nout 0x2d, r16\nldi r16, 0x81\nout 0x30, r16\nnop\nnop\nnop\nnop\nnop\nnop\n");
        for (var r = 0; r < 14; r++) src.AppendLine($"in r{r + 2}, {TCNT1}");
        src.AppendLine("loop: rjmp loop");
        var sim = new ATtiny85Simulation();
        sim.WithAsm(src.ToString());
        sim.RunCycles(100);
        var reads = Enumerable.Range(2, 14).Select(r => (int)sim.Cpu.Mmio.Data[r]).ToArray();
        for (var i = 1; i < reads.Length; i++)
        {
            Assert.That(reads[i], Is.EqualTo((reads[i - 1] + 1) % 6), $"read {i}: {string.Join(",", reads)}");
        }
    }

    // TOV1 set and the timer stopped before the write, as in ATtiny85Timer1FlagClearReadBackTests
    const string SetTov1 = "ldi r17, 0xff\nout 0x2f, r17\nldi r17, 1\nout 0x30, r17\nnop\nnop\nnop\nnop\nnop\nnop\n" +
                           "ldi r17, 0\nout 0x30, r17\nnop\nnop\nnop\nnop\nnop\nnop";

    [Test, Description("12.3.8 TOV1: \"cleared, after synchronization clock cycle, by writing a logical one to the flag\"; 12.2: " +
                       "\"The read back values are delayed for ... flags (OCF1A, OCF1B, and TOV1)\"; Figure 12-2: TOV1_SI 1/2 CK + 1 CK, " +
                       "TOV1_SO 1 CK + 1/2 CK. A one written in W is in the counter from W + 3 and reads back cleared from W + 4")]
    public void ClearedTov1ReadsBackFromW4OnCk([Values(false, true)] bool sts, [Values(false, true)] bool lds, [Values(3, 4)] int after)
    {
        var tifr = Run(sts, lds, TIFR, 0x04, TIFR, [after], SetTov1)[0];
        Assert.That(tifr & 0x04, Is.EqualTo(after >= 4 ? 0 : 0x04));
    }

    const string LockThePll = "ldi r17, 0x02\nout 0x27, r17\nwait: in r17, 0x27\nsbrs r17, 0\nrjmp wait\nldi r17, 0x06\nout 0x27, r17\n";

    [Test, Description("12.3.8 and 12.2 on PCK: Figure 12-2 ASYNC, 1..2 PCK + 1 PCK in, ~1 CK + no delay out, rounded to whole " +
                       "cycles as TCNT1 is: TOV1 written in W reads set in W + 1 and cleared from W + 2, by IN and by LDS")]
    public void ClearedTov1ReadsBackFromW2OnPck([Values(false, true)] bool sts, [Values(false, true)] bool lds)
    {
        var reads = Run(sts, lds, TIFR, 0x04, TIFR, lds ? [2] : [1, 2], LockThePll + SetTov1);
        Assert.That(reads.Select(r => r & 0x04), Is.EqualTo(lds ? new[] { 0 } : new[] { 0x04, 0 }));
    }

    [Test, Description("13.3.7 (ATtiny15 mode) TOV1: \"cleared, after synchronization clock cycle, by writing a logical one to the " +
                       "flag\"; 13.2: \"The read back values are delayed for ... flags (OCF1A and TOV1)\"; Figure 13-2 gives the PCK " +
                       "delays in both rows: written in W, TOV1 reads set in W + 1 and cleared from W + 2, by IN and by LDS")]
    public void Attiny15ClearedTov1ReadsBackFromW2([Values(false, true)] bool sts, [Values(false, true)] bool lds)
    {
        var reads = Run(sts, lds, TIFR, 0x04, TIFR, lds ? [2] : [1, 2], SetTov1.Replace("ldi r17, 1\n", "ldi r17, 5\n"), board: t =>
        {
            t.WithFrequency(1_600_000);
            t.SelfProgramming.LowFuse = 0xe3;
        });
        Assert.That(reads.Select(r => r & 0x04), Is.EqualTo(lds ? new[] { 0 } : new[] { 0x04, 0 }));
    }

    [Test, Description("13.3.3 (ATtiny15 mode): \"Timer/Counter1 data written into Timer/Counter1 is delayed by one CPU clock cycle in " +
                       "synchronous mode\"; Figure 13-2: \"~1 CK Delay\", \"No Delay\" out. TCNT1 written in W reads the old count in " +
                       "W + 1 and the written one from W + 2, by IN and by LDS")]
    public void Attiny15TcntWriteReadsBackFromW2([Values(false, true)] bool sts, [Values(false, true)] bool lds)
    {
        var reads = Run(sts, lds, TCNT1, 50, TCNT1, lds ? [2] : [1, 2], board: t =>
        {
            t.WithFrequency(1_600_000);
            t.SelfProgramming.LowFuse = 0xe3;
        });
        Assert.That(reads, Is.EqualTo(lds ? new byte[] { 50 } : new byte[] { 0, 50 }));
    }

    [Test, Description("12.3.2 FOC1B: \"If COM1B1 and COM1B0 written in the same cycle as FOC1B, the new settings will be used\"; " +
                       "GTCCR passes GTCCR_SI (Figure 12-2) as FOC1A does: written in W with COM1B = 11, PB4 reads high in PINB from " +
                       "W + 3 (the pin's synchroniser, Figure 10-3, adds a cycle to the edge of W + 2)")]
    public void Foc1bMovesPb4ReadFromW3([Values(false, true)] bool sts, [Values(false, true)] bool lds, [Values(2, 3)] int after)
    {
        var pinb = Run(sts, lds, GTCCR, 0x38, PINB, [after], $"ldi r17, 0x10\nout {DDRB}, r17")[0];
        Assert.That(pinb & 0x10, Is.EqualTo(after >= 3 ? 0x10 : 0));
    }
}
