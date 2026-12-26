using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Timer/Counter0 and its prescaler on the ATtiny13A and ATtiny85 presets, each sentence of the chapter run on the
/// chip's own registers, bits, vectors and pins: ATtiny13A (DS40002307A) chapters 11 and 12, ATtiny25/45/85
/// (2586Q) chapter 11. The two chapters are the same text apart from the register names and addresses; the
/// descriptions give the ATtiny13A's section first, the ATtiny85's second.
/// </summary>
public abstract class ATtinyTimer0OnThePresets
{
    protected const ushort PINB = 0x36, DDRB = 0x37, PORTB = 0x38, SREG = 0x5F;

    protected abstract AvrTestSimulation New();
    protected abstract GpioPort Port(AvrTestSimulation s);
    protected abstract ushort TCCR0A { get; }
    protected abstract ushort OCR0A { get; }
    protected abstract ushort OCR0B { get; }
    protected abstract ushort GTCCR { get; }
    protected abstract int TOV0 { get; }
    protected abstract int OCF0A { get; }
    protected abstract int OCF0B { get; }
    protected abstract int VectorOvf { get; }
    protected abstract int VectorCompA { get; }
    protected abstract int VectorCompB { get; }
    protected const ushort TCCR0B = 0x53, TCNT0 = 0x52, TIMSK = 0x59, TIFR = 0x58;

    protected static byte R(AvrTestSimulation s, ushort a) => s.Cpu.ReadData(a);
    protected static void W(AvrTestSimulation s, ushort a, int v) => s.Cpu.WriteData(a, (byte)v);
    bool Pin(AvrTestSimulation s, int bit) => Port(s).GetPinState((byte)bit) == PinState.High;

    // One sample per cycle: TCNT0, TIFR and the levels of PB0 and PB1
    List<(int n, int f, bool a, bool b)> Trace(AvrTestSimulation s, int cycles)
    {
        var l = new List<(int, int, bool, bool)>();
        for (var i = 0; i < cycles; i++) { s.RunCycles(1); l.Add((R(s, TCNT0), R(s, TIFR), Pin(s, 0), Pin(s, 1))); }
        return l;
    }

    // Lengths of the runs of one level of a pin, the first (partial) run dropped
    static List<int> Runs(IEnumerable<bool> levels, bool level)
    {
        // the last run is unterminated, so never added
        var runs = new List<int>(); var n = 0; bool? prev = null; var first = true;
        foreach (var v in levels)
        {
            if (prev != null && v != prev)
            {
                if (prev == level && !first) runs.Add(n);
                first = false;
                n = 0;
            }
            n++; prev = v;
        }
        return runs;
    }

    [Test(Description = "11.9.1-11.9.7 / 11.9.1-11.9.8: TCCR0A, TCCR0B, TCNT0, OCR0A, OCR0B, TIMSK0/TIMSK, TIFR0/TIFR and GTCCR \"Initial Value 0\"; TCNT0, OCR0A and OCR0B R/W 8-bit registers at the addresses of the register description")]
    public void RegistersStartAtZeroAndReadBack()
    {
        var s = New();
        foreach (var a in new[] { TCCR0A, TCCR0B, TCNT0, OCR0A, OCR0B, TIMSK, TIFR, GTCCR })
            Assert.That(R(s, a), Is.Zero, $"0x{a:X2}");
        W(s, TCNT0, 0xA5); W(s, OCR0A, 0x5A); W(s, OCR0B, 0xC3);
        Assert.That((R(s, TCNT0), R(s, OCR0A), R(s, OCR0B)), Is.EqualTo((0xA5, 0x5A, 0xC3)));
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [Description("11.9.6 / 11.9.7 TIMSK: \"When the TOIE0 [OCIE0A, OCIE0B] bit is written to one, and the I-bit in the Status Register is set, the ... interrupt is enabled\" at the chip's vector (ATtiny13A TIM0_OVF 3, TIM0_COMPA 6, TIM0_COMPB 7; ATtiny85 TIMER0_OVF 5, TIMER0_COMPA 10, TIMER0_COMPB 11); 11.9.7 / 11.9.8 TIFR: the flag \"is cleared by hardware when executing the corresponding interrupt handling vector\"")]
    public void EachSourceTakesItsVectorAndClearsItsFlag(int source)
    {
        var s = New();
        var vectors = new System.Text.StringBuilder("rjmp main\n");
        for (var v = 1; v < 16; v++) vectors.Append($"rjmp h{v}\n");
        for (var v = 1; v < 16; v++) vectors.Append($"h{v}: ldi r20, {v}\n in r21, 0x38\n s{v}: rjmp s{v}\n");
        vectors.Append("main: rjmp main\n");
        s.WithAsm(vectors.ToString());
        var (flag, vector) = source switch { 0 => (TOV0, VectorOvf), 1 => (OCF0A, VectorCompA), _ => (OCF0B, VectorCompB) };
        W(s, OCR0A, 0x40); W(s, OCR0B, 0x40);
        W(s, TIMSK, flag);
        W(s, TCCR0B, 1);
        s.RunCycles(300);
        Assert.That(s.Cpu.Mmio.Data[20], Is.Zero, "no interrupt without the I bit");
        Assert.That(R(s, TIFR) & flag, Is.EqualTo(flag));
        W(s, SREG, 0x80);
        s.RunCycles(20);
        Assert.That(s.Cpu.Mmio.Data[20], Is.EqualTo(vector));
        Assert.That(s.Cpu.Mmio.Data[21] & flag, Is.Zero, "the flag is cleared by the vector");
    }

    [Test(Description = "11.5: \"Alternatively, the flag can be cleared by software by writing a logical one to its I/O bit location\"; 11.9.7 / 11.9.8: \"OCF0A is cleared by writing a logic one to the flag\": writing one to one flag leaves the others")]
    public void WritingOneClearsOnlyThatFlag()
    {
        var s = New();
        W(s, OCR0A, 3); W(s, OCR0B, 5);
        W(s, TCCR0B, 1);
        s.RunCycles(300);
        var all = TOV0 | OCF0A | OCF0B;
        Assert.That(R(s, TIFR) & all, Is.EqualTo(all));
        W(s, TCCR0B, 0);
        W(s, TIFR, OCF0A);
        Assert.That(R(s, TIFR) & all, Is.EqualTo(TOV0 | OCF0B));
        W(s, TIFR, 0);
        Assert.That(R(s, TIFR) & all, Is.EqualTo(TOV0 | OCF0B), "writing zero leaves them");
    }

    [Test(Description = "11.7.1: \"the Timer/Counter Overflow Flag (TOV0) will be set in the same timer clock cycle as the TCNT0 becomes zero\"; 11.5: \"A match will set the Output Compare Flag (OCF0A or OCF0B) at the next timer clock cycle\"; Figures 11-9 and 11-10 (clk/8): TOVn with TCNT0 going MAX to BOTTOM, OCFnx with TCNT0 going OCRnx to OCRnx + 1")]
    public void NormalModeFlagsAtClk8()
    {
        var s = New();
        W(s, OCR0A, 0xFD); W(s, OCR0B, 0x10);
        W(s, TCNT0, 0xFB);
        W(s, TCCR0B, 2);
        var t = Trace(s, 8 * 30);
        for (var i = 1; i < t.Count; i++)
        {
            var (p, c) = (t[i - 1], t[i]);
            if (c.n == p.n) Assert.That(c.f, Is.EqualTo(p.f), "flags move only with the timer clock");
            else
            {
                Assert.That((c.f & TOV0) != 0 && (p.f & TOV0) == 0, Is.EqualTo(c.n == 0), $"TOV0 at {p.n}->{c.n}");
                Assert.That((c.f & OCF0A) != 0 && (p.f & OCF0A) == 0, Is.EqualTo(p.n == 0xFD), $"OCF0A at {p.n}->{c.n}");
                Assert.That((c.f & OCF0B) != 0 && (p.f & OCF0B) == 0, Is.EqualTo(p.n == 0x10), $"OCF0B at {p.n}->{c.n}");
            }
        }
        Assert.That(R(s, TIFR) & (TOV0 | OCF0A | OCF0B), Is.EqualTo(TOV0 | OCF0A | OCF0B));
    }

    [Test(Description = "11.4: \"When no clock source is selected (CS0[2:0] = 0) the timer is stopped. However, the TCNT0 value can be accessed by the CPU, regardless of whether clkT0 is present or not. A CPU write overrides (has priority over) all counter clear or count operations\"")]
    public void StoppedCounterIsAccessibleAndAWriteWins()
    {
        var s = New();
        W(s, TCNT0, 0x33);
        s.RunCycles(100);
        Assert.That(R(s, TCNT0), Is.EqualTo(0x33));
        W(s, TCCR0B, 1);
        s.RunCycles(10);
        W(s, TCNT0, 0x80);
        Assert.That(R(s, TCNT0), Is.EqualTo(0x80));
        s.RunCycles(5);
        Assert.That(R(s, TCNT0), Is.InRange(0x84, 0x86), "counting on from the written value");
    }

    [Test(Description = "11.7.2: \"In CTC mode the counter is cleared to zero when the counter value (TCNT0) matches the OCR0A\"; Figure 11-11: OCF0A set and TCNT0 cleared on the clock from TOP to BOTTOM; \"the TOV0 Flag is set in the same timer clock cycle that the counter counts from MAX to 0x00\" only; Table 11-8 / 11-5 mode 2: update of OCRx Immediate")]
    public void CtcClearsAtOcr0aAndSetsTov0OnlyAtMax()
    {
        var s = New();
        W(s, OCR0A, 6);
        W(s, TCCR0A, 2);
        W(s, TCCR0B, 1);
        var t = Trace(s, 50);
        Assert.That(t.Max(x => x.n), Is.EqualTo(6));
        var clear = t.FindIndex(1, x => x.n == 0);
        Assert.That(t[clear - 1].n, Is.EqualTo(6));
        Assert.That((t[clear - 1].f & OCF0A, t[clear].f & OCF0A), Is.EqualTo((0, OCF0A)), "OCF0A on the clock from TOP to BOTTOM");
        Assert.That(R(s, TIFR) & TOV0, Is.Zero, "no TOV0 at TOP");
        // New OCR0A below TCNT0: written straight to the compare register, the counter runs to 0xFF, wraps, sets TOV0
        W(s, TCCR0B, 0);
        W(s, TIFR, 0xFF);
        W(s, TCNT0, 0x20);
        W(s, OCR0A, 0x10);
        Assert.That(R(s, OCR0A), Is.EqualTo(0x10));
        W(s, TCCR0B, 1);
        t = Trace(s, 0x100);
        Assert.That(t.Max(x => x.n), Is.EqualTo(0xFF));
        Assert.That(t.Any(x => (x.f & TOV0) != 0), "TOV0 at MAX to 0x00");
        Assert.That(t.Last().n, Is.LessThanOrEqualTo(0x10));
    }

    [TestCase(0, 1, 1)]
    [TestCase(4, 1, 5)]
    [TestCase(0, 2, 8)]
    [Description("11.7.2: \"the OC0A output can be set to toggle its logical level on each Compare Match by setting the Compare Output mode bits to toggle mode (COM0A[1:0] = 1)\"; \"maximum frequency of fOC0 = fclk_I/O/2 when OCR0A is set to zero\"; fOCnx = fclk_I/O / (2 N (1 + OCRnx)): half periods of (1 + OCR0A) N cycles on PB0")]
    public void CtcToggleFrequency(int ocr, int cs, int halfPeriod)
    {
        var s = New();
        W(s, DDRB, 1);
        W(s, OCR0A, ocr);
        W(s, TCCR0A, 0x40 | 2);
        W(s, TCCR0B, cs);
        var t = Trace(s, 400);
        var runs = Runs(t.Select(x => x.a), true).Concat(Runs(t.Select(x => x.a), false)).ToList();
        Assert.That(runs, Is.Not.Empty);
        Assert.That(runs, Is.All.EqualTo(halfPeriod));
    }

    [Test(Description = "11.7.3: \"In non-inverting Compare Output mode, the Output Compare (OC0x) is cleared on the Compare Match between TCNT0 and OCR0x, and set at BOTTOM. In inverting Compare Output mode, the output is set on Compare Match and cleared at BOTTOM\"; fOCnxPWM = fclk_I/O / (N 256); \"The Timer/Counter Overflow Flag (TOV0) is set each time the counter reaches TOP\" (mode 3, TOP = MAX); OC0A on PB0, OC0B on PB1")]
    public void FastPwmMode3BothChannels()
    {
        var s = New();
        W(s, DDRB, 3);
        W(s, OCR0A, 63); W(s, OCR0B, 191);
        W(s, TCCR0A, 0x80 | 0x30 | 3); // OC0A non-inverting, OC0B inverting
        W(s, TCCR0B, 1);
        var t = Trace(s, 256 * 4);
        Assert.That(Runs(t.Select(x => x.a), true), Has.Count.GreaterThan(1).And.All.EqualTo(64));
        Assert.That(Runs(t.Select(x => x.a), false), Is.All.EqualTo(192));
        Assert.That(Runs(t.Select(x => x.b), false), Is.All.EqualTo(192));
        Assert.That(Runs(t.Select(x => x.b), true), Is.All.EqualTo(64));
        for (var i = 1; i < t.Count; i++)
        {
            if (t[i].a && !t[i - 1].a) Assert.That(t[i].n, Is.Zero, "OC0A set at BOTTOM");
            if (!t[i].a && t[i - 1].a) Assert.That(t[i].n, Is.EqualTo(64), "OC0A cleared on the clock after the match");
            if (t[i].n == 0 && t[i - 1].n == 0xFF) Assert.That(t[i].f & TOV0, Is.EqualTo(TOV0));
        }
    }

    [Test(Description = "11.5: \"The OCR0x Registers are double buffered when using any of the Pulse Width Modulation (PWM) modes ... When the double buffering is enabled, the CPU has access to the OCR0x Buffer Register\"; 11.7.3 Figure 11-6: \"OCRnx Update and TOVn Interrupt Flag Set\" at the wrap; ATtiny13A Table 11-8 and ATtiny85 Table 11-5, mode 7: TOP = OCRA, TOV on TOP")]
    public void FastPwmMode7BuffersOcr0aUntilTheWrap()
    {
        var s = New();
        W(s, OCR0A, 9);
        W(s, TCCR0A, 3);
        W(s, TCCR0B, 8 | 1);
        s.RunCycles(4);
        W(s, OCR0A, 20);
        Assert.That(R(s, OCR0A), Is.EqualTo(20), "the CPU reads the buffer");
        var t = Trace(s, 60);
        var wrap = t.FindIndex(x => x.n == 0);
        Assert.That(t.Take(wrap).Max(x => x.n), Is.EqualTo(9), "this period still ends at the old TOP");
        Assert.That(t[wrap].f & TOV0, Is.EqualTo(TOV0), "TOV0 at the wrap from TOP");
        Assert.That(t[wrap - 1].f & TOV0, Is.Zero);
        Assert.That(t.Skip(wrap).Max(x => x.n), Is.EqualTo(20), "the new TOP from the wrap on");
    }

    [Test(Description = "11.5 / 11.7.2: in CTC mode \"the double buffering is disabled\" and \"the CPU will access the OCR0x directly\": a new OCR0A above TCNT0 ends the running period")]
    public void CtcOcr0aIsNotBuffered()
    {
        var s = New();
        W(s, OCR0A, 9);
        W(s, TCCR0A, 2);
        W(s, TCCR0B, 1);
        s.RunCycles(3);
        W(s, OCR0A, 20);
        var t = Trace(s, 40);
        Assert.That(t.TakeWhile(x => x.n != 0).Max(x => x.n), Is.EqualTo(20));
    }

    [TestCase(1, 0x40, false)]
    [TestCase(1, 0x10, false)]
    [TestCase(7, 0x40, true)]
    [TestCase(7, 0x10, false)]
    [TestCase(3, 0x40, false)]
    [TestCase(5, 0x40, true)]
    [TestCase(5, 0x10, false)]
    [Description("11.7.3 / 11.7.4: \"Setting the COM0A[1:0] bits to one allows the OC0A pin to toggle on Compare Matches if the WGM02 bit is set. This option is not available for the OC0B pin\"; ATtiny13A Tables 11-3/11-4 COM0A = 01: \"WGM02 = 0: Normal Port Operation, OC0A Disconnected. WGM02 = 1: Toggle OC0A\"; Tables 11-6/11-7 (and the ATtiny85's 11-3/11-4) COM0B = 01, and the ATtiny85's COM0A = 01: \"Reserved\", no compare action, and OC0x keeps the pin (\"If one or both [any] of the COM0x[1:0] bits are set, the OC0x output overrides the normal port functionality\") at its register's level, zero from the reset. Mode 1 and 3: WGM02 = 0; modes 5 and 7: WGM02 = 1")]
    public void Com01InThePwmModes(int mode, int com, bool toggles)
    {
        var s = New();
        W(s, DDRB, 3);
        W(s, PORTB, 3); // the port drives both pins high while disconnected
        W(s, OCR0A, 9); W(s, OCR0B, 4);
        W(s, TCCR0A, com | (mode & 3));
        W(s, TCCR0B, (mode & 4) << 1 | 1);
        var bit = com == 0x40 ? 0 : 1;
        var t = Trace(s, 300);
        var levels = t.Select(x => bit == 0 ? x.a : x.b).ToList();
        if (toggles)
        {
            var period = mode == 7 ? 10 : 18; // fast PWM: TOP + 1; phase correct: 2 TOP
            var runs = Runs(levels, true).Concat(Runs(levels, false)).ToList();
            Assert.That(runs, Has.Count.GreaterThan(4).And.All.EqualTo(period));
        }
        // The ATtiny13A's COM0A = 01 with WGM02 = 0 is "Normal Port Operation, OC0A Disconnected" in words: the port's level
        else if (bit == 0 && s is not ATtiny85Simulation) Assert.That(levels, Is.All.True, "the pin is the port's");
        else Assert.That(levels, Is.All.False, "the pin shows the OC0x register");
    }

    [TestCase(0, 0x80, 1)]
    [TestCase(0xFF, 0x80, 256)]
    [TestCase(0, 0xC0, 255)]
    [TestCase(0xFF, 0xC0, 0)]
    [Description("11.7.3: \"If the OCR0A is set equal to BOTTOM, the output will be a narrow spike for each MAX+1 timer clock cycle. Setting the OCR0A equal to MAX will result in a constantly high or low output (depending on the polarity of the output set by the COM0A[1:0] bits.)\"; Table 11-3 note 1: OCR0A = TOP with COM0A1 set, \"the Compare Match is ignored, but the set or clear is done at TOP\" (mode 3, TOP = MAX). Cycles high of 256")]
    public void FastPwmExtremeValues(int ocr, int com, int high)
    {
        var s = New();
        W(s, DDRB, 1);
        W(s, OCR0A, ocr);
        W(s, TCCR0A, com | 3);
        W(s, TCCR0B, 1);
        s.RunCycles(600);
        var t = Trace(s, 256 * 4);
        Assert.That(t.Count(x => x.a), Is.EqualTo(high * 4));
    }

    [TestCase(0x80, true)]
    [TestCase(0x20, true)]
    [TestCase(0xC0, false)]
    [TestCase(0x30, false)]
    [Description("ATtiny13A Tables 11-3 and 11-6, note 1 (ATtiny85 Table 11-3, note 1): \"A special case occurs when OCR0A [OCR0B] equals TOP and COM0A1 [COM0B1] is set. In this case, the Compare Match is ignored, but the set or clear is done at TOP [BOTTOM]\": in mode 7 OCR0A is TOP, and OCR0B written equal to it; the output stays at its BOTTOM level")]
    public void FastPwmCompareEqualToTopHoldsTheLevel(int com, bool high)
    {
        var s = New();
        W(s, DDRB, 3);
        W(s, OCR0A, 30); W(s, OCR0B, 30);
        W(s, TCCR0A, com | 3);
        W(s, TCCR0B, 8 | 1);
        s.RunCycles(100);
        var bit = (com & 0xC0) != 0 ? 0 : 1;
        var t = Trace(s, 200);
        Assert.That(t.Select(x => bit == 0 ? x.a : x.b), Is.All.EqualTo(high));
    }

    [Test(Description = "11.7.4: \"In non-inverting Compare Output mode, the Output Compare (OC0x) is cleared on the Compare Match between TCNT0 and OCR0x while upcounting, and set on the Compare Match while downcounting\"; \"The TCNT0 value will be equal to TOP for one timer clock cycle\"; \"The Timer/Counter Overflow Flag (TOV0) is set each time the counter reaches BOTTOM\"; fOCnxPCPWM = fclk_I/O / (N 510); inverted on PB1 with COM0B = 3")]
    public void PhaseCorrectMode1()
    {
        var s = New();
        W(s, DDRB, 3);
        W(s, OCR0A, 100); W(s, OCR0B, 100);
        W(s, TCCR0A, 0x80 | 0x30 | 1);
        W(s, TCCR0B, 1);
        s.RunCycles(600);
        var t = Trace(s, 510 * 3);
        Assert.That(Runs(t.Select(x => x.a), true), Has.Count.GreaterThan(1).And.All.EqualTo(200), "high around BOTTOM: 2 x OCR0A");
        Assert.That(Runs(t.Select(x => x.a), false), Is.All.EqualTo(310));
        Assert.That(Runs(t.Select(x => x.b), false), Is.All.EqualTo(200));
        Assert.That(t.Count(x => x.n == 0xFF), Is.EqualTo(3), "TOP for one timer clock a period");
        for (var i = 1; i < t.Count; i++)
        {
            var tovSet = (t[i].f & TOV0) != 0 && (t[i - 1].f & TOV0) == 0;
            if (tovSet) Assert.That(t[i - 1].n, Is.Zero, "TOV0 on the clock that leaves BOTTOM");
            if (tovSet) W(s, TIFR, TOV0);
            if (t[i].a != t[i - 1].a) Assert.That(t[i - 1].n, Is.EqualTo(100), "OC0A moves on the clock after the match");
        }
    }

    [Test(Description = "11.5: the double buffering \"synchronizes the update of the OCR0x Compare Registers to either top or bottom\"; Table 11-8 / 11-5 mode 1: update of OCRx at TOP; Figure 11-7: \"OCRnx Update\" at TOP")]
    public void PhaseCorrectUpdatesOcrAtTop()
    {
        var s = New();
        W(s, DDRB, 1);
        W(s, OCR0A, 100);
        W(s, TCCR0A, 0x80 | 1);
        W(s, TCCR0B, 1);
        s.RunCycles(50); // up-counting, below the match
        W(s, OCR0A, 200);
        var t = Trace(s, 600);
        var flag = t.FindIndex(x => (x.f & OCF0A) != 0);
        Assert.That(t[flag - 1].n, Is.EqualTo(100), "the up-counting match is still the old value");
        var rise = t.FindIndex(x => x.a);
        Assert.That(t[rise - 1].n, Is.EqualTo(200), "after TOP the new value: OC0A set at the down-counting match");
    }

    [TestCase(0, 0x80, false)]
    [TestCase(0xFF, 0x80, true)]
    [TestCase(0, 0xC0, true)]
    [TestCase(0xFF, 0xC0, false)]
    [Description("11.7.4: \"If the OCR0A is set equal to BOTTOM, the output will be continuously low and if set equal to MAX the output will be continuously high for non-inverted PWM mode. For inverted PWM the output will have the opposite logic values\"")]
    public void PhaseCorrectExtremeValues(int ocr, int com, bool high)
    {
        var s = New();
        W(s, DDRB, 1);
        W(s, OCR0A, ocr);
        W(s, TCCR0A, com | 1);
        W(s, TCCR0B, 1);
        s.RunCycles(1100);
        Assert.That(Trace(s, 1100).Select(x => x.a), Is.All.EqualTo(high));
    }

    [TestCase(0x20, true)]
    [TestCase(0x30, false)]
    [Description("ATtiny13A Table 11-7 note 1 (ATtiny85 Table 11-4 note 1): \"A special case occurs when OCR0B equals TOP and COM0B1 is set. In this case, the Compare Match is ignored, but the set or clear is done at TOP\": OCR0B = OCR0A = TOP in mode 5: continuously high non-inverting, low inverting, as OCR0x = MAX in mode 1")]
    public void PhaseCorrectOcr0bAtTop(int com, bool high)
    {
        var s = New();
        W(s, DDRB, 2);
        W(s, OCR0A, 40); W(s, OCR0B, 40);
        W(s, TCCR0A, com | 1);
        W(s, TCCR0B, 8 | 1);
        s.RunCycles(300);
        Assert.That(Trace(s, 300).Select(x => x.b), Is.All.EqualTo(high));
    }

    [Test(Description = "11.7.4: \"There are two cases that give a transition without Compare Match. OCR0A changes its value from MAX ... The timer starts counting from a value higher than the one in OCR0A, and for that reason misses the Compare Match\": the output takes the up-counting level at TOP")]
    public void PhaseCorrectTransitionsWithoutMatch()
    {
        var s = New();
        W(s, DDRB, 1);
        W(s, OCR0A, 50);
        W(s, TCCR0A, 0x80 | 1);
        W(s, TCNT0, 100); // above OCR0A, counting up
        W(s, TCCR0B, 1);
        var t = Trace(s, 200);
        var top = t.FindIndex(x => x.n == 0xFF);
        Assert.That(t[top + 1].a, Is.False, "low from TOP: the missed up-counting match");
        // From MAX: high all along, then OCR0A changed; the output goes low at the next TOP
        s = New();
        W(s, DDRB, 1);
        W(s, OCR0A, 0xFF);
        W(s, TCCR0A, 0x80 | 1);
        W(s, TCCR0B, 1);
        s.RunCycles(700);
        W(s, OCR0A, 0x20);
        t = Trace(s, 600);
        var firstLow = t.FindIndex(x => !x.a);
        var topAt = t.FindIndex(x => x.n == 0xFF);
        Assert.That(firstLow, Is.EqualTo(topAt + 1), "the transition is at TOP, before any down-counting match");
    }

    [TestCase(0x40, true)]
    [TestCase(0xC0, true)]
    [TestCase(0x80, false)]
    [Description("11.5.1: \"Forcing Compare Match will not set the OCF0x Flag or reload/clear the timer, but the OC0x pin will be updated as if a real Compare Match had occurred\"; 11.9.2 / 11.9.3: \"A FOC0A strobe will not generate any interrupt, nor will it clear the timer in CTC mode using OCR0A as TOP. The FOC0A bit is always read as zero\"")]
    public void Foc0aInCtc(int com, bool high)
    {
        var s = New();
        W(s, DDRB, 1);
        W(s, OCR0A, 100);
        W(s, TCCR0A, com | 2);
        W(s, TCNT0, 50);
        W(s, TCCR0B, 0x80);
        Assert.That(Pin(s, 0), Is.EqualTo(high));
        Assert.That((R(s, TIFR), R(s, TCNT0), R(s, TCCR0B)), Is.EqualTo((0, 50, 0)));
    }

    [Test(Description = "11.9.2 / 11.9.3: \"A FOC0B strobe will not generate any interrupt ... The FOC0B bit is always read as zero\"; 11.5.1: OC0B updated as by a match (COM0B = 3 sets it)")]
    public void Foc0bInNormalMode()
    {
        var s = New();
        W(s, DDRB, 2);
        W(s, TCCR0A, 0x30);
        W(s, TCCR0B, 0x40);
        Assert.That(Pin(s, 1), Is.True);
        Assert.That((R(s, TIFR), R(s, TCCR0B)), Is.EqualTo((0, 0)));
    }

    [Test(Description = "11.9.2 / 11.9.3 FOC0B: \"A FOC0B strobe will not generate any interrupt, nor will it clear the timer in CTC mode\": in CTC (TOP = OCR0A) OC0B toggles, TCNT0 and TIFR stay")]
    public void Foc0bInCtc()
    {
        var s = New();
        W(s, DDRB, 2);
        W(s, OCR0A, 100); W(s, OCR0B, 50);
        W(s, TCCR0A, 0x10 | 2);
        W(s, TCNT0, 50);
        W(s, TCCR0B, 0x40);
        Assert.That(Pin(s, 1), Is.True);
        Assert.That((R(s, TIFR), R(s, TCNT0)), Is.EqualTo((0, 50)));
    }

    [TestCase(1)]
    [TestCase(3)]
    [Description("11.9.2 / 11.9.3: \"The FOC0A bit is only active when the WGM bits specify a non-PWM mode\": in fast and phase correct PWM the strobe leaves OC0A")]
    public void FocIgnoredInPwm(int wgm)
    {
        var s = New();
        W(s, DDRB, 1);
        W(s, OCR0A, 0x80);
        W(s, TCCR0A, 0x80 | wgm);
        W(s, TCCR0B, 0x80);
        Assert.That(Pin(s, 0), Is.False);
    }

    [Test(Description = "11.5.2: \"All CPU write operations to the TCNT0 Register will block any Compare Match that occur in the next timer clock cycle, even when the timer is stopped\"; 11.5.3: \"If the value written to TCNT0 equals the OCR0x value, the Compare Match will be missed\"; 11.9.3 / 11.9.4: \"Writing to the TCNT0 Register blocks (removes) the Compare Match on the following timer clock\"")]
    public void TcntWriteBlocksTheNextMatch()
    {
        var s = New();
        W(s, OCR0A, 7); W(s, OCR0B, 7);
        W(s, TCNT0, 7);
        s.RunCycles(10);
        W(s, TCCR0B, 2);
        s.RunCycles(8 * 20);
        Assert.That(R(s, TIFR) & (OCF0A | OCF0B), Is.Zero, "stopped, then started: no match at the written value");
        // Running at clk/8: written to OCR0B, the match is missed
        W(s, TCNT0, 0x20);
        W(s, OCR0B, 0x20);
        s.RunCycles(8 * 10);
        Assert.That(R(s, TIFR) & OCF0B, Is.Zero);
    }

    [Test(Description = "11.6: \"If a system reset occur, the OC0x Register is reset to 0\"; 11.5.3: \"The setup of the OC0x should be performed before setting the Data Direction Register ... The OC0x Registers keep their values even when changing between Waveform Generation modes\"; 11.6: \"the OC0x pin direction (input or output) is still controlled by the Data Direction Register\" and \"The design of the Output Compare pin logic allows initialization of the OC0x state before the output is enabled\"")]
    public void Oc0xRegisterIsSetUpBeforeTheDirection()
    {
        var s = New();
        W(s, TCCR0A, 0xF0);           // COM0A = COM0B = 3, Normal mode
        W(s, TCCR0B, 0xC0);           // FOC0A, FOC0B: set both registers with the pins inputs
        Assert.That(Port(s).GetPinState(0), Is.EqualTo(PinState.Input));
        W(s, TCCR0A, 0x80 | 0x20 | 2); // CTC, clear on match: the registers keep their value
        W(s, DDRB, 3);
        Assert.That((Pin(s, 0), Pin(s, 1)), Is.EqualTo((true, true)));
        s.Reset();
        W(s, DDRB, 3);
        W(s, TCCR0A, 0x40 | 0x10);
        Assert.That((Pin(s, 0), Pin(s, 1)), Is.EqualTo((false, false)), "reset: both registers 0");
    }

    [Test(Description = "11.6.1: \"For all modes, setting the COM0x[1:0] = 0 tells the Waveform Generator that no action on the OC0x Register is to be performed on the next Compare Match\"; 11.5.3: \"Changing the COM0x[1:0] bits will take effect immediately\"; 11.6: the override of the port \"if either of the COM0x[1:0] bits are set\"")]
    public void Com0LeavesTheRegisterAndAChangeActsAtOnce()
    {
        var s = New();
        W(s, DDRB, 1);
        W(s, OCR0A, 10);
        W(s, TCCR0A, 2);              // CTC, OC0A disconnected
        W(s, TCCR0B, 1);
        s.RunCycles(100);             // nine matches with COM0A = 0
        Assert.That(Pin(s, 0), Is.False, "the PORT bit");
        W(s, TCCR0B, 0);
        W(s, TCCR0A, 0x40 | 2);       // connected at once: the register, still 0
        Assert.That(Pin(s, 0), Is.False);
        W(s, PORTB, 1);
        Assert.That(Pin(s, 0), Is.False, "the pin shows OC0A, not PORTB0");
        W(s, TCCR0A, 2);
        Assert.That(Pin(s, 0), Is.True, "disconnected at once");
    }

    [Test(Description = "11.6.1: \"A change of the COM0x[1:0] bits state will have effect at the first Compare Match after the bits are written\"; 11.7: \"The Compare Output mode bits do not affect the counting sequence\"")]
    public void ComChangeActsAtTheNextMatch()
    {
        var s = New();
        W(s, DDRB, 1);
        W(s, OCR0A, 10);
        W(s, TCCR0A, 0x40 | 2);       // toggle
        W(s, TCCR0B, 1);
        var t1 = Trace(s, 30);
        var levelBefore = Pin(s, 0);
        W(s, TCCR0A, (levelBefore ? 0x80 : 0xC0) | 2); // the opposite level at the next match
        Assert.That(Pin(s, 0), Is.EqualTo(levelBefore), "nothing until the match");
        var t2 = Trace(s, 15);
        Assert.That(Pin(s, 0), Is.EqualTo(!levelBefore));
        Assert.That(t1.Concat(t2).Max(x => x.n), Is.EqualTo(10));
    }

    [TestCase(1, 1)]
    [TestCase(2, 8)]
    [TestCase(3, 64)]
    [TestCase(4, 256)]
    [TestCase(5, 1024)]
    [Description("ATtiny13A 11.9.2 Table 11-9 / ATtiny85 11.9.3 Table 11-6: CS0 = 1 clkI/O, 2 clkI/O/8, 3 /64, 4 /256, 5 /1024; 12.2 / 11.3.2: \"The number of system clock cycles from when the timer is enabled to the first count occurs can be from 1 to N+1\"; \"It is possible to use the Prescaler Reset for synchronizing the Timer/Counter to program execution\": after PSR the counts come N cycles apart from it")]
    public void ClockSelectAndPrescalerReset(int cs, int n)
    {
        var s = New();
        s.RunCycles(37);              // the prescaler runs free from reset
        W(s, TCCR0B, cs);
        var first = 0;
        while (R(s, TCNT0) == 0) { s.RunCycles(1); first++; }
        Assert.That(first, Is.InRange(1, n + 1));
        W(s, TCCR0B, 0);
        W(s, TCNT0, 0);
        W(s, GTCCR, 1);               // PSR10 / PSR0
        Assert.That(R(s, GTCCR) & 1, Is.Zero, "cleared at once without TSM");
        W(s, TCCR0B, cs);
        s.RunCycles(n * 3);
        Assert.That(R(s, TCNT0), Is.EqualTo(3).Or.EqualTo(2));
        var at = R(s, TCNT0);
        s.RunCycles(n);
        Assert.That(R(s, TCNT0), Is.EqualTo(at + 1));
    }

    [Test(Description = "12.2 / 11.3.2: \"The prescaler is free running, i.e., operates independently of the Clock Select logic\": stopping and restarting the timer leaves the phase of its counts")]
    public void PrescalerRunsFreeOfTheClockSelect()
    {
        var s = New();
        W(s, TCCR0B, 3);
        while (R(s, TCNT0) == 0) s.RunCycles(1);
        var phase = s.Cpu.Cycles % 64;
        W(s, TCCR0B, 0);
        s.RunCycles(13);
        W(s, TCCR0B, 3);
        while (R(s, TCNT0) == 1) s.RunCycles(1);
        Assert.That(s.Cpu.Cycles % 64, Is.EqualTo(phase));
    }

    [TestCase(7, true)]
    [TestCase(6, false)]
    [Description("11.9.2 Table 11-9 / 11.9.3 Table 11-6: CS0 = 6 \"External clock source on T0 pin. Clock on falling edge\", 7 \"Clock on rising edge\" (T0 is PB2); \"transitions on the T0 pin will clock the counter even if the pin is configured as an output\"; 12.3 / 11.3.3: one clkT0 pulse per edge, \"An external clock source can not be prescaled\"; the edge reaches the counter three cycles later (the documented rounding of \"2.5 to 3.5 system clock cycles\")")]
    public void T0OnPb2CountsTheSelectedEdge(int cs, bool rising)
    {
        var s = New();
        W(s, DDRB, 4);                // T0 an output: the CPU clocks it
        W(s, PORTB, rising ? 0 : 4);
        W(s, TCCR0B, cs);
        s.RunCycles(5);
        for (var i = 0; i < 5; i++)
        {
            W(s, PORTB, rising ? 4 : 0);
            s.RunCycles(2);
            Assert.That(R(s, TCNT0), Is.EqualTo(i), "not yet two cycles after the edge");
            s.RunCycles(1);
            Assert.That(R(s, TCNT0), Is.EqualTo(i + 1), "three cycles after the edge");
            W(s, PORTB, rising ? 0 : 4);
            s.RunCycles(10);
            Assert.That(R(s, TCNT0), Is.EqualTo(i + 1), "the other edge does not count");
        }
    }

    [TestCase(1)]
    [TestCase(3)]
    [Description("12.4.1 / 11.9.1 GTCCR: \"Writing the TSM bit to one activates the Timer/Counter Synchronization mode. In this mode, the value that is written to the PSR10 [PSR0] bit is kept, hence keeping the Prescaler Reset signal asserted. This ensures that the Timer/Counter is halted ... When the TSM bit is written to zero, the PSR10 [PSR0] bit is cleared by hardware, and the Timer/Counter start counting\"")]
    public void TsmHoldsTheTimer(int cs)
    {
        var s = New();
        W(s, GTCCR, 0x81);
        Assert.That(R(s, GTCCR) & 0x81, Is.EqualTo(0x81), "PSR kept");
        W(s, TCCR0B, cs);
        s.RunCycles(500);
        Assert.That(R(s, TCNT0), Is.Zero, "halted");
        W(s, GTCCR, 0);
        Assert.That(R(s, GTCCR) & 0x81, Is.Zero);
        s.RunCycles(cs == 1 ? 10 : 64 * 10);
        Assert.That(R(s, TCNT0), Is.InRange(9, 10), "counting from the release, the prescaler reset with it");
    }

    [Test(Description = "12.4.1 / 11.9.1 TSM \"ensures that the Timer/Counter is halted\" by keeping the prescaler reset asserted. Figure 12-2 / 11-3 routes T0 around the prescaler, but the register's own description wins: T0 edges do not count while TSM holds the reset")]
    public void TsmHaltsTheExternalClock()
    {
        var s = New();
        W(s, DDRB, 4);
        W(s, GTCCR, 0x81);
        W(s, TCCR0B, 7);
        for (var i = 0; i < 3; i++) { W(s, PORTB, 4); s.RunCycles(5); W(s, PORTB, 0); s.RunCycles(5); }
        Assert.That(R(s, TCNT0), Is.Zero, "halted");
    }

    [TestCase(4)]
    [TestCase(6)]
    [Description("Choice: ATtiny13A Table 11-8 and ATtiny85 Table 11-5 modes 4 and 6 \"Reserved\" (TOP, update and TOV \"-\"): the emulator runs them as Normal mode, to 0xFF with TOV0 and no compare outputs on the pins")]
    public void ReservedModesRunAsNormal(int mode)
    {
        var s = New();
        W(s, OCR0A, 10);
        W(s, TCCR0A, mode & 3);
        W(s, TCCR0B, 8 | 1);
        var t = Trace(s, 300);
        Assert.That(t.Max(x => x.n), Is.EqualTo(0xFF));
        Assert.That(R(s, TIFR) & (TOV0 | OCF0A), Is.EqualTo(TOV0 | OCF0A));
    }
}

[TestFixture]
public class ATtiny13Timer0OnThePresetTests : ATtinyTimer0OnThePresets
{
    protected override AvrTestSimulation New() => new ATtiny13Simulation();
    protected override GpioPort Port(AvrTestSimulation s) => ((ATtiny13Simulation)s).PortB;
    protected override ushort TCCR0A => 0x4F;
    protected override ushort OCR0A => 0x56;
    protected override ushort OCR0B => 0x49;
    protected override ushort GTCCR => 0x48;
    protected override int TOV0 => 1 << 1;
    protected override int OCF0A => 1 << 2;
    protected override int OCF0B => 1 << 3;
    protected override int VectorOvf => 3;
    protected override int VectorCompA => 6;
    protected override int VectorCompB => 7;

    [Test(Description = "12.4.1 GTCCR at 0x28: TSM bit 7 R/W, bits 6:1 \"R\" reading 0, PSR10 bit 0 R/W")]
    public void GtccrHasTsmAndPsr10Only()
    {
        var s = New();
        W(s, GTCCR, 0xFF);
        Assert.That(R(s, GTCCR), Is.EqualTo(0x81));
    }

    [Test(Description = "11.9.6 TIMSK0, 11.9.7 TIFR0: \"Bits 7:4, 0 - Res: Reserved Bits ... will always read as zero\"; 11.9.1 TCCR0A bits 3:2, 11.9.2 TCCR0B bits 5:4 read zero")]
    public void ReservedBitsReadZero()
    {
        var s = New();
        W(s, TIMSK, 0xFF); W(s, TCCR0A, 0xFF); W(s, TCCR0B, 0x3F & ~7);
        Assert.That((R(s, TIMSK), R(s, TCCR0A), R(s, TCCR0B)), Is.EqualTo((0x0E, 0xF3, 0x08)));
    }
}

[TestFixture]
public class ATtiny85Timer0OnThePresetTests : ATtinyTimer0OnThePresets
{
    const ushort TCCR1 = 0x50, TCNT1 = 0x4F;
    protected override AvrTestSimulation New() => new ATtiny85Simulation();
    protected override GpioPort Port(AvrTestSimulation s) => ((ATtiny85Simulation)s).PortB;
    protected override ushort TCCR0A => 0x4A;
    protected override ushort OCR0A => 0x49;
    protected override ushort OCR0B => 0x48;
    protected override ushort GTCCR => 0x4C;
    protected override int TOV0 => 1 << 1;
    protected override int OCF0A => 1 << 4;
    protected override int OCF0B => 1 << 3;
    protected override int VectorOvf => 5;
    protected override int VectorCompA => 10;
    protected override int VectorCompB => 11;

    [Test(Description = "11.9.7 TIMSK, 11.9.8 TIFR: \"Bits 7, 0 - Res: Reserved Bits ... will always read as zero\"; OCIE0A bit 4, OCIE0B bit 3, TOIE0 bit 1 beside Timer/Counter1's bits 6, 5, 2")]
    public void TimskLayout()
    {
        var s = New();
        W(s, TIMSK, 0xFF);
        Assert.That(R(s, TIMSK), Is.EqualTo(0x7E));
    }

    [Test(Description = "11.2.1: \"Interrupt request ... signals are all visible in the Timer Interrupt Flag Register (TIFR)\", shared with Timer/Counter1: writing one to OCF0A clears it alone, OCF1A, OCF1B and TOV1 stay")]
    public void SharedTifrClearsOnlyTheWrittenFlag()
    {
        var s = New();
        W(s, OCR0A, 3); W(s, OCR0B, 5);
        W(s, 0x4E, 3); W(s, 0x4B, 5);  // OCR1A, OCR1B
        W(s, TCCR0B, 1);
        W(s, TCCR1, 1);
        s.RunCycles(600);
        W(s, TCCR0B, 0); W(s, TCCR1, 0);
        s.RunCycles(4);
        Assert.That(R(s, TIFR), Is.EqualTo(0x7E));
        W(s, TIFR, OCF0A);
        s.RunCycles(4);
        Assert.That(R(s, TIFR), Is.EqualTo(0x7E & ~OCF0A));
    }

    [Test(Description = "11.3: Timer/Counter0's own prescaler, reset by PSR0 (11.9.1: \"When this bit is one, the Timer/Counter0 prescaler will be Reset\"); 12.1: Timer/Counter1 has its own prescaler, reset by PSR1. Each reset leaves the other timer's counts where they were")]
    public void Psr0AndPsr1ResetOnlyTheirOwnPrescaler()
    {
        int[] Run(int gtccr)
        {
            var s = New();
            W(s, TCCR0B, 5);              // clk/1024
            W(s, TCCR1, 11);              // CK/1024
            s.RunCycles(700);
            if (gtccr != 0) W(s, GTCCR, gtccr);
            s.RunCycles(3000);
            return [R(s, TCNT0), R(s, TCNT1)];
        }
        var none = Run(0);
        var psr0 = Run(1);
        var psr1 = Run(2);
        Assert.That(psr0[1], Is.EqualTo(none[1]), "PSR0 leaves Timer/Counter1");
        Assert.That(psr1[0], Is.EqualTo(none[0]), "PSR1 leaves Timer/Counter0");
        Assert.That(psr0[0], Is.Not.EqualTo(none[0]), "PSR0 moved Timer/Counter0's counts");
    }
}
