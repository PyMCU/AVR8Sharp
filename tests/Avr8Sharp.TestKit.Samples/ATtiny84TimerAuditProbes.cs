using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Audit probes: the ATtiny84's Timer/Counter0, Timer/Counter1 and prescaler on the preset's own configuration,
/// one sentence of Atmel-8006K each.
/// </summary>
[TestFixture]
public class ATtiny84TimerAuditProbes
{
    const ushort TCCR0A = 0x50, TCCR0B = 0x53, TCNT0 = 0x52, OCR0A = 0x56, OCR0B = 0x5C, TIMSK0 = 0x59, TIFR0 = 0x58;
    const ushort TCCR1A = 0x4F, TCCR1B = 0x4E, TCCR1C = 0x42, TCNT1L = 0x4C, TCNT1H = 0x4D;
    const ushort OCR1AL = 0x4A, OCR1AH = 0x4B, OCR1BL = 0x48, OCR1BH = 0x49, ICR1L = 0x44, ICR1H = 0x45;
    const ushort TIMSK1 = 0x2C, TIFR1 = 0x2B, GTCCR = 0x43, DDRA = 0x3A, PORTA = 0x3B, DDRB = 0x37;

    static ATtinyX4Simulation New() => ATtinyX4Simulation.ATtiny84();
    static byte R(ATtinyX4Simulation t, ushort a) => t.Cpu.ReadData(a);
    static void W(ATtinyX4Simulation t, ushort a, int v) => t.Cpu.WriteData(a, (byte)v);
    static int R16(ATtinyX4Simulation t, ushort low) { var l = R(t, low); return (R(t, (ushort)(low + 1)) << 8) | l; }
    static void W16(ATtinyX4Simulation t, ushort low, int v) { W(t, (ushort)(low + 1), v >> 8); W(t, low, v & 0xFF); }

    [Test(Description = "11.7.1: TOV0 \"set in the same timer clock cycle as the TCNT0 becomes zero\"; 11.5: OCF0x set " +
                        "\"at the next timer clock cycle\" after the match")]
    public void Timer0NormalTovAndOcf()
    {
        var t = New();
        W(t, OCR0A, 0xFE);
        W(t, TCNT0, 0xFB);
        W(t, TCCR0B, 1);
        int prev = -1; bool sawZero = false, sawOcf = false;
        for (var i = 0; i < 20; i++)
        {
            t.RunCycles(1);
            var n = R(t, TCNT0); var f = R(t, TIFR0);
            if (n == 0xFE) Assert.That(f & 2, Is.Zero, "OCF0A not yet at TCNT0 = OCR0A");
            if (n == 0xFF && prev == 0xFE) { Assert.That(f & 2, Is.EqualTo(2), "OCF0A on the clock after"); sawOcf = true; }
            if (n == 0xFF) Assert.That(f & 1, Is.Zero);
            if (n == 0x00 && prev == 0xFF) { Assert.That(f & 1, Is.EqualTo(1), "TOV0 with TCNT0 = 0"); sawZero = true; }
            prev = n;
        }
        Assert.That(sawZero && sawOcf);
    }

    [Test(Description = "11.7.2: CTC clears TCNT0 after the OCR0A match; TOV0 only from MAX to 0x00")]
    public void Timer0Ctc()
    {
        var t = New();
        W(t, TCCR0A, 2);
        W(t, OCR0A, 5);
        W(t, TCCR0B, 1);
        var seen = new List<int>();
        for (var i = 0; i < 300; i++) { t.RunCycles(1); seen.Add(R(t, TCNT0)); }
        Assert.That(seen.Max(), Is.EqualTo(5));
        Assert.That(R(t, TIFR0) & 1, Is.Zero, "no TOV0");
        Assert.That(R(t, TIFR0) & 2, Is.EqualTo(2));
    }

    [Test(Description = "11.7.3 mode 7: TOV0 at TOP, OCR0A double buffered and updated at BOTTOM")]
    public void Timer0FastPwmMode7()
    {
        var t = New();
        W(t, TCCR0A, 3);
        W(t, OCR0A, 9);
        W(t, TCCR0B, 0x08 | 1);
        t.RunCycles(3);
        W(t, OCR0A, 20); // buffered: this period still ends at 9
        var max = 0;
        int prev = R(t, TCNT0);
        for (var i = 0; i < 12; i++)
        {
            t.RunCycles(1);
            var n = R(t, TCNT0);
            if (n == 0 && prev != 0) break;
            max = Math.Max(max, n);
            prev = n;
        }
        Assert.That(max, Is.EqualTo(9));
        Assert.That(R(t, TIFR0) & 1, Is.EqualTo(1), "TOV0 at TOP");
        Assert.That(R(t, OCR0A), Is.EqualTo(20), "CPU sees the buffer");
        for (var i = 0; i < 30; i++) { t.RunCycles(1); max = Math.Max(max, R(t, TCNT0)); }
        Assert.That(max, Is.EqualTo(20));
    }

    [Test(Description = "11.5.1, 11.9.2: FOC0A toggles OC0A in CTC without OCF0A, does not clear the timer, reads 0")]
    public void Timer0Foc()
    {
        var t = New();
        W(t, DDRB, 1 << 2);
        W(t, TCCR0A, 0x40 | 2); // COM0A = 1, CTC
        W(t, OCR0A, 100);
        W(t, TCNT0, 50);
        W(t, TCCR0B, 0x80);
        Assert.That(t.PortB.GetPinState(2), Is.EqualTo(PinState.High));
        Assert.That(R(t, TIFR0), Is.Zero);
        Assert.That(R(t, TCNT0), Is.EqualTo(50));
        Assert.That(R(t, TCCR0B), Is.Zero);
    }

    [Test(Description = "11.5.2: a TCNT0 write blocks the match of the next timer clock \"even when the timer is stopped\"")]
    public void Timer0WriteBlocksWhileStopped()
    {
        var t = New();
        W(t, OCR0A, 7);
        W(t, TCNT0, 7);
        t.RunCycles(10);
        W(t, TCCR0B, 1);
        t.RunCycles(5);
        Assert.That(R(t, TIFR0) & 2, Is.Zero);
    }

    [Test(Description = "12.8.3: \"when using fixed TOP values the unused bits are masked to zero when any of the OCR1x " +
                        "Registers are written\" (mode 5)")]
    public void Timer1FixedTopMasksOcr()
    {
        var t = New();
        W(t, TCCR1A, 1);
        W(t, TCCR1B, 0x08);
        W16(t, OCR1AL, 0x1234);
        Assert.That(R16(t, OCR1AL), Is.EqualTo(0x0034));
    }

    [Test(Description = "12.8.3, 12.11.9: mode 14, ICF1 set with TOV1 as the counter goes from TOP to BOTTOM")]
    public void Timer1FastPwmIcrTop()
    {
        var t = New();
        W(t, TCCR1A, 2);
        W(t, TCCR1B, 0x18);
        W16(t, ICR1L, 9);
        W(t, TCCR1B, 0x18 | 1);
        int prev = -1;
        for (var i = 0; i < 30; i++)
        {
            t.RunCycles(1);
            var n = R16(t, TCNT1L); var f = R(t, TIFR1);
            if (n == 9) Assert.That(f & 0x21, Is.Zero);
            if (n == 0 && prev == 9) { Assert.That(f & 0x21, Is.EqualTo(0x21)); return; }
            prev = n;
        }
        Assert.Fail("no wrap");
    }

    [Test(Description = "12.5: ICP1 (PA7) rising edge copies TCNT1 to ICR1 and sets ICF1; 12.11.2 disabled with ICR1 as TOP")]
    public void Timer1InputCapture()
    {
        var t = New();
        W(t, TCCR1B, 0x40 | 1);
        t.RunCycles(100);
        t.PortA.SetPinValue(7, true);
        t.RunCycles(10);
        Assert.That(R(t, TIFR1) & 0x20, Is.EqualTo(0x20));
        var icr = R16(t, ICR1L);
        Assert.That(icr, Is.InRange(95, 110));

        var u = New();
        W(u, TCCR1B, 0x40 | 0x18);
        W16(u, ICR1L, 1000);
        W(u, TCCR1B, 0x40 | 0x18 | 1);
        u.RunCycles(100);
        u.PortA.SetPinValue(7, true);
        u.RunCycles(10);
        Assert.That(R(u, TIFR1) & 0x20, Is.Zero);
        Assert.That(R16(u, ICR1L), Is.EqualTo(1000));
    }

    [Test(Description = "12.11.2: transitions on T1 (PA4) clock the counter even if the pin is an output")]
    public void Timer1ExternalClockFromOutput()
    {
        var t = New();
        W(t, TCCR1B, 7);
        W(t, DDRA, 1 << 4);
        t.RunCycles(3);
        for (var i = 0; i < 5; i++)
        {
            W(t, PORTA, 1 << 4); t.RunCycles(4);
            W(t, PORTA, 0); t.RunCycles(4);
        }
        Assert.That(R16(t, TCNT1L), Is.EqualTo(5));
    }

    [Test(Description = "13.1, 13.3.1: PSR10 resets the prescaler shared by Timer/Counter0 and 1 and reads 0; with TSM " +
                        "it stays set and the timers are halted until TSM is cleared")]
    public void SharedPrescalerReset()
    {
        var t = New();
        W(t, TCCR0B, 2);
        W(t, TCCR1B, 2);
        t.RunCycles(13);
        W(t, GTCCR, 1);
        Assert.That(R(t, GTCCR), Is.Zero);
        var c0 = R(t, TCNT0); var c1 = R16(t, TCNT1L);
        t.RunCycles(7);
        Assert.That(R(t, TCNT0), Is.EqualTo(c0));
        Assert.That(R16(t, TCNT1L), Is.EqualTo(c1));
        t.RunCycles(1);
        Assert.That(R(t, TCNT0), Is.EqualTo(c0 + 1));
        Assert.That(R16(t, TCNT1L), Is.EqualTo(c1 + 1));

        W(t, GTCCR, 0x81);
        Assert.That(R(t, GTCCR), Is.EqualTo(0x81));
        c0 = R(t, TCNT0);
        t.RunCycles(100);
        Assert.That(R(t, TCNT0), Is.EqualTo(c0));
        W(t, GTCCR, 0);
        Assert.That(R(t, GTCCR), Is.Zero);
        t.RunCycles(100);
        Assert.That(R(t, TCNT0), Is.Not.EqualTo(c0));
    }

    [Test(Description = "12.8.4 mode 11: OCF1A at TOP with OCR1x updated there; TOV1 at BOTTOM")]
    public void Timer1PhaseCorrectOcraTop()
    {
        var t = New();
        W(t, TCCR1A, 3);
        W(t, TCCR1B, 0x10);
        W16(t, OCR1AL, 6);
        W(t, TCCR1B, 0x10 | 1);
        int prev = -1, max = 0; var bottoms = 0;
        for (var i = 0; i < 40; i++)
        {
            t.RunCycles(1);
            var n = R16(t, TCNT1L); var f = R(t, TIFR1);
            max = Math.Max(max, n);
            if (n == 5 && prev == 6) { Assert.That(f & 2, Is.EqualTo(2), "OCF1A at TOP"); Assert.That(f & 1, Is.Zero); }
            if (n == 1 && prev == 0 && bottoms++ > 0) { Assert.That(f & 1, Is.EqualTo(1), "TOV1 at BOTTOM"); }
            // Until the counter first leaves 0 it is held at TOP = 0 (OCR1A still 0 from the reset), which sets TOV1, OCF1A
            // and OCF1B and loads the buffered 6
            if (n != 5 && n != 1 && max > 0) Assert.That(f, Is.Zero, $"no flag elsewhere, TCNT1 = {n}");
            W(t, TIFR1, f);
            prev = n;
        }
        Assert.That(max, Is.EqualTo(6));
    }

    [Test(Description = "12.5.2: the noise canceller adds four system clock cycles")]
    public void Timer1NoiseCanceller()
    {
        int Capture(bool icnc)
        {
            var t = New();
            W(t, TCCR1B, (icnc ? 0x80 : 0) | 0x40 | 1);
            t.RunCycles(50);
            t.PortA.SetPinValue(7, true);
            t.RunCycles(20);
            return R16(t, ICR1L);
        }
        Assert.That(Capture(true) - Capture(false), Is.EqualTo(4));
    }

    [Test(Description = "Interrupt vectors 6/7 (word 5 TIM1_CAPT, 6 TIM1_COMPA): Timer1 COMPA jumps to word 0x0006")]
    public void Timer1CompaVector()
    {
        var t = New();
        t.WithAsm(@"
            rjmp main
            rjmp bad
            rjmp bad
            rjmp bad
            rjmp bad
            rjmp bad
            rjmp compa
            rjmp bad
            rjmp bad
            rjmp bad
            rjmp bad
            rjmp bad
            rjmp bad
            rjmp bad
            rjmp bad
            rjmp bad
            rjmp bad
        main:
            ldi r16, 100
            out 0x2A, r16      ; OCR1AL (TEMP high = 0)
            ldi r16, 2
            out 0x0C, r16      ; TIMSK1 OCIE1A
            ldi r16, 1
            out 0x2E, r16      ; TCCR1B CS10
            sei
        loop: rjmp loop
        bad: ldi r20, 0xEE
            rjmp bad
        compa: ldi r20, 0xAA
            rjmp compa
        ");
        t.RunCycles(300);
        Assert.That(t.Cpu.Mmio.Data[20], Is.EqualTo(0xAA));
    }

    [TestCase(0x00, 0x18, 9, 0, TestName = "IcfAtTop_Mode12Ctc")]
    [TestCase(0x02, 0x10, 9, 8, TestName = "IcfAtTop_Mode10PhaseCorrect")]
    [TestCase(0x00, 0x10, 9, 8, TestName = "IcfAtTop_Mode8Pfc")]
    [Description("12.11.9: with ICR1 as TOP \"the ICF1 flag is set when the counter reaches the TOP value\"")]
    public void IcfAtTop(int tccr1a, int wgmB, int top, int after)
    {
        var t = New();
        W(t, TCCR1A, tccr1a);
        W(t, TCCR1B, wgmB);
        W16(t, ICR1L, top);
        W(t, TCCR1B, wgmB | 1);
        int prev = -1;
        for (var i = 0; i < 40; i++)
        {
            t.RunCycles(1);
            var n = R16(t, TCNT1L); var f = R(t, TIFR1) & 0x20;
            if (prev == top && n == after) { Assert.That(f, Is.EqualTo(0x20)); return; }
            Assert.That(f, Is.Zero, $"TCNT1 = {n}");
            prev = n;
        }
        Assert.Fail();
    }
}
