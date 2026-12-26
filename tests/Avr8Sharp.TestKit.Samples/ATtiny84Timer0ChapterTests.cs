using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Timer/Counter0 of the ATtiny24/44/84 (Atmel-8006K chapter 11) on the preset's own registers, vectors and pins:
/// OC0A on PB2, OC0B on PA7, T0 on PA3, TCCR0A 0x50, TCCR0B 0x53, TCNT0 0x52, OCR0A 0x56, OCR0B 0x5C, TIMSK0 0x59,
/// TIFR0 0x58.
/// </summary>
[TestFixture]
public class ATtiny84Timer0ChapterTests
{
    const ushort TCCR0A = 0x50, TCCR0B = 0x53, TCNT0 = 0x52, OCR0A = 0x56, OCR0B = 0x5C, TIMSK0 = 0x59, TIFR0 = 0x58;
    const ushort GTCCR = 0x43, DDRA = 0x3A, PORTA = 0x3B, DDRB = 0x37, PORTB = 0x38;
    const int TOV0 = 1, OCF0A = 2, OCF0B = 4;
    const int WGM02 = 0x08, FOC0A = 0x80, FOC0B = 0x40;

    static ATtinyX4Simulation New() => ATtinyX4Simulation.ATtiny84();
    static byte R(ATtinyX4Simulation t, ushort a) => t.Cpu.ReadData(a);
    static void W(ATtinyX4Simulation t, ushort a, int v) => t.Cpu.WriteData(a, (byte)v);
    static bool Oc0a(ATtinyX4Simulation t) => t.PortB.GetPinState(2) == PinState.High;
    static bool Oc0b(ATtinyX4Simulation t) => t.PortA.GetPinState(7) == PinState.High;

    // One sample per system clock: (TCNT0, OC0A pin, OC0B pin, TIFR0)
    static List<(int n, bool a, bool b, int f)> Trace(ATtinyX4Simulation t, int clocks)
    {
        var list = new List<(int, bool, bool, int)>(clocks);
        for (var i = 0; i < clocks; i++) { t.RunCycles(1); list.Add((R(t, TCNT0), Oc0a(t), Oc0b(t), R(t, TIFR0))); }
        return list;
    }

    static List<int> Edges(IReadOnlyList<bool> levels)
    {
        var e = new List<int>();
        for (var i = 1; i < levels.Count; i++) if (levels[i] != levels[i - 1]) e.Add(i);
        return e;
    }

    static ATtinyX4Simulation Pwm(int tccr0a, int tccr0b, int ocra, int ocrb = 0)
    {
        var t = New();
        W(t, DDRB, 1 << 2);
        W(t, DDRA, 1 << 7);
        W(t, OCR0A, ocra);
        W(t, OCR0B, ocrb);
        W(t, TCCR0A, tccr0a);
        W(t, TCCR0B, tccr0b);
        return t;
    }

    [Test(Description = "11.9.1-11.9.7, 12.11.1-12.11.9, 13.3.1: every Timer/Counter0, Timer/Counter1 and GTCCR register " +
                        "has \"Initial Value 0\"")]
    public void EveryTimerRegisterStartsAtZero()
    {
        var t = New();
        ushort[] regs = [TCCR0A, TCCR0B, TCNT0, OCR0A, OCR0B, TIMSK0, TIFR0, GTCCR,
            0x4F, 0x4E, 0x42, 0x4C, 0x4D, 0x4A, 0x4B, 0x48, 0x49, 0x44, 0x45, 0x2C, 0x2B];
        Assert.That(regs.Select(a => (int)R(t, a)), Is.All.Zero);
    }

    [Test(Description = "11.4: \"When no clock source is selected (CS02:0 = 0) the timer is stopped. However, the TCNT0 " +
                        "value can be accessed by the CPU, regardless of whether clkT0 is present or not\"; 11.2.1: \"The " +
                        "Timer/Counter is inactive when no clock source is selected\"")]
    public void StoppedTimerKeepsItsCountAndTheCpuReadsAndWritesIt()
    {
        var t = New();
        W(t, TCNT0, 0x40);
        t.RunCycles(500);
        Assert.That(R(t, TCNT0), Is.EqualTo(0x40));
        W(t, TCNT0, 0x41);
        Assert.That(R(t, TCNT0), Is.EqualTo(0x41));
        Assert.That(R(t, TIFR0), Is.Zero);
    }

    [Test(Description = "11.4: \"A CPU write overrides (has priority over) all counter clear or count operations\"; 11.7.1: " +
                        "\"a new counter value can be written anytime\". OUT TCNT0 at clk/1, a NOP, IN: one count after " +
                        "the cycle of the write")]
    public void CpuWriteOfTcnt0WinsOverTheCountOfItsCycle()
    {
        var t = New();
        t.WithAsm(@"
            ldi r16, 1
            out 0x33, r16   ; TCCR0B = CS00
            ldi r16, 0x30
            out 0x32, r16   ; TCNT0 = 0x30
            nop
            in r17, 0x32
        loop: rjmp loop");
        t.RunCycles(6);
        Assert.That(t.Cpu.Mmio.Data[17], Is.EqualTo(0x31));
    }

    [TestCase(1, 1)]
    [TestCase(2, 8)]
    [TestCase(3, 64)]
    [TestCase(4, 256)]
    [TestCase(5, 1024)]
    [Description("Table 11-9: CS02:0 = 1 clkI/O, 2 clkI/O/8, 3 /64, 4 /256, 5 /1024 (13: \"one of four taps from the " +
                 "prescaler\")")]
    public void ClockSelectDividesTheSystemClock(int cs, int n)
    {
        var t = New();
        W(t, TCCR0B, cs);
        t.RunCycles(n * 3);
        var c = R(t, TCNT0);
        t.RunCycles(n * 10);
        Assert.That(R(t, TCNT0), Is.EqualTo(c + 10));
    }

    [TestCase(6, false)]
    [TestCase(7, true)]
    [Description("Table 11-9: CS02:0 = 6 \"External clock source on T0 pin. Clock on falling edge\", 7 \"on rising " +
                 "edge\"; T0 is PA3 (Figure 1-1); 13.2: \"one clkT0 pulse for each positive (CSn2:0 = 7) or negative " +
                 "(CSn2:0 = 6) edge\"; 11.9.2: \"transitions on the T0 pin will clock the counter even if the pin is " +
                 "configured as an output\"")]
    public void T0OnPa3CountsTheSelectedEdge(int cs, bool rising)
    {
        foreach (var output in new[] { false, true })
        {
            var t = New();
            W(t, TCCR0B, cs);
            if (output) W(t, DDRA, 1 << 3);
            void Level(bool high)
            {
                if (output) W(t, PORTA, high ? 1 << 3 : 0);
                else t.PortA.SetPinValue(3, high);
            }
            t.RunCycles(5);
            for (var i = 0; i < 4; i++) { Level(true); t.RunCycles(5); Level(false); t.RunCycles(5); }
            Assert.That(R(t, TCNT0), Is.EqualTo(4), output ? "pin an output" : "pin an input");
            // One more edge of the selected kind, and none of the other
            Level(true); t.RunCycles(5);
            Assert.That(R(t, TCNT0), Is.EqualTo(rising ? 5 : 4));
        }
    }

    [Test(Description = "13.2: \"An external clock source can not be prescaled\": with CS02:0 = 7 each rising edge on T0 " +
                        "is one count")]
    public void ExternalClockIsNotPrescaled()
    {
        var t = New();
        W(t, TCCR0B, 7);
        t.RunCycles(3);
        for (var i = 0; i < 20; i++) { t.PortA.SetPinValue(3, true); t.RunCycles(3); t.PortA.SetPinValue(3, false); t.RunCycles(3); }
        Assert.That(R(t, TCNT0), Is.EqualTo(20));
    }

    [Test(Description = "13.2: \"The synchronization and edge detector logic introduces a delay of 2.5 to 3.5 system clock " +
                        "cycles from an edge has been applied to the Tn pin to the counter is updated\" (whole clocks: three)")]
    public void T0EdgeReachesTheCounterThreeClocksLater()
    {
        var t = New();
        W(t, TCCR0B, 7);
        t.RunCycles(5);
        t.PortA.SetPinValue(3, true);
        var seen = new List<int>();
        for (var i = 0; i < 6; i++) { t.RunCycles(1); seen.Add(R(t, TCNT0)); }
        Assert.That(seen, Is.EqualTo(new[] { 0, 0, 1, 1, 1, 1 }));
    }

    [Test(Description = "13.2: \"Enabling and disabling of the clock input must be done when Tn has been stable for at " +
                        "least one system clock cycle, otherwise it is a risk that a false Timer/Counter clock pulse is " +
                        "generated\": T0 stable high or low, selecting either edge gives no count")]
    public void SelectingTheExternalClockWithT0StableGivesNoCount()
    {
        foreach (var level in new[] { false, true })
        foreach (var cs in new[] { 6, 7 })
        {
            var t = New();
            t.PortA.SetPinValue(3, level);
            t.RunCycles(10);
            W(t, TCCR0B, cs);
            t.RunCycles(10);
            W(t, TCCR0B, 0);
            t.RunCycles(10);
            Assert.That(R(t, TCNT0), Is.Zero, $"T0 {(level ? "high" : "low")}, CS {cs}");
        }
    }

    [Test(Description = "Figure 11-9: with clk/8, TCNT0 goes from MAX to BOTTOM and TOV0 is set on the same system clock; " +
                        "Figure 11-10: OCF0x is set on the system clock where TCNT0 goes from OCR0x to OCR0x + 1")]
    public void PrescaledFlagsComeWithTheCountThatSetsThem()
    {
        var t = New();
        W(t, OCR0A, 0x10);
        W(t, OCR0B, 0x20);
        W(t, TCNT0, 0x0E);
        W(t, TCCR0B, 2);
        var s = Trace(t, 8 * 250);
        for (var i = 1; i < s.Count; i++)
        {
            var (p, c) = (s[i - 1], s[i]);
            if (c.n == 0x11 && p.n == 0x10) Assert.That((p.f & OCF0A, c.f & OCF0A), Is.EqualTo((0, OCF0A)));
            if (c.n == 0x21 && p.n == 0x20) Assert.That((p.f & OCF0B, c.f & OCF0B), Is.EqualTo((0, OCF0B)));
            if (c.n == 0 && p.n == 0xFF) Assert.That((p.f & TOV0, c.f & TOV0), Is.EqualTo((0, TOV0)));
        }
    }

    [Test(Description = "Figure 11-11: in CTC mode with clk/8, OCF0A is set and TCNT0 cleared on the same system clock; " +
                        "11.7.2: TOV0 only \"in the same timer clock cycle that the counter counts from MAX to 0x00\"")]
    public void CtcPrescaledFlagComesWithTheClear()
    {
        var t = New();
        W(t, TCCR0A, 2);
        W(t, OCR0A, 5);
        W(t, TCCR0B, 2);
        var clears = 0;
        int pn = R(t, TCNT0), pf = R(t, TIFR0);
        for (var i = 0; i < 8 * 20; i++)
        {
            t.RunCycles(1);
            int n = R(t, TCNT0), f = R(t, TIFR0);
            Assert.That(f & OCF0A, Is.EqualTo(n == 0 && pn == 5 ? OCF0A : 0), $"OCF0A, TCNT0 {pn} -> {n}");
            Assert.That(f & TOV0, Is.Zero);
            if (f != 0) { W(t, TIFR0, f); clears++; }
            pn = n;
        }
        Assert.That(clears, Is.GreaterThan(1));
    }

    [Test(Description = "11.7.2: \"If the new value written to OCR0A is lower than the current value of TCNT0, the counter " +
                        "will miss the Compare Match. The counter will then have to count to its maximum value (0xFF) and " +
                        "wrap around starting at 0x00 before the Compare Match can occur\"; TOV0 \"is set in the same timer " +
                        "clock cycle that the counter counts from MAX to 0x00\"")]
    public void CtcTopWrittenBelowTheCountWrapsAtMax()
    {
        var t = New();
        W(t, TCCR0A, 2);
        W(t, OCR0A, 200);
        W(t, TCCR0B, 1);
        while (R(t, TCNT0) < 100) t.RunCycles(1);
        W(t, OCR0A, 50);
        var s = Trace(t, 400);
        var wrap = s.FindIndex(x => x.n == 0);
        Assert.That(s[wrap - 1].n, Is.EqualTo(0xFF));
        Assert.That(s[wrap].f & TOV0, Is.EqualTo(TOV0));
        Assert.That(s.Take(wrap).All(x => (x.f & OCF0A) == 0));
        var clear = s.FindIndex(wrap + 1, x => x.n == 0);
        Assert.That(s[clear - 1].n, Is.EqualTo(50));
    }

    [Test(Description = "11.7.1: \"The TOV0 Flag in this case behaves like a ninth bit, except that it is only set, not " +
                        "cleared\"")]
    public void Tov0IsOnlySetByTheTimer()
    {
        var t = New();
        W(t, TCCR0B, 1);
        t.RunCycles(300);
        Assert.That(R(t, TIFR0) & TOV0, Is.EqualTo(TOV0));
        for (var i = 0; i < 600; i++) { t.RunCycles(1); Assert.That(R(t, TIFR0) & TOV0, Is.EqualTo(TOV0)); }
    }

    [Test(Description = "11.5.3: \"If the value written to TCNT0 equals the OCR0x value, the Compare Match will be missed\"; " +
                        "11.9.3: \"Writing to the TCNT0 Register blocks (removes) the Compare Match on the following timer " +
                        "clock\", for both units; a value below OCR0x is matched as the count reaches it")]
    public void RunningTcnt0WrittenToTheCompareValueMissesTheMatch()
    {
        var t = New();
        W(t, OCR0A, 0x80);
        W(t, OCR0B, 0x80);
        W(t, TCCR0B, 1);
        t.RunCycles(20);
        W(t, TCNT0, 0x80);
        t.RunCycles(100);
        Assert.That(R(t, TIFR0) & (OCF0A | OCF0B), Is.Zero);
        W(t, TCNT0, 0x7E);
        t.RunCycles(5);
        Assert.That(R(t, TIFR0) & (OCF0A | OCF0B), Is.EqualTo(OCF0A | OCF0B));
    }

    [Test(Description = "Tables 11-2 and 11-5 (non-PWM): COM0x1:0 = 1 toggle, 2 clear, 3 set OC0x on Compare Match, 0 " +
                        "normal port operation; OC0A on PB2, OC0B on PA7")]
    public void NonPwmCompareOutputModes([Values(0, 1)] int channel)
    {
        var t = New();
        W(t, DDRB, 1 << 2);
        W(t, DDRA, 1 << 7);
        W(t, OCR0A, 40);
        W(t, OCR0B, 20);
        Func<bool> pin = channel == 0 ? () => Oc0a(t) : () => Oc0b(t);
        int shift = channel == 0 ? 6 : 4;
        int flag = channel == 0 ? OCF0A : OCF0B;
        void Match()
        {
            W(t, TIFR0, flag);
            while ((R(t, TIFR0) & flag) == 0) t.RunCycles(1);
        }
        W(t, TCCR0A, (3 << shift) | 2);
        Assert.That(pin(), Is.False, "OC0x starts at 0");
        W(t, TCCR0B, 1);
        Match();
        Assert.That(pin(), Is.True, "set");
        Match();
        Assert.That(pin(), Is.True, "set again");
        W(t, TCCR0A, (2 << shift) | 2);
        Match();
        Assert.That(pin(), Is.False, "clear");
        W(t, TCCR0A, (1 << shift) | 2);
        Match();
        Assert.That(pin(), Is.True, "toggle");
        Match();
        Assert.That(pin(), Is.False, "toggle");
        W(t, channel == 0 ? PORTB : PORTA, channel == 0 ? 1 << 2 : 1 << 7);
        W(t, TCCR0A, 2);
        Assert.That(pin(), Is.True, "COM0x = 0: the PORT bit");
        Match();
        Assert.That(pin(), Is.True, "and no action");
    }

    [Test(Description = "11.6: \"The general I/O port function is overridden by the Output Compare (OC0x) from the Waveform " +
                        "Generator if either of the COM0x1:0 bits are set. However, the OC0x pin direction (input or " +
                        "output) is still controlled by the Data Direction Register (DDR) ... The port override function is " +
                        "independent of the Waveform Generation mode\"")]
    public void ComOverridesThePortButNotTheDirection()
    {
        var t = New();
        W(t, PORTB, 1 << 2);
        W(t, TCCR0A, 0x40); // COM0A = 1, normal mode
        Assert.That(t.PortB.GetPinState(2), Is.Not.EqualTo(PinState.High).And.Not.EqualTo(PinState.Low), "DDR input");
        W(t, DDRB, 1 << 2);
        Assert.That(t.PortB.GetPinState(2), Is.EqualTo(PinState.Low), "OC0A = 0, not PORTB2");
        foreach (var wgm in new[] { 1, 3 })
        {
            W(t, TCCR0A, 0x80 | wgm);
            Assert.That(t.PortB.GetPinState(2), Is.EqualTo(PinState.Low), $"WGM {wgm}: still OC0A");
        }
        W(t, TCCR0A, 0);
        Assert.That(t.PortB.GetPinState(2), Is.EqualTo(PinState.High), "COM0A = 0: PORTB2");
    }

    [Test(Description = "11.5.3: \"the COM0x1:0 bits are not double buffered together with the compare value. Changing the " +
                        "COM0x1:0 bits will take effect immediately\"; 11.6.1: \"A change of the COM0x1:0 bits state will " +
                        "have effect at the first Compare Match after the bits are written. For non-PWM modes, the action " +
                        "can be forced to have immediate effect by using the FOC0x strobe bits\"")]
    public void ComChangeActsAtTheNextMatchOrAtOnceWithFoc()
    {
        var t = New();
        W(t, DDRB, 1 << 2);
        W(t, TCCR0A, 0xC2); // set on match, CTC
        W(t, OCR0A, 30);
        W(t, TCCR0B, 1);
        while ((R(t, TIFR0) & OCF0A) == 0) t.RunCycles(1);
        Assert.That(Oc0a(t), Is.True);
        while (R(t, TCNT0) != 10) t.RunCycles(1);
        W(t, TCCR0A, 0x82); // clear on match
        Assert.That(Oc0a(t), Is.True, "no change before the match");
        W(t, TIFR0, OCF0A);
        while ((R(t, TIFR0) & OCF0A) == 0) t.RunCycles(1);
        Assert.That(Oc0a(t), Is.False, "the first match after the write clears");
        W(t, TCCR0A, 0xC2);
        W(t, TCCR0B, FOC0A | 1);
        Assert.That(Oc0a(t), Is.True, "FOC0A: at once");
    }

    [Test(Description = "11.7: \"The Compare Output mode bits do not affect the counting sequence, while the Waveform " +
                        "Generation mode bits do\"")]
    public void ComBitsLeaveTheCountingSequence([Values(1, 2, 3, 5, 7)] int mode)
    {
        List<int> Run(int com)
        {
            var t = New();
            W(t, OCR0A, 100);
            W(t, OCR0B, 50);
            W(t, TCCR0A, com | (mode & 3));
            W(t, TCCR0B, ((mode & 4) << 1) | 1);
            return Trace(t, 700).Select(x => x.n).ToList();
        }
        Assert.That(Run(0xF0), Is.EqualTo(Run(0)));
    }

    [TestCase(0x83, 1, false)]
    [TestCase(0xC3, 1, true)]
    [TestCase(0x83, 2, false)]
    [Description("11.7.3: fast PWM mode 3, \"f = fclk_I/O / (N * 256)\"; Table 11-3: COM0A1:0 = 2 \"Clear OC0A on Compare " +
                 "Match, Set OC0A at BOTTOM\", 3 \"Set OC0A on Compare Match, Clear OC0A at BOTTOM\"; the same for OC0B " +
                 "(Table 11-6); OC0x is set or cleared \"at the timer clock cycle the counter is cleared (changes from TOP " +
                 "to BOTTOM)\"")]
    public void FastPwmMode3(int tccr0a, int cs, bool inverted)
    {
        var t = Pwm(tccr0a | (tccr0a & 0xC0) >> 2, cs, 0x40, 0x90);
        var n = cs == 1 ? 1 : 8;
        var s = Trace(t, 256 * n * 4);
        foreach (var (levels, ocr) in new[] { (s.Select(x => x.a).ToList(), 0x40), (s.Select(x => x.b).ToList(), 0x90) })
        {
            var e = Edges(levels);
            var rises = e.Where(i => levels[i] != inverted).ToList();
            Assert.That(rises.Zip(rises.Skip(1), (a, b) => b - a), Is.All.EqualTo(256 * n), "period");
            foreach (var r in rises)
            {
                Assert.That(s[r].n, Is.Zero, "at BOTTOM");
                var fall = e.FirstOrDefault(i => i > r);
                if (fall == 0) continue;
                Assert.That(fall - r, Is.EqualTo((ocr + 1) * n), "OCR0x + 1 counts");
            }
        }
    }

    [Test(Description = "11.7.3: \"If the OCR0A is set equal to BOTTOM, the output will be a narrow spike for each MAX+1 " +
                        "timer clock cycle. Setting the OCR0A equal to MAX will result in a constantly high or low output\"; " +
                        "Tables 11-3 and 11-6, note 1: \"when OCR0x equals TOP and COM0x1 is set ... the Compare Match is " +
                        "ignored, but the set or clear is done at BOTTOM\"")]
    public void FastPwmExtremeValues()
    {
        var sp = Pwm(0xA3, 1, 0, 0);
        Trace(sp, 300);
        var spike = Trace(sp, 1024);
        Assert.That(spike.Count(x => x.a), Is.EqualTo(4), "OC0A: one clock in each 256");
        Assert.That(spike.Count(x => x.b), Is.EqualTo(4), "OC0B: one clock in each 256");
        var mx = Pwm(0xA3, 1, 0xFF, 0xFF);
        Trace(mx, 300);
        var max = Trace(mx, 1024);
        Assert.That(max.Select(x => (x.a, x.b)).Distinct(), Is.EqualTo(new[] { (true, true) }), "non-inverting, TOP = MAX");
        var iv = Pwm(0xF3, 1, 0xFF, 0xFF);
        Trace(iv, 300);
        var inv = Trace(iv, 1024);
        Assert.That(inv.Select(x => (x.a, x.b)).Distinct(), Is.EqualTo(new[] { (false, false) }), "inverting");
        var top7 = Pwm(0x23, WGM02 | 1, 50, 50);
        Trace(top7, 60);
        Assert.That(Trace(top7, 500).Select(x => x.b).Distinct(), Is.EqualTo(new[] { true }), "mode 7, OCR0B = TOP");
    }

    [Test(Description = "11.7.3: \"Setting the COM0A1:0 bits to one allowes the OC0A pin to toggle on Compare Matches if the " +
                        "WGM02 bit is set. This option is not available for the OC0B pin\"; \"The waveform generated will have " +
                        "a maximum frequency of fOC0 = fclk_I/O/2 when OCR0A is set to zero ... except the double buffer feature " +
                        "of the Output Compare unit is enabled\"; Table 11-3: COM0A1:0 = 1, WGM02 = 0: OC0A disconnected; " +
                        "Table 11-6: COM0B1:0 = 1 \"Reserved\": no compare action, and OC0B keeps the pin (11.9.1: \"If one or " +
                        "both of the COM0B1:0 bits are set, the OC0B output overrides the normal port functionality\") at the " +
                        "level of its register, zero from the reset")]
    public void FastPwmToggle()
    {
        var t = Pwm(0x50 | 3, WGM02 | 1, 0);
        W(t, PORTA, 1 << 7);
        var s = Trace(t, 20);
        Assert.That(Edges(s.Select(x => x.a).ToList()).Zip(Edges(s.Select(x => x.a).ToList()).Skip(1), (a, b) => b - a),
            Is.All.EqualTo(1), "fclk/2");
        Assert.That(s.Select(x => x.b).Distinct(), Is.EqualTo(new[] { false }), "OC0B: its register, not PORTA7");
        W(t, OCR0A, 3); // buffered: taken at the next BOTTOM
        Trace(t, 10);
        var e = Edges(Trace(t, 100).Select(x => x.a).ToList());
        Assert.That(e.Zip(e.Skip(1), (a, b) => b - a), Is.All.EqualTo(4));

        var m3 = Pwm(0x40 | 3, 1, 0x20);
        W(m3, PORTB, 0);
        Assert.That(Trace(m3, 600).Select(x => x.a).Distinct(), Is.EqualTo(new[] { false }), "mode 3: PORTB2 low");
        W(m3, PORTB, 1 << 2);
        Assert.That(Oc0a(m3), Is.True, "mode 3: PORTB2 high");
    }

    [Test(Description = "11.5: \"The OCR0x Registers are double buffered when using any of the Pulse Width Modulation (PWM) " +
                        "modes ... When the double buffering is enabled, the CPU has access to the OCR0x Buffer Register\"; " +
                        "Table 11-8, mode 3: Update of OCRx at BOTTOM, TOV Flag Set on MAX")]
    public void FastPwmMode3BuffersOcrUntilBottomAndSetsTovAtMax()
    {
        var t = Pwm(0x83, 1, 0x40);
        while (R(t, TCNT0) != 0x80) t.RunCycles(1);
        W(t, OCR0A, 0x10);
        Assert.That(R(t, OCR0A), Is.EqualTo(0x10), "the CPU reads the buffer");
        var s = Trace(t, 300);
        var wrap = s.FindIndex(x => x.n == 0);
        Assert.That(s[wrap - 1].n, Is.EqualTo(0xFF));
        Assert.That((s[wrap - 1].f & TOV0, s[wrap].f & TOV0), Is.EqualTo((0, TOV0)), "TOV0 at MAX to BOTTOM");
        var fall = Edges(s.Select(x => x.a).ToList()).First(i => i > wrap);
        Assert.That(fall - wrap, Is.EqualTo(0x11), "the new OCR0A from BOTTOM on");
    }

    [Test(Description = "11.7.4, Table 11-8 mode 1: phase correct, TOP 0xFF, \"The TCNT0 value will be equal to TOP for one " +
                        "timer clock cycle\", TOV0 \"set each time the counter reaches BOTTOM\", f = fclk_I/O / (N * 510); " +
                        "Tables 11-4 and 11-7: COM0x1:0 = 2 clear on the up-counting match, set on the down-counting one, " +
                        "3 the opposite")]
    public void PhaseCorrectMode1([Values(false, true)] bool inverted)
    {
        var com = inverted ? 0xF0 : 0xA0;
        var t = Pwm(com | 1, 1, 0x40, 0x90);
        var s = new List<(int n, bool a, bool b, int f)>();
        Trace(t, 300); // past the first TOP
        W(t, TIFR0, 0xFF);
        int pn = R(t, TCNT0), tovs = 0;
        for (var i = 0; i < 510 * 3; i++)
        {
            t.RunCycles(1);
            int n = R(t, TCNT0), f = R(t, TIFR0);
            s.Add((n, Oc0a(t), Oc0b(t), f));
            if (pn == 0xFF) Assert.That(n, Is.EqualTo(0xFE), "TOP for one clock");
            // Figure 12-12, renamed for BOTTOM as its text says: the flag comes with the clock that leaves BOTTOM
            Assert.That(f & TOV0, Is.EqualTo(n == 1 && pn == 0 ? TOV0 : 0), $"TOV0 only at BOTTOM, TCNT0 {pn} -> {n}");
            if (f != 0) { W(t, TIFR0, f); tovs += f & TOV0; }
            pn = n;
        }
        Assert.That(tovs, Is.GreaterThanOrEqualTo(2));
        foreach (var (lv, ocr) in new[] { (s.Select(x => x.a).ToList(), 0x40), (s.Select(x => x.b).ToList(), 0x90) })
        {
            var e = Edges(lv);
            var highAroundBottom = e.Where(i => lv[i] != inverted).ToList();
            Assert.That(highAroundBottom.Zip(highAroundBottom.Skip(1), (a, b) => b - a), Is.All.EqualTo(510));
            foreach (var r in highAroundBottom)
            {
                var f = e.FirstOrDefault(i => i > r);
                if (f == 0) continue;
                Assert.That(f - r, Is.EqualTo(2 * ocr), "the level around BOTTOM lasts from the down match to the up match");
            }
        }
    }

    [Test(Description = "Table 11-8 mode 5: phase correct, TOP = OCRA, Update of OCRx at TOP, TOV Flag Set on BOTTOM; " +
                        "Table 11-4: COM0A1:0 = 1 with WGM02 = 1 \"Toggle OC0A on Compare Match\", with WGM02 = 0 (mode 1) " +
                        "OC0A disconnected; Table 11-7: COM0B1:0 = 1 \"Reserved\": OC0B keeps the pin at its register's level")]
    public void PhaseCorrectMode5()
    {
        var t = Pwm(0x50 | 1, WGM02 | 1, 10);
        W(t, PORTA, 1 << 7);
        var s = Trace(t, 100);
        Assert.That(s.Max(x => x.n), Is.EqualTo(10));
        var e = Edges(s.Select(x => x.a).ToList());
        Assert.That(e.Zip(e.Skip(1), (a, b) => b - a), Is.All.EqualTo(20), "a toggle at each TOP");
        Assert.That(e.All(i => s[i].n == 9 && s[i - 1].n == 10));
        Assert.That(s.Select(x => x.b).Distinct(), Is.EqualTo(new[] { false }), "OC0B: its register, not PORTA7");
        // A new TOP written on the way up waits for TOP
        int prev = R(t, TCNT0);
        while (true) { t.RunCycles(1); var n = R(t, TCNT0); if (n == 2 && prev == 1) break; prev = n; }
        W(t, OCR0A, 20);
        Assert.That(R(t, OCR0A), Is.EqualTo(20));
        var u = Trace(t, 60).Select(x => x.n).ToList();
        var turn = Enumerable.Range(1, u.Count - 1).First(i => u[i] < u[i - 1]);
        Assert.That(u.Take(turn).Max(), Is.EqualTo(10), "this period still turns at 10");
        Assert.That(u.Max(), Is.EqualTo(20));

        var m1 = Pwm(0x40 | 1, 1, 10);
        W(m1, PORTB, 1 << 2);
        Assert.That(Trace(m1, 600).Select(x => x.a).Distinct(), Is.EqualTo(new[] { true }), "mode 1: PORTB2");
    }

    [Test(Description = "11.7.4: \"If the OCR0A is set equal to BOTTOM, the output will be continuously low and if set " +
                        "equal to MAX the output will be continuously high for non-inverted PWM mode. For inverted PWM the " +
                        "output will have the opposite logic values\"; Tables 11-4, 11-7, note 1: OCR0x = TOP with COM0x1 " +
                        "set: \"the set or clear is done at TOP\"")]
    public void PhaseCorrectExtremeValues()
    {
        foreach (var (com, ocr, level) in new[] { (0xA0, 0, false), (0xA0, 0xFF, true), (0xF0, 0, true), (0xF0, 0xFF, false) })
        {
            var t = Pwm(com | 1, 1, ocr, ocr);
            Trace(t, 600);
            Assert.That(Trace(t, 1020).Select(x => (x.a, x.b)).Distinct(), Is.EqualTo(new[] { (level, level) }),
                $"COM {com:X2}, OCR {ocr}");
        }
        var m5 = Pwm(0x21, WGM02 | 1, 40, 40);
        Trace(m5, 200);
        Assert.That(Trace(m5, 400).Select(x => x.b).Distinct(), Is.EqualTo(new[] { true }), "mode 5, OCR0B = TOP");
    }

    // Runs until TCNT0 leaves TOP (255 -> 254)
    static void RunToTop(ATtinyX4Simulation t)
    {
        var previous = R(t, TCNT0);
        while (true)
        {
            t.RunCycles(1);
            var n = R(t, TCNT0);
            if (previous == 255 && n == 254) return;
            previous = n;
        }
    }

    [Test(Description = "11.7.4: \"There are two cases that give a transition without Compare Match. OCR0A changes its " +
                        "value from MAX, like in Figure 11-7 ... To ensure symmetry around BOTTOM the OCn value at MAX must " +
                        "correspond to the result of an up-counting Compare Match\"")]
    public void PhaseCorrectOcrLeavingMaxTakesTheUpCountingLevelAtTop([Values(false, true)] bool inverted)
    {
        var t = Pwm((inverted ? 0xC0 : 0x80) | 1, 1, 0xFF);
        RunToTop(t);
        RunToTop(t);
        Assert.That(Oc0a(t), Is.EqualTo(!inverted));
        W(t, OCR0A, 0x40);
        while (R(t, TCNT0) != 255) { t.RunCycles(1); Assert.That(Oc0a(t), Is.EqualTo(!inverted), "up to TOP"); }
        t.RunCycles(1);
        Assert.That(Oc0a(t), Is.EqualTo(inverted), "leaving TOP");
        var e = Edges(Trace(t, 510).Select(x => x.a).ToList());
        Assert.That(e.Count, Is.EqualTo(2));
        Assert.That(e[1] - e[0], Is.EqualTo(128));
    }

    [Test(Description = "11.7.4: the second case of a transition without Compare Match: \"The timer starts counting from a " +
                        "value higher than the one in OCR0A, and for that reason misses the Compare Match and hence the OCn " +
                        "change that would have happened on the way up\"")]
    public void PhaseCorrectMissedUpMatchTakesTheUpCountingLevelAtTop([Values(false, true)] bool inverted)
    {
        var t = Pwm((inverted ? 0xC0 : 0x80) | 1, 1, 0x40);
        RunToTop(t);
        while (R(t, TCNT0) != 0) t.RunCycles(1);
        while (R(t, TCNT0) != 0x10) t.RunCycles(1);
        Assert.That(Oc0a(t), Is.EqualTo(!inverted));
        W(t, TCNT0, 0x80);
        while (R(t, TCNT0) != 255) t.RunCycles(1);
        Assert.That(Oc0a(t), Is.EqualTo(!inverted), "the match on the way up was missed");
        t.RunCycles(1);
        Assert.That(Oc0a(t), Is.EqualTo(inverted), "leaving TOP");
    }

    [Test(Description = "11.9.2: \"The FOC0A bit is only active when the WGM bits specify a non-PWM mode\" (the same for " +
                        "FOC0B)")]
    public void FocIsIgnoredInThePwmModes([Values(1, 3, 5, 7)] int mode)
    {
        var t = New();
        W(t, DDRB, 1 << 2);
        W(t, DDRA, 1 << 7);
        W(t, OCR0A, 200);
        W(t, OCR0B, 200);
        W(t, TCCR0A, 0xF0 | (mode & 3));
        W(t, TCCR0B, (mode & 4) << 1);
        bool a = Oc0a(t), b = Oc0b(t);
        W(t, TCCR0B, FOC0A | FOC0B | ((mode & 4) << 1));
        Assert.That((Oc0a(t), Oc0b(t)), Is.EqualTo((a, b)));
        Assert.That(R(t, TIFR0), Is.Zero);
    }

    [Test(Description = "11.9.2: FOC0B: \"an immediate Compare Match is forced on the Waveform Generation unit. The OC0B " +
                        "output is changed according to its COM0B1:0 bits setting ... A FOC0B strobe will not generate any " +
                        "interrupt\"; \"The FOC0B bit is always read as zero\"")]
    public void Foc0bForcesOc0bOnPa7()
    {
        var t = New();
        W(t, DDRA, 1 << 7);
        W(t, TCCR0A, 0x10); // COM0B = 1, normal
        W(t, TCCR0B, FOC0B);
        Assert.That(Oc0b(t), Is.True);
        W(t, TCCR0B, FOC0B);
        Assert.That(Oc0b(t), Is.False);
        Assert.That(R(t, TCCR0B), Is.Zero);
        Assert.That(R(t, TIFR0), Is.Zero);
    }

    [TestCase(0, Description = "Table 11-8 mode 0: Normal, TOP 0xFF, Update of OCRx Immediate, TOV on MAX")]
    [TestCase(2, Description = "Table 11-8 mode 2: CTC, TOP OCRA, Update of OCRx Immediate, TOV on MAX")]
    public void NonPwmModesTakeOcrAtOnce(int mode)
    {
        var t = New();
        W(t, TCCR0A, mode);
        W(t, OCR0A, 0xF0);
        W(t, TCCR0B, 1);
        while (R(t, TCNT0) != 0x20) t.RunCycles(1);
        W(t, OCR0A, 0x30);
        var s = Trace(t, 20);
        var hit = s.FindIndex(x => (x.f & OCF0A) != 0);
        Assert.That(hit, Is.InRange(0, 18), "the new OCR0A matched at once");
        if (mode == 2) Assert.That(s[hit].n, Is.Zero, "CTC clears at the new TOP");
    }

    [TestCase(4)]
    [TestCase(6)]
    [Description("Table 11-8, modes 4 and 6: \"Reserved\". The emulator counts as in Normal mode, to 0xFF with TOV0 at MAX " +
                 "(a choice: the datasheet gives the modes no behaviour)")]
    public void ReservedModesCountAsNormal(int mode)
    {
        var t = New();
        W(t, OCR0A, 10);
        W(t, TCCR0A, mode & 3);
        W(t, TCCR0B, WGM02 | 1);
        var s = Trace(t, 300);
        Assert.That(s.Max(x => x.n), Is.EqualTo(0xFF));
        var wrap = s.FindIndex(1, x => x.n == 0);
        Assert.That(s[wrap].f & TOV0, Is.EqualTo(TOV0));
    }

    [Test(Description = "11.7.2: \"the OC0A output can be set to toggle its logical level on each Compare Match ... The " +
                        "waveform generated will have a maximum frequency of fOC0 = fclk_I/O/2 when OCR0A is set to zero\", " +
                        "f = fclk_I/O / (2 N (1 + OCR0A))")]
    public void CtcToggleFrequency()
    {
        var t = Pwm(0x42, 1, 0);
        Trace(t, 5);
        var e = Edges(Trace(t, 20).Select(x => x.a).ToList());
        Assert.That(e.Zip(e.Skip(1), (a, b) => b - a), Is.All.EqualTo(1), "fclk/2");
        var u = Pwm(0x42, 2, 3);
        Trace(u, 100);
        e = Edges(Trace(u, 400).Select(x => x.a).ToList());
        Assert.That(e.Zip(e.Skip(1), (a, b) => b - a), Is.All.EqualTo(32), "N = 8, OCR0A = 3: half period 8 * 4");
    }
}
