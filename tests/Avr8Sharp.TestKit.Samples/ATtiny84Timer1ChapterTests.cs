using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The 16-bit Timer/Counter1 (Atmel-8006K chapter 12), the timer prescaler (chapter 13) and the timer vectors of the
/// ATtiny24/44/84 on the preset's own registers, vectors and pins: OC1A on PA6, OC1B on PA5, ICP1 on PA7, T1 on PA4,
/// TCCR1A 0x4F, TCCR1B 0x4E, TCCR1C 0x42, TCNT1 0x4C, OCR1A 0x4A, OCR1B 0x48, ICR1 0x44, TIMSK1 0x2C, TIFR1 0x2B.
/// </summary>
[TestFixture]
public class ATtiny84Timer1ChapterTests
{
    const ushort TCCR0A = 0x50, TCCR0B = 0x53, TCNT0 = 0x52, OCR0A = 0x56, OCR0B = 0x5C, TIMSK0 = 0x59, TIFR0 = 0x58;
    const ushort TCCR1A = 0x4F, TCCR1B = 0x4E, TCCR1C = 0x42, TCNT1 = 0x4C, OCR1A = 0x4A, OCR1B = 0x48, ICR1 = 0x44;
    const ushort TIMSK1 = 0x2C, TIFR1 = 0x2B, GTCCR = 0x43, DDRA = 0x3A, PORTA = 0x3B, ACSR = 0x28, SREG = 0x5F;
    const int TOV1 = 1, OCF1A = 2, OCF1B = 4, ICF1 = 0x20;
    const int ICNC1 = 0x80, ICES1 = 0x40, FOC1A = 0x80, FOC1B = 0x40;

    static ATtinyX4Simulation New() => ATtinyX4Simulation.ATtiny84();
    static byte R(ATtinyX4Simulation t, ushort a) => t.Cpu.ReadData(a);
    static void W(ATtinyX4Simulation t, ushort a, int v) => t.Cpu.WriteData(a, (byte)v);
    static int R16(ATtinyX4Simulation t, ushort low) { var l = R(t, low); return (R(t, (ushort)(low + 1)) << 8) | l; }
    static void W16(ATtinyX4Simulation t, ushort low, int v) { W(t, (ushort)(low + 1), v >> 8); W(t, low, v & 0xFF); }
    static bool Oc1a(ATtinyX4Simulation t) => t.PortA.GetPinState(6) == PinState.High;
    static bool Oc1b(ATtinyX4Simulation t) => t.PortA.GetPinState(5) == PinState.High;

    static List<(int n, bool a, bool b, int f)> Trace(ATtinyX4Simulation t, int clocks)
    {
        var list = new List<(int, bool, bool, int)>(clocks);
        for (var i = 0; i < clocks; i++) { t.RunCycles(1); list.Add((R16(t, TCNT1), Oc1a(t), Oc1b(t), R(t, TIFR1))); }
        return list;
    }

    static List<int> Edges(IReadOnlyList<bool> levels)
    {
        var e = new List<int>();
        for (var i = 1; i < levels.Count; i++) if (levels[i] != levels[i - 1]) e.Add(i);
        return e;
    }

    // Mode, compare outputs and TOP set, the timer started at clk/cs
    static ATtinyX4Simulation Start(int mode, int com, int ocra, int ocrb, int icr = 0, int cs = 1)
    {
        var t = New();
        W(t, DDRA, (1 << 6) | (1 << 5));
        W(t, TCCR1A, com | (mode & 3));
        W(t, TCCR1B, (mode & 0xC) << 1);
        W16(t, ICR1, icr);
        W16(t, OCR1A, ocra);
        W16(t, OCR1B, ocrb);
        W(t, TCCR1B, ((mode & 0xC) << 1) | cs);
        return t;
    }

    // ── Vectors and flags ────────────────────────────────────────────────────────────────────────────────────────

    // Vector table of 17 one-word entries; handler n loads n into r20 and the flag register into r21
    static string VectorProgram(ushort tifr)
    {
        var s = new System.Text.StringBuilder("rjmp main\n");
        for (var i = 1; i < 17; i++) s.Append($"rjmp v{i}\n");
        s.Append("main: rjmp main\n");
        for (var i = 1; i < 17; i++) s.Append($"v{i}: ldi r20, {i}\nlds r21, 0x{tifr:X2}\nhold{i}: rjmp hold{i}\n");
        return s.ToString();
    }

    [TestCase(5, (ushort)0x2C, (ushort)0x2B, 0x20, TestName = "Vector5_TimerCounter1Capture")]
    [TestCase(6, (ushort)0x2C, (ushort)0x2B, 0x02, TestName = "Vector6_TimerCounter1CompareA")]
    [TestCase(7, (ushort)0x2C, (ushort)0x2B, 0x04, TestName = "Vector7_TimerCounter1CompareB")]
    [TestCase(8, (ushort)0x2C, (ushort)0x2B, 0x01, TestName = "Vector8_TimerCounter1Overflow")]
    [TestCase(9, (ushort)0x59, (ushort)0x58, 0x02, TestName = "Vector9_TimerCounter0CompareA")]
    [TestCase(10, (ushort)0x59, (ushort)0x58, 0x04, TestName = "Vector10_TimerCounter0CompareB")]
    [TestCase(11, (ushort)0x59, (ushort)0x58, 0x01, TestName = "Vector11_TimerCounter0Overflow")]
    [Description("Table 9-1: TIM1_CAPT 0x0005, TIM1_COMPA 0x0006, TIM1_COMPB 0x0007, TIM1_OVF 0x0008, TIM0_COMPA 0x0009, " +
                 "TIM0_COMPB 0x000A, TIM0_OVF 0x000B; 11.9.6, 12.11.8: the interrupt is enabled \"When the ... bit is " +
                 "written to one, and the I-bit in the Status Register is set\"; 11.9.7, 12.11.9: the flag \"is cleared " +
                 "by hardware when executing the corresponding interrupt handling vector\"")]
    public void TimerVectors(int vector, ushort timsk, ushort tifr, int bit)
    {
        var t = New();
        t.WithAsm(VectorProgram(tifr));
        t.RunCycles(4);
        // The event: a capture, a match at 50, an overflow
        if (vector == 5) { W(t, TCCR1B, ICES1 | 1); t.RunCycles(5); t.PortA.SetPinValue(7, true); }
        else if (vector is 6 or 7) { W16(t, OCR1A, 50); W16(t, OCR1B, 50); W(t, TCCR1B, 1); }
        else if (vector == 8) { W16(t, TCNT1, 0xFFF0); W(t, TCCR1B, 1); }
        else if (vector is 9 or 10) { W(t, OCR0A, 50); W(t, OCR0B, 50); W(t, TCCR0B, 1); }
        else { W(t, TCNT0, 0xF0); W(t, TCCR0B, 1); }
        W(t, SREG, 0x80);
        t.RunCycles(100);
        Assert.That(R(t, tifr) & bit, Is.EqualTo(bit), "the flag is set");
        Assert.That(t.Cpu.Mmio.Data[20], Is.Zero, "masked");
        W(t, SREG, 0);
        W(t, timsk, bit);
        t.RunCycles(20);
        Assert.That(t.Cpu.Mmio.Data[20], Is.Zero, "I-bit clear");
        W(t, SREG, 0x80);
        t.RunCycles(20);
        Assert.That(t.Cpu.Mmio.Data[20], Is.EqualTo(vector));
        Assert.That(t.Cpu.Mmio.Data[21] & bit, Is.Zero, "cleared by the vector");
    }

    [TestCase((ushort)0x58, 0x07)]
    [TestCase((ushort)0x2B, 0x27)]
    [Description("11.9.7 TIFR0, 12.11.9 TIFR1: each flag \"is cleared by writing a logic one to the flag\"; a zero " +
                 "written leaves it")]
    public void FlagsAreClearedByWritingAOne(ushort tifr, int flags)
    {
        var t = New();
        // Every flag set: both timers overflow and match, and a capture
        W16(t, OCR1A, 3); W16(t, OCR1B, 3); W16(t, TCNT1, 0xFFFE);
        W(t, OCR0A, 3); W(t, OCR0B, 3); W(t, TCNT0, 0xFE);
        W(t, TCCR1B, ICES1 | 1); W(t, TCCR0B, 1);
        t.RunCycles(10);
        t.PortA.SetPinValue(7, true);
        t.RunCycles(10);
        W(t, TCCR1B, 0); W(t, TCCR0B, 0);
        Assert.That(R(t, tifr), Is.EqualTo(flags));
        W(t, tifr, 0);
        Assert.That(R(t, tifr), Is.EqualTo(flags));
        for (var bit = 1; bit < 0x40; bit <<= 1)
        {
            if ((flags & bit) == 0) continue;
            var before = R(t, tifr);
            W(t, tifr, bit);
            Assert.That(R(t, tifr), Is.EqualTo(before & ~bit), $"bit {bit}");
        }
    }

    // ── Clock sources and prescaler ──────────────────────────────────────────────────────────────────────────────

    [TestCase(1, 1)]
    [TestCase(2, 8)]
    [TestCase(3, 64)]
    [TestCase(4, 256)]
    [TestCase(5, 1024)]
    [Description("Table 12-6: CS12:0 = 1 clkI/O/1, 2 /8, 3 /64, 4 /256, 5 /1024; 13: \"Timer/Counter0 and Timer/Counter1 " +
                 "share the same prescaler module, but the Timer/Counters can have different prescaler settings\"")]
    public void Timer1ClockSelect(int cs, int n)
    {
        var t = New();
        W(t, TCCR1B, cs);
        W(t, TCCR0B, 1); // Timer/Counter0 at clk/1 beside it
        t.RunCycles(n * 3);
        var c = R16(t, TCNT1);
        t.RunCycles(n * 10);
        Assert.That(R16(t, TCNT1), Is.EqualTo(c + 10));
    }

    [TestCase(6, false)]
    [TestCase(7, true)]
    [Description("Table 12-6: CS12:0 = 6 \"External clock source on T1 pin. Clock on falling edge\", 7 \"rising edge\"; " +
                 "T1 is PA4 (Figure 1-1)")]
    public void T1OnPa4CountsTheSelectedEdge(int cs, bool rising)
    {
        var t = New();
        W(t, TCCR1B, cs);
        t.RunCycles(5);
        for (var i = 0; i < 4; i++) { t.PortA.SetPinValue(4, true); t.RunCycles(5); t.PortA.SetPinValue(4, false); t.RunCycles(5); }
        Assert.That(R16(t, TCNT1), Is.EqualTo(4));
        t.PortA.SetPinValue(4, true); t.RunCycles(5);
        Assert.That(R16(t, TCNT1), Is.EqualTo(rising ? 5 : 4));
    }

    [Test(Description = "13.1: \"The prescaler is free running, i.e., operates independently of the Clock Select logic ... " +
                        "The number of system clock cycles from when the timer is enabled to the first count occurs can be " +
                        "from 1 to N+1 system clock cycles\"; both timers count from the one prescaler")]
    public void FirstPrescaledCountComesFromTheFreeRunningPrescaler()
    {
        var firsts = new HashSet<int>();
        for (var k = 0; k < 16; k++)
        {
            var t = New();
            W(t, GTCCR, 1);
            t.RunCycles(k);
            W(t, TCCR0B, 2);
            W(t, TCCR1B, 2);
            var c = 0;
            do { t.RunCycles(1); c++; } while (R(t, TCNT0) == 0);
            Assert.That(R16(t, TCNT1), Is.EqualTo(1), $"in step, k = {k}, c = {c}");
            Assert.That(c, Is.InRange(1, 9));
            firsts.Add(c);
        }
        Assert.That(firsts.Count, Is.EqualTo(8), "the phase of the prescaler, not of the enable");
    }

    [Test(Description = "13.3.1: \"Writing the TSM bit to one activates the Timer/Counter Synchronization mode. In this " +
                        "mode, the value that is written to the PSR10 bit is kept, hence keeping the Prescaler Reset signal " +
                        "asserted. This ensures that the Timer/Counter is halted\": Timer/Counter1 too")]
    public void TsmHaltsTimerCounter1()
    {
        var t = New();
        W(t, TCCR1B, 1);
        W(t, GTCCR, 0x81);
        var c = R16(t, TCNT1);
        t.RunCycles(100);
        Assert.That(R16(t, TCNT1), Is.EqualTo(c), "clk/1 halted too");
        W(t, GTCCR, 0);
        t.RunCycles(10);
        Assert.That(R16(t, TCNT1), Is.GreaterThan(c));
    }

    [Test(Description = "13.3.1: with TSM and PSR10 set \"the Timer/Counter is halted\". Figure 13-2 takes the T0 " +
                        "synchronisation around the prescaler and its Clear, but the register's own description wins: an " +
                        "external clock is halted too")]
    public void TsmHaltsTheExternalClock()
    {
        var t = New();
        W(t, TCCR0B, 7);
        W(t, GTCCR, 0x81);
        t.RunCycles(5);
        for (var i = 0; i < 3; i++) { t.PortA.SetPinValue(3, true); t.RunCycles(4); t.PortA.SetPinValue(3, false); t.RunCycles(4); }
        Assert.That(R(t, TCNT0), Is.Zero);
    }

    // ── Counter ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Test(Description = "12.4: \"When no clock source is selected (CS12:0 = 0) the timer is stopped. However, the TCNT1 " +
                        "value can be accessed by the CPU\"; \"A CPU write overrides (has priority over) all counter clear " +
                        "or count operations\": OUT TCNT1 at clk/1, a NOP, IN reads one count after the write")]
    public void Timer1StoppedAndCpuWritePriority()
    {
        var s = New();
        W16(s, TCNT1, 0x1234);
        s.RunCycles(300);
        Assert.That(R16(s, TCNT1), Is.EqualTo(0x1234));
        var t = New();
        t.WithAsm(@"
            ldi r16, 1
            out 0x2E, r16   ; TCCR1B = CS10
            ldi r16, 0
            out 0x2D, r16   ; TCNT1H
            ldi r16, 0x30
            out 0x2C, r16   ; TCNT1L
            nop
            in r17, 0x2C
        loop: rjmp loop");
        t.RunCycles(8);
        Assert.That(t.Cpu.Mmio.Data[17], Is.EqualTo(0x31));
    }

    [Test(Description = "12.8.1: \"The counter simply overruns when it passes its maximum 16-bit value (MAX = 0xFFFF) and " +
                        "then restarts from the BOTTOM (0x0000). In normal operation the Timer/Counter Overflow Flag (TOV1) " +
                        "will be set in the same timer clock cycle as the TCNT1 becomes zero ... it is only set, not " +
                        "cleared\" (Table 12-1's \"MAX ... 0xFF\" is the 8-bit table's)")]
    public void NormalModeWrapsAt0xFFFF()
    {
        var t = New();
        W16(t, TCNT1, 0xFFFA);
        W(t, TCCR1B, 1);
        var s = Trace(t, 300);
        var wrap = s.FindIndex(x => x.n == 0);
        Assert.That(s[wrap - 1].n, Is.EqualTo(0xFFFF));
        Assert.That((s[wrap - 1].f & TOV1, s[wrap].f & TOV1), Is.EqualTo((0, TOV1)));
        Assert.That(s.Skip(wrap).All(x => (x.f & TOV1) != 0), "only set");
        Assert.That(s.Where(x => x.n == 0xFF || x.n == 0x100).Count(), Is.EqualTo(2), "no wrap at 0xFF");
    }

    [Test(Description = "12.6: \"A match will set the Output Compare Flag (OCF1x) at the next timer clock cycle\"; Figures " +
                        "12-10 and 12-11: OCF1x set on the clock from OCR1x to OCR1x + 1, at clk/1 and clk/8")]
    public void CompareFlagsOnTheClockAfterTheMatch([Values(1, 2)] int cs)
    {
        var t = New();
        W16(t, OCR1A, 0x110);
        W16(t, OCR1B, 0x120);
        W16(t, TCNT1, 0x10C);
        W(t, TCCR1B, cs);
        var s = Trace(t, cs == 1 ? 40 : 320);
        bool a = false, b = false;
        for (var i = 1; i < s.Count; i++)
        {
            var (p, c) = (s[i - 1], s[i]);
            if (p.n == 0x110 && c.n == 0x111) { Assert.That((p.f & OCF1A, c.f & OCF1A), Is.EqualTo((0, OCF1A))); a = true; }
            if (p.n == 0x120 && c.n == 0x121) { Assert.That((p.f & OCF1B, c.f & OCF1B), Is.EqualTo((0, OCF1B))); b = true; }
        }
        Assert.That(a && b);
    }

    [Test(Description = "12.6.2: \"All CPU writes to the TCNT1 Register will block any compare match that occurs in the " +
                        "next timer clock cycle, even when the timer is stopped\"; 12.11.4: \"for all compare units\"; " +
                        "12.6.3: \"If the value written to TCNT1 equals the OCR1x value, the compare match will be missed\"")]
    public void Tcnt1WriteBlocksBothUnits([Values(false, true)] bool stopped)
    {
        var t = New();
        W16(t, OCR1A, 0x200);
        W16(t, OCR1B, 0x200);
        if (!stopped) { W(t, TCCR1B, 1); t.RunCycles(10); }
        W16(t, TCNT1, 0x200);
        if (stopped) { t.RunCycles(10); W(t, TCCR1B, 1); }
        t.RunCycles(50);
        Assert.That(R(t, TIFR1) & (OCF1A | OCF1B), Is.Zero);
    }

    // ── Compare output ───────────────────────────────────────────────────────────────────────────────────────────

    [Test(Description = "Table 12-2 (non-PWM): COM1x1:0 = 1 toggle, 2 clear (\"Set output to low level\"), 3 set (\"Set " +
                        "output to high level\") OC1x on Compare Match, 0 normal port operation; OC1A on PA6, OC1B on PA5")]
    public void NonPwmCompareOutputModes([Values(0, 1)] int channel)
    {
        var t = New();
        W(t, DDRA, (1 << 6) | (1 << 5));
        W16(t, OCR1A, 40);
        W16(t, OCR1B, 20);
        Func<bool> pin = channel == 0 ? () => Oc1a(t) : () => Oc1b(t);
        int shift = channel == 0 ? 6 : 4, flag = channel == 0 ? OCF1A : OCF1B;
        void Match()
        {
            W(t, TIFR1, flag);
            while ((R(t, TIFR1) & flag) == 0) t.RunCycles(1);
        }
        W(t, TCCR1A, 3 << shift);
        W(t, TCCR1B, 0x08 | 1); // mode 4, CTC with OCR1A
        Match();
        Assert.That(pin(), Is.True, "set");
        W(t, TCCR1A, 2 << shift);
        Match();
        Assert.That(pin(), Is.False, "clear");
        W(t, TCCR1A, 1 << shift);
        Match();
        Assert.That(pin(), Is.True, "toggle");
        Match();
        Assert.That(pin(), Is.False, "toggle");
        W(t, PORTA, channel == 0 ? 1 << 6 : 1 << 5);
        W(t, TCCR1A, 0);
        Assert.That(pin(), Is.True, "COM1x = 0: the PORT bit");
        Match();
        Assert.That(pin(), Is.True);
    }

    [Test(Description = "12.7: \"the OC1x pin direction (input or output) is still controlled by the Data Direction " +
                        "Register\"; \"The COM1x1:0 bits have no effect on the Input Capture unit\"")]
    public void Oc1aNeedsItsDdrAndComLeavesTheCapture()
    {
        var t = New();
        W(t, TCCR1A, 0xC0);
        W(t, TCCR1C, FOC1A);
        Assert.That(t.PortA.GetPinState(6), Is.Not.EqualTo(PinState.High).And.Not.EqualTo(PinState.Low));
        W(t, DDRA, 1 << 6);
        Assert.That(t.PortA.GetPinState(6), Is.EqualTo(PinState.High));

        int Capture(int com)
        {
            var u = New();
            W(u, TCCR1A, com);
            W(u, TCCR1B, ICES1 | 1);
            u.RunCycles(40);
            u.PortA.SetPinValue(7, true);
            u.RunCycles(10);
            return R16(u, ICR1);
        }
        Assert.That(Capture(0xF0), Is.EqualTo(Capture(0)).And.Not.Zero);
    }

    [Test(Description = "12.6.3: \"Changing the COM1x1:0 bits will take effect immediately\"; 12.7.1: \"A change of the " +
                        "COM1x1:0 bits state will have effect at the first compare match after the bits are written. For " +
                        "non-PWM modes, the action can be forced to have immediate effect by using the FOC1x strobe bits\"")]
    public void ComChangeActsAtTheNextMatchOrAtOnceWithFoc()
    {
        var t = New();
        W(t, DDRA, 1 << 6);
        W(t, TCCR1A, 0xC0);
        W16(t, OCR1A, 30);
        W(t, TCCR1B, 0x08 | 1);
        while ((R(t, TIFR1) & OCF1A) == 0) t.RunCycles(1);
        Assert.That(Oc1a(t), Is.True);
        W(t, TCCR1A, 0x80);
        Assert.That(Oc1a(t), Is.True, "no change before the match");
        W(t, TIFR1, OCF1A);
        while ((R(t, TIFR1) & OCF1A) == 0) t.RunCycles(1);
        Assert.That(Oc1a(t), Is.False, "the first match after the write");
        W(t, TCCR1A, 0xC0);
        W(t, TCCR1C, FOC1A);
        Assert.That(Oc1a(t), Is.True, "FOC1A: at once");
    }

    [Test(Description = "12.6.1: \"Forcing compare match will not set the OCF1x flag or reload/clear the timer, but the " +
                        "OC1x pin will be updated\"; 12.11.3: \"A FOC1A/FOC1B strobe will not generate any interrupt nor will " +
                        "it clear the timer in Clear Timer on Compare match (CTC) mode using OCR1A as TOP\"; \"only active when " +
                        "the WGM13:0 bits specifies a non-PWM mode\"")]
    public void Foc1xForcesTheOutputsOnly()
    {
        var t = New();
        W(t, DDRA, (1 << 6) | (1 << 5));
        W(t, TCCR1A, 0x50); // toggle both
        W16(t, OCR1A, 1000);
        W16(t, OCR1B, 1000);
        W(t, TCCR1B, 0x08 | 2);
        t.RunCycles(200);
        var n = R16(t, TCNT1);
        W(t, TCCR1C, FOC1A | FOC1B);
        Assert.That((Oc1a(t), Oc1b(t)), Is.EqualTo((true, true)));
        Assert.That(R(t, TIFR1), Is.Zero);
        Assert.That(R16(t, TCNT1), Is.GreaterThanOrEqualTo(n), "not cleared");
        foreach (var mode in new[] { 1, 5, 8, 10, 14, 15 })
        {
            var u = Start(mode, 0xF0, 500, 500, 600, 0);
            bool a = Oc1a(u), b = Oc1b(u);
            W(u, TCCR1C, FOC1A | FOC1B);
            Assert.That((Oc1a(u), Oc1b(u)), Is.EqualTo((a, b)), $"mode {mode}");
        }
    }

    // ── CTC ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Test(Description = "12.8.2: \"In CTC mode the counter is cleared to zero when the counter value (TCNT1) matches either " +
                        "the OCR1A (WGM13:0 = 4) or the ICR1 (WGM13:0 = 12)\"; Figure 12-6: OCF1A or ICF1 at TOP; TOV1 only \"in " +
                        "the same timer clock cycle that the counter counts from MAX to 0x0000\"")]
    public void CtcClearsAtTop([Values(4, 12)] int mode)
    {
        var t = Start(mode, 0, 9, 0, 9);
        var flag = mode == 4 ? OCF1A : ICF1;
        int pn = 0, clears = 0;
        for (var i = 0; i < 60; i++)
        {
            t.RunCycles(1);
            int n = R16(t, TCNT1), f = R(t, TIFR1);
            Assert.That(n, Is.LessThanOrEqualTo(9));
            Assert.That(f & flag, Is.EqualTo(n == 0 && pn == 9 ? flag : 0), $"{pn} -> {n}");
            Assert.That(f & TOV1, Is.Zero);
            if (f != 0) { W(t, TIFR1, f); clears++; }
            pn = n;
        }
        Assert.That(clears, Is.GreaterThan(3));
    }

    [Test(Description = "12.8.2: \"If the new value written to OCR1A or ICR1 is lower than the current value of TCNT1, the " +
                        "counter will miss the compare match. The counter will then have to count to its maximum value " +
                        "(0xFFFF) and wrap around starting at 0x0000 before the compare match can occur\"; TOV1 at that wrap")]
    public void CtcTopWrittenBelowTheCountWrapsAt0xFFFF([Values(4, 12)] int mode)
    {
        var t = Start(mode, 0, 0x8000, 0, 0x8000);
        while (R16(t, TCNT1) < 0x100) t.RunCycles(1);
        if (mode == 4) W16(t, OCR1A, 0x80); else W16(t, ICR1, 0x80);
        t.RunCycles(0x10000 - 0x120);
        var s = Trace(t, 0x140);
        var wrap = s.FindIndex(x => x.n == 0);
        Assert.That(s[wrap - 1].n, Is.EqualTo(0xFFFF));
        Assert.That(s[wrap].f & TOV1, Is.EqualTo(TOV1));
        var clear = s.FindIndex(wrap + 1, x => x.n == 0);
        Assert.That(s[clear - 1].n, Is.EqualTo(0x80));
    }

    [Test(Description = "12.8.2: OC1A \"set to toggle its logical level on each compare match by setting the Compare Output " +
                        "mode bits to toggle mode (COM1A1:0 = 1) ... maximum frequency of fOC1A = fclk_I/O/2 when OCR1A is set " +
                        "to zero\", f = fclk_I/O / (2 N (1 + OCR1A))")]
    public void CtcToggleFrequency()
    {
        var t = Start(4, 0x40, 0, 0);
        Trace(t, 5);
        var e = Edges(Trace(t, 20).Select(x => x.a).ToList());
        Assert.That(e.Zip(e.Skip(1), (a, b) => b - a), Is.All.EqualTo(1), "fclk/2");
        var u = Start(4, 0x40, 3, 0, 0, 2);
        Trace(u, 100);
        e = Edges(Trace(u, 400).Select(x => x.a).ToList());
        Assert.That(e.Zip(e.Skip(1), (a, b) => b - a), Is.All.EqualTo(32), "N = 8, OCR1A = 3: half period 8 * 4");
    }

    // ── Fast PWM ─────────────────────────────────────────────────────────────────────────────────────────────────

    [TestCase(5, 0xFF)]
    [TestCase(6, 0x1FF)]
    [TestCase(7, 0x3FF)]
    [TestCase(14, 40)]
    [TestCase(15, 40)]
    [Description("12.8.3: fast PWM counts to 0x00FF, 0x01FF, 0x03FF (WGM13:0 = 5, 6, 7), ICR1 (14) or OCR1A (15), and \"is " +
                 "then cleared at the following timer clock cycle\"; \"TOV1 is set each time the counter reaches TOP. In " +
                 "addition the OCF1A or ICF1 flag is set at the same timer clock cycle as TOV1\"; f = fclk_I/O / (N (1 + " +
                 "TOP)); COM1B1:0 = 2 clears OC1B on match and sets it at BOTTOM, 3 the opposite (Table 12-3)")]
    public void FastPwmModes(int mode, int top)
    {
        var ocrb = top / 3;
        foreach (var inverted in new[] { false, true })
        {
            var t = Start(mode, inverted ? 0x30 : 0x20, mode == 15 ? top : 0, ocrb, top);
            var topFlag = mode == 14 ? ICF1 : mode == 15 ? OCF1A : 0;
            var s = new List<(int n, bool b)>();
            Trace(t, top + 3); // mode 15: TOP is OCR1A, 0 until the buffered value is loaded
            W(t, TIFR1, 0xFF);
            int pn = R16(t, TCNT1);
            for (var i = 0; i < (top + 1) * 3 + 2; i++)
            {
                t.RunCycles(1);
                int n = R16(t, TCNT1), f = R(t, TIFR1);
                s.Add((n, Oc1b(t)));
                Assert.That(n, Is.LessThanOrEqualTo(top));
                var wrap = n == 0 && pn == top;
                Assert.That(f & (TOV1 | topFlag), Is.EqualTo(wrap ? TOV1 | topFlag : 0), $"{pn} -> {n}");
                W(t, TIFR1, f);
                pn = n;
            }
            var lv = s.Select(x => x.b).ToList();
            var e = Edges(lv);
            var starts = e.Where(i => lv[i] != inverted).ToList();
            Assert.That(starts.Zip(starts.Skip(1), (a, b) => b - a), Is.All.EqualTo(top + 1), "period");
            Assert.That(starts.All(i => s[i].n == 0), "at BOTTOM");
            foreach (var r in starts)
            {
                var end = e.FirstOrDefault(i => i > r);
                if (end != 0) Assert.That(end - r, Is.EqualTo(ocrb + 1));
            }
        }
    }

    [Test(Description = "12.8.3: \"The OCR1A Compare Register will then be updated with the value in the Buffer Register at " +
                        "the next timer clock cycle the TCNT1 matches TOP. The update is done at the same timer clock cycle as " +
                        "the TCNT1 is cleared and the TOV1 flag is set\"; 12.6: \"When the double buffering is enabled, the CPU " +
                        "has access to the OCR1x Buffer Register\"")]
    public void FastPwmBuffersOcr1xUntilTop()
    {
        var t = Start(15, 0x20, 40, 10);
        while (R16(t, TCNT1) != 20) t.RunCycles(1);
        W16(t, OCR1A, 30);
        W16(t, OCR1B, 5);
        Assert.That((R16(t, OCR1A), R16(t, OCR1B)), Is.EqualTo((30, 5)), "the buffers");
        var s = Trace(t, 80);
        var wrap = s.FindIndex(x => x.n == 0);
        Assert.That(s[wrap - 1].n, Is.EqualTo(40), "this period still ends at the old TOP");
        Assert.That(s.Skip(wrap).Max(x => x.n), Is.EqualTo(30));
        var fall = Edges(s.Select(x => x.b).ToList()).First(i => i > wrap);
        Assert.That(fall - wrap, Is.EqualTo(6), "OCR1B = 5 from the wrap on");
    }

    [Test(Description = "12.6.3: \"Do not write the TCNT1 equal to TOP in PWM modes with variable TOP values. The compare " +
                        "match for the TOP will be ignored and the counter will continue to 0xFFFF\"; 12.8.3: if ICR1 \"is " +
                        "changed to a low value ... lower than the current value of TCNT1 ... The counter will then have to " +
                        "count to the MAX value (0xFFFF) and wrap around\"")]
    public void FastPwmMissedTopRunsTo0xFFFF([Values(14, 15)] int mode)
    {
        var t = Start(mode, 0, 400, 0, 400);
        t.RunCycles(50);
        W16(t, TCNT1, 400);
        var s = Trace(t, 0x10000);
        Assert.That(s.Max(x => x.n), Is.EqualTo(0xFFFF));
        if (mode == 14)
        {
            var u = Start(14, 0, 0, 0, 400);
            while (R16(u, TCNT1) < 300) u.RunCycles(1);
            W16(u, ICR1, 100);
            Assert.That(Trace(u, 0x10000).Max(x => x.n), Is.EqualTo(0xFFFF));
        }
    }

    [Test(Description = "12.8.3: \"If the TOP value is lower than any of the Compare Registers, a compare match will never " +
                        "occur between the TCNT1 and the OCR1x\" (fast PWM and phase correct, 12.8.4; phase and frequency " +
                        "correct, 12.8.5)")]
    public void CompareAboveTopNeverMatches([Values(14, 10, 8)] int mode)
    {
        var t = Start(mode, 0, 300, 300, 100);
        Trace(t, 300); // OCR1x take the buffered 300 at the first update
        W(t, TIFR1, 0xFF);
        var s = Trace(t, 2000);
        Assert.That(s.All(x => (x.f & (OCF1A | OCF1B)) == 0));
    }

    [Test(Description = "12.8.3: \"If the OCR1x is set equal to BOTTOM (0x0000) the output will be a narrow spike for each " +
                        "TOP+1 timer clock cycle. Setting the OCR1x equal to TOP will result in a constant high or low output\"; " +
                        "Table 12-3, note 1: \"the compare match is ignored, but the set or clear is done at BOTTOM\"")]
    public void FastPwmExtremeValues()
    {
        var t = Start(14, 0xA0, 0, 0, 50);
        Trace(t, 60);
        var s = Trace(t, 51 * 4);
        Assert.That(s.Count(x => x.a), Is.EqualTo(4));
        Assert.That(s.Count(x => x.b), Is.EqualTo(4));
        foreach (var (com, level) in new[] { (0xA0, true), (0xF0, false) })
        {
            var u = Start(14, com, 50, 50, 50);
            Trace(u, 60);
            Assert.That(Trace(u, 200).Select(x => (x.a, x.b)).Distinct(), Is.EqualTo(new[] { (level, level) }));
        }
    }

    [Test(Description = "Table 12-3: COM1x1:0 = 1, \"WGM13=0: Normal port operation, OC1A/OC1B disconnected. WGM13=1: Toggle " +
                        "OC1A on Compare Match, OC1B reserved\"; 12.8.3: toggle \"maximum frequency of fOC1A = fclk_I/O/2 when " +
                        "OCR1A is set to zero\"")]
    public void FastPwmCom01()
    {
        foreach (var mode in new[] { 14, 15 })
        {
            var t = Start(mode, 0x50, 10, 5, 20);
            W(t, PORTA, 1 << 5);
            Trace(t, 30);
            var s = Trace(t, 200);
            var e = Edges(s.Select(x => x.a).ToList());
            Assert.That(e.Zip(e.Skip(1), (a, b) => b - a), Is.All.EqualTo(mode == 14 ? 21 : 11), $"mode {mode}: OC1A toggles");
            // "OC1B reserved": no compare action, and 12.11.1: "If one or both of the COM1B1:0 bit are written to one, the OC1B
            // output overrides the normal port functionality": the pin shows the OC1B register, zero from the reset
            Assert.That(s.Select(x => x.b).Distinct(), Is.EqualTo(new[] { false }), $"mode {mode}: OC1B's register, not PORTA5");
        }
        foreach (var mode in new[] { 5, 6, 7 })
        {
            var t = Start(mode, 0x50, 10, 10);
            W(t, PORTA, 1 << 6);
            Assert.That(Trace(t, 1100).Select(x => x.a).Distinct(), Is.EqualTo(new[] { true }), $"mode {mode}: PORTA6");
        }
        var z = Start(15, 0x40, 0, 0);
        Trace(z, 5);
        var ze = Edges(Trace(z, 20).Select(x => x.a).ToList());
        Assert.That(ze.Zip(ze.Skip(1), (a, b) => b - a), Is.All.EqualTo(1), "OCR1A = 0: fclk/2");
    }

    // ── Phase correct and phase and frequency correct ────────────────────────────────────────────────────────────

    [TestCase(1, 0xFF)]
    [TestCase(2, 0x1FF)]
    [TestCase(3, 0x3FF)]
    [TestCase(10, 40)]
    [TestCase(11, 40)]
    [TestCase(8, 40)]
    [TestCase(9, 40)]
    [Description("12.8.4, 12.8.5: the counter counts to 0x00FF, 0x01FF, 0x03FF (WGM13:0 = 1, 2, 3), ICR1 (10, 8) or OCR1A " +
                 "(11, 9), \"The TCNT1 value will be equal to TOP for one timer clock cycle\"; TOV1 at BOTTOM; the OCF1A or " +
                 "ICF1 flag at TOP (Figure 12-12: on the clock that leaves TOP; for BOTTOM, renamed); f = fclk_I/O / (2 N " +
                 "TOP); COM1B1:0 = 2 clears OC1B on the up-counting match and sets it on the down-counting one, 3 the " +
                 "opposite (Table 12-4)")]
    public void DualSlopeModes(int mode, int top)
    {
        var ocrb = top / 3;
        foreach (var inverted in new[] { false, true })
        {
            var t = Start(mode, inverted ? 0x30 : 0x20, mode is 9 or 11 ? top : 0, ocrb, top);
            var topFlag = mode is 8 or 10 ? ICF1 : mode is 9 or 11 ? OCF1A : 0;
            Trace(t, 2 * top + 4);
            W(t, TIFR1, 0xFF);
            var s = new List<(int n, bool b)>();
            int pn = R16(t, TCNT1);
            for (var i = 0; i < top * 4 + 2; i++)
            {
                t.RunCycles(1);
                int n = R16(t, TCNT1), f = R(t, TIFR1);
                s.Add((n, Oc1b(t)));
                Assert.That(n, Is.LessThanOrEqualTo(top));
                if (pn == top) Assert.That(n, Is.EqualTo(top - 1), "TOP for one clock");
                var expected = (pn == top ? topFlag : 0) | (pn == 0 && n == 1 ? TOV1 : 0);
                Assert.That(f & (TOV1 | topFlag), Is.EqualTo(expected), $"{pn} -> {n}");
                W(t, TIFR1, f);
                pn = n;
            }
            var lv = s.Select(x => x.b).ToList();
            var e = Edges(lv);
            var aroundBottom = e.Where(i => lv[i] != inverted).ToList();
            Assert.That(aroundBottom.Zip(aroundBottom.Skip(1), (a, b) => b - a), Is.All.EqualTo(2 * top), "period");
            foreach (var r in aroundBottom)
            {
                var end = e.FirstOrDefault(i => i > r);
                if (end != 0) Assert.That(end - r, Is.EqualTo(2 * ocrb));
            }
        }
    }

    [Test(Description = "12.8.4: \"changing the TOP actively while the Timer/Counter is running in the phase correct mode can " +
                        "result in an unsymmetrical output ... Since the OCR1x update occurs at TOP, the PWM period starts and " +
                        "ends at TOP. This implies that the length of the falling slope is determined by the previous TOP " +
                        "value, while the length of the rising slope is determined by the new TOP value\"")]
    public void PhaseCorrectTopChangeIsTakenAtTop()
    {
        var t = Start(11, 0, 10, 0);
        Trace(t, 25);
        int prev = R16(t, TCNT1);
        while (true) { t.RunCycles(1); var n = R16(t, TCNT1); if (n == 3 && prev == 2) break; prev = n; }
        W16(t, OCR1A, 20);
        var s = Trace(t, 60).Select(x => x.n).ToList();
        var turn = s.IndexOf(10);
        Assert.That(s.Skip(turn).Take(11), Is.EqualTo(Enumerable.Range(0, 11).Reverse()), "falling from the old TOP");
        Assert.That(s.Skip(turn + 10).Take(21), Is.EqualTo(Enumerable.Range(0, 21)), "rising to the new TOP");
    }

    [Test(Description = "12.8.5: \"The Timer/Counter Overflow Flag (TOV1) is set at the same timer clock cycle as the OCR1x " +
                        "Registers are updated with the double buffer value (at BOTTOM)\"; \"the output generated is, in " +
                        "contrast to the phase correct mode, symmetrical in all periods. Since the OCR1x Registers are updated " +
                        "at BOTTOM, the length of the rising and the falling slopes will always be equal\"")]
    public void PhaseAndFrequencyCorrectUpdatesAtBottom()
    {
        var t = Start(9, 0x20, 10, 4);
        Trace(t, 25);
        int prev = R16(t, TCNT1);
        while (true) { t.RunCycles(1); var n = R16(t, TCNT1); if (n == 7 && prev == 8) break; prev = n; }
        W16(t, OCR1A, 20);
        W16(t, OCR1B, 8);
        var s = Trace(t, 60);
        var n0 = s.Select(x => x.n).ToList();
        var bottom = n0.IndexOf(0);
        Assert.That(n0.Take(bottom).Max(), Is.LessThan(10), "down from the old TOP");
        Assert.That(n0.Skip(bottom).Take(41), Is.EqualTo(Enumerable.Range(0, 21).Concat(Enumerable.Range(0, 20).Reverse())),
            "the new TOP on both slopes");
        Assert.That(s[bottom + 1].f & TOV1, Is.EqualTo(TOV1), "TOV1 with the update");
        var e = Edges(s.Skip(bottom).Select(x => x.b).ToList());
        Assert.That(e[1] - e[0], Is.EqualTo(2 * (20 - 8)), "OC1B low around TOP, symmetric with the new OCR1B");
    }

    [Test(Description = "12.8.4, 12.8.5: \"If the OCR1x is set equal to BOTTOM the output will be continuously low and if " +
                        "set equal to TOP the output will be continuously high for non-inverted PWM mode. For inverted PWM the " +
                        "output will have the opposite logic values\"")]
    public void DualSlopeExtremeValues([Values(1, 10, 8)] int mode)
    {
        var top = mode == 1 ? 0xFF : 50;
        foreach (var (com, ocr, level) in new[] { (0x20, 0, false), (0x20, top, true), (0x30, 0, true), (0x30, top, false) })
        {
            var t = Start(mode, com, 0, ocr, top);
            Trace(t, 4 * top + 8); // OCR1B takes the buffered value at the first update, OC1B its level a period later
            Assert.That(Trace(t, 4 * top).Select(x => x.b).Distinct(), Is.EqualTo(new[] { level }),
                $"mode {mode}, COM1B {com >> 4}, OCR1B {ocr}");
        }
    }

    [Test(Description = "Table 12-4: COM1x1:0 = 1, \"WGM13=0: Normal port operation, OC1A/OC1B disconnected. WGM13=1: Toggle " +
                        "OC1A on Compare Match, OC1B reserved\" in modes 1-3 (WGM13 = 0) and 9, 11 (WGM13 = 1)")]
    public void DualSlopeCom01()
    {
        foreach (var mode in new[] { 1, 2, 3 })
        {
            var t = Start(mode, 0x50, 10, 10);
            W(t, PORTA, (1 << 6) | (1 << 5));
            Assert.That(Trace(t, 600).Select(x => (x.a, x.b)).Distinct(), Is.EqualTo(new[] { (true, true) }), $"mode {mode}");
        }
        foreach (var mode in new[] { 9, 11 })
        {
            var t = Start(mode, 0x50, 10, 4);
            W(t, PORTA, 1 << 5);
            Trace(t, 25);
            var s = Trace(t, 100);
            var e = Edges(s.Select(x => x.a).ToList());
            Assert.That(e.Zip(e.Skip(1), (a, b) => b - a), Is.All.EqualTo(20), $"mode {mode}: a toggle at each TOP");
            Assert.That(s.Select(x => x.b).Distinct(), Is.EqualTo(new[] { false }), $"mode {mode}: OC1B's register, not PORTA5");
        }
    }

    // ── 16-bit access ────────────────────────────────────────────────────────────────────────────────────────────

    [Test(Description = "12.10.1: \"If writing to more than one 16-bit register where the high byte is the same for all " +
                        "registers written, then the high byte only needs to be written once\"; 12.10: an access to another " +
                        "16-bit register between the two bytes (an interrupt) corrupts the result; \"Reading the OCR1A/B " +
                        "16-bit registers does not involve using the temporary register\"")]
    public void TemporaryHighByte()
    {
        var t = New();
        W(t, TCNT1 + 1, 0x01);
        W(t, TCNT1, 0x02);
        W(t, OCR1A, 0x03);
        W(t, OCR1B, 0x04);
        Assert.That((R16(t, TCNT1), R16(t, OCR1A), R16(t, OCR1B)), Is.EqualTo((0x0102, 0x0103, 0x0104)));
        W(t, TCNT1 + 1, 0x12);
        W(t, OCR1B + 1, 0x34);
        W(t, TCNT1, 0x56);
        Assert.That(R16(t, TCNT1), Is.EqualTo(0x3456));
        W16(t, OCR1A, 0xABCD);
        W16(t, TCNT1, 0x0000);
        R(t, TCNT1); // TEMP = 0
        Assert.That(R(t, OCR1A + 1), Is.EqualTo(0xAB));
    }

    // ── Input capture ────────────────────────────────────────────────────────────────────────────────────────────

    [Test(Description = "12.5: \"The Input Capture Flag (ICF1) is set at the same system clock as the TCNT1 value is copied " +
                        "into ICR1 Register\"; 12.5.3: \"If the processor has not read the captured value in the ICR1 Register " +
                        "before the next event occurs, the ICR1 will be overwritten\"; 12.11.2: ICES1 = 0 \"a falling " +
                        "(negative) edge is used as trigger\"")]
    public void CaptureCopiesAndFlagsTogether()
    {
        var t = New();
        W(t, TCCR1B, ICES1 | 1);
        t.RunCycles(40);
        t.PortA.SetPinValue(7, true);
        int icr0 = R16(t, ICR1);
        for (var i = 0; i < 10; i++)
        {
            t.RunCycles(1);
            var f = R(t, TIFR1) & ICF1;
            var icr = R16(t, ICR1);
            Assert.That(icr != icr0, Is.EqualTo(f != 0), "ICR1 and ICF1 on the same clock");
        }
        var first = R16(t, ICR1);
        t.PortA.SetPinValue(7, false);
        t.RunCycles(30);
        t.PortA.SetPinValue(7, true);
        t.RunCycles(10);
        Assert.That(R16(t, ICR1), Is.GreaterThan(first + 30), "overwritten");
        W(t, TCCR1B, 1);
        W(t, TIFR1, ICF1);
        var before = R16(t, ICR1);
        t.PortA.SetPinValue(7, false);
        t.RunCycles(10);
        Assert.That(R(t, TIFR1) & ICF1, Is.EqualTo(ICF1), "falling edge with ICES1 = 0");
        Assert.That(R16(t, ICR1), Is.GreaterThan(before));
    }

    [Test(Description = "12.5.1: \"An Input Capture can be triggered by software by controlling the port of the ICP1 pin\" " +
                        "(PA7 an output)")]
    public void CaptureFromThePortOfIcp1()
    {
        var t = New();
        W(t, DDRA, 1 << 7);
        W(t, TCCR1B, ICES1 | 1);
        t.RunCycles(20);
        W(t, PORTA, 1 << 7);
        t.RunCycles(10);
        Assert.That(R(t, TIFR1) & ICF1, Is.EqualTo(ICF1));
    }

    [Test(Description = "12.5.2: \"Consecutive samples are monitored in a pipeline four units deep. The signal going to the " +
                        "edge detecter is allowed to change only when all four samples are equal\": with ICNC1 a pulse of three " +
                        "clocks is filtered, one of four passes")]
    public void NoiseCancellerNeedsFourEqualSamples()
    {
        foreach (var (width, captured) in new[] { (3, false), (4, true) })
        {
            var t = New();
            W(t, TCCR1B, ICNC1 | ICES1 | 1);
            t.RunCycles(20);
            t.PortA.SetPinValue(7, true);
            t.RunCycles(width);
            t.PortA.SetPinValue(7, false);
            t.RunCycles(20);
            Assert.That((R(t, TIFR1) & ICF1) != 0, Is.EqualTo(captured), $"{width} clocks");
        }
    }

    [Test(Description = "12.5.1: \"The Analog Comparator is selected as trigger source by setting the Analog Comparator Input " +
                        "Capture (ACIC) bit in the Analog Comparator Control and Status Register (ACSR). Be aware that " +
                        "changing trigger source can trigger a capture\"")]
    public void AnalogComparatorTriggersTheCapture()
    {
        var t = New();
        W(t, TCCR1B, ICES1 | 1);
        t.Comparator.Ain0Volts = 1;
        t.Comparator.Ain1Volts = 2;
        W(t, ACSR, 0x04); // ACIC
        t.RunCycles(30);
        W(t, TIFR1, ICF1);
        t.PortA.SetPinValue(7, true);
        t.RunCycles(10);
        Assert.That(R(t, TIFR1) & ICF1, Is.Zero, "ICP1 ignored");
        t.Comparator.Ain0Volts = 3;
        t.RunCycles(10);
        Assert.That(R(t, TIFR1) & ICF1, Is.EqualTo(ICF1), "ACO rising");

        // ICP1 low, ACO high: selecting the comparator is a rising edge at the edge detector
        var u = New();
        W(u, TCCR1B, ICES1 | 1);
        u.Comparator.Ain0Volts = 3;
        u.Comparator.Ain1Volts = 2;
        u.RunCycles(30);
        W(u, ACSR, 0x04);
        u.RunCycles(10);
        Assert.That(R(u, TIFR1) & ICF1, Is.EqualTo(ICF1), "changing the source captured");
    }

    [Test(Description = "12.5.1: ICP1 \"sampled using the same technique as for the T1 pin\" (13.2: \"2.5 to 3.5 system clock " +
                        "cycles\", three in whole clocks); the noise canceller \"increases the delay by four system clock " +
                        "cycles\"")]
    public void CaptureDelay([Values(false, true)] bool icnc)
    {
        var t = New();
        W(t, TCCR1B, (icnc ? ICNC1 : 0) | ICES1 | 1);
        t.RunCycles(40);
        var n = R16(t, TCNT1);
        t.PortA.SetPinValue(7, true);
        var c = 0;
        while ((R(t, TIFR1) & ICF1) == 0) { t.RunCycles(1); c++; }
        Assert.That(c, Is.EqualTo(icnc ? 7 : 3));
    }

    [Test(Description = "12.8: \"The Compare Output mode bits do not affect the counting sequence, while the Waveform " +
                        "Generation mode bits do\"")]
    public void ComBitsLeaveTheCountingSequence([Values(4, 5, 8, 10, 14, 15)] int mode)
    {
        List<int> Run(int com) => Trace(Start(mode, com, 60, 20, 60), 400).Select(x => x.n).ToList();
        Assert.That(Run(0xF0), Is.EqualTo(Run(0)));
    }

    [Test(Description = "Table 12-5, mode 13: \"(Reserved)\". The emulator counts as in Normal mode, to 0xFFFF with TOV1 " +
                        "at MAX (a choice: the datasheet gives the mode no behaviour)")]
    public void ReservedMode13CountsAsNormal()
    {
        var t = Start(13, 0, 10, 10, 0);
        W16(t, TCNT1, 0xFFF0);
        var s = Trace(t, 40);
        var wrap = s.FindIndex(x => x.n == 0);
        Assert.That(s[wrap - 1].n, Is.EqualTo(0xFFFF));
        Assert.That(s[wrap].f & TOV1, Is.EqualTo(TOV1));
    }
}
