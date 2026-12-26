using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth datasheet audit: the ATtiny84 finding of 16.6 ("During conversion, minimum one ADC clock cycle after the trigger
/// event ... the new settings will affect the next ADC conversion") checked on the ATtiny85, the ATtiny13A, the
/// ATmega328P and the ATmega2560, which share the ADC's code.
/// </summary>
[TestFixture]
public class Audit5AdcAdmuxAfterTriggerOtherChipsFindingTests
{
    public sealed record Chip(Func<(AvrTestSimulation Sim, AVR8Sharp.Core.Peripherals.AdcPeripheral Adc)> Make, int Adcsrb, int Adcsra, int Admux, int Adch,
        int Tccr0b, int Tifr, int Tov0Mask, int RefBits);

    static readonly Dictionary<string, Chip> Chips = new()
    {
        ["t85"] = new(() => { var s = new ATtiny85Simulation(); return (s, s.Adc); }, 0x23, 0x26, 0x27, 0x25, 0x53, 0x58, 0x02, 0x00),
        ["t13"] = new(() => { var s = new ATtiny13Simulation(); return (s, s.Adc); }, 0x23, 0x26, 0x27, 0x25, 0x53, 0x58, 0x02, 0x00),
        ["m328"] = new(() => { var s = new ArduinoUnoSimulation(); return (s, s.Adc); }, 0x7B, 0x7A, 0x7C, 0x79, 0x45, 0x35, 0x01, 0x40),
        ["m2560"] = new(() => { var s = new ArduinoMegaSimulation(); return (s, s.Adc); }, 0x7B, 0x7A, 0x7C, 0x79, 0x45, 0x35, 0x01, 0x40),
    };

    static string Body(Chip c, int adps, int admux, params (int At, string Op)[] more)
    {
        var values = new[] { 0xC0 | adps, 0x04, 0x01, 0xB0 | adps, admux };
        var lines = values.Select((v, i) => $"ldi r{16 + i}, 0x{v:X2}").ToList();
        var cycle = values.Length;
        var accesses = new[]
        {
            (7, $"sts 0x{c.Adcsrb:X2}, r17"), (11, $"sts 0x{c.Adcsra:X2}, r16"), (291, $"sts 0x{c.Adcsra:X2}, r19"), (301, $"sts 0x{c.Tccr0b:X2}, r18"),
        }.Concat(more);
        foreach (var (at, op) in accesses.OrderBy(a => a.Item1))
        {
            var length = op.StartsWith("sts") || op.StartsWith("lds") ? 2 : 1;
            var start = at - (length - 1);
            Assert.That(start, Is.GreaterThanOrEqualTo(cycle));
            // two-cycle one-word fillers keep the program inside the ATtiny13A's 1 KB
            lines.AddRange(Enumerable.Repeat("rjmp .+0", (start - cycle) / 2));
            if ((start - cycle) % 2 != 0) lines.Add("nop");
            lines.Add(op);
            cycle = start + length;
        }
        lines.Add("hang: rjmp hang");
        return string.Join("\n", lines) + "\n";
    }

    static AvrTestSimulation Run(Chip c, string program, int cycles, List<ulong> tov0)
    {
        var (sim, adc) = c.Make();
        adc.ChannelValues[0] = 2.5;    // 512 against 5 V: ADCH 2
        adc.ChannelValues[1] = 1.25;   // 256: ADCH 1
        sim.Cpu.InterruptFlagRaised += f => { if (f.FlagRegister == c.Tifr && (f.FlagMask & c.Tov0Mask) != 0) tov0.Add(sim.Cpu.EventCycle); };
        sim.WithAsm(program);
        sim.RunCycles(cycles);
        return sim;
    }

    [TestCase("t85", false, 0, 3)]
    [TestCase("t85", true, 0, 3)]
    [TestCase("t85", true, 2, 4)]
    [TestCase("t85", true, 3, 8, Description = "control: clk/8")]
    [TestCase("t13", false, 0, 3)]
    [TestCase("t13", true, 0, 3)]
    [TestCase("t13", true, 2, 4)]
    [TestCase("t13", true, 3, 8, Description = "control: clk/8")]
    [TestCase("m328", true, 0, 3)]
    [TestCase("m328", true, 2, 4)]
    [TestCase("m328", true, 3, 8, Description = "control: clk/8")]
    [TestCase("m2560", true, 0, 3)]
    [TestCase("m2560", true, 2, 4)]
    [TestCase("m2560", true, 3, 8, Description = "control: clk/8")]
    [Description("ATtiny25/45/85 17.6, ATtiny13A 14.6, ATmega328P 24.5, ATmega2560 26.5: \"ADMUX can be safely updated in the following ways: ... During conversion, " +
                 "minimum one ADC clock cycle after the trigger event. ... When updating ADMUX in one of these conditions, the new settings will affect the " +
                 "next ADC conversion.\" ADTS = 100 (Timer/Counter0 Overflow); ADC1 written, the triggered conversion keeps ADC0")]
    public void Admux_Written_One_Adc_Clock_After_The_Trigger_Waits_For_The_Next(string chip, bool sts, int adps, int after)
    {
        var c = Chips[chip];
        var probe = new List<ulong>();
        Run(c, Body(c, adps, c.RefBits), 700, probe);
        Assert.That(probe, Is.Not.Empty, "TOV0 rose");
        var t = (int)probe[0];
        var landing = t + after;
        var write = sts ? (landing - 1, $"sts 0x{c.Admux:X2}, r20") : (landing - 1, $"out 0x{c.Admux - 0x20:X2}, r20");
        var raised = new List<ulong>();
        var sim = Run(c, Body(c, adps, c.RefBits | 0x01, write, (t + 150, $"lds r24, 0x{c.Adch:X2}"), (t + 152, $"lds r25, 0x{c.Adcsra:X2}")),
            t + 170, raised);
        Assert.Multiple(() =>
        {
            Assert.That(raised[0], Is.EqualTo((ulong)t), "the same overflow");
            Assert.That(sim.Data[25] & 0x10, Is.EqualTo(0x10), "the triggered conversion completed");
            Assert.That(sim.Data[24], Is.EqualTo(2), $"TOV0 at {t}, ADMUX landing at {landing}: the triggered conversion keeps ADC0");
        });
    }
}
