using AVR8Sharp.Core;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth datasheet audit, the ADC of the ATtiny24/44/84 (chapter 16) under the model of time: every statement that
/// gives a count of cycles, checked with firmware. A register write is made by OUT in its only cycle or by STS in its
/// second ("The internal data SRAM access is performed in two clkCPU cycles"), and lands at the end of that cycle; a
/// read is made by IN or by LDS (in its second cycle) in the cycle before, the cycle of and the cycle after the moment
/// the statement gives. The ADC clock runs at clk/4 (ADPS = 010, Table 16-6) and rises two cycles after the prescaler
/// is reset and every four cycles after that (the emulator's reading of Figure 16-3, written in docs/peripherals).
/// </summary>
[TestFixture]
public class Audit5AdcTiny84TimingTests
{
    const int ADCSRA = 0x06, ADMUX = 0x07, ADCSRB = 0x03, ADCL = 0x04, ADCH = 0x05, MCUCR = 0x35, TCCR0B = 0x33;
    const int ADIF = 0x10, ADSC = 0x40;

    // The program: ldi r16.. with the values, from cycle 0, then each access in the cycle given (an STS or LDS starts a
    // cycle earlier), nops between, and a loop
    static string Program(int[] values, params (int At, string Op)[] accesses)
    {
        var lines = values.Select((v, i) => $"ldi r{16 + i}, 0x{v:X2}").ToList();
        var cycle = values.Length;
        foreach (var (at, op) in accesses.OrderBy(a => a.At))
        {
            var length = op.StartsWith("sts") || op.StartsWith("lds") ? 2 : 1;
            var start = at - (length - 1);
            Assert.That(start, Is.GreaterThanOrEqualTo(cycle), $"no room for '{op}' in cycle {at}");
            lines.AddRange(Enumerable.Repeat("nop", start - cycle));
            lines.Add(op);
            cycle = start + length;
        }
        lines.Add("hang: rjmp hang");
        return string.Join("\n", lines) + "\n";
    }

    static string W(bool sts, int io, int register) => sts ? $"sts 0x{io + 0x20:X2}, r{register}" : $"out 0x{io:X2}, r{register}";
    static string R(bool lds, int register, int io) => lds ? $"lds r{register}, 0x{io + 0x20:X2}" : $"in r{register}, 0x{io:X2}";

    static ATtinyX4Simulation Run(string program, long cycles, Action<ATtinyX4Simulation>? setup = null)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        setup?.Invoke(sim);
        sim.WithAsm(program);
        sim.RunCycles(cycles);
        return sim;
    }

    static IEnumerable<TestCaseData> Ways(int at)
    {
        foreach (var sts in new[] { false, true })
        foreach (var lds in new[] { false, true })
        foreach (var offset in new[] { -1, 0, 1 })
            yield return new TestCaseData(sts, lds, at + offset).SetName($"{{m}}({(sts ? "STS" : "OUT")}, {(lds ? "LDS" : "IN")}, {at + offset})");
    }

    // ADEN | ADSC with clk/4 written in cycle 10 lands at 11: the prescaler counts from 11, its clock rises at 13 + 4k, the
    // first conversion starts at 13, samples 13.5 ADC clocks in (67) and ends 25 clocks in (113)
    static IEnumerable<TestCaseData> FirstConversionCases() => Ways(113);

    [TestCaseSource(nameof(FirstConversionCases))]
    [Description("16.5: \"The prescaler starts counting from the moment the ADC is switched on by setting the ADEN bit\"; \"the conversion starts at the following " +
                 "rising edge of the ADC clock cycle\"; \"The first conversion after the ADC is switched on ... takes 25 ADC clock cycles\"; \"When a conversion is " +
                 "complete, the result is written to the ADC Data Registers, and ADIF is set. In Single Conversion mode, ADSC is cleared simultaneously\" (Figure 16-4, " +
                 "Table 16-1 First conversion 13.5, 25)")]
    public void First_Conversion_Ends_25_Adc_Clocks_After_The_Start_Edge(bool sts, bool lds, int read)
    {
        var sampled = new List<ulong>();
        var sim = Run(Program([0xC2], (10, W(sts, ADCSRA, 16)), (read, R(lds, 24, ADCSRA)), (read + 3, R(lds, 25, ADCH))), read + 10, s =>
        {
            s.Adc.ChannelValues[0] = 2.5;
            s.Adc.ReadChannelVolts = c => { sampled.Add(s.Cpu.EventCycle); return s.Adc.ChannelValues[c]; };
        });
        var done = read >= 113;
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[24] & (ADIF | ADSC), Is.EqualTo(done ? ADIF : ADSC), "ADIF set and ADSC cleared together");
            Assert.That(sim.Data[25], Is.EqualTo(done || read + 3 >= 113 ? 2 : 0), "ADCH, 512 >> 8");
            Assert.That(sampled, Is.EqualTo(new ulong[] { 67 }), "sample-and-hold 13.5 ADC clocks after the start");
        });
    }

    // After the first conversion (edges at 13 + 4k), ADSC with ADIF in cycle 124 lands at 125, on an edge: the conversion
    // starts at the next, 129, and ends at 181; in cycle 123 it lands at 124 and starts at 125, ending at 177
    static IEnumerable<TestCaseData> NormalCases() =>
        Ways(181).Select(c => new TestCaseData(124, c.Arguments[0], c.Arguments[1], c.Arguments[2]).SetName(c.TestName!.Replace("(", "(124, ")))
            .Concat(Ways(177).Select(c => new TestCaseData(123, c.Arguments[0], c.Arguments[1], c.Arguments[2]).SetName(c.TestName!.Replace("(", "(123, "))));

    [TestCaseSource(nameof(NormalCases))]
    [Description("16.5: \"The software may then set ADSC again, and a new conversion will be initiated on the first rising ADC clock edge\"; \"A normal conversion takes " +
                 "13 ADC clock cycles\"; \"The actual sample-and-hold takes place 1.5 ADC clock cycles after the start of a normal conversion\" (Figure 16-5, Table 16-1 " +
                 "Normal conversions 1.5, 13). A write that lands on an edge starts the conversion at the next one (the emulator's reading of \"following\")")]
    public void Normal_Conversion_Starts_At_The_Edge_After_The_Landing(int write, bool sts, bool lds, int read)
    {
        var sampled = new List<ulong>();
        var sim = Run(Program([0xC2, 0xD2], (10, W(false, ADCSRA, 16)), (write, W(sts, ADCSRA, 17)), (read, R(lds, 24, ADCSRA))), read + 10, s =>
            s.Adc.ReadChannelVolts = c => { sampled.Add(s.Cpu.EventCycle); return 1.0; });
        var start = write == 124 ? 129UL : 125UL;
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[24] & (ADIF | ADSC), Is.EqualTo(read >= (int)start + 52 ? ADIF : ADSC));
            Assert.That(sampled, Is.EqualTo(new ulong[] { 67, start + 6 }), "sample-and-hold 1.5 ADC clocks after the start");
        });
    }

    // ADEN | ADSC | ADATE with ADTS = 000 in cycle 10: the first conversion ends at 113 and the next starts there, samples
    // 2.5 ADC clocks in (123) and ends 14 clocks in (169), with ADSC high throughout
    static IEnumerable<TestCaseData> FreeRunningCases() => Ways(169);

    [TestCaseSource(nameof(FreeRunningCases))]
    [Description("16.5: \"In Free Running mode, a new conversion will be started immediately after the conversion completes, while ADSC remains high\" (Figure 16-7: " +
                 "the conversion ends after cycle 14, sample-and-hold on the falling edge of cycle 3; Table 16-1 Free Running conversion 2.5, 14)")]
    public void Free_Running_Conversion_Takes_14_Adc_Clocks(bool sts, bool lds, int read)
    {
        var sampled = new List<ulong>();
        var sim = Run(Program([0xE2], (10, W(sts, ADCSRA, 16)), (read, R(lds, 24, ADCH)), (read + 3, R(lds, 25, ADCSRA))), read + 10, s =>
            s.Adc.ReadChannelVolts = _ => { sampled.Add(s.Cpu.EventCycle); return sampled.Count == 1 ? 2.5 : 1.25; });
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[24], Is.EqualTo(read >= 169 ? 1 : 2), "ADCH: 512, then 256 from the second conversion");
            Assert.That(sim.Data[25] & ADSC, Is.EqualTo(ADSC), "ADSC remains high");
            Assert.That(sampled.Take(2), Is.EqualTo(new ulong[] { 67, 123 }));
        });
    }

    // TOV0 is set from the first overflow on; ADCSRB goes from INTF0 (clear) to TOV0 (set) in cycle 400, landing at 401:
    // the prescaler is reset three cycles later, at 404, the ADC clock rises at 406, the sample-and-hold is at 404 + 2 ADC
    // clocks (412) and the conversion ends at 404 + 13.5 clocks (458)
    static IEnumerable<TestCaseData> SourceSwitchCases() => Ways(458);

    [TestCaseSource(nameof(SourceSwitchCases))]
    [Description("16.13.4 ADTS: \"switching from a trigger source that is cleared to a trigger source that is set, will generate a positive edge on the trigger signal. " +
                 "If ADEN in ADCSRA is set, this will start a conversion\"; 16.5: \"When Auto Triggering is used, the prescaler is reset when the trigger event occurs\"; " +
                 "\"the sample-and-hold takes place two ADC clock cycles after the rising edge on the trigger source signal. Three additional CPU clock cycles are used " +
                 "for synchronization logic\" (Figure 16-6, Table 16-1 Auto Triggered conversions 2, 13.5)")]
    public void Switching_To_A_Set_Source_Triggers_From_The_Landing(bool sts, bool lds, int read)
    {
        var sampled = new List<ulong>();
        var sim = Run(Program([0xC2, 0x02, 0x01, 0xB2, 0x04],
                (6, W(false, ADCSRB, 17)), (7, W(false, TCCR0B, 18)), (10, W(false, ADCSRA, 16)), (120, W(false, ADCSRA, 19)),
                (400, W(sts, ADCSRB, 20)), (read, R(lds, 24, ADCSRA))), read + 10, s =>
            s.Adc.ReadChannelVolts = _ => { sampled.Add(s.Cpu.EventCycle); return 1.0; });
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[0x58] & 0x01, Is.EqualTo(0x01), "TOV0 set");
            Assert.That(sim.Data[24] & (ADIF | ADSC), Is.EqualTo(read >= 458 ? ADIF : ADSC));
            Assert.That(sampled, Is.EqualTo(new ulong[] { 67, 412 }));
        });
    }

    // ADTS = TOV0 with ADATE; Timer/Counter0 at clk/1 from cycle 130 overflows in a clock event at T: the prescaler is
    // reset at T + 3, the sample-and-hold is at T + 3 + 8 and the conversion ends at T + 3 + 54
    [Test]
    [Description("16.4: \"When a positive edge occurs on the selected trigger signal, the ADC prescaler is reset and a conversion is started\"; 16.5: \"the sample-and-hold " +
                 "takes place two ADC clock cycles after the rising edge on the trigger source signal. Three additional CPU clock cycles are used for synchronization " +
                 "logic\" (Table 16-1 Auto Triggered conversions 2, 13.5); Table 16-7 100: Timer/Counter0 Overflow")]
    public void Timer0_Overflow_Triggers_Three_Cycles_Later([Values] bool lds)
    {
        string Body(params (int, string)[] reads) => Program([0xC2, 0x04, 0x01, 0xB2],
            new[] { (6, W(false, ADCSRB, 17)), (10, W(false, ADCSRA, 16)), (120, W(false, ADCSRA, 19)), (130, W(false, TCCR0B, 18)) }.Concat(reads).ToArray());
        ulong Tov0(ATtinyX4Simulation s, List<ulong> at)
        {
            s.Cpu.InterruptFlagRaised += f => { if (f.FlagRegister == 0x58 && (f.FlagMask & 1) != 0) at.Add(s.Cpu.EventCycle); };
            return 0;
        }
        var probe = new List<ulong>();
        Run(Body(), 600, s => Tov0(s, probe));
        Assert.That(probe, Is.Not.Empty, "TOV0 rose");
        var t = (int)probe[0];
        foreach (var offset in new[] { -1, 0, 1 })
        {
            var raised = new List<ulong>();
            var sampled = new List<ulong>();
            var read = t + 3 + 54 + offset;
            var sim = Run(Body((read, R(lds, 24, ADCSRA))), read + 10, s =>
            {
                Tov0(s, raised);
                s.Adc.ReadChannelVolts = _ => { sampled.Add(s.Cpu.EventCycle); return 1.0; };
            });
            Assert.That(raised[0], Is.EqualTo((ulong)t), "the same overflow");
            Assert.That(sim.Data[24] & (ADIF | ADSC), Is.EqualTo(offset >= 0 ? ADIF : ADSC), $"read in {read}, TOV0 at {t}");
            Assert.That(sampled, Is.EqualTo(new ulong[] { 67, (ulong)t + 3 + 8 }));
        }
    }

    // ADEN | ADSC in cycle 10, ADEN cleared in 50 (the conversion terminated), ADEN | ADSC again in 60: the prescaler counts
    // from the landing at 61, its clock rises at 63, and the conversion, a first one again, ends at 63 + 100
    static IEnumerable<TestCaseData> ReenableCases() => Ways(163);

    [TestCaseSource(nameof(ReenableCases))]
    [Description("16.5: the prescaler \"keeps running for as long as the ADEN bit is set, and is continuously reset when ADEN is low\" (Figure 16-3: ADEN resets it); " +
                 "16.13.2 ADEN: \"Turning the ADC off while a conversion is in progress, will terminate this conversion\"; ADSC: \"The first conversion after ADSC has " +
                 "been written after the ADC has been enabled, or if ADSC is written at the same time as the ADC is enabled, will take 25 ADC clock cycles\"")]
    public void Aden_Set_Again_Restarts_The_Prescaler_At_The_Landing(bool sts, bool lds, int read)
    {
        var sim = Run(Program([0xC2, 0x02], (10, W(false, ADCSRA, 16)), (50, W(false, ADCSRA, 17)), (60, W(sts, ADCSRA, 16)), (read, R(lds, 24, ADCSRA))), read + 10);
        Assert.That(sim.Data[24] & (ADIF | ADSC), Is.EqualTo(read >= 163 ? ADIF : ADSC));
    }

    // ADEN | ADATE with ADTS = TOV0 and no conversion before: the overflow at T starts the first conversion after ADEN. It
    // takes 25 ADC clocks; the emulator starts it half an ADC clock after the prescaler reset at T + 3, as an auto triggered one
    [Test]
    [Description("16.5: \"The first conversion after the ADC is switched on (ADEN in ADCSRA is set) takes 25 ADC clock cycles in order to initialize the analog " +
                 "circuitry\"; the start: \"the prescaler is reset when the trigger event occurs ... Three additional CPU clock cycles are used for synchronization logic\"")]
    public void First_Conversion_Started_By_A_Trigger_Takes_25_Adc_Clocks([Values] bool lds)
    {
        string Body(params (int, string)[] reads) => Program([0xA2, 0x04, 0x01],
            new[] { (6, W(false, ADCSRB, 17)), (10, W(false, ADCSRA, 16)), (20, W(false, TCCR0B, 18)) }.Concat(reads).ToArray());
        void Tov0(ATtinyX4Simulation s, List<ulong> at) =>
            s.Cpu.InterruptFlagRaised += f => { if (f.FlagRegister == 0x58 && (f.FlagMask & 1) != 0) at.Add(s.Cpu.EventCycle); };
        var probe = new List<ulong>();
        Run(Body(), 400, s => Tov0(s, probe));
        Assert.That(probe, Is.Not.Empty, "TOV0 rose");
        var t = (int)probe[0];
        foreach (var offset in new[] { -1, 0, 1 })
        {
            var raised = new List<ulong>();
            var sampled = new List<ulong>();
            var read = t + 5 + 100 + offset;
            var sim = Run(Body((read, R(lds, 24, ADCSRA))), read + 10, s =>
            {
                Tov0(s, raised);
                s.Adc.ReadChannelVolts = _ => { sampled.Add(s.Cpu.EventCycle); return 1.0; };
            });
            Assert.That(raised[0], Is.EqualTo((ulong)t), "the same overflow");
            Assert.That(sim.Data[24] & (ADIF | ADSC), Is.EqualTo(offset >= 0 ? ADIF : ADSC), $"read in {read}, TOV0 at {t}");
            Assert.That(sampled, Is.EqualTo(new ulong[] { (ulong)t + 5 + 54 }), "sample-and-hold 13.5 ADC clocks after the start");
        }
    }

    // After a first conversion, ADEN | ADSC | ADATE with ADTS = 000 in cycle 120 lands at 121, an edge: the conversion that
    // starts free running begins at 125 and is timed as a normal one (sample 131, end 177); the next, started by the
    // completion, is a free running one (sample 187, end 233)
    [Test]
    [Description("16.4: in Free Running mode \"The first conversion must be started by writing a logical one to the ADSC bit\"; Table 16-1 has \"Normal conversions " +
                 "1.5, 13\" and \"Free Running conversion 2.5, 14\" and does not say which row that first conversion is: the emulator times it as a normal one")]
    public void The_Adsc_Conversion_That_Starts_Free_Running_Is_Timed_As_A_Normal_One([Values] bool lds)
    {
        var sampled = new List<ulong>();
        int Read(int read) => Run(Program([0xC2, 0xF2], (10, W(false, ADCSRA, 16)), (120, W(false, ADCSRA, 17)), (read, R(lds, 24, ADCSRA))), 250, s =>
        {
            sampled.Clear();
            s.Adc.ReadChannelVolts = _ => { sampled.Add(s.Cpu.EventCycle); return 1.0; };
        }).Data[24] & ADIF;
        Assert.That(new[] { 176, 177 }.Select(Read), Is.EqualTo(new[] { 0, ADIF }));
        Assert.That(sampled, Is.EqualTo(new ulong[] { 67, 131, 187, 243 }));
    }

    // ADSC in cycle 120 lands at 121, an edge, so the conversion starts at 125. REFS1 written landing at 124 (before the
    // start) belongs to this conversion, which takes 25 clocks and ends at 225; landing at 125 (the start edge) belongs
    // to the next: this one ends at 177, and the one after, started by ADSC landing at 191 (edge 193), takes 25 clocks
    [Test]
    [Description("16.13.1 REFS: \"If these bits are changed during a conversion, the change will not go in effect until this conversion is complete (ADIF in ADCSR is " +
                 "set). Also note, that when these bits are changed, the next conversion will take 25 ADC clock cycles\"; 16.6: \"The channel and reference selection " +
                 "is continuously updated until a conversion is started\"")]
    public void Refs_Change_Extends_The_Conversion_It_Reaches([Values(123, 124)] int write, [Values] bool sts, [Values] bool lds)
    {
        // ADIF read in each cycle by a program of its own; with a third ADSC landing at 191 when asked
        int Adif(int read, bool third) => Run(Program([0xC2, 0xD2, 0x80],
            new[] { (10, W(false, ADCSRA, 16)), (120, W(false, ADCSRA, 17)), (write, W(sts, ADMUX, 18)), (read, R(lds, 24, ADCSRA)) }
                .Concat(third ? new[] { (190, W(false, ADCSRA, 17)) } : []).ToArray()), read + 10).Data[24] & ADIF;
        if (write == 123)
            Assert.That(new[] { 177, 224, 225 }.Select(r => Adif(r, false)), Is.EqualTo(new[] { 0, 0, ADIF }), "25 clocks: ends at 225");
        else
        {
            Assert.That(new[] { 176, 177 }.Select(r => Adif(r, false)), Is.EqualTo(new[] { 0, ADIF }), "13 clocks: ends at 177");
            Assert.That(new[] { 245, 292, 293 }.Select(r => Adif(r, true)), Is.EqualTo(new[] { 0, 0, ADIF }), "the next: 25 clocks from 193");
        }
    }

    [Test]
    [Description("16.6: \"The channel and reference selection is continuously updated until a conversion is started. Once the conversion starts, the channel and " +
                 "reference selection is locked\": ADC1 written landing at 124 is taken by the conversion that starts at 125, landing at 125 it is not")]
    public void Channel_Written_Up_To_The_Start_Edge([Values(123, 124)] int write, [Values] bool sts)
    {
        var sim = Run(Program([0xC2, 0xD2, 0x01], (10, W(false, ADCSRA, 16)), (120, W(false, ADCSRA, 17)), (write, W(sts, ADMUX, 18)), (178, R(false, 24, ADCH))),
            190, s => { s.Adc.ChannelValues[0] = 2.5; s.Adc.ChannelValues[1] = 1.25; });
        Assert.That(sim.Data[24], Is.EqualTo(write == 123 ? 1 : 2), write == 123 ? "ADC1, 256" : "ADC0, 512");
    }

    [Test]
    [Description("16.6: \"Continuous updating resumes in the last ADC clock cycle before the conversion completes\"; 16.6.1: in Free Running mode \"Since the next " +
                 "conversion has already started automatically, the next result will reflect the previous channel selection. Subsequent conversions will reflect " +
                 "the new channel selection\". Free running from cycle 10: conversions end at 113, 169 and 225")]
    public void Free_Running_Takes_A_Channel_Written_Before_The_Completion([Values(100, 112, 113)] int write, [Values] bool sts)
    {
        var sim = Run(Program([0xE2, 0x01], (10, W(false, ADCSRA, 16)), (write, W(sts, ADMUX, 17)), (170, R(false, 24, ADCH)), (226, R(false, 25, ADCH))),
            240, s => { s.Adc.ChannelValues[0] = 2.5; s.Adc.ChannelValues[1] = 1.25; });
        Assert.That((sim.Data[24], sim.Data[25]), Is.EqualTo(write < 113 ? (1, 1) : (2, 1)),
            write < 113 ? "the next conversion takes ADC1" : "a write landing after the completion reaches the one after");
    }

    [Test]
    [Description("16.3: \"Once ADCL is read, ADC access to data registers is blocked. This means that if ADCL has been read, and a conversion completes before ADCH is " +
                 "read, neither register is updated and the result from the conversion is lost\"; \"the interrupt will trigger even if the result is lost\". The " +
                 "conversion completes at the start of 113: ADCL read in 113 has the result, one read in 112 blocks it")]
    public void Adcl_Read_Against_The_Completion([Values(112, 113)] int read, [Values] bool lds)
    {
        var sim = Run(Program([0xC2], (10, W(false, ADCSRA, 16)), (read, R(lds, 24, ADCL)), (116, R(false, 25, ADCH)), (117, R(false, 26, ADCSRA))), 130,
            s => s.Adc.ChannelValues[0] = 1.3);   // 266.24 LSB: 0x10A
        Assert.Multiple(() =>
        {
            Assert.That((sim.Data[24], sim.Data[25]), Is.EqualTo(read == 113 ? (0x0A, 0x01) : (0x00, 0x00)));
            Assert.That(sim.Data[26] & ADIF, Is.EqualTo(ADIF), "ADIF set either way");
        });
    }

    [Test]
    [Description("16.13.2 ADIF: \"This bit is set when an ADC conversion completes ... ADIF is cleared by writing a logical one to the flag\": a one written landing at " +
                 "the completion (written in 112) comes first and the flag ends up set; written in 113 it clears the flag")]
    public void Adif_Written_Against_The_Completion([Values(112, 113)] int write, [Values] bool sts)
    {
        var sim = Run(Program([0xC2, 0x92], (10, W(false, ADCSRA, 16)), (write, W(sts, ADCSRA, 17)), (116, R(false, 24, ADCSRA))), 130);
        Assert.That(sim.Data[24] & ADIF, Is.EqualTo(write == 112 ? ADIF : 0));
    }

    [Test]
    [Description("16.13.2 ADEN: \"Turning the ADC off while a conversion is in progress, will terminate this conversion\": ADEN cleared landing at the completion " +
                 "(written in 112) terminates it; written in 113 it comes after the completion, whose result and ADIF stay")]
    public void Aden_Cleared_Against_The_Completion([Values(112, 113)] int write, [Values] bool sts)
    {
        var sim = Run(Program([0xC2, 0x02], (10, W(false, ADCSRA, 16)), (write, W(sts, ADCSRA, 17)), (116, R(false, 24, ADCSRA)), (117, R(false, 25, ADCH))), 130,
            s => s.Adc.ChannelValues[0] = 2.5);
        Assert.That((sim.Data[24] & (ADIF | ADSC), (int)sim.Data[25]), Is.EqualTo(write == 112 ? (0, 0) : (ADIF, 2)));
    }

    // ADEN with clk/4 in cycle 6 lands at 7: the ADC clock rises at 9 + 4k. SLEEP in cycle 12 enters the mode at 13, an
    // edge, and the conversion starts at 17; SLEEP in 11 enters it at 12 and the conversion starts at 13. 25 clocks each
    [Test]
    [Description("7.1.1 Idle Mode and 7.1.2 ADC Noise Reduction Mode: \"If the ADC is enabled, a conversion starts automatically when this mode is entered\"; 16.7: " +
                 "\"The ADC will start a conversion once the CPU has been halted\"; timed as one started by ADSC, from the first rising edge after the mode is entered")]
    public void Sleep_Entry_Starts_At_The_Next_Edge([Values(11, 12)] int sleep, [Values(0x20, 0x28)] int mcucr)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(Program([0x82, mcucr], (6, W(false, ADCSRA, 16)), (7, W(false, MCUCR, 17)), (sleep, "sleep")));
        sim.RunCycles(sleep + 1);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        var first = -1;
        for (var cycle = sleep + 1; cycle < 140 && first < 0; cycle++)
        {
            if ((sim.Cpu.Mmio.Data[0x26] & ADIF) != 0) first = cycle;
            sim.RunCycles(1);
        }
        Assert.That(first, Is.EqualTo(sleep == 12 ? 117 : 113));
    }

    [Test]
    [Description("16.13.2 ADIF: \"ADIF is cleared by hardware when executing the corresponding interrupt handling vector\"; Table 9-1: ADC Conversion Complete is " +
                 "vector 14 at 0x000D")]
    public void The_Vector_Clears_Adif()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
                rjmp main
            .org 0x1A
                in   r24, 0x06
                inc  r25
                reti
            main:
                ldi  r16, 0xCA      ; ADEN | ADSC | ADIE, clk/4
                sei
                out  0x06, r16
            hang:
                rjmp hang
            ");
        sim.RunCycles(200);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[25], Is.EqualTo(1), "the handler ran once");
            Assert.That(sim.Data[24] & (ADIF | 0x80), Is.EqualTo(0x80), "ADIF already clear in the handler");
            Assert.That(sim.Data[0x26] & ADIF, Is.Zero);
        });
    }
}
