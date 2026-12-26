using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>The analog comparator while PRADC shuts the ADC down.</summary>
[TestFixture]
public class ComparatorPradcTests
{
    // From the audit of the core chapters, as written there
    [Test(Description = "11.10.2, PRR0 bit 0 PRADC: \"Writing a logic one to this bit shuts down the ADC. ... The analog comparator " +
                        "cannot use the ADC input MUX when the ADC is shut down.\" With ACME set, ADEN clear, MUX = ADC1 and PRADC " +
                        "set, the comparator's output must not follow the voltage on ADC1.")]
    public void ComparatorCannotUseTheAdcMultiplexerWithPradc()
    {
        var mega = new ArduinoMegaSimulation();
        var cpu = mega.Cpu;
        cpu.WriteData(0x7C, 0x01);          // ADMUX: ADC1
        cpu.WriteData(0x7B, 0x40);          // ADCSRB: ACME
        cpu.WriteData(0x64, 0x01);          // PRR0: PRADC
        mega.Comparator.Ain0Volts = 2.0;

        mega.Adc.ChannelValues[1] = 3.0;
        mega.Comparator.Update();
        mega.RunCycles(10);
        var above = cpu.ReadData(0x50) & 0x20;

        mega.Adc.ChannelValues[1] = 1.0;
        mega.Comparator.Update();
        mega.RunCycles(10);
        var below = cpu.ReadData(0x50) & 0x20;

        Assert.That(below, Is.EqualTo(above), "ACO does not depend on ADC1 while the ADC is shut down");
    }

    [Test(Description = "Uno: with PRADC cleared again the multiplexer is back on the negative input")]
    public void Uno_Multiplexer_Comes_Back_With_Pradc_Cleared()
    {
        var uno = new ArduinoUnoSimulation();
        var cpu = uno.Cpu;
        cpu.WriteData(0x7C, 0x01);
        cpu.WriteData(0x7B, 0x40);
        uno.Comparator.Ain1Volts = 2.5;
        uno.Adc.ChannelValues[1] = 1.0;
        cpu.WriteData(0x64, 0x01);
        uno.Comparator.Ain0Volts = 2.0;
        uno.RunCycles(10);
        Assert.That(cpu.ReadData(0x50) & 0x20, Is.Zero, "AIN1 at 2.5 V");
        cpu.WriteData(0x64, 0x00);
        uno.Comparator.Update();
        uno.RunCycles(10);
        Assert.That(cpu.ReadData(0x50) & 0x20, Is.EqualTo(0x20), "ADC1 at 1 V");
    }

    [Test(Description = "ATtiny85 PRR: \"the analogue comparator can not be used when this bit is high\": ACO keeps its value and ACI is not set; it compares again once PRADC is cleared")]
    public void Attiny85_Comparator_Stands_Still()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        tiny.Comparator.Ain1Volts = 2.5;
        tiny.Comparator.Ain0Volts = 1.0;
        tiny.RunCycles(10);
        Assert.That(cpu.ReadData(0x28) & 0x30, Is.Zero, "ACO 0, ACI 0");
        cpu.WriteData(0x40, 0x01);          // PRR: PRADC
        tiny.Comparator.Ain0Volts = 3.0;
        tiny.RunCycles(10);
        Assert.That(cpu.ReadData(0x28) & 0x30, Is.Zero, "nothing moves");
        cpu.WriteData(0x40, 0x00);
        tiny.Comparator.Update();
        tiny.RunCycles(10);
        Assert.That(cpu.ReadData(0x28) & 0x30, Is.EqualTo(0x30), "ACO 1 and ACI set (toggle)");
    }

    [Test(Description = "ATtiny85: a change already in the synchroniser when PRADC is set does not reach ACO")]
    public void Attiny85_Change_In_Flight_Is_Dropped()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        tiny.Comparator.Ain1Volts = 2.5;
        tiny.Comparator.Ain0Volts = 1.0;
        tiny.RunCycles(10);
        tiny.Comparator.Ain0Volts = 3.0;
        cpu.WriteData(0x40, 0x01);
        tiny.RunCycles(10);
        Assert.That(cpu.ReadData(0x28) & 0x30, Is.Zero);
    }

    [Test(Description = "ATtiny24/44/84 and ATtiny13A PRR: \"The analog comparator cannot be used when the ADC is shut down\"")]
    public void AttinyX4_And_Attiny13_Comparator_Stands_Still()
    {
        var x4 = ATtinyX4Simulation.ATtiny84();
        x4.Comparator.Ain1Volts = 2.5;
        x4.Comparator.Ain0Volts = 1.0;
        x4.RunCycles(10);
        x4.Cpu.WriteData(0x20, 0x01);       // PRR: PRADC
        x4.Comparator.Ain0Volts = 3.0;
        x4.RunCycles(10);
        var t13 = new ATtiny13Simulation();
        t13.Comparator.Ain1Volts = 2.5;
        t13.Comparator.Ain0Volts = 1.0;
        t13.RunCycles(10);
        t13.Cpu.WriteData(0x45, 0x01);      // PRR: PRADC
        t13.Comparator.Ain0Volts = 3.0;
        t13.RunCycles(10);
        Assert.Multiple(() =>
        {
            Assert.That(x4.Cpu.ReadData(0x28) & 0x30, Is.Zero);
            Assert.That(t13.Cpu.ReadData(0x28) & 0x30, Is.Zero);
        });
    }
}
