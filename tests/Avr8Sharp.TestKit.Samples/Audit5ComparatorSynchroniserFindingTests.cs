namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth audit, Analog Comparator: the synchroniser behind ACO is a delay of one to two clock cycles, so a comparator output
/// that holds a level across two clock edges reaches ACO and ACI. The emulator cancels a change that is undone before its
/// two cycles have run, so an input held for two whole cycles never reaches ACO or ACI.
/// </summary>
[TestFixture]
public class Audit5ComparatorSynchroniserFindingTests
{
    const int W = 8;   // the cycle of the first write's access; ldi r16 runs in cycle 0

    static IEnumerable<TestCaseData> Cases()
    {
        foreach (var chip in Audit5ComparatorWriteTimingTests.Chips)
        foreach (var length in new[] { 2, 3 })
            yield return new TestCaseData(chip, length).SetName($"Acme_Held_{length}_Cycles_{chip}");
    }

    [TestCaseSource(nameof(Cases))]
    [Test(Description = "ACSR bit 5 ACO (ATmega328P 23.3.2, ATmega2560 25.2.2, ATtiny25/45/85 16.2.2, ATtiny24/44/84 15.2.1, ATtiny13A " +
                        "13.2.2): \"The output of the Analog Comparator is synchronized and then directly connected to ACO. The " +
                        "synchronization introduces a delay of 1 - 2 clock cycles.\" ACME written one and, two (or three) cycles later, zero " +
                        "again puts ADC0 (0 V) on the negative input for two (three) whole cycles, from the landing of the first write to the " +
                        "landing of the second: the comparator output is high across at least one clock edge, so after a delay of one to two " +
                        "cycles ACO rises and falls again and ACI (toggle) is set; ACO reads zero at the end")]
    public void A_Change_Held_Two_Cycles_Reaches_Aci(string chip, int length)
    {
        var c = Audit5ComparatorWriteTimingTests.Make(chip);
        c.Ac.Ain1Volts = 1.0;
        c.Ac.Ain0Volts = 0.5;                       // below AIN1: ACO 0, no event
        c.Adc.ChannelValues[0] = 0.0;               // ADMUX = 0: ADC0, below AIN0
        string program;
        if (c.OutReachesAdcsrb)
        {
            var io = c.Adcsrb - 0x20;
            program = "ldi r16, 0x40\nldi r17, 0x00\n" + string.Concat(Enumerable.Repeat("nop\n", W - 2)) + $"out 0x{io:X2}, r16\n" +
                      string.Concat(Enumerable.Repeat("nop\n", length - 1)) + $"out 0x{io:X2}, r17\n";
        }
        else
        {
            // STS writes in its second cycle: the first in W, the second in W + length
            program = "ldi r16, 0x40\nldi r17, 0x00\n" + string.Concat(Enumerable.Repeat("nop\n", W - 3)) + $"sts 0x{c.Adcsrb:X2}, r16\n" +
                      string.Concat(Enumerable.Repeat("nop\n", length - 2)) + $"sts 0x{c.Adcsrb:X2}, r17\n";
        }
        program += string.Concat(Enumerable.Repeat("nop\n", 8)) + $"in r20, 0x{c.Acsr - 0x20:X2}\nhold: rjmp hold\n";
        c.Sim.WithAsm(program);
        c.Sim.RunCycles(W + length + 16);
        Assert.That(c.Sim.Data[20] & 0x30, Is.EqualTo(0x10), "ACI set by the pulse on ACO; ACO back at zero");
    }
}
