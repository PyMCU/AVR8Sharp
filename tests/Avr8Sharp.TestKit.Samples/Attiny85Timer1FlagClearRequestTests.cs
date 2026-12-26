using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 datasheet 12.3.8, TIFR, OCF1A: "Alternatively, OCF1A is cleared, after synchronization clock cycle, by
/// writing a logic one to the flag. When the I-bit in SREG, OCIE1A, and OCF1A are set (one), the Timer/Counter1 A compare
/// match interrupt is executed." The flag is not cleared at the landing of the write, and while it is set, with I and
/// OCIE1A set, the interrupt is executed.
/// </summary>
[TestFixture]
public class Attiny85Timer1FlagClearRequestTests
{
    // OCF1A set with I clear, OCIE1A set, the timer stopped; then `tail`. COMPA (vector 3) sets r25
    private static ATtiny85Simulation Run(string tail, bool attiny15 = false)
    {
        var t = new ATtiny85Simulation();
        if (attiny15)
        {
            t.WithFrequency(1_600_000);
            t.SelfProgramming.LowFuse = 0xe3;
        }
        t.WithAsm((@"
            rjmp main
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
            rjmp bad
        main:
            ldi r16, 3
            out 0x2e, r16      ; OCR1A = 3
            ldi r16, CS
            out 0x30, r16      ; CK/1
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            ldi r16, 0
            out 0x30, r16      ; stopped
            nop
            nop
            nop
            nop
            nop
            nop
            ldi r16, 0x40
            out 0x39, r16      ; TIMSK: OCIE1A, I still clear
            nop
            nop
            nop
            nop
            in r20, 0x38       ; OCF1A set
" + tail + @"
        loop:
            rjmp loop
        compa:
            ldi r25, 1
            reti
        bad:
            ldi r26, 1
            rjmp bad
        ").Replace("CS", attiny15 ? "5" : "1"));
        t.RunCycles(300);
        return t;
    }

    [Test, Description("12.3.8: \"OCF1A is cleared, after synchronization clock cycle, by writing a logic one to the flag. When the " +
                       "I-bit in SREG, OCIE1A, and OCF1A are set (one), the Timer/Counter1 A compare match interrupt is executed.\" " +
                       "SEI, then OUT TIFR = OCF1A: the instruction after SEI runs, and at its end OCF1A has not been cleared yet " +
                       "(the clear comes after a synchronisation clock cycle) while I and OCIE1A are set: the interrupt is executed. 13.3.7 " +
                       "says the same in the ATtiny15 mode (CKSEL = 0011, CS1 = 0101, CK)")]
    public void SeiThenClearingOcf1aStillTakesTheInterrupt([Values(false, true)] bool attiny15)
    {
        var t = Run(@"
            ldi r16, 0x40
            sei
            out 0x38, r16      ; W: one written to OCF1A
            nop
            nop
            nop
            nop
            nop
            nop", attiny15);
        var d = t.Cpu.Mmio.Data;
        Assert.Multiple(() =>
        {
            Assert.That(d[20] & 0x40, Is.EqualTo(0x40), "OCF1A set before the write");
            Assert.That(d[26], Is.Zero, "no other vector");
            Assert.That(d[25], Is.EqualTo(1), "COMPA executed: OCF1A, OCIE1A and I were set together at the end of the OUT");
        });
    }

    [Test, Description("12.3.8, the same sentences, with the emulator's own read back: OCF1A written in W, OCIE1A already set and I " +
                       "set in W + 1. TIFR reads OCF1A set in W + 2 and W + 3 (12.2: \"The read back values are delayed for ... " +
                       "flags\"), so I, OCIE1A and OCF1A are set together: the interrupt is executed")]
    public void FlagThatReadsSetWithIAndOcie1aSetTakesTheInterrupt()
    {
        var t = Run(@"
            ldi r16, 0x40
            out 0x38, r16      ; W: one written to OCF1A
            bset 7             ; W + 1: I set (SEI)
            in r21, 0x38       ; W + 2
            in r22, 0x38       ; W + 3
            nop
            nop
            nop
            nop");
        var d = t.Cpu.Mmio.Data;
        Assert.Multiple(() =>
        {
            Assert.That(d[21] & 0x40, Is.EqualTo(0x40), "OCF1A reads set in W + 2");
            Assert.That(d[26], Is.Zero, "no other vector");
            Assert.That(d[25], Is.EqualTo(1), "COMPA executed while OCF1A read set with I and OCIE1A set");
        });
    }

    [TestCase(0, 1, Description = "SEI in W + 1: the instruction after it ends with W + 2, OCF1A still set (it reads clear from W + 4): taken")]
    [TestCase(1, 0, Description = "SEI in W + 2: the instruction after it ends with W + 3, where the clear comes through (a clock event dated W + 4 is served before the interrupt is looked at): none")]
    [TestCase(2, 0, Description = "SEI in W + 3: the clear is through before I is looked at: none")]
    public void SeiAtThreeAlignmentsAfterTheClear(int nops, int taken)
    {
        var src = new System.Text.StringBuilder("            ldi r16, 0x40\n            out 0x38, r16      ; W: one written to OCF1A\n");
        for (var i = 0; i < nops; i++) src.Append("            nop\n");
        src.Append("            sei\n            nop\n            nop\n            nop\n            nop\n            nop\n");
        var t = Run(src.ToString());
        var d = t.Cpu.Mmio.Data;
        Assert.Multiple(() =>
        {
            Assert.That(d[20] & 0x40, Is.EqualTo(0x40), "OCF1A set before the write");
            Assert.That(d[26], Is.Zero, "no other vector");
            Assert.That(d[25], Is.EqualTo(taken), "COMPA");
        });
    }
}
