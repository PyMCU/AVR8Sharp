using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 datasheet (2586Q) 15.5.4 USICS and Table 15-2 row 0 1 X, on the <see cref="ATtiny85Simulation"/>
/// preset: the USI clocked by Timer/Counter0 Compare Match changes DO with the compare match, whatever instruction ran
/// before it. Failing: a finding, left uncommitted.
/// </summary>
[TestFixture]
public class Audit5UsiTiny85FindingTests
{
    // OUT TCCR0B in cycle 11 with OCR0A = 39 in CTC mode: TCNT0 reads 39 in cycle 51 and 0 in 52, where OCF0A is set.
    // 38 NOPs take cycles 12 to 49, the instruction under test 50 and 51, and the two INs read in 52 and 53.
    static ATtiny85Simulation Run(string twoCycles, int io)
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(@"
            ldi r16, 0x02
            out 0x17, r16          ; DDRB: DO
            ldi r16, 0x14
            out 0x0D, r16          ; USICR: three-wire, USICS = 01 (Timer/Counter0 Compare Match)
            ldi r16, 0x40
            out 0x0F, r16          ; USIDR: DO low, the first shift brings it high
            ldi r16, 39
            out 0x29, r16          ; OCR0A
            ldi r16, 2
            out 0x2A, r16          ; TCCR0A: CTC
            ldi r16, 1
            out 0x33, r16          ; TCCR0B: clkI/O / 1
            " + string.Concat(Enumerable.Repeat("nop\n", 38)) + twoCycles + $@"
        next:
            in r20, 0x{io:X2}
            in r21, 0x{io:X2}
        halt:
            rjmp halt
        ");
        tiny.RunInstructions(12 + 38 + (twoCycles.StartsWith("nop") ? 2 : 1));
        Assert.That(tiny.Cpu.Cycles, Is.EqualTo(52UL), "the first IN reads in cycle 52");
        tiny.RunInstructions(2);
        return tiny;
    }

    [TestCase("nop\nnop", Description = "two NOPs before the compare match")]
    [TestCase("rjmp next", Description = "RJMP in the two cycles before the compare match")]
    [TestCase("adiw r24, 1", Description = "ADIW in the two cycles before the compare match")]
    [TestCase("lds r19, 0x70", Description = "LDS in the two cycles before the compare match")]
    [Description("15.5.4 USICS: \"When software strobe or Timer/Counter0 Compare Match clock option is selected, the output latch is transparent and therefore the output is changed immediately\"; Table 15-2 0 1 X: the clock is the Timer/Counter0 Compare Match. The compare match is in cycle 52 (TCNT0 cleared, OCF0A set), so DO changes there and PINB1 shows it from cycle 53 (Figure 10-4: one synchroniser cycle), as with two NOPs before it")]
    public void DoChangesWithTheCompareMatchWhateverRanBefore(string twoCycles)
    {
        var tcnt = Run(twoCycles, 0x32);
        var tifr = Run(twoCycles, 0x38);
        var pinb = Run(twoCycles, 0x16);
        Assert.Multiple(() =>
        {
            Assert.That((tcnt.Data[20], tcnt.Data[21]), Is.EqualTo(((byte)0, (byte)1)), "TCNT0 in cycles 52 and 53: the match is in 52");
            Assert.That(tifr.Data[20] & 0x10, Is.EqualTo(0x10), "OCF0A in cycle 52");
            Assert.That(pinb.Data[20] & 0x02, Is.Zero, "PINB1 in cycle 52: DO not yet read back");
            Assert.That(pinb.Data[21] & 0x02, Is.EqualTo(0x02), "PINB1 in cycle 53");
        });
    }
}
