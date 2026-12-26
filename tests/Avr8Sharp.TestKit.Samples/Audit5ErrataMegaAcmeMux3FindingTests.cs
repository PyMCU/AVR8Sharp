using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P silicon errata DS80000855C, 2.4.1, all silicon revisions (A, B, D): "If the ACME (Analog Comparator
/// Multiplexer Enabled) bit in ADCSRB is set while MUX3 in ADMUX is '1' (ADMUX[3:0]=1xxx), all MUXs are turned off
/// until the ACME bit is cleared." With the multiplexers off, no ADCn pin reaches the comparator's negative input or the
/// ADC, so what firmware reads does not follow the voltage on the channel MUX2:0 name. Firmware makes every write (STS:
/// ADMUX and ADCSRB are out of OUT's reach) and reads ACSR by IN and by LDS.
/// </summary>
[TestFixture]
public class Audit5ErrataMegaAcmeMux3FindingTests
{
    // ADMUX = 0x08 (MUX3 set, MUX2:0 = ADC0), then ACME set; with `clearMux3` ADMUX = 0x00 afterwards, ACME still set
    static (int In, int Lds) Run(double adc0, bool clearMux3)
    {
        var uno = new ArduinoUnoSimulation();
        uno.Comparator.Ain0Volts = 2.5;
        uno.Comparator.Ain1Volts = 1.0;
        uno.Adc.ChannelValues[0] = adc0;
        uno.WithAsm(
            "ldi r16, 0x08\nsts 0x7C, r16\n" +
            "ldi r16, 0x40\nsts 0x7B, r16\n" +
            (clearMux3 ? "ldi r16, 0x00\nsts 0x7C, r16\n" : "") +
            "nop\nnop\nnop\nnop\nnop\nnop\n" +
            "in r20, 0x30\nlds r21, 0x50\nhold: rjmp hold\n");
        uno.RunCycles(40);
        return (uno.Data[20] & 0x20, uno.Data[21] & 0x20);
    }

    [TestCase(false, TestName = "Errata_2_4_1_ACME_set_with_MUX3_set_ACO_does_not_follow_ADC0")]
    [TestCase(true, TestName = "Errata_2_4_1_MUX3_cleared_after_ACME_ACO_still_does_not_follow_ADC0")]
    [Test(Description = "DS80000855C 2.4.1 Analog MUX Can Be Turned Off When Setting the ACME Bit: \"If the ACME (Analog Comparator " +
                        "Multiplexer Enabled) bit in ADCSRB is set while MUX3 in ADMUX is '1' (ADMUX[3:0]=1xxx), all MUXs are turned off " +
                        "until the ACME bit is cleared.\" ATmega328P Rev. A, B and D. ACO (read by IN and by LDS) cannot follow ADC0 at 4 V " +
                        "against 1 V when no multiplexer connects it")]
    public void Acme_Set_With_Mux3_Set_Turns_The_Multiplexer_Off(bool clearMux3)
    {
        var high = Run(4.0, clearMux3);
        var low = Run(1.0, clearMux3);
        Assert.That(high.In, Is.EqualTo(high.Lds), "IN and LDS read the same ACO");
        Assert.That(high, Is.EqualTo(low), "ACO follows ADC0 although the multiplexers are off");
    }

    // ADMUX = 0x48 (AVCC, MUX3), ACME set, ADMUX = 0x40 (AVCC, ADC0), then ADEN and ADSC at clk/128; ADCL, ADCH by LDS
    static int Convert(double adc0)
    {
        var uno = new ArduinoUnoSimulation();
        uno.Adc.ChannelValues[0] = adc0;
        uno.WithAsm(
            "ldi r16, 0x48\nsts 0x7C, r16\n" +
            "ldi r16, 0x40\nsts 0x7B, r16\n" +
            "ldi r16, 0x40\nsts 0x7C, r16\n" +
            "ldi r16, 0xC7\nsts 0x7A, r16\n" +
            "wait: lds r16, 0x7A\nsbrc r16, 6\nrjmp wait\n" +
            "lds r20, 0x78\nlds r21, 0x79\nhold: rjmp hold\n");
        uno.RunCycles(30 * 128);
        Assert.That(uno.Data[16] & 0x40, Is.Zero, "the conversion finished");
        return uno.Data[20] | uno.Data[21] << 8;
    }

    [Test(Description = "DS80000855C 2.4.1: \"If the ACME ... bit in ADCSRB is set while MUX3 in ADMUX is '1' (ADMUX[3:0]=1xxx), all MUXs " +
                        "are turned off until the ACME bit is cleared.\" ATmega328P Rev. A, B and D. With ACME still set, a conversion of " +
                        "ADC0 after MUX3 is cleared cannot follow ADC0 at 4 V against 1 V")]
    public void Errata_2_4_1_Adc_Conversion_Does_Not_Follow_Adc0_Until_Acme_Is_Cleared()
    {
        Assert.That(Convert(4.0), Is.EqualTo(Convert(1.0)), "the conversion follows ADC0 although the multiplexers are off");
    }
}
