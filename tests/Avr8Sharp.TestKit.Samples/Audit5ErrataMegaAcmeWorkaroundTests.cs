using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P silicon errata DS80000855C, 2.4.1, the parts the emulator already follows: the work around ("Clear the MUX3
/// bit before setting the ACME bit") leaves the multiplexer on, and clearing ACME ends the condition. Firmware makes every
/// write by STS and reads ACSR by IN and by LDS.
/// </summary>
[TestFixture]
public class Audit5ErrataMegaAcmeWorkaroundTests
{
    static (int In, int Lds) Run(double adc0, string program)
    {
        var uno = new ArduinoUnoSimulation();
        uno.Comparator.Ain0Volts = 2.5;
        uno.Comparator.Ain1Volts = 1.0;
        uno.Adc.ChannelValues[0] = adc0;
        uno.WithAsm(program + "nop\nnop\nnop\nnop\nnop\nnop\nin r20, 0x30\nlds r21, 0x50\nhold: rjmp hold\n");
        uno.RunCycles(60);
        return (uno.Data[20] & 0x20, uno.Data[21] & 0x20);
    }

    [Test(Description = "DS80000855C 2.4.1, Work around: \"Clear the MUX3 bit before setting the ACME bit.\" ADMUX = 0x00, then ACME: " +
                        "MUX2:0 select ADC0 (datasheet Table 23-1), ACO 0 with ADC0 at 4 V above AIN0 at 2.5 V, 1 with ADC0 at 1 V")]
    public void Mux3_Cleared_Before_Acme_Keeps_The_Multiplexer_On()
    {
        const string program = "ldi r16, 0x00\nsts 0x7C, r16\nldi r16, 0x40\nsts 0x7B, r16\n";
        Assert.That(Run(4.0, program), Is.EqualTo((0, 0)));
        Assert.That(Run(1.0, program), Is.EqualTo((0x20, 0x20)));
    }

    [Test(Description = "DS80000855C 2.4.1: \"all MUXs are turned off until the ACME bit is cleared.\" ACME set with MUX3 set, then ACME " +
                        "cleared, MUX3 cleared and ACME set again: the multiplexer selects ADC0 once more")]
    public void Clearing_Acme_Ends_The_Condition()
    {
        const string program =
            "ldi r16, 0x08\nsts 0x7C, r16\nldi r16, 0x40\nsts 0x7B, r16\n" +
            "ldi r16, 0x00\nsts 0x7B, r16\nsts 0x7C, r16\nldi r16, 0x40\nsts 0x7B, r16\n";
        Assert.That(Run(4.0, program), Is.EqualTo((0, 0)));
        Assert.That(Run(1.0, program), Is.EqualTo((0x20, 0x20)));
    }

    [Test(Description = "DS80000855C 2.4.1: once ACME is cleared the condition ends; datasheet 23.2: \"If ACME is cleared or ADEN is set, " +
                        "AIN1 is applied to the negative input\". ACME set with MUX3 set, then cleared: ACO compares AIN0 2.5 V with AIN1 1.0 V")]
    public void Acme_Cleared_Applies_Ain1()
    {
        const string program = "ldi r16, 0x08\nsts 0x7C, r16\nldi r16, 0x40\nsts 0x7B, r16\nldi r16, 0x00\nsts 0x7B, r16\n";
        Assert.That(Run(4.0, program), Is.EqualTo((0x20, 0x20)));
    }
}
