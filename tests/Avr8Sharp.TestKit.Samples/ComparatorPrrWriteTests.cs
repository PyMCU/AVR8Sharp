using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>A write of PRR that sets or clears PRADC makes the comparator compare again, as a write of ACSR, ADCSRA, ADCSRB or ADMUX does.</summary>
[TestFixture]
public class ComparatorPrrWriteTests
{
    [TestCase("Uno", Description = "ATmega328P PRR")]
    [TestCase("Mega", Description = "ATmega2560 PRR0")]
    public void Megas_Pradc_Moves_The_Negative_Input_And_Aco_Follows(string board)
    {
        AVR8Sharp.Core.Cpu cpu;
        AVR8Sharp.Core.Peripherals.AnalogComparatorPeripheral comparator;
        AVR8Sharp.Core.Peripherals.AdcPeripheral adc;
        Action<int> run;
        if (board == "Uno") { var s = new ArduinoUnoSimulation(); cpu = s.Cpu; comparator = s.Comparator; adc = s.Adc; run = n => s.RunCycles(n); }
        else { var s = new ArduinoMegaSimulation(); cpu = s.Cpu; comparator = s.Comparator; adc = s.Adc; run = n => s.RunCycles(n); }
        cpu.WriteData(0x7C, 0x01);          // ADMUX: ADC1
        cpu.WriteData(0x7B, 0x40);          // ADCSRB: ACME, ADEN clear
        adc.ChannelValues[1] = 1.0;
        comparator.Ain1Volts = 2.5;
        comparator.Ain0Volts = 2.0;
        run(4);
        Assume.That(cpu.ReadData(0x50) & 0x20, Is.EqualTo(0x20), "2 V above ADC1");

        cpu.WriteData(0x64, 0x01);          // PRADC: the multiplexer goes, AIN1 is the negative input
        run(1);
        Assert.That(cpu.ReadData(0x50) & 0x20, Is.EqualTo(0x20), "not yet: the synchroniser's two cycles");
        run(1);
        Assert.That(cpu.ReadData(0x50) & 0x20, Is.Zero, "2 V below AIN1, two cycles after the write");

        cpu.WriteData(0x64, 0x00);
        run(2);
        Assert.That(cpu.ReadData(0x50) & 0x20, Is.EqualTo(0x20), "ADC1 again");
    }

    [Test(Description = "ATtiny85: clearing PRADC lets the comparator compare again at once, not at the next register write")]
    public void Attiny85_Clearing_Pradc_Compares_At_Once()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        tiny.Comparator.Ain1Volts = 2.5;
        tiny.Comparator.Ain0Volts = 1.0;
        tiny.RunCycles(4);
        cpu.WriteData(0x40, 0x01);          // PRR: PRADC
        tiny.Comparator.Ain0Volts = 3.0;
        tiny.RunCycles(4);
        Assume.That(cpu.ReadData(0x28) & 0x20, Is.Zero, "stood still");
        cpu.WriteData(0x40, 0x00);
        tiny.RunCycles(2);
        Assert.That(cpu.ReadData(0x28) & 0x30, Is.EqualTo(0x30), "ACO and ACI two cycles after the write");
    }
}
