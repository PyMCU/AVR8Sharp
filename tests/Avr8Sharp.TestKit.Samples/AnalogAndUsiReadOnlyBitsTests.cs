using AVR8Sharp.Core;
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The Read/Write row under each register of the ADC, the analog comparator and the USI: a write of 0xFF and of 0x00
/// changes no bit marked R.
/// </summary>
[TestFixture]
public class AnalogAndUsiReadOnlyBitsTests
{
    static AvrTestSimulation Make(string chip) => chip switch
    {
        "m328" => new ArduinoUnoSimulation(),
        "m2560" => new ArduinoMegaSimulation(),
        "t85" => new ATtiny85Simulation(),
        "t84" => ATtinyX4Simulation.ATtiny84(),
        _ => new ATtiny13Simulation(),
    };

    static bool Mega(string chip) => chip.StartsWith('m');

    static AVR8Sharp.Core.Peripherals.AdcPeripheral AdcOf(AvrTestSimulation sim) => sim switch
    {
        ArduinoUnoSimulation s => s.Adc, ArduinoMegaSimulation s => s.Adc, ATtiny85Simulation s => s.Adc,
        ATtinyX4Simulation s => s.Adc, _ => ((ATtiny13Simulation)sim).Adc,
    };

    static AVR8Sharp.Core.Peripherals.AnalogComparatorPeripheral ComparatorOf(AvrTestSimulation sim) => sim switch
    {
        ArduinoUnoSimulation s => s.Comparator, ArduinoMegaSimulation s => s.Comparator, ATtiny85Simulation s => s.Comparator,
        ATtinyX4Simulation s => s.Comparator, _ => ((ATtiny13Simulation)sim).Comparator,
    };

    // From the third audit, as written there
    [TestCase("m328", Description = "ATmega328P 24.9.3 ADCL and ADCH: Read/Write R in all sixteen bits, for ADLAR = 0 and 1")]
    [TestCase("m2560", Description = "ATmega2560 26.8.3 ADCL and ADCH: Read/Write R in all sixteen bits, for ADLAR = 0 and 1")]
    public void Adcl_And_Adch_Ignore_A_Write(string chip)
    {
        AvrTestSimulation sim = chip == "m328" ? new ArduinoUnoSimulation() : new ArduinoMegaSimulation();
        // sts ADCL (0x78) and sts ADCH (0x79) with r16 = 0xA5, as firmware would
        sim.WithAsm(@"
            ldi  r16, 0xA5
            sts  0x78, r16
            sts  0x79, r16
            lds  r20, 0x78
            lds  r21, 0x79
            break
        ");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.Zero, "ADCL keeps its initial value 0");
            Assert.That(sim.Data[21], Is.Zero, "ADCH keeps its initial value 0");
        });
    }

    // From the third audit, as written there
    [TestCase("t85", Description = "ATtiny85 17.13.3 ADCL and ADCH: Read/Write R in all sixteen bits, for ADLAR = 0 and 1")]
    [TestCase("t84", Description = "ATtiny84 16.13.3 ADCL and ADCH: Read/Write R in all sixteen bits, for ADLAR = 0 and 1")]
    public void Tiny_Adcl_And_Adch_Ignore_A_Write(string chip)
    {
        AvrTestSimulation sim = chip == "t85" ? new ATtiny85Simulation() : ATtinyX4Simulation.ATtiny84();
        // out ADCL, r16 and out ADCH, r16 with r16 = 0xA5, as firmware would
        sim.WithAsm(@"
            ldi  r16, 0xA5
            out  0x04, r16
            out  0x05, r16
            in   r20, 0x04
            in   r21, 0x05
            break
        ");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.Zero, "ADCL keeps its initial value 0");
            Assert.That(sim.Data[21], Is.Zero, "ADCH keeps its initial value 0");
        });
    }

    // From the third audit, as written there
    [Test(Description = "ATtiny13A 14.12.3 ADCL and ADCH: every bit is R (Read/Write row). A firmware write must not change the result")]
    public void Adc_Data_Registers_Are_Read_Only()
    {
        const ushort ADCSRA = 0x26, ADCL = 0x24, ADCH = 0x25;
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        AdcOf(sim).ChannelValues[0] = 5.0 * 291.0 / 1024;   // 0x123, on the code itself
        cpu.WriteData(ADCSRA, 0xC0);
        for (var k = 0; k < 100_000 && (cpu.Mmio.Data[ADCSRA] & 0x10) == 0; k++) sim.RunCycles(1);
        cpu.WriteData(ADCL, 0x00);
        cpu.WriteData(ADCH, 0xFF);
        Assert.That((cpu.ReadData(ADCL), cpu.ReadData(ADCH)), Is.EqualTo((0x23, 0x01)));
    }

    static (ushort Adcsra, ushort Adcl, ushort Adch, ushort Prr) Adc(string chip) => chip switch
    {
        "m328" or "m2560" => (0x7A, 0x78, 0x79, 0x64),
        "t85" => (0x26, 0x24, 0x25, 0x40),
        "t84" => (0x26, 0x24, 0x25, 0x20),
        _ => (0x26, 0x24, 0x25, 0x45),
    };

    static void Convert(AvrTestSimulation sim, ushort adcsra)
    {
        var cpu = sim.Cpu;
        cpu.WriteData(adcsra, 0xD7);   // ADEN, ADSC, ADIF cleared, clk/128
        for (var k = 0; k < 100_000 && (cpu.Mmio.Data[adcsra] & 0x10) == 0; k++) sim.RunCycles(1);
    }

    [TestCase("m328"), TestCase("m2560"), TestCase("t85"), TestCase("t84"), TestCase("t13")]
    [Description("A write of ADCL or ADCH between the reads of the pair changes nothing and releases nothing: \"Once ADCL is read, " +
                 "ADC access to Data Registers is blocked ... When ADCH is read, ADC access to the ADCH and ADCL Registers is re-enabled\"")]
    public void A_Write_Does_Not_Touch_The_Read_Protocol(string chip)
    {
        var sim = Make(chip);
        var (adcsra, adcl, adch, _) = Adc(chip);
        var cpu = sim.Cpu;
        AdcOf(sim).ChannelValues[0] = 2.5;   // 512
        Convert(sim, adcsra);
        cpu.ReadData(adcl);              // locks
        cpu.WriteData(adch, 0x00);
        cpu.WriteData(adcl, 0xFF);
        AdcOf(sim).ChannelValues[0] = 1.25;
        Convert(sim, adcsra);            // lost: still locked
        Assert.That(cpu.ReadData(adch), Is.EqualTo(2), "the first result, and this read releases the lock");
        Convert(sim, adcsra);
        Assert.That(cpu.ReadData(adcl) | cpu.ReadData(adch) << 8, Is.EqualTo(256));
    }

    [TestCase("m328"), TestCase("t85")]
    [Description("With PRADC set a write of ADCL or ADCH changes nothing either")]
    public void A_Write_Under_Pradc_Changes_Nothing(string chip)
    {
        var sim = Make(chip);
        var (adcsra, adcl, adch, prr) = Adc(chip);
        var cpu = sim.Cpu;
        AdcOf(sim).ChannelValues[0] = 2.5;
        Convert(sim, adcsra);
        cpu.WriteData(adcsra, 0x00);
        cpu.WriteData(prr, 0x01);
        cpu.WriteData(adcl, 0xFF);
        cpu.WriteData(adch, 0xFF);
        Assert.That((cpu.ReadData(adcl), cpu.ReadData(adch)), Is.EqualTo((0x00, 0x02)));
    }

    [TestCase("m328"), TestCase("m2560"), TestCase("t85"), TestCase("t84"), TestCase("t13")]
    [Description("ADCSRA: ADIF (R/W) is cleared by writing a one and cannot be set by a write; ADSC \"Writing zero to this bit has no effect\"")]
    public void Adcsra_Write_Of_0xff_And_0x00(string chip)
    {
        var sim = Make(chip);
        var (adcsra, _, _, _) = Adc(chip);
        var cpu = sim.Cpu;
        cpu.WriteData(adcsra, 0xFF);
        Assert.That(cpu.ReadData(adcsra), Is.EqualTo(0xEF), "every bit but ADIF; ADSC reads 1 while converting");
        cpu.WriteData(adcsra, 0x00);
        Assert.That(cpu.ReadData(adcsra) & 0x50, Is.Zero, "ADEN cleared ends the conversion");
    }

    [TestCase("m328", 0xFF), TestCase("m2560", 0xFF), TestCase("t84", 0xFF)]
    [TestCase("t85", 0xFB), TestCase("t13", 0xFB)]
    [Description("ACSR: ACO is R on all five (\"ACD ACBG ACO ACI ACIE ACIC ACIS1 ACIS0 / R/W R/W R R/W R/W R/W R/W R/W\"), and the " +
                 "ATtiny25/45/85 and ATtiny13A have no ACIC (bit 2 \"–\", R): a write of 0xFF and of 0x00 leaves ACO as the inputs make it")]
    public void Acsr_Read_Only_Bits(string chip, int writable)
    {
        var sim = Make(chip);
        var cpu = sim.Cpu;
        var acsr = (ushort)(Mega(chip) ? 0x50 : 0x28);
        ComparatorOf(sim).Ain1Volts = 2.5;
        ComparatorOf(sim).Ain0Volts = 1.0;     // ACO = 0
        sim.RunCycles(4);
        cpu.WriteData(acsr, 0x7F);           // all but ACD, so the comparison goes on; ACO written 1
        sim.RunCycles(4);
        Assert.That(cpu.ReadData(acsr) & 0x20, Is.Zero, "ACO is the comparison, not the write");
        Assert.That(cpu.ReadData(acsr) & 0x04, Is.EqualTo(writable & 0x04), "ACIC or the reserved bit 2");
        ComparatorOf(sim).Ain0Volts = 3.0;      // ACO = 1
        sim.RunCycles(4);
        cpu.WriteData(acsr, 0x00);
        sim.RunCycles(4);
        Assert.That(cpu.ReadData(acsr) & 0x20, Is.EqualTo(0x20));
    }

    [TestCase("t85"), TestCase("t84")]
    [Description("USISR: USIDC is R (\"USISIF USIOIF USIPF USIDC USICNT3..0 / R/W R/W R/W R R/W ...\"), the bit 7 of USIDR against the pin; " +
                 "USIBR is R in all eight bits; USICR's USICLK and USITC are W and read zero")]
    public void Usi_Read_Only_Bits(string chip)
    {
        var sim = Make(chip);
        var cpu = sim.Cpu;
        cpu.WriteData(0x2F, 0x5A);           // USIDR: bit 7 = 0, and DI reads 0: USIDC = 0
        cpu.WriteData(0x2E, 0xFF);
        Assert.That(cpu.ReadData(0x2E), Is.EqualTo(0x0F), "the flags cleared by their ones, USIDC still 0, the counter written");
        cpu.WriteData(0x2F, 0xDA);           // bit 7 = 1 against DI = 0: USIDC = 1
        cpu.WriteData(0x2E, 0x00);
        Assert.That(cpu.ReadData(0x2E), Is.EqualTo(0x10), "USIDC 1 whatever was written, the counter 0");
        cpu.WriteData(0x30, 0xFF);
        Assert.That(cpu.ReadData(0x30), Is.Zero, "USIBR");
        cpu.WriteData(0x2D, 0x03);
        Assert.That(cpu.ReadData(0x2D), Is.Zero, "USICLK and USITC read zero");
    }

    [TestCase("t85"), TestCase("t84")]
    [Description("PRUSI: \"Writing a logic one to this bit shuts down the USI by stopping the clock to the module\", and \"The current state " +
                 "of the peripheral is frozen\" (Power Reduction Register): the start detector is part of the USI, and sets no USISIF while it is shut down")]
    public void Prusi_Stops_The_Start_Detector(string chip)
    {
        var sim = Make(chip);
        var cpu = sim.Cpu;
        var port = chip == "t85" ? ((ATtiny85Simulation)sim).PortB : ((ATtinyX4Simulation)sim).PortA;
        byte sda = (byte)(chip == "t85" ? 0 : 6), scl = (byte)(chip == "t85" ? 2 : 4);
        var prr = (ushort)(chip == "t85" ? 0x40 : 0x20);
        cpu.WriteData(0x2D, 0x20);           // two-wire
        port.SetPinValue(sda, true);
        port.SetPinValue(scl, true);
        cpu.WriteData(0x2E, 0xF0);
        cpu.WriteData(prr, 0x02);            // PRUSI
        port.SetPinValue(sda, false);        // a start condition
        sim.RunCycles(4);
        Assert.That(cpu.Mmio.Data[0x2E] & 0x80, Is.Zero);
    }
}
