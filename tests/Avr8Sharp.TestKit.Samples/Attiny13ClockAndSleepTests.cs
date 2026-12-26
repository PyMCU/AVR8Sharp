using AVR8Sharp.Core;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) chapters 6 (System Clock and Clock Options) and 7 (Power Management and Sleep Modes) on the
/// ATtiny13 preset: Table 7-1 row by row, the clock domains each mode stops, the power reduction register in active and
/// idle mode, the input buffers in power-down, the reset time-outs of Tables 6-3, 6-5, 6-6 and the calibration bytes.
/// </summary>
[TestFixture]
public class Attiny13ClockAndSleepTests
{
    // Every vector records its number in r20 (9.1: one word per vector, the number is the word address)
    private const string Vectors = @"
            rjmp main
            rjmp v1
            rjmp v2
            rjmp v3
            rjmp v4
            rjmp v5
            rjmp v6
            rjmp v7
            rjmp v8
            rjmp v9
        v1: ldi r20, 1
            reti
        v2: ldi r20, 2
            reti
        v3: ldi r20, 3
            reti
        v4: ldi r20, 4
            clr r16
            out 0x1C, r16      ; EERIE off, or the request stays
            reti
        v5: ldi r20, 5
            reti
        v6: ldi r20, 6
            reti
        v7: ldi r20, 7
            reti
        v8: ldi r20, 8
            reti
        v9: ldi r20, 9
            reti
        main:
            clr r20
            clr r21
            ldi r22, 0x5A
            sts 0x70, r22
        ";

    // MCUCR: SE (bit 5) with SM1:0 (bits 4:3)
    private static byte Mcucr(string mode) => mode switch
    {
        "Idle" => 0x20,
        "AdcNoiseReduction" => 0x28,
        _ => 0x30,
    };

    // Firmware set-up and host stimulus of each wake-up source of Table 7-1, and its vector
    private static (string Setup, Action<ATtiny13Simulation> Stimulus, int Vector) Source(string source) => source switch
    {
        "Timer0Overflow" => ("ldi r16, 0x02\nout 0x39, r16\nldi r16, 0x01\nout 0x33, r16\n", _ => { }, 3),
        "Timer0OverflowUnderPrtim0" => ("ldi r16, 0x02\nout 0x39, r16\nldi r16, 0x01\nout 0x33, r16\nldi r16, 0x02\nout 0x25, r16\n", _ => { }, 3),
        "Int0FallingEdge" => ("ldi r16, 0x40\nout 0x3B, r16\nldi r24, 0x02\n", s => s.PortB.SetPinValue(1, false), 1),
        "Int0LowLevel" => ("ldi r16, 0x40\nout 0x3B, r16\nldi r24, 0x00\n", s => s.PortB.SetPinValue(1, false), 1),
        "PinChange" => ("ldi r16, 0x01\nout 0x15, r16\nldi r16, 0x20\nout 0x3B, r16\n", s => s.PortB.SetPinValue(0, true), 2),
        "Watchdog" => ("ldi r16, 0x40\nout 0x21, r16\n", _ => { }, 8),
        // A write started before the sleep: EE READY comes when it ends (3.4 ms)
        "EepromReady" => ("ldi r16, 0x04\nout 0x1C, r16\nsbi 0x1C, 1\nldi r16, 0x08\nout 0x1C, r16\n", _ => { }, 4),
        "AdcConversion" => ("ldi r16, 0x8B\nout 0x06, r16\n", _ => { }, 9),
        "AdcConversionUnderPradc" => ("ldi r16, 0x8B\nout 0x06, r16\nldi r16, 0x01\nout 0x25, r16\n", _ => { }, 9),
        "AnalogComparator" => ("ldi r16, 0x08\nout 0x08, r16\n", s => s.Comparator.Ain0Volts = 3.0, 5),
        _ => throw new ArgumentException(source),
    };

    [TestCase("Idle", "Timer0Overflow", true)]
    [TestCase("Idle", "Int0FallingEdge", true)]
    [TestCase("Idle", "PinChange", true)]
    [TestCase("Idle", "Watchdog", true)]
    [TestCase("Idle", "EepromReady", true)]
    [TestCase("Idle", "AdcConversion", true)]
    [TestCase("Idle", "AnalogComparator", true)]
    [TestCase("Idle", "Timer0OverflowUnderPrtim0", false)]
    [TestCase("Idle", "AdcConversionUnderPradc", false)]
    [TestCase("AdcNoiseReduction", "Timer0Overflow", false)]
    [TestCase("AdcNoiseReduction", "Int0FallingEdge", false)]
    [TestCase("AdcNoiseReduction", "Int0LowLevel", true)]
    [TestCase("AdcNoiseReduction", "PinChange", true)]
    [TestCase("AdcNoiseReduction", "Watchdog", true)]
    [TestCase("AdcNoiseReduction", "EepromReady", true)]
    [TestCase("AdcNoiseReduction", "AdcConversion", true)]
    [TestCase("AdcNoiseReduction", "AnalogComparator", false)]
    [TestCase("PowerDown", "Timer0Overflow", false)]
    [TestCase("PowerDown", "Int0FallingEdge", false)]
    [TestCase("PowerDown", "Int0LowLevel", true)]
    [TestCase("PowerDown", "PinChange", true)]
    [TestCase("PowerDown", "Watchdog", true)]
    [TestCase("PowerDown", "EepromReady", false)]
    [TestCase("PowerDown", "AdcConversion", false)]
    [TestCase("PowerDown", "AnalogComparator", false)]
    [Description("7.1 Table 7-1, the wake-up sources by mode (note 1: \"For INT0, only level interrupt\"); 7.1.1/7.1.2: \"If the ADC is enabled, a conversion " +
                 "starts automatically when this mode is entered\"; 7.1.2: ADC Noise Reduction \"halts clkI/O\"; 7.1.3: power-down \"halts all generated clocks\"; " +
                 "7.3: \"Modules can be shut down in Idle and Active modes\"; 7.4.2: the comparator \"is automatically disabled\" in the other modes; " +
                 "7.1: \"The contents of the Register File and SRAM are unaltered when the device wakes up from sleep\"")]
    public void WakeUpSources(string mode, string source, bool wakes)
    {
        var sim = new ATtiny13Simulation();
        var (setup, stimulus, vector) = Source(source);
        sim.PortB.SetPinValue(1, true);
        if (source == "AnalogComparator")
        {
            sim.Comparator.Ain0Volts = 1.0;
            sim.Comparator.Ain1Volts = 2.0;
        }
        sim.WithAsm(Vectors + "ldi r24, 0\n" + setup + $"ori r24, 0x{Mcucr(mode):X2}\nout 0x35, r24\nsei\nsleep\nldi r21, 1\nbreak\n");
        sim.RunUntil(s => s.Cpu.IsSleeping);
        var tcnt = sim.Data[0x52];
        stimulus(sim);
        if (wakes)
        {
            sim.RunToBreak(2_000_000);
            Assert.Multiple(() =>
            {
                Assert.That(sim.Data[20], Is.EqualTo(vector), "the vector that woke it");
                Assert.That(sim.Data[21], Is.EqualTo(1), "resumed after SLEEP");
                Assert.That(sim.Data[22], Is.EqualTo(0x5A), "register file kept");
                Assert.That(sim.Data[0x70], Is.EqualTo(0x5A), "SRAM kept");
            });
        }
        else
        {
            sim.RunMilliseconds(20);
            Assert.Multiple(() =>
            {
                Assert.That(sim.Cpu.IsSleeping, Is.True, "still asleep");
                Assert.That(sim.Data[20], Is.Zero, "no vector");
                if (source.StartsWith("Timer0")) Assert.That(sim.Data[0x52], Is.EqualTo(tcnt), "TCNT0 stands still");
                if (source == "AnalogComparator") Assert.That(sim.Data[0x28] & 0x10, Is.Zero, "no ACI");
            });
        }
    }

    [Test(Description = "7.5.2 Table 7-2: SM1:0 = 11 is \"Reserved\"; the emulator takes idle, which stops the least (comment at Cpu.cs, SLEEP)")]
    public void ReservedSleepModeIsIdle()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("ldi r16, 0x38\nout 0x35, r16\nsleep\nbreak");
        sim.RunCycles(50);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.IsSleeping, Is.True);
            Assert.That(sim.Cpu.SleepMode, Is.EqualTo(SleepMode.Idle));
        });
    }

    [TestCase("Idle", true, TestName = "InputBuffers_Idle_PulseOnAMaskedPinChangePinIsSeen")]
    [TestCase("AdcNoiseReduction", true, TestName = "InputBuffers_AdcNoiseReduction_PulseOnAMaskedPinChangePinIsSeen")]
    [TestCase("PowerDown", false, TestName = "InputBuffers_PowerDown_PulseOnAMaskedPinChangePinIsNotSeen")]
    [Description("7.4.6: \"In sleep modes where both the I/O clock (clkI/O) and the ADC clock (clkADC) are stopped, the input buffers of the device will be disabled ... " +
                 "In some cases, the input logic is needed for detecting wake-up conditions, and it will then be enabled\": PB3 in PCMSK with PCIE clear; INT0, enabled, wakes the chip")]
    public void InputBuffersInSleep(string mode, bool seen)
    {
        var sim = new ATtiny13Simulation();
        sim.PortB.SetPinValue(1, true);
        sim.WithAsm(Vectors + $"ldi r16, 0x08\nout 0x15, r16\nldi r16, 0x40\nout 0x3B, r16\nldi r16, 0x{Mcucr(mode):X2}\nout 0x35, r16\nsei\nsleep\nin r23, 0x3A\nbreak");
        sim.RunUntil(s => s.Cpu.IsSleeping);
        sim.RunCycles(50);
        sim.PortB.SetPinValue(3, true);
        sim.RunCycles(50);
        sim.PortB.SetPinValue(3, false);
        sim.RunCycles(50);
        sim.PortB.SetPinValue(1, false);   // INT0 low level
        sim.RunToBreak(2_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo(1), "woken by INT0");
            Assert.That((sim.Data[23] & 0x20) != 0, Is.EqualTo(seen), "PCIF after the pulse on PB3");
        });
    }

    [Test(Description = "7.4.6: \"Digital input buffers can be disabled by writing to the Digital Input Disable Register (DIDR0)\": ADC3D (bit 3) and PINB3")]
    public void Didr0DisablesTheDigitalInput()
    {
        var sim = new ATtiny13Simulation();
        sim.PortB.SetPinValue(3, true);
        sim.WithAsm("in r16, 0x16\nldi r17, 0x08\nout 0x14, r17\nnop\nin r18, 0x16\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[16] & 0x08, Is.EqualTo(0x08), "before");
            Assert.That(sim.Data[18] & 0x08, Is.Zero, "with ADC3D");
        });
    }

    [Test(Description = "7.3: \"The current state of the peripheral is frozen and the I/O registers can not be read or written\"; 7.5.3 PRTIM0: \"When the Timer/Counter0 " +
                        "is enabled, operation will continue like before the shutdown\"")]
    public void Prtim0FreezesTimer0()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(0x53, 0x01);
        sim.RunCycles(10);
        cpu.WriteData(0x45, 0x02);
        var frozen = cpu.ReadData(0x52);
        sim.RunCycles(50);
        cpu.WriteData(0x56, 0x33);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.ReadData(0x52), Is.EqualTo(frozen), "TCNT0 frozen");
            Assert.That(cpu.ReadData(0x56), Is.Zero, "OCR0A not written");
        });
        cpu.WriteData(0x45, 0x00);
        sim.RunCycles(20);
        Assert.That(cpu.ReadData(0x52), Is.InRange(frozen + 19, frozen + 21), "counts on from where it stopped");
    }

    [TestCase(1, TestName = "Watchdog_16ms_AtClkprDivideBy1")]
    [TestCase(8, TestName = "Watchdog_16ms_AtClkprDivideBy8")]
    [TestCase(0, TestName = "Watchdog_16ms_WithOsccalAtZero")]
    [Description("6.2.2: \"When this oscillator is used as the chip clock, the Watchdog Oscillator will still be used for the Watchdog Timer\": 2K cycles of 128 kHz, " +
                 "16 ms (Table 8-2), whatever CLKPR and OSCCAL do to the CPU clock")]
    public void WatchdogKeepsItsOwnOscillator(int divider)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("loop: rjmp loop");
        if (divider == 8) { sim.Cpu.WriteData(0x46, 0x80); sim.Cpu.WriteData(0x46, 0x03); sim.Cpu.Cycles += 2; sim.Cpu.Tick(); } // the new division is active from the end of the cycle after the write
        if (divider == 0) sim.Cpu.WriteData(0x51, 0x00);
        var hz = (double)sim.Clock!.Frequency;
        if (divider != 1) Assert.That(hz, Is.LessThan(9_600_000), "the CPU clock is slower");
        sim.Cpu.WriteData(0x41, 0x40);   // WDTIE, WDP 0
        var start = sim.Cpu.Cycles;
        sim.RunUntil(s => (s.Data[0x41] & 0x80) != 0, 2_000_000);
        var ms = (sim.Cpu.Cycles - start) / hz * 1000;
        Assert.That(ms, Is.EqualTo(16).Within(0.1));
    }

    [Test(Description = "6.4.1 OSCCAL: \"When OSCCAL is zero, the lowest available frequency is chosen. Writing non-zero values to this register will increase the frequency ... " +
                        "Writing 0x7F to the register gives the highest available frequency\"")]
    public void OsccalRaisesTheFrequency()
    {
        var sim = new ATtiny13Simulation();
        var last = 0u;
        for (var value = 0; value <= 0x7F; value++)
        {
            sim.Cpu.WriteData(0x51, (byte)value);
            var hz = sim.Clock!.Frequency;
            Assert.That(hz, Is.GreaterThanOrEqualTo(last), $"OSCCAL 0x{value:X2}");
            last = hz;
        }
        sim.Cpu.WriteData(0x51, 0x00);
        var lowest = sim.Clock!.Frequency;
        Assert.That(lowest, Is.LessThan(last));
    }

    [Test(Description = "6.2.2: \"There are separate calibration bytes for 4.8 and 9.6 MHz operation but only one is automatically loaded during reset\"; " +
                        "17.3: the 9.6 MHz byte is the high byte of address 0x00; 6.4.1: \"This is done automatically during Chip Reset\"")]
    public void OnlyThe96MHzCalibrationByteIsLoadedAtReset()
    {
        var sim = new ATtiny13Simulation();
        sim.SelfProgramming.SignatureRow = [0x1E, 0x41, 0x90, 0x22, 0x07];
        sim.Cpu.WriteData(0x51, 0x10);
        sim.Reset();
        Assert.That(sim.Cpu.ReadData(0x51), Is.EqualTo(0x41));
    }

    // Low fuse: SPIEN (bit 7) programmed, EESAVE, WDTON and CKDIV8 unprogrammed, SUT1:0 in bits 3:2, CKSEL1:0 in bits 1:0
    [TestCase(0, 1, false, 512, TestName = "ResetTimeOut_ExternalClock_Sut01_14CKPlus4ms")]
    [TestCase(0, 2, false, 8192, TestName = "ResetTimeOut_ExternalClock_Sut10_14CKPlus64ms")]
    [TestCase(0, 0, true, 0, TestName = "ResetTimeOut_ExternalClock_Sut00_Rstdisbl_14CK")]
    [TestCase(1, 1, false, 512, TestName = "ResetTimeOut_Rc48_Sut01_14CKPlus4ms")]
    [TestCase(1, 0, true, 512, TestName = "ResetTimeOut_Rc48_Sut00_Rstdisbl_14CKPlus4ms")]
    [TestCase(3, 0, false, 0, TestName = "ResetTimeOut_128kHz_Sut00_14CK")]
    [TestCase(3, 0, true, 512, TestName = "ResetTimeOut_128kHz_Sut00_Rstdisbl_14CKPlus4ms")]
    [TestCase(3, 1, false, 512, TestName = "ResetTimeOut_128kHz_Sut01_14CKPlus4ms")]
    [TestCase(3, 2, false, 8192, TestName = "ResetTimeOut_128kHz_Sut10_14CKPlus64ms")]
    [TestCase(2, 3, false, 8192, TestName = "ResetTimeOut_Rc96_Sut11Reserved_TakesTheLongest")]
    [Description("6.2: Table 6-2 (4 ms = 512, 64 ms = 8K watchdog oscillator cycles); Tables 6-3, 6-5 and 6-6: 6 CK, then 14CK, 14CK + 4 ms or 14CK + 64 ms by SUT; " +
                 "notes on RSTDISBL for the internal oscillators (CKSEL 01, 10, 11), none for the external clock; SUT = 11 reserved (comment at SelfProgramming.TimeOutBySut)")]
    public void ResetTimeOutFromTheFuses(int cksel, int sut, bool rstdisbl, int watchdogCycles)
    {
        var sim = new ATtiny13Simulation();
        sim.SelfProgramming.HighFuse = (byte)(rstdisbl ? 0xFE : 0xFF);
        sim.SelfProgramming.LowFuse = (byte)(0x70 | sut << 2 | cksel);
        var expected = 6 + 14 + (int)Math.Round(watchdogCycles / 128_000.0 * 9_600_000);
        Assert.That(sim.Cpu.ResetDelayCycles, Is.EqualTo(expected));
    }

    [Test(Description = "7.4.1: \"When the ADC is turned off and on again, the next conversion will be an extended conversion\" (25 ADC clocks against 13; ADPS 000, clk/2)")]
    public void AdcTurnedOffAndOnGivesAnExtendedConversion()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("loop: rjmp loop");
        long Convert()
        {
            sim.Cpu.WriteData(0x26, 0xC0);   // ADEN | ADSC
            var start = sim.Cpu.Cycles;
            while ((sim.Data[0x26] & 0x40) != 0) sim.RunCycles(1);
            return (long)(sim.Cpu.Cycles - start);
        }
        var first = Convert();
        var second = Convert();
        sim.Cpu.WriteData(0x26, 0x00);       // ADEN off
        sim.RunCycles(20);
        var third = Convert();
        Assert.Multiple(() =>
        {
            Assert.That(first, Is.InRange(50, 54), "first conversion");
            Assert.That(second, Is.InRange(26, 30), "normal conversion");
            Assert.That(third, Is.InRange(50, 54), "after ADEN off and on");
        });
    }
}
