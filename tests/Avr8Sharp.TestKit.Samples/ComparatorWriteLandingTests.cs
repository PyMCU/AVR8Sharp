using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// What a register write of the comparator starts counts from its landing, the end of the write's cycle: OUT
/// in its only cycle and STS in its second ("The internal data SRAM access is performed in two clkCPU cycles", Figure
/// 8-4) land on the same instant, and what they start is read back by IN and by LDS (which reads in its second cycle)
/// in the cycle before, the cycle of and the cycle after.
/// </summary>
[TestFixture]
public class ComparatorWriteLandingTests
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

    // ACBG puts the band gap (1.1 V) on the positive input against AIN1 at 0.5 V: the inputs change at the landing,
    // Write + 1, and "The synchronization introduces a delay of 1 - 2 clock cycles" (ACO), two in this model: ACO is set at
    // the start of Write + 3
    static IEnumerable<TestCaseData> AcoCases() =>
        Ways(Write + 3, -1, 0).Concat(Ways(Write + 3, 0, 0x20)).Concat(Ways(Write + 3, 1, 0x20));

    [TestCaseSource(nameof(AcoCases))]
    public void Acsr_Acbg(bool sts, bool lds, int read, int aco)
    {
        Assert.That(Run(tiny =>
        {
            tiny.Comparator.Ain1Volts = 0.5;
            tiny.Comparator.Ain0Volts = 0.2;
        }, 0x08, 0x40, sts, read, lds) & 0x20, Is.EqualTo(aco));
    }
}
