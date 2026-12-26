using System.Text;
using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth datasheet audit: the cycle counts of the ADC chapters of the ATmega328P (24.4, Table 24-1, Figures 24-4 to
/// 24-7) and the ATmega2560 (26.4, 26.4.1, Table 26-1), with firmware. The ADC's registers sit above 0x5F, out of
/// OUT's and IN's reach, so the writes are by STS and the reads by LDS, both of which make their access in their second
/// cycle; a write in cycle W lands at the end of W, the start of W + 1. Every count is checked by a read in the cycle
/// before, the cycle of and the cycle after the one the datasheet gives.
/// </summary>
[TestFixture]
public class Audit5AdcMegaTimingTests
{
    const int ADCL = 0x78, ADCSRA = 0x7a, ADCSRB = 0x7b, ADMUX = 0x7c;
    const int ADEN = 0x80, ADSC = 0x40, ADATE = 0x20, ADIF = 0x10;
    const int REFS0 = 0x40;
    const int TCCR0B_IO = 0x25, SMCR_IO = 0x33, TIFR0_IO = 0x15;
    const int Read = 24; // the register every LDS loads

    private sealed class Firmware
    {
        private readonly StringBuilder _asm = new();
        private int _cycle;
        private int _next = 16;

        public int Reg(int value)
        {
            var r = _next++;
            _asm.Append($"ldi r{r}, 0x{value & 0xff:X2}\n");
            _cycle++;
            return r;
        }

        // Places an instruction so that its access falls in cycle `access`
        private Firmware At(int access, string instruction, int length, int accessIndex)
        {
            var start = access - accessIndex;
            Assert.That(start, Is.GreaterThanOrEqualTo(_cycle), $"{instruction} with its access in {access} overlaps the one before");
            for (; _cycle < start; _cycle++) _asm.Append("nop\n");
            _asm.Append(instruction).Append('\n');
            _cycle = start + length;
            return this;
        }

        public Firmware Sts(int access, int address, int reg) => At(access, $"sts 0x{address:X2}, r{reg}", 2, 1);
        public Firmware Lds(int access, int address) => At(access, $"lds r{Read}, 0x{address:X2}", 2, 1);
        public Firmware Out(int access, int io, int reg) => At(access, $"out 0x{io:X2}, r{reg}", 1, 0);
        public Firmware In(int access, int io) => At(access, $"in r{Read}, 0x{io:X2}", 1, 0);
        public Firmware Sleep(int at) => At(at, "sleep", 1, 0);
        public string Source => _asm + "break\n";
    }

    private sealed record Run(AvrTestSimulation Board, Cpu Cpu, AdcPeripheral Adc, List<ulong> Sampled)
    {
        public byte Value => Board.Data[Read];
    }

    private static Run Make(string chip)
    {
        AvrTestSimulation board;
        AdcPeripheral adc;
        if (chip == "m328") { var uno = new ArduinoUnoSimulation(); board = uno; adc = uno.Adc; }
        else { var mega = new ArduinoMegaSimulation(); board = mega; adc = mega.Adc; }
        var run = new Run(board, board.Cpu, adc, new List<ulong>());
        adc.ChannelValues[0] = 1.0; // 204.8 LSB against 5 V: 205 = 0x0CD
        adc.ChannelValues[1] = 3.0; // 614.4 LSB: 614 = 0x266
        adc.ReadChannelVolts = channel => { run.Sampled.Add(run.Cpu.EventCycle); return adc.ChannelValues[channel]; };
        return run;
    }

    private static Run Execute(string chip, Action<Firmware> build, int cycles)
    {
        var run = Make(chip);
        var firmware = new Firmware();
        build(firmware);
        run.Board.WithAsm(firmware.Source);
        Assert.That(run.Cpu.Cycles, Is.Zero, "the program starts in cycle 0");
        run.Board.RunCycles(cycles);
        return run;
    }

    private static int Factor(int adps) => adps <= 1 ? 2 : 1 << adps;

    private static IEnumerable<TestCaseData> Around(string name, params object[] args)
    {
        foreach (var chip in new[] { "m328", "m2560" })
        foreach (var offset in new[] { -1, 0, 1 })
            yield return new TestCaseData(new object[] { chip, offset }.Concat(args).ToArray())
                .SetName($"{name}({chip}, read at {(offset < 0 ? "the cycle before" : offset == 0 ? "the cycle of" : "the cycle after")}{(args.Length > 0 ? ", " + string.Join(", ", args) : "")})");
    }

    // ---- First conversion, ADEN and ADSC in one write ----

    private static IEnumerable<TestCaseData> FirstCases() =>
        new[] { 1, 3, 7 }.SelectMany(adps => Around("First_Conversion", adps));

    [TestCaseSource(nameof(FirstCases), Category = "ATmega328P 24.4, ATmega2560 26.4")]
    [Description("ATmega328P 24.4 / ATmega2560 26.4: \"The prescaler starts counting from the moment the ADC is switched on by setting the ADEN bit\"; \"the conversion starts at the following rising edge of the ADC clock cycle\"; \"The first conversion after the ADC is switched on ... takes 25 ADC clock cycles\"; \"In Single Conversion mode, ADSC is cleared simultaneously\"; Table 24-1 / 26-1 \"First conversion 13.5 25\"")]
    public void First_Conversion(string chip, int offset, int adps)
    {
        // 24.4 / 26.4: "The prescaler starts counting from the moment the ADC is switched on by setting the ADEN bit"; "When
        // initiating a single ended conversion by setting the ADSC bit in ADCSRA, the conversion starts at the following
        // rising edge of the ADC clock cycle"; "The first conversion after the ADC is switched on ... takes 25 ADC clock
        // cycles"; "When a conversion is complete, the result is written to the ADC Data Registers, and ADIF is set. In
        // Single Conversion mode, ADSC is cleared simultaneously". The prescaler's output rises half a period after its
        // reset (Figure 24-6 / 26-6, and Table 24-1 / 26-1: S/H 2 ADC clocks after an auto trigger's reset, 1.5 after a
        // start edge). STS in cycle 10 lands at 11.
        var n = Factor(adps);
        const int landing = 11;
        var start = landing + n / 2;
        var complete = start + 25 * n;
        var run = Execute(chip, f =>
        {
            var mux = f.Reg(REFS0);
            var a = f.Reg(ADEN | ADSC | adps);
            f.Sts(5, ADMUX, mux).Sts(landing - 1, ADCSRA, a).Lds(complete + offset, ADCSRA);
        }, complete + offset + 4);
        var adcsra = run.Value;
        Assert.That(adcsra & (ADIF | ADSC), Is.EqualTo(offset < 0 ? ADSC : ADIF),
            offset < 0 ? "ADSC still set and ADIF clear in the last cycle of the conversion" : "ADIF set and ADSC cleared together at the completion");
        Assert.That(run.Sampled, Is.EqualTo(new[] { (ulong)(start + 27 * n / 2) }), "sample-and-hold 13.5 ADC clocks after the start edge");
    }

    [TestCaseSource(nameof(FirstResultCases), Category = "ATmega328P Figure 24-4, ATmega2560 Figure 26-4")]
    [Description("ATmega328P Figure 24-4 / ATmega2560 Figure 26-4: ADCH and ADCL take the result at Conversion Complete; 24.4 \"When a conversion is complete, the result is written to the ADC Data Registers, and ADIF is set\"")]
    public void First_Conversion_Result_Appears_At_The_Completion(string chip, int offset)
    {
        // Figure 24-4 / 26-4: ADCH and ADCL take the result at "Conversion Complete", not before
        const int n = 2, landing = 11;
        var complete = landing + n / 2 + 25 * n;
        var run = Execute(chip, f =>
        {
            var mux = f.Reg(REFS0);
            var a = f.Reg(ADEN | ADSC | 1);
            f.Sts(5, ADMUX, mux).Sts(landing - 1, ADCSRA, a).Lds(complete + offset, ADCL);
        }, complete + offset + 4);
        Assert.That(run.Value, Is.EqualTo(offset < 0 ? 0x00 : 0xCD));
    }

    private static IEnumerable<TestCaseData> FirstResultCases() => Around("First_Conversion_Result_Appears_At_The_Completion");

    // ---- A normal conversion after the first, and where it starts ----

    private static IEnumerable<TestCaseData> NormalCases() =>
        new[] { -1, 0, 1 }.SelectMany(phase => Around("Normal_Conversion", phase));

    [TestCaseSource(nameof(NormalCases), Category = "ATmega328P 24.4, Table 24-1; ATmega2560 26.4, Table 26-1")]
    [Description("ATmega328P 24.4 / ATmega2560 26.4: \"the conversion starts at the following rising edge of the ADC clock cycle\"; Table 24-1 / 26-1 \"Normal conversions, single ended 1.5 13\"")]
    public void Normal_Conversion(string chip, int offset, int phase)
    {
        // "the conversion starts at the following rising edge of the ADC clock cycle"; "Normal conversions, single ended":
        // S/H 1.5, 13 ADC clocks. ADEN lands at 11 with clk/8: the ADC clock rises at 15 + 8k. The second ADSC lands one
        // cycle before an edge (it starts on that edge), on the edge (the next edge is the following one: the edge on
        // the landing itself is not taken, the choice of docs/peripherals "1 to N CPU cycles after the write") or one
        // cycle after it (the next edge)
        const int n = 8, landing = 11;
        const int edge = landing + n / 2 + 30 * n; // 255, after the first conversion's end at 215
        var second = edge + phase;
        var start = phase < 0 ? edge : edge + n;
        var complete = start + 13 * n;
        var run = Execute(chip, f =>
        {
            var mux = f.Reg(REFS0);
            var a = f.Reg(ADEN | ADSC | 3);
            var b = f.Reg(ADEN | ADSC | ADIF | 3);
            f.Sts(5, ADMUX, mux).Sts(landing - 1, ADCSRA, a).Sts(second - 1, ADCSRA, b).Lds(complete + offset, ADCSRA);
        }, complete + offset + 4);
        Assert.That(run.Value & (ADIF | ADSC), Is.EqualTo(offset < 0 ? ADSC : ADIF));
        Assert.That(run.Sampled.Last(), Is.EqualTo((ulong)(start + 3 * n / 2)), "sample-and-hold 1.5 ADC clocks after the start edge");
    }

    private static IEnumerable<TestCaseData> FirstLaterCases() => Around("First_Conversion_Adsc_After_Aden");

    [TestCaseSource(nameof(FirstLaterCases), Category = "ATmega328P 24.9.2; ATmega2560 26.8.3")]
    [Description("ATmega328P 24.9.2 / ATmega2560 26.8.3 ADSC: \"The first conversion after ADSC has been written after the ADC has been enabled, or if ADSC is written at the same time as the ADC is enabled, will take 25 ADC clock cycles instead of the normal 13\"")]
    public void First_Conversion_Adsc_After_Aden(string chip, int offset)
    {
        // ADEN lands at 11 with clk/8 (edges at 15 + 8k); ADSC lands at 100: the conversion starts at 103 and, the first
        // after ADEN, takes 25 ADC clocks, S/H at 13.5
        const int n = 8, start = 103;
        const int complete = start + 25 * n;
        var run = Execute(chip, f =>
        {
            var mux = f.Reg(REFS0);
            var on = f.Reg(ADEN | 3);
            var go = f.Reg(ADEN | ADSC | 3);
            f.Sts(5, ADMUX, mux).Sts(10, ADCSRA, on).Sts(99, ADCSRA, go).Lds(complete + offset, ADCSRA);
        }, complete + offset + 4);
        Assert.That(run.Value & (ADIF | ADSC), Is.EqualTo(offset < 0 ? ADSC : ADIF));
        Assert.That(run.Sampled, Is.EqualTo(new[] { (ulong)(start + 27 * n / 2) }));
    }

    // ---- A write that lands on the completion ----

    private static IEnumerable<TestCaseData> OffCases() =>
        new[] { "m328", "m2560" }.SelectMany(chip => new[] { -1, 0 }.Select(d =>
            new TestCaseData(chip, d).SetName($"Aden_Off_Around_The_Completion({chip}, STS in the completion's cycle {d:+#;-#;0})")));

    [TestCaseSource(nameof(OffCases), Category = "ATmega328P 24.9.2; ATmega2560 26.8.3")]
    [Description("ATmega328P 24.9.2 / ATmega2560 26.8.3 ADEN: \"Turning the ADC off while a conversion is in progress, will terminate this conversion\"; by the rule, a write in cycle C - 1 lands at the instant of a completion dated C and comes first, a write in C comes after it")]
    public void Aden_Off_Around_The_Completion(string chip, int delta)
    {
        const int n = 2, landing = 11;
        var complete = landing + n / 2 + 25 * n;
        var run = Execute(chip, f =>
        {
            var mux = f.Reg(REFS0);
            var a = f.Reg(ADEN | ADSC | 1);
            var off = f.Reg(1);
            f.Sts(5, ADMUX, mux).Sts(landing - 1, ADCSRA, a).Sts(complete + delta, ADCSRA, off).Lds(complete + 4, ADCSRA);
        }, complete + 8);
        Assert.That(run.Value & (ADIF | ADSC), Is.EqualTo(delta < 0 ? 0 : ADIF), delta < 0 ? "terminated before it completed" : "completed, then turned off");
    }

    private static IEnumerable<TestCaseData> ClearCases() =>
        new[] { "m328", "m2560" }.SelectMany(chip => new[] { -1, 0 }.Select(d =>
            new TestCaseData(chip, d).SetName($"Adif_Cleared_Around_The_Completion({chip}, STS in the completion's cycle {d:+#;-#;0})")));

    [TestCaseSource(nameof(ClearCases), Category = "ATmega328P 24.9.2; ATmega2560 26.8.3")]
    [Description("ATmega328P 24.9.2 / ATmega2560 26.8.3 ADIF: \"ADIF is cleared by writing a logical one to the flag\"; by the rule, a one written in cycle C - 1 comes before the completion dated C, which sets the flag again; one written in C clears it")]
    public void Adif_Cleared_Around_The_Completion(string chip, int delta)
    {
        // The first conversion completes at 62 and sets ADIF; a one written to ADIF in 61 lands with the completion and
        // comes first, so the flag ends set; written in 62 it clears the flag that the completion set
        const int n = 2, landing = 11;
        var complete = landing + n / 2 + 25 * n;
        var run = Execute(chip, f =>
        {
            var mux = f.Reg(REFS0);
            var a = f.Reg(ADEN | ADSC | 1);
            var clear = f.Reg(ADEN | ADIF | 1);
            f.Sts(5, ADMUX, mux).Sts(landing - 1, ADCSRA, a).Sts(complete + delta, ADCSRA, clear).Lds(complete + 4, ADCSRA);
        }, complete + 8);
        Assert.That(run.Value & ADIF, Is.EqualTo(delta < 0 ? ADIF : 0));
    }

    private static IEnumerable<TestCaseData> ReenableCases() => Around("Off_And_On_Again_Extends_The_Next_Conversion");

    [TestCaseSource(nameof(ReenableCases), Category = "ATmega328P 10.10.1; ATmega2560 11.9.1")]
    [Description("ATmega328P 10.10.1 / ATmega2560 11.9.1 Analog to Digital Converter: \"When the ADC is turned off and on again, the next conversion will be an extended conversion\"")]
    public void Off_And_On_Again_Extends_The_Next_Conversion(string chip, int offset)
    {
        // clk/2, ADEN and ADSC land at 11: the first conversion ends at 62; a normal one landing at 71 ends at 72 + 26 = 98;
        // ADEN cleared at 111, set again with ADSC landing at 121: from the edge at 122, 25 clocks to 172
        const int n = 2;
        const int complete = 121 + n / 2 + 25 * n;
        var run = Execute(chip, f =>
        {
            var mux = f.Reg(REFS0);
            var go = f.Reg(ADEN | ADSC | ADIF | 1);
            var off = f.Reg(ADIF | 1);
            f.Sts(5, ADMUX, mux).Sts(10, ADCSRA, go).Sts(70, ADCSRA, go).Sts(110, ADCSRA, off).Sts(120, ADCSRA, go)
             .Lds(complete + offset, ADCSRA);
        }, complete + offset + 4);
        Assert.That(run.Value & (ADIF | ADSC), Is.EqualTo(offset < 0 ? ADSC : ADIF));
        Assert.That(run.Sampled, Is.EqualTo(new ulong[] { 11 + 1 + 27, 72 + 3, 122 + 27 }), "S/H at 13.5, 1.5 and 13.5 ADC clocks");
    }

    // ---- The prescaler restarts with ADEN ----

    private static IEnumerable<TestCaseData> RestartCases() => Around("Aden_Restarts_The_Prescaler");

    [TestCaseSource(nameof(RestartCases), Category = "ATmega328P 24.4, ATmega2560 26.4")]
    [Description("ATmega328P 24.4 / ATmega2560 26.4: \"The prescaler keeps running for as long as the ADEN bit is set, and is continuously reset when ADEN is low\"")]
    public void Aden_Restarts_The_Prescaler(string chip, int offset)
    {
        // "The prescaler keeps running for as long as the ADEN bit is set, and is continuously reset when ADEN is low."
        // ADEN lands at 11 (edges 15 + 8k), is cleared at 31 and set again with ADSC at 54: the edges are now 58 + 8k
        // (on the old grid the conversion would have started at 63), and the first conversion takes 25 clocks again
        const int n = 8;
        const int landing = 54;
        var complete = landing + n / 2 + 25 * n;
        var run = Execute(chip, f =>
        {
            var mux = f.Reg(REFS0);
            var on = f.Reg(ADEN | 3);
            var off = f.Reg(3);
            var go = f.Reg(ADEN | ADSC | 3);
            f.Sts(5, ADMUX, mux).Sts(10, ADCSRA, on).Sts(30, ADCSRA, off).Sts(landing - 1, ADCSRA, go).Lds(complete + offset, ADCSRA);
        }, complete + offset + 4);
        Assert.That(run.Value & (ADIF | ADSC), Is.EqualTo(offset < 0 ? ADSC : ADIF));
    }

    // ---- Auto trigger by switching to a source that is set (an STS on ADCSRB) ----

    private static IEnumerable<TestCaseData> SwitchCases() =>
        new[] { 1, 3 }.SelectMany(adps => Around("Auto_Trigger_By_Switching_Source", adps));

    [TestCaseSource(nameof(SwitchCases), Category = "ATmega328P 24.4, 24.9.4, Table 24-1; ATmega2560 26.4, 26.8.2, Table 26-1")]
    [Description("ATmega328P 24.9.4 / ATmega2560 26.8.2: \"Switching from a trigger source that is cleared to a trigger source that is set, will generate a positive edge on the trigger signal\"; 24.4 / 26.4 \"the sample-and-hold takes place two ADC clock cycles after the rising edge on the trigger source signal. Three additional CPU clock cycles are used for synchronization logic\"; Table 24-1 / 26-1 \"Auto Triggered conversions 2 13.5\"")]
    public void Auto_Trigger_By_Switching_Source(string chip, int offset, int adps)
    {
        // "Switching from a trigger source that is cleared to a trigger source that is set, will generate a positive edge
        // on the trigger signal"; "When Auto Triggering is used, the prescaler is reset when the trigger event occurs ...
        // the sample-and-hold takes place two ADC clock cycles after the rising edge on the trigger source signal. Three
        // additional CPU clock cycles are used for synchronization logic"; Table 24-1: "Auto Triggered conversions 2
        // 13.5". Timer0 runs from cycle 6 and TOV0 is set long before; ADCSRB = 100 lands at 401: the prescaler is reset
        // at 404, the S/H is 2 ADC clocks later and the conversion ends 13.5 ADC clocks after the reset
        var n = Factor(adps);
        const int landing = 401;
        var reset = landing + 3;
        var complete = reset + 27 * n / 2;
        var run = Execute(chip, f =>
        {
            var t0 = f.Reg(0x01);
            var mux = f.Reg(REFS0);
            var a = f.Reg(ADEN | ADSC | adps);
            var b = f.Reg(ADEN | ADATE | ADIF | adps);
            var tov0 = f.Reg(0x04);
            f.Out(6, TCCR0B_IO, t0).Sts(8, ADMUX, mux).Sts(10, ADCSRA, a).Sts(300, ADCSRA, b)
             .Sts(landing - 1, ADCSRB, tov0).Lds(complete + offset, ADCSRA);
        }, complete + offset + 4);
        Assert.That(run.Value & (ADIF | ADSC | ADATE), Is.EqualTo(offset < 0 ? ADSC | ADATE : ADIF | ADATE),
            "ADSC reads one during the conversion and is cleared with ADIF set; ADATE stays (Figure 24-6)");
        Assert.That(run.Sampled.Last(), Is.EqualTo((ulong)(reset + 2 * n)), "sample-and-hold two ADC clocks after the reset");
    }

    // ---- Auto trigger by the rising edge of TOV0, a flag raised by Timer0's own clock ----

    // ADC on and a first conversion by ADSC (from 11, over by 215 at clk/8), ADTS = 100 and ADATE, then Timer0 started
    // by OUT in cycle 300; the cycle TOV0 rises in is found by IN in each cycle
    private static void TriggerPrefix(Firmware f, int adps, out int t0)
    {
        var start = f.Reg(0x01);
        var mux = f.Reg(REFS0);
        var a = f.Reg(ADEN | ADSC | adps);
        var source = f.Reg(0x04);
        var b = f.Reg(ADEN | ADATE | ADIF | adps);
        f.Sts(6, ADMUX, mux).Sts(10, ADCSRA, a).Sts(250, ADCSRB, source).Sts(260, ADCSRA, b);
        t0 = start;
    }

    private static int Tov0Rises(string chip, int adps)
    {
        for (var cycle = 500; cycle < 620; cycle++)
        {
            var at = cycle;
            var run = Execute(chip, f => { TriggerPrefix(f, adps, out var t0); f.Out(300, TCCR0B_IO, t0).In(at, TIFR0_IO); }, at + 3);
            if ((run.Value & 0x01) != 0) return cycle;
        }
        Assert.Fail("TOV0 never rose");
        return 0;
    }

    private static IEnumerable<TestCaseData> Tov0Cases() =>
        new[] { 1, 3 }.SelectMany(adps => Around("Auto_Trigger_By_Tov0", adps));

    [TestCaseSource(nameof(Tov0Cases), Category = "ATmega328P 24.3, 24.4, Table 24-1; ATmega2560 26.3, 26.4, Table 26-1")]
    [Description("ATmega328P 24.3 / ATmega2560 26.3: \"When a positive edge occurs on the selected trigger signal, the ADC prescaler is reset and a conversion is started\"; 24.4 / 26.4 \"Three additional CPU clock cycles are used for synchronization logic\"; Table 24-1 / 26-1 \"Auto Triggered conversions 2 13.5\"")]
    public void Auto_Trigger_By_Tov0(string chip, int offset, int adps)
    {
        // "When a positive edge occurs on the selected trigger signal, the ADC prescaler is reset and a conversion is
        // started"; "Three additional CPU clock cycles are used for synchronization logic"; Table 24-1 "Auto Triggered
        // conversions 2 13.5". TOV0 rises at the start of cycle T (an IN in T reads it): the prescaler is reset at T + 3
        var n = Factor(adps);
        var rise = Tov0Rises(chip, adps);
        var reset = rise + 3;
        var complete = reset + 27 * n / 2;
        var run = Execute(chip, f => { TriggerPrefix(f, adps, out var t0); f.Out(300, TCCR0B_IO, t0).Lds(complete + offset, ADCSRA); }, complete + offset + 4);
        Assert.That(run.Value & (ADIF | ADSC), Is.EqualTo(offset < 0 ? ADSC : ADIF));
        Assert.That(run.Sampled.Last(), Is.EqualTo((ulong)(reset + 2 * n)), "sample-and-hold two ADC clocks after the reset");
    }

    // ---- The first conversion after ADEN, started by an auto trigger ----

    private static IEnumerable<TestCaseData> FirstAutoCases() => Around("First_Conversion_Auto_Triggered");

    [TestCaseSource(nameof(FirstAutoCases), Category = "ATmega328P 24.4; ATmega2560 26.4")]
    [Description("ATmega328P 24.4 / ATmega2560 26.4: \"The first conversion after the ADC is switched on (ADEN in ADCSRA is set) takes 25 ADC clock cycles\"; \"When Auto Triggering is used, the prescaler is reset when the trigger event occurs\"")]
    public void First_Conversion_Auto_Triggered(string chip, int offset)
    {
        // "The first conversion after the ADC is switched on (ADEN in ADCSRA is set) takes 25 ADC clock cycles", whatever
        // started it, from the first rising edge after the prescaler reset of the trigger: ADEN and ADATE with ADTS = 100
        // land at 31; ADCSRB = 100 with TOV0 set lands at 401, the reset is at 404, the edge at 405 (clk/2)
        const int n = 2, landing = 401;
        var reset = landing + 3;
        var start = reset + n / 2;
        var complete = start + 25 * n;
        var run = Execute(chip, f =>
        {
            var t0 = f.Reg(0x01);
            var mux = f.Reg(REFS0);
            var a = f.Reg(ADEN | ADATE | 1);
            var tov0 = f.Reg(0x04);
            f.Out(5, TCCR0B_IO, t0).Sts(8, ADMUX, mux).Sts(30, ADCSRA, a).Sts(landing - 1, ADCSRB, tov0).Lds(complete + offset, ADCSRA);
        }, complete + offset + 4);
        Assert.That(run.Value & (ADIF | ADSC), Is.EqualTo(offset < 0 ? ADSC : ADIF));
        Assert.That(run.Sampled.Last(), Is.EqualTo((ulong)(start + 27 * n / 2)), "sample-and-hold 13.5 ADC clocks after the start edge");
    }

    // ---- Free running ----

    private static IEnumerable<TestCaseData> FreeCases() => Around("Free_Running");

    [TestCaseSource(nameof(FreeCases), Category = "ATmega328P 24.4, Figure 24-7; ATmega2560 26.4, Figure 26-7")]
    [Description("ATmega328P 24.4 / ATmega2560 26.4: \"In Free Running mode, a new conversion will be started immediately after the conversion completes, while ADSC remains high\"; Figure 24-7 / 26-7")]
    public void Free_Running(string chip, int offset)
    {
        // "In Free Running mode, a new conversion will be started immediately after the conversion completes, while ADSC
        // remains high"; Figure 24-7: complete at 13, S/H 1.5 into the next. ADEN, ADSC and ADATE (ADTS = 000) land at
        // 11 with clk/2: the first ends at 62, the second at 88; ADIF is cleared by a write landing at 71
        const int n = 2, landing = 11;
        var first = landing + n / 2 + 25 * n;
        var second = first + 13 * n;
        var run = Execute(chip, f =>
        {
            var mux = f.Reg(REFS0);
            var a = f.Reg(ADEN | ADSC | ADATE | 1);
            var clear = f.Reg(ADEN | ADATE | ADIF | 1);
            f.Sts(5, ADMUX, mux).Sts(landing - 1, ADCSRA, a).Sts(70, ADCSRA, clear).Lds(second + offset, ADCSRA);
        }, second + offset + 4);
        Assert.That(run.Value & (ADIF | ADSC), Is.EqualTo(offset < 0 ? ADSC : ADIF | ADSC), "ADSC stays high; ADIF set at the second completion");
        Assert.That(run.Sampled.Take(2).ToArray(), Is.EqualTo(new[] { (ulong)(landing + 1 + 27), (ulong)(first + 3) }), "S/H at 13.5 in the first, 1.5 in the second");
    }

    [TestCaseSource(nameof(FreeAdscCases), Category = "ATmega328P 24.4; ATmega2560 26.4")]
    [Description("ATmega328P 24.4 / ATmega2560 26.4: \"In Free Running mode, a new conversion will be started immediately after the conversion completes, while ADSC remains high\"")]
    public void Free_Running_Keeps_Adsc_At_The_Completion(string chip, int offset)
    {
        // "while ADSC remains high": an LDS in the cycle of the first completion and around it reads ADSC set
        const int n = 2, landing = 11;
        var first = landing + n / 2 + 25 * n;
        var run = Execute(chip, f =>
        {
            var mux = f.Reg(REFS0);
            var a = f.Reg(ADEN | ADSC | ADATE | 1);
            f.Sts(5, ADMUX, mux).Sts(landing - 1, ADCSRA, a).Lds(first + offset, ADCSRA);
        }, first + offset + 4);
        Assert.That(run.Value & (ADIF | ADSC), Is.EqualTo(offset < 0 ? ADSC : ADIF | ADSC));
    }

    private static IEnumerable<TestCaseData> FreeAdscCases() => Around("Free_Running_Keeps_Adsc_At_The_Completion");

    private static IEnumerable<TestCaseData> ChannelCases() =>
        new[] { -20, -1, 0, 1 }.SelectMany(d => new[] { "m328", "m2560" }.Select(chip =>
            new TestCaseData(chip, d).SetName($"Free_Running_Channel_Change({chip}, ADMUX lands {d:+#;-#;0} from the completion)")));

    [TestCaseSource(nameof(ChannelCases), Category = "ATmega328P 24.5, 24.5.1; ATmega2560 26.5, 26.5.1")]
    [Description("ATmega328P 24.5 / ATmega2560 26.5: \"Once the conversion starts, the channel and reference selection is locked ... Continuous updating resumes in the last ADC clock cycle before the conversion completes\"; 24.5.1 / 26.5.1 \"Since the next conversion has already started automatically, the next result will reflect the previous channel selection\"")]
    public void Free_Running_Channel_Change(string chip, int delta)
    {
        // 24.5: the selection "is continuously updated until a conversion is started. Once the conversion starts, the
        // channel and reference selection is locked ... Continuous updating resumes in the last ADC clock cycle before the
        // conversion completes"; Figure 24-7: "MUX and REFS Update" at the start of the next conversion. A write that
        // lands during the first conversion, up to the completion at 62, selects for the second; one landing at 63 is
        // after the second started and waits for the third (24.5.1: "the next result will reflect the previous channel
        // selection"). The second's result is read by LDS ADCL between its completion (88) and the third's (114)
        const int n = 2, landing = 11;
        var first = landing + n / 2 + 25 * n;
        var second = first + 13 * n;
        var run = Execute(chip, f =>
        {
            var mux = f.Reg(REFS0);
            var a = f.Reg(ADEN | ADSC | ADATE | 1);
            var ch1 = f.Reg(REFS0 | 1);
            f.Sts(5, ADMUX, mux).Sts(landing - 1, ADCSRA, a).Sts(first + delta - 1, ADMUX, ch1).Lds(second + 4, ADCL);
        }, second + 8);
        Assert.That(run.Value, Is.EqualTo(delta <= 0 ? 0x66 : 0xCD), delta <= 0 ? "ADC1 (614) in the second result" : "ADC0 (205) still in the second result");
    }

    // ---- ATmega2560: differential conversions and CKADC2 ----

    private static IEnumerable<TestCaseData> CkAdc2Cases()
    {
        // ADEN lands at 11 with clk/2: the ADC clock rises at 12 + 2k, and CKADC2 is high from 12 + 4k to 14 + 4k (the
        // choice: low at the prescaler reset, toggled by each rising edge). ADSC lands at 100 .. 105
        foreach (var landing in new[] { 100, 101, 102, 103, 104, 105 })
        foreach (var offset in new[] { -1, 0, 1 })
            yield return new TestCaseData(landing, offset).SetName($"Mega2560_Differential_Ckadc2(ADSC lands at {landing}, read at {offset:+#;-#;0})");
    }

    [TestCaseSource(nameof(CkAdc2Cases), Category = "ATmega2560 26.4.1, Table 26-1")]
    [Description("ATmega2560 26.4.1: \"A conversion initiated by the user ... when CKADC2 is low will take the same amount of time as a single ended conversion (13 ADC clock cycles from the next prescaled clock cycle). A conversion initiated by the user when CKADC2 is high will take 14 ADC clock cycles\"; Table 26-1 \"Normal conversions, differential 1.5/2.5 13/14\"")]
    public void Mega2560_Differential_Ckadc2(int landing, int offset)
    {
        // 26.4.1: "Differential conversions are synchronized to the internal clock CKADC2 equal to half the ADC clock ...
        // the sample-and-hold occurs at a specific phase of CKADC2. A conversion initiated by the user ... when CKADC2 is
        // low will take the same amount of time as a single ended conversion (13 ADC clock cycles from the next prescaled
        // clock cycle). A conversion initiated by the user when CKADC2 is high will take 14 ADC clock cycles"; Table 26-1
        // "Normal conversions, differential 1.5/2.5 13/14". Whichever, the S/H falls on the same phase of CKADC2
        const int n = 2;
        var high = ((landing - 12) / 2 & 1) == 0;
        var start = landing % 2 == 0 ? landing + 2 : landing + 1;
        var complete = start + (high ? 14 : 13) * n;
        var sample = start + (high ? 5 : 3) * n / 2;
        var run = Execute("m2560", f =>
        {
            var mux = f.Reg(REFS0);
            var a = f.Reg(ADEN | ADSC | 1);
            var diff = f.Reg(REFS0 | 0x10); // MUX5:0 = 010000, ADC0 - ADC1, 1x
            var b = f.Reg(ADEN | ADSC | ADIF | 1);
            f.Sts(5, ADMUX, mux).Sts(10, ADCSRA, a).Sts(80, ADMUX, diff).Sts(landing - 1, ADCSRA, b).Lds(complete + offset, ADCSRA);
        }, complete + offset + 4);
        Assert.That(run.Value & (ADIF | ADSC), Is.EqualTo(offset < 0 ? ADSC : ADIF), $"{(high ? 14 : 13)} ADC clocks from the edge at {start}");
        Assert.That(run.Sampled.Skip(1).Take(2).ToArray(), Is.EqualTo(new[] { (ulong)sample, (ulong)sample }), "both sides sampled at 1.5 or 2.5 clocks");
        Assert.That((sample - 12 - 1) % 4, Is.EqualTo(2), "the same phase of CKADC2 for every start");
    }

    private static IEnumerable<TestCaseData> SingleEndedCkAdc2Cases() =>
        new[] { -1, 0, 1 }.Select(o => new TestCaseData(o).SetName($"Mega2560_Single_Ended_Ignores_Ckadc2(read at {o:+#;-#;0})"));

    [TestCaseSource(nameof(SingleEndedCkAdc2Cases), Category = "ATmega2560 26.4, Table 26-1")]
    [Description("ATmega2560 Table 26-1: \"Normal conversions, single ended 1.5 13\"")]
    public void Mega2560_Single_Ended_Ignores_Ckadc2(int offset)
    {
        // Table 26-1 "Normal conversions, single ended 1.5 13": ADSC landing at 100, where CKADC2 is high, starts at 102
        // and ends 13 ADC clocks later
        const int complete = 102 + 26;
        var run = Execute("m2560", f =>
        {
            var mux = f.Reg(REFS0);
            var a = f.Reg(ADEN | ADSC | 1);
            var b = f.Reg(ADEN | ADSC | ADIF | 1);
            f.Sts(5, ADMUX, mux).Sts(10, ADCSRA, a).Sts(99, ADCSRA, b).Lds(complete + offset, ADCSRA);
        }, complete + offset + 4);
        Assert.That(run.Value & (ADIF | ADSC), Is.EqualTo(offset < 0 ? ADSC : ADIF));
    }

    private static IEnumerable<TestCaseData> DiffFreeCases() =>
        new[] { -1, 0, 1 }.Select(o => new TestCaseData(o).SetName($"Mega2560_Differential_Free_Running_Takes_14(read at {o:+#;-#;0})"));

    [TestCaseSource(nameof(DiffFreeCases), Category = "ATmega2560 26.4.1")]
    [Description("ATmega2560 26.4.1: \"all automatically started (that is, all but the first) Free Running conversions will take 14 ADC clock cycles\"")]
    public void Mega2560_Differential_Free_Running_Takes_14(int offset)
    {
        // 26.4.1: "In Free Running mode, a new conversion is initiated immediately after the previous conversion
        // completes, and since CKADC2 is high at this time, all automatically started (that is, all but the first) Free
        // Running conversions will take 14 ADC clock cycles". A first conversion (single ended) ends at 62; the
        // differential free running chain is started by ADSC landing at 100 (13 or 14 clocks to 130 by the case above),
        // the next ends 14 clocks later at 158 and samples 2.5 clocks after 130
        const int first = 130, second = first + 28;
        var run = Execute("m2560", f =>
        {
            var mux = f.Reg(REFS0);
            var a = f.Reg(ADEN | ADSC | 1);
            var diff = f.Reg(REFS0 | 0x10);
            var b = f.Reg(ADEN | ADSC | ADATE | ADIF | 1);
            var clear = f.Reg(ADEN | ADATE | ADIF | 1);
            f.Sts(6, ADMUX, mux).Sts(10, ADCSRA, a).Sts(80, ADMUX, diff).Sts(99, ADCSRA, b).Sts(140, ADCSRA, clear).Lds(second + offset, ADCSRA);
        }, second + offset + 4);
        Assert.That(run.Value & (ADIF | ADSC), Is.EqualTo(offset < 0 ? ADSC : ADIF | ADSC));
        Assert.That(run.Sampled.Skip(3).Take(2).ToArray(), Is.EqualTo(new[] { (ulong)(first + 5), (ulong)(first + 5) }), "S/H 2.5 clocks into the automatic conversion");
    }

    // ---- Entering idle or ADC noise reduction (24.6 b, 10.3, 10.4; 26.6 2, 11.2, 11.3) ----

    private static IEnumerable<TestCaseData> SleepCases()
    {
        foreach (var chip in new[] { "m328", "m2560" })
        foreach (var mode in new[] { 0x01, 0x03 })
        foreach (var sleepAt in new[] { 40, 41 })
        foreach (var adate in new[] { false, true })
            yield return new TestCaseData(chip, mode, sleepAt, adate)
                .SetName($"Sleep_Entry_Starts_A_Conversion({chip}, {(mode == 1 ? "idle" : "ADC noise reduction")}, SLEEP in {sleepAt}{(adate ? ", ADATE free running" : "")})");
    }

    [TestCaseSource(nameof(SleepCases), Category = "ATmega328P 24.6, 10.3, 10.4; ATmega2560 26.6, 11.2, 11.3")]
    [Description("ATmega328P 10.3, 10.4 / ATmega2560 11.2, 11.3: \"If the ADC is enabled, a conversion starts automatically when this mode is entered\"; 24.6 b / 26.6 2 \"The ADC will start a conversion once the CPU has been halted\"")]
    public void Sleep_Entry_Starts_A_Conversion(string chip, int mode, int sleepAt, bool adate)
    {
        // "If the ADC is enabled, a conversion starts automatically when this mode is entered" (10.3, 10.4); "The ADC will
        // start a conversion once the CPU has been halted" (24.6 b). SLEEP is one cycle and the mode is entered at its
        // end; the conversion starts at the first rising edge of the ADC clock after that moment (the choice for an edge
        // on that very moment, as for ADSC) and, as the first after ADEN, takes 25 clocks. ADEN lands at 11 with clk/2:
        // edges at 12 + 2k. SLEEP in 40 enters at 41 (start 42); SLEEP in 41 enters at 42, an edge (start 44)
        const int landing = 11;
        var entered = sleepAt + 1;
        var start = entered % 2 == 0 ? entered + 2 : entered + 1;
        var complete = start + 50;
        var run = Make(chip);
        var f = new Firmware();
        var mux = f.Reg(REFS0);
        var a = f.Reg(ADEN | (adate ? ADATE : 0) | 1);
        var se = f.Reg(mode);
        f.Sts(5, ADMUX, mux).Sts(landing - 1, ADCSRA, a).Out(20, SMCR_IO, se).Sleep(sleepAt);
        run.Board.WithAsm(f.Source);
        run.Board.RunCycles(entered);
        Assert.That(run.Cpu.IsSleeping, Is.True);
        var flags = new List<int>();
        for (var cycle = entered; cycle < complete + 30; cycle++)
        {
            flags.Add(run.Board.Data[ADCSRA]);
            run.Board.RunCycles(1);
        }
        Assert.That(flags.FindIndex(v => (v & ADIF) != 0) + entered, Is.EqualTo(complete), "ADIF from the start of the completion's cycle");
        Assert.That(run.Sampled.First(), Is.EqualTo((ulong)(start + 27)), "S/H 13.5 ADC clocks after the start edge");
        if (adate) Assert.That(run.Sampled.Skip(1).First(), Is.EqualTo((ulong)(complete + 3)), "free running goes on: S/H 1.5 clocks into the next");
        else Assert.That(run.Sampled, Has.Count.EqualTo(1), "a single conversion");
    }
}
