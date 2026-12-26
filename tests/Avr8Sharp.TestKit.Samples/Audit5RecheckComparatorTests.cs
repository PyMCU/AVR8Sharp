using System.Text;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth audit, recheck of the Analog Comparator lines carried over from the fourth pass (ATmega328P 23, ATmega2560 25,
/// ATtiny25/45/85 16, ATtiny24/44/84 15, ATtiny13A 13): the register diagrams read and written by firmware, the AIN1 rows of
/// the ATtiny13A's Table 13-1 with every ADC channel on the other side of AIN0, the ATtiny13A's vector with every other
/// vector word trapped, and the I-bit condition of the comparator interrupt.
/// </summary>
[TestFixture]
public class Audit5RecheckComparatorTests
{
    const int ACO = 0x20, ACI = 0x10;

    public sealed record Chip(string Name, AvrTestSimulation Sim, AnalogComparatorPeripheral Ac,
        AdcPeripheral Adc, GpioPort AinPort, int Ain0Pin, int Ain1Pin, int Acsr, int Adcsrb, int Didr, int Pin,
        int AcsrOnes, int AdcsrbOnes, int DidrOnes, int Vector);

    public static Chip Make(string name)
    {
        switch (name)
        {
            case "m328": { var s = new ArduinoUnoSimulation(); return new(name, s, s.Comparator, s.Adc, s.PortD, 6, 7, 0x50, 0x7B, 0x7F, 0x29, 0xCF, 0x47, 0x03, 0x2E); }
            case "m2560": { var s = new ArduinoMegaSimulation(); return new(name, s, s.Comparator, s.Adc, s.PortE, 2, 3, 0x50, 0x7B, 0x7F, 0x2C, 0xCF, 0x4F, 0x03, 0x38); }
            case "t85": { var s = new ATtiny85Simulation(); return new(name, s, s.Comparator, s.Adc, s.PortB, 0, 1, 0x28, 0x23, 0x34, 0x36, 0xCB, 0xE7, 0x3F, 0x07); }
            case "t84": { var s = ATtinyX4Simulation.ATtiny84(); return new(name, s, s.Comparator, s.Adc, s.PortA, 1, 2, 0x28, 0x23, 0x21, 0x39, 0xCF, 0xFF, 0xFF, 0x0C); }
            case "t13": { var s = new ATtiny13Simulation(); return new(name, s, s.Comparator, s.Adc, s.PortB, 0, 1, 0x28, 0x23, 0x34, 0x36, 0xCB, 0x47, 0x3F, 0x05); }
            default: throw new ArgumentException(name);
        }
    }

    public static readonly string[] Chips = ["m328", "m2560", "t85", "t84", "t13"];

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "ACSR (23.3.2, 25.2.2, 16.2.2, 15.2.1, 13.2.2), ADCSRB (23.3.1, 25.2.1, 16.2.1, 15.2.2, 13.2.1), DIDR1 / DIDR0 " +
                        "(23.3.3, 25.2.3, 16.2.3, 15.2.3, 13.2.3) register diagrams, by firmware: ACSR at I/O 0x30 (megas) / 0x08 " +
                        "(ATtinies), initial value 0 with ACO N/A, ACD ACBG ACIE ACIS1:0 (and ACIC where the chip has it) R/W, ACO R, " +
                        "bit 2 of the ATtiny25/45/85 and ATtiny13A \"will always read as zero\"; ACME R/W, initial 0; the DIDR bits R/W, " +
                        "the R bits zero; \"The corresponding PIN Register bit will always read as zero when this bit is set.\"")]
    public void Registers_By_Firmware(string chip)
    {
        var c = Make(chip);
        var io = c.Acsr - 0x20;
        var pinIo = c.Pin - 0x20;
        c.AinPort.SetPinValue((byte)c.Ain0Pin, true);
        c.AinPort.SetPinValue((byte)c.Ain1Pin, true);
        c.Ac.Ain1Volts = 5.0;                       // above AIN0 (0 V) and the bandgap: ACO 0 throughout
        c.Sim.WithAsm($"""
            nop
            nop
            in r20, 0x{io:X2}
            lds r21, 0x{c.Acsr:X2}
            lds r22, 0x{c.Adcsrb:X2}
            lds r23, 0x{c.Didr:X2}
            in r24, 0x{pinIo:X2}
            ldi r16, 0xFF
            out 0x{io:X2}, r16
            in r25, 0x{io:X2}
            lds r26, 0x{c.Acsr:X2}
            sts 0x{c.Adcsrb:X2}, r16
            lds r27, 0x{c.Adcsrb:X2}
            sts 0x{c.Didr:X2}, r16
            lds r28, 0x{c.Didr:X2}
            nop
            nop
            nop
            in r29, 0x{pinIo:X2}
            lds r30, 0x{c.Pin:X2}
            hold: rjmp hold
            """);
        c.Sim.RunCycles(60);
        var d = c.Sim.Data;
        var ain = (1 << c.Ain0Pin) | (1 << c.Ain1Pin);
        Assert.Multiple(() =>
        {
            Assert.That((d[20], d[21]), Is.EqualTo((0, 0)), "ACSR initial value, IN and LDS (ACO the comparison: 0)");
            Assert.That(d[22], Is.Zero, "ADCSRB initial value");
            Assert.That(d[23], Is.Zero, "DIDR initial value");
            Assert.That(d[24] & ain, Is.EqualTo(ain), "the AIN pins read high with their buffers enabled");
            Assert.That((d[25], d[26]), Is.EqualTo((c.AcsrOnes, c.AcsrOnes)), "ACSR after 0xFF: ACO and ACI not written, the reserved bit zero");
            Assert.That(d[27], Is.EqualTo(c.AdcsrbOnes), "ADCSRB after 0xFF (ACME bit 6; the ATtiny24/44/84 stores bits 5 and 3, a choice of the ADC ledger)");
            Assert.That(d[28], Is.EqualTo(c.DidrOnes), "DIDR after 0xFF");
            Assert.That((d[29] & ain, d[30] & ain), Is.EqualTo((0, 0)), "AIN1D, AIN0D set: the PIN bits read zero, IN and LDS");
        });
    }

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "ACSR bit 5 ACO: R. With ACO one, firmware writing ACSR = 0x00 by OUT leaves ACO one (and ACI, which only a one clears)")]
    public void Aco_Cannot_Be_Cleared_By_Firmware(string chip)
    {
        var c = Make(chip);
        var io = c.Acsr - 0x20;
        c.Ac.Ain1Volts = 1.0;
        c.Ac.Ain0Volts = 2.0;                       // ACO and ACI (toggle) two cycles later
        c.Sim.WithAsm($"""
            nop
            nop
            nop
            nop
            ldi r16, 0x00
            out 0x{io:X2}, r16
            in r20, 0x{io:X2}
            lds r21, 0x{c.Acsr:X2}
            hold: rjmp hold
            """);
        c.Sim.RunCycles(30);
        Assert.That((c.Sim.Data[20], c.Sim.Data[21]), Is.EqualTo((ACO | ACI, ACO | ACI)));
    }

    // Word 0 jumps to main, every vector word up to 2 past the named one jumps to bad (r20 = 0xEE), the named one to isr (r20 = 0xAA)
    static string Program(int vector, bool sei)
    {
        var sb = new StringBuilder("rjmp main\n");
        for (var w = 1; w <= vector + 2; w++) sb.Append(w == vector ? "rjmp isr\n" : "rjmp bad\n");
        sb.Append($"main:\n{(sei ? "sei" : "nop")}\nloop: rjmp loop\nbad: ldi r20, 0xEE\nrjmp bad\nisr: ldi r20, 0xAA\nhold: rjmp hold\n");
        return sb.ToString();
    }

    [TestCase(true)]
    [TestCase(false)]
    [Test(Description = "ATtiny13A 13 and 13.2.2: the comparator interrupt (ANA_COMP, vector 6, word 0x0005) runs when ACIE and the I-bit are " +
                        "set, \"ACI is cleared by hardware when executing the corresponding interrupt handling vector\"; with ACIE zero no " +
                        "vector runs and ACI stays set. Every other vector word up to 0x0007 traps")]
    public void Attiny13_Vector_5_With_Every_Other_Word_Trapped(bool acie)
    {
        var c = Make("t13");
        c.Sim.WithAsm(Program(c.Vector, sei: true));
        if (acie) c.Sim.Cpu.WriteData((ushort)c.Acsr, 0x08);
        c.Ac.Ain1Volts = 1.0;
        c.Sim.RunCycles(50);
        Assert.That(c.Sim.Data[20], Is.Zero, "nothing before the change");
        c.Ac.Ain0Volts = 2.0;
        c.Sim.RunCycles(50);
        Assert.That((c.Sim.Data[20], c.Sim.Cpu.ReadData((ushort)c.Acsr) & ACI), Is.EqualTo(acie ? (0xAA, 0) : (0, ACI)));
    }

    [TestCaseSource(nameof(Chips))]
    [Test(Description = "ACSR bit 4 ACI: \"The Analog Comparator interrupt routine is executed if the ACIE bit is set and the I-bit in SREG is " +
                        "set.\" ACIE set and the I-bit clear: no vector runs and ACI stays set")]
    public void Acie_Without_The_I_Bit_Runs_Nothing(string chip)
    {
        var c = Make(chip);
        c.Sim.WithAsm(Program(c.Vector, sei: false));
        c.Sim.Cpu.WriteData((ushort)c.Acsr, 0x08);
        c.Ac.Ain1Volts = 1.0;
        c.Sim.RunCycles(50);
        c.Ac.Ain0Volts = 2.0;
        c.Sim.RunCycles(100);
        Assert.That((c.Sim.Data[20], c.Sim.Cpu.ReadData((ushort)c.Acsr) & ACI), Is.EqualTo((0, ACI)));
    }

    [TestCase(0, 0, TestName = "T13_1_ACME0_ADEN0_AIN1")]
    [TestCase(0, 1, TestName = "T13_1_ACME0_ADEN1_AIN1")]
    [TestCase(1, 1, TestName = "T13_1_ACME1_ADEN1_AIN1")]
    [Test(Description = "ATtiny13A 13.1 Table 13-1: ACME 0 (ADEN x, MUX xx) and ACME 1, ADEN 1 (MUX xx) give AIN1 on the negative input; " +
                        "\"If ACME is cleared or ADEN is set, AIN1 is applied to the negative input\". Every ADC channel is above AIN0 and " +
                        "AIN1 below it, for each MUX1:0")]
    public void Attiny13_Table_13_1_Ain1_Rows(int acme, int aden)
    {
        for (var mux = 0; mux < 4; mux++)
        {
            var c = Make("t13");
            c.Sim.Cpu.WriteData(0x27, (byte)mux);                       // ADMUX
            c.Sim.Cpu.WriteData((ushort)c.Adcsrb, (byte)(acme << 6));
            c.Sim.Cpu.WriteData(0x26, (byte)(aden << 7));               // ADCSRA
            for (var ch = 0; ch < 4; ch++) c.Adc.ChannelValues[ch] = 3.0;
            c.Ac.Ain1Volts = 1.0;
            c.Ac.Ain0Volts = 2.0;
            c.Sim.RunCycles(4);
            Assert.That(c.Sim.Cpu.ReadData((ushort)c.Acsr) & ACO, Is.EqualTo(ACO), $"MUX1:0 = {mux}: AIN1 at 1 V");
        }
    }

    [Test(Description = "ATtiny13A 7.4.2: \"When entering ADC Noise Reduction mode, the Analog Comparator should be disabled. In the other " +
                        "sleep modes, the Analog Comparator is automatically disabled.\" 7.1.2: ADC Noise Reduction allows \"the ADC, the " +
                        "external interrupts, and the Watchdog to continue operating\" and \"halts clkI/O\"; 13.2.2 ACO: \"The output of the " +
                        "Analog Comparator is synchronized\". Asleep in it, an output change reaches neither ACO nor ACI")]
    public void Attiny13_Aco_Stands_Still_In_Adc_Noise_Reduction()
    {
        var c = Make("t13");
        c.Sim.WithAsm("""
            ldi r16, 0x28
            out 0x35, r16
            sleep
            loop: rjmp loop
            """);
        c.Ac.Ain1Volts = 1.0;
        c.Sim.RunCycles(50);
        Assert.That(c.Sim.Cpu.IsSleeping, Is.True, "asleep in ADC Noise Reduction");
        c.Ac.Ain0Volts = 2.0;
        c.Sim.RunCycles(10);
        Assert.That(c.Sim.Cpu.ReadData((ushort)c.Acsr) & (ACO | ACI), Is.Zero);
    }
}
