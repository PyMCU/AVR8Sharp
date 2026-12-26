using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Third audit of the ATtiny13A (DS40002307A), chapters 13 (Analog Comparator) and 14 (Analog to Digital Converter),
/// against the ATtiny13 preset.
/// </summary>
[TestFixture]
public class Audit3Attiny13AnalogTests
{
    const ushort ACSR = 0x28, ADMUX = 0x27, ADCSRA = 0x26, ADCH = 0x25, ADCL = 0x24, ADCSRB = 0x23, DIDR0 = 0x34;
    const ushort PINB = 0x36, DDRB = 0x37, PCMSK = 0x35, MCUCR = 0x55, GIMSK = 0x5B, GIFR = 0x5A, PRR = 0x45;
    const ushort TCCR0B = 0x53, OCR0A = 0x56, OCR0B = 0x49;
    const byte ACO = 0x20, ACI = 0x10, ADEN = 0x80, ADSC = 0x40, ADATE = 0x20, ADIF = 0x10;

    static byte Peek(ATtiny13Simulation sim, ushort a) => sim.Cpu.Mmio.Data[a];

    // Cycles until the condition holds, stepping one cycle at a time (an empty flash runs NOPs)
    static long Until(ATtiny13Simulation sim, Func<bool> condition, long max = 100_000)
    {
        for (long k = 1; k <= max; k++)
        {
            sim.RunCycles(1);
            if (condition()) return k;
        }
        throw new AssertionException("condition never held");
    }

    static bool Adif(ATtiny13Simulation sim) => (Peek(sim, ADCSRA) & ADIF) != 0;

    // ---------------------------------------------------------------- 13 Analog Comparator

    [TestCase(2.0, 1.0, true)]
    [TestCase(1.0, 2.0, false)]
    [TestCase(1.5, 1.5, false)]
    [Description("13: \"When the voltage on the positive pin AIN0 is higher than the voltage on the negative pin AIN1, the Analog Comparator output, ACO, is set.\"")]
    public void Aco_Is_Set_When_Ain0_Is_Higher(double ain0, double ain1, bool aco)
    {
        var sim = new ATtiny13Simulation();
        sim.Comparator.Ain1Volts = ain1;
        sim.Comparator.Ain0Volts = ain0;
        sim.RunCycles(4);
        Assert.That((Peek(sim, ACSR) & ACO) != 0, Is.EqualTo(aco));
    }

    [Test(Description = "13.2.2 ACO: \"The output of the Analog Comparator is synchronized and then directly connected to ACO. The synchronization introduces a delay of 1 - 2 clock cycles.\"")]
    public void Aco_Follows_Within_Two_Cycles()
    {
        var sim = new ATtiny13Simulation();
        sim.Comparator.Ain1Volts = 1.0;
        sim.RunCycles(4);
        sim.Comparator.Ain0Volts = 2.0;
        var k = Until(sim, () => (Peek(sim, ACSR) & ACO) != 0, 10);
        Assert.That(k, Is.InRange(1, 2));
    }

    [Test(Description = "13.2.2: ACO is R and its initial value N/A; ACI is cleared by writing a logic one, a zero leaves it")]
    public void Aco_Is_Read_Only_And_Aci_Clears_By_Writing_One()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        sim.Comparator.Ain1Volts = 1.0;
        sim.Comparator.Ain0Volts = 2.0;
        sim.RunCycles(4);
        Assert.That(Peek(sim, ACSR) & (ACO | ACI), Is.EqualTo(ACO | ACI), "ACO set, toggle set ACI");
        cpu.WriteData(ACSR, 0x00);
        Assert.That(Peek(sim, ACSR) & (ACO | ACI), Is.EqualTo(ACO | ACI), "a zero clears neither");
        cpu.WriteData(ACSR, ACI);
        Assert.That(Peek(sim, ACSR) & (ACO | ACI), Is.EqualTo(ACO), "a one clears ACI, ACO stays");

        var other = new ATtiny13Simulation();
        other.Comparator.Ain0Volts = 2.0;
        other.Reset();
        Assert.That(Peek(other, ACSR) & ACO, Is.EqualTo(ACO), "after a reset ACO is the comparison of the inputs");
    }

    [Test(Description = "13 and 13.2.2 ACI/ACIE: \"The Analog Comparator interrupt routine is executed if the ACIE bit is set and the I-bit in SREG is set. " +
                        "ACI is cleared by hardware when executing the corresponding interrupt handling vector.\" ANA_COMP is vector 6, word 0x0005")]
    public void Aci_Runs_Vector_5_And_Is_Cleared()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
            rjmp main
            .org 0x0A
            inc r20
            reti
            .org 0x20
            main:
            ldi r16, 0x08
            out 0x08, r16
            sei
            loop:
            rjmp loop
            """);
        sim.Comparator.Ain1Volts = 1.0;
        sim.RunCycles(50);
        Assert.That(sim.Data[20], Is.Zero);
        sim.Comparator.Ain0Volts = 2.0;
        sim.RunCycles(50);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo(1), "ISR at word 5 ran once");
            Assert.That(Peek(sim, ACSR) & ACI, Is.Zero, "ACI cleared by the vector");
        });
    }

    [Test(Description = "13.2.2 ACIE: \"When written logic zero, the interrupt is disabled.\" ACI is set, no ISR runs")]
    public void Aci_Without_Acie_Runs_Nothing()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
            rjmp main
            .org 0x0A
            inc r20
            reti
            .org 0x20
            main:
            sei
            loop:
            rjmp loop
            """);
        sim.Comparator.Ain1Volts = 1.0;
        sim.RunCycles(20);
        sim.Comparator.Ain0Volts = 2.0;
        sim.RunCycles(50);
        Assert.That((sim.Data[20], Peek(sim, ACSR) & ACI), Is.EqualTo((0, ACI)));
    }

    [TestCase(0, true, true, TestName = "ACIS 00 toggle: both edges")]
    [TestCase(1, false, false, TestName = "ACIS 01 reserved: no flag (choice)")]
    [TestCase(2, false, true, TestName = "ACIS 10 falling edge only")]
    [TestCase(3, true, false, TestName = "ACIS 11 rising edge only")]
    [Description("13.2.2 Table 13-2 ACIS1/ACIS0 Settings")]
    public void Acis_Selects_The_Event(int acis, bool onRise, bool onFall)
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        sim.Comparator.Ain1Volts = 1.0;
        cpu.WriteData(ACSR, (byte)acis);
        sim.RunCycles(4);
        sim.Comparator.Ain0Volts = 2.0;
        sim.RunCycles(4);
        var rise = (Peek(sim, ACSR) & ACI) != 0;
        cpu.WriteData(ACSR, (byte)(ACI | acis));
        sim.Comparator.Ain0Volts = 0.5;
        sim.RunCycles(4);
        var fall = (Peek(sim, ACSR) & ACI) != 0;
        Assert.That((rise, fall), Is.EqualTo((onRise, onFall)));
    }

    [Test(Description = "13.2.2 ACD: \"When this bit is written logic one, the power to the Analog Comparator is switched off.\" ACO and ACI do not move")]
    public void Acd_Switches_The_Comparator_Off()
    {
        var sim = new ATtiny13Simulation();
        sim.Comparator.Ain1Volts = 1.0;
        sim.Cpu.WriteData(ACSR, 0x80);
        sim.Comparator.Ain0Volts = 2.0;
        sim.RunCycles(10);
        Assert.That(Peek(sim, ACSR) & (ACO | ACI), Is.Zero);
    }

    [Test(Description = "13.2.2 ACBG: \"When this bit is set, a fixed bandgap reference voltage replaces the positive input to the Analog Comparator. " +
                        "When this bit is cleared, AIN0 is applied to the positive input\"")]
    public void Acbg_Puts_The_Bandgap_On_The_Positive_Input()
    {
        var sim = new ATtiny13Simulation();
        sim.Comparator.Ain0Volts = 0.0;
        sim.Comparator.Ain1Volts = 0.5;
        sim.RunCycles(4);
        var withAin0 = Peek(sim, ACSR) & ACO;
        sim.Cpu.WriteData(ACSR, 0x40);
        sim.RunCycles(4);
        var withBandgap = Peek(sim, ACSR) & ACO;
        Assert.That((withAin0, withBandgap), Is.EqualTo((0, ACO)), "1.1 V > 0.5 V > 0 V");
    }

    [TestCase(0, 0, 0, -1)]
    [TestCase(0, 1, 2, -1)]
    [TestCase(1, 1, 3, -1)]
    [TestCase(1, 0, 0, 0)]
    [TestCase(1, 0, 1, 1)]
    [TestCase(1, 0, 2, 2)]
    [TestCase(1, 0, 3, 3)]
    [Description("13.1 Table 13-1 Analog Comparator Multiplexed Input (ACME, ADEN, MUX1:0 -> AIN1 or ADCn); ADCSRB bit 6 ACME")]
    public void Table_13_1_Negative_Input(int acme, int aden, int mux, int expectedChannel)
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(ADMUX, (byte)mux);
        cpu.WriteData(ADCSRB, (byte)(acme << 6));
        cpu.WriteData(ADCSRA, (byte)(aden << 7));
        sim.Comparator.Ain1Volts = 1.0;           // AIN1 below AIN0: ACO 1
        for (var ch = 0; ch < 4; ch++) sim.Adc.ChannelValues[ch] = ch == expectedChannel ? 3.0 : 0.5;
        sim.Comparator.Ain0Volts = 2.0;
        sim.RunCycles(4);
        var aco = (Peek(sim, ACSR) & ACO) != 0;
        // The selected ADC pin (3 V) is above AIN0 (2 V): ACO 0. AIN1 (1 V) is below: ACO 1
        Assert.That(aco, Is.EqualTo(expectedChannel < 0));
    }

    [Test(Description = "7.5.3 PRADC: \"The analog comparator cannot be used when the ADC is shut down.\" ACO keeps its value, ACI is not set")]
    public void Pradc_Stops_The_Comparator()
    {
        var sim = new ATtiny13Simulation();
        sim.Comparator.Ain1Volts = 1.0;
        sim.RunCycles(4);
        sim.Cpu.WriteData(PRR, 0x01);
        sim.Comparator.Ain0Volts = 2.0;
        sim.RunCycles(10);
        Assert.That(Peek(sim, ACSR) & (ACO | ACI), Is.Zero);
    }

    [Test(Description = "7.4.2: \"In the other sleep modes, the Analog Comparator is automatically disabled.\" In power-down an input change sets no ACI and wakes nothing")]
    public void Power_Down_Disables_The_Comparator()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
            rjmp main
            .org 0x0A
            inc r20
            reti
            .org 0x20
            main:
            ldi r16, 0x08
            out 0x08, r16
            ldi r16, 0x30
            out 0x35, r16
            sei
            sleep
            inc r21
            loop:
            rjmp loop
            """);
        sim.Comparator.Ain1Volts = 1.0;
        sim.RunCycles(100);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        sim.Comparator.Ain0Volts = 2.0;
        sim.RunCycles(200);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.IsSleeping, Is.True);
            Assert.That(Peek(sim, ACSR) & (ACO | ACI), Is.Zero);
            Assert.That(sim.Data[20], Is.Zero);
        });
    }

    [Test(Description = "7.1 Table 7-1 and 7.1.1: in Idle the Analog Comparator continues and its interrupt (\"Other I/O\") wakes the CPU")]
    public void Comparator_Interrupt_Wakes_From_Idle()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
            rjmp main
            .org 0x0A
            inc r20
            reti
            .org 0x20
            main:
            ldi r16, 0x08
            out 0x08, r16
            ldi r16, 0x20
            out 0x35, r16
            sei
            sleep
            inc r21
            loop:
            rjmp loop
            """);
        sim.Comparator.Ain1Volts = 1.0;
        sim.RunCycles(100);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        sim.Comparator.Ain0Volts = 2.0;
        sim.RunCycles(100);
        Assert.That((sim.Data[20], sim.Data[21]), Is.EqualTo((1, 1)));
    }

    [Test(Description = "13.2.3 DIDR0 AIN1D, AIN0D and 14.12.5 ADC3D:ADC0D: \"The corresponding PIN Register bit will always read as zero when this bit is set.\" " +
                        "Bit n is PBn: AIN0D PB0, AIN1D PB1, ADC1D PB2, ADC3D PB3, ADC2D PB4, ADC0D PB5 (pin change interrupt off)")]
    public void Didr0_Bits_Read_Zero_On_Their_Pins()
    {
        var sim = new ATtiny13Simulation();
        sim.SelfProgramming.HighFuse = 0xFE;      // RSTDISBL: PB5 is an I/O pin
        for (byte p = 0; p < 6; p++) sim.PortB.SetPinValue(p, true);
        sim.RunCycles(4);
        Assert.That(sim.Cpu.ReadData(PINB), Is.EqualTo(0x3F), "all high");
        for (var bit = 0; bit < 6; bit++)
        {
            sim.Cpu.WriteData(DIDR0, (byte)(1 << bit));
            sim.RunCycles(4);
            Assert.That(sim.Cpu.ReadData(PINB), Is.EqualTo(0x3F & ~(1 << bit)), $"DIDR0 bit {bit}");
        }
    }

    // ---------------------------------------------------------------- 14 ADC: registers

    [Test(Description = "13.2.1/14.12.4 ADCSRB, 13.2.2 ACSR, 13.2.3/14.12.5 DIDR0, 14.12.1 ADMUX, 14.12.2 ADCSRA: implemented bits read back after 0xFF and 0x00; " +
                        "reserved bits read zero; ACO and ACI cannot be written, ADIF is cleared and not set by a one")]
    public void Registers_Read_Back_Their_Bits()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        (ushort A, byte Ones, string Name)[] rows =
        [
            (ADMUX, 0x63, "ADMUX"), (ADCSRB, 0x47, "ADCSRB"), (DIDR0, 0x3F, "DIDR0"), (ACSR, 0xCB, "ACSR"), (ADCSRA, 0xEF, "ADCSRA"),
        ];
        Assert.Multiple(() =>
        {
            foreach (var (a, ones, name) in rows)
            {
                cpu.WriteData(a, 0xFF);
                Assert.That(cpu.ReadData(a), Is.EqualTo(ones), name + " after 0xFF");
                cpu.WriteData(a, 0x00);
                Assert.That(cpu.ReadData(a), Is.EqualTo(0), name + " after 0x00");
            }
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    [Description("Initial values of chapters 13 and 14 (all 0; ACO N/A, here the comparison of 0 V with 0 V), at power-on and after a reset that follows 0xFF in every register")]
    public void Registers_Initial_Values(bool afterReset)
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        ushort[] regs = [ACSR, ADMUX, ADCSRA, ADCH, ADCL, ADCSRB, DIDR0];
        if (afterReset)
        {
            foreach (var a in regs) cpu.WriteData(a, 0xFF);
            sim.RunCycles(100);
            sim.Reset();
        }
        Assert.Multiple(() =>
        {
            foreach (var a in regs) Assert.That(cpu.ReadData(a), Is.EqualTo(0), $"0x{a:X2}");
        });
    }

    // ---------------------------------------------------------------- 14 ADC: results

    [TestCase(0.0, 0x000)]
    [TestCase(2.5, 0x200)]
    [TestCase(5.0 * 1023 / 1024, 0x3FF)]
    [TestCase(5.0, 0x3FF)]
    [TestCase(6.0, 0x3FF)]
    [Description("14.11: \"ADC = VIN x 1024 / VREF ... 0x000 represents analog ground, and 0x3FF represents the selected reference voltage minus one LSB\"; " +
                 "14.6.2: \"Single ended channels that exceed VREF will result in codes close to 0x3FF\"; VCC 5 V reference")]
    public void Result_Follows_The_Formula(double vin, int expected)
    {
        var sim = new ATtiny13Simulation();
        sim.Adc.ChannelValues[0] = vin;
        sim.Cpu.WriteData(ADCSRA, ADEN | ADSC);
        Until(sim, () => Adif(sim));
        Assert.That(sim.Cpu.ReadData(ADCL) | sim.Cpu.ReadData(ADCH) << 8, Is.EqualTo(expected));
    }

    [TestCase(0, 0)]
    [TestCase(1, 1)]
    [TestCase(2, 2)]
    [TestCase(3, 3)]
    [Description("14.12.1 Table 14-3 Input Channel Selections: MUX1:0 00 ADC0, 01 ADC1, 10 ADC2, 11 ADC3")]
    public void Mux_Selects_The_Channel(int mux, int channel)
    {
        var sim = new ATtiny13Simulation();
        for (var c = 0; c < 4; c++) sim.Adc.ChannelValues[c] = 1.0 + c;
        sim.Cpu.WriteData(ADMUX, (byte)mux);
        sim.Cpu.WriteData(ADCSRA, ADEN | ADSC);
        Until(sim, () => Adif(sim));
        var result = sim.Cpu.ReadData(ADCL) | sim.Cpu.ReadData(ADCH) << 8;
        Assert.That(result, Is.EqualTo((int)Math.Floor((1.0 + channel) / 5.0 * 1024 + 0.5)), "the nearest code");
    }

    [TestCase(0, 0.55, 113)]   // 112.64 LSB: the nearest code
    [TestCase(1, 0.55, 512)]
    [Description("14.12.1 Table 14-2: REFS0 0 VCC used as analog reference, 1 Internal Voltage Reference (1.1 V, 14.3 and 14.6.2)")]
    public void Refs0_Selects_The_Reference(int refs0, double vin, int expected)
    {
        var sim = new ATtiny13Simulation();
        sim.Adc.ChannelValues[0] = vin;
        sim.Cpu.WriteData(ADMUX, (byte)(refs0 << 6));
        sim.Cpu.WriteData(ADCSRA, ADEN | ADSC);
        Until(sim, () => Adif(sim));
        Assert.That(sim.Cpu.ReadData(ADCL) | sim.Cpu.ReadData(ADCH) << 8, Is.EqualTo(expected));
    }

    [Test(Description = "14.12.3: ADLAR = 0, ADCH holds ADC9:8 and ADCL ADC7:0; ADLAR = 1, ADCH ADC9:2 and ADCL ADC1:0 in bits 7:6; " +
                        "14.12.1 ADLAR: \"Changing the ADLAR bit will affect the ADC Data Register immediately, regardless of any ongoing conversions.\"")]
    public void Adlar_Arranges_The_Result_At_Once()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        sim.Adc.ChannelValues[0] = 5.0 * 291.0 / 1024;   // 0x123, on the code itself
        cpu.WriteData(ADCSRA, ADEN | ADSC | 0x07);
        Until(sim, () => Adif(sim));
        var right = (Peek(sim, ADCH), Peek(sim, ADCL));
        cpu.WriteData(ADCSRA, ADEN | ADSC | 0x07);       // a conversion in progress
        cpu.WriteData(ADMUX, 0x20);
        var left = (Peek(sim, ADCH), Peek(sim, ADCL));
        Assert.That((right.Item1, right.Item2, left.Item1, left.Item2), Is.EqualTo(((byte)0x01, (byte)0x23, (byte)0x48, (byte)0xC0)));
    }

    [Test(Description = "14.3: \"Once ADCL is read, ADC access to data registers is blocked ... if ADCL has been read, and a conversion completes before ADCH is read, " +
                        "neither register is updated and the result from the conversion is lost. When ADCH is read, ADC access to the ADCH and ADCL Registers is re-enabled.\" " +
                        "\"the interrupt will trigger even if the result is lost\"")]
    public void Reading_Adcl_Locks_The_Data_Registers()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        sim.Adc.ChannelValues[0] = 1.0;                 // 204.8 LSB: 205 (the nearest code: the ideal transitions lie half an LSB from the codes)
        cpu.WriteData(ADCSRA, ADEN | ADSC);
        Until(sim, () => Adif(sim));
        cpu.WriteData(ADCSRA, ADEN | ADIF);
        Assert.That(cpu.ReadData(ADCL), Is.EqualTo(205));
        sim.Adc.ChannelValues[0] = 2.0;                 // 409.6 LSB: 410
        cpu.WriteData(ADCSRA, ADEN | ADSC);
        Until(sim, () => Adif(sim));
        Assert.That((Peek(sim, ADCL), Peek(sim, ADCH)), Is.EqualTo(((byte)205, (byte)0)), "the result is lost, ADIF set");
        Assert.That(cpu.ReadData(ADCH), Is.Zero);
        cpu.WriteData(ADCSRA, ADEN | ADIF);
        cpu.WriteData(ADCSRA, ADEN | ADSC);
        Until(sim, () => Adif(sim));
        Assert.That(cpu.ReadData(ADCL) | cpu.ReadData(ADCH) << 8, Is.EqualTo(410), "ADCH read re-enabled the registers");
    }

    [Test(Description = "14.12.3: \"if the result is left adjusted and no more than 8-bit precision is required, it is sufficient to read ADCH\"")]
    public void Reading_Only_Adch_Gets_Each_Result()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(ADMUX, 0x20);
        var got = new List<byte>();
        foreach (var v in new[] { 1.0, 2.0, 3.0 })
        {
            sim.Adc.ChannelValues[0] = v;
            cpu.WriteData(ADCSRA, ADEN | ADSC | ADIF);
            Until(sim, () => Adif(sim));
            got.Add(cpu.ReadData(ADCH));
        }
        Assert.That(got, Is.EqualTo(new byte[] { 204 >> 2, 409 >> 2, 614 >> 2 }));
    }

    [Test(Description = "14.2: \"The ADC contains a Sample and Hold circuit which ensures that the input voltage to the ADC is held at a constant level during conversion.\"")]
    public void Input_Is_Held_After_The_Sample()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        sim.Adc.ChannelValues[0] = 1.0;
        cpu.WriteData(ADCSRA, ADEN | ADSC | 0x07);
        sim.RunCycles(20 * 128);                       // past the sample at 13.5 ADC clocks
        sim.Adc.ChannelValues[0] = 4.0;
        Until(sim, () => Adif(sim));
        Assert.That(cpu.ReadData(ADCL) | cpu.ReadData(ADCH) << 8, Is.EqualTo(205));
    }

    // ---------------------------------------------------------------- 14 ADC: starting and timing

    [Test(Description = "14.3: \"Voltage reference and input channel selections will not go into effect until ADEN is set\"; 14.5: the prescaler \"is continuously reset when ADEN is low\": ADSC without ADEN starts nothing")]
    public void Adsc_Without_Aden_Starts_Nothing()
    {
        var sim = new ATtiny13Simulation();
        sim.Cpu.WriteData(ADCSRA, ADSC);
        Assert.That(Peek(sim, ADCSRA), Is.Zero);
        sim.RunCycles(30 * 2);
        Assert.That(Peek(sim, ADCSRA), Is.Zero);
    }

    [TestCase(true, TestName = "ADSC written with ADEN")]
    [TestCase(false, TestName = "ADSC written after ADEN")]
    [Description("14.5: \"When initiating a single ended conversion by setting the ADSC bit in ADCSRA, the conversion starts at the following rising edge of the ADC clock cycle. " +
                 "A normal conversion takes 13 ADC clock cycles. The first conversion after the ADC is switched on (ADEN in ADCSRA is set) takes 25\"; 14.12.2 ADSC: " +
                 "\"or if ADSC is written at the same time as the ADC is enabled, will take 25 ADC clock cycles\"; \"ADSC will read as one as long as a conversion is in progress\"; " +
                 "14.5: \"When a conversion is complete, the result is written to the ADC Data Registers, and ADIF is set. In Single Conversion mode, ADSC is cleared simultaneously.\"")]
    public void First_Conversion_25_Then_13(bool together)
    {
        const int n = 128;
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        sim.Adc.ChannelValues[0] = 1.0;
        if (!together) { cpu.WriteData(ADCSRA, ADEN | 0x07); sim.RunCycles(1000); }
        cpu.WriteData(ADCSRA, ADEN | ADSC | 0x07);
        var adscHigh = true;
        var first = Until(sim, () => { if (!Adif(sim)) adscHigh &= (Peek(sim, ADCSRA) & ADSC) != 0; return Adif(sim); });
        var atAdif = (Peek(sim, ADCSRA) & ADSC, Peek(sim, ADCL));
        cpu.WriteData(ADCSRA, ADEN | ADSC | ADIF | 0x07);
        var second = Until(sim, () => Adif(sim));
        Assert.Multiple(() =>
        {
            Assert.That(first, Is.GreaterThan(25 * n).And.LessThanOrEqualTo(26 * n), "first: 25 ADC clocks from the next edge");
            Assert.That(second, Is.GreaterThan(13 * n).And.LessThanOrEqualTo(14 * n), "then 13");
            Assert.That(adscHigh, Is.True, "ADSC one throughout");
            Assert.That(atAdif, Is.EqualTo((0, (byte)205)), "ADSC cleared and the result written with ADIF");
        });
    }

    [Test(Description = "14.5: \"The prescaler starts counting from the moment the ADC is switched on by setting the ADEN bit in ADCSRA. The prescaler keeps running for as long as the ADEN bit is set, " +
                        "and is continuously reset when ADEN is low.\" The end of a conversion keeps its phase to the ADEN write, whenever ADSC comes")]
    public void Prescaler_Counts_From_Aden()
    {
        const int n = 128;
        var phases = new List<long>();
        foreach (var gap in new[] { 5, 37, 100, 300 })
        {
            var sim = new ATtiny13Simulation();
            var cpu = sim.Cpu;
            cpu.WriteData(ADCSRA, ADEN | 0x07);
            var t0 = (long)cpu.Cycles;
            sim.RunCycles(gap);
            cpu.WriteData(ADCSRA, ADEN | ADSC | 0x07);
            Until(sim, () => Adif(sim));
            phases.Add(((long)cpu.Cycles - t0) % n);
            // ADEN low and high again: the phase follows the new write
            cpu.WriteData(ADCSRA, ADIF);
            sim.RunCycles(gap + 11);
            cpu.WriteData(ADCSRA, ADEN | 0x07);
            var t1 = (long)cpu.Cycles;
            cpu.WriteData(ADCSRA, ADEN | ADSC | 0x07);
            Until(sim, () => Adif(sim));
            phases.Add(((long)cpu.Cycles - t1) % n);
        }
        Assert.That(phases.Distinct().Count(), Is.EqualTo(1), string.Join(",", phases));
    }

    [TestCase(false, TestName = "Normal conversion: sample 1.5 of 13")]
    [TestCase(true, TestName = "First conversion: sample 13.5 of 25")]
    [Description("14.5 Table 14-1 ADC Conversion Time: sample-and-hold at 1.5 (normal) and 13.5 (first) ADC clocks from the start of a 13 and 25 clock conversion; " +
                 "both end 11.5 ADC clocks after the sample")]
    public void Sample_And_Hold_Point(bool first)
    {
        const int n = 128;
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        if (!first)
        {
            cpu.WriteData(ADCSRA, ADEN | ADSC | 0x07);
            Until(sim, () => Adif(sim));
        }
        ulong sampled = 0;
        sim.Adc.ReadChannelVolts = _ => { sampled = cpu.Cycles; return 1.0; };
        cpu.WriteData(ADCSRA, ADEN | ADSC | ADIF | 0x07);
        Until(sim, () => Adif(sim));
        Assert.That((long)cpu.Cycles - (long)sampled, Is.EqualTo(23 * n / 2));
    }

    [Test(Description = "14.5: \"When Auto Triggering is used, the prescaler is reset when the trigger event occurs ... the sample-and-hold takes place two ADC clock cycles after the rising edge on the trigger source signal. " +
                        "Three additional CPU clock cycles are used for synchronization logic.\" Table 14-1: Auto Triggered conversions, sample at 2, conversion time 13.5")]
    public void Auto_Triggered_Timing()
    {
        const int n = 128;
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(ADCSRA, ADEN | ADSC | 0x07);       // the first, extended conversion out of the way
        Until(sim, () => Adif(sim));
        cpu.WriteData(MCUCR, 0x01);                       // INT0 any change
        sim.PortB.SetPinValue(1, true);
        sim.RunCycles(4);
        Assert.That(Peek(sim, GIFR) & 0x40, Is.EqualTo(0x40), "INTF0 set");
        cpu.WriteData(ADCSRA, ADEN | ADATE | ADIF | 0x07);
        ulong sampled = 0;
        sim.Adc.ReadChannelVolts = _ => { sampled = cpu.Cycles; return 1.0; };
        sim.RunCycles(37);
        var trigger = (long)cpu.Cycles;
        cpu.WriteData(ADCSRB, 0x02);                      // switching to the set INTF0 is a positive edge
        Until(sim, () => Adif(sim));
        Assert.Multiple(() =>
        {
            Assert.That((long)sampled - trigger, Is.EqualTo(3 + 2 * n), "sample-and-hold");
            Assert.That((long)cpu.Cycles - trigger, Is.EqualTo(3 + 27 * n / 2), "conversion complete");
        });
    }

    [Test(Description = "14.5: \"In Free Running mode, a new conversion will be started immediately after the conversion completes, while ADSC remains high.\" Fig. 14-7; " +
                        "14.4: \"In this mode the ADC will perform successive conversions independently of whether the ADC Interrupt Flag, ADIF is cleared or not.\"")]
    public void Free_Running_Restarts_At_Once()
    {
        const int n = 128;
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        var samples = new List<ulong>();
        sim.Adc.ReadChannelVolts = _ => { samples.Add(cpu.Cycles); return 1.0; };
        cpu.WriteData(ADCSRA, ADEN | ADSC | ADATE | 0x07);
        var adscLow = false;
        for (var i = 0; i < 100 * n; i++) { sim.RunCycles(1); adscLow |= (Peek(sim, ADCSRA) & ADSC) == 0; }
        Assert.Multiple(() =>
        {
            Assert.That(samples.Count, Is.GreaterThanOrEqualTo(6));
            Assert.That(samples.Zip(samples.Skip(1), (a, b) => (long)(b - a)).Skip(1).Distinct(), Is.EqualTo(new[] { 13L * n }));
            Assert.That(adscLow, Is.False, "ADSC remains high");
            Assert.That(Adif(sim), Is.True, "ADIF never cleared");
        });
    }

    [TestCase(0, 2)]
    [TestCase(1, 2)]
    [TestCase(2, 4)]
    [TestCase(3, 8)]
    [TestCase(4, 16)]
    [TestCase(5, 32)]
    [TestCase(6, 64)]
    [TestCase(7, 128)]
    [Description("14.12.2 Table 14-4 ADC Prescaler Selections (and Fig. 14-3, CK/2 to CK/128): a conversion lasts 13 ADC clocks of the selected division factor")]
    public void Adps_Division_Factor(int adps, int factor)
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        var samples = new List<ulong>();
        sim.Adc.ReadChannelVolts = _ => { samples.Add(cpu.Cycles); return 1.0; };
        cpu.WriteData(ADCSRA, (byte)(ADEN | ADSC | ADATE | adps));
        sim.RunCycles(25 * factor + 4 * 13 * factor);
        Assert.That(samples.Zip(samples.Skip(1), (a, b) => (long)(b - a)).Skip(1).Distinct(), Is.EqualTo(new[] { 13L * factor }));
    }

    [Test(Description = "14.12.2 ADEN: \"Turning the ADC off while a conversion is in progress, will terminate this conversion.\"")]
    public void Aden_Off_Terminates()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        sim.Adc.ChannelValues[0] = 1.0;
        cpu.WriteData(ADCSRA, ADEN | ADSC | 0x07);
        sim.RunCycles(10 * 128);
        cpu.WriteData(ADCSRA, 0x07);
        sim.RunCycles(40 * 128);
        Assert.That((Peek(sim, ADCSRA), Peek(sim, ADCL)), Is.EqualTo(((byte)0x07, (byte)0)));
    }

    [Test(Description = "14.12.2 ADSC: \"Writing zero to this bit has no effect.\"")]
    public void Adsc_Zero_Has_No_Effect()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(ADCSRA, ADEN | ADSC | 0x07);
        sim.RunCycles(10 * 128);
        cpu.WriteData(ADCSRA, ADEN | 0x07);
        Assert.That(Peek(sim, ADCSRA) & ADSC, Is.EqualTo(ADSC));
        Until(sim, () => Adif(sim));
    }

    [Test(Description = "14.12.2 ADIF/ADIE: \"The ADC Conversion Complete Interrupt is executed if the ADIE bit and the I-bit in SREG are set. ADIF is cleared by hardware when executing the corresponding interrupt handling vector.\" " +
                        "ADC is vector 10, word 0x0009; with ADIE clear nothing runs")]
    public void Adif_Runs_Vector_9_When_Adie_Is_Set()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
            rjmp main
            .org 0x12
            inc r20
            reti
            .org 0x20
            main:
            sei
            ldi r16, 0xC0
            out 0x06, r16
            wait:
            sbic 0x06, 6
            rjmp wait
            mov r21, r20
            in r22, 0x06
            ldi r16, 0x88
            out 0x06, r16
            nop
            in r23, 0x06
            break
            """);
        sim.RunToBreak();
        Assert.That((sim.Data[21], sim.Data[22], sim.Data[20], sim.Data[23]), Is.EqualTo((0, 0x90, 1, 0x88)));
    }

    [Test(Description = "14.12.2 ADIF: \"ADIF is cleared by writing a logical one to the flag. Beware that if doing a Read-Modify-Write on ADCSRA, a pending interrupt can be disabled. This also applies if the SBI and CBI instructions are used.\"")]
    public void Adif_Cleared_By_One_And_By_Sbi()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
            ldi r16, 0xC0
            out 0x06, r16
            wait:
            sbis 0x06, 4
            rjmp wait
            in r20, 0x06
            sbi 0x06, 3
            in r21, 0x06
            break
            """);
        sim.RunToBreak();
        Assert.That((sim.Data[20], sim.Data[21]), Is.EqualTo((0x90, 0x88)));
    }

    [Test(Description = "14.4: \"If a different data channel is selected while a conversion is in progress, the ADC will finish the current conversion before performing the channel change.\"; " +
                        "14.6: \"The channel and reference selection is continuously updated until a conversion is started\"; 14.6.1 \"The channel selection may be changed one ADC clock cycle after writing one to ADSC\"; " +
                        "14.12.1 MUX1:0 and REFS0: \"the change will not go in effect until this conversion is complete\"")]
    public void Selection_Is_Latched_At_The_Start()
    {
        const int n = 128;
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        sim.Adc.ChannelValues[0] = 0.55;
        sim.Adc.ChannelValues[1] = 2.0;
        int Result() => cpu.ReadData(ADCL) | cpu.ReadData(ADCH) << 8;

        cpu.WriteData(ADCSRA, ADEN | 0x07);                // prescaler from here: first edge at n/2
        sim.RunCycles(10);
        cpu.WriteData(ADCSRA, ADEN | ADSC | 0x07);
        sim.RunCycles(10);
        cpu.WriteData(ADMUX, 0x01);                       // before the start edge: taken
        Until(sim, () => Adif(sim));
        var beforeStart = Result();

        cpu.WriteData(ADCSRA, ADEN | ADSC | ADIF | 0x07);
        sim.RunCycles(2 * n);
        cpu.WriteData(ADMUX, 0x40);                       // ADC0, 1.1 V reference, during the conversion: not taken
        Until(sim, () => Adif(sim));
        var during = Result();

        cpu.WriteData(ADCSRA, ADEN | ADSC | ADIF | 0x07);
        Until(sim, () => Adif(sim));
        var next = Result();
        Assert.That((beforeStart, during, next), Is.EqualTo((410, 410, 512)));
    }

    [Test(Description = "14.6.1: \"In Free Running mode ... wait for the first conversion to complete, and then change the channel selection. Since the next conversion has already started automatically, " +
                        "the next result will reflect the previous channel selection. Subsequent conversions will reflect the new channel selection.\"")]
    public void Free_Running_Channel_Change_Takes_Two_Conversions()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        var channels = new List<int>();
        sim.Adc.ReadChannelVolts = ch => { channels.Add(ch); return 1.0; };
        cpu.WriteData(ADCSRA, ADEN | ADSC | ADATE | 0x02);
        Until(sim, () => Adif(sim));
        cpu.WriteData(ADMUX, 0x01);
        sim.RunCycles(3 * 13 * 4);
        Assert.That(channels.Take(3), Is.EqualTo(new[] { 0, 0, 1 }));
    }

    [Test(Description = "14.6: \"ADMUX can be safely updated in the following ways: When ADATE or ADEN is cleared. During conversion, minimum one ADC clock cycle after the trigger event. " +
                        "After a conversion, before the Interrupt Flag used as trigger source is cleared. When updating ADMUX in one of these conditions, the new settings will affect the next ADC conversion.\"")]
    public void Admux_Safe_Updates_Affect_The_Next_Conversion()
    {
        const int n = 8;
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        var channels = new List<int>();
        sim.Adc.ReadChannelVolts = ch => { channels.Add(ch); return 1.0; };
        cpu.WriteData(ADMUX, 0x01);                           // ADEN cleared
        cpu.WriteData(ADCSRA, ADEN | ADSC | 0x03);
        Until(sim, () => Adif(sim));
        cpu.WriteData(MCUCR, 0x01);                           // INT0 any change is the trigger
        cpu.WriteData(ADCSRB, 0x02);
        cpu.WriteData(ADCSRA, ADEN | ADATE | ADIF | 0x03);
        sim.PortB.SetPinValue(1, true);                       // trigger
        sim.RunCycles(3 + 2 * n);                             // more than one ADC clock after it
        cpu.WriteData(ADMUX, 0x02);
        Until(sim, () => Adif(sim));
        cpu.WriteData(GIFR, 0x40);
        cpu.WriteData(ADCSRA, ADEN | ADATE | ADIF | 0x03);
        sim.PortB.SetPinValue(1, false);                      // trigger again
        Until(sim, () => Adif(sim));
        cpu.WriteData(ADMUX, 0x03);                           // after the conversion, INTF0 still set
        cpu.WriteData(GIFR, 0x40);
        cpu.WriteData(ADCSRA, ADEN | ADATE | ADIF | 0x03);
        sim.PortB.SetPinValue(1, true);
        Until(sim, () => Adif(sim));
        Assert.That(channels, Is.EqualTo(new[] { 1, 1, 2, 3 }));
    }

    // ---------------------------------------------------------------- 14 ADC: auto trigger

    // Raises the flag of the source ADTS selects: 1 ACI, 2 INTF0, 3 OCF0A, 4 TOV0, 5 OCF0B, 6 PCIF
    static void Raise(ATtiny13Simulation sim, int source)
    {
        var cpu = sim.Cpu;
        switch (source)
        {
            case 1: sim.Comparator.Ain1Volts = 1.0; sim.Comparator.Ain0Volts = 2.0; break;
            case 2: cpu.WriteData(MCUCR, 0x01); sim.PortB.SetPinValue(1, true); break;
            case 3: cpu.WriteData(OCR0A, 20); cpu.WriteData(TCCR0B, 0x01); break;
            case 4: cpu.WriteData(TCCR0B, 0x01); break;
            case 5: cpu.WriteData(OCR0B, 20); cpu.WriteData(TCCR0B, 0x01); break;
            case 6: cpu.WriteData(GIMSK, 0x20); cpu.WriteData(PCMSK, 0x01); sim.PortB.SetPinValue(0, true); break;
        }
        sim.RunCycles(300);
    }

    static (ushort Register, byte Mask)[] Flags = [default, (ACSR, ACI), (GIFR, 0x40), (0x58, 0x04), (0x58, 0x02), (0x58, 0x08), (GIFR, 0x20)];

    [TestCase(1, TestName = "ADTS 001 Analog Comparator")]
    [TestCase(2, TestName = "ADTS 010 External Interrupt Request 0")]
    [TestCase(3, TestName = "ADTS 011 Timer/Counter Compare Match A")]
    [TestCase(4, TestName = "ADTS 100 Timer/Counter Overflow")]
    [TestCase(5, TestName = "ADTS 101 Timer/Counter Compare Match B")]
    [TestCase(6, TestName = "ADTS 110 Pin Change Interrupt Request")]
    [Description("14.12.4 Table 14-5 ADC Auto Trigger Source Selections: \"A conversion will be triggered by the rising edge of the selected Interrupt Flag\", " +
                 "whatever the interrupt's enable (14.4: \"A conversion can thus be triggered without causing an interrupt\"); the other sources trigger nothing; " +
                 "14.4: \"The ADSC bit will be read as one during a conversion, independently of how the conversion was started.\"")]
    public void Table_14_5_Trigger_Source(int adts)
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        var conversions = 0;
        var adscSeen = false;
        sim.Adc.ReadChannelVolts = _ => { conversions++; adscSeen = (Peek(sim, ADCSRA) & ADSC) != 0; return 1.0; };
        cpu.WriteData(ADCSRB, (byte)adts);
        cpu.WriteData(ADCSRA, ADEN | ADATE | 0x01);
        // A running timer raises its three flags together: a timer row is checked against the other kinds of source only
        for (var other = 1; other <= 6; other++) if (other != adts && !(adts is >= 3 and <= 5 && other is >= 3 and <= 5)) Raise(sim, other);
        // The timer sources share TCCR0B: for a timer row, stop the timer and clear its flags before the selected one
        cpu.WriteData(TCCR0B, 0);
        cpu.WriteData(0x58, 0x0E);
        var before = conversions;
        Raise(sim, adts);
        var (reg, mask) = Flags[adts];
        Assert.Multiple(() =>
        {
            Assert.That((Peek(sim, reg) & mask) != 0, Is.True, "the source's flag rose");
            Assert.That(before, Is.Zero, "other sources trigger nothing");
            Assert.That(conversions, Is.EqualTo(1), "one conversion, the flag left set");
            Assert.That(adscSeen, Is.True);
        });
    }

    [Test(Description = "14.12.4 Table 14-5: ADTS 111 has an empty row (choice: no source, nothing triggers)")]
    public void Adts_111_Triggers_Nothing()
    {
        var sim = new ATtiny13Simulation();
        var conversions = 0;
        sim.Adc.ReadChannelVolts = _ => { conversions++; return 1.0; };
        sim.Cpu.WriteData(ADCSRB, 0x07);
        sim.Cpu.WriteData(ADCSRA, ADEN | ADATE | 0x01);
        for (var s = 1; s <= 6; s++) Raise(sim, s);
        Assert.That(conversions, Is.Zero);
    }

    [Test(Description = "14.12.4 ADTS: \"If ADATE is cleared, the ADTS[2:0] settings will have no effect.\"")]
    public void Without_Adate_No_Trigger()
    {
        var sim = new ATtiny13Simulation();
        var conversions = 0;
        sim.Adc.ReadChannelVolts = _ => { conversions++; return 1.0; };
        sim.Cpu.WriteData(ADCSRB, 0x02);
        sim.Cpu.WriteData(ADCSRA, ADEN | 0x01);
        Raise(sim, 2);
        Assert.That(conversions, Is.Zero);
    }

    [Test(Description = "14.4: \"If the trigger signal still is set when the conversion completes, a new conversion will not be started. If another positive edge occurs on the trigger signal during conversion, " +
                        "the edge will be ignored ... the Interrupt Flag must be cleared in order to trigger a new conversion at the next interrupt event.\"")]
    public void Trigger_Edges_Need_A_Cleared_Flag()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        var conversions = 0;
        sim.Adc.ReadChannelVolts = _ => { conversions++; return 1.0; };
        cpu.WriteData(MCUCR, 0x01);
        cpu.WriteData(ADCSRB, 0x02);
        cpu.WriteData(ADCSRA, ADEN | ADATE | 0x07);
        sim.PortB.SetPinValue(1, true);                    // edge 1: the first conversion (25 x 128 cycles)
        sim.RunCycles(4 * 128);
        cpu.WriteData(GIFR, 0x40);
        sim.PortB.SetPinValue(1, false);                   // edge 2, during the conversion: ignored
        Until(sim, () => Adif(sim));
        sim.RunCycles(40 * 128);
        var afterFirst = conversions;
        sim.PortB.SetPinValue(1, true);                    // INTF0 still set: no edge
        sim.RunCycles(40 * 128);
        var flagSet = conversions;
        cpu.WriteData(GIFR, 0x40);
        sim.PortB.SetPinValue(1, false);                   // cleared first: an edge
        sim.RunCycles(40 * 128);
        Assert.That((afterFirst, flagSet, conversions), Is.EqualTo((1, 1, 2)));
    }

    [Test(Description = "14.12.4: \"switching from a trigger source that is cleared to a trigger source that is set, will generate a positive edge on the trigger signal. If ADEN in ADCSRA is set, this will start a conversion. " +
                        "Switching to Free Running mode (ADTS[2:0]=0) will not cause a trigger event, even if the ADC Interrupt Flag is set.\"")]
    public void Switching_Trigger_Sources()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        var conversions = 0;
        sim.Adc.ReadChannelVolts = _ => { conversions++; return 1.0; };
        cpu.WriteData(ADCSRA, ADEN | ADSC | 0x01);
        Until(sim, () => Adif(sim));                       // ADIF set
        cpu.WriteData(ADCSRB, 0x01);                       // ACI clear
        cpu.WriteData(ADCSRA, ADEN | ADATE | 0x01);
        cpu.WriteData(ADCSRB, 0x00);                       // to free running with ADIF set
        sim.RunCycles(100);
        var toFreeRunning = conversions;
        cpu.WriteData(ADCSRB, 0x01);
        cpu.WriteData(MCUCR, 0x01);
        sim.PortB.SetPinValue(1, true);                    // INTF0 set, not selected
        sim.RunCycles(100);
        var unselected = conversions;
        cpu.WriteData(ADCSRB, 0x02);                       // to the set INTF0
        sim.RunCycles(100);
        Assert.That((toFreeRunning, unselected, conversions), Is.EqualTo((1, 1, 2)));
    }

    [Test(Description = "14.4: \"If Auto Triggering is enabled, single conversions can be started by writing ADSC in ADCSRA to one.\"")]
    public void Adsc_Starts_A_Conversion_With_Auto_Trigger()
    {
        var sim = new ATtiny13Simulation();
        sim.Cpu.WriteData(ADCSRB, 0x04);                   // Timer0 overflow, timer stopped
        sim.Cpu.WriteData(ADCSRA, ADEN | ADATE | ADSC | 0x01);
        Until(sim, () => Adif(sim), 200);
        sim.RunCycles(100);
        Assert.That(Peek(sim, ADCSRA) & ADSC, Is.Zero, "one conversion only");
    }

    // ---------------------------------------------------------------- 14.7 noise canceler

    [Test(Description = "14.7: \"Enter ADC Noise Reduction mode (or Idle mode). The ADC will start a conversion once the CPU has been halted. If no other interrupts occur before the ADC conversion completes, " +
                        "the ADC interrupt will wake up the CPU and execute the ADC Conversion Complete interrupt routine.\"")]
    [TestCase(0x28, TestName = "ADC Noise Reduction")]
    [TestCase(0x20, TestName = "Idle")]
    public void Noise_Canceler_Starts_On_Sleep(int mcucr)
    {
        var sim = new ATtiny13Simulation();
        sim.Adc.ChannelValues[0] = 1.0;
        sim.WithAsm($"""
            rjmp main
            .org 0x12
            inc r20
            reti
            .org 0x20
            main:
            ldi r16, 0x8B
            out 0x06, r16
            ldi r16, {mcucr}
            out 0x35, r16
            sei
            sleep
            in r21, 0x04
            break
            """);
        sim.RunToBreak();
        Assert.That((sim.Data[20], sim.Data[21]), Is.EqualTo((1, 205)));
    }

    [Test(Description = "14.7: \"If another interrupt wakes up the CPU before the ADC conversion is complete, the interrupt will be executed, and an ADC Conversion Complete interrupt request will be generated " +
                        "when the ADC conversion completes. The CPU will remain in active mode until a new sleep command is executed.\"")]
    public void Other_Interrupt_Wakes_First()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
            rjmp main
            .org 0x04
            inc r21
            reti
            .org 0x12
            inc r20
            reti
            .org 0x20
            main:
            ldi r16, 0x20
            out 0x3B, r16
            ldi r16, 0x01
            out 0x15, r16
            ldi r16, 0x8F
            out 0x06, r16
            ldi r16, 0x28
            out 0x35, r16
            sei
            sleep
            inc r22
            loop:
            rjmp loop
            """);
        sim.RunCycles(200);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        sim.PortB.SetPinValue(0, true);
        sim.RunCycles(100);
        var early = (sim.Data[21], sim.Data[20], sim.Data[22]);
        sim.RunCycles(30 * 128);
        Assert.Multiple(() =>
        {
            Assert.That(early, Is.EqualTo(((byte)1, (byte)0, (byte)1)), "PCINT0 ran, the main code goes on");
            Assert.That(sim.Data[20], Is.EqualTo(1), "then the ADC interrupt");
            Assert.That(sim.Cpu.IsSleeping, Is.False);
        });
    }

    [Test(Description = "14.7: \"Note that the ADC will not be automatically turned off when entering other sleep modes than Idle mode and ADC Noise Reduction mode.\" ADEN stays set in power-down")]
    public void Power_Down_Leaves_Aden()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
            ldi r16, 0x87
            out 0x06, r16
            ldi r16, 0x30
            out 0x35, r16
            sleep
            """);
        sim.RunCycles(500);
        Assert.That((sim.Cpu.IsSleeping, Peek(sim, ADCSRA)), Is.EqualTo((true, (byte)0x87)));
    }
}
