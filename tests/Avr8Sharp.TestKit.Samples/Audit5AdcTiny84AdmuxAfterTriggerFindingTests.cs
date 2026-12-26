using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth datasheet audit, ATtiny24/44/84 16.6: ADMUX written at least one ADC clock cycle after the trigger event of an
/// auto triggered conversion affects the next conversion, not the one the trigger started. The emulator resets the
/// prescaler three CPU cycles after the trigger and locks the selection at the first ADC clock edge after that, which is
/// later than one ADC clock after the trigger at clk/2 and clk/4.
/// </summary>
[TestFixture]
public class Audit5AdcTiny84AdmuxAfterTriggerFindingTests
{
    // ADCSRB = TOV0; a first conversion by ADSC; then ADATE with ADIF cleared; Timer/Counter0 at clk/1 from cycle 300;
    // r20 holds the ADMUX value
    static string Body(int adps, int admux, params (int At, string Op)[] more)
    {
        var values = new[] { 0xC0 | adps, 0x04, 0x01, 0xB0 | adps, admux };
        var lines = values.Select((v, i) => $"ldi r{16 + i}, 0x{v:X2}").ToList();
        var cycle = values.Length;
        var accesses = new[] { (6, "out 0x03, r17"), (10, "out 0x06, r16"), (290, "out 0x06, r19"), (300, "out 0x33, r18") }.Concat(more);
        foreach (var (at, op) in accesses.OrderBy(a => a.Item1))
        {
            var length = op.StartsWith("sts") ? 2 : 1;
            var start = at - (length - 1);
            Assert.That(start, Is.GreaterThanOrEqualTo(cycle));
            lines.AddRange(Enumerable.Repeat("nop", start - cycle));
            lines.Add(op);
            cycle = start + length;
        }
        lines.Add("hang: rjmp hang");
        return string.Join("\n", lines) + "\n";
    }

    static ATtinyX4Simulation Run(string program, int cycles, List<ulong> tov0)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.Adc.ChannelValues[0] = 2.5;    // 512 against VCC: ADCH 2
        sim.Adc.ChannelValues[1] = 1.25;   // 256: ADCH 1
        sim.Cpu.InterruptFlagRaised += f => { if (f.FlagRegister == 0x58 && (f.FlagMask & 1) != 0) tov0.Add(sim.Cpu.EventCycle); };
        sim.WithAsm(program);
        sim.RunCycles(cycles);
        return sim;
    }

    // The cycle in which TOV0 rises, from a run without the ADMUX write
    static int Tov0(int adps)
    {
        var probe = new List<ulong>();
        Run(Body(adps, 0), 700, probe);
        Assert.That(probe, Is.Not.Empty, "TOV0 rose");
        return (int)probe[0];
    }

    // (STS, ADPS2:0, cycles from the TOV0 flag to the landing of the ADMUX write)
    [TestCase(false, 0, 2, Description = "OUT, clk/2: the write lands one ADC clock after TOV0")]
    [TestCase(false, 0, 3, Description = "OUT, clk/2: the write lands 1.5 ADC clocks after TOV0")]
    [TestCase(false, 2, 4, Description = "OUT, clk/4: the write lands one ADC clock after TOV0")]
    [TestCase(false, 3, 8, Description = "OUT, clk/8: the write lands one ADC clock after TOV0")]
    [TestCase(true, 0, 2, Description = "STS, clk/2: the write lands one ADC clock after TOV0")]
    [TestCase(true, 0, 3, Description = "STS, clk/2: the write lands 1.5 ADC clocks after TOV0")]
    [TestCase(true, 2, 4, Description = "STS, clk/4: the write lands one ADC clock after TOV0")]
    [TestCase(true, 3, 8, Description = "STS, clk/8: the write lands one ADC clock after TOV0")]
    [Description("16.6 (p. 138): \"ADMUX can be safely updated in the following ways: ... During conversion, minimum one ADC clock cycle after the trigger event. ... " +
                 "When updating ADMUX in one of these conditions, the new settings will affect the next ADC conversion.\" ADTS = 100 (Timer/Counter0 Overflow); " +
                 "the channel: ADC1 written, the triggered conversion keeps ADC0")]
    public void Admux_Written_One_Adc_Clock_After_The_Trigger_Waits_For_The_Next(bool sts, int adps, int after)
    {
        var t = Tov0(adps);
        var landing = t + after;
        var raised = new List<ulong>();
        var sim = Run(Body(adps, 0x01, (landing - 1, sts ? "sts 0x27, r20" : "out 0x07, r20"), (t + 300, "in r24, 0x05"), (t + 301, "in r25, 0x06")), t + 320, raised);
        Assert.Multiple(() =>
        {
            Assert.That(raised[0], Is.EqualTo((ulong)t), "the same overflow");
            Assert.That(sim.Data[25] & 0x10, Is.EqualTo(0x10), "the triggered conversion completed");
            Assert.That(sim.Data[24], Is.EqualTo(2), $"TOV0 at {t}, ADMUX landing at {landing}: the triggered conversion keeps ADC0");
        });
    }

    [TestCase(false, 0, 3, Description = "OUT, clk/2: REFS1 lands 1.5 ADC clocks after TOV0")]
    [TestCase(true, 0, 3, Description = "STS, clk/2: REFS1 lands 1.5 ADC clocks after TOV0")]
    [TestCase(false, 2, 4, Description = "OUT, clk/4: REFS1 lands one ADC clock after TOV0")]
    [TestCase(true, 2, 4, Description = "STS, clk/4: REFS1 lands one ADC clock after TOV0")]
    [TestCase(false, 3, 8, Description = "OUT, clk/8: REFS1 lands one ADC clock after TOV0")]
    [Description("16.6 (p. 138): \"During conversion, minimum one ADC clock cycle after the trigger event. ... the new settings will affect the next ADC conversion\"; " +
                 "16.13.1 REFS: \"If these bits are changed during a conversion, the change will not go in effect until this conversion is complete ... when these " +
                 "bits are changed, the next conversion will take 25 ADC clock cycles\": the triggered conversion keeps its 13.5 ADC clocks from the prescaler reset")]
    public void Refs_Written_One_Adc_Clock_After_The_Trigger_Extends_The_Next(bool sts, int adps, int after)
    {
        var n = adps == 0 ? 2 : 1 << adps;
        var t = Tov0(adps);
        var end = t + 3 + n / 2 + 13 * n;   // the auto triggered conversion, as the emulator times it without the write
        var raised = new List<ulong>();
        var sim = Run(Body(adps, 0x80, (t + after - 1, sts ? "sts 0x27, r20" : "out 0x07, r20"), (end, "in r24, 0x06")), end + 20, raised);
        Assert.That(raised[0], Is.EqualTo((ulong)t), "the same overflow");
        Assert.That(sim.Data[24] & 0x50, Is.EqualTo(0x10), $"TOV0 at {t}: the triggered conversion ends at {end}, not extended");
    }
}
