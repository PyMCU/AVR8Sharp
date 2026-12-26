using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega48A/PA/88A/PA/168A/PA/328/P Silicon Errata (DS80000855C), 2.4.1 "Analog MUX Can Be Turned Off When Setting the ACME
/// Bit", all silicon revisions: "If the ACME (Analog Comparator Multiplexer Enabled) bit in ADCSRB is set while MUX3 in ADMUX
/// is '1' (ADMUX[3:0]=1xxx), all MUXs are turned off until the ACME bit is cleared." The inputs are then connected to
/// nothing, which the erratum gives no level for: the ADC converts 0 V and the comparator keeps ACO (choices).
/// </summary>
[TestFixture]
public class Mega328AcmeMux3ErratumTests
{
    // Two conversions, before and after ACME is cleared; the temperature sensor (MUX3:0 = 1000) against AVCC reads 64
    static (int First, int Second) Convert(string setup)
    {
        var uno = new ArduinoUnoSimulation();
        uno.Adc.ChannelValues[0] = 2.5;
        uno.WithAsm(setup + @"
            rcall convert
            mov  r24, r20
            mov  r25, r21
            ldi  r16, 0x00
            sts  0x7b, r16      ; ACME cleared
            rcall convert
            break
        convert:
            ldi  r16, 0xc7
            sts  0x7a, r16      ; ADEN, ADSC, clk/128
        wait:
            lds  r16, 0x7a
            sbrc r16, 6
            rjmp wait
            lds  r20, 0x78
            lds  r21, 0x79
            ret
        ");
        uno.RunToBreak();
        return (uno.Data[24] | uno.Data[25] << 8, uno.Data[20] | uno.Data[21] << 8);
    }

    [Test(Description = "ACME set while MUX3 is 1: the ADC's input multiplexer is off, the conversion reads 0; clearing ACME turns it back on")]
    public void Acme_Set_With_Mux3_Turns_The_Adc_Multiplexer_Off()
    {
        var (first, second) = Convert("ldi r16, 0x48\nsts 0x7c, r16\nldi r16, 0x40\nsts 0x7b, r16\n");
        Assert.Multiple(() =>
        {
            Assert.That(first, Is.Zero, "the multiplexers off");
            Assert.That(second, Is.EqualTo(64), "on again with ACME cleared");
        });
    }

    [Test(Description = "Clearing MUX3 afterwards does not turn the multiplexers back on: \"until the ACME bit is cleared\"")]
    public void Clearing_Mux3_Is_Not_Enough()
    {
        var (first, second) = Convert("ldi r16, 0x48\nsts 0x7c, r16\nldi r16, 0x40\nsts 0x7b, r16\nsts 0x7c, r16\n");
        Assert.Multiple(() =>
        {
            Assert.That(first, Is.Zero, "ADC0 at 2.5 V, but the multiplexers are still off");
            Assert.That(second, Is.EqualTo(512));
        });
    }

    [Test(Description = "The workaround: \"Clear the MUX3 bit before setting the ACME bit\"; MUX3 set while ACME is already set turns nothing off")]
    public void Acme_Set_Before_Mux3_Leaves_The_Multiplexers_On()
    {
        var (first, _) = Convert("ldi r16, 0x40\nsts 0x7b, r16\nldi r16, 0x48\nsts 0x7c, r16\n");
        Assert.That(first, Is.EqualTo(64));
    }

    [Test(Description = "The comparator: with ACME set while MUX3 was 1 its multiplexed negative input is off and ACO keeps its value; cleared, AIN1; set with MUX3 clear, the channel")]
    public void The_Comparator_Multiplexer()
    {
        var uno = new ArduinoUnoSimulation();
        var cpu = uno.Cpu;
        uno.Comparator.Ain1Volts = 3.0;
        uno.Comparator.Ain0Volts = 2.0;      // below AIN1: ACO 0
        uno.Adc.ChannelValues[1] = 1.0;      // below AIN0: ADC1 would give ACO 1
        uno.RunCycles(4);
        cpu.WriteData(0x7c, 0x09);           // MUX3 | MUX0
        cpu.WriteData(0x7b, 0x40);           // ACME set while MUX3 is 1
        uno.RunCycles(4);
        Assert.That(cpu.ReadData(0x50) & 0x20, Is.Zero, "the multiplexers off: ACO kept");
        cpu.WriteData(0x7b, 0x00);
        cpu.WriteData(0x7c, 0x01);
        cpu.WriteData(0x7b, 0x40);           // ACME set with MUX3 clear: ADC1
        uno.RunCycles(4);
        Assert.That(cpu.ReadData(0x50) & 0x20, Is.EqualTo(0x20), "ADC1 on the negative input");
        cpu.WriteData(0x7c, 0x09);           // MUX3 set while ACME is set: nothing turned off, MUX2:0 still select ADC1
        uno.RunCycles(4);
        Assert.That(cpu.ReadData(0x50) & 0x20, Is.EqualTo(0x20));
    }

    [Test(Description = "The ATmega2560's errata chapter has no such erratum: ACME with MUX3 set selects the channel as usual")]
    public void The_Mega2560_Is_Not_Affected()
    {
        var mega = new ArduinoMegaSimulation();
        var cpu = mega.Cpu;
        mega.Comparator.Ain1Volts = 3.0;
        mega.Comparator.Ain0Volts = 2.0;
        mega.Adc.ChannelValues[1] = 1.0;
        cpu.WriteData(0x7c, 0x09);
        cpu.WriteData(0x7b, 0x40);
        mega.RunCycles(4);
        Assert.That(cpu.ReadData(0x50) & 0x20, Is.EqualTo(0x20));
    }
}
