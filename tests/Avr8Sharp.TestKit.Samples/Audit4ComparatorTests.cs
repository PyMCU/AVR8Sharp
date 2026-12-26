using Avr8Sharp.TestKit.Boards;
using static Avr8Sharp.TestKit.Samples.Audit3ComparatorTests;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fourth audit of the Analog Comparator chapters: the DIDR statements against each chip's port rows, the readings the
/// emulator takes where the text leaves room, and the edges of "a write of PRR makes the comparator compare again".
/// </summary>
[TestFixture]
public class Audit4ComparatorTests
{
    const int ACD = 0x80, ACO = 0x20, ACI = 0x10, ACIS1 = 0x02, ACIS0 = 0x01, ACME = 0x40;

    [Test(Description = "ATmega2560 25.2.3 DIDR1: \"The corresponding PIN Register bit will always read as zero when this bit is set.\" " +
                        "Table 13-17 gives PE3/AIN1 and PE2/AIN0 DIEOE = 0: no pin change or external interrupt term keeps the input, " +
                        "so the pins read zero with every PCMSKn, PCICR and EIMSK bit set")]
    public void Mega2560_Didr1_Reads_Zero_Whatever_Interrupts_Are_Enabled()
    {
        var r = Make("m2560");
        r.AinPort.SetPinValue(2, true);
        r.AinPort.SetPinValue(3, true);
        r.Cpu.WriteData(0x68, 0x07);                // PCICR
        r.Cpu.WriteData(0x6B, 0xff);                // PCMSK0
        r.Cpu.WriteData(0x6C, 0xff);                // PCMSK1
        r.Cpu.WriteData(0x6D, 0xff);                // PCMSK2
        r.Cpu.WriteData(0x3D, 0xff);                // EIMSK
        r.Cpu.WriteData(r.Didr, 0x03);              // AIN1D, AIN0D
        r.Step(4);
        Assert.That(r.Cpu.ReadData(r.Pin) & 0x0c, Is.Zero);
    }

    // The pin change term of each chip's AIN0 row: ATmega328P PD6 "DIEOE = PCINT22 • PCIE2", ATtiny25/45/85 and ATtiny13A PB0
    // "PCINT0 • PCIE + AIN0D", ATtiny24/44/84 PA1 "PCINT1 • PCIE0 + ADC1D"
    [TestCase("m328", 0x2B, 6, 0x6D, 0x40, 0x68, 0x04, 0x7F, 0x01, 0x29)]
    [TestCase("t85", 0x38, 0, 0x35, 0x01, 0x5B, 0x20, 0x34, 0x01, 0x36)]
    [TestCase("t84", 0x3B, 1, 0x32, 0x02, 0x5B, 0x10, 0x21, 0x02, 0x39)]
    [TestCase("t13", 0x38, 0, 0x35, 0x01, 0x5B, 0x20, 0x34, 0x01, 0x36)]
    [Test(Description = "DIDR1 / DIDR0 AIN0D against the AIN0 pin's port row: the bit alone makes the PIN bit read zero; with the pin's " +
                        "pin change interrupt enabled the row's DIEOE keeps the input and the PIN bit reads the pin (the project's reading " +
                        "of the override row as the pad's logic)")]
    public void Ain0_Didr_Yields_To_The_Pin_Change_Term(string chip, int port, int bit, int pcmsk, int pcmskBit, int pcicr, int pcie,
        int didr, int ain0d, int pin)
    {
        AvrTestSimulation sim = chip switch
        {
            "m328" => new ArduinoUnoSimulation(),
            "t85" => new ATtiny85Simulation(),
            "t84" => ATtinyX4Simulation.ATtiny84(),
            _ => new ATtiny13Simulation(),
        };
        sim.Cpu.GpioByPort[(ushort)port].SetPinValue((byte)bit, true);
        sim.Cpu.WriteData((ushort)didr, (byte)ain0d);
        sim.RunCycles(4);
        Assert.That(sim.Cpu.ReadData((ushort)pin) & (1 << bit), Is.Zero, "AIN0D alone");
        sim.Cpu.WriteData((ushort)pcmsk, (byte)pcmskBit);
        sim.Cpu.WriteData((ushort)pcicr, (byte)pcie);
        sim.RunCycles(4);
        Assert.That(sim.Cpu.ReadData((ushort)pin) & (1 << bit), Is.EqualTo(1 << bit), "with the pin change interrupt enabled");
    }

    [TestCaseSource(typeof(Audit3ComparatorTests), nameof(Chips))]
    [Test(Description = "ACSR bit 7 ACD: the text does not say what ACO reads while the comparator is switched off; the emulator " +
                        "keeps the value it had and sets no ACI, and clearing ACD compares again: a result that differs from the kept " +
                        "ACO is an output change two cycles later, with ACI in toggle mode")]
    public void Aco_Is_Kept_While_Acd_Is_Set(string chip)
    {
        var r = Make(chip);
        r.Ac.Ain1Volts = 1.0;
        r.Ac.Ain0Volts = 2.0;
        r.Step(4);
        r.Cpu.WriteData(r.Acsr, ACI);               // clear the flag of the first change
        r.Cpu.WriteData(r.Acsr, ACD);
        r.Step(4);
        Assert.That(r.Acsr_ & (ACO | ACI), Is.EqualTo(ACO), "setting ACD changes nothing");
        r.Ac.Ain0Volts = 0.5;
        r.Step(10);
        Assert.That(r.Acsr_ & (ACO | ACI), Is.EqualTo(ACO), "ACO keeps its value while switched off");
        r.Cpu.WriteData(r.Acsr, 0);
        r.Step(1);
        Assert.That(r.Acsr_ & (ACO | ACI), Is.EqualTo(ACO), "not at once");
        r.Step(1);
        Assert.That(r.Acsr_ & (ACO | ACI), Is.EqualTo(ACI), "two cycles after ACD is cleared");
    }

    [TestCaseSource(typeof(Audit3ComparatorTests), nameof(Chips))]
    [Test(Description = "ACSR bits 1:0 ACIS: \"When changing the ACIS1/ACIS0 bits ... an interrupt can occur when the bits are changed.\" " +
                        "The emulator sets ACI only on an output event: changing ACIS through every setting with a steady output sets none")]
    public void Changing_Acis_Sets_No_Aci(string chip)
    {
        var r = Make(chip);
        r.Ac.Ain1Volts = 1.0;
        r.Ac.Ain0Volts = 2.0;
        r.Step(4);
        r.Cpu.WriteData(r.Acsr, ACI);
        foreach (var acis in new[] { ACIS0, ACIS1, ACIS1 | ACIS0, 0, ACIS1, 0 })
        {
            r.Cpu.WriteData(r.Acsr, (byte)acis);
            r.Step(3);
        }
        Assert.That(r.Acsr_ & ACI, Is.Zero);
    }

    [Test(Description = "ATtiny25/45/85 16.1: \"MUX[1:0] in ADMUX select the input pin\" (Table 16-1); what a differential setting of " +
                        "MUX[3:0] gives is not said. The emulator uses MUX[1:0] only: MUX[3:0] = 0110 (ADC2 - ADC3) puts ADC2 on the negative input")]
    public void Attiny85_Mux_3_2_Are_Ignored()
    {
        var r = Make("t85");
        r.Ac.Ain0Volts = 2.5;
        r.Ac.Ain1Volts = 4.0;
        r.Adc.ChannelValues[2] = 1.0;
        r.Adc.ChannelValues[3] = 4.0;
        r.Cpu.WriteData(r.Admux, 0x06);
        r.Cpu.WriteData(r.Adcsrb, ACME);
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.EqualTo(ACO), "ADC2 at 1 V is the negative input");
    }

    [TestCase(0x08)]
    [TestCase(0x0d)]
    [TestCase(0x10)]
    [TestCase(0x1f)]
    [Test(Description = "ATtiny24/44/84 15.1: the multiplexed input applies \"When the ADC is configurated as single ended input " +
                        "channel\"; Table 15-1 lists MUX4:0 = 00000..00111 only. The emulator puts AIN1 on the negative input for the others")]
    public void Attiny84_Mux_Outside_Table_15_1_Gives_Ain1(int mux)
    {
        var r = Make("t84");
        r.Ac.Ain0Volts = 2.5;
        r.Ac.Ain1Volts = 1.0;
        for (var i = 0; i < 8; i++) r.Adc.ChannelValues[i] = 4.0;
        r.Cpu.WriteData(r.Admux, (byte)mux);
        r.Cpu.WriteData(r.Adcsrb, ACME);
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.EqualTo(ACO), "AIN1 at 1 V");
    }

    // a6d3819: a write of PRR makes the comparator compare again

    [Test(Description = "ATtiny24/44/84 PRR at I/O 0x00: a CBI that clears PRADC lets the stopped comparator compare at once " +
                        "(ACO and ACI two cycles after the write)")]
    public void Attiny84_Cbi_On_Prr_Compares_At_Once()
    {
        var x4 = ATtinyX4Simulation.ATtiny84();
        x4.WithAsm("cbi 0x00, 0\nloop: rjmp loop\n");
        x4.Comparator.Ain1Volts = 2.5;
        x4.Comparator.Ain0Volts = 1.0;
        x4.Cpu.WriteData(0x20, 0x01);               // PRR: PRADC
        x4.Comparator.Ain0Volts = 3.0;
        Assert.That(x4.Cpu.ReadData(0x28) & 0x30, Is.Zero);
        x4.RunCycles(2);                            // the CBI
        Assert.That(x4.Cpu.ReadData(0x20) & 0x01, Is.Zero, "PRADC cleared");
        x4.RunCycles(2);
        Assert.That(x4.Cpu.ReadData(0x28) & 0x30, Is.EqualTo(0x30));
    }

    [Test(Description = "ATtiny13A PRR (0x25): clearing PRADC lets the comparator compare at once")]
    public void Attiny13_Clearing_Pradc_Compares_At_Once()
    {
        var t13 = new ATtiny13Simulation();
        t13.Comparator.Ain1Volts = 2.5;
        t13.Comparator.Ain0Volts = 1.0;
        t13.RunCycles(4);
        t13.Cpu.WriteData(0x45, 0x01);
        t13.Comparator.Ain0Volts = 3.0;
        t13.RunCycles(4);
        Assert.That(t13.Cpu.ReadData(0x28) & 0x30, Is.Zero);
        t13.Cpu.WriteData(0x45, 0x00);
        t13.RunCycles(1);
        Assert.That(t13.Cpu.ReadData(0x28) & 0x30, Is.Zero, "not at once");
        t13.RunCycles(1);
        Assert.That(t13.Cpu.ReadData(0x28) & 0x30, Is.EqualTo(0x30), "two cycles after the write");
    }

    [Test(Description = "ATtiny25/45/85: PRADC cleared while ACD is set: the comparator stays switched off until ACD is cleared")]
    public void Attiny85_Clearing_Pradc_With_Acd_Set_Compares_Nothing()
    {
        var tiny = new ATtiny85Simulation();
        tiny.Comparator.Ain1Volts = 2.5;
        tiny.Comparator.Ain0Volts = 1.0;
        tiny.RunCycles(4);
        tiny.Cpu.WriteData(0x28, ACD);
        tiny.Cpu.WriteData(0x40, 0x01);
        tiny.Comparator.Ain0Volts = 3.0;
        tiny.Cpu.WriteData(0x40, 0x00);
        tiny.RunCycles(10);
        Assert.That(tiny.Cpu.ReadData(0x28) & 0x30, Is.Zero, "ACD keeps it off");
        tiny.Cpu.WriteData(0x28, 0x00);
        tiny.RunCycles(2);
        Assert.That(tiny.Cpu.ReadData(0x28) & 0x30, Is.EqualTo(0x30));
    }

    [Test(Description = "ATtiny25/45/85: a reset with PRADC set and the inputs changed meanwhile: PRR is 0 again and ACO (N/A) is the " +
                        "comparison at once, with no ACI")]
    public void Attiny85_Reset_After_Pradc_Takes_The_Comparison()
    {
        var tiny = new ATtiny85Simulation();
        tiny.Comparator.Ain1Volts = 2.5;
        tiny.Comparator.Ain0Volts = 1.0;
        tiny.RunCycles(4);
        tiny.Cpu.WriteData(0x40, 0x01);
        tiny.Comparator.Ain0Volts = 3.0;
        tiny.RunCycles(4);
        tiny.Cpu.Reset();
        Assert.That(tiny.Cpu.ReadData(0x28) & 0x30, Is.EqualTo(0x20));
        tiny.RunCycles(4);
        Assert.That(tiny.Cpu.ReadData(0x28) & 0x30, Is.EqualTo(0x20), "and no event follows");
    }

    [TestCase("m328")]
    [TestCase("m2560")]
    [Test(Description = "Megas: a write of PRR that leaves PRADC as it is (PRTIM0) moves nothing; with ADEN set (ACME set) AIN1 is the " +
                        "negative input before and after PRADC, so setting PRADC moves nothing either")]
    public void Mega_Prr_Writes_That_Do_Not_Move_The_Input(string chip)
    {
        var r = Make(chip);
        r.Adc.ChannelValues[1] = 1.0;
        r.Ac.Ain1Volts = 2.5;
        r.Ac.Ain0Volts = 2.0;
        r.Cpu.WriteData(r.Admux, 0x01);
        r.Cpu.WriteData(r.Adcsrb, ACME);
        r.Step(4);
        r.Cpu.WriteData(r.Acsr, ACI);
        Assert.That(r.Acsr_ & ACO, Is.EqualTo(ACO), "2 V above ADC1");
        r.Cpu.WriteData(r.Prr, 0x20);               // PRTIM0 only
        r.Step(4);
        Assert.That(r.Acsr_ & (ACO | ACI), Is.EqualTo(ACO), "PRADC unchanged");
        r.Cpu.WriteData(r.Prr, 0x00);
        r.Cpu.WriteData(r.Adcsra, 0x80);            // ADEN: AIN1
        r.Step(4);
        r.Cpu.WriteData(r.Acsr, ACI);
        Assert.That(r.Acsr_ & ACO, Is.Zero, "2 V below AIN1");
        r.Cpu.WriteData(r.Prr, 0x01);
        r.Step(4);
        r.Cpu.WriteData(r.Prr, 0x00);
        r.Step(4);
        Assert.That(r.Acsr_ & (ACO | ACI), Is.Zero, "AIN1 throughout");
    }
}
