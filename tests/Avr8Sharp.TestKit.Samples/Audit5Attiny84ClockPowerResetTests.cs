using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapters 6 (System Clock and Clock Options), 7 (Power Management and Sleep Modes) and 8 (System Control
/// and Reset) on the ATtiny84 preset, fifth audit: every cycle count again with firmware, at the cycle before, the cycle of and the
/// cycle after, the write made by OUT and by STS (which writes in its second cycle) and the read by IN and by LDS (which reads in its
/// second cycle). A write in cycle C lands at the end of C; what it starts counts from C + 1 (docs/compat/index.md, "The model of time").
/// </summary>
[TestFixture]
public class Audit5Attiny84ClockPowerResetTests
{
    const int Timeout16Ms = 128_000;    // 2K cycles of the 128 kHz watchdog oscillator at 8 MHz

    static string Nops(int n) => string.Concat(Enumerable.Repeat("nop\n", n));

    // A write by OUT (I/O address) or STS (data address); a read by IN or LDS into r20
    static string Write(bool sts, int io, string reg) => sts ? $"sts 0x{io + 0x20:X2}, {reg}" : $"out 0x{io:X2}, {reg}";
    static string Read(bool lds, int io, string reg = "r20") => lds ? $"lds {reg}, 0x{io + 0x20:X2}" : $"in {reg}, 0x{io:X2}";

    // NOPs between an instruction whose write is in its last cycle Cw and an access d cycles later (an LDS or STS accesses in its second)
    static int Gap(int d, bool secondCycleAccess) => d - 1 - (secondCycleAccess ? 1 : 0);

    // ── 6 System Clock ──────────────────────────────────────────────────────

    [TestCase(false, false, 1, true)]
    [TestCase(false, false, 4, true)]
    [TestCase(false, false, 5, false)]
    [TestCase(true, false, 4, true)]
    [TestCase(true, false, 5, false)]
    [TestCase(false, true, 4, true)]
    [TestCase(false, true, 5, false)]
    [TestCase(true, true, 2, true)]
    [TestCase(true, true, 4, true)]
    [TestCase(true, true, 5, false)]
    [Description("6.5.2 CLKPCE: \"CLKPCE is cleared by hardware four cycles after it is written\": written by OUT or STS in cycle C, an IN or LDS " +
                 "reads it one through C + 4 and zero in C + 5")]
    public void ClkpceReadsOneThroughTheFourthCycle(bool sts, bool lds, int d, bool set)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm($"ldi r16, 0x80\n{Write(sts, 0x26, "r16")}\n{Nops(Gap(d, lds))}{Read(lds, 0x26)}\nbreak");
        sim.RunToBreak();
        Assert.That(sim.Data[20], Is.EqualTo(set ? 0x80 : 0x00));
    }

    [TestCase(false, false, 4, true)]
    [TestCase(false, false, 5, false)]
    [TestCase(true, true, 4, true)]
    [TestCase(true, true, 5, false)]
    [TestCase(false, true, 4, true)]
    [TestCase(true, false, 5, false)]
    [Description("6.5.2: \"1. Write the Clock Prescaler Change Enable (CLKPCE) bit to one and all other bits in CLKPR to zero. 2. Within four " +
                 "cycles, write the desired value to CLKPS while writing a zero to CLKPCE\": the CLKPS write, by OUT or STS, is taken in the fourth " +
                 "cycle after the CLKPCE write, by OUT or STS, and refused in the fifth")]
    public void ClkpsWriteTakenInTheFourthCycle(bool firstSts, bool secondSts, int d, bool taken)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm($"ldi r16, 0x80\nldi r17, 0x03\n{Write(firstSts, 0x26, "r16")}\n{Nops(Gap(d, secondSts))}{Write(secondSts, 0x26, "r17")}\n" +
                    "nop\nnop\nin r20, 0x26\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo(taken ? 0x03 : 0x00), "CLKPR");
            Assert.That(sim.Clock!.Frequency, Is.EqualTo(taken ? 1_000_000u : 8_000_000u));
        });
    }

    [TestCase(4, true)]
    [TestCase(5, false)]
    [Description("6.5.2 CLKPCE: \"Rewriting the CLKPCE bit within this time-out period does neither extend the time-out period, nor clear the " +
                 "CLKPCE bit\": CLKPCE written by OUT in C and again in C + 2; a CLKPS write in C + 4 is taken, in C + 5 refused")]
    public void RewrittenClkpceKeepsTheFirstWindow(int d, bool taken)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm($"ldi r16, 0x80\nldi r17, 0x03\nout 0x26, r16\nnop\nout 0x26, r16\nin r21, 0x26\n{Nops(d - 4)}out 0x26, r17\nnop\nnop\nin r20, 0x26\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[21], Is.EqualTo(0x80), "the rewrite does not clear CLKPCE");
            Assert.That(sim.Data[20], Is.EqualTo(taken ? 0x03 : 0x00));
        });
    }

    // The watchdog's 16 ms (128,000 periods of the 8 MHz clock) started at 8 MHz, the CPU clock divided by 256 and then by 1 again:
    // the cycle in which WDIF is first read set tells how many CPU cycles ran at each period
    private static (int Before, int At, ulong Expected) SwitchAgainstTheWatchdog(bool sts)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.WithAsm($@"
            ldi r16, 0x80
            ldi r17, 0x08
            ldi r18, 0x40
            ldi r19, 0x00
            out 0x26, r16
            out 0x26, r17       ; CLKPS /256, written in cycle 5
            out 0x21, r18       ; WDIE: the count from the landing of cycle 6
            nop
            nop
            nop
            out 0x26, r16
            {Write(sts, 0x26, "r19")}       ; CLKPS /1
            nop
            nop
            in r20, 0x21
            in r21, 0x21
            break");
        sim.RunInstructions(4);
        Assert.That(cpu.Cycles, Is.EqualTo(4UL));
        sim.RunInstructions(10);
        // The /256 write in cycle 5: cycle 6 keeps T1 (125 ns), /256 from cycle 7. WDTCSR lands at 7 = 128,000 periods = 500 cycles at /256,
        // due at 507. The /1 write in cycle w (11, or 12 for the STS): cycle w + 1 keeps T1 = 32 us, /1 from w + 2
        var w = sts ? 12UL : 11UL;
        var due = w + 2 + (507 - (w + 2)) * 256;
        cpu.Cycles = due - 1;
        cpu.Tick();
        sim.RunInstructions(2);
        return (sim.Data[20] & 0x80, sim.Data[21] & 0x80, due);
    }

    [TestCase(false)]
    [TestCase(true)]
    [Description("6.3.1: \"From the time the CLKPS values are written, it takes between T1 + T2 and T1 + 2*T2 before the new clock frequency is active. " +
                 "In this interval, 2 active clock edges are produced\": the emulator's reading is the lower bound, the cycle after the write at T1 and " +
                 "the next at T2 (a choice, Clock.cs, the CLKPR hook). Counted against the watchdog, which runs on its own oscillator, the switch back " +
                 "from /256 to /1 by OUT or STS keeps exactly one cycle after the write at 32 us: WDIF is clear by IN in the cycle before the predicted " +
                 "time-out and set in it")]
    public void ClkpsSwitchKeepsOneCycleAtTheOldPeriod(bool sts)
    {
        var (before, at, _) = SwitchAgainstTheWatchdog(sts);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero, "the cycle before");
            Assert.That(at, Is.EqualTo(0x80), "the cycle of the time-out");
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    [Description("6.5.1 OSCCAL: \"The application software can write this register to change the oscillator frequency\" (no cycle count: by the rule, " +
                 "from the landing). Written by OUT or STS from 0x80 to 0x00 (4.1 / 6.7 of the calibrated frequency on the figure \"Calibrated 8 MHz RC " +
                 "Oscillator Frequency vs. OSCCAL Value\"), the write's own cycles keep 125 ns and the two NOPs after it take the new period")]
    public void OsccalMovesTheClockFromTheLanding(bool sts)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm($"ldi r16, 0\n{Write(sts, 0x31, "r16")}\nnop\nnop\nbreak");
        sim.RunInstructions(1);
        double before = sim.Clock!.TimeNanos;
        sim.RunInstructions(3);
        var slow = 1e9 / sim.Clock.Frequency;
        Assert.Multiple(() =>
        {
            Assert.That(sim.Clock.Frequency, Is.EqualTo((uint)Math.Round(8e6 * 4.1 / 6.7)).Within(1));
            Assert.That(sim.Clock.TimeNanos - before, Is.EqualTo((sts ? 2 : 1) * 125 + 2 * slow).Within(2));
        });
    }

    // ── 7 Power Management and Sleep Modes ──────────────────────────────────

    // Timer/Counter0 at clk/1; PRTIM0 set by the first write and cleared by the second, k cycles apart, or NOPs of the same length in a control
    // run; TCNT0 read after each. Returns the four reads
    private static byte[] PrrRun(bool sts, bool lds, bool writes)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        string W(string reg) => writes ? Write(sts, 0x00, reg) : sts ? "nop\nnop" : "nop";
        sim.WithAsm($@"
            ldi r16, 0x01
            out 0x33, r16       ; TCCR0B: clk/1
            ldi r17, 0x04       ; PRTIM0
            ldi r18, 0x00
            nop
            {W("r17")}
            {Read(lds, 0x32, "r20")}
            {Read(lds, 0x32, "r21")}
            nop
            nop
            nop
            {W("r18")}
            {Read(lds, 0x32, "r22")}
            {Read(lds, 0x32, "r23")}
            break");
        sim.RunToBreak();
        return [sim.Data[20], sim.Data[21], sim.Data[22], sim.Data[23]];
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    [Description("7.3: \"The current state of the peripheral is frozen\", \"Waking up a module, which is done by clearing the bit in PRR, puts the module " +
                 "in the same state as before shutdown\"; 7.5.2 PRTIM0 \"shuts down the Timer/Counter0 module\" (no cycle count: by the rule, from the " +
                 "landing). PRTIM0 set by OUT or STS in C1 and cleared in C2: Timer/Counter0 at clk/1 stands from C1 + 1 to C2 + 1 and loses exactly " +
                 "C2 - C1 counts, read by IN or LDS")]
    public void PrrStopsAndStartsTheClockAtTheLandings(bool sts, bool lds)
    {
        var stopped = PrrRun(sts, lds, true);
        var running = PrrRun(sts, lds, false);
        var c2MinusC1 = (sts ? 2 : 1) + 2 * (lds ? 2 : 1) + 3;
        Assert.Multiple(() =>
        {
            Assert.That(stopped[1], Is.EqualTo(stopped[0]), "frozen");
            // An IN reads in C1 + 1 the count of a timer that was not stopped; an LDS reads in C1 + 2, after the count of C1 + 1 was lost
            Assert.That((byte)(running[0] - stopped[0]), Is.EqualTo(lds ? 1 : 0), "the count lost from the landing");
            Assert.That((byte)(running[3] - stopped[3]), Is.EqualTo(c2MinusC1), "the counts of C1 + 1 to C2 lost");
            Assert.That((byte)(stopped[3] - stopped[2]), Is.EqualTo(lds ? 2 : 1), "running again");
        });
    }

    // MCUCR (I/O 0x35): BODS | BODSE by the first write, BODS by the second d cycles later; MCUCR read r cycles after the second
    [TestCase(false, false, 4, 1, true)]
    [TestCase(false, false, 4, 3, true)]
    [TestCase(false, false, 4, 4, false)]
    [TestCase(false, false, 5, 1, false)]
    [TestCase(true, true, 4, 3, true)]
    [TestCase(true, true, 4, 4, false)]
    [TestCase(true, true, 5, 2, false)]
    [TestCase(false, true, 4, 2, true)]
    [TestCase(true, false, 4, 4, false)]
    [Description("7.5.1 BODS: \"First, both BODS and BODSE must be set to one. Second, within four clock cycles, BODS must be set to one and BODSE must " +
                 "be set to zero. The BODS bit is active three clock cycles after it is set ... The BODS bit is automatically cleared after three clock " +
                 "cycles\": the second write, by OUT or STS, is taken in the fourth cycle after the first and not the fifth; BODS reads one by IN or " +
                 "LDS through the third cycle after it is set and zero in the fourth")]
    public void BodsSequenceAndItsThreeCycles(bool sts, bool lds, int d, int r, bool set)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm($"ldi r16, 0x84\nldi r17, 0x80\n{Write(sts, 0x35, "r16")}\n{Nops(Gap(d, sts))}{Write(sts, 0x35, "r17")}\n" +
                    $"{Nops(Gap(r, lds))}{Read(lds, 0x35)}\nbreak");
        sim.RunToBreak();
        Assert.That(sim.Data[20] & 0x84, Is.EqualTo(set ? 0x80 : 0x00));
    }

    // Cycles from an INT0 low level, dated ahead by the host, to the start of its interrupt response (the dispatch). mcucr: the sleep mode with SE; sleepAt: the cycles from
    // the BODS write (by OUT) to the SLEEP, 0 for no BODS; highFuse: BODLEVEL in bits 2:0
    private static ulong Int0WakeUp(byte mcucr, int sleepAt, byte highFuse = 0xDD, byte lowFuse = 0xE2, int clkps = 0)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.HighFuse = highFuse;
        sim.SelfProgramming.LowFuse = lowFuse;
        var bods = sleepAt == 0 ? "" : $"out 0x35, r17\nout 0x35, r18\n{Nops(sleepAt - 1)}";
        sim.WithAsm($@"
            rjmp main
            rjmp isr
        isr:
            ldi r21, 1
            break
        main:
            ldi r16, 0x80
            out 0x26, r16
            ldi r16, {clkps}
            out 0x26, r16
            ldi r16, 0x40
            out 0x3B, r16       ; GIMSK: INT0, low level
            ldi r16, 0x{mcucr:X2}
            out 0x35, r16
            ldi r17, 0x{mcucr | 0x84:X2}
            ldi r18, 0x{(mcucr | 0x80) & ~0x04:X2}
            sei
            {bods}
            sleep
            rjmp main");
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(200);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "asleep before the level");
        var dispatched = 0UL;
        sim.Cpu.OnInterruptDispatch += (_, _) => { if (dispatched == 0) dispatched = sim.Cpu.Cycles; };
        // The level dated three cycles ahead: it reaches the pin at the start of that cycle, as a clock event
        var request = sim.Cpu.Cycles + 3;
        sim.PortB.SetPinValue(2, false, request);
        sim.RunToBreak(1_000_000);
        Assert.That(sim.Data[21], Is.EqualTo(1));
        return dispatched - request;
    }

    [Test(Description = "7.1: \"If an enabled interrupt occurs while the MCU is in a sleep mode, the MCU wakes up. The MCU is then halted for four cycles " +
                        "in addition to the start-up time, executes the interrupt routine\"; Table 6-5: 6 CK from power-down on the calibrated RC " +
                        "oscillator: the interrupt response starts 6 + 4 cycles after the INT0 level, not one cycle more")]
    public void PowerDownWakeUpIsTheStartUpTimeAndFourCycles() =>
        Assert.That(Int0WakeUp(0x30, 0), Is.EqualTo(6UL + 4));

    [TestCase((byte)0xC8, 258)]
    [TestCase((byte)0xE8, 1024)]
    [TestCase((byte)0xD9, 16384)]
    [TestCase((byte)0xC6, 1024)]
    [TestCase((byte)0xE6, 32768)]
    [Description("7.1.3 power-down \"the Oscillator is stopped\"; 7.1.4: \"When the SM1:0 bits are 11 and an external crystal/resonator clock option " +
                 "is selected, the SLEEP instruction makes the MCU enter Standby mode. This mode is identical to Power-down with the exception that " +
                 "the Oscillator is kept running. From Standby mode, the device wakes up in six clock cycles\" (with Table 7-1's blank \"Main Clock " +
                 "Source Enabled\" cell for Stand-by outweighed by the two sentences); Table 6-10 and 6-7: 258, 1K, 16K, 1K and 32K CK from power-down")]
    public void StandbyWakesInSixCyclesWherePowerDownTakesTheStartUpTime(byte lowFuse, int startUp)
    {
        Assert.Multiple(() =>
        {
            Assert.That(Int0WakeUp(0x30, 0, lowFuse: lowFuse), Is.EqualTo((ulong)startUp + 4), "power-down");
            Assert.That(Int0WakeUp(0x38, 0, lowFuse: lowFuse), Is.EqualTo(6UL + 4), "standby");
        });
    }

    [TestCase(1, true)]
    [TestCase(3, true)]
    [TestCase(4, false)]
    [Description("7.5.1 BODS: \"A sleep instruction must be executed while BODS is active in order to turn off the BOD for the actual sleep mode. The " +
                 "BODS bit is automatically cleared after three clock cycles\"; 7.2 and Table 6-10 note 1: \"When the BOD has been disabled, the wake-up " +
                 "time from sleep mode will be approximately 60µs\". BODLEVEL 101, power-down, BODS set by OUT in C: a SLEEP in C + 1 or C + 3 wakes " +
                 "60 us (480 cycles at 8 MHz) and four cycles after the level, a SLEEP in C + 4 in the 6 CK and four")]
    public void BodsActiveForTheSleepOfItsThreeCycles(int sleepAt, bool bodOff) =>
        Assert.That(Int0WakeUp(0x30, sleepAt), Is.EqualTo(bodOff ? 480UL + 4 : 6UL + 4));

    [TestCase((byte)0x38, (byte)0xDD, true)]
    [TestCase((byte)0x20, (byte)0xDD, false)]
    [TestCase((byte)0x28, (byte)0xDD, false)]
    [TestCase((byte)0x30, (byte)0xDF, false)]
    [Description("7.2: \"When the Brown-out Detector (BOD) is enabled by BODLEVEL fuses ... it is possible to save power by disabling the BOD by software " +
                 "in Power-Down and Stand-By sleep modes\", \"Writing this bit to one turns off BOD in Power-Down and Stand-By\": with BODS set right " +
                 "before SLEEP, standby wakes in 60 us; idle and ADC noise reduction, and power-down with the BOD disabled by the fuses (BODLEVEL 111), " +
                 "keep their own wake-up")]
    public void BodsActsInPowerDownAndStandbyWithTheBodOn(byte mcucr, byte highFuse, bool bodOff)
    {
        var plain = mcucr is 0x20 or 0x28 ? 0UL : 6UL;
        Assert.That(Int0WakeUp(mcucr, 1, highFuse), Is.EqualTo(bodOff ? 480UL + 4 : plain + 4));
    }

    [Test(Description = "7.2: \"approximately 60µs\" is a time, not a count of cycles: with CLKPS = 0011 (1 MHz) the wake-up with the BOD off by BODS " +
                        "takes 60 cycles and four, against one cycle (6 CK divided by 8, rounded up) and four with the BOD left on")]
    public void BodOffWakeUpIsSixtyMicrosecondsAtADividedClock()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Int0WakeUp(0x30, 1, clkps: 3), Is.EqualTo(60UL + 4), "BOD off");
            Assert.That(Int0WakeUp(0x30, 0, clkps: 3), Is.EqualTo(1UL + 4), "BOD on");
        });
    }


    [Test(Description = "7.1: \"The MCU is then halted for four cycles in addition to the start-up time, executes the interrupt routine\"; 8.4: \"This " +
                        "can be very helpful when using the Watchdog to wake-up from Power-down\". WDIE written by OUT in C, power-down: the time-out at " +
                        "T = C + 1 + 128,000 starts the 6 CK start-up, and the interrupt response starts at T + 6 + 4")]
    public void WatchdogWakesFromPowerDownInTheStartUpTimeAndFour()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("rjmp main\n.org 0x08\nrjmp wdt\nwdt: ldi r21, 1\nbreak\nmain: ldi r16, 0x30\nout 0x35, r16\nsei\nldi r16, 0x40\nout 0x21, r16\nsleep\nrjmp main");
        sim.RunInstructions(5);
        var c = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        var dispatched = 0UL;
        sim.Cpu.OnInterruptDispatch += (_, _) => { if (dispatched == 0) dispatched = sim.Cpu.Cycles; };
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[21], Is.EqualTo(1));
            Assert.That(dispatched, Is.EqualTo(c + 1 + Timeout16Ms + 6 + 4));
        });
    }

    [Test(Description = "7.3: \"Waking up a module ... puts the module in the same state as before shutdown\"; 8.1: \"During reset, all I/O Registers are " +
                        "set to their initial values\" (PRR 0x00, 7.5.2): Timer/Counter0 stopped by PRTIM0 runs again after a reset, its clock no longer gated")]
    public void ResetClearsPrrAndItsGate()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = 0xC2;
        sim.Cpu.WriteData(0x53, 0x01);
        sim.Cpu.WriteData(0x20, 0x04);
        sim.Reset();
        sim.WithAsm("ldi r16, 0x01\nout 0x33, r16\nnop\nnop\nnop\nnop\nin r20, 0x32\nbreak");
        sim.Cpu.Pc = 0;
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(0x20), Is.Zero, "PRR");
            Assert.That(sim.Data[20], Is.Not.Zero, "Timer/Counter0 counts");
        });
    }

    [Test(Description = "6.2.2: \"During reset, hardware loads the pre-programmed calibration value into the OSCCAL Register and thereby automatically " +
                        "calibrates the RC Oscillator\": OSCCAL written 0x00 by firmware, then a reset: OSCCAL holds the calibration byte and the clock " +
                        "is back at 8 MHz")]
    public void ResetRestoresTheCalibratedFrequency()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("ldi r16, 0\nout 0x31, r16\nnop\nbreak");
        sim.RunToBreak();
        var moved = sim.Clock!.Frequency;
        sim.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(moved, Is.LessThan(5_000_000u));
            Assert.That(sim.Cpu.ReadData(0x51), Is.EqualTo(sim.Clock.OscillatorCalibration));
            Assert.That(sim.Clock.Frequency, Is.EqualTo(8_000_000u));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    [Description("8.4: \"The WDR - Watchdog Reset - instruction resets the Watchdog Timer. The Watchdog Timer is also reset when it is disabled and when " +
                 "a Chip Reset occurs\" (and Figure 8-7, a prescaler whose taps WDP selects): a WDP change does not reset the count. Table 8-1, " +
                 "safety level 1, \"How to Change Time-out: No limitations\": WDIE with WDP = 0110 (1 s) by OUT in C, then WDP = 0000 by OUT or STS " +
                 "without WDCE 64,000 cycles later: WDIF clear by IN in C + 128,000, set in C + 1 + 128,000")]
    public void WdpChangeWithoutWdceKeepsTheCount(bool sts)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.WithAsm($"ldi r16, 0x46\nldi r17, 0x40\nout 0x21, r16\n{Write(sts, 0x21, "r17")}\nin r18, 0x21\nin r19, 0x21\nbreak");
        sim.RunInstructions(2);
        var c = cpu.Cycles;
        sim.RunInstructions(1);
        cpu.Cycles = c + 64_000;
        cpu.Tick();
        sim.RunInstructions(1);
        var due = c + 1 + Timeout16Ms;
        cpu.Cycles = due - 1;
        cpu.Tick();
        sim.RunInstructions(2);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.ReadData(0x41) & 0x27, Is.Zero, "WDP taken without WDCE");
            Assert.That(sim.Data[18] & 0x80, Is.Zero, "the cycle before");
            Assert.That(sim.Data[19] & 0x80, Is.EqualTo(0x80), "the cycle of the time-out, counted from the first write");
        });
    }

    [Test(Description = "7.1: \"If a reset occurs during sleep mode, the MCU wakes up and executes from the Reset Vector\"; 8.2.4: the one-CK pulse, then " +
                        "tTOUT. WDE written by OUT in C, then power-down: the watchdog reset at T = C + 1 + 128,000 releases the chip at T + 1 + 20 (SUT = " +
                        "00), awake, at the reset vector")]
    public void WatchdogResetInPowerDown()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.SelfProgramming.LowFuse = 0xC2;
        sim.WithAsm("in r16, 0x34\nsbrc r16, 3\nrjmp done\nldi r16, 0x30\nout 0x35, r16\nldi r16, 0x08\nout 0x21, r16\nsleep\ndone: break");
        sim.RunInstructions(5);
        var c = cpu.Cycles;
        var passes = new List<(ulong Cycle, bool Sleeping, uint Pc)>();
        cpu.OnPeripheralReset += () => passes.Add((cpu.Cycles, cpu.IsSleeping, cpu.Pc));
        sim.RunToBreak(1_000_000);
        var t = c + 1 + Timeout16Ms;
        Assert.Multiple(() =>
        {
            Assert.That(passes, Has.Count.EqualTo(2));
            Assert.That(passes[0].Cycle, Is.EqualTo(t), "the reset at the time-out");
            Assert.That(passes[1], Is.EqualTo((t + 1 + 20, false, 0u)), "released awake at the reset vector");
        });
    }

    [Test(Description = "6.4 \"Note that the clock will not be output during reset\" against 10.2.2 PB2 CKOUT \"The system clock will be output if the " +
                        "CKOUT Fuse is programmed, regardless of the PORTB2 and DDB2 settings. It will also be output during reset\" and Table 10-8, PB2 " +
                        "(PVOE = CKOUT + OC0A enable, PVOV = CKOUT • System Clock + ..., no reset term): the pin's own description and its override row, two " +
                        "statements, are followed: in the middle of a reset hold PB2 is still the clock output, not a released input")]
    public void ClockOutputDuringTheResetHold()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = 0xA2;     // CKOUT programmed, SUT = 10: a hold of 64 ms
        var cpu = sim.Cpu;
        var running = sim.PortB.GetPinState(2);
        cpu.SleepLimit = cpu.Cycles + 1000;
        cpu.Reset();
        var inReset = cpu.InReset;
        var held = sim.PortB.GetPinState(2);
        cpu.SleepLimit = 0;
        Assert.Multiple(() =>
        {
            Assert.That(inReset, Is.True, "in the hold");
            Assert.That(running, Is.Not.EqualTo(PinState.Input), "the clock output drives PB2");
            Assert.That(held, Is.EqualTo(running), "still driven during reset");
        });
    }

    // ── 8 System Control and Reset ──────────────────────────────────────────

    // The watchdog started by a write (OUT or STS) or restarted by WDR in cycle C; WDTCSR read by IN or LDS in the cycle before and the cycle of
    // C + 1 + 128,000
    private static (int Before, int At) ReadAroundTheTimeOut(string start, int startWords, bool startSts, bool lds, bool running)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        if (running) sim.Cpu.WriteData(0x41, 0x40);
        sim.WithAsm($"{start}\n{Read(lds, 0x21, "r17")}\n{Read(lds, 0x21, "r18")}\nbreak");
        sim.RunInstructions(startWords - 1);
        var c = sim.Cpu.Cycles + (startSts ? 1UL : 0UL);
        sim.RunInstructions(1);
        var due = c + 1 + Timeout16Ms;
        sim.Cpu.Cycles = due - 1 - (lds ? 1UL : 0UL);
        sim.Cpu.Tick();
        sim.RunInstructions(2);
        return (sim.Data[17] & 0x80, sim.Data[18] & 0x80);
    }

    [TestCase("ldi r16, 0x40\nout 0x21, r16", 2, false, false, false)]
    [TestCase("ldi r16, 0x40\nout 0x21, r16", 2, false, true, false)]
    [TestCase("ldi r16, 0x40\nsts 0x41, r16", 2, true, false, false)]
    [TestCase("ldi r16, 0x40\nsts 0x41, r16", 2, true, true, false)]
    [TestCase("wdr", 1, false, false, true)]
    [TestCase("wdr", 1, false, true, true)]
    [Description("8.4: \"The WDR - Watchdog Reset - instruction resets the Watchdog Timer\"; Table 8-3: WDP = 0000, 2K cycles of the 128 kHz oscillator " +
                 "(16 ms, 128,000 cycles at 8 MHz); 8.5.2 WDIF \"is set when a time-out occurs\": counted from the landing of the write by OUT or STS, " +
                 "or of the WDR, in cycle C, WDIF reads zero by IN or LDS in C + 128,000 and one in C + 1 + 128,000")]
    public void TimeOutCountsFromTheLanding(string start, int words, bool sts, bool lds, bool running)
    {
        var (before, at) = ReadAroundTheTimeOut(start, words, sts, lds, running);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero, "the cycle before");
            Assert.That(at, Is.EqualTo(0x80), "the cycle of the time-out");
        });
    }

    [TestCase(false, false, 4, true)]
    [TestCase(false, false, 5, false)]
    [TestCase(true, true, 4, true)]
    [TestCase(true, true, 5, false)]
    [TestCase(false, true, 2, true)]
    [TestCase(true, false, 1, true)]
    [Description("8.5.2 WDCE: \"Once written to one, hardware will clear this bit after four clock cycles\": WDCE | WDE written by OUT or STS in C reads " +
                 "back with WDCE by IN or LDS through C + 4 and without it in C + 5")]
    public void WdceReadsOneThroughTheFourthCycle(bool sts, bool lds, int d, bool set)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm($"ldi r16, 0x18\n{Write(sts, 0x21, "r16")}\n{Nops(Gap(d, lds))}{Read(lds, 0x21)}\nbreak");
        sim.RunToBreak();
        Assert.That(sim.Data[20] & 0x18, Is.EqualTo(set ? 0x18 : 0x08));
    }

    [TestCase(false, 4, true)]
    [TestCase(false, 5, false)]
    [TestCase(true, 4, true)]
    [TestCase(true, 5, false)]
    [Description("8.4.1.1: \"1. In the same operation, write a logic one to WDCE and WDE ... 2. Within the next four clock cycles, in the same operation, " +
                 "write the WDE and WDP bits as desired, but with the WDCE bit cleared\": the WDE clear by OUT or STS is taken in the fourth cycle after " +
                 "the WDCE | WDE write and refused in the fifth")]
    public void WdeClearedInTheFourthCycle(bool sts, int d, bool disabled)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm($"ldi r16, 0x18\nldi r17, 0x00\n{Write(sts, 0x21, "r16")}\n{Nops(Gap(d, sts))}{Write(sts, 0x21, "r17")}\nin r20, 0x21\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20] & 0x08, Is.EqualTo(disabled ? 0 : 0x08));
            Assert.That(sim.Watchdog.Enabled, Is.EqualTo(!disabled));
        });
    }

    [TestCase(0, false)]
    [TestCase(1, false)]
    [TestCase(0, true)]
    [TestCase(1, true)]
    [Description("8.2.4: \"When the Watchdog times out, it will generate a short reset pulse of one CK cycle duration. On the falling edge of this pulse, " +
                 "the delay timer starts counting the Time-out period tTOUT\" (Figure 8-6); 8.1: \"The I/O ports of the AVR are immediately reset to their " +
                 "initial state when a reset source goes active\". SUT = 00: tTOUT = 6 + 14 CK. WDE written by OUT or STS in C: the time-out at T = C + 1 " +
                 "+ 128,000, served inside the RJMP loop on either of its cycles; PA0 is released at T and the first instruction runs at T + 1 + 20")]
    public void WatchdogResetPulseAndTimeOutFromTheTimeOutItself(int pad, bool sts)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.SelfProgramming.LowFuse = 0xC2;
        sim.WithAsm($@"
            in r16, 0x34
            sbrc r16, 3
            rjmp done
            ldi r16, 0x01
            out 0x1A, r16       ; DDRA: PA0 output
            out 0x1B, r16       ; PORTA: high
            ldi r16, 0x08
            {Nops(pad)}{Write(sts, 0x21, "r16")}
        loop:
            rjmp loop
        done:
            break");
        sim.RunInstructions(6 + pad);
        var c = cpu.Cycles + (sts ? 1UL : 0UL);
        var released = new List<ulong>();
        var pinLow = 0UL;
        sim.PortA.AddListener((value, _) => { if ((value & 1) == 0 && pinLow == 0) pinLow = cpu.EventCycle; });
        cpu.OnPeripheralReset += () => released.Add(cpu.Cycles);
        sim.RunToBreak(1_000_000);
        var t = c + 1 + Timeout16Ms;
        Assert.Multiple(() =>
        {
            Assert.That(pinLow, Is.EqualTo(t), "the ports at the time-out");
            Assert.That(released, Has.Count.GreaterThanOrEqualTo(2), "asserted and released");
            Assert.That(released[1], Is.EqualTo(t + 1 + 20), "one CK, then tTOUT");
        });
    }

    [TestCase((byte)0xC0, 20, 0)]
    [TestCase((byte)0xD0, 20, 512)]
    [TestCase((byte)0xE0, 20, 8192)]
    [TestCase((byte)0xC2, 20, 0)]
    [TestCase((byte)0xD2, 20, 512)]
    [TestCase((byte)0xE2, 20, 8192)]
    [TestCase((byte)0xC4, 20, 0)]
    [TestCase((byte)0xD4, 20, 512)]
    [TestCase((byte)0xE4, 20, 8192)]
    [TestCase((byte)0xC6, 1024, 512)]
    [TestCase((byte)0xD6, 1024, 8192)]
    [TestCase((byte)0xE6, 32768, 8192)]
    [TestCase((byte)0xC8, 258 + 14, 512)]
    [TestCase((byte)0xD8, 258 + 14, 8192)]
    [TestCase((byte)0xE8, 1024 + 14, 0)]
    [TestCase((byte)0xF8, 1024 + 14, 512)]
    [TestCase((byte)0xC9, 1024 + 14, 8192)]
    [TestCase((byte)0xD9, 16384 + 14, 0)]
    [TestCase((byte)0xE9, 16384 + 14, 512)]
    [TestCase((byte)0xF9, 16384 + 14, 8192)]
    [TestCase((byte)0x52, 20, 512)]
    [TestCase((byte)0x59, 16384 + 14, 0)]
    [Description("8.1: \"After all reset sources have gone inactive, a delay counter is invoked, stretching the internal reset ... The time-out period of " +
                 "the delay counter is defined by the user through the SUT and CKSEL Fuses\"; 6.2: the start-up from reset is the start-up time and the " +
                 "additional delay, \"The number of WDT Oscillator cycles used for each time-out is shown in Table 6-2\" (4 ms = 512, 64 ms = 8K); Tables " +
                 "6-3, 6-5, 6-6, 6-7 and 6-10 row by row on the preset: the first instruction after a reset runs the CK of the row (divided by eight, " +
                 "rounded up, with CKDIV8 programmed) plus the watchdog oscillator cycles in CPU cycles after it")]
    public void ResetHoldFollowsEveryRowOnThePreset(byte lowFuse, int ck, int wdt)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = lowFuse;
        sim.WithAsm("loop: rjmp loop");
        var c = sim.Cpu.Cycles;
        sim.Reset();
        var divided = (lowFuse & 0x80) == 0;
        var hz = divided ? 1_000_000UL : 8_000_000UL;
        var expected = (ulong)(divided ? (ck + 7) / 8 : ck) + (ulong)wdt * hz / 128_000;
        Assert.That(sim.Cpu.Cycles - c, Is.EqualTo(expected));
    }

    [Test(Description = "8.4: \"Ten different clock cycle periods can be selected\"; 8.5.2 Table 8-3: WDP3:0 0000 to 1001 = 2K to 1024K cycles of the " +
                        "128 kHz oscillator, WDP3 in bit 5. WDIE with the WDP bits written by OUT in C (safety level 1: no sequence for the time-out): " +
                        "WDIF clear by IN in C + period, set in C + 1 + period")]
    public void TenPeriodsByFirmware([Range(0, 9)] int wdp)
    {
        var bits = 0x40 | (wdp & 8) << 2 | wdp & 7;
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.WithAsm($"ldi r16, 0x{bits:X2}\nout 0x21, r16\nin r17, 0x21\nin r18, 0x21\nbreak");
        sim.RunInstructions(1);
        var c = cpu.Cycles;
        sim.RunInstructions(1);
        var due = c + 1 + ((ulong)Timeout16Ms << wdp);
        cpu.Cycles = due - 1;
        cpu.Tick();
        sim.RunInstructions(2);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[17] & 0x80, Is.Zero, "the cycle before");
            Assert.That(sim.Data[18] & 0x80, Is.EqualTo(0x80), "the cycle of the time-out");
        });
    }

    [Test(Description = "8.4: \"The Watchdog Timer is also reset when ... a Chip Reset occurs\"; 8.5.2: \"In safety level 1, WDE is overridden by WDRF ... " +
                        "This means that WDE is always set when WDRF is set\" and the Note: an accidentally enabled watchdog resets the device, \"which in " +
                        "turn will lead to a new watchdog reset\": after a watchdog reset the count starts at the release R, with WDP = 0000, and the next " +
                        "watchdog reset is asserted at R + 128,000 and released 1 + 20 cycles later (SUT = 00)")]
    public void WatchdogRestartsFromTheRelease()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.SelfProgramming.LowFuse = 0xC2;
        sim.WithAsm("ldi r16, 0x08\nout 0x21, r16\nloop: rjmp loop");
        var passes = new List<ulong>();
        cpu.OnPeripheralReset += () => passes.Add(cpu.Cycles);
        while (passes.Count < 4) sim.RunCycles(1000);
        Assert.Multiple(() =>
        {
            Assert.That(passes[2] - passes[1], Is.EqualTo((ulong)Timeout16Ms), "from the release");
            Assert.That(passes[3] - passes[2], Is.EqualTo(1UL + 20), "the pulse and tTOUT again");
            Assert.That(cpu.ReadData(0x54) & 0x08, Is.EqualTo(0x08), "WDRF");
        });
    }

    [Test(Description = "8.2.3: \"When VCC increases above the trigger level (VBOT+ in Figure 8-5), the delay counter starts the MCU after the Time-out " +
                        "period tTOUT has expired\" (no pulse, unlike 8.2.4): BrownOutReset(), the host's VCC rising above VBOT+, holds the chip tTOUT, " +
                        "the same as an external reset (SUT = 01: 20 + 32,000 cycles)")]
    public void BrownOutResetHoldsTheTimeOut()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = 0xD2;
        sim.WithAsm("loop: rjmp loop");
        var c = sim.Cpu.Cycles;
        sim.Watchdog.BrownOutReset();
        Assert.That(sim.Cpu.Cycles - c, Is.EqualTo(20UL + 32_000));
    }

    [TestCase((byte)0xC2, 512)]
    [TestCase((byte)0xC4, 512)]
    [TestCase((byte)0xC0, 0)]
    [Description("Table 6-5 note 2 and Table 6-6 note 1: \"If the RSTDISBL fuse is programmed, this start-up time will be increased to 14CK + 4 ms to ensure " +
                 "programming mode can be entered\", for the calibrated RC and the 128 kHz oscillators (Table 6-3, the external clock, has no such note): " +
                 "on the preset with high fuse 0x5F and SUT = 00, a reset holds 20 CK plus 512 watchdog oscillator cycles")]
    public void RstdisblLengthensTheHoldOnThePreset(byte lowFuse, int wdt)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.HighFuse = 0x5F;
        sim.SelfProgramming.LowFuse = lowFuse;
        sim.WithAsm("loop: rjmp loop");
        var c = sim.Cpu.Cycles;
        sim.Reset();
        Assert.That(sim.Cpu.Cycles - c, Is.EqualTo(20UL + (ulong)wdt * 8_000_000 / 128_000));
    }
}
