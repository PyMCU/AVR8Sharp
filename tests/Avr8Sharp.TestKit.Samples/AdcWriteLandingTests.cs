using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// What a register write of the ADC starts counts from its landing, the end of the write's cycle: OUT
/// in its only cycle and STS in its second ("The internal data SRAM access is performed in two clkCPU cycles", Figure
/// 8-4) land on the same instant, and what they start is read back by IN and by LDS (which reads in its second cycle)
/// in the cycle before, the cycle of and the cycle after.
/// </summary>
[TestFixture]
public class AdcWriteLandingTests
{
    const int Write = 4;   // the write's cycle; ldi r16 runs in cycle 0

    // ldi r16, value; nops; the write in cycle Write; nops; the read in cycle read (its access); break
    static int Run(Action<ATtiny85Simulation> setup, int io, int value, bool sts, int read, bool lds)
    {
        var tiny = new ATtiny85Simulation();
        setup(tiny);
        var writer = sts ? $"sts 0x{io + 0x20:X2}, r16" : $"out 0x{io:X2}, r16";
        var reader = lds ? $"lds r20, 0x{io + 0x20:X2}" : $"in r20, 0x{io:X2}";
        var before = Write - 1 - (sts ? 1 : 0);
        var between = read - (Write + 1) - (lds ? 1 : 0);
        tiny.WithAsm($"ldi r16, 0x{value:X2}\n" + string.Concat(Enumerable.Repeat("nop\n", before)) + writer + "\n" +
                     string.Concat(Enumerable.Repeat("nop\n", between)) + reader + "\nbreak\n");
        tiny.RunCycles(read + 8);
        return tiny.Data[20];
    }

    static IEnumerable<TestCaseData> Ways(int at, int offset, int expected)
    {
        foreach (var sts in new[] { false, true })
        foreach (var lds in new[] { false, true })
            yield return new TestCaseData(sts, lds, at + offset, expected)
                .SetName($"{(sts ? "STS" : "OUT")} then {(lds ? "LDS" : "IN")} in cycle {at + offset} (landing + {at + offset - Write - 1})");
    }

    // ADEN | ADSC with clk/2: "The prescaler starts counting from the moment the ADC is switched on by setting the ADEN
    // bit", the landing, Write + 1; its clock rises half a period later and every period after, at Write + 2 + 2k; "the
    // conversion starts at the following rising edge", Write + 2; a first conversion takes 25 ADC clocks, so ADIF is set
    // at the start of cycle Write + 52 and an access in that cycle reads it
    static IEnumerable<TestCaseData> AdifCases() =>
        Ways(Write + 52, -1, 0).Concat(Ways(Write + 52, 0, 0x10)).Concat(Ways(Write + 52, 1, 0x10));

    [TestCaseSource(nameof(AdifCases))]
    public void Adcsra_Aden_And_Adsc(bool sts, bool lds, int read, int adif)
    {
        Assert.That(Run(_ => { }, 0x06, 0xC1, sts, read, lds) & 0x10, Is.EqualTo(adif));
    }

    [Test(Description = "Entering idle starts a conversion at the first rising edge of the ADC clock after the mode is entered, at the end " +
                        "of the SLEEP's cycle: SLEEP in cycle 4 enters idle at 5, an edge, so the conversion starts at the next, 7")]
    public void Sleep_Entry_Is_The_End_Of_The_Sleep_Cycle()
    {
        var tiny = new ATtiny85Simulation();
        // ADEN with clk/2 by OUT in cycle 1: the prescaler from 2, edges at 3, 5, 7 ...; MCUCR = SE (idle) in cycle 3; SLEEP in 4
        tiny.WithAsm("ldi r16, 0x81\nout 0x06, r16\nldi r16, 0x20\nout 0x35, r16\nsleep\nbreak\n");
        tiny.RunCycles(4 + 1);
        Assert.That(tiny.Cpu.IsSleeping, Is.True);
        var adif = new List<bool>();
        for (var cycle = 5; cycle < 60; cycle++)
        {
            adif.Add((tiny.Cpu.Mmio.Data[0x26] & 0x10) != 0);
            tiny.RunCycles(1);
        }
        // the first conversion, 25 ADC clocks from 7: ADIF from the start of 57
        Assert.That(adif.IndexOf(true) + 5, Is.EqualTo(57));
    }
}
