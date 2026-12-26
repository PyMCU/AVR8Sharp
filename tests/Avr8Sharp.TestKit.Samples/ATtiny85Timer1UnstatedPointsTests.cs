using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Timer/Counter1 of the ATtiny85 where its chapters (ATtiny25/45/85 datasheet 2586Q, 12 to 14) say nothing or
/// contradict themselves: what the emulator does, pinned so a change is deliberate. Each description says which
/// sentence leaves the point open.
/// </summary>
[TestFixture]
public class ATtiny85Timer1UnstatedPointsTests
{
    const ushort TCCR1 = 0x50, GTCCR = 0x4C, TCNT1 = 0x4F, OCR1A = 0x4E, OCR1C = 0x4D, TIFR = 0x58, PLLCSR = 0x47;
    const ushort DTPS1 = 0x43, DT1A = 0x45, DDRB = 0x37;
    const int CTC1 = 0x80, PWM1A = 0x40, COM1A1 = 0x20, COM1A0 = 0x10, PWM1B = 0x40, TOV1 = 0x04;
    const int PCKE = 0x04, PLLE = 0x02;

    static byte R(ATtiny85Simulation t, ushort a) => t.Cpu.ReadData(a);
    static void W(ATtiny85Simulation t, ushort a, int v) => t.Cpu.WriteData(a, (byte)v);
    static bool High(ATtiny85Simulation t, int pin) => t.PortB.GetPinState((byte)pin) == PinState.High;

    [Test(Description = "Table 12-1, COM1x = 10: \"OC1x cleared on compare match. Set when TCNT1 = $00\" does not say " +
                        "whether a software write of $00 to TCNT1 sets it: the emulator sets OC1x only when the counter wraps")]
    public void TcntWrittenToZeroLeavesOc1aAlone()
    {
        var t = new ATtiny85Simulation();
        W(t, DDRB, 0x02);
        W(t, OCR1C, 99);
        W(t, OCR1A, 30);
        W(t, TCCR1, PWM1A | COM1A1 | 1);
        while (R(t, TCNT1) != 60) t.RunCycles(1);
        Assert.That(High(t, 1), Is.False, "cleared by the match");
        W(t, TCNT1, 0);
        t.RunCycles(10);
        Assert.That(High(t, 1), Is.False, "a TCNT1 write of $00 does not set it");
        while (R(t, TCNT1) != 10) t.RunCycles(1); // the next period, after the wrap from OCR1C
        while (R(t, TCNT1) != 99) t.RunCycles(1);
        t.RunCycles(4);
        Assert.That(High(t, 1), Is.True, "set when the counter wraps to $00");
    }

    [TestCase(COM1A1, false, Description = "Table 12-2 gives OCR1A = $00 and OCR1A = OCR1C different levels; with OCR1C " +
                                           "= $00 both rows apply. The emulator takes the $00 row: COM1A = 10, low")]
    [TestCase(COM1A1 | COM1A0, true, Description = "The same, COM1A = 11: the $00 row, high")]
    public void Ocr1aAndOcr1cBothZeroTakeTheZeroRow(int com, bool high)
    {
        var t = new ATtiny85Simulation();
        W(t, DDRB, 0x02);
        W(t, OCR1C, 0);
        W(t, OCR1A, 0);
        W(t, TCCR1, PWM1A | com | 1);
        t.RunCycles(5);
        for (var i = 0; i < 50; i++)
        {
            t.RunCycles(1);
            Assert.That(High(t, 1), Is.EqualTo(high), $"cycle {i}");
        }
    }

    [TestCase(CTC1, Description = "12.3.1 CTC1: \"Timer/Counter1 is reset to $00 in the CPU clock cycle after a compare " +
                                  "match with OCR1C\", against 12.2.2 \"f_PWM = f_TCK1 / (OCR1C + 1)\": at CK/8 the emulator holds " +
                                  "OCR1C for a whole timer clock, eight CPU cycles, as the formula needs")]
    [TestCase(PWM1A, Description = "12.3.1 PWM1A: the same sentence; the period is (OCR1C + 1) timer clocks")]
    public void CounterStaysAtOcr1cForAWholeTimerClock(int mode)
    {
        var t = new ATtiny85Simulation();
        W(t, OCR1C, 3);
        W(t, TCCR1, mode | 4); // CK/8
        t.RunCycles(100);
        var atTop = 0;
        for (var i = 0; i < 320; i++)
        {
            t.RunCycles(1);
            if (R(t, TCNT1) == 3) atTop++;
        }
        Assert.That(atTop, Is.EqualTo(80), "8 cycles of every 32");
    }

    [Test(Description = "12.3.9 PCKE: \"This bit can be set only if PLLE bit is set\"; the register says nothing of PCKE " +
                        "when PLLE is cleared under it. The emulator clears PCKE with PLLE: Timer/Counter1 goes back to CK")]
    public void ClearingPlleClearsPcke()
    {
        var t = new ATtiny85Simulation();
        W(t, PLLCSR, PLLE);
        t.RunCycles(1000);
        W(t, PLLCSR, PLLE | PCKE);
        W(t, PLLCSR, PCKE);
        Assert.That(R(t, PLLCSR), Is.Zero);
        W(t, TCCR1, 1);
        t.RunCycles(10);
        var a = R(t, TCNT1);
        t.RunCycles(100);
        Assert.That((R(t, TCNT1) - a) & 0xFF, Is.EqualTo(100), "one count a CPU cycle: CK");
    }

    [Test(Description = "14: the dead time prescaler divides the TC1 clock, and \"The block has also a rising and falling " +
                        "edge detector that is used to start the dead time counting period\"; the chapter does not say whether " +
                        "the prescaler runs free or starts with the edge. The emulator counts the dead time from the edge: " +
                        "DT1AH = 1 at /8 is eight clocks whatever the phase of the edge (a period of 100 clocks moves it)")]
    public void DeadTimeCountsFromTheEdge()
    {
        var t = new ATtiny85Simulation();
        var oc = new PinEdges(t, t.PortB, 1);
        var ocn = new PinEdges(t, t.PortB, 0);
        W(t, DDRB, 0x03);
        W(t, DTPS1, 3);
        W(t, DT1A, 0x11);
        W(t, OCR1C, 99);
        W(t, OCR1A, 50);
        W(t, TCCR1, PWM1A | COM1A0 | 1);
        t.RunCycles(2000);
        var gaps = ocn.Edges.Where(e => !e.High && e.Cycle > 300 && e.Cycle < 1800)
            .Select(f => (long)(oc.Edges.First(e => e.High && e.Cycle >= f.Cycle).Cycle - f.Cycle)).Distinct();
        Assert.That(gaps, Is.EqualTo(new[] { 8L }));
    }

    [Test(Description = "12.3.6 OCR1C: \"A software write that sets TCNT1 and OCR1C to the same value does not generate a " +
                        "compare match\"; 12.3.8 TOV1 in PWM mode (\"either PWM1A=1 or PWM1B=1\") is set at the OCR1C match: " +
                        "with PWM1B alone, no clear and no TOV1 at OCR1C, TOV1 at the wrap from $FF")]
    public void Pwm1bAloneTcntWrittenToOcr1cIsNoMatch()
    {
        var t = new ATtiny85Simulation();
        W(t, OCR1C, 9);
        W(t, TCNT1, 9);
        t.RunCycles(5);
        W(t, GTCCR, PWM1B);
        W(t, TCCR1, 1);
        var max = 0;
        for (var i = 0; i < 300; i++)
        {
            t.RunCycles(1);
            var n = R(t, TCNT1);
            if (n < 9) break;
            max = Math.Max(max, n);
            Assert.That(R(t, TIFR) & TOV1, Is.Zero, $"no TOV1 at {n}");
        }
        t.RunCycles(1);
        Assert.Multiple(() =>
        {
            Assert.That(max, Is.EqualTo(255));
            Assert.That(R(t, TIFR) & TOV1, Is.EqualTo(TOV1));
        });
    }
}
