using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth audit of the Analog Comparator chapters (ATmega328P 23, ATmega2560 25, ATtiny25/45/85 16, ATtiny24/44/84 15,
/// ATtiny13A 13), the statements that give clock cycles, with firmware: the register write by OUT where OUT reaches the
/// register, by STS (its access in its second cycle) and on the ATtinies by SBI (its write in its second cycle), landing
/// at the end of the write's cycle; ACSR and TIFR1 read by IN and by LDS (its read in its second cycle) in the cycle
/// before, the cycle of and the cycle after.
/// </summary>
[TestFixture]
public class Audit5ComparatorWriteTimingTests
{
    public const int W = 6;   // the cycle of the write's access; ldi r16 runs in cycle 0

    public sealed record Chip(string Name, AvrTestSimulation Sim, AnalogComparatorPeripheral Ac, AdcPeripheral Adc, int Acsr, int Adcsrb,
        int Prr, bool OutReachesAdcsrb, bool Tiny);

    public static Chip Make(string name)
    {
        switch (name)
        {
            case "m328": { var s = new ArduinoUnoSimulation(); return new Chip(name, s, s.Comparator, s.Adc, 0x50, 0x7B, 0x64, false, false); }
            case "m2560": { var s = new ArduinoMegaSimulation(); return new Chip(name, s, s.Comparator, s.Adc, 0x50, 0x7B, 0x64, false, false); }
            case "t85": { var s = new ATtiny85Simulation(); return new Chip(name, s, s.Comparator, s.Adc, 0x28, 0x23, 0x40, true, true); }
            case "t84": { var s = ATtinyX4Simulation.ATtiny84(); return new Chip(name, s, s.Comparator, s.Adc, 0x28, 0x23, 0x20, true, true); }
            case "t13": { var s = new ATtiny13Simulation(); return new Chip(name, s, s.Comparator, s.Adc, 0x28, 0x23, 0x45, true, true); }
            default: throw new ArgumentException(name);
        }
    }

    public static readonly string[] Chips = ["m328", "m2560", "t85", "t84", "t13"];

    static string Nops(int n)
    {
        Assert.That(n, Is.GreaterThanOrEqualTo(0), "program layout");
        return string.Concat(Enumerable.Repeat("nop\n", n));
    }

    // The instruction that writes r16 to the data address, its access in cycle W; "sbi" sets bit `bit`
    static (string Text, int Cycles) Writer(string kind, int address, int bit = 0) => kind switch
    {
        "OUT" => ($"out 0x{address - 0x20:X2}, r16\n", 1),
        "STS" => ($"sts 0x{address:X2}, r16\n", 2),
        "SBI" => ($"sbi 0x{address - 0x20:X2}, {bit}\n", 2),
        _ => throw new ArgumentException(kind),
    };

    static (string Text, int Cycles) Reader(string kind, int address) => kind switch
    {
        "IN" => ($"in r20, 0x{address - 0x20:X2}\n", 1),
        "LDS" => ($"lds r20, 0x{address:X2}\n", 2),
        _ => throw new ArgumentException(kind),
    };

    /// <summary>ldi r16, value in cycle 0; the write's access in cycle W; the read's access in cycle `read`; returns r20.</summary>
    public static int Run(Chip c, string writer, int address, int value, string reader, int readAddress, int read, int bit = 0)
    {
        var (w, wc) = Writer(writer, address, bit);
        var (r, rc) = Reader(reader, readAddress);
        c.Sim.WithAsm($"ldi r16, 0x{value:X2}\n" + Nops(W - 1 - (wc - 1)) + w + Nops(read - (W + 1) - (rc - 1)) + r + "hold: rjmp hold\n");
        c.Sim.RunCycles(read + 6);
        return c.Sim.Data[20];
    }

    // OUT reaches ACSR on every chip, and ADCSRB and PRR on the ATtinies only; SBI and CBI reach ACSR and ADCSRB of the ATtinies
    // and PRR of the ATtiny24/44/84 (I/O 0x00), not PRR of the ATtiny25/45/85 (0x20) and ATtiny13A (0x25)
    static IEnumerable<string> Writers(string chip, string what) =>
        !chip.StartsWith('t') ? what == "Acbg" ? ["OUT", "STS"] : ["STS"]
        : what == "Prr" && chip != "t84" ? ["OUT", "STS"] : ["OUT", "STS", "SBI"];

    // Read in landing + 1, landing + 2 and landing + 3, the landing being W + 1: "The synchronization introduces a delay of 1 - 2
    // clock cycles" (ACO), two in this model, so the new ACO and ACI from W + 3
    static IEnumerable<TestCaseData> Cases(string what)
    {
        foreach (var chip in Chips)
        foreach (var writer in Writers(chip, what))
        foreach (var reader in new[] { "IN", "LDS" })
        foreach (var read in new[] { W + 2, W + 3, W + 4 })
            yield return new TestCaseData(chip, writer, reader, read, read >= W + 3)
                .SetName($"{what}_{chip}_{writer}_then_{reader}_in_landing_plus_{read - W - 1}");
    }

    static IEnumerable<TestCaseData> AcsrCases() => Cases("Acbg");

    [TestCaseSource(nameof(AcsrCases))]
    [Test(Description = "ACSR bit 5 ACO (23.3.2, 25.2.2, 16.2.2, 15.2.1, 13.2.2): \"The output of the Analog Comparator is synchronized and " +
                        "then directly connected to ACO. The synchronization introduces a delay of 1 - 2 clock cycles.\" ACBG written (bit 6: " +
                        "\"a fixed bandgap reference voltage replaces the positive input\") moves the input at the landing of the write; ACO " +
                        "and ACI (toggle) follow two cycles later")]
    public void Acbg_Write_Reaches_Aco_And_Aci_Two_Cycles_After_The_Landing(string chip, string writer, string reader, int read, bool moved)
    {
        var c = Make(chip);
        c.Ac.Ain1Volts = 0.5;
        c.Ac.Ain0Volts = 0.2;
        var acsr = Run(c, writer, c.Acsr, 0x40, reader, c.Acsr, read, bit: 6);
        Assert.That(acsr & 0x30, Is.EqualTo(moved ? 0x30 : 0x00));
    }

    static IEnumerable<TestCaseData> AcmeCases() => Cases("Acme");

    [TestCaseSource(nameof(AcmeCases))]
    [Test(Description = "ADCSRB bit 6 ACME (23.3.1, 25.2.1, 16.2.1, 15.2.2, 13.2.1): \"When this bit is written logic one and the ADC is " +
                        "switched off (ADEN in ADCSRA is zero), the ADC multiplexer selects the negative input\"; ACO and ACI (ACO: \"a delay " +
                        "of 1 - 2 clock cycles\") follow two cycles after the landing of the write")]
    public void Acme_Write_Reaches_Aco_Two_Cycles_After_The_Landing(string chip, string writer, string reader, int read, bool moved)
    {
        var c = Make(chip);
        c.Sim.Cpu.WriteData((ushort)c.Acsr, 0x02);  // ACIS 10: falling edge, so that the setup's rising ACO sets no ACI
        c.Ac.Ain0Volts = 2.5;                       // above AIN1: ACO 1 from cycle 2
        c.Ac.Ain1Volts = 1.0;
        c.Adc.ChannelValues[0] = 4.0;               // ADMUX = 0: ADC0
        var acsr = Run(c, writer, c.Adcsrb, 0x40, reader, c.Acsr, read, bit: 6);
        Assert.That(acsr & 0x30, Is.EqualTo(moved ? 0x10 : 0x20), "ADC0 at 4 V is above AIN0");
    }

    static IEnumerable<TestCaseData> PrrCases() => Cases("Prr");

    [TestCaseSource(nameof(PrrCases))]
    [Test(Description = "PRADC, written to PRR / PRR0: on the megas \"The analog comparator cannot use the ADC input MUX when the ADC is " +
                        "shut down\" (with ACME set the input moves to AIN1); on the ATtinies \"The analog comparator cannot be used when the " +
                        "ADC is shut down\" and clearing PRADC lets it compare again. Either way ACO and ACI follow the landing of the PRR write " +
                        "by the synchroniser's two cycles")]
    public void Prr_Write_Reaches_Aco_Two_Cycles_After_The_Landing(string chip, string writer, string reader, int read, bool moved)
    {
        var c = Make(chip);
        int value;
        if (c.Tiny)
        {
            // PRADC set, AIN0 moved above AIN1 meanwhile: the comparator stood still; the write clears PRADC
            c.Ac.Ain1Volts = 2.5;
            c.Ac.Ain0Volts = 1.0;
            c.Sim.Cpu.WriteData((ushort)c.Prr, 0x01);
            c.Ac.Ain0Volts = 3.0;
            value = 0x00;
            if (writer == "SBI") writer = "CBI";
        }
        else
        {
            // ACME, ADC1 at 1 V below AIN0 at 2 V, AIN1 at 2.5 V above it: the write sets PRADC
            c.Sim.Cpu.WriteData((ushort)c.Acsr, 0x02);  // ACIS 10: the setup's rising ACO (cycle 2) sets no ACI
            c.Sim.Cpu.WriteData(0x7C, 0x01);
            c.Sim.Cpu.WriteData(0x7B, 0x40);
            c.Adc.ChannelValues[1] = 1.0;
            c.Ac.Ain1Volts = 2.5;
            c.Ac.Ain0Volts = 2.0;
            value = 0x01;
        }
        var before = c.Sim.Data[c.Acsr];
        int acsr;
        if (writer == "CBI")
        {
            // CBI reads in its first cycle and writes in its second, as SBI
            c.Sim.WithAsm(Nops(W - 1) + $"cbi 0x{c.Prr - 0x20:X2}, 0\n" + Nops(read - (W + 1) - (reader == "LDS" ? 1 : 0)) +
                          (reader == "LDS" ? $"lds r20, 0x{c.Acsr:X2}\n" : $"in r20, 0x{c.Acsr - 0x20:X2}\n") + "hold: rjmp hold\n");
            c.Sim.RunCycles(read + 6);
            acsr = c.Sim.Data[20];
        }
        else acsr = Run(c, writer, c.Prr, value, reader, c.Acsr, read);
        if (c.Tiny)
        {
            Assert.That(before & 0x30, Is.Zero, "stood still with PRADC set");
            Assert.That(acsr & 0x30, Is.EqualTo(moved ? 0x30 : 0x00));
        }
        else Assert.That(acsr & 0x30, Is.EqualTo(moved ? 0x10 : 0x20), "AIN0 above ADC1 before, below AIN1 after");
    }

    // ACI cleared by writing a one, "at once", against the synchroniser's event that sets it on the same instant

    static IEnumerable<TestCaseData> ClearCases()
    {
        foreach (var chip in Chips)
        foreach (var second in new[] { W + 1, W + 2, W + 3 })
            yield return new TestCaseData(chip, second, second >= W + 3 ? 0 : 0x10)
                .SetName($"Aci_Clear_{chip}_written_in_landing_plus_{second - W - 1}");
    }

    [TestCaseSource(nameof(ClearCases))]
    [Test(Description = "ACSR bit 4 ACI: \"This bit is set by hardware when a comparator output event triggers the interrupt mode defined " +
                        "by ACIS1 and ACIS0 ... ACI is cleared by writing a logic one to the flag.\" The event of an OUT ACSR in cycle W is " +
                        "on W + 3; a one written by OUT in W + 2 lands on that same instant, before the event (the flag ends set), one " +
                        "written in W + 3 comes after it and clears the flag")]
    public void Aci_Written_One_On_The_Instant_Of_Its_Event(string chip, int second, int aci)
    {
        var c = Make(chip);
        c.Ac.Ain1Volts = 0.5;
        c.Ac.Ain0Volts = 0.2;
        var acsrIo = c.Acsr - 0x20;
        c.Sim.WithAsm("ldi r16, 0x40\nldi r17, 0x50\n" + Nops(W - 2) + $"out 0x{acsrIo:X2}, r16\n" + Nops(second - W - 1) +
                      $"out 0x{acsrIo:X2}, r17\n" + Nops(6) + $"in r20, 0x{acsrIo:X2}\nhold: rjmp hold\n");
        c.Sim.RunCycles(second + 12);
        Assert.That(c.Sim.Data[20] & 0x30, Is.EqualTo(0x20 | aci));
    }

    // ACIC and the noise canceler, with firmware

    public static readonly string[] CaptureChips = ["m328", "m2560", "t84"];

    static IEnumerable<TestCaseData> CaptureCases()
    {
        foreach (var chip in CaptureChips)
        foreach (var icnc in new[] { false, true })
        foreach (var reader in new[] { "IN", "LDS" })
        {
            var at = W + 5 + (icnc ? 4 : 0);
            foreach (var read in new[] { at - 1, at, at + 1 })
                yield return new TestCaseData(chip, icnc, reader, read, read >= at)
                    .SetName($"Capture_{chip}_{(icnc ? "ICNC1" : "plain")}_{reader}_in_landing_plus_{read - W - 1}");
        }
    }

    [TestCaseSource(nameof(CaptureCases))]
    [Test(Description = "ACSR bit 2 ACIC: \"The comparator output is in this case directly connected to the input capture front-end logic, " +
                        "making the comparator utilize the noise canceler and edge select features\"; Input Capture Trigger Source: \"when " +
                        "the noise canceler is enabled, additional logic is inserted before the edge detector, which increases the delay by " +
                        "four system clock cycles\". ACBG written by OUT in W: ACO at W + 3, ICF1 two cycles later (the emulator's reading " +
                        "of \"sampled using the same technique as for the T1 pin\"), four more with ICNC1")]
    public void Acic_Capture_Cycle_And_The_Noise_Canceler(string chip, bool icnc, string reader, int read, bool captured)
    {
        var c = Make(chip);
        var (tccr1b, tifr1) = chip == "t84" ? (0x4E, 0x2B) : (0x81, 0x36);
        c.Sim.Cpu.WriteData((ushort)tccr1b, (byte)((icnc ? 0x80 : 0) | 0x40 | 0x01));
        c.Sim.Cpu.WriteData((ushort)c.Acsr, 0x04);
        c.Ac.Ain1Volts = 0.5;
        c.Ac.Ain0Volts = 0.2;
        c.Sim.Cpu.WriteData((ushort)tifr1, 0x20);
        Assert.That(c.Sim.Data[tifr1] & 0x20, Is.Zero, "ICF1 clear");
        var tifr = Run(c, "OUT", c.Acsr, 0x44, reader, tifr1, read);
        Assert.That(tifr & 0x20, Is.EqualTo(captured ? 0x20 : 0));
    }

    [TestCaseSource(nameof(CaptureChips))]
    [Test(Description = "Input Capture Trigger Source / Noise Canceler: \"When enabled the noise canceler introduces additional four system " +
                        "clock cycles of delay from a change applied to the input, to the update of the ICR1 Register\": ICR1 is four counts " +
                        "later with ICNC1 than without, the comparator's edge made by the same OUT")]
    public void Acic_Icr1_Is_Four_Counts_Later_With_Icnc1(string chip)
    {
        int Icr1(bool icnc)
        {
            var c = Make(chip);
            var (tccr1b, icr1) = chip == "t84" ? (0x4E, 0x44) : (0x81, 0x86);
            c.Sim.Cpu.WriteData((ushort)tccr1b, (byte)((icnc ? 0x80 : 0) | 0x40 | 0x01));
            c.Sim.Cpu.WriteData((ushort)c.Acsr, 0x04);
            c.Ac.Ain1Volts = 0.5;
            c.Ac.Ain0Volts = 0.2;
            Run(c, "OUT", c.Acsr, 0x44, "IN", c.Acsr, W + 20);
            return c.Sim.Data[icr1] | (c.Sim.Data[icr1 + 1] << 8);
        }

        var plain = Icr1(false);
        Assert.That(plain, Is.Not.Zero, "a capture was made");
        Assert.That(Icr1(true) - plain, Is.EqualTo(4));
    }

    // The readings where the text leaves room, on the ATtiny13A as well (Audit4ComparatorTests has the other four)

    [Test(Description = "ATtiny13A 13.2.2 ACD: the text does not say what ACO reads while the comparator is switched off; the emulator " +
                        "keeps the value and sets no ACI, and clearing ACD compares again: a differing result is an output change two " +
                        "cycles later, with ACI in toggle mode")]
    public void Attiny13_Aco_Is_Kept_While_Acd_Is_Set()
    {
        var c = Make("t13");
        var cpu = c.Sim.Cpu;
        c.Ac.Ain1Volts = 1.0;
        c.Ac.Ain0Volts = 2.0;
        c.Sim.RunCycles(4);
        cpu.WriteData(0x28, 0x10);
        cpu.WriteData(0x28, 0x80);
        c.Sim.RunCycles(4);
        Assert.That(c.Sim.Data[0x28] & 0x30, Is.EqualTo(0x20), "setting ACD changes nothing");
        c.Ac.Ain0Volts = 0.5;
        c.Sim.RunCycles(10);
        Assert.That(c.Sim.Data[0x28] & 0x30, Is.EqualTo(0x20), "ACO keeps its value while switched off");
        cpu.WriteData(0x28, 0x00);
        c.Sim.RunCycles(1);
        Assert.That(c.Sim.Data[0x28] & 0x30, Is.EqualTo(0x20), "not at once");
        c.Sim.RunCycles(1);
        Assert.That(c.Sim.Data[0x28] & 0x30, Is.EqualTo(0x10), "two cycles after ACD is cleared");
    }

    [Test(Description = "ATtiny13A 13.2.2 ACIS: \"When changing the ACIS1/ACIS0 bits ... an interrupt can occur when the bits are changed.\" " +
                        "The emulator sets ACI only on an output event: changing ACIS through every setting with a steady output sets none")]
    public void Attiny13_Changing_Acis_Sets_No_Aci()
    {
        var c = Make("t13");
        c.Ac.Ain1Volts = 1.0;
        c.Ac.Ain0Volts = 2.0;
        c.Sim.RunCycles(4);
        c.Sim.Cpu.WriteData(0x28, 0x10);
        foreach (var acis in new[] { 1, 2, 3, 0, 2, 0 })
        {
            c.Sim.Cpu.WriteData(0x28, (byte)acis);
            c.Sim.RunCycles(3);
        }
        Assert.That(c.Sim.Data[0x28] & 0x10, Is.Zero);
    }
}
