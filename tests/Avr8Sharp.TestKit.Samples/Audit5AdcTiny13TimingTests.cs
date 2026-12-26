using System.Text;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth audit, ATtiny13A (DS40002307A) chapter 14: every cycle count of the ADC pinned with firmware on the ATtiny13
/// preset. The write is made by OUT in its only cycle and by STS in its second, the read by IN in its only cycle and by
/// LDS in its second ("The internal data SRAM access is performed in two clkCPU cycles"), at the cycle before, the
/// cycle of and the cycle after what the statement gives. A write in cycle W lands at the start of W + 1; a clock
/// event dated T is served before an access made in cycle T. The first instruction runs in cycle 0.
/// </summary>
[TestFixture]
public class Audit5AdcTiny13TimingTests
{
    const int ADCSRB = 0x03, ADCL = 0x04, ADCH = 0x05, ADCSRA = 0x06, ADMUX = 0x07, MCUCR = 0x35, TCCR0B = 0x33;

    // Builds a program whose cycles are counted: each register access is placed on the cycle it is made in
    sealed class Prog
    {
        readonly StringBuilder _s = new();
        public int T;

        public Prog Op(string text, int cycles)
        {
            _s.AppendLine(text);
            T += cycles;
            return this;
        }

        public Prog Ldi(int r, int v) => Op($"ldi r{r}, 0x{v:X2}", 1);

        public Prog Pad(int to)
        {
            Assert.That(T, Is.LessThanOrEqualTo(to), "the program overruns the cycle it must reach");
            while (T < to) Op("nop", 1);
            return this;
        }

        public Prog Write(int io, int r, bool sts, int at) =>
            Pad(at - (sts ? 1 : 0)).Op(sts ? $"sts 0x{io + 0x20:X2}, r{r}" : $"out 0x{io:X2}, r{r}", sts ? 2 : 1);

        public Prog Read(int io, int r, bool lds, int at) =>
            Pad(at - (lds ? 1 : 0)).Op(lds ? $"lds r{r}, 0x{io + 0x20:X2}" : $"in r{r}, 0x{io:X2}", lds ? 2 : 1);

        public string Text => _s + "break\n";
    }

    static ATtiny13Simulation Run(Prog p, Action<ATtiny13Simulation>? setup = null)
    {
        var sim = new ATtiny13Simulation();
        setup?.Invoke(sim);
        sim.WithAsm(p.Text);
        sim.RunCycles(p.T + 8);
        return sim;
    }

    static IEnumerable<TestCaseData> Ways(string what, params (int Read, int Expected)[] reads)
    {
        foreach (var sts in new[] { false, true })
        foreach (var lds in new[] { false, true })
        foreach (var (read, expected) in reads)
            yield return new TestCaseData(sts, lds, read, expected).SetName($"{what}: {(sts ? "STS" : "OUT")} then {(lds ? "LDS" : "IN")} in cycle {read}");
    }

    // ---------------------------------------------------------------- 14.5 the first conversion, from ADEN

    // ADEN | ADSC with clk/4 written in cycle 4: the prescaler counts from the landing, 5; its clock first rises half a
    // period later (Figure 14-6 and Table 14-1: the auto triggered conversion, which starts with a prescaler reset, samples
    // at 2 and ends at 13.5 against 1.5 and 13), at 7; the conversion starts there and ends 25 ADC clocks later, at 107
    static IEnumerable<TestCaseData> FirstConversionAdcsra() => Ways("ADCSRA", (106, 0xC2), (107, 0x92), (108, 0x92));
    static IEnumerable<TestCaseData> FirstConversionAdcl() => Ways("ADCL", (106, 0x00), (107, 0xCD), (108, 0xCD));

    [TestCaseSource(nameof(FirstConversionAdcsra))]
    [Description("14.5: \"The prescaler starts counting from the moment the ADC is switched on by setting the ADEN bit\"; \"the conversion starts at the following rising edge of the ADC clock cycle\"; " +
                 "\"The first conversion after the ADC is switched on (ADEN in ADCSRA is set) takes 25 ADC clock cycles\"; \"When a conversion is complete, the result is written to the ADC Data Registers, and ADIF is set. " +
                 "In Single Conversion mode, ADSC is cleared simultaneously.\" Figure 14-6 / Table 14-1: the ADC clock rises half a period after the prescaler reset")]
    public void First_Conversion_Ends_25_Clocks_After_The_First_Edge(bool sts, bool lds, int read, int expected)
    {
        var p = new Prog().Ldi(16, 0xC2).Write(ADCSRA, 16, sts, 4).Read(ADCSRA, 20, lds, read);
        Assert.That(Run(p, s => s.Adc.ChannelValues[0] = 1.0).Data[20], Is.EqualTo(expected));
    }

    [TestCaseSource(nameof(FirstConversionAdcl))]
    [Description("14.5: \"When a conversion is complete, the result is written to the ADC Data Registers, and ADIF is set\": 1.0 V of 5 V is 205, 0xCD, in ADCL from the cycle ADIF is set")]
    public void First_Conversion_Result_Arrives_With_Adif(bool sts, bool lds, int read, int expected)
    {
        var p = new Prog().Ldi(16, 0xC2).Write(ADCSRA, 16, sts, 4).Read(ADCL, 20, lds, read);
        Assert.That(Run(p, s => s.Adc.ChannelValues[0] = 1.0).Data[20], Is.EqualTo(expected));
    }

    [TestCase(false)]
    [TestCase(true)]
    [Description("14.5 Table 14-1 and Figure 14-4: the first conversion samples 13.5 ADC clocks after its start (the edge at 7, clk/4): at 61")]
    public void First_Conversion_Samples_At_13_5(bool sts)
    {
        var sampled = new List<ulong>();
        var p = new Prog().Ldi(16, 0xC2).Write(ADCSRA, 16, sts, 4).Pad(120);
        Run(p, s => s.Adc.ReadChannelVolts = _ => { sampled.Add(s.Cpu.EventCycle); return 1.0; });
        Assert.That(sampled, Is.EqualTo(new ulong[] { 61 }));
    }

    // ADEN with clk/4 by OUT in cycle 1: the prescaler from 2, edges at 4, 8, 12. ADSC lands at W + 1 and the conversion
    // starts at the first edge after it: 8 for W = 6, 12 for W = 7 (an edge on the landing is not "following", the
    // choice) and W = 8; 25 clocks later ADIF is set
    static IEnumerable<TestCaseData> StartEdgeCases()
    {
        foreach (var (w, end) in new[] { (6, 108), (7, 112), (8, 112) })
        foreach (var sts in new[] { false, true })
        foreach (var lds in new[] { false, true })
        foreach (var off in new[] { -1, 0 })
            yield return new TestCaseData(w, sts, lds, end + off, off == 0 ? 0x10 : 0)
                .SetName($"ADSC in cycle {w}: {(sts ? "STS" : "OUT")} then {(lds ? "LDS" : "IN")} in cycle {end + off}");
    }

    [TestCaseSource(nameof(StartEdgeCases))]
    [Description("14.5: \"When initiating a single ended conversion by setting the ADSC bit in ADCSRA, the conversion starts at the following rising edge of the ADC clock cycle\"; " +
                 "14.12.2 ADSC: \"The first conversion after ADSC has been written after the ADC has been enabled ... will take 25 ADC clock cycles\"")]
    public void Adsc_After_Aden_Starts_At_The_Following_Edge(int w, bool sts, bool lds, int read, int adif)
    {
        var p = new Prog().Ldi(16, 0x82).Write(ADCSRA, 16, false, 1).Ldi(17, 0xC2).Write(ADCSRA, 17, sts, w).Read(ADCSRA, 20, lds, read);
        Assert.That(Run(p).Data[20] & 0x10, Is.EqualTo(adif));
    }

    // ---------------------------------------------------------------- 14.5 normal conversions

    // The first conversion of First_Conversion ends at 107; ADSC | ADIF again lands at 110, the edges are at 7 + 4k, so the
    // next starts at 111 and ends 13 ADC clocks later, at 163, having sampled at 1.5, at 117
    static IEnumerable<TestCaseData> NormalCases() => Ways("ADCSRA", (162, 0xC2), (163, 0x92), (164, 0x92));

    [TestCaseSource(nameof(NormalCases))]
    [Description("14.5: \"A normal conversion takes 13 ADC clock cycles\"; \"The software may then set ADSC again, and a new conversion will be initiated on the first rising ADC clock edge.\"")]
    public void Normal_Conversion_Takes_13_Clocks(bool sts, bool lds, int read, int expected)
    {
        var p = new Prog().Ldi(16, 0xC2).Write(ADCSRA, 16, false, 4).Ldi(17, 0xD2).Write(ADCSRA, 17, sts, 109).Read(ADCSRA, 20, lds, read);
        Assert.That(Run(p).Data[20], Is.EqualTo(expected));
    }

    [TestCase(false)]
    [TestCase(true)]
    [Description("14.5: \"The actual sample-and-hold takes place 1.5 ADC clock cycles after the start of a normal conversion\"; Table 14-1, Figure 14-5")]
    public void Normal_Conversion_Samples_At_1_5(bool sts)
    {
        var sampled = new List<ulong>();
        var p = new Prog().Ldi(16, 0xC2).Write(ADCSRA, 16, false, 4).Ldi(17, 0xD2).Write(ADCSRA, 17, sts, 109).Pad(170);
        Run(p, s => s.Adc.ReadChannelVolts = _ => { sampled.Add(s.Cpu.EventCycle); return 1.0; });
        Assert.That(sampled, Is.EqualTo(new ulong[] { 61, 117 }));
    }

    // ---------------------------------------------------------------- 7.4.1 the ADC turned off and on

    // After the first conversion (107), ADEN off (and ADIF cleared) by OUT in 110 and ADEN | ADSC in 112: the prescaler from 113, the first edge
    // at 115, and an extended conversion of 25 clocks ends at 215 (a normal one would end at 167)
    static IEnumerable<TestCaseData> OffAndOnCases() => Ways("ADCSRA", (167, 0xC2), (214, 0xC2), (215, 0x92), (216, 0x92));

    [TestCaseSource(nameof(OffAndOnCases))]
    [Description("7.4.1: \"When the ADC is turned off and on again, the next conversion will be an extended conversion.\"")]
    public void Off_And_On_Again_Gives_An_Extended_Conversion(bool sts, bool lds, int read, int expected)
    {
        var p = new Prog().Ldi(16, 0xC2).Write(ADCSRA, 16, false, 4).Ldi(17, 0x12).Write(ADCSRA, 17, false, 110)
            .Write(ADCSRA, 16, sts, 112).Read(ADCSRA, 20, lds, read);
        Assert.That(Run(p).Data[20], Is.EqualTo(expected));
    }

    // ---------------------------------------------------------------- 14.5 auto triggering

    // ACI rises in the first cycles (the comparator's inputs set before the run). A first conversion by ADSC in cycle 1
    // ends at 104; ADEN | ADATE | ADIF in 110; ADTS = 001 written in 120 switches to the set ACI, a positive edge on the
    // landing, 121: the prescaler is reset 3 cycles later, 124, the sample-and-hold is 2 ADC clocks after, 132, and the
    // conversion ends 13.5 ADC clocks after the reset, 178
    static IEnumerable<TestCaseData> AutoCases() => Ways("ADCSRA", (177, 0xE2), (178, 0xB2), (179, 0xB2));

    static Prog AutoProgram(bool sts) =>
        new Prog().Ldi(16, 0xC2).Write(ADCSRA, 16, false, 1).Ldi(17, 0xB2).Write(ADCSRA, 17, false, 110).Ldi(18, 0x01).Write(ADCSRB, 18, sts, 120);

    static void ComparatorRises(ATtiny13Simulation s)
    {
        s.Comparator.Ain1Volts = 1.0;
        s.Comparator.Ain0Volts = 2.0;
    }

    [TestCaseSource(nameof(AutoCases))]
    [Description("14.5: \"When Auto Triggering is used, the prescaler is reset when the trigger event occurs ... Three additional CPU clock cycles are used for synchronization logic.\" " +
                 "Table 14-1: Auto Triggered conversions, conversion time 13.5; 14.12.4: \"switching from a trigger source that is cleared to a trigger source that is set, will generate a positive edge\"")]
    public void Auto_Triggered_Conversion_Ends_3_Cycles_And_13_5_Clocks_After_The_Edge(bool sts, bool lds, int read, int expected)
    {
        var sim = Run(AutoProgram(sts).Read(ADCSRA, 20, lds, read), ComparatorRises);
        Assert.That(sim.Data[0x28] & 0x10, Is.EqualTo(0x10), "ACI set");
        Assert.That(sim.Data[20], Is.EqualTo(expected));
    }

    [TestCase(false)]
    [TestCase(true)]
    [Description("14.5: \"the sample-and-hold takes place two ADC clock cycles after the rising edge on the trigger source signal. Three additional CPU clock cycles are used for synchronization logic.\" Table 14-1: 2")]
    public void Auto_Triggered_Conversion_Samples_3_Cycles_And_2_Clocks_After_The_Edge(bool sts)
    {
        var sampled = new List<ulong>();
        Run(AutoProgram(sts).Pad(190), s => { ComparatorRises(s); s.Adc.ReadChannelVolts = _ => { sampled.Add(s.Cpu.EventCycle); return 1.0; }; });
        Assert.That(sampled, Is.EqualTo(new ulong[] { 4 + 54, 132 }));
    }

    [Test(Description = "14.5: the trigger event is the rising edge of the selected flag where a clock event raises it (TOV0, ADTS = 100): the sample-and-hold 3 cycles and 2 ADC clocks, " +
                        "the end 3 cycles and 13.5 ADC clocks after the cycle the flag rises in")]
    public void Auto_Trigger_By_A_Timer_Flag_Counts_From_Its_Cycle()
    {
        ulong trigger = 0, done = 0;
        var sampled = new List<ulong>();
        // first conversion by ADSC (ends at 104), then ADTS = 100, ADEN | ADATE | ADIF, and Timer0 on clk/1
        var p = new Prog().Ldi(16, 0xC2).Write(ADCSRA, 16, false, 1).Ldi(17, 0x04).Write(ADCSRB, 17, false, 110)
            .Ldi(18, 0xB2).Write(ADCSRA, 18, false, 112).Ldi(19, 0x01).Write(TCCR0B, 19, false, 114).Pad(500);
        Run(p, s =>
        {
            s.Adc.ReadChannelVolts = _ => { sampled.Add(s.Cpu.EventCycle); return 1.0; };
            var before = s.Cpu.InterruptFlagRaised;
            s.Cpu.InterruptFlagRaised = f =>
            {
                if (f.FlagRegister == 0x58 && (f.FlagMask & 0x02) != 0 && trigger == 0) trigger = s.Cpu.EventCycle;
                if (f.FlagRegister == 0x26 && trigger != 0 && done == 0) done = s.Cpu.EventCycle;
                before?.Invoke(f);
            };
        });
        Assert.That(trigger, Is.GreaterThan(114UL), "TOV0 rose");
        Assert.That((sampled.Count, (long)sampled[1] - (long)trigger, (long)done - (long)trigger), Is.EqualTo((2, 3 + 8, 3 + 54)));
    }

    // ADEN | ADATE in cycle 1 (the prescaler from 2), ADTS = 001 with ACI set in 10: the edge on 11, the reset at 14, the first
    // rising edge at 16; the first conversion after ADEN is the extended one, 25 clocks: ADIF at 116, the sample at 16 + 54
    static IEnumerable<TestCaseData> FirstAutoCases() => Ways("ADCSRA", (115, 0xE2), (116, 0xB2));

    [TestCaseSource(nameof(FirstAutoCases))]
    [Description("14.5: \"The first conversion after the ADC is switched on (ADEN in ADCSRA is set) takes 25 ADC clock cycles\", also when auto triggered (Table 14-1 has no row for it: choice, 3 cycles + half a clock + 25 clocks)")]
    public void First_Auto_Triggered_Conversion_Is_Extended(bool sts, bool lds, int read, int expected)
    {
        var sampled = new List<ulong>();
        var p = new Prog().Ldi(16, 0xA2).Write(ADCSRA, 16, false, 1).Ldi(17, 0x01).Write(ADCSRB, 17, sts, 10).Read(ADCSRA, 20, lds, read);
        var sim = Run(p, s => { ComparatorRises(s); s.Adc.ReadChannelVolts = _ => { sampled.Add(s.Cpu.EventCycle); return 1.0; }; });
        Assert.That((sim.Data[20], sampled.FirstOrDefault()), Is.EqualTo(((byte)expected, 70UL)));
    }

    // ---------------------------------------------------------------- 14.5 free running

    // ADEN | ADSC | ADATE with ADTS = 000 in cycle 4: the first conversion ends at 107, the next starts there, samples at
    // 113 and ends at 159; ADIF cleared by a one in 130 (ADSC written with it starts nothing)
    static IEnumerable<TestCaseData> FreeRunningCases() =>
        Ways("ADCSRA", (106, 0xE2), (107, 0xF2), (108, 0xF2), (158, 0xE2), (159, 0xF2), (160, 0xF2));

    [TestCaseSource(nameof(FreeRunningCases))]
    [Description("14.5: \"In Free Running mode, a new conversion will be started immediately after the conversion completes, while ADSC remains high.\" Figure 14-7: 13 clocks")]
    public void Free_Running_Restarts_At_The_Completion(bool sts, bool lds, int read, int expected)
    {
        var p = new Prog().Ldi(16, 0xE2).Ldi(17, 0xF2).Write(ADCSRA, 16, sts, 4);
        if (read > 130) p.Write(ADCSRA, 17, false, 130);
        Assert.That(Run(p.Read(ADCSRA, 20, lds, read)).Data[20], Is.EqualTo(expected));
    }

    [TestCase(false)]
    [TestCase(true)]
    [Description("14.5 Figure 14-7: in Free Running mode the next conversion samples 1.5 ADC clocks after the previous completes, every 13 clocks")]
    public void Free_Running_Samples(bool sts)
    {
        var sampled = new List<ulong>();
        var p = new Prog().Ldi(16, 0xE2).Write(ADCSRA, 16, sts, 4).Pad(200);
        Run(p, s => s.Adc.ReadChannelVolts = _ => { sampled.Add(s.Cpu.EventCycle); return 1.0; });
        Assert.That(sampled, Is.EqualTo(new ulong[] { 61, 113, 165 }));
    }

    // ---------------------------------------------------------------- 7.1 / 14.7 entering sleep

    // ADEN with clk/2 by OUT in cycle 1: the prescaler from 2, edges at 3, 5, 7 ... MCUCR = SE in 3, SLEEP in s: the mode is
    // entered at s + 1 and the conversion starts at the first edge after it (an edge on s + 1 is not "following", the
    // choice): 7 for s = 4 and 5, 9 for s = 6; a first conversion of 25 clocks
    [TestCase(4, 57)]
    [TestCase(5, 57)]
    [TestCase(6, 59)]
    [Description("7.1.1 Idle Mode: \"If the ADC is enabled, a conversion starts automatically when this mode is entered.\" 14.7: \"The ADC will start a conversion once the CPU has been halted.\"")]
    public void Sleep_Entry_Starts_At_The_Next_Edge(int sleepAt, int adifAt)
    {
        var p = new Prog().Ldi(16, 0x81).Write(ADCSRA, 16, false, 1).Ldi(17, 0x20).Write(MCUCR, 17, false, 3).Pad(sleepAt).Op("sleep", 1);
        var sim = new ATtiny13Simulation();
        sim.WithAsm(p.Text);
        sim.RunCycles(sleepAt + 1);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        var at = -1;
        for (var cycle = sleepAt + 1; cycle < 80 && at < 0; cycle++)
        {
            if ((sim.Cpu.Mmio.Data[0x26] & 0x10) != 0) at = cycle;
            sim.RunCycles(1);
        }
        Assert.That(at, Is.EqualTo(adifAt));
    }

    // ---------------------------------------------------------------- at once: ADLAR, the ADCL / ADCH lock, ADEN off, ADIF

    // 205 = 0x0CD present from 107; ADLAR written in 120: ADCH reads 0x00 in 118 and 0x33 from the landing
    static IEnumerable<TestCaseData> AdlarCases()
    {
        foreach (var sts in new[] { false, true })
        {
            yield return new TestCaseData(sts, false, 118, 0x00).SetName($"ADLAR {(sts ? "STS" : "OUT")} then IN in cycle 118");
            yield return new TestCaseData(sts, false, 121, 0x33).SetName($"ADLAR {(sts ? "STS" : "OUT")} then IN in cycle 121");
            yield return new TestCaseData(sts, true, 118, 0x00).SetName($"ADLAR {(sts ? "STS" : "OUT")} then LDS in cycle 118");
            yield return new TestCaseData(sts, true, 122, 0x33).SetName($"ADLAR {(sts ? "STS" : "OUT")} then LDS in cycle 122");
        }
    }

    [TestCaseSource(nameof(AdlarCases))]
    [Description("14.12.1 ADLAR: \"Changing the ADLAR bit will affect the ADC Data Register immediately, regardless of any ongoing conversions.\"")]
    public void Adlar_Rearranges_From_The_Landing(bool sts, bool lds, int read, int expected)
    {
        var p = new Prog().Ldi(16, 0xC2).Ldi(17, 0x20).Write(ADCSRA, 16, false, 4);
        if (read < 120) p.Read(ADCH, 20, lds, read).Write(ADMUX, 17, sts, 120);
        else p.Write(ADMUX, 17, sts, 120).Read(ADCH, 20, lds, read);
        Assert.That(Run(p, s => s.Adc.ChannelValues[0] = 1.0).Data[20], Is.EqualTo(expected));
    }

    // First result 205 (0xCD) at 107, the second, of 2.0 V, 410 (0x19A) at 163 (ADSC | ADIF in 109)
    static void TwoResults(ATtiny13Simulation s)
    {
        var n = 0;
        s.Adc.ReadChannelVolts = _ => n++ == 0 ? 1.0 : 2.0;
    }

    static Prog TwoConversions() => new Prog().Ldi(16, 0xC2).Ldi(17, 0xD2).Write(ADCSRA, 16, false, 4).Write(ADCSRA, 17, false, 109);

    static IEnumerable<TestCaseData> AdclLockCases()
    {
        foreach (var lds in new[] { false, true })
        {
            yield return new TestCaseData(lds, 162, 0xCD).SetName($"ADCL by {(lds ? "LDS" : "IN")} in cycle 162, before the completion: the result is lost");
            yield return new TestCaseData(lds, 163, 0x9A).SetName($"ADCL by {(lds ? "LDS" : "IN")} in cycle 163, of the completion: the result is read");
        }
    }

    [TestCaseSource(nameof(AdclLockCases))]
    [Description("14.3: \"Once ADCL is read, ADC access to data registers is blocked. This means that if ADCL has been read, and a conversion completes before ADCH is read, neither register is updated and the result from the conversion is lost.\"")]
    public void Adcl_Read_Locks_From_Its_Cycle(bool lds, int read, int expected)
    {
        var p = TwoConversions().Read(ADCL, 20, lds, read).Read(ADCL, 21, false, 200);
        Assert.That(Run(p, TwoResults).Data[21], Is.EqualTo(expected));
    }

    static IEnumerable<TestCaseData> AdchUnlockCases()
    {
        foreach (var lds in new[] { false, true })
        {
            yield return new TestCaseData(lds, 162, 0x9A).SetName($"ADCH by {(lds ? "LDS" : "IN")} in cycle 162, before the completion: the result arrives");
            yield return new TestCaseData(lds, 163, 0xCD).SetName($"ADCH by {(lds ? "LDS" : "IN")} in cycle 163, of the completion: the result is lost");
        }
    }

    [TestCaseSource(nameof(AdchUnlockCases))]
    [Description("14.3: \"When ADCH is read, ADC access to the ADCH and ADCL Registers is re-enabled.\" ADCL read in 150 locks; the completion is at 163")]
    public void Adch_Read_Unlocks_From_Its_Cycle(bool lds, int read, int expected)
    {
        var p = TwoConversions().Read(ADCL, 20, false, 150).Read(ADCH, 22, lds, read).Read(ADCL, 21, false, 200);
        Assert.That(Run(p, TwoResults).Data[21], Is.EqualTo(expected));
    }

    // The first conversion ends at 107. ADEN cleared in 106 lands with the completion and is first: the conversion is
    // terminated; cleared in 107, after the completion was served, ADIF stays
    [TestCase(false, 106, 0x02)]
    [TestCase(true, 106, 0x02)]
    [TestCase(false, 107, 0x12)]
    [TestCase(true, 107, 0x12)]
    [Description("14.12.2 ADEN: \"Turning the ADC off while a conversion is in progress, will terminate this conversion.\"")]
    public void Aden_Off_Terminates_Up_To_The_Completion(bool sts, int w, int expected)
    {
        var p = new Prog().Ldi(16, 0xC2).Ldi(17, 0x02).Write(ADCSRA, 16, false, 4).Write(ADCSRA, 17, sts, w).Read(ADCSRA, 20, false, 115);
        Assert.That(Run(p).Data[20], Is.EqualTo(expected));
    }

    // ADIF written one in 106 lands with the completion and is first: ADIF ends up set; in 107 it clears the flag just set
    [TestCase(false, 106, 0x92)]
    [TestCase(true, 106, 0x92)]
    [TestCase(false, 107, 0x82)]
    [TestCase(true, 107, 0x82)]
    [Description("14.12.2 ADIF: \"ADIF is cleared by writing a logical one to the flag\"; \"This bit is set when an ADC conversion completes\"")]
    public void Adif_Cleared_By_A_One_Up_To_The_Completion(bool sts, int w, int expected)
    {
        var p = new Prog().Ldi(16, 0xC2).Ldi(17, 0x92).Write(ADCSRA, 16, false, 4).Write(ADCSRA, 17, sts, w).Read(ADCSRA, 20, false, 115);
        Assert.That(Run(p).Data[20], Is.EqualTo(expected));
    }

    // ---------------------------------------------------------------- 14.6 the selection before the start edge

    // ADEN | ADSC with clk/4 by OUT in 2: the prescaler from 3, edges at 5, 9; the conversion starts at 5. ADMUX = 01 written
    // in w lands at w + 1: before the start edge it is taken (w = 3), on it (w = 4, the choice) and after it (w = 5) not
    [TestCase(false, 3, 1)]
    [TestCase(false, 4, 0)]
    [TestCase(true, 4, 0)]
    [TestCase(false, 5, 0)]
    [TestCase(true, 5, 0)]
    [Description("14.6: \"The channel and reference selection is continuously updated until a conversion is started. Once the conversion starts, the channel and reference selection is locked\"")]
    public void Selection_Locks_At_The_Start_Edge(bool sts, int w, int channel)
    {
        var channels = new List<int>();
        var p = new Prog().Ldi(16, 0xC2).Ldi(17, 0x01).Write(ADCSRA, 16, false, 2).Write(ADMUX, 17, sts, w).Pad(120);
        Run(p, s => s.Adc.ReadChannelVolts = ch => { channels.Add(ch); return 1.0; });
        Assert.That(channels, Is.EqualTo(new[] { channel }));
    }

    // ---------------------------------------------------------------- what the datasheet leaves open, pinned

    // clk/2: a first conversion by ADSC in 1 ends at 53; ADEN | ADATE | ADIF in 60; ADTS = 001 in 70 with ACI set: the edge on 71,
    // the prescaler reset at 74, the start edge at 75. ADMUX = 01 written in 72 lands at 73, one ADC clock after the flag rose,
    // and is still taken by this conversion (its start edge is later); written in 74 it lands on the start edge and goes to the next
    [TestCase(false, 72, 1)]
    [TestCase(true, 72, 1)]
    [TestCase(false, 74, 0)]
    [TestCase(true, 74, 0)]
    [Description("14.6: \"ADMUX can be safely updated ... During conversion, minimum one ADC clock cycle after the trigger event\" against 14.5's three synchronisation cycles and Figure 14-6's MUX and REFS " +
                 "update at the first ADC clock edge after the prescaler reset (choice: the selection is taken up to the start edge, three cycles and half an ADC clock after the flag rises)")]
    public void Auto_Triggered_Selection_Is_Taken_Up_To_The_Start_Edge(bool sts, int w, int channel)
    {
        var channels = new List<int>();
        var p = new Prog().Ldi(16, 0xC1).Ldi(17, 0xB1).Ldi(18, 0x01).Ldi(19, 0x01).Write(ADCSRA, 16, false, 4)
            .Write(ADCSRA, 17, false, 60).Write(ADCSRB, 18, false, 70).Write(ADMUX, 19, sts, w).Pad(120);
        Run(p, s => { ComparatorRises(s); s.Adc.ReadChannelVolts = ch => { channels.Add(ch); return 1.0; }; });
        Assert.That(channels, Is.EqualTo(new[] { 0, channel }));
    }

    // ADPS changed to 111 in 50 while the first conversion of clk/4 runs (ADSC written with it does nothing): it still ends at 107
    [TestCase(106, 0xC7)]
    [TestCase(107, 0x97)]
    [Description("14.12.2 ADPS2:0 during a conversion: the datasheet does not say (choice: a running conversion keeps its timing, docs/peripherals/index.md)")]
    public void Adps_Change_Leaves_A_Running_Conversion(int read, int expected)
    {
        var p = new Prog().Ldi(16, 0xC2).Ldi(17, 0xC7).Write(ADCSRA, 16, false, 4).Write(ADCSRA, 17, false, 50).Read(ADCSRA, 20, false, read);
        Assert.That(Run(p).Data[20], Is.EqualTo(expected));
    }

    [Test(Description = "7.1.1: \"If the ADC is enabled, a conversion starts automatically when this mode is entered\" while one is running (14.7 tells the user to enter it \"not busy converting\"; " +
                        "choice: the running conversion goes on and none is started): ADSC with clk/4 in 4 ends at 107 though SLEEP enters idle in 21")]
    public void Sleep_Entry_During_A_Conversion_Starts_None()
    {
        var p = new Prog().Ldi(16, 0xC2).Ldi(17, 0x20).Write(ADCSRA, 16, false, 4).Write(MCUCR, 17, false, 10).Pad(20).Op("sleep", 1);
        var sim = new ATtiny13Simulation();
        var samples = 0;
        sim.Adc.ReadChannelVolts = _ => { samples++; return 1.0; };
        sim.WithAsm(p.Text);
        sim.RunCycles(21);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        var at = -1;
        for (var cycle = 21; cycle < 400; cycle++)
        {
            if (at < 0 && (sim.Cpu.Mmio.Data[0x26] & 0x10) != 0) at = cycle;
            sim.RunCycles(1);
        }
        Assert.That((at, samples, sim.Cpu.Mmio.Data[0x26] & 0x40), Is.EqualTo((107, 1, 0)));
    }

    [Test(Description = "14.12.2 ADIF: \"Beware that if doing a Read-Modify-Write on ADCSRA, a pending interrupt can be disabled. This also applies if the SBI and CBI instructions are used.\" CBI ADCSRA, ADIE clears a pending ADIF")]
    public void Cbi_On_Adcsra_Clears_A_Pending_Adif()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
            ldi r16, 0xC9
            out 0x06, r16
            wait:
            sbis 0x06, 4
            rjmp wait
            in r20, 0x06
            cbi 0x06, 3
            in r21, 0x06
            break
            """);
        sim.RunToBreak();
        Assert.That((sim.Data[20], sim.Data[21]), Is.EqualTo((0x99, 0x81)));
    }

    [TestCase(false)]
    [TestCase(true)]
    [Description("14.4 Figure 14-2 ADC Auto Trigger Logic: the edge detector is ahead of the ADATE gate, so writing ADATE while the selected flag is already set (ACI, ADTS = 001) is no positive edge and starts nothing")]
    public void Adate_Written_With_The_Flag_Set_Starts_Nothing(bool sts)
    {
        var samples = 0;
        var p = new Prog().Ldi(16, 0x01).Ldi(17, 0xA2).Write(ADCSRB, 16, false, 20).Write(ADCSRA, 17, sts, 30).Read(ADCSRA, 20, false, 200);
        var sim = Run(p, s => { ComparatorRises(s); s.Adc.ReadChannelVolts = _ => { samples++; return 1.0; }; });
        Assert.That((sim.Data[0x28] & 0x10, samples, sim.Data[20]), Is.EqualTo((0x10, 0, 0xA2)));
    }
}
