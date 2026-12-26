using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Sixth audit, the code of AnalogComparator.cs line by line: what a reset and ACD do to a change still in the synchroniser,
/// that two chips in one process share nothing, and how the ATmega328P's erratum 2.4.1 meets PRADC.
/// </summary>
[TestFixture]
public class Audit6ComparatorSynchroniserResetAcdAndInstancesTests
{
    static IEnumerable<string> Chips() => Audit5ComparatorWriteTimingTests.Chips;

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "ACSR (23.3.2, 25.2.2, 16.2.2, 15.2.1, 13.2.2): initial value of every bit 0 but ACO, which is N/A: ACO is the " +
                        "comparison of the inputs. A change still in the synchroniser when the chip is reset never arrives: ACO reads the " +
                        "comparison at once, no ACI is set, then or two cycles later")]
    public void Reset_Drops_A_Change_In_Flight(string chip)
    {
        var c = Audit5ComparatorWriteTimingTests.Make(chip);
        c.Ac.Ain1Volts = 1.0;
        c.Ac.Ain0Volts = 0.5;
        c.Sim.RunCycles(10);
        Assert.That(c.Sim.Cpu.Mmio.Data[c.Acsr] & 0x30, Is.Zero, "precondition: ACO 0, no ACI");
        c.Ac.Ain0Volts = 2.0;                       // in the synchroniser, due two cycles later
        c.Sim.Cpu.Reset();
        Assert.That(c.Sim.Cpu.Mmio.Data[c.Acsr], Is.EqualTo(0x20), "ACO is the comparison, ACI clear");
        c.Sim.RunCycles(10);
        Assert.That(c.Sim.Cpu.Mmio.Data[c.Acsr], Is.EqualTo(0x20), "nothing arrives after the reset");
    }

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "ACSR bit 7 ACD: \"When this bit is written logic one, the power to the Analog Comparator is switched off.\" A change " +
                        "still in the synchroniser is lost (a choice, AnalogComparator.cs WriteAcsr); ACD cleared compares again and the " +
                        "result reaches ACO and ACI two cycles later")]
    public void Acd_Drops_A_Change_In_Flight_And_Clearing_It_Compares_Again(string chip)
    {
        var c = Audit5ComparatorWriteTimingTests.Make(chip);
        var cpu = c.Sim.Cpu;
        c.Ac.Ain1Volts = 1.0;
        c.Ac.Ain0Volts = 0.5;
        c.Sim.RunCycles(10);
        c.Ac.Ain0Volts = 2.0;
        cpu.WriteData((ushort)c.Acsr, 0x80);
        c.Sim.RunCycles(10);
        Assert.That(cpu.Mmio.Data[c.Acsr] & 0x30, Is.Zero, "ACO kept, no ACI");
        cpu.WriteData((ushort)c.Acsr, 0x00);
        c.Sim.RunCycles(1);
        Assert.That(cpu.Mmio.Data[c.Acsr] & 0x30, Is.Zero, "one cycle after: not yet");
        c.Sim.RunCycles(1);
        Assert.That(cpu.Mmio.Data[c.Acsr] & 0x30, Is.EqualTo(0x30), "two cycles after: ACO 1 and ACI (toggle)");
    }

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "Two chips in one process share no state of the comparator: the configuration objects are read-only, the " +
                        "synchroniser and ACO belong to each instance")]
    public void Two_Instances_Share_Nothing(string chip)
    {
        var a = Audit5ComparatorWriteTimingTests.Make(chip);
        var b = Audit5ComparatorWriteTimingTests.Make(chip);
        a.Ac.Ain1Volts = b.Ac.Ain1Volts = 1.0;
        a.Ac.Ain0Volts = 2.0;
        a.Sim.Cpu.WriteData((ushort)a.Adcsrb, 0x40);
        a.Sim.RunCycles(10);
        b.Sim.RunCycles(10);
        Assert.Multiple(() =>
        {
            Assert.That(a.Sim.Cpu.Mmio.Data[a.Acsr] & 0x30, Is.EqualTo(0x30), "the first chip: ADC0 at 0 V under AIN0");
            Assert.That(b.Sim.Cpu.Mmio.Data[b.Acsr] & 0x30, Is.Zero, "the second chip: AIN0 at 0 V, AIN1 at 1 V");
            Assert.That(b.Sim.Cpu.Mmio.Data[b.Adcsrb], Is.Zero);
        });
    }

    [Test(Description = "ATmega328P errata DS80000855C 2.4.1 with PRR bit 0 PRADC: ACME set while MUX3 is 1 turns the multiplexers off; " +
                        "PRADC then set, a write of ADCSRA is refused by the stopped ADC (ADEN stays 0, \"the I/O registers can not be read " +
                        "or written\") and the comparator, which reads the write as the ADC stores it, still has its multiplexed input off: " +
                        "AIN1 moving does not move ACO. Clearing PRADC and setting ADEN gives AIN1")]
    public void Mega328_Muxes_Off_Under_Pradc_And_A_Refused_Aden()
    {
        var uno = new ArduinoUnoSimulation();
        var cpu = uno.Cpu;
        uno.Comparator.Ain1Volts = 3.0;
        uno.Comparator.Ain0Volts = 2.0;             // ACO 0
        uno.Adc.ChannelValues[1] = 1.0;
        cpu.WriteData(0x7c, 0x09);                  // MUX3 | MUX0
        cpu.WriteData(0x7b, 0x40);                  // ACME set while MUX3 is 1: multiplexers off
        cpu.WriteData(0x64, 0x01);                  // PRADC
        uno.Comparator.Ain1Volts = 1.0;             // AIN1 below AIN0
        uno.RunCycles(6);
        Assert.That(cpu.Mmio.Data[0x50] & 0x30, Is.Zero, "multiplexers off: no new comparison");
        cpu.WriteData(0x7a, 0x80);                  // ADEN, refused with PRADC set
        uno.RunCycles(6);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.Mmio.Data[0x7a], Is.Zero, "ADCSRA kept");
            Assert.That(cpu.Mmio.Data[0x50] & 0x30, Is.Zero, "the refused ADEN puts nothing on the negative input");
        });
        cpu.WriteData(0x64, 0x00);
        cpu.WriteData(0x7a, 0x80);                  // ADEN: AIN1 on the negative input
        uno.RunCycles(6);
        Assert.That(cpu.Mmio.Data[0x50] & 0x30, Is.EqualTo(0x30), "AIN1 at 1 V under AIN0: ACO 1, ACI");
    }
}
