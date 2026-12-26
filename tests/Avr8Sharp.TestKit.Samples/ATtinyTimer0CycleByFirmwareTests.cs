using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Timer/Counter0 of the ATtiny13A (DS40002307A chapters 11 and 12) and the ATtiny25/45/85 (2586Q chapter 11), the
/// statements that give a clock cycle, run by firmware on the presets. A write is made by OUT in its only cycle C or by
/// STS in its second cycle C, and a read by IN in its only cycle or by LDS in its second ("The internal data SRAM access
/// is performed in two clkCPU cycles", 5.2.3 of both, Figure 5-4 / 5-3); each read is placed at the cycle before, the
/// cycle of and the cycle after the one the statement gives. A write lands at the end of its cycle and a read samples at
/// the end of its cycle (docs/compat/index.md, "The model of time").
/// </summary>
public abstract class ATtinyTimer0CycleByFirmware
{
    protected abstract AvrTestSimulation New();
    protected abstract int Tccr0a { get; }
    protected abstract int Ocr0a { get; }
    protected abstract int Gtccr { get; }
    protected abstract int Tov0 { get; }
    protected abstract int Ocf0a { get; }
    protected const int Tccr0b = 0x33, Tcnt0 = 0x32, Tifr = 0x38, Pinb = 0x16, Ddrb = 0x17, Portb = 0x18;

    static string Nops(int n) => string.Concat(Enumerable.Repeat("        nop\n", n));

    // A write k cycles after the cycle of the instruction before it: OUT in its only cycle, STS in its second
    protected static string Write(bool sts, int io, string reg, int k) =>
        sts ? Nops(k - 2) + $"        sts 0x{io + 0x20:x2}, {reg}\n" : Nops(k - 1) + $"        out 0x{io:x2}, {reg}\n";

    // A read into r20 k cycles after the cycle of the instruction before it: IN in its only cycle, LDS in its second
    protected static string Read(bool lds, int io, int k) =>
        lds ? Nops(k - 2) + $"        lds r20, 0x{io + 0x20:x2}\n" : Nops(k - 1) + $"        in r20, 0x{io:x2}\n";

    protected byte Run(string body)
    {
        var s = New();
        s.WithAsm("        rjmp main\n.org 0x40\nmain:\n" + body + "hang:   rjmp hang\n");
        s.RunCycles(800);
        return s.Data[20];
    }

    static string Out(int io, int value) => $"        ldi r16, {value}\n        out 0x{io:x2}, r16\n";

    // The reads that can be made k cycles after a write in C: IN from C + 1, LDS from C + 2
    static IEnumerable<(bool Lds, int K)> Reads(params int[] ks) =>
        ks.SelectMany(k => k >= 2 ? new[] { (false, k), (true, k) } : new[] { (false, k) });

    [Test(Description = "11.4: \"A CPU write overrides (has priority over) all counter clear or count operations\": TCNT0 written " +
                        "0x40 in cycle C at clk/1 reads 0x40 in C + 1 (the clock of the landing does not count) and counts on " +
                        "from C + 2: 0x41, then 0x42 in C + 3")]
    public void TcntWriteOverridesTheCountOfItsLanding([Values] bool sts)
    {
        foreach (var (lds, k) in Reads(1, 2, 3))
        {
            var r = Run(Out(Tccr0b, 1) + "        ldi r17, 0x40\n" + Write(sts, Tcnt0, "r17", 4) + Read(lds, Tcnt0, k));
            Assert.That(r, Is.EqualTo(0x40 + k - 1), $"{(lds ? "LDS" : "IN")} in C + {k}");
        }
    }

    [Test(Description = "12.2 / 11.3.2: \"The number of system clock cycles from when the timer is enabled to the first count " +
                        "occurs can be from 1 to N+1 system clock cycles\" (6 > CS0 > 1), with the prescaler reset by PSR10 [PSR0] " +
                        "in cycle P, so that the clk/8 tap goes on the clocks of P + 9, P + 17: TCCR0B = 2 written in P + d counts " +
                        "first on the first tap after its landing; the first count comes 2 to N + 1 = 9 cycles after the write's " +
                        "cycle, within the range. The tap on the very clock of the landing goes with the clock select written " +
                        "before (TCNT0 stays 0)")]
    public void FirstPrescaledCountAfterTheClockSelectWrite([Values] bool sts, [Range(2, 11)] int d)
    {
        var landing = d + 1;
        var first = landing < 9 ? 9 : landing < 17 ? 17 : 25;
        Assert.That(first - d, Is.InRange(1, 9), "within 1 to N + 1 of the write");
        foreach (var (lds, k) in Reads(first - d - 1, first - d, first - d + 1).Where(x => x.K >= 1))
        {
            var r = Run(Out(Tcnt0, 0) + "        ldi r16, 1\n        ldi r17, 2\n        out 0x" + Gtccr.ToString("x2") + ", r16\n" +
                        Write(sts, Tccr0b, "r17", d) + Read(lds, Tcnt0, k));
            Assert.That(r, Is.EqualTo(d + k >= first ? 1 : 0), $"{(lds ? "LDS" : "IN")} in P + {d + k}, TCCR0B written in P + {d}");
        }
    }

    [Test(Description = "Figures 11-9 and 11-10 (clk/8): TCNT0 moves and the flag is set on the same clock; 11.5: \"A match will " +
                        "set the Output Compare Flag (OCF0A ...) at the next timer clock cycle\"; 11.7.1: \"the Timer/Counter Overflow " +
                        "Flag (TOV0) will be set in the same timer clock cycle as the TCNT0 becomes zero\". OCR0A = 0xFE, TCNT0 = 0xFD, " +
                        "clk/8, held by TSM and PSR10 [PSR0] and released in P: TCNT0 0xFE on P + 9, 0xFF and OCF0A on P + 17, 0x00 and TOV0 on P + 25")]
    public void FlagsComeOnTheClockOfTheCount([Values] bool lds)
    {
        string Body(int io, int k) => Out(Gtccr, 0x81) + Out(Ocr0a, 0xfe) + Out(Tcnt0, 0xfd) + Out(Tccr0b, 2) + "        ldi r16, 0\n" +
                                      $"        out 0x{Gtccr:x2}, r16\n" + Read(lds, io, k);
        foreach (var k in new[] { 16, 17, 18 })
        {
            Assert.That(Run(Body(Tcnt0, k)), Is.EqualTo(k >= 17 ? 0xff : 0xfe), $"TCNT0 in P + {k}");
            Assert.That(Run(Body(Tifr, k)) & (Ocf0a | Tov0), Is.EqualTo(k >= 17 ? Ocf0a : 0), $"TIFR in P + {k}");
        }
        foreach (var k in new[] { 24, 25, 26 })
        {
            Assert.That(Run(Body(Tcnt0, k)), Is.EqualTo(k >= 25 ? 0x00 : 0xff), $"TCNT0 in P + {k}");
            Assert.That(Run(Body(Tifr, k)) & (Ocf0a | Tov0), Is.EqualTo(k >= 25 ? Ocf0a | Tov0 : Ocf0a), $"TIFR in P + {k}");
        }
    }

    [Test(Description = "Figure 11-8 (no prescaling): TOV0 set on the clock that takes TCNT0 from MAX to BOTTOM; Figure 11-11 (CTC, " +
                        "clk/8): OCF0A set and TCNT0 cleared on the clock from TOP to BOTTOM. Released from TSM in P: at clk/1 " +
                        "TCNT0 = 0xFE reads 0xFF in P + 2, 0x00 with TOV0 in P + 3 and 0x01 in P + 4; in CTC with OCR0A = 0xFE at clk/8, TCNT0 = " +
                        "0xFD reads 0xFE from P + 9 and 0x00 with OCF0A in P + 17")]
    public void OverflowAtClk1AndCtcClearAtClk8([Values] bool lds, [Values] bool ctc)
    {
        var at = ctc ? 17 : 3;
        var flag = ctc ? Ocf0a : Tov0;
        string Body(int io, int k) => Out(Gtccr, 0x81) + Out(Ocr0a, 0xfe) + Out(Tcnt0, ctc ? 0xfd : 0xfe) + Out(Tccr0a, ctc ? 2 : 0) +
                                      Out(Tccr0b, ctc ? 2 : 1) + "        ldi r16, 0\n" + $"        out 0x{Gtccr:x2}, r16\n" + Read(lds, io, k);
        foreach (var k in new[] { at - 1, at, at + 1 }.Where(k => !lds || k >= 2))
        {
            Assert.That(Run(Body(Tcnt0, k)), Is.EqualTo(k < at ? (ctc ? 0xfe : 0xff) : ctc ? 0 : k - at), $"TCNT0 in P + {k}");
            Assert.That(Run(Body(Tifr, k)) & flag, Is.EqualTo(k >= at ? flag : 0), $"TIFR in P + {k}");
        }
    }

    [Test(Description = "11.5 / 11.9.7 [11.9.8]: TOV0 \"is cleared by writing a logic one to the flag\"; written so that it lands " +
                        "with the overflow (TCNT0 = 0xFD at clk/8 released from TSM in P overflows on the clock of P + 25; the write in " +
                        "P + 24 lands with it) the overflow comes after the write and " +
                        "TOV0 reads set; written in P + 25 it clears the flag (by the rule: a write and a clock event at the same " +
                        "instant, the write first)")]
    public void Tov0ClearAgainstTheOverflowOfItsLanding([Values] bool sts, [Values(24, 25)] int c)
    {
        var r = Run(Out(Gtccr, 0x81) + Out(Tcnt0, 0xfd) + Out(Tccr0b, 2) + "        ldi r16, 0\n" + $"        ldi r17, {Tov0}\n" +
                    $"        out 0x{Gtccr:x2}, r16\n" + Write(sts, Tifr, "r17", c) + Read(false, Tifr, 2));
        Assert.That(r & Tov0, Is.EqualTo(c == 24 ? Tov0 : 0));
    }

    [Test(Description = "12.4.1 / 11.9.1: PSR10 [PSR0] \"is normally cleared immediately by hardware, except if the TSM bit is " +
                        "set\": written in C it reads 0 in C + 1 (IN) and C + 2 (LDS); with TSM it reads 1")]
    public void PsrReadsClearedAtOnce([Values] bool sts, [Values] bool tsm)
    {
        foreach (var (lds, k) in Reads(1, 2))
        {
            var r = Run($"        ldi r17, {(tsm ? 0x81 : 1)}\n" + Write(sts, Gtccr, "r17", 2) + Read(lds, Gtccr, k));
            Assert.That(r & 0x81, Is.EqualTo(tsm ? 0x81 : 0), $"{(lds ? "LDS" : "IN")} in C + {k}");
        }
    }

    [Test(Description = "12.4.1 / 11.9.1 TSM: \"When the TSM bit is written to zero, the PSR10 [PSR0] bit is cleared by hardware, " +
                        "and the Timer/Counter start counting\"; the prescaler is released at the landing of the write in C and its " +
                        "clk/8 tap goes N clocks later: TCNT0 reads 0 in C + 8, 1 in C + 9 and C + 10")]
    public void TsmReleaseCountsFirstNClocksAfterTheLanding([Values] bool sts)
    {
        foreach (var (lds, k) in Reads(8, 9, 10))
        {
            var r = Run(Out(Gtccr, 0x81) + Out(Tcnt0, 0) + Out(Tccr0b, 2) + "        ldi r17, 0\n" + Write(sts, Gtccr, "r17", 2) +
                        Read(lds, Tcnt0, k));
            Assert.That(r, Is.EqualTo(k >= 9 ? 1 : 0), $"{(lds ? "LDS" : "IN")} in C + {k}");
        }
    }

    [Test(Description = "12.4.1 / 11.9.1 TSM: \"This ensures that the Timer/Counter is halted\": at clk/1 too; released by a " +
                        "write in C, the counter holds through the cycle after the write as after a prescaler reset, and counts " +
                        "from C + 2")]
    public void TsmReleaseAtClk1([Values] bool sts)
    {
        foreach (var (lds, k) in Reads(1, 2, 3))
        {
            var r = Run(Out(Gtccr, 0x81) + Out(Tcnt0, 0) + Out(Tccr0b, 1) + Nops(20) + "        ldi r17, 0\n" +
                        Write(sts, Gtccr, "r17", 2) + Read(lds, Tcnt0, k));
            Assert.That(r, Is.EqualTo(k - 1), $"{(lds ? "LDS" : "IN")} in C + {k}");
        }
    }

    [Test(Description = "12.3 / 11.3.3: \"The synchronization and edge detector logic introduces a delay of 2.5 to 3.5 system " +
                        "clock cycles from an edge has been applied to the T0 pin to the counter is updated\", three by the rounding " +
                        "of half cycles: the firmware's own write raises T0 (PB2) at its landing, the start of C + 1, and TCNT0 " +
                        "counts on the clock of C + 4: it reads 0 in C + 3, 1 in C + 4 and C + 5. By OUT, STS and SBI")]
    public void T0EdgeReachesTheCounterThreeClocksAfterTheLanding([Values("out", "sts", "sbi")] string how)
    {
        foreach (var (lds, k) in Reads(3, 4, 5))
        {
            var write = how switch {
                "out" => Write(false, Portb, "r17", 2),
                "sts" => Write(true, Portb, "r17", 2),
                _ => "        sbi 0x18, 2\n",
            };
            var r = Run(Out(Ddrb, 4) + Out(Tccr0b, 7) + Nops(5) + "        ldi r17, 4\n" + write + Read(lds, Tcnt0, k));
            Assert.That(r, Is.EqualTo(k >= 4 ? 1 : 0), $"{how}, {(lds ? "LDS" : "IN")} in C + {k}");
        }
    }

    [Test(Description = "12.3 / 11.3.3, Figure 12-2 [11-3]: the T0 synchroniser and edge detector stand ahead of the clock select " +
                        "and run whatever CS0 selects, so an edge applied before the write that selects T0 counts if it reaches the " +
                        "counter after that write lands: T0 raised at the landing of a PORTB write in E (on the pin from E + 1, at " +
                        "the counter on the clock of E + 4), TCCR0B = 7 written in E + j: counted for j up to 3 (the select lands " +
                        "on E + 4 at the latest, before the edge), not for j = 4")]
    public void T0EdgeBeforeTheSelectCountsIfItReachesTheCounterAfterIt([Values] bool sts, [Values(2, 3, 4)] int j)
    {
        var r = Run(Out(Ddrb, 4) + "        ldi r17, 4\n        ldi r18, 7\n        out 0x18, r17\n" + Write(sts, Tccr0b, "r18", j) +
                    Nops(10) + Read(false, Tcnt0, 1));
        Assert.That(r, Is.EqualTo(j <= 3 ? 1 : 0));
    }

    [Test(Description = "Choice, 12.3 / 11.3.3: \"Each half period of the external clock applied must be longer than one system " +
                        "clock cycle to ensure correct sampling\" gives no outcome for a shorter one; the pin is sampled once a " +
                        "cycle, and T0 high for one cycle and low for one cycle, five times (the fastest firmware can toggle it), " +
                        "counts five")]
    public void T0HalfPeriodsOfOneCycleAreCounted()
    {
        var r = Run(Out(Ddrb, 4) + Out(Tccr0b, 7) + "        ldi r17, 4\n        ldi r18, 0\n" +
                    string.Concat(Enumerable.Repeat("        out 0x18, r17\n        out 0x18, r18\n", 5)) + Nops(10) + Read(false, Tcnt0, 1));
        Assert.That(r, Is.EqualTo(5));
    }

    [Test(Description = "11.9.2 [11.9.3] FOC0A:\"When writing a logical one to the FOC0A bit, an immediate Compare Match is forced " +
                        "on the Waveform Generation unit\": with COM0A = 3 the OC0A pin (PB0) goes high at the landing of the write " +
                        "in C, which PINB reads from C + 2 as it reads a PORTB write (Figure 10-4 [10-4], the synchroniser)")]
    public void Foc0aMovesThePinAtTheLanding([Values] bool sts)
    {
        foreach (var (lds, k) in Reads(1, 2, 3))
        {
            var r = Run(Out(Ddrb, 1) + Out(Tccr0a, 0xc0) + "        ldi r17, 0x80\n" + Write(sts, Tccr0b, "r17", 2) + Read(lds, Pinb, k));
            Assert.That(r & 1, Is.EqualTo(k >= 2 ? 1 : 0), $"{(lds ? "LDS" : "IN")} in C + {k}");
        }
    }

    [Test(Description = "11.5.3: \"Changing the COM0x[1:0] bits will take effect immediately\"; 11.6: the port is overridden by OC0x " +
                        "\"if either of the COM0x[1:0] bits are set\": OC0A set to one by FOC0A, then disconnected with PORTB0 = 0; " +
                        "TCCR0A written in C with COM0A = 3 puts OC0A on PB0 at the landing, PINB reads it from C + 2")]
    public void ComWriteConnectsThePinAtTheLanding([Values] bool sts)
    {
        foreach (var (lds, k) in Reads(1, 2, 3))
        {
            var r = Run(Out(Ddrb, 1) + Out(Tccr0a, 0xc0) + Out(Tccr0b, 0x80) + Out(Tccr0a, 0) + "        ldi r17, 0xc0\n" +
                        Write(sts, Tccr0a, "r17", 2) + Read(lds, Pinb, k));
            Assert.That(r & 1, Is.EqualTo(k >= 2 ? 1 : 0), $"{(lds ? "LDS" : "IN")} in C + {k}");
        }
    }

    [Test(Description = "11.5.2: \"All CPU write operations to the TCNT0 Register will block any Compare Match that occur in the next " +
                        "timer clock cycle\"; 11.5.3: \"If the value written to TCNT0 equals the OCR0x value, the Compare Match will be " +
                        "missed\": at clk/1 TCNT0 written equal to OCR0A = 0x41 in C sets no OCF0A in C + 2 or C + 3; written 0x40 the " +
                        "match of 0x41, a timer clock later, is not blocked: OCF0A reads 0 in C + 2, set in C + 3 and C + 4")]
    public void TcntWriteBlocksTheMatchOfItsValueOnly([Values] bool sts, [Values(0x40, 0x41)] int value)
    {
        foreach (var (lds, k) in Reads(2, 3, 4))
        {
            var r = Run(Out(Ocr0a, 0x41) + Out(Tcnt0, 0x80) + Out(Tccr0b, 1) + $"        ldi r17, {value}\n" + Write(sts, Tcnt0, "r17", 2) +
                        Read(lds, Tifr, k));
            Assert.That(r & Ocf0a, Is.EqualTo(value == 0x40 && k >= 3 ? Ocf0a : 0), $"{(lds ? "LDS" : "IN")} in C + {k}");
        }
    }

    [Test(Description = "11.5: in the PWM modes the double buffering \"synchronizes the update of the OCR0x Compare Registers to " +
                        "either top or bottom\" (mode 7: Figure 11-6, \"OCRnx Update\" at the wrap from TOP). OCR0A = 9, mode 7 at " +
                        "clk/1 started in C0 wraps on the clock of C0 + 11; OCR0A = 20 written to land on that clock (by the rule: " +
                        "the write first) is the next period's TOP, and TCNT0 reads 10 in C0 + 21; written a cycle later it waits " +
                        "for the next wrap and TCNT0 reads 0 in C0 + 21")]
    public void BufferedOcr0aWrittenOnTheWrap([Values] bool sts, [Values(10, 11)] int c)
    {
        var r = Run(Out(Ocr0a, 9) + Out(Tcnt0, 0) + Out(Tccr0a, 3) + "        ldi r16, 0x09\n        ldi r17, 20\n" +
                    "        out 0x33, r16\n" + Write(sts, Ocr0a, "r17", c) + Read(false, Tcnt0, 21 - c));
        Assert.That(r, Is.EqualTo(c == 10 ? 10 : 0));
    }
}

[TestFixture]
public class ATtiny13Timer0CycleByFirmwareTests : ATtinyTimer0CycleByFirmware
{
    protected override AvrTestSimulation New() => new ATtiny13Simulation();
    protected override int Tccr0a => 0x2f;
    protected override int Ocr0a => 0x36;
    protected override int Gtccr => 0x28;
    protected override int Tov0 => 1 << 1;
    protected override int Ocf0a => 1 << 2;
}

[TestFixture]
public class ATtiny85Timer0CycleByFirmwareTests : ATtinyTimer0CycleByFirmware
{
    protected override AvrTestSimulation New() => new ATtiny85Simulation();
    protected override int Tccr0a => 0x2a;
    protected override int Ocr0a => 0x29;
    protected override int Gtccr => 0x2c;
    protected override int Tov0 => 1 << 1;
    protected override int Ocf0a => 1 << 4;
}
