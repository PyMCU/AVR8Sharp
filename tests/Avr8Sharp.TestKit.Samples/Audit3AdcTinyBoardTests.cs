using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Third datasheet audit: the ADC of the ATtiny25/45/85 (chapter 17) and ATtiny24/44/84 (chapter 16) on the presets,
/// with what it is wired to: DIDR0, the auto trigger sources and the noise canceler.
/// </summary>
[TestFixture]
public class Audit3AdcTinyBoardTests
{
    const ushort ADMUX = 0x27, ADCSRA = 0x26, ADCSRB = 0x23, ADCL = 0x24, ADCH = 0x25;
    const int ADEN = 0x80, ADSC = 0x40, ADATE = 0x20, ADIF = 0x10;

    private static AvrTestSimulation New(string chip) => chip == "t85" ? new ATtiny85Simulation() : ATtinyX4Simulation.ATtiny84();
    private static AdcPeripheral Adc(AvrTestSimulation sim) => sim is ATtiny85Simulation t ? t.Adc : ((ATtinyX4Simulation)sim).Adc;
    private static GpioPort AdcPort(AvrTestSimulation sim) => sim is ATtiny85Simulation t ? t.PortB : ((ATtinyX4Simulation)sim).PortA;
    private static void W(AvrTestSimulation sim, ushort address, int value) => sim.Cpu.WriteData(address, (byte)value);
    private static byte R(AvrTestSimulation sim, ushort address) => sim.Cpu.ReadData(address);

    [TestCase("t85", 0x34, 6, (ushort)0x36, Description = "ATtiny85 17.13.5 DIDR0: ADC0D bit 5 (PB5), ADC2D bit 4 (PB4), ADC3D bit 3 (PB3), ADC1D bit 2 (PB2), AIN1D bit 1 (PB1), AIN0D bit 0 (PB0)")]
    [TestCase("t84", 0x21, 8, (ushort)0x39, Description = "ATtiny84 16.13.5 DIDR0: ADC7D:ADC0D, bit n for PAn")]
    [Description("DIDR0: \"When this bit is written logic one, the digital input buffer on the corresponding ADC pin is disabled. The corresponding PIN register bit will always read as zero when this bit is set\"")]
    public void Didr0_Bits_Silence_Their_Pins(string chip, int didr0, int pins, ushort pin)
    {
        var sim = New(chip);
        var port = AdcPort(sim);
        var all = (1 << pins) - 1;
        // PB5 is RESET with the default fuses: RSTDISBL programmed makes it a port pin
        if (sim is ATtiny85Simulation tiny) tiny.SelfProgramming.HighFuse = 0x5f;
        for (var i = 0; i < pins; i++) port.SetPinValue((byte)i, true);
        sim.RunCycles(4);
        Assert.That(R(sim, (ushort)didr0), Is.Zero, "initial value 0");
        var before = R(sim, pin) & all;
        Assert.That(before, Is.EqualTo(all), "every pin reads high before");
        for (var b = 0; b < pins; b++)
        {
            W(sim, (ushort)didr0, 1 << b);
            sim.RunCycles(4);
            Assert.That(R(sim, pin) & all, Is.EqualTo(before & ~(1 << b)), $"bit {b}");
        }
        W(sim, (ushort)didr0, 0);
        sim.RunCycles(4);
        Assert.That(R(sim, pin) & all, Is.EqualTo(before));
    }

    // (chip, ADTS, flag register, flag mask): the trigger tables 17-6 and 16-7 with the flags of the chips' own register summaries
    [TestCase("t85", 1, 0x28, 0x10, Description = "ATtiny85 Table 17-6 001: Analog Comparator (ACI)")]
    [TestCase("t85", 2, 0x5a, 0x40, Description = "ATtiny85 Table 17-6 010: External Interrupt Request 0 (INTF0)")]
    [TestCase("t85", 3, 0x58, 0x10, Description = "ATtiny85 Table 17-6 011: Timer/Counter0 Compare Match A (OCF0A)")]
    [TestCase("t85", 4, 0x58, 0x02, Description = "ATtiny85 Table 17-6 100: Timer/Counter0 Overflow (TOV0)")]
    [TestCase("t85", 5, 0x58, 0x08, Description = "ATtiny85 Table 17-6 101: Timer/Counter0 Compare Match B (OCF0B)")]
    [TestCase("t85", 6, 0x5a, 0x20, Description = "ATtiny85 Table 17-6 110: Pin Change Interrupt Request (PCIF)")]
    [TestCase("t84", 1, 0x28, 0x10, Description = "ATtiny84 Table 16-7 001: Analog Comparator (ACI)")]
    [TestCase("t84", 2, 0x5a, 0x40, Description = "ATtiny84 Table 16-7 010: External Interrupt Request 0 (INTF0)")]
    [TestCase("t84", 3, 0x58, 0x02, Description = "ATtiny84 Table 16-7 011: Timer/Counter0 Compare Match A (OCF0A)")]
    [TestCase("t84", 4, 0x58, 0x01, Description = "ATtiny84 Table 16-7 100: Timer/Counter0 Overflow (TOV0)")]
    [TestCase("t84", 5, 0x2b, 0x04, Description = "ATtiny84 Table 16-7 101: Timer/Counter1 Compare Match B (OCF1B)")]
    [TestCase("t84", 6, 0x2b, 0x01, Description = "ATtiny84 Table 16-7 110: Timer/Counter1 Overflow (TOV1)")]
    [TestCase("t84", 7, 0x2b, 0x20, Description = "ATtiny84 Table 16-7 111: Timer/Counter1 Capture Event (ICF1)")]
    [Description("ADTS: \"A conversion will be triggered by the rising edge of the selected Interrupt Flag\", with the interrupt disabled; \"If ADATE is cleared, the ADTS settings will have no effect\"")]
    public void Each_Trigger_Source_Starts_A_Conversion(string chip, int adts, int flagRegister, int flagMask)
    {
        foreach (var adate in new[] { false, true })
        {
            var sim = New(chip);
            W(sim, ADCSRB, adts);
            W(sim, ADCSRA, ADEN | (adate ? ADATE : 0) | 7);
            sim.RunCycles(10);
            Assert.That(R(sim, ADCSRA) & ADSC, Is.Zero);
            Cause(sim, chip, adts);
            var i = 0;
            while ((sim.Cpu.Mmio.Data[flagRegister] & flagMask) == 0)
            {
                Assert.That(++i, Is.LessThan(100_000), "the flag never came");
                sim.RunCycles(1);
            }
            Assert.That(R(sim, ADCSRA) & ADSC, Is.EqualTo(adate ? ADSC : 0), adate ? "started with the flag" : "ADATE clear: no effect");
        }
    }

    private static void Cause(AvrTestSimulation sim, string chip, int adts)
    {
        var t85 = chip == "t85";
        switch (adts)
        {
            case 1:
                var comparator = sim is ATtiny85Simulation a ? a.Comparator : ((ATtinyX4Simulation)sim).Comparator;
                comparator.Ain1Volts = 0;
                comparator.Ain0Volts = 1;
                break;
            case 2:
                W(sim, 0x55, 0x03);   // MCUCR: INT0 on the rising edge
                (t85 ? ((ATtiny85Simulation)sim).PortB : ((ATtinyX4Simulation)sim).PortB).SetPinValue(2, true);
                break;
            case 3 or 4 or 5 when t85 || adts != 5:
                W(sim, (ushort)(t85 ? 0x49 : 0x56), 20);   // OCR0A
                W(sim, (ushort)(t85 ? 0x48 : 0x5c), 40);   // OCR0B
                W(sim, 0x53, 0x01);               // TCCR0B: clk/1
                break;
            case 6 when t85:
                W(sim, 0x35, 0x08);   // PCMSK: PCINT3
                ((ATtiny85Simulation)sim).PortB.SetPinValue(3, true);
                break;
            case 5 or 6 or 7:
                W(sim, 0x49, 0); W(sim, 0x48, 40);       // OCR1B
                W(sim, 0x4d, 0xff); W(sim, 0x4c, 0x80);  // TCNT1 near TOP
                W(sim, 0x4e, 0x41);                      // TCCR1B: ICES1, clk/1
                ((ATtinyX4Simulation)sim).PortA.SetPinValue(7, true);   // ICP1
                break;
        }
    }

    [TestCase("t85", 0x02)]
    [TestCase("t84", 0x01)]
    [Description("17.4 / 16.4: \"If the trigger signal still is set when the conversion completes, a new conversion will not be started ... the Interrupt Flag must be cleared " +
                 "in order to trigger a new conversion at the next interrupt event\" (Timer/Counter0 Overflow)")]
    public void A_Flag_Left_Set_Triggers_Nothing_More(string chip, int tov0)
    {
        var sim = New(chip);
        W(sim, ADCSRB, 4);
        W(sim, ADCSRA, ADEN | ADATE | 7);
        W(sim, 0x53, 0x01);   // TCCR0B: clk/1, an overflow every 256 cycles
        while ((sim.Cpu.Mmio.Data[0x58] & tov0) == 0) sim.RunCycles(1);
        Assert.That(R(sim, ADCSRA) & ADSC, Is.EqualTo(ADSC));
        sim.RunCycles(26 * 128 + 10);
        W(sim, ADCSRA, ADEN | ADATE | ADIF | 7);
        sim.RunCycles(4 * 256);
        Assert.That(R(sim, ADCSRA) & (ADSC | ADIF), Is.Zero, "TOV0 stayed set: no rising edge");
        W(sim, 0x58, tov0);   // TOV0 cleared by writing a one
        sim.RunCycles(257);
        Assert.That(R(sim, ADCSRA) & ADSC, Is.EqualTo(ADSC), "the next overflow triggers");
    }

    [TestCase("t85", 0x02)]
    [TestCase("t84", 0x01)]
    [Description("17.13.4 / 16.13.4 ADTS: \"switching from a trigger source that is cleared to a trigger source that is set, will generate a positive edge on the trigger " +
                 "signal. If ADEN in ADCSRA is set, this will start a conversion\"")]
    public void Switching_To_A_Set_Source_Starts_A_Conversion(string chip, int tov0)
    {
        var sim = New(chip);
        W(sim, ADCSRB, 1);   // the analog comparator, whose ACI is clear
        W(sim, ADCSRA, ADEN | ADATE | 7);
        W(sim, 0x53, 0x01);
        while ((sim.Cpu.Mmio.Data[0x58] & tov0) == 0) sim.RunCycles(1);
        W(sim, 0x53, 0x00);
        Assert.That(R(sim, ADCSRA) & ADSC, Is.Zero);
        W(sim, ADCSRB, 4);   // to Timer/Counter0 Overflow, which is set
        Assert.That(R(sim, ADCSRA) & ADSC, Is.EqualTo(ADSC));
    }

    private static string Program(string chip, int mcucr, bool pinChange) => $@"
            rjmp main
        .org 0x04               ; PCINT0, vector 2 on both chips
            rjmp pcisr
        .org {(chip == "t85" ? "0x10" : "0x1A")}   ; ADC, vector 8 (ATtiny85) or 13 (ATtiny84)
            rjmp adcisr
        pcisr:
            inc  r21
            mov  r23, r22       ; had the ADC interrupt run already?
            reti
        adcisr:
            inc  r22
            in   r24, 0x04      ; ADCL, then ADCH
            in   r25, 0x05
            reti
        main:
            ldi  r16, 0x01
            out  0x07, r16      ; ADMUX: Vcc, ADC1
            ldi  r16, {(pinChange ? 0x08 : 0)}
            out  {(chip == "t85" ? "0x15" : "0x12")}, r16   ; PCMSK / PCMSK0: PCINT3
            ldi  r16, {(chip == "t85" ? 0x20 : 0x10)}
            out  0x3B, r16      ; GIMSK: PCIE / PCIE0
            ldi  r16, 0x8f
            out  0x06, r16      ; ADCSRA: ADEN, ADIE, clk/128
            ldi  r16, {mcucr}
            out  0x35, r16      ; MCUCR: SE and the sleep mode
            sei
            sleep
            inc  r20
        loop:
            rjmp loop
        ";

    [TestCase("t85", 0x28, Description = "ATtiny85 17.7, ADC Noise Reduction mode")]
    [TestCase("t84", 0x28, Description = "ATtiny84 16.7, ADC Noise Reduction mode")]
    [TestCase("t85", 0x20, Description = "ATtiny85 17.7, \"(or Idle mode)\"")]
    [TestCase("t84", 0x20, Description = "ATtiny84 16.7, \"(or Idle mode)\"")]
    [Description("ADC Noise Canceler: \"Enter ADC Noise Reduction mode (or Idle mode). The ADC will start a conversion once the CPU has been halted. If no other interrupts " +
                 "occur before the ADC conversion completes, the ADC interrupt will wake up the CPU and execute the ADC Conversion Complete interrupt routine\"")]
    public void Noise_Canceler_Converts_And_Wakes(string chip, int mcucr)
    {
        var sim = New(chip);
        Adc(sim).ChannelValues[1] = 2.5;
        sim.WithAsm(Program(chip, mcucr, false));
        sim.RunCycles(100);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        Assert.That(R(sim, ADCSRA) & ADSC, Is.EqualTo(ADSC), "converting while the CPU sleeps");
        sim.RunCycles(26 * 128 + 200);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[22], Is.EqualTo(1), "the ADC interrupt ran");
            Assert.That(sim.Data[24] | sim.Data[25] << 8, Is.EqualTo(512));
            Assert.That(sim.Data[20], Is.EqualTo(1), "and woke the CPU");
            Assert.That(sim.Cpu.IsSleeping, Is.False);
        });
    }

    [TestCase("t85")]
    [TestCase("t84")]
    [Description("ADC Noise Canceler: \"If another interrupt wakes up the CPU before the ADC conversion is complete, that interrupt will be executed, and an ADC Conversion " +
                 "Complete interrupt request will be generated when the ADC conversion completes. The CPU will remain in active mode until a new sleep command is executed\"")]
    public void Another_Interrupt_Wakes_First(string chip)
    {
        var sim = New(chip);
        Adc(sim).ChannelValues[1] = 2.5;
        sim.WithAsm(Program(chip, 0x28, true));
        sim.RunCycles(100);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        AdcPort(sim).SetPinValue(3, true);
        sim.RunCycles(100);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[21], Is.EqualTo(1), "the pin change interrupt ran");
            Assert.That(sim.Data[23], Is.Zero, "before the conversion completed");
            Assert.That(sim.Data[20], Is.EqualTo(1), "the CPU is awake");
        });
        sim.RunCycles(26 * 128 + 200);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[22], Is.EqualTo(1), "the ADC interrupt came when the conversion completed");
            Assert.That(sim.Data[24] | sim.Data[25] << 8, Is.EqualTo(512));
            Assert.That(sim.Cpu.IsSleeping, Is.False, "active until a new SLEEP");
        });
    }

    [TestCase("t85")]
    [TestCase("t84")]
    [Description("17.7 / 16.7: \"the ADC will not be automatically turned off when entering other sleep modes than Idle mode and ADC Noise Reduction mode\": " +
                 "power-down starts no conversion and leaves ADEN set")]
    public void Power_Down_Leaves_Aden_And_Starts_Nothing(string chip)
    {
        var sim = New(chip);
        sim.WithAsm(Program(chip, 0x30, true));
        sim.RunCycles(100);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        Assert.That(R(sim, ADCSRA) & ADSC, Is.Zero, "no conversion in power-down");
        AdcPort(sim).SetPinValue(3, true);
        sim.RunCycles(26 * 128 + 400);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[21], Is.EqualTo(1), "woken by the pin change");
            Assert.That(R(sim, ADCSRA) & (ADEN | ADSC | ADIF), Is.EqualTo(ADEN), "ADEN still set, nothing converted");
        });
    }
}
