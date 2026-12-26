using System.Text;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth audit, recheck of the ledger lines carried over unchanged: the ADC of the ATtiny13A (DS40002307A, chapter 14)
/// with firmware on the ATtiny13 preset. The write is made by OUT in its only cycle or by STS in its second, the read by
/// IN in its only cycle or by LDS in its second; a write in cycle W lands at the start of W + 1. The first instruction
/// runs in cycle 0.
/// </summary>
[TestFixture]
public class Audit5RecheckAdcATiny13Tests
{
    const int ADCL = 0x04, ADCH = 0x05, ADCSRA = 0x06, ADMUX = 0x07;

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
            // The 1 KB of flash holds no long run of NOPs: LDI and K rounds of DEC, BRNE take 3K cycles
            while (to - T >= 9)
            {
                var k = Math.Min(255, (to - T) / 3);
                var label = $"d{T}";
                Op($"ldi r25, {k}", 1).Op($"{label}: dec r25", 0).Op($"brne {label}", 3 * k - 1);
            }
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

    // ---------------------------------------------------------------- Table 14-4

    static IEnumerable<TestCaseData> PrescalerRows()
    {
        foreach (var (adps, factor) in new[] { (0, 2), (1, 2), (3, 8), (4, 16), (5, 32), (6, 64), (7, 128) })
        foreach (var sts in new[] { false, true })
        foreach (var lds in new[] { false, true })
        foreach (var offset in new[] { -1, 0, 1 })
            yield return new TestCaseData(adps, factor, sts, lds, offset)
                .SetName($"Adps_Division_Factor(ADPS {Convert.ToString(adps, 2).PadLeft(3, '0')}, factor {factor}: {(sts ? "STS" : "OUT")} then {(lds ? "LDS" : "IN")} at {(offset < 0 ? "the cycle before" : offset == 0 ? "the cycle of" : "the cycle after")})");
    }

    [TestCaseSource(nameof(PrescalerRows))]
    [Description("14.12.2 Table 14-4 ADC Prescaler Selections: ADPS 000 2, 001 2, 011 8, 100 16, 101 32, 110 64, 111 128; 14.5 \"The prescaler starts counting from the moment the ADC is switched on by setting the ADEN bit\", \"The first conversion after the ADC is switched on ... takes 25 ADC clock cycles\"; the ADC clock rises half a period after the prescaler's reset (Figure 14-6, Table 14-1)")]
    public void Adps_Division_Factor(int adps, int factor, bool sts, bool lds, int offset)
    {
        // ADEN | ADSC written in cycle 4 lands at 5; the first edge factor / 2 later, the completion 25 clocks after it
        var complete = 5 + factor / 2 + 25 * factor;
        var sampled = new List<ulong>();
        var p = new Prog().Ldi(16, 0xC0 | adps).Write(ADCSRA, 16, sts, 4).Read(ADCSRA, 20, lds, complete + offset);
        var sim = Run(p, s => s.Adc.ReadChannelVolts = _ => { sampled.Add(s.Cpu.EventCycle); return 1.0; });
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo((offset < 0 ? 0xC0 : 0x90) | adps), "ADSC up to the completion, then ADIF");
            Assert.That(sampled, Is.EqualTo(new[] { (ulong)(5 + factor / 2 + 27 * factor / 2) }), "sample-and-hold 13.5 ADC clocks after the start edge");
        });
    }

    // ---------------------------------------------------------------- 14.6 updating resumes before the completion

    // Free running at clk/4 from OUT in 4: samples at 61, 113, 165 (Audit5AdcTiny13TimingTests.Free_Running_Samples), the
    // completions at 107 and 159. ADMUX = ADC1 lands at `landing`
    [TestCase(false, 63, new[] { 0, 1, 1 }, TestName = "Updating_Resumes_Before_The_Completion(OUT landing at 63, during the first conversion: the next takes it)")]
    [TestCase(false, 106, new[] { 0, 1, 1 }, TestName = "Updating_Resumes_Before_The_Completion(OUT landing at 106, in the last ADC clock: the next takes it)")]
    [TestCase(true, 106, new[] { 0, 1, 1 }, TestName = "Updating_Resumes_Before_The_Completion(STS landing at 106, in the last ADC clock: the next takes it)")]
    [TestCase(false, 107, new[] { 0, 1, 1 }, TestName = "Updating_Resumes_Before_The_Completion(OUT landing at 107, with the completion: the write first, by the rule)")]
    [TestCase(false, 108, new[] { 0, 0, 1 }, TestName = "Updating_Resumes_Before_The_Completion(OUT landing at 108, after the completion: the one after)")]
    [TestCase(true, 108, new[] { 0, 0, 1 }, TestName = "Updating_Resumes_Before_The_Completion(STS landing at 108, after the completion: the one after)")]
    [Description("14.6: \"Continuous updating resumes in the last ADC clock cycle before the conversion completes (ADIF in ADCSRA is set)\"; 14.6.1 \"Since the next conversion has already started automatically, the next result will reflect the previous channel selection. Subsequent conversions will reflect the new channel selection\"")]
    public void Updating_Resumes_Before_The_Completion(bool sts, int landing, int[] channels)
    {
        var got = new List<int>();
        var p = new Prog().Ldi(16, 0xE2).Ldi(17, 0x01).Write(ADCSRA, 16, false, 4).Write(ADMUX, 17, sts, landing - 1).Pad(200);
        Run(p, s => s.Adc.ReadChannelVolts = ch => { got.Add(ch); return 1.0; });
        Assert.That(got, Is.EqualTo(channels));
    }

    // ---------------------------------------------------------------- 14.12.3 initial value of ADCH and ADCL after a reset

    [Test(Description = "14.12.3 ADCL and ADCH: Initial Value 0 in every bit, also after a reset that follows a conversion")]
    public void Data_Registers_Reset_To_Zero()
    {
        var sim = new ATtiny13Simulation();
        sim.Adc.ChannelValues[0] = 3.0; // 614 = 0x266
        sim.WithAsm("""
            ldi r16, 0xC2
            out 0x06, r16
            wait:
            sbis 0x06, 4
            rjmp wait
            in r20, 0x04
            in r21, 0x05
            break
            """);
        sim.RunToBreak();
        Assert.That((sim.Data[20], sim.Data[21]), Is.EqualTo(((byte)0x66, (byte)0x02)), "a result before the reset");
        sim.Reset();
        Assert.That((sim.Cpu.ReadData(ADCL + 0x20), sim.Cpu.ReadData(ADCH + 0x20)), Is.EqualTo(((byte)0, (byte)0)));
    }
}
