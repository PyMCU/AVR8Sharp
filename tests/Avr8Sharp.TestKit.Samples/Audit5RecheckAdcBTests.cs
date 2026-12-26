using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth audit, recheck of the ADC lines of the ATtiny25/45/85 (chapter 17) and ATtiny24/44/84 (chapter 16) that the
/// pass carried over unchanged: the statements whose citations were host writes, another chip or a case the
/// datasheet contradicts, pinned again by firmware. Each access is placed in the cycle given (STS and LDS make theirs in
/// their second cycle); a write lands at the end of its cycle. ATtiny85 at clk/8: ADEN by OUT in cycle 1 lands at 2 and
/// the ADC clock rises at 6 + 8k. ATtiny84 at clk/4: ADEN in cycle 10 lands at 11, the clock rises at 13 + 4k.
/// </summary>
[TestFixture]
public class Audit5RecheckAdcBTests
{
    const int ADCSRB = 0x03, ADCL = 0x04, ADCH = 0x05, ADCSRA = 0x06, ADMUX = 0x07;
    const int ADSC = 0x40, ADIF = 0x10;

    // A write by OUT (access in cycle at) or STS (access in its second cycle), its LDI of register reg in cycle ldi
    static IEnumerable<(int At, string Asm)> W(int at, int io, int value, bool sts = false, int reg = 16, int ldi = -1)
    {
        yield return (ldi >= 0 ? ldi : at - (sts ? 2 : 1), $"ldi r{reg}, 0x{value:X2}");
        yield return (at, sts ? $"sts 0x{io + 0x20:X2}, r{reg}" : $"out 0x{io:X2}, r{reg}");
    }

    static IEnumerable<(int At, string Asm)> R(int at, int io, bool lds, int reg = 20)
    {
        yield return (at, lds ? $"lds r{reg}, 0x{io + 0x20:X2}" : $"in r{reg}, 0x{io:X2}");
    }

    static string Program(IEnumerable<(int At, string Asm)> steps, out int last)
    {
        var text = new System.Text.StringBuilder();
        var cycle = 0;
        last = 0;
        foreach (var (at, asm) in steps.OrderBy(s => s.At))
        {
            var two = asm.StartsWith("sts") || asm.StartsWith("lds");
            var first = at - (two ? 1 : 0);
            Assert.That(first, Is.GreaterThanOrEqualTo(cycle), $"'{asm}' at {at} overlaps the instruction before");
            text.Append(string.Concat(Enumerable.Repeat("nop\n", first - cycle))).Append(asm).Append('\n');
            cycle = first + (two ? 2 : 1);
            last = at;
        }
        return text.Append("hang: rjmp hang\n").ToString();
    }

    static AvrTestSimulation Run(string chip, IEnumerable<(int At, string Asm)> steps, Action<AdcPeripheral>? setup = null)
    {
        AvrTestSimulation sim = chip == "t85" ? new ATtiny85Simulation() : ATtinyX4Simulation.ATtiny84();
        setup?.Invoke(sim is ATtiny85Simulation t ? t.Adc : ((ATtinyX4Simulation)sim).Adc);
        sim.WithAsm(Program(steps, out var last));
        sim.RunCycles(last + 8);
        return sim;
    }

    // (chip, write by STS, read by LDS, read cycle relative to the ADLAR write)
    static IEnumerable<TestCaseData> AdlarCases()
    {
        foreach (var chip in new[] { "t85", "t84" })
        foreach (var sts in new[] { false, true })
        foreach (var (lds, read) in new[] { (false, -1), (true, -1), (false, 1), (true, 2) })
            yield return new TestCaseData(chip, sts, lds, read)
                .SetName($"{chip} ADLAR by {(sts ? "STS" : "OUT")}, ADCH by {(lds ? "LDS" : "IN")} {(read < 0 ? "before" : $"{read} after")}");
    }

    [TestCaseSource(nameof(AdlarCases))]
    [Description("ATtiny85 17.13.1 ADLAR and ATtiny84 16.13.4 ADLAR: \"Changing the ADLAR bit will affect the ADC Data Register immediately, " +
                 "regardless of any ongoing conversions.\" The first result, ADC1 at 1.0 V, is 205 (0x0CD); a second conversion is in " +
                 "progress when ADLAR is written (in ADMUX at cycle 240 on the ATtiny85, in ADCSRB at 140 on the ATtiny84): ADCH reads 0x00 " +
                 "before the landing and 0x33 (ADC9:2) in the first cycle after it")]
    public void Adlar_Changes_The_Data_Register_At_The_Landing(string chip, bool sts, bool lds, int read)
    {
        var t85 = chip == "t85";
        var w = t85 ? 240 : 140;
        var at = read < 0 ? w - (sts ? 2 : 1) : w + read;
        var steps = t85
            ? W(1, ADCSRA, 0xC3).Concat(W(3, ADMUX, 0x01)).Concat(W(208, ADCSRA, 0xD3))   // second conversion 214..318
                .Concat(W(w, ADMUX, 0x21, sts, 17, w - 5))
            : W(5, ADMUX, 0x01).Concat(W(10, ADCSRA, 0xC2)).Concat(W(120, ADCSRA, 0xD2))  // second conversion 125..177
                .Concat(W(w, ADCSRB, 0x10, sts, 17, w - 5));
        var sim = Run(chip, steps.Concat(R(at, ADCH, lds)).Concat(R(w + 10, ADCSRA, false, 21)), adc => adc.ChannelValues[1] = 1.0);
        Assert.That(sim.Data[21] & ADSC, Is.EqualTo(ADSC), "precondition: a conversion is in progress");
        Assert.That(sim.Data[20], Is.EqualTo(read < 0 ? 0x00 : 0x33), $"ADCH in cycle {at}");
    }

    static IEnumerable<TestCaseData> FreeRunningCases()
    {
        foreach (var sts in new[] { false, true })
        foreach (var at in new[] { 190, 200, 205, 206 })
            yield return new TestCaseData(sts, at).SetName($"t85 free running, ADMUX by {(sts ? "STS" : "OUT")} in cycle {at}");
    }

    [TestCaseSource(nameof(FreeRunningCases))]
    [Description("ATtiny85 17.6: \"Continuous updating resumes in the last ADC clock cycle before the conversion completes (ADIF in ADCSRA is " +
                 "set)\"; 17.6.1: in Free Running mode \"always select the channel before starting the first conversion. The channel selection " +
                 "may be changed one ADC clock cycle after writing one to ADSC. However, the simplest method is to wait for the first conversion " +
                 "to complete, and then change the channel selection. Since the next conversion has already started automatically, the next " +
                 "result will reflect the previous channel selection. Subsequent conversions will reflect the new channel selection.\" Free " +
                 "running from cycle 1: conversions complete at 206, 310 and 414. ADC2 written in cycle 190, 200 (the last ADC clock) or 205 " +
                 "lands before the completion and reaches the conversion that ends at 310; written in 206 it lands after it and reaches the one " +
                 "that ends at 414")]
    public void Free_Running_Channel_Written_Around_The_Completion(bool sts, int at)
    {
        var sim = Run("t85", W(1, ADCSRA, 0xE3).Concat(W(3, ADMUX, 0x01)).Concat(W(at, ADMUX, 0x02, sts, 17, 150))
                .Concat(R(311, ADCH, false)).Concat(R(415, ADCH, false, 21)),
            adc => { adc.ChannelValues[1] = 1.0; adc.ChannelValues[2] = 2.0; });
        Assert.That((sim.Data[20], sim.Data[21]), Is.EqualTo(at < 206 ? (1, 1) : (0, 1)),
            "ADCH of the results ending at 310 and 414: 0 for ADC1 (205), 1 for ADC2 (410)");
    }

    static IEnumerable<TestCaseData> ReenableCases()
    {
        foreach (var sts in new[] { false, true })
        foreach (var lds in new[] { false, true })
        foreach (var offset in new[] { -1, 0, 1 })
            yield return new TestCaseData(sts, lds, offset)
                .SetName($"t85 ADEN set again by {(sts ? "STS" : "OUT")}, ADCSRA by {(lds ? "LDS" : "IN")} at completion {offset:+0;-0;0}");
    }

    [TestCaseSource(nameof(ReenableCases))]
    [Description("ATtiny85 17.5: \"The prescaler starts counting from the moment the ADC is switched on by setting the ADEN bit in ADCSRA. " +
                 "The prescaler keeps running for as long as the ADEN bit is set, and is continuously reset when ADEN is low\"; 17.13.2 ADSC: " +
                 "the first conversion after the ADC has been enabled takes 25 ADC clocks. ADEN | ADSC lands at 2, ADEN is cleared landing at " +
                 "51, ADEN | ADSC again lands at 61: the clock rises at 65 + 8k and the conversion completes at 65 + 200 = 265")]
    public void Aden_Set_Again_Restarts_The_Prescaler_At_The_Landing(bool sts, bool lds, int offset)
    {
        var read = 265 + offset;
        var v = Run("t85", W(1, ADCSRA, 0xC3).Concat(W(50, ADCSRA, 0x03)).Concat(W(60, ADCSRA, 0xC3, sts, 17, 55)).Concat(R(read, ADCSRA, lds)))
            .Data[20];
        Assert.That(v & (ADSC | ADIF), Is.EqualTo(offset < 0 ? ADSC : ADIF), $"ADCSRA 0x{v:X2} in cycle {read}");
    }

    [Test(Description = "ATtiny85 17.3: \"The ADC is enabled by setting the ADC Enable bit, ADEN in ADCSRA\"; 17.13.2 ADEN: \"Writing this bit " +
                        "to one enables the ADC. By writing it to zero, the ADC is turned off.\" ADSC written by OUT with ADEN clear in cycle 1 " +
                        "starts nothing (ADSC reads zero in 2, no ADIF by 300); ADEN | ADSC in cycle 310 lands at 311, the clock rises at 315 " +
                        "and the first conversion completes at 515")]
    public void Adsc_Without_Aden_Starts_Nothing_By_Firmware()
    {
        var sim = Run("t85", W(1, ADCSRA, 0x43).Concat(R(2, ADCSRA, false)).Concat(R(300, ADCSRA, false, 21))
            .Concat(W(310, ADCSRA, 0xC3, false, 17, 305)).Concat(R(514, ADCSRA, false, 22)).Concat(R(515, ADCSRA, false, 23)));
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20] & (ADSC | ADIF), Is.Zero, "ADSC without ADEN: nothing in progress");
            Assert.That(sim.Data[21] & (ADSC | ADIF), Is.Zero, "and nothing completed");
            Assert.That(sim.Data[22] & (ADSC | ADIF), Is.EqualTo(ADSC), "with ADEN: converting");
            Assert.That(sim.Data[23] & (ADSC | ADIF), Is.EqualTo(ADIF), "a first conversion, 25 ADC clocks");
        });
    }

    [TestCase(0x40, true, Description = "Table 17-3 X01: \"External Voltage Reference at PB0 (AREF) pin, Internal Voltage Reference turned off\"")]
    [TestCase(0x50, true, Description = "Table 17-3 X01 with REFS2 set")]
    [TestCase(0xD0, true, Description = "Table 17-3 111: \"Internal 2.56V Voltage Reference with external bypass capacitor at PB0 (AREF) pin\"")]
    [TestCase(0x90, false, Description = "Table 17-3 110: \"Internal 2.56V Voltage Reference without external bypass capacitor, disconnected from PB0 (AREF)\"")]
    [TestCase(0x80, false, Description = "Table 17-3 010: internal 1.1 V")]
    [TestCase(0x00, false, Description = "Table 17-3 X00: \"VCC used as Voltage Reference, disconnected from PB0 (AREF)\"")]
    [Description("ATtiny85 10.3.1 Port B, Bit 0: \"AREF: External Analog Reference for ADC. Pullup and output driver are disabled on PB0 when " +
                 "the pin is used as an external reference or Internal Voltage Reference with external capacitor at the AREF pin\"; 17.3: " +
                 "\"The internal 2.56V reference may also be decoupled by an external capacitor at the AREF pin to improve noise immunity\". " +
                 "With ADEN set by firmware first (17.3: selections go into effect once ADEN is set), PB0 as a driven-high output and as an " +
                 "input with pull-up; both come back with VCC selected")]
    public void Attiny85_Pb0_Taken_By_The_Selection_With_Aden_Set(int admux, bool taken)
    {
        foreach (var output in new[] { true, false })
        {
            var tiny = new ATtiny85Simulation();
            tiny.WithAsm($@"
                ldi  r16, 0x80
                out  0x06, r16      ; ADCSRA: ADEN
                ldi  r16, 0x{(output ? 1 : 0):X2}
                out  0x17, r16      ; DDRB
                ldi  r16, 0x01
                out  0x18, r16      ; PORTB: PORTB0
                ldi  r16, 0x{admux:X2}
                out  0x07, r16      ; ADMUX
                nop
                ldi  r16, 0x00
                out  0x07, r16      ; ADMUX: VCC
            hang:
                rjmp hang
            ");
            var kept = output ? PinState.High : PinState.InputPullup;
            tiny.RunCycles(9);
            Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(taken ? PinState.Input : kept), $"{(output ? "output" : "pull-up")}, ADMUX 0x{admux:X2}");
            tiny.RunCycles(4);
            Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(kept), "given back with VCC selected");
        }
    }
}
