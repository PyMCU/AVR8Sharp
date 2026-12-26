using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The rows of the ATtinies' "Electrical Characteristics" chapters, and the figures of "Typical Characteristics", that come
/// to whole CPU cycles: the calibrated oscillator's target frequency and its curve against OSCCAL, the watchdog
/// oscillator, the ADC's free running conversion time, the comparator's digital propagation delay, the band gap's
/// start-up and the BODLEVEL coding. ATtiny25/45/85 (2586Q) chapters 21 and 22, ATtiny24/44/84 (8006K) chapters 20 and
/// 21, ATtiny13A (DS40002307A) chapters 18 and 19.
/// </summary>
[TestFixture]
public class AttinyCharacteristicsRowsInCyclesTests
{
    const ushort OSCCAL = 0x51;

    static AvrTestSimulation Create(string chip) => chip switch
    {
        "ATtiny85" => new ATtiny85Simulation(),
        "ATtiny84" => ATtinyX4Simulation.ATtiny84(),
        _ => new ATtiny13Simulation(),
    };

    static byte CalibrationByte(AvrTestSimulation sim) => sim switch
    {
        ATtiny85Simulation t85 => t85.SelfProgramming.SignatureRow[1],
        ATtinyX4Simulation t84 => t84.SelfProgramming.SignatureRow[1],
        ATtiny13Simulation t13 => t13.SelfProgramming.SignatureRow[1],
        _ => throw new ArgumentException(nameof(sim)),
    };

    [TestCase("ATtiny85", 8_000_000u, Description = "Table 21-2: factory calibration, target frequency 8.0 MHz; 20.3.2: \"the calibration data " +
        "for 8 MHz operation is automatically fetched and written to the OSCCAL register during reset\"")]
    [TestCase("ATtiny84", 8_000_000u, Description = "Table 20-2: factory calibration, target frequency 8.0 MHz; 19.3.2: \"During reset, this " +
        "byte is automatically written into the OSCCAL register to ensure correct frequency of the calibrated oscillator\"")]
    [TestCase("ATtiny13A", 9_600_000u, Description = "Table 18-2: factory calibration, target frequency 9.6 MHz (the shipped CKSEL 10); " +
        "17.3: \"The calibration data in the high byte of address 0x00 is for use with the oscillator set to 9.6 MHz operation. During " +
        "reset, this byte is automatically written into the OSCCAL register\"")]
    public void Factory_Calibration_Gives_The_Target_Frequency(string chip, uint target)
    {
        var sim = Create(chip);
        sim.WithAsm("in r20, 0x31\nlds r21, 0x51\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo(CalibrationByte(sim)), "IN OSCCAL after the reset: the calibration byte");
            Assert.That(sim.Data[21], Is.EqualTo(CalibrationByte(sim)), "LDS OSCCAL after the reset: the calibration byte");
            Assert.That(sim.Clock!.Frequency, Is.EqualTo(target), "the CPU clock at the calibration byte");
        });
    }

    // Figure 22-42 (ATtiny85) and Figure 21-42 (ATtiny84), the 25 C curve, read off the PDF pages at points between the ones
    // the clock model stores; frequencies relative to the one at OSCCAL = 0x80, the presets' calibration byte
    [TestCase("ATtiny85", 16, 4.9), TestCase("ATtiny85", 48, 5.75), TestCase("ATtiny85", 80, 6.8), TestCase("ATtiny85", 112, 8.55),
     TestCase("ATtiny85", 127, 9.8), TestCase("ATtiny85", 144, 8.05), TestCase("ATtiny85", 176, 9.3), TestCase("ATtiny85", 208, 11.0),
     TestCase("ATtiny85", 240, 13.6), TestCase("ATtiny85", 255, 15.2)]
    [TestCase("ATtiny84", 0, 4.1), TestCase("ATtiny84", 32, 4.7), TestCase("ATtiny84", 64, 5.5), TestCase("ATtiny84", 112, 7.55),
     TestCase("ATtiny84", 127, 8.9), TestCase("ATtiny84", 160, 7.65), TestCase("ATtiny84", 192, 9.2), TestCase("ATtiny84", 224, 11.2),
     TestCase("ATtiny84", 255, 14.0)]
    [Description("ATtiny85 Figure 22-42 and ATtiny84 Figure 21-42, \"Calibrated 8 MHz RC Oscillator Frequency vs. OSCCAL Value\" (typical, " +
                 "25 C): an OUT to OSCCAL moves the CPU clock by the figure's ratio to its value at the calibration byte 0x80, within 3 %")]
    public void Osccal_Follows_The_Typical_Curve(string chip, int osccal, double figureMHz)
    {
        var sim = Create(chip);
        var atCalibration = (double)sim.Clock!.Frequency;
        var figureAtCalibration = chip == "ATtiny85" ? 7.5 : 6.7;
        sim.WithAsm($"ldi r16, {osccal}\nout 0x31, r16\nbreak");
        sim.RunToBreak();
        Assert.That(sim.Clock.Frequency / atCalibration, Is.EqualTo(figureMHz / figureAtCalibration).Within(3).Percent);
    }

    [TestCase(0, 1.15), TestCase(64, 1.55), TestCase(127, 2.45), TestCase(192, 2.5), TestCase(255, 3.8)]
    [Description("ATtiny85 Figure 22-45 \"Calibrated 1.6 MHz RC Oscillator Frequency vs. OSCCAL Value\" (typical, 25 C; 1.9 MHz at 0x80): in " +
                 "ATtiny15 compatibility mode (CKSEL 0011) an OUT to OSCCAL moves the 1.6 MHz system clock by the figure's ratio, within 3 %")]
    public void Osccal_Follows_The_Typical_Curve_In_Attiny15_Mode(int osccal, double figureMHz)
    {
        var sim = new ATtiny85Simulation();
        sim.WithFrequency(1_600_000);
        sim.SelfProgramming.LowFuse = 0xE3;
        var atCalibration = (double)sim.Clock!.Frequency;
        Assert.That(sim.Cpu.ReadData(OSCCAL), Is.EqualTo(sim.SelfProgramming.SignatureRow[3]), "the 6.4 MHz calibration byte (Table 20-6)");
        sim.WithAsm($"ldi r16, {osccal}\nout 0x31, r16\nbreak");
        sim.RunToBreak();
        Assert.That(sim.Clock.Frequency / atCalibration, Is.EqualTo(figureMHz / 1.9).Within(3).Percent);
    }

    // The watchdog in interrupt mode with WDP3:0 = 0: 2K cycles of its oscillator. WDTCR/WDTCSR is I/O 0x21 on the three chips;
    // the WDT vector is word 12 (ATtiny85), 4 (ATtiny84), 8 (ATtiny13A)
    [TestCase("ATtiny85", 12, 128_000L, Description = "Figure 22-38 shows the watchdog oscillator at about 0.120 to 0.123 MHz (25 C), " +
        "8.4 \"runs at 128 kHz\" and Table 8-3 gives 16 ms for 2K cycles: the 16 ms time-out is 128,000 cycles of the 8 MHz clock")]
    [TestCase("ATtiny84", 4, 128_000L, Description = "Figure 21-38 shows the watchdog oscillator below 128 kHz (typical), 8.4 \"runs at " +
        "128 kHz\" and Table 8-3 gives 16 ms for 2K cycles: the 16 ms time-out is 128,000 cycles of the 8 MHz clock")]
    [TestCase("ATtiny13A", 8, 153_600L, Description = "Figure 19-65 shows the 128 kHz watchdog oscillator at about 110 to 113 kHz (25 C), " +
        "Table 8-2 16 ms for 2K cycles: the 16 ms time-out is 153,600 cycles of the 9.6 MHz clock")]
    public void Watchdog_Oscillator_Runs_At_Its_Nominal_128_kHz(string chip, int vector, long expected)
    {
        var sim = Create(chip);
        sim.WithAsm("rjmp main\n" + string.Concat(Enumerable.Repeat("reti\n", vector)) +
                    "main:\nldi r16, 0x40\nsei\nout 0x21, r16\nloop:\nrjmp loop\n");
        ulong landing = 0, dispatched = 0;
        sim.Cpu.OnInterruptDispatch += (address, _) => { if (address == vector && dispatched == 0) dispatched = sim.Cpu.Cycles; };
        sim.RunInstructions(4);
        landing = sim.Cpu.Cycles;      // the OUT ran in the cycle before: its write lands here
        sim.RunCycles(expected + 100);
        Assert.That((long)(dispatched - landing), Is.InRange(expected, expected + 4));
    }

    // Free running conversions with ADIE: the mean of ten periods between the dispatches of the ADC vector (word 8 on the
    // ATtiny85, 13 on the ATtiny84, 9 on the ATtiny13A), in CPU cycles. ADMUX I/O 0x07, ADCSRA I/O 0x06 on the three chips.
    static long FreeRunningPeriod(AvrTestSimulation sim, int vector, int adps, int admux)
    {
        sim.WithAsm("rjmp main\n" + string.Concat(Enumerable.Repeat("reti\n", vector)) +
                    $"main:\nldi r16, 0x{admux:X2}\nout 0x07, r16\nsei\nldi r16, 0x{0xE8 | adps:X2}\nout 0x06, r16\nloop:\n" +
                    string.Concat(Enumerable.Repeat("nop\n", 40)) + "rjmp loop\n");
        var dispatches = new List<ulong>();
        sim.Cpu.OnInterruptDispatch += (address, _) => { if (address == vector) dispatches.Add(sim.Cpu.Cycles); };
        sim.RunCycles((25 + 14 * 13) * (1L << adps) + 200);
        Assert.That(dispatches.Count, Is.GreaterThanOrEqualTo(12), "conversions");
        return (long)Math.Round((dispatches[11] - dispatches[1]) / 10.0);
    }

    [TestCase("ATtiny85", 8, 3, 0x00, 13, Description = "Table 21-8 conversion time 14 to 280 us at an ADC clock of 50 to 1000 kHz against " +
        "17.1 \"65 - 260 us Conversion Time\", Figure 17-7 (cycles 11, 12, 13, then 1) and Table 17-1 (no free running row): free running " +
        "single ended conversions take 13 ADC clocks, 13 us at 1 MHz (clk/8)")]
    [TestCase("ATtiny85", 8, 7, 0x00, 13, Description = "Table 21-8 / Figure 17-7: 13 ADC clocks at 62.5 kHz (clk/128), 208 us")]
    [TestCase("ATtiny85", 8, 1, 0x00, 13, Description = "Table 21-8 clock frequency 50 to 1000 kHz: at 4 MHz (clk/2), above the range, " +
        "a conversion still takes 13 ADC clocks")]
    [TestCase("ATtiny85", 8, 5, 0x06, 13, Description = "Table 21-9 differential (unipolar) conversion time 70 to 280 us at 50 to 200 kHz: " +
        "ADC2 - ADC3 (MUX 0110) at 250 kHz (clk/32) converts in 13 ADC clocks as the single ended channels do")]
    [TestCase("ATtiny84", 13, 3, 0x00, 14, Description = "Table 20-9 conversion time 14 to 280 us at 50 to 1000 kHz; Table 16-1 \"Free " +
        "Running conversion ... 14\" and Figure 16-7 (cycles 12, 13, 14, then 1): 14 ADC clocks, 14 us at 1 MHz (clk/8)")]
    [TestCase("ATtiny84", 13, 7, 0x00, 14, Description = "Table 20-9 / Table 16-1: 14 ADC clocks at 62.5 kHz (clk/128), 224 us")]
    [TestCase("ATtiny84", 13, 1, 0x00, 14, Description = "Table 20-9 clock frequency 50 to 1000 kHz: at 4 MHz (clk/2) still 14 ADC clocks")]
    [TestCase("ATtiny84", 13, 5, 0x08, 14, Description = "Table 20-10 differential conversion time 70 to 280 us at 50 to 200 kHz: ADC0 - ADC1 " +
        "(MUX 001000) at 250 kHz (clk/32) in 14 ADC clocks, the free running row of Table 16-1")]
    [TestCase("ATtiny13A", 9, 4, 0x00, 13, Description = "Table 18-8 conversion time 13 to 260 us at 50 to 1000 kHz; 14.1 \"13 - 260 us " +
        "Conversion Time\", Table 14-1 \"Normal conversions ... 13\": 13 ADC clocks at 600 kHz (clk/16 of 9.6 MHz)")]
    [TestCase("ATtiny13A", 9, 7, 0x00, 13, Description = "Table 18-8 / Table 14-1: 13 ADC clocks at 75 kHz (clk/128), 173 us")]
    [TestCase("ATtiny13A", 9, 1, 0x00, 13, Description = "Table 18-8 clock frequency 50 to 1000 kHz: at 4.8 MHz (clk/2) still 13 ADC clocks")]
    public void Free_Running_Conversion_Time_In_Adc_Clocks(string chip, int vector, int adps, int admux, int clocks)
    {
        Assert.That(FreeRunningPeriod(Create(chip), vector, adps, admux), Is.EqualTo(clocks * (1L << adps)));
    }

    // ACBG (ACSR bit 6, ACSR I/O 0x08) puts the band gap (1.1 V) on the positive input against AIN1 at 0.5 V. The write is made
    // in cycle Write, by OUT or by STS, and lands at Write + 1; ACO (bit 5) is read by IN or LDS (whose access is in its second cycle)
    const int Write = 4;

    static int ReadAcsrAfterAcbg(string chip, bool sts, int read, bool lds)
    {
        var sim = Create(chip);
        var comparator = sim switch
        {
            ATtiny85Simulation t85 => t85.Comparator,
            ATtinyX4Simulation t84 => t84.Comparator,
            ATtiny13Simulation t13 => t13.Comparator,
            _ => throw new ArgumentException(chip),
        };
        comparator.Ain1Volts = 0.5;
        comparator.Ain0Volts = 0.2;
        var writer = sts ? "sts 0x28, r16" : "out 0x08, r16";
        var reader = lds ? "lds r20, 0x28" : "in r20, 0x08";
        var before = Write - 1 - (sts ? 1 : 0);
        var between = read - (Write + 1) - (lds ? 1 : 0);
        sim.WithAsm("ldi r16, 0x40\n" + string.Concat(Enumerable.Repeat("nop\n", before)) + writer + "\n" +
                    string.Concat(Enumerable.Repeat("nop\n", between)) + reader + "\nbreak\n");
        sim.RunCycles(read + 8);
        return sim.Data[20] & 0x20;
    }

    static IEnumerable<TestCaseData> AcoCases()
    {
        foreach (var chip in new[] { "ATtiny84", "ATtiny13A" })
        foreach (var sts in new[] { false, true })
        foreach (var lds in new[] { false, true })
        foreach (var (offset, aco) in new[] { (-1, 0), (0, 0x20), (1, 0x20) })
            yield return new TestCaseData(chip, sts, lds, Write + 3 + offset, aco)
                .SetName($"{chip} {(sts ? "STS" : "OUT")} ACBG then {(lds ? "LDS" : "IN")} in cycle {Write + 3 + offset} (landing + {2 + offset})");
    }

    [TestCaseSource(nameof(AcoCases))]
    [Description("ATtiny84 Table 20-8 and ATtiny13A Table 18-7, tDPD \"Digital Propagation Delay\" typical 1, maximum 2 CLK; the comparator " +
                 "chapter's \"The synchronization introduces a delay of 1 - 2 clock cycles\". The emulator's 2 is the maximum. Table 20-4 and " +
                 "Table 18-4, tBG band gap start-up typical 40, maximum 70 us, no minimum: the band gap is on the input from the landing of " +
                 "ACBG, and ACO shows it two cycles later")]
    public void Comparator_Digital_Propagation_Delay_Is_Two_Cycles(string chip, bool sts, bool lds, int read, int aco)
    {
        Assert.That(ReadAcsrAfterAcbg(chip, sts, read, lds), Is.EqualTo(aco));
    }

    // Wake-up from power-down by a pin change (PCINT0 on PA0, vector 2 on the ATtiny84; PB0, vector 2 on the ATtiny13A), with
    // BODS set by its timed sequence right before SLEEP, or two NOPs in its place: CPU cycles from the edge to the dispatch
    static ulong WakeUp(string chip, byte highFuse, bool bods)
    {
        var sim = Create(chip);
        string sequence, setup;
        if (chip == "ATtiny84")
        {
            ((ATtinyX4Simulation)sim).SelfProgramming.HighFuse = highFuse;
            setup = "ldi r16, 0x01\nout 0x12, r16\nldi r16, 0x10\nout 0x3B, r16\nldi r16, 0x30\nout 0x35, r16\n" +
                    "ldi r17, 0xB4\nldi r18, 0xB0\n";
            sequence = bods ? "out 0x35, r17\nout 0x35, r18\n" : "nop\nnop\n";
        }
        else
        {
            ((ATtiny13Simulation)sim).SelfProgramming.HighFuse = highFuse;
            setup = "ldi r16, 0x01\nout 0x15, r16\nldi r16, 0x20\nout 0x3B, r16\nldi r16, 0x30\nout 0x35, r16\n" +
                    "ldi r17, 0x03\nldi r18, 0x02\n";
            sequence = bods ? "out 0x30, r17\nout 0x30, r18\n" : "nop\nnop\n";
        }
        sim.WithAsm("rjmp main\nreti\nreti\nmain:\n" + setup + "sei\n" + sequence + "sleep\nloop:\nrjmp loop\n");
        sim.RunCycles(500);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "asleep");
        var dispatched = 0UL;
        sim.Cpu.OnInterruptDispatch += (_, _) => { if (dispatched == 0) dispatched = sim.Cpu.Cycles; };
        var edge = sim.Cpu.Cycles;
        if (sim is ATtinyX4Simulation x4) x4.PortA.SetPinValue(0, true);
        else ((ATtiny13Simulation)sim).PortB.SetPinValue(0, true);
        sim.RunCycles(20_000);
        Assert.That(dispatched, Is.Not.Zero, "woken");
        return dispatched - edge;
    }

    [TestCase("ATtiny84", (byte)0xDF, Description = "Table 20-7 BODLEVEL[2:0] 111: \"BOD Disabled\"; 7.2 BODS acts \"When the Brown-out " +
        "Detector (BOD) is enabled by BODLEVEL fuses\": with 111 BODS changes nothing in the wake-up from power-down")]
    [TestCase("ATtiny13A", (byte)0xFF, Description = "Table 18-6 BODLEVEL[1:0] 11: \"BOD Disabled\": with 11 BODS changes nothing in the " +
        "wake-up from power-down")]
    public void Bodlevel_All_Ones_Is_No_Detector(string chip, byte highFuse)
    {
        Assert.That(WakeUp(chip, highFuse, bods: true), Is.EqualTo(WakeUp(chip, highFuse, bods: false)));
    }

    [TestCase("ATtiny84", (byte)0xDC, Description = "Table 20-7 BODLEVEL 100 (4.3 V): with the detector on, BODS before a power-down " +
        "lengthens the wake-up by about 60 us (7.2), 480 cycles at 8 MHz")]
    [TestCase("ATtiny84", (byte)0xD8, Description = "Table 20-7 BODLEVEL 0XX \"Reserved\" (000 here): the emulator counts the detector as " +
        "enabled, as for every code but 111, so BODS lengthens the wake-up as it does with 100")]
    [TestCase("ATtiny13A", (byte)0xF9, Description = "Table 18-6 BODLEVEL 00 (4.3 V): BODS lengthens the wake-up by about 60 us, 576 cycles " +
        "at 9.6 MHz")]
    public void Bodlevel_Other_Codes_Enable_The_Detector(string chip, byte highFuse)
    {
        var hz = chip == "ATtiny84" ? 8e6 : 9.6e6;
        var lengthening = (double)WakeUp(chip, highFuse, bods: true) - WakeUp(chip, highFuse, bods: false);
        Assert.That(lengthening, Is.InRange(30e-6 * hz, 90e-6 * hz));
    }

    // ATtiny85: PCINT0 on PB0 (PCMSK 0x15, PCIE bit 5 of GIMSK, vector 2), MCUCR 0x35 with BODS bit 7 and BODSE bit 2
    static ulong Attiny85WakeUp(byte highFuse, bool bods)
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.HighFuse = highFuse;
        sim.WithAsm("rjmp main\nreti\nreti\nmain:\nldi r16, 0x01\nout 0x15, r16\nldi r16, 0x20\nout 0x3B, r16\nldi r16, 0x30\n" +
                    "out 0x35, r16\nldi r17, 0xB4\nldi r18, 0xB0\nsei\n" + (bods ? "out 0x35, r17\nout 0x35, r18\n" : "nop\nnop\n") +
                    "sleep\nloop:\nrjmp loop\n");
        sim.RunCycles(500);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "asleep");
        var dispatched = 0UL;
        sim.Cpu.OnInterruptDispatch += (_, _) => { if (dispatched == 0) dispatched = sim.Cpu.Cycles; };
        var edge = sim.Cpu.Cycles;
        sim.PortB.SetPinValue(0, true);
        sim.RunCycles(600_000);
        Assert.That(dispatched, Is.Not.Zero, "woken");
        return dispatched - edge;
    }

    [TestCase((byte)0xDD, Description = "Table 21-7 BODLEVEL 101 (2.7 V): BODS before a power-down gives the wake-up time of a reset (7.2), " +
        "14CK + 64 ms more with the default low fuse 0xE2 (Table 6-7), 512,014 cycles at 8 MHz")]
    [TestCase((byte)0xD8, Description = "Table 21-7 BODLEVEL 0XX \"Reserved\" (000 here): the emulator counts the detector as enabled, as for " +
        "every code but 111, so BODS lengthens the wake-up as it does with 101")]
    public void Attiny85_Bodlevel_Codes_Other_Than_111_Enable_The_Detector(byte highFuse)
    {
        var lengthening = (double)Attiny85WakeUp(highFuse, bods: true) - Attiny85WakeUp(highFuse, bods: false);
        Assert.That(lengthening, Is.EqualTo(14 + 512_000).Within(64));
    }

    [Test(Description = "ATtiny13A Table 17-1 lock bits all 1, Table 17-3 high fuse all 1 (SELFPRGEN, DWEN, BODLEVEL1:0, RSTDISBL unprogrammed), " +
                        "Table 17-4 low fuse 0x6A; the preset has CKDIV8 unprogrammed (0x7A, docs/peripherals/self-programming.md)")]
    public void Attiny13_Default_Fuses_And_Lock_Bits()
    {
        var sim = new ATtiny13Simulation();
        Assert.Multiple(() =>
        {
            Assert.That(sim.SelfProgramming.LockBits, Is.EqualTo(0xFF));
            Assert.That(sim.SelfProgramming.HighFuse, Is.EqualTo(0xFF));
            Assert.That(sim.SelfProgramming.LowFuse, Is.EqualTo(0x7A));
        });
    }
}
