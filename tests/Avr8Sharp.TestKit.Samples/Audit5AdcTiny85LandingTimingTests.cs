using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth audit, ATtiny25/45/85 chapter 17: every cycle count of the ADC chapter against firmware. The write under test is
/// made by OUT in its only cycle and by STS in its second ("The internal data SRAM access is performed in two clkCPU
/// cycles"), so both land on the same instant; what it starts is read by IN and by LDS (which reads in its second cycle)
/// in the cycle before, the cycle of and the cycle after. The ADC runs at clk/8 throughout (ADPS = 011): the first write,
/// ADEN | ADSC by OUT in cycle 1, lands at 2, the prescaler counts from 2 and its clock rises at 6, 14, 22 ... (6 + 8k),
/// so the first conversion starts at 6, samples at 6 + 13.5 x 8 = 114 and completes at 6 + 25 x 8 = 206.
/// </summary>
[TestFixture]
public class Audit5AdcTiny85LandingTimingTests
{
    const int ADCSRB = 0x03, ADCL = 0x04, ADCSRA = 0x06, ADMUX = 0x07, ACSR = 0x08, TCCR0B = 0x33, TIFR = 0x38;
    const int ADSC = 0x40, ADIF = 0x10;

    // A write by OUT (access in cycle at) or by STS (access in its second cycle, at), its LDI in the cycle before
    static IEnumerable<(int At, string Asm)> W(int at, int io, int value, bool sts = false)
    {
        yield return (at - (sts ? 2 : 1), $"ldi r16, 0x{value:X2}");
        yield return (at, sts ? $"sts 0x{io + 0x20:X2}, r16" : $"out 0x{io:X2}, r16");
    }

    // A read by IN (access in cycle at) or by LDS (access in its second cycle, at)
    static IEnumerable<(int At, string Asm)> R(int at, int io, bool lds, int reg = 20)
    {
        yield return (at, lds ? $"lds r{reg}, 0x{io + 0x20:X2}" : $"in r{reg}, 0x{io:X2}");
    }

    // Places each instruction so that its access falls in the cycle given, with NOPs between; cycle 0 is the first
    static string Program(IEnumerable<(int At, string Asm)> steps, out int last)
    {
        var text = new System.Text.StringBuilder();
        var cycle = 0;
        last = 0;
        foreach (var (at, asm) in steps.OrderBy(s => s.At))
        {
            var two = asm.StartsWith("sts") || asm.StartsWith("lds") || asm.StartsWith("sbi") || asm.StartsWith("cbi");
            var first = at - (two ? 1 : 0);
            Assert.That(first, Is.GreaterThanOrEqualTo(cycle), $"'{asm}' at {at} overlaps the instruction before");
            text.Append(string.Concat(Enumerable.Repeat("nop\n", first - cycle))).Append(asm).Append('\n');
            cycle = first + (two ? 2 : 1);
            last = at;
        }
        return text.Append("break\n").ToString();
    }

    static ATtiny85Simulation Run(IEnumerable<(int At, string Asm)> steps, Action<ATtiny85Simulation>? setup = null)
    {
        var tiny = new ATtiny85Simulation();
        setup?.Invoke(tiny);
        tiny.WithAsm(Program(steps, out var last));
        tiny.RunCycles(last + 8);
        return tiny;
    }

    static IEnumerable<TestCaseData> Ways(string name, params object[] args)
    {
        foreach (var sts in new[] { false, true })
        foreach (var lds in new[] { false, true })
            yield return new TestCaseData(new object[] { sts, lds }.Concat(args).ToArray())
                .SetName($"{name}, {(sts ? "STS" : "OUT")} then {(lds ? "LDS" : "IN")}");
    }

    // (enabled earlier, landing of the ADSC write, read offset from the completion)
    static IEnumerable<TestCaseData> StartCases()
    {
        foreach (var earlier in new[] { false, true })
        foreach (var landing in new[] { 213, 214, 215 })
        foreach (var offset in new[] { -1, 0, 1 })
            foreach (var c in Ways($"{(earlier ? "first after ADEN" : "normal")}, ADSC landing {landing}, completion {offset:+0;-0;0}", earlier, landing, offset))
                yield return c;
    }

    [TestCaseSource(nameof(StartCases))]
    [Description("17.5: \"When initiating a single ended conversion by setting the ADSC bit in ADCSRA, the conversion starts at the following " +
                 "rising edge of the ADC clock cycle\"; \"A normal conversion takes 13 ADC clock cycles\"; 17.13.2 ADSC: \"The first conversion " +
                 "after ADSC has been written after the ADC has been enabled ... will take 25 ADC clock cycles\"; \"ADSC will read as one as long " +
                 "as a conversion is in progress. When the conversion is complete, it returns to zero\"; 17.5: \"the result is written to the ADC " +
                 "Data Registers, and ADIF is set. In Single Conversion mode, ADSC is cleared simultaneously\". Edges at 6 + 8k: an ADSC landing " +
                 "at 213 starts at 214; one landing on the edge at 214, or at 215, starts at 222")]
    public void Adsc_Starts_At_The_Following_Edge(bool sts, bool lds, bool earlier, int landing, int offset)
    {
        var start = landing < 214 ? 214 : 222;
        var complete = start + (earlier ? 25 : 13) * 8;
        var steps = W(1, ADCSRA, earlier ? 0x83 : 0xC3)
            .Concat(W(landing - 1, ADCSRA, 0xD3, sts))   // ADEN | ADSC | ADIF (cleared) | clk/8
            .Concat(R(complete + offset, ADCSRA, lds));
        var v = Run(steps).Data[20];
        Assert.That(v & (ADSC | ADIF), Is.EqualTo(offset < 0 ? ADSC : ADIF), $"ADCSRA 0x{v:X2} in cycle {complete + offset}");
    }

    static IEnumerable<TestCaseData> SampleCases()
    {
        foreach (var sts in new[] { false, true })
        foreach (var landing in new[] { 213, 214 })
            yield return new TestCaseData(sts, landing).SetName($"sample-and-hold, {(sts ? "STS" : "OUT")}, ADSC landing {landing}");
    }

    [TestCaseSource(nameof(SampleCases))]
    [Description("17.5: \"The actual sample-and-hold takes place 1.5 ADC clock cycles after the start of a normal conversion and 13.5 ADC clock " +
                 "cycles after the start of an first conversion\" (Table 17-1: 13.5 and 1.5): the first at 6 + 108 = 114, the second at its " +
                 "start edge + 12")]
    public void Sample_And_Hold_Instants(bool sts, int landing)
    {
        var sampled = new List<ulong>();
        var start = landing < 214 ? 214 : 222;
        Run(W(1, ADCSRA, 0xC3).Concat(W(landing - 1, ADCSRA, 0xD3, sts)).Concat(R(start + 110, ADCSRA, false)), tiny =>
            tiny.Adc.ReadChannelVolts = _ => { sampled.Add(tiny.Cpu.EventCycle); return 1.0; });
        Assert.That(sampled, Is.EqualTo(new ulong[] { 114, (ulong)start + 12 }));
    }

    static IEnumerable<TestCaseData> SwitchCases()
    {
        foreach (var offset in new[] { -1, 0, 1 })
            foreach (var c in Ways($"ADTS switched to a set ACI, landing 220, completion {offset:+0;-0;0}", offset))
                yield return c;
    }

    [TestCaseSource(nameof(SwitchCases))]
    [Description("17.13.4 ADTS: \"switching from a trigger source that is cleared to a trigger source that is set, will generate a positive edge " +
                 "on the trigger signal. If ADEN in ADCSRA is set, this will start a conversion\"; 17.5: \"When Auto Triggering is used, the " +
                 "prescaler is reset when the trigger event occurs\" ... \"the sample-and-hold takes place two ADC clock cycles after the rising " +
                 "edge on the trigger source signal. Three additional CPU clock cycles are used for synchronization logic\"; Table 17-1 Auto " +
                 "Triggered conversions: 2 and 13.5. The ADCSRB write lands at 220: the prescaler is reset at 223, the sample at 223 + 16 = 239 " +
                 "and the completion at 223 + 108 = 331")]
    public void Switching_To_A_Set_Source_Times_An_Auto_Triggered_Conversion(bool sts, bool lds, int offset)
    {
        var sampled = new List<ulong>();
        var steps = W(1, ADCSRA, 0xC3)
            .Concat(W(208, ADCSRB, 0x02))          // INTF0, clear
            .Concat(W(210, ADCSRA, 0xB3))          // ADEN | ADATE | ADIF (cleared) | clk/8
            .Concat(R(214, ACSR, false, 21))
            .Concat(W(219, ADCSRB, 0x01, sts))     // the analog comparator, ACI set
            .Concat(R(331 + offset, ADCSRA, lds));
        var tiny = Run(steps, t =>
        {
            t.Comparator.Ain1Volts = 0;
            t.Comparator.Ain0Volts = 1;
            t.Adc.ReadChannelVolts = _ => { sampled.Add(t.Cpu.EventCycle); return 1.0; };
        });
        Assert.That(tiny.Data[21] & 0x10, Is.EqualTo(0x10), "precondition: ACI set before the switch");
        Assert.That(sampled, Is.EqualTo(new ulong[] { 114, 239 }));
        Assert.That(tiny.Data[20] & ADIF, Is.EqualTo(offset < 0 ? 0 : ADIF), $"ADCSRA 0x{tiny.Data[20]:X2} in cycle {331 + offset}");
    }

    // Timer/Counter0 at clk/1 started by OUT TCCR0B in cycle 212, ADTS = 100 (TOV0) and ADATE set before
    static IEnumerable<(int, string)> Tov0Setup() =>
        W(1, ADCSRA, 0xC3).Concat(W(208, ADCSRB, 0x04)).Concat(W(210, ADCSRA, 0xB3)).Concat(W(212, TCCR0B, 0x01));

    // The first cycle in which IN reads TOV0 set: the cycle of the clock event that raises it
    static readonly Lazy<int> Tov0 = new(Tov0Cycle);

    static int Tov0Cycle()
    {
        for (var x = 213; x < 800; x++)
            if ((Run(Tov0Setup().Concat(R(x, TIFR, false))).Data[20] & 0x02) != 0) return x;
        Assert.Fail("TOV0 never rose");
        return 0;
    }

    static IEnumerable<TestCaseData> Tov0Cases()
    {
        foreach (var completion in new[] { false, true })
        foreach (var lds in new[] { false, true })
        foreach (var offset in new[] { -1, 0, 1 })
            yield return new TestCaseData(lds, offset, completion)
                .SetName($"TOV0 trigger, {(completion ? "ADIF from the flag's cycle + 111" : "ADSC from the flag's cycle")} {offset:+0;-0;0}, {(lds ? "LDS" : "IN")}");
    }

    [TestCaseSource(nameof(Tov0Cases))]
    [Description("17.4: \"When a positive edge occurs on the selected trigger signal, the ADC prescaler is reset and a conversion is started\"; " +
                 "\"The ADSC bit will be read as one during a conversion, independently of how the conversion was started\"; 17.5: \"Three " +
                 "additional CPU clock cycles are used for synchronization logic\"; Table 17-1 Auto Triggered conversions: 13.5. TOV0 rises in " +
                 "a clock event of cycle T: ADSC reads one from T, and ADIF from T + 3 + 13.5 x 8 = T + 111")]
    public void Timer0_Overflow_Times_An_Auto_Triggered_Conversion(bool lds, int offset, bool completion)
    {
        // The edge here is the timer's flag in a clock event, not a register write: no OUT or STS to vary
        var t = Tov0.Value;
        var at = (completion ? t + 111 : t) + offset;
        var v = Run(Tov0Setup().Concat(R(at, ADCSRA, lds))).Data[20];
        if (completion) Assert.That(v & ADIF, Is.EqualTo(offset < 0 ? 0 : ADIF), $"ADCSRA 0x{v:X2} in cycle {at}, TOV0 at {t}");
        else Assert.That(v & ADSC, Is.EqualTo(offset < 0 ? 0 : ADSC), $"ADCSRA 0x{v:X2} in cycle {at}, TOV0 at {t}");
    }

    // (landing of the ADMUX write, read offset)
    static IEnumerable<TestCaseData> RefsCases()
    {
        foreach (var landing in new[] { 213, 214, 215 })
        foreach (var offset in new[] { -1, 0, 1 })
            foreach (var c in Ways($"REFS written landing {landing}, completion {offset:+0;-0;0}", landing, offset))
                yield return c;
    }

    [TestCaseSource(nameof(RefsCases))]
    [Description("17.13.1 REFS[2:0]: \"If these bits are changed during a conversion, the change will not go in effect until this conversion is " +
                 "complete\"; \"Whenever these bits are changed, the next conversion will take 25 ADC clock cycles\"; 17.6: \"The channel and " +
                 "voltage reference selection is continuously updated until a conversion is started\". ADSC lands at 207, the conversion starts " +
                 "at 214: REFS landing at 213 is taken by it (25 clocks, done at 414); landing on the start edge or after, it is the next one's " +
                 "(this one done at 318)")]
    public void Refs_Written_Around_The_Start_Edge(bool sts, bool lds, int landing, int offset)
    {
        var complete = landing < 214 ? 414 : 318;
        var steps = W(1, ADCSRA, 0xC3)
            .Concat(W(206, ADCSRA, 0xD3))
            .Concat(W(landing - 1, ADMUX, 0x80, sts))
            .Concat(R(complete + offset, ADCSRA, lds));
        var v = Run(steps).Data[20];
        Assert.That(v & ADIF, Is.EqualTo(offset < 0 ? 0 : ADIF), $"ADCSRA 0x{v:X2} in cycle {complete + offset}");
    }

    static IEnumerable<TestCaseData> ChannelCases()
    {
        foreach (var sts in new[] { false, true })
        foreach (var landing in new[] { 213, 214, 215 })
            yield return new TestCaseData(sts, landing).SetName($"channel written landing {landing}, {(sts ? "STS" : "OUT")}");
    }

    [TestCaseSource(nameof(ChannelCases))]
    [Description("17.6: \"The channel and voltage reference selection is continuously updated until a conversion is started. Once the " +
                 "conversion starts, the channel and voltage reference selection is locked\"; 17.4: \"If a different data channel is selected " +
                 "while a conversion is in progress, the ADC will finish the current conversion before performing the channel change\". ADC1 " +
                 "1.0 V (205), ADC2 2.0 V (410); the conversion starts at 214")]
    public void Channel_Written_Around_The_Start_Edge(bool sts, int landing)
    {
        var tiny = Run(W(1, ADCSRA, 0xC3).Concat(W(3, ADMUX, 0x01)).Concat(W(206, ADCSRA, 0xD3))
                .Concat(W(landing - 1, ADMUX, 0x02, sts)).Concat(R(330, ADCSRA, false)),
            t => { t.Adc.ChannelValues[1] = 1.0; t.Adc.ChannelValues[2] = 2.0; });
        Assert.That(tiny.Data[20] & ADIF, Is.EqualTo(ADIF));
        Assert.That(tiny.Data[0x24] | tiny.Data[0x25] << 8, Is.EqualTo(landing < 214 ? 410 : 205));
    }

    // (cycle of the write's access, ADIF after)
    static IEnumerable<TestCaseData> AdifClearCases()
    {
        foreach (var (at, adif) in new[] { (204, true), (205, true), (206, false) })
            foreach (var c in Ways($"ADIF written one in cycle {at}", at, adif))
                yield return c;
    }

    [TestCaseSource(nameof(AdifClearCases))]
    [Description("17.13.2 ADIF: \"This bit is set when an ADC conversion completes\" ... \"ADIF is cleared by writing a logical one to the flag\". " +
                 "The first conversion completes at the start of cycle 206: a write in 205 lands at that same instant, before the completion, " +
                 "which sets the flag again; a write in 206 comes after it and clears it")]
    public void Adif_Written_One_Around_The_Completion(bool sts, bool lds, int at, bool adif)
    {
        var v = Run(W(1, ADCSRA, 0xC3).Concat(W(at, ADCSRA, 0x93, sts)).Concat(R(209, ADCSRA, lds))).Data[20];
        Assert.That(v & ADIF, Is.EqualTo(adif ? ADIF : 0));
    }

    static IEnumerable<TestCaseData> AdenOffCases()
    {
        foreach (var (at, adif) in new[] { (204, false), (205, false), (206, true) })
            foreach (var c in Ways($"ADEN written zero in cycle {at}", at, adif))
                yield return c;
    }

    [TestCaseSource(nameof(AdenOffCases))]
    [Description("17.13.2 ADEN: \"Turning the ADC off while a conversion is in progress, will terminate this conversion\". The first conversion " +
                 "completes at the start of 206: ADEN cleared by a write in 205 terminates it, one in 206 comes after its completion")]
    public void Aden_Cleared_Around_The_Completion(bool sts, bool lds, int at, bool adif)
    {
        var v = Run(W(1, ADCSRA, 0xC3).Concat(W(at, ADCSRA, 0x03, sts)).Concat(R(209, ADCSRA, lds))).Data[20];
        Assert.That(v & (ADIF | ADSC), Is.EqualTo(adif ? ADIF : 0));
    }

    static IEnumerable<TestCaseData> LockCases()
    {
        foreach (var lds in new[] { false, true })
        foreach (var at in new[] { 317, 318, 319 })
            yield return new TestCaseData(lds, at).SetName($"ADCL read by {(lds ? "LDS" : "IN")} in cycle {at}");
    }

    [TestCaseSource(nameof(LockCases))]
    [Description("17.3: \"Once ADCL is read, ADC access to data registers is blocked. This means that if ADCL has been read, and a conversion " +
                 "completes before ADCH is read, neither register is updated and the result from the conversion is lost\"; \"the interrupt " +
                 "will trigger even if the result is lost\". First result 205 (0x0CD), second 410 (0x19A), completing at the start of 318: " +
                 "an ADCL read in 317 keeps 205, one in 318 or 319 reads the new low byte")]
    public void Adcl_Read_Around_The_Completion(bool lds, int at)
    {
        var calls = 0;
        var tiny = Run(W(1, ADCSRA, 0xC3).Concat(W(206, ADCSRA, 0xD3)).Concat(R(at, ADCL, lds)).Concat(R(325, ADCSRA, false, 21)),
            t => t.Adc.ReadChannelVolts = _ => ++calls == 1 ? 1.0 : 2.0);
        Assert.That(tiny.Data[21] & ADIF, Is.EqualTo(ADIF), "ADIF set in either case");
        Assert.That(tiny.Data[20], Is.EqualTo(at < 318 ? 0xCD : 0x9A), "the ADCL read");
        Assert.That(tiny.Data[0x24] | tiny.Data[0x25] << 8, Is.EqualTo(at < 318 ? 205 : 410));
    }

    static IEnumerable<TestCaseData> FreeRunningCases()
    {
        foreach (var offset in new[] { -1, 0, 1 })
            foreach (var c in Ways($"free running, second completion {offset:+0;-0;0}", offset))
                yield return c;
    }

    [TestCaseSource(nameof(FreeRunningCases))]
    [Description("17.5: \"In Free Running mode, a new conversion will be started immediately after the conversion completes, while ADSC remains " +
                 "high\" (Figure 17-7: 13 cycles); \"A normal conversion takes 13 ADC clock cycles\"; 17.13.2 ADSC: \"Writing zero to this bit has " +
                 "no effect\". The first completes at 206, the next at 206 + 104 = 310; ADIF cleared in between by a write of one")]
    public void Free_Running_Second_Conversion(bool sts, bool lds, int offset)
    {
        var v = Run(W(1, ADCSRA, 0xE3).Concat(W(208, ADCSRA, 0xB3, sts)).Concat(R(310 + offset, ADCSRA, lds))).Data[20];
        Assert.That(v & (ADSC | ADIF), Is.EqualTo(ADSC | (offset < 0 ? 0 : ADIF)), $"ADCSRA 0x{v:X2} in cycle {310 + offset}");
    }

    [TestCase("sbi 0x06, 3", 0x08)]
    [TestCase("cbi 0x06, 3", 0x00)]
    [Description("17.13.2 ADIF: \"Beware that if doing a Read-Modify-Write on ADCSRA, a pending interrupt can be disabled. This also applies if " +
                 "the SBI and CBI instructions are used.\" The register summary's note 3 (p. 201) says the ATtiny25/45/85's CBI and SBI \"will " +
                 "only operation the specified bit\"; the register's own description wins (docs/compat/index.md). ADIF set at 206, then the " +
                 "instruction writes ADIE in cycle 211 and IN reads ADCSRA in 214")]
    public void Sbi_And_Cbi_On_Adcsra_Clear_A_Pending_Adif(string op, int adie)
    {
        var v = Run(W(1, ADCSRA, 0xC3).Concat(R(208, ADCSRA, false, 21)).Concat(new[] { (211, op) }).Concat(R(214, ADCSRA, false))).Data;
        Assert.That(v[21] & ADIF, Is.EqualTo(ADIF), "precondition: ADIF pending");
        Assert.That(v[20] & (ADIF | 0x08), Is.EqualTo(adie), $"ADCSRA 0x{v[20]:X2}");
    }

    [Test(Description = "Figure 17-2 ADC Auto Trigger Logic: the selected source goes through the EDGE DETECTOR before the gate of ADATE; " +
                        "17.13.2 ADATE: \"The ADC will start a conversion on a positive edge of the selected trigger signal\". ACI is already " +
                        "set when ADTS selects it (cycle 208, ADATE clear) and when ADATE is set (cycle 212): no edge, no conversion")]
    public void Setting_Adate_With_The_Source_Already_Set_Starts_Nothing()
    {
        var tiny = Run(W(1, ADCSRA, 0xC3).Concat(W(208, ADCSRB, 0x01)).Concat(W(210, ADCSRA, 0x93)).Concat(R(211, ACSR, false, 21))
                .Concat(W(213, ADCSRA, 0xA3)).Concat(R(216, ADCSRA, false)).Concat(R(400, ADCSRA, false, 22)),
            t => { t.Comparator.Ain1Volts = 0; t.Comparator.Ain0Volts = 1; });
        Assert.That(tiny.Data[21] & 0x10, Is.EqualTo(0x10), "precondition: ACI set");
        Assert.That(tiny.Data[20] & ADSC, Is.Zero, "no conversion after ADATE is set");
        Assert.That(tiny.Data[22] & (ADSC | ADIF), Is.Zero, "and none later");
    }
}
