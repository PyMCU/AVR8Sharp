using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 datasheet 12.3.6 OCR1C: "A compare match does only occur if Timer/Counter1 counts to the OCR1C value.
/// A software write that sets TCNT1 and OCR1C to the same value does not generate a compare match. If the CTC1 bit in
/// TCCR1 is set, a compare match will clear TCNT1." 12.3.1 PWM1A: "the counter value is reset to $00 in the CPU clock
/// cycle after a compare match with OCR1C register value". A counter that counted to OCR1C has had its compare match;
/// writing OCR1C again with the value it holds generates no new match, but cannot take back the one that occurred.
/// </summary>
[TestFixture]
public class ATtiny85Ocr1cRewriteTests
{
    const ushort TCCR1 = 0x50, TCNT1 = 0x4F, OCR1C = 0x4D, TIFR = 0x58;
    const int CTC1 = 0x80, PWM1A = 0x40, TOV1 = 0x04;

    [TestCase(PWM1A, Description = "12.3.6 and 12.3.1 PWM1A: rewriting OCR1C with its own value while the counter, " +
                                   "having counted there, stands at OCR1C (CK/64) does not stop the reset to $00 or TOV1")]
    [TestCase(CTC1, Description = "12.3.6: \"If the CTC1 bit in TCCR1 is set, a compare match will clear TCNT1\": the same " +
                                  "rewrite in CTC1 mode")]
    public void RewritingOcr1cWithItsValueAtTopKeepsTheMatch(int mode)
    {
        var t = new ATtiny85Simulation();
        t.Cpu.WriteData(OCR1C, 99);
        t.Cpu.WriteData(TCCR1, (byte)(mode | 7)); // CK/64
        // Into the 64 cycles the counter stands at 99, having counted there
        while (t.Cpu.ReadData(TCNT1) != 99) t.RunCycles(1);
        t.RunCycles(10);
        t.Cpu.WriteData(TIFR, TOV1);
        t.Cpu.WriteData(OCR1C, 99); // the value it already holds
        t.RunCycles(80);
        Assert.Multiple(() =>
        {
            Assert.That(t.Cpu.ReadData(TCNT1), Is.LessThan(5), "reset to $00 after the match");
            if (mode == PWM1A) Assert.That(t.Cpu.ReadData(TIFR) & TOV1, Is.EqualTo(TOV1), "TOV1 at the OCR1C match");
        });
    }

    [Test(Description = "Firmware that writes OCR1C = 99 in its main loop, as frequency-setting code does, at CK/64 in PWM " +
                        "mode: the period is (OCR1C + 1) x 64 = 6400 cycles (12.2.2, f_PWM = f_TCK1 / (OCR1C + 1))")]
    public void FirmwareRewritingOcr1cKeepsThePwmPeriod()
    {
        var t = new ATtiny85Simulation();
        t.WithAsm(@"
            ldi r16, 0x02
            out 0x17, r16      ; DDRB: PB1
            ldi r17, 99
            out 0x2D, r17      ; OCR1C
            ldi r16, 49
            out 0x2E, r16      ; OCR1A
            ldi r16, 0x67
            out 0x30, r16      ; TCCR1: PWM1A, COM1A1, CK/64
        loop:
            out 0x2D, r17      ; OCR1C = 99 again
            rjmp loop
        ");
        var oc1a = new PinEdges(t, t.PortB, 1);
        t.RunCycles(6400 * 6);
        // The timer's pin changes land at the end of the instruction they fall in: with a loop of 3 cycles (OUT, RJMP) an
        // edge can come a cycle late, and the same loop with a NOP in place of the OUT gives the same 6399 to 6401
        Assert.That(oc1a.Periods(6400), Has.All.InRange(6399L, 6401L));
        Assert.That(oc1a.Periods(6400).Average(), Is.EqualTo(6400).Within(1));
    }
}
