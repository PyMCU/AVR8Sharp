using System.Text;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The Analog Comparator chapters of the ATmega328P (23), ATmega2560 (25), ATtiny25/45/85 (16) and ATtiny24/44/84 (15),
/// statement by statement on each board preset.
/// </summary>
[TestFixture]
public class Audit3ComparatorTests
{
    const int ACD = 0x80, ACBG = 0x40, ACO = 0x20, ACI = 0x10, ACIE = 0x08, ACIC = 0x04, ACIS1 = 0x02, ACIS0 = 0x01;
    const int ACME = 0x40, ADEN = 0x80, ADSC = 0x40, ADATE = 0x20;
    const int ICNC1 = 0x80, ICES1 = 0x40, WGM13 = 0x10, WGM12 = 0x08, CS10 = 0x01, ICF1 = 0x20, ICIE1 = 0x20;

    public sealed class Rig
    {
        public required string Name;
        public required AvrTestSimulation Sim;
        public required AnalogComparatorPeripheral Ac;
        public required AdcPeripheral Adc;
        public required GpioPort AinPort;
        public required int Ain0Pin, Ain1Pin;
        public required ushort Acsr, Adcsra, Adcsrb, Admux, Prr, Didr, Pin;
        public required int Ain0D, Ain1D, Channels, AcompVector;
        public bool HasAcic;
        public ushort Tccr1b, Tifr1, Timsk1;
        public int CaptVector;

        public AVR8Sharp.Core.Cpu Cpu => Sim.Cpu;
        public int Acsr_ => Cpu.ReadData(Acsr);

        public void Step(int cycles)
        {
            for (var i = 0; i < cycles; i++)
            {
                Cpu.Cycles++;
                Cpu.Tick();
            }
        }

        // ACME set, ADEN clear, and the MUX bits of channel n; extra lands in the bits Table 23-1 / 25-1 / 15-1 leaves out
        public void SelectChannel(int n, int extra = 0)
        {
            if (Name == "m2560")
            {
                Cpu.WriteData(Admux, (byte)((n & 7) | extra));
                Cpu.WriteData(Adcsrb, (byte)(ACME | (n >= 8 ? 0x08 : 0)));
            }
            else
            {
                // ACME first: on the ATmega328P, ACME set while MUX3 is 1 turns the multiplexers off (errata DS80000855C, 2.4.1;
                // "Work around: Clear the MUX3 bit before setting the ACME bit")
                Cpu.WriteData(Admux, (byte)n);
                Cpu.WriteData(Adcsrb, ACME);
                Cpu.WriteData(Admux, (byte)(n | extra));
            }
        }
    }

    public static readonly string[] Chips = ["m328", "m2560", "t85", "t84"];
    public static readonly string[] CaptureChips = ["m328", "m2560", "t84"];

    public static Rig Make(string chip)
    {
        switch (chip)
        {
            case "m328":
            {
                var b = new ArduinoUnoSimulation();
                return new Rig
                {
                    Name = chip, Sim = b, Ac = b.Comparator, Adc = b.Adc, AinPort = b.PortD, Ain0Pin = 6, Ain1Pin = 7,
                    Acsr = 0x50, Adcsra = 0x7a, Adcsrb = 0x7b, Admux = 0x7c, Prr = 0x64, Didr = 0x7f, Pin = 0x29,
                    Ain0D = 0x01, Ain1D = 0x02, Channels = 8, AcompVector = 0x2e,
                    HasAcic = true, Tccr1b = 0x81, Tifr1 = 0x36, Timsk1 = 0x6f, CaptVector = 0x14,
                };
            }
            case "m2560":
            {
                var b = new ArduinoMegaSimulation();
                return new Rig
                {
                    Name = chip, Sim = b, Ac = b.Comparator, Adc = b.Adc, AinPort = b.PortE, Ain0Pin = 2, Ain1Pin = 3,
                    Acsr = 0x50, Adcsra = 0x7a, Adcsrb = 0x7b, Admux = 0x7c, Prr = 0x64, Didr = 0x7f, Pin = 0x2c,
                    Ain0D = 0x01, Ain1D = 0x02, Channels = 16, AcompVector = 0x38,
                    HasAcic = true, Tccr1b = 0x81, Tifr1 = 0x36, Timsk1 = 0x6f, CaptVector = 0x20,
                };
            }
            case "t85":
            {
                var b = new ATtiny85Simulation();
                return new Rig
                {
                    Name = chip, Sim = b, Ac = b.Comparator, Adc = b.Adc, AinPort = b.PortB, Ain0Pin = 0, Ain1Pin = 1,
                    Acsr = 0x28, Adcsra = 0x26, Adcsrb = 0x23, Admux = 0x27, Prr = 0x40, Didr = 0x34, Pin = 0x36,
                    Ain0D = 0x01, Ain1D = 0x02, Channels = 4, AcompVector = 0x07,
                };
            }
            case "t84":
            {
                var b = ATtinyX4Simulation.ATtiny84();
                return new Rig
                {
                    Name = chip, Sim = b, Ac = b.Comparator, Adc = b.Adc, AinPort = b.PortA, Ain0Pin = 1, Ain1Pin = 2,
                    Acsr = 0x28, Adcsra = 0x26, Adcsrb = 0x23, Admux = 0x27, Prr = 0x20, Didr = 0x21, Pin = 0x39,
                    Ain0D = 0x02, Ain1D = 0x04, Channels = 8, AcompVector = 0x0c,
                    HasAcic = true, Tccr1b = 0x4e, Tifr1 = 0x2b, Timsk1 = 0x2c, CaptVector = 0x05,
                };
            }
            default: throw new ArgumentException(chip);
        }
    }

    // Word 0 jumps to main, every vector word up to the one named jumps to bad, the named one to isr (r20 = 0xAA)
    static string Program(int vector)
    {
        var sb = new StringBuilder("rjmp main\n");
        for (var w = 1; w <= vector; w++) sb.Append(w == vector ? "rjmp isr\n" : "rjmp bad\n");
        sb.Append("main:\nsei\nloop: rjmp loop\nbad: ldi r20, 0xEE\nrjmp bad\nisr: ldi r20, 0xAA\nhold: rjmp hold\n");
        return sb.ToString();
    }

    // Overview

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "23 / 25 / 16 / 15 Overview: \"When the voltage on the positive pin AIN0 is higher than the voltage on the negative " +
                        "pin AIN1, the Analog Comparator output, ACO, is set.\" Equal is not higher.")]
    public void Aco_Is_Set_Only_When_Ain0_Is_Higher(string chip)
    {
        var r = Make(chip);
        r.Ac.Ain1Volts = 2.0;
        r.Ac.Ain0Volts = 2.5;
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.EqualTo(ACO), "2.5 V > 2.0 V");
        r.Ac.Ain0Volts = 2.0;
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.Zero, "2.0 V is not higher than 2.0 V");
        r.Ac.Ain0Volts = 1.0;
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.Zero);
    }

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "ACSR bit 5 ACO: \"The output of the Analog Comparator is synchronized and then directly connected to ACO. " +
                        "The synchronization introduces a delay of 1 - 2 clock cycles.\"")]
    public void Aco_Follows_After_One_To_Two_Cycles(string chip)
    {
        var r = Make(chip);
        r.Ac.Ain1Volts = 1.0;
        r.Step(10);
        r.Ac.Ain0Volts = 2.0;
        Assert.That(r.Acsr_ & ACO, Is.Zero, "not at once");
        r.Step(2);
        Assert.That(r.Acsr_ & ACO, Is.EqualTo(ACO), "within two cycles");
    }

    // Registers

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "ACSR, ADCSRB and DIDR1 / DIDR0 register diagrams: initial values 0, ACO N/A; ACO read-only; ACIC (bit 2) " +
                        "R/W on the ATmega328P, ATmega2560 and ATtiny24/44/84, \"a reserved bit in the ATtiny25/45/85 and will always " +
                        "read as zero\"; DIDR1 bits 7:2 \"will always read as zero\"")]
    public void Register_Reset_Values_And_Writable_Bits(string chip)
    {
        var r = Make(chip);
        r.Ac.Ain0Volts = 1.0;
        r.Step(4);
        r.Cpu.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(r.Acsr_ & ~ACO, Is.Zero, "ACSR initial value");
            Assert.That(r.Acsr_ & ACO, Is.EqualTo(ACO), "ACO is the comparison (N/A)");
            Assert.That(r.Cpu.ReadData(r.Adcsrb) & ACME, Is.Zero, "ACME initial value");
            Assert.That(r.Cpu.ReadData(r.Didr) & (r.Ain0D | r.Ain1D), Is.Zero, "AIN1D, AIN0D initial value");
        });

        r.Ac.Ain0Volts = 0;
        r.Step(4);
        r.Cpu.WriteData(r.Acsr, 0xff);
        r.Cpu.WriteData(r.Adcsrb, ACME);
        r.Cpu.WriteData(r.Didr, (byte)(r.Ain0D | r.Ain1D));
        var acic = r.HasAcic ? ACIC : 0;
        Assert.Multiple(() =>
        {
            Assert.That(r.Acsr_, Is.EqualTo(ACD | ACBG | ACIE | acic | ACIS1 | ACIS0), "ACO stays the comparison, ACI is cleared by the one written");
            Assert.That(r.Cpu.ReadData(r.Adcsrb) & ACME, Is.EqualTo(ACME), "ACME R/W");
            Assert.That(r.Cpu.ReadData(r.Didr) & (r.Ain0D | r.Ain1D), Is.EqualTo(r.Ain0D | r.Ain1D), "AIN1D, AIN0D R/W");
        });
        if (chip is "m328" or "m2560")
        {
            r.Cpu.WriteData(r.Didr, 0xff);
            Assert.That(r.Cpu.ReadData(r.Didr), Is.EqualTo(0x03), "DIDR1 bits 7:2 read zero");
        }
    }

    // Analog Comparator Multiplexed Input

    public static IEnumerable<TestCaseData> MuxRows()
    {
        foreach (var chip in Chips)
        {
            var n = chip switch { "m2560" => 16, "t85" => 4, _ => 8 };
            for (var ch = 0; ch < n; ch++) yield return new TestCaseData(chip, ch).SetName($"Mux_{chip}_ADC{ch}");
        }
    }

    [TestCaseSource(nameof(MuxRows))]
    [Test(Description = "Table 23-1 / 25-1 / 16-1 / 15-1, Analog Comparator Multiplexed Input: ACME = 1, ADEN = 0 and the MUX bits " +
                        "of row n put ADCn on the negative input; ACME = 0 (any MUX) or ADEN = 1 (any MUX) put AIN1 there")]
    public void Multiplexed_Input_Row(string chip, int channel)
    {
        var r = Make(chip);
        r.Ac.Ain0Volts = 2.5;
        r.Ac.Ain1Volts = 4.0;
        for (var i = 0; i < r.Channels; i++) r.Adc.ChannelValues[i] = i == channel ? 1.0 : 4.0;
        r.SelectChannel(channel);
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.EqualTo(ACO), "ADCn at 1 V is the negative input");

        for (var i = 0; i < r.Channels; i++) r.Adc.ChannelValues[i] = i == channel ? 4.0 : 1.0;
        r.Ac.Ain1Volts = 1.0;
        r.Ac.Update();
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.Zero, "ADCn at 4 V is the negative input, not AIN1 nor another channel");

        r.Cpu.WriteData(r.Adcsrb, (byte)(r.Cpu.ReadData(r.Adcsrb) & ~ACME));
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.EqualTo(ACO), "ACME = 0: AIN1 at 1 V");

        r.Cpu.WriteData(r.Adcsrb, (byte)(r.Cpu.ReadData(r.Adcsrb) | ACME));
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.Zero, "ACME = 1 again: ADCn");
        r.Cpu.WriteData(r.Adcsra, ADEN);
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.EqualTo(ACO), "ADEN = 1: AIN1 at 1 V");
    }

    [TestCase("m328", 0x08, TestName = "Mux_m328_MUX3_Not_In_The_Table")]
    [TestCase("m2560", 0x18, TestName = "Mux_m2560_MUX4_3_Not_In_The_Table")]
    [TestCase("t84", 0x20, TestName = "Mux_t84_MUX5_Not_In_The_Table")]
    [Test(Description = "Table 23-1 lists MUX2...0, Table 25-1 MUX5 and MUX2:0, Table 15-1 MUX4:0: the ADMUX bits the table does not " +
                        "list do not change the input it gives")]
    public void Mux_Bits_Outside_The_Table_Do_Not_Matter(string chip, int extra)
    {
        var r = Make(chip);
        r.Ac.Ain0Volts = 2.5;
        r.Ac.Ain1Volts = 4.0;
        for (var i = 0; i < r.Channels; i++) r.Adc.ChannelValues[i] = i == 3 ? 1.0 : 4.0;
        r.SelectChannel(3, extra);
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.EqualTo(ACO), "ADC3");
    }

    // ACSR bits

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "ACSR bit 6 ACBG: \"When this bit is set, a fixed bandgap reference voltage replaces the positive input to the " +
                        "Analog Comparator. When this bit is cleared, AIN0 is applied to the positive input\" (1.1 V nominal)")]
    public void Acbg_Puts_The_Bandgap_On_The_Positive_Input(string chip)
    {
        var r = Make(chip);
        r.Ac.Ain0Volts = 5.0;
        r.Ac.Ain1Volts = 1.2;
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.EqualTo(ACO), "AIN0 at 5 V");
        r.Cpu.WriteData(r.Acsr, ACBG);
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.Zero, "1.1 V < 1.2 V");
        r.Ac.Ain1Volts = 1.0;
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.EqualTo(ACO), "1.1 V > 1.0 V");
        r.Ac.Ain0Volts = 0;
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.EqualTo(ACO), "AIN0 is not connected");
        r.Cpu.WriteData(r.Acsr, 0);
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.Zero, "ACBG cleared: AIN0 at 0 V again");
    }

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "ACSR bit 7 ACD: \"When this bit is written logic one, the power to the Analog Comparator is switched off. " +
                        "This bit can be set at any time to turn off the Analog Comparator.\"")]
    public void Acd_Switches_The_Comparator_Off(string chip)
    {
        var r = Make(chip);
        r.Ac.Ain1Volts = 1.0;
        r.Step(4);
        r.Cpu.WriteData(r.Acsr, ACD);
        r.Ac.Ain0Volts = 2.0;
        r.Step(10);
        Assert.That(r.Acsr_ & (ACO | ACI), Is.Zero, "no comparison, no event");
        r.Cpu.WriteData(r.Acsr, 0);
        r.Step(4);
        Assert.That(r.Acsr_ & (ACO | ACI), Is.EqualTo(ACO | ACI), "powered again");
    }

    public static IEnumerable<TestCaseData> AcisRows()
    {
        foreach (var chip in Chips)
        {
            yield return new TestCaseData(chip, 0, true, true).SetName($"Acis_{chip}_00_Toggle");
            yield return new TestCaseData(chip, ACIS0, false, false).SetName($"Acis_{chip}_01_Reserved");
            yield return new TestCaseData(chip, ACIS1, false, true).SetName($"Acis_{chip}_10_Falling");
            yield return new TestCaseData(chip, ACIS1 | ACIS0, true, false).SetName($"Acis_{chip}_11_Rising");
        }
    }

    [TestCaseSource(nameof(AcisRows))]
    [Test(Description = "Table 23-2 / 25-2 / 16-2 / 15-2 ACIS1/ACIS0 Settings, and ACSR bit 4 ACI: \"This bit is set by hardware when a " +
                        "comparator output event triggers the interrupt mode defined by ACIS1 and ACIS0.\"")]
    public void Acis_Row(string chip, int acis, bool onRising, bool onFalling)
    {
        var r = Make(chip);
        r.Ac.Ain1Volts = 1.0;
        r.Step(4);
        r.Cpu.WriteData(r.Acsr, (byte)(acis | ACI));
        r.Ac.Ain0Volts = 2.0;
        r.Step(4);
        var rising = (r.Acsr_ & ACI) != 0;
        r.Cpu.WriteData(r.Acsr, (byte)(acis | ACI));
        r.Ac.Ain0Volts = 0;
        r.Step(4);
        var falling = (r.Acsr_ & ACI) != 0;
        Assert.Multiple(() =>
        {
            Assert.That(rising, Is.EqualTo(onRising), "rising output edge");
            Assert.That(falling, Is.EqualTo(onFalling), "falling output edge");
        });
    }

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "ACSR bit 4 ACI: \"ACI is cleared by writing a logic one to the flag\"; a zero leaves it")]
    public void Aci_Is_Cleared_By_Writing_One(string chip)
    {
        var r = Make(chip);
        r.Ac.Ain0Volts = 1.0;
        r.Step(4);
        Assert.That(r.Acsr_ & ACI, Is.EqualTo(ACI));
        r.Cpu.WriteData(r.Acsr, 0);
        Assert.That(r.Acsr_ & ACI, Is.EqualTo(ACI), "a zero leaves it");
        r.Cpu.WriteData(r.Acsr, ACI);
        Assert.That(r.Acsr_ & ACI, Is.Zero);
    }

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "ACSR bits 4, 3: \"The Analog Comparator interrupt routine is executed if the ACIE bit is set and the I-bit in " +
                        "SREG is set. ACI is cleared by hardware when executing the corresponding interrupt handling vector.\" Vector " +
                        "ANALOG_COMP / ANA_COMP of the chip's table")]
    public void Acie_Runs_The_Vector_Which_Clears_Aci(string chip)
    {
        var r = Make(chip);
        r.Sim.WithAsm(Program(r.AcompVector));
        r.Cpu.WriteData(r.Acsr, ACIE);
        r.Sim.RunCycles(100);
        r.Ac.Ain0Volts = 1.0;
        r.Sim.RunCycles(100);
        Assert.Multiple(() =>
        {
            Assert.That(r.Cpu.Mmio.Data[20], Is.EqualTo(0xAA), "the comparator vector ran");
            Assert.That(r.Acsr_ & ACI, Is.Zero, "ACI cleared by the vector");
        });
    }

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "ACSR bit 3 ACIE: \"When written logic zero, the interrupt is disabled.\" ACI is set and stays set")]
    public void Acie_Zero_Disables_The_Interrupt(string chip)
    {
        var r = Make(chip);
        r.Sim.WithAsm(Program(r.AcompVector));
        r.Sim.RunCycles(100);
        r.Ac.Ain0Volts = 1.0;
        r.Sim.RunCycles(100);
        Assert.Multiple(() =>
        {
            Assert.That(r.Cpu.Mmio.Data[20], Is.Zero, "no vector");
            Assert.That(r.Acsr_ & ACI, Is.EqualTo(ACI));
        });
    }

    // ACIC and the input capture of Timer/Counter1

    static void Capture(Rig r, int tccr1b, bool acic)
    {
        r.Cpu.WriteData(r.Tccr1b, (byte)tccr1b);
        r.Cpu.WriteData(r.Acsr, (byte)(acic ? ACIC : 0));
        r.Ac.Ain1Volts = 1.0;
        r.Step(20);
        r.Cpu.WriteData(r.Tifr1, ICF1);
    }

    static int CyclesToCapture(Rig r)
    {
        r.Ac.Ain0Volts = 2.0;
        for (var i = 1; i <= 20; i++)
        {
            r.Step(1);
            if ((r.Cpu.ReadData(r.Tifr1) & ICF1) != 0) return i;
        }
        return -1;
    }

    [TestCaseSource(nameof(CaptureChips))]
    [Test(Description = "ACSR bit 2 ACIC: \"When written logic one, this bit enables the input capture function in Timer/Counter1 to be " +
                        "triggered by the Analog Comparator ... When written logic zero, no connection between the Analog Comparator and " +
                        "the input capture function exists.\"")]
    public void Acic_Connects_The_Comparator_To_The_Input_Capture(string chip)
    {
        var off = Make(chip);
        Capture(off, ICES1 | CS10, acic: false);
        Assert.That(CyclesToCapture(off), Is.EqualTo(-1), "ACIC = 0: no capture");

        var on = Make(chip);
        Capture(on, ICES1 | CS10, acic: true);
        Assert.That(CyclesToCapture(on), Is.InRange(1, 6), "ACIC = 1: the rising output captures");
    }

    [TestCaseSource(nameof(CaptureChips))]
    [Test(Description = "ACSR bit 2 ACIC: the comparator utilizes \"the noise canceler and edge select features of the Timer/Counter1 " +
                        "Input Capture\": ICES1 picks the edge, and ICNC1 \"increases the delay by four system clock cycles\"")]
    public void Acic_Uses_Edge_Select_And_Noise_Canceler(string chip)
    {
        var falling = Make(chip);
        Capture(falling, CS10, acic: true);
        Assert.That(CyclesToCapture(falling), Is.EqualTo(-1), "ICES1 = 0: a rising output edge does not capture");
        falling.Ac.Ain0Volts = 0;
        falling.Step(10);
        Assert.That(falling.Cpu.ReadData(falling.Tifr1) & ICF1, Is.EqualTo(ICF1), "the falling edge does");

        var plain = Make(chip);
        Capture(plain, ICES1 | CS10, acic: true);
        var filtered = Make(chip);
        Capture(filtered, ICNC1 | ICES1 | CS10, acic: true);
        Assert.That(CyclesToCapture(filtered) - CyclesToCapture(plain), Is.EqualTo(4));
    }

    [TestCaseSource(nameof(CaptureChips))]
    [Test(Description = "ACSR bit 2 ACIC: \"To make the comparator trigger the Timer/Counter1 Input Capture interrupt, the ICIE1 bit in " +
                        "the Timer Interrupt Mask Register (TIMSK1) must be set.\"")]
    public void Acic_Capture_Interrupt_Needs_Icie1(string chip)
    {
        foreach (var icie in new[] { false, true })
        {
            var r = Make(chip);
            r.Sim.WithAsm(Program(r.CaptVector));
            r.Cpu.WriteData(r.Tccr1b, ICES1 | CS10);
            r.Cpu.WriteData(r.Acsr, ACIC);
            r.Ac.Ain1Volts = 1.0;
            r.Sim.RunCycles(50);
            r.Cpu.WriteData(r.Tifr1, ICF1);
            if (icie) r.Cpu.WriteData(r.Timsk1, ICIE1);
            r.Ac.Ain0Volts = 2.0;
            r.Sim.RunCycles(100);
            Assert.That(r.Cpu.Mmio.Data[20], Is.EqualTo(icie ? 0xAA : 0), icie ? "TIMER1 CAPT ran" : "no vector without ICIE1");
        }
    }

    [TestCaseSource(nameof(CaptureChips))]
    [Test(Description = "Input Capture Trigger Source: \"Be aware that changing trigger source can trigger a capture.\" ICP1 low, ACO high, " +
                        "rising edge selected: setting ACIC is a rising edge")]
    public void Changing_The_Trigger_Source_Can_Capture(string chip)
    {
        var r = Make(chip);
        r.Cpu.WriteData(r.Tccr1b, ICES1 | CS10);
        r.Ac.Ain0Volts = 2.0;
        r.Step(10);
        r.Cpu.WriteData(r.Tifr1, ICF1);
        r.Cpu.WriteData(r.Acsr, ACIC);
        r.Step(10);
        Assert.That(r.Cpu.ReadData(r.Tifr1) & ICF1, Is.EqualTo(ICF1));
    }

    [TestCaseSource(nameof(CaptureChips))]
    [Test(Description = "Input Capture Trigger Source: \"the input of the noise canceler and edge detector is always enabled unless the " +
                        "Timer/Counter is set in a Waveform Generation mode that uses ICR1 to define TOP\": in mode 12 ACO captures nothing")]
    public void Acic_Captures_Nothing_With_Icr1_As_Top(string chip)
    {
        var r = Make(chip);
        var icr1 = (ushort)(chip == "t84" ? 0x44 : 0x86);
        r.Cpu.WriteData(r.Tccr1b, WGM13 | WGM12);
        r.Cpu.WriteData((ushort)(icr1 + 1), 0xff); // TOP = 0xFFFF, far beyond the test
        r.Cpu.WriteData(icr1, 0xff);
        Capture(r, WGM13 | WGM12 | ICES1 | CS10, acic: true);
        Assert.Multiple(() =>
        {
            Assert.That(CyclesToCapture(r), Is.EqualTo(-1), "no ICF1");
            Assert.That(r.Cpu.ReadData(icr1) | (r.Cpu.ReadData((ushort)(icr1 + 1)) << 8), Is.EqualTo(0xffff), "ICR1 keeps TOP");
        });
    }

    [TestCase(0x91, 0x38, TestName = "Mega_Aco_Does_Not_Capture_Timer3")]
    [TestCase(0xa1, 0x39, TestName = "Mega_Aco_Does_Not_Capture_Timer4")]
    [TestCase(0x121, 0x3a, TestName = "Mega_Aco_Does_Not_Capture_Timer5")]
    [Test(Description = "ATmega2560 17.6, Note: \"The Analog Comparator Output (ACO) can only trigger the Timer/Counter1 ICP - not " +
                        "Timer/Counter3, 4 or 5.\"")]
    public void Mega_Aco_Captures_Timer1_Only(int tccrnb, int tifrn)
    {
        var r = Make("m2560");
        r.Cpu.WriteData((ushort)tccrnb, ICES1 | CS10);
        Capture(r, ICES1 | CS10, acic: true);
        r.Cpu.WriteData((ushort)tifrn, ICF1);
        r.Ac.Ain0Volts = 2.0;
        r.Step(20);
        Assert.Multiple(() =>
        {
            Assert.That(r.Cpu.ReadData(r.Tifr1) & ICF1, Is.EqualTo(ICF1), "Timer/Counter1 captures");
            Assert.That(r.Cpu.ReadData((ushort)tifrn) & ICF1, Is.Zero, "this one does not");
        });
    }

    // DIDR

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "DIDR1 (megas) / DIDR0 (ATtinies) AIN1D, AIN0D: \"When this bit is written logic one, the digital input buffer on " +
                        "the AIN1/0 pin is disabled. The corresponding PIN Register bit will always read as zero when this bit is set.\"")]
    public void Ain_Digital_Input_Disable_Reads_Zero(string chip)
    {
        var r = Make(chip);
        r.AinPort.SetPinValue((byte)r.Ain0Pin, true);
        r.AinPort.SetPinValue((byte)r.Ain1Pin, true);
        r.Step(4);
        var both = (1 << r.Ain0Pin) | (1 << r.Ain1Pin);
        Assert.That(r.Cpu.ReadData(r.Pin) & both, Is.EqualTo(both), "enabled: the pins read high");
        r.Cpu.WriteData(r.Didr, (byte)r.Ain0D);
        r.Step(4);
        Assert.That(r.Cpu.ReadData(r.Pin) & both, Is.EqualTo(1 << r.Ain1Pin), "AIN0D: AIN0 reads zero");
        r.Cpu.WriteData(r.Didr, (byte)(r.Ain0D | r.Ain1D));
        r.Step(4);
        Assert.That(r.Cpu.ReadData(r.Pin) & both, Is.Zero, "AIN1D too");
    }

    // PRADC

    [TestCase("m328")]
    [TestCase("m2560")]
    [Test(Description = "PRR / PRR0 bit 0 PRADC (megas): \"The analog comparator cannot use the ADC input MUX when the ADC is shut down\": " +
                        "only the multiplexer is named, so with ACME clear the comparator still compares AIN0 with AIN1")]
    public void Mega_Comparator_Works_With_Pradc(string chip)
    {
        var r = Make(chip);
        r.Cpu.WriteData(r.Prr, 0x01);
        r.Ac.Ain1Volts = 1.0;
        r.Ac.Ain0Volts = 2.0;
        r.Step(4);
        Assert.That(r.Acsr_ & (ACO | ACI), Is.EqualTo(ACO | ACI));
    }

    // The comparator as the ADC's auto trigger

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "ADTS2:0 = 001, Analog Comparator: the comparator event that sets ACI starts a conversion (ADSC reads one)")]
    public void Comparator_Event_Starts_An_Auto_Triggered_Conversion(string chip)
    {
        var r = Make(chip);
        r.Ac.Ain1Volts = 1.0;
        r.Cpu.WriteData(r.Adcsrb, 0x01);
        r.Cpu.WriteData(r.Adcsra, ADEN | ADATE | 0x07);
        r.Step(300);
        Assert.That(r.Cpu.ReadData(r.Adcsra) & ADSC, Is.Zero, "no trigger yet");
        r.Ac.Ain0Volts = 2.0;
        r.Step(4);
        Assert.That(r.Acsr_ & ACI, Is.EqualTo(ACI));
        r.Step(300);
        Assert.That(r.Cpu.ReadData(r.Adcsra) & ADSC, Is.EqualTo(ADSC), "the conversion started");
    }
}
