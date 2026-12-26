using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The cycle statements of chapters 6, 7 and 8 of the ATtiny13A datasheet (DS40002307A) on the ATtiny13 preset, each made
/// by firmware: the write by OUT and by STS (whose write is in its second cycle), the read by IN and by LDS (whose read is
/// in its second cycle), at the cycle before, the cycle of and the cycle after the boundary the statement gives. A write in
/// cycle W lands at the end of W (docs/compat/index.md, "The model of time"), so what it starts counts from W + 1.
/// </summary>
[TestFixture]
public class Attiny13Audit5SystemCycleTests
{
    // I/O addresses (data = I/O + 0x20)
    const int CLKPR = 0x26, OSCCAL = 0x31, PRR = 0x25, TCCR0B = 0x33, TCNT0 = 0x32, BODCR = 0x30, MCUCR = 0x35, GIMSK = 0x3B,
        WDTCR = 0x21, MCUSR = 0x34;
    // 2K cycles of the 128 kHz watchdog oscillator at 9.6 MHz (Table 8-2, WDP = 0000)
    const ulong Period = 153_600;
    // Preset fuses (low 0x7A): 6 CK, then "14CK + 64 ms" (Table 6-5, SUT = 10) at 9.6 MHz
    const ulong PresetTimeOut = 6 + 14 + 614_400;

    static string Write(bool sts, int io, string reg) => sts ? $"sts 0x{io + 0x20:X2}, {reg}" : $"out 0x{io:X2}, {reg}";
    static string Read(bool lds, string reg, int io) => lds ? $"lds {reg}, 0x{io + 0x20:X2}" : $"in {reg}, 0x{io:X2}";
    static string Nops(int n) => string.Concat(Enumerable.Repeat("nop\n", n));

    // Runs the program from word 0, one instruction at a time, until a BREAK or until stop says so; returns the cycle in which
    // each line marked with a leading '@' first makes its access: the instruction's only cycle, the second for LDS and STS
    static ulong[] Run(AvrTestSimulation sim, string program, Func<Cpu, bool>? stop = null, int maxInstructions = 2_000_000, bool load = true)
    {
        var cpu = sim.Cpu;
        if (load) sim.WithAsm(program.Replace("@", ""));
        var lines = program.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        var marked = new List<(uint Pc, bool TwoWords)>();
        uint pc = 0;
        foreach (var raw in lines)
        {
            var line = raw.TrimStart('@').Trim();
            var colon = line.IndexOf(':');
            if (colon >= 0 && !line.StartsWith(';')) line = line[(colon + 1)..].Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('.')) continue;
            var twoWords = line.StartsWith("lds") || line.StartsWith("sts");
            if (raw.StartsWith('@')) marked.Add((pc, twoWords));
            pc += twoWords ? 2u : 1u;
        }
        var access = new ulong[marked.Count];
        var seen = new bool[marked.Count];
        var decoder = new NativeLutDecoder();
        cpu.SleepLimit = ulong.MaxValue;
        try
        {
            for (var i = 0; i < maxInstructions; i++)
            {
                if (cpu.ProgramMemory[cpu.Pc] == 0x9598 || (stop?.Invoke(cpu) ?? false)) return access;
                for (var m = 0; m < marked.Count; m++)
                {
                    if (seen[m] || marked[m].Pc != cpu.Pc) continue;
                    seen[m] = true;
                    access[m] = cpu.Cycles + (marked[m].TwoWords ? 1UL : 0UL);
                }
                decoder.Decode(cpu);
                cpu.Tick();
            }
        }
        finally
        {
            cpu.SleepLimit = 0;
        }
        Assert.Fail("the program did not reach its BREAK");
        return access;
    }

    // ── 6 System Clock and Clock Options ────────────────────────────────────

    [Test, Combinatorial]
    [Description("6.4.2 CLKPCE: \"CLKPCE is cleared by hardware four cycles after it is written\"; procedure step 2: \"Within four cycles, " +
                 "write the desired value to CLKPS\". With the write in cycle W, CLKPCE reads one in W + 3 and W + 4 and zero in W + 5 " +
                 "(docs/compat/index.md: \"the enable bit reads one through that cycle\")")]
    public void ClkpceReadsOneThroughTheFourthCycle([Values(false, true)] bool sts, [Values(false, true)] bool lds, [Values(3, 4, 5)] int k)
    {
        var sim = new ATtiny13Simulation();
        var program = $"ldi r16, 0x80\n@{Write(sts, CLKPR, "r16")}\n{Nops(k - (lds ? 2 : 1))}@{Read(lds, "r20", CLKPR)}\nbreak";
        var access = Run(sim, program);
        Assert.That(access[1] - access[0], Is.EqualTo((ulong)k), "the read is k cycles after the write");
        Assert.That(sim.Data[20], Is.EqualTo(k <= 4 ? 0x80 : 0x00));
    }

    [Test, Combinatorial]
    [Description("6.4.2 procedure: \"1. Write the Clock Prescaler Change Enable (CLKPCE) bit to one and all other bits in CLKPR to zero. 2. " +
                 "Within four cycles, write the desired value to CLKPS while writing a zero to CLKPCE\"; CLKPCE: \"cleared by hardware ... " +
                 "when the CLKPS bits are written\". The CLKPS write in W + 4 is taken and clears CLKPCE, in W + 5 it is refused")]
    public void ClkpsWriteIsTakenUpToTheFourthCycle([Values(false, true)] bool firstSts, [Values(false, true)] bool secondSts, [Values(4, 5)] int k)
    {
        var sim = new ATtiny13Simulation();
        var program = $"ldi r16, 0x80\nldi r17, 0x03\n@{Write(firstSts, CLKPR, "r16")}\n{Nops(k - (secondSts ? 2 : 1))}" +
                      $"@{Write(secondSts, CLKPR, "r17")}\nin r20, 0x26\nnop\nbreak";
        var access = Run(sim, program);
        Assert.That(access[1] - access[0], Is.EqualTo((ulong)k));
        var taken = k <= 4;
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo(taken ? 0x03 : 0x00), "CLKPR read right after the CLKPS write");
            Assert.That(sim.Clock!.Frequency, Is.EqualTo(taken ? 1_200_000u : 9_600_000u));
        });
    }

    [Test(Description = "6.4.2 CLKPCE: \"Rewriting the CLKPCE bit within this time-out period does neither extend the time-out period, nor " +
                        "clear the CLKPCE bit\": CLKPCE written by OUT in W and again in W + 2; it reads one in W + 4, zero in W + 5, and " +
                        "a CLKPS write in W + 5 is refused")]
    public void RewritingClkpceByFirmwareDoesNotExtendTheWindow()
    {
        var reads = new ATtiny13Simulation();
        var access = Run(reads, "ldi r16, 0x80\n@out 0x26, r16\nnop\n@out 0x26, r16\nnop\n@in r20, 0x26\n@in r21, 0x26\nbreak");
        var write = new ATtiny13Simulation();
        Run(write, "ldi r16, 0x80\nldi r17, 0x03\nout 0x26, r16\nnop\nout 0x26, r16\nnop\nnop\nout 0x26, r17\nnop\nbreak");
        Assert.Multiple(() =>
        {
            Assert.That(access.Skip(1).Select(a => a - access[0]), Is.EqualTo(new ulong[] { 2, 4, 5 }));
            Assert.That(reads.Data[20], Is.EqualTo(0x80), "W + 4: still open");
            Assert.That(reads.Data[21], Is.Zero, "W + 5: closed, the rewrite in W + 2 did not extend it");
            Assert.That(write.Clock!.Frequency, Is.EqualTo(9_600_000u), "the CLKPS write in W + 5 is refused");
            Assert.That(write.Cpu.ReadData(0x46), Is.Zero);
        });
    }

    [TestCase(false, 0x08, 0x00, TestName = "Switch by OUT from division by 256 to 1")]
    [TestCase(true, 0x08, 0x00, TestName = "Switch by STS from division by 256 to 1")]
    [TestCase(false, 0x00, 0x08, TestName = "Switch by OUT from division by 1 to 256")]
    [TestCase(true, 0x00, 0x08, TestName = "Switch by STS from division by 1 to 256")]
    [Description("6.3.1: \"From the time the CLKPS values are written, it takes between T1 + T2 and T1 + 2*T2 before the new clock frequency " +
                 "is active. In this interval, 2 active clock edges are produced. Here, T1 is the previous clock period, and T2 is the " +
                 "period corresponding to the new prescaler setting.\" With the write in W: the cycle W + 1 lasts T1 and W + 2 lasts T2, " +
                 "so the two edges after the write come T1 and T1 + T2 after it, within the range, and the cycles after it last T2")]
    public void NewDivisionIsActiveTheCycleAfterTheNextOne(bool sts, int from, int to)
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        Run(sim, $"ldi r16, 0x80\nldi r17, 0x{from:X2}\nout 0x26, r16\nout 0x26, r17\nnop\nbreak");
        var t1 = 1e9 * (1 << from) / 9_600_000;
        var t2 = 1e9 * (1 << to) / 9_600_000;
        var write = Write(sts, CLKPR, "r17");
        sim.WithAsm($"ldi r16, 0x80\nldi r17, 0x{to:X2}\nout 0x26, r16\n{write}\nnop\nnop\nnop\nbreak");
        cpu.Pc = 0;
        sim.RunInstructions(4);
        var landing = cpu.Cycles;                // the start of W + 1
        var times = new List<double> { sim.Clock!.TimeNanos };
        for (var i = 0; i < 3; i++)
        {
            sim.RunInstructions(1);
            times.Add(sim.Clock.TimeNanos);
        }
        Assert.Multiple(() =>
        {
            Assert.That(cpu.Cycles - landing, Is.EqualTo(3UL));
            Assert.That(times[1] - times[0], Is.EqualTo(t1).Within(2), "W + 1: T1");
            Assert.That(times[2] - times[0], Is.EqualTo(t1 + t2).Within(2), "the second edge: T1 + T2, the lower bound of the range");
            Assert.That(times[3] - times[2], Is.EqualTo(t2).Within(2), "the new period from then on");
            Assert.That(sim.Clock.Frequency, Is.EqualTo((uint)(9_600_000 >> to)));
        });
    }

    [TestCase(false, TestName = "OSCCAL written by OUT")]
    [TestCase(true, TestName = "OSCCAL written by STS")]
    [Description("6.4.1 OSCCAL: \"When OSCCAL is zero, the lowest available frequency is chosen\"; the datasheet gives no cycle count, so the " +
                 "rule (docs/compat/index.md, \"a write lands at the end of its cycle\") decides: the write's cycle keeps the period of " +
                 "the calibration byte, 0x58, and the cycles after it take the period OSCCAL = 0 selects")]
    public void OsccalMovesTheClockFromTheLanding(bool sts)
    {
        var sim = new ATtiny13Simulation();
        Assert.That(sim.Cpu.ReadData(0x51), Is.EqualTo(0x58), "the preset's calibration byte");
        sim.WithAsm($"ldi r16, 0\n{Write(sts, OSCCAL, "r16")}\nnop\nnop\nbreak");
        sim.RunInstructions(1);
        double before = sim.Clock!.TimeNanos;
        sim.RunInstructions(3);
        var slow = 1e9 / sim.Clock.Frequency;
        Assert.That(sim.Clock.Frequency, Is.LessThan(9_600_000u));
        // OUT: one cycle at the old period; STS: both of its cycles, the write being in the second
        Assert.That(sim.Clock.TimeNanos - before, Is.EqualTo((sts ? 2 : 1) * 1e9 / 9_600_000 + 2 * slow).Within(2));
    }

    // ── 7 Power Management and Sleep Modes ──────────────────────────────────

    // Timer/Counter0 at clk/1; PRR written in W (or a NOP in its place); TCNT0 read in W + 1 and W + 2
    static (byte First, byte Second, ulong[] Access) TimerAroundPrr(bool sts, bool lds, int prr, bool write)
    {
        var sim = new ATtiny13Simulation();
        var w = write ? Write(sts, PRR, "r16") : sts ? "nop\nnop" : "nop";
        var program = $"""
            ldi r16, 0x01
            out 0x33, r16
            ldi r16, 0x{prr:X2}
            nop
            @{w}
            @{Read(lds, "r17", TCNT0)}
            @{Read(lds, "r18", TCNT0)}
            break
            """;
        var access = Run(sim, program);
        return (sim.Data[17], sim.Data[18], access);
    }

    [Test, Combinatorial]
    [Description("7.3: \"The current state of the peripheral is frozen\"; 7.5.3 PRTIM0: \"Writing a logic one to this bit shuts down the " +
                 "Timer/Counter0 module\". No cycle count is given, so the rule decides: PRTIM0 written in W, the timer counts through W " +
                 "and stands still from the landing")]
    public void Prtim0StopsTimer0AtTheLanding([Values(false, true)] bool sts, [Values(false, true)] bool lds)
    {
        var running = TimerAroundPrr(sts, lds, 0x02, write: false);
        var stopped = TimerAroundPrr(sts, lds, 0x02, write: true);
        Assert.Multiple(() =>
        {
            Assert.That(stopped.Access[1] - stopped.Access[0], Is.EqualTo(lds ? 2UL : 1UL), "the first read");
            // IN reads in W + 1 the count of a timer that was not stopped; LDS reads in W + 2 at the earliest, one count short of it
            Assert.That(stopped.First, Is.EqualTo((byte)(running.First - (lds ? 1 : 0))), "the timer counted through W");
            Assert.That(stopped.Second, Is.EqualTo(stopped.First), "stopped from the landing");
            Assert.That(running.Second, Is.EqualTo((byte)(running.First + (lds ? 2 : 1))), "control: a running timer counts on");
        });
    }

    [Test, Combinatorial]
    [Description("7.5.3 PRTIM0: \"When the Timer/Counter0 is enabled, operation will continue like before the shutdown\"; 7.3: \"Waking up a " +
                 "module (by clearing the bit in PRR) puts the module in the same state as before shutdown\". PRTIM0 cleared in W: the " +
                 "timer stands through W and counts from the landing, one count a cycle from where it stood")]
    public void ClearingPrtim0StartsTimer0AtTheLanding([Values(false, true)] bool sts, [Values(false, true)] bool lds)
    {
        var sim = new ATtiny13Simulation();
        var program = $"""
            ldi r16, 0x01
            out 0x33, r16
            ldi r16, 0x02
            out 0x25, r16
            in r19, 0x32
            ldi r16, 0x00
            nop
            @{Write(sts, PRR, "r16")}
            @{Read(lds, "r17", TCNT0)}
            @{Read(lds, "r18", TCNT0)}
            break
            """;
        var access = Run(sim, program);
        var frozen = sim.Data[19];
        Assert.Multiple(() =>
        {
            Assert.That(access[1] - access[0], Is.EqualTo(lds ? 2UL : 1UL));
            Assert.That(sim.Data[17], Is.EqualTo((byte)(frozen + (lds ? 1 : 0))), "W + 1 reads the frozen count, W + 2 one more");
            Assert.That(sim.Data[18], Is.EqualTo((byte)(sim.Data[17] + (lds ? 2 : 1))), "one count a cycle");
        });
    }

    [Test, Combinatorial]
    [Description("7.5.1 BODS: \"First, both BODS and BODSE must be set to one. Second, within four clock cycles, BODS must be set to one and " +
                 "BODSE must be set to zero\": the second write in W + 4 sets BODS, in W + 5 it does not")]
    public void BodsIsSetByASecondWriteUpToTheFourthCycle([Values(false, true)] bool firstSts, [Values(false, true)] bool secondSts, [Values(4, 5)] int k)
    {
        var sim = new ATtiny13Simulation();
        var program = $"ldi r16, 0x03\nldi r17, 0x02\n@{Write(firstSts, BODCR, "r16")}\n{Nops(k - (secondSts ? 2 : 1))}" +
                      $"@{Write(secondSts, BODCR, "r17")}\nin r20, 0x30\nbreak";
        var access = Run(sim, program);
        Assert.That(access[1] - access[0], Is.EqualTo((ulong)k));
        Assert.That(sim.Data[20] & 0x02, Is.EqualTo(k <= 4 ? 0x02 : 0x00), "BODS read in the cycle after the second write");
    }

    [Test, Combinatorial]
    [Description("7.5.1 BODS: \"The BODS bit is active three clock cycles after it is set ... The BODS bit is automatically cleared after three " +
                 "clock cycles\": set by the write in S, it reads one in S + 3 and zero in S + 4")]
    public void BodsReadsOneForThreeCycles([Values(false, true)] bool sts, [Values(false, true)] bool lds, [Values(3, 4)] int k)
    {
        var sim = new ATtiny13Simulation();
        var program = $"ldi r16, 0x03\nldi r17, 0x02\nout 0x30, r16\n@{Write(sts, BODCR, "r17")}\n{Nops(k - (lds ? 2 : 1))}" +
                      $"@{Read(lds, "r20", BODCR)}\nbreak";
        var access = Run(sim, program);
        Assert.That(access[1] - access[0], Is.EqualTo((ulong)k));
        Assert.That(sim.Data[20] & 0x02, Is.EqualTo(k <= 3 ? 0x02 : 0x00));
    }

    // INT0 low level enabled, SE and the mode in MCUCR, the BODS sequence (BODS in S) and SLEEP in S + k; the host pulls INT0 low
    // while the chip sleeps. Returns the cycles from the low level to the INT0 vector.
    static ulong WakeUpAfterBods(int k, byte highFuse, byte mcucr, bool bods = true)
    {
        var sim = new ATtiny13Simulation();
        sim.SelfProgramming.HighFuse = highFuse;
        sim.PortB.SetPinValue(1, true);
        var program = $"""
            rjmp main
            rjmp v1
            v1: ldi r21, 1
            break
            main: ldi r16, 0x40
            out 0x3B, r16
            ldi r16, 0x{mcucr:X2}
            out 0x35, r16
            ldi r17, 0x03
            ldi r18, 0x02
            sei
            {(bods ? "out 0x30, r17" : "nop")}
            @{(bods ? "out 0x30, r18" : "nop")}
            {Nops(k - 1)}@sleep
            ldi r20, 1
            break
            """;
        var cpu = sim.Cpu;
        var access = Run(sim, program, c => c.IsSleeping);
        Assert.That(access[1] - access[0], Is.EqualTo((ulong)k), "SLEEP in S + k");
        var decoder = new NativeLutDecoder();
        for (var i = 0; i < 5; i++)
        {
            decoder.Decode(cpu);
            cpu.Tick();
        }
        Assert.That(cpu.IsSleeping, Is.True);
        var low = cpu.Cycles;
        sim.PortB.SetPinValue(1, false);
        Run(sim, "", c => c.Pc == 1, 10_000, load: false);
        Assert.That(cpu.Pc, Is.EqualTo(1u), "at the INT0 vector");
        return cpu.Cycles - low;
    }

    // As on the other presets: one cycle in which the request is seen, the start-up time, four of halt, four of response
    const ulong SeenHaltResponse = 1 + 4 + 4;

    [TestCase(1, TestName = "SLEEP in S + 1 turns the BOD off: 60 us")]
    [TestCase(3, TestName = "SLEEP in S + 3 turns the BOD off: 60 us")]
    [TestCase(4, TestName = "SLEEP in S + 4, BODS cleared: 6 CK")]
    [Description("7.2: \"When the BOD has been disabled, the wake-up time from sleep mode will be approximately 60µs to ensure that the BOD is " +
                 "working correctly before the MCU continues executing code\"; 7.5.1: \"A sleep instruction must be executed while BODS is " +
                 "active in order to turn off the BOD for the actual sleep mode. The BODS bit is automatically cleared after three clock " +
                 "cycles\"; 7.1: \"halted for four cycles in addition to the start-up time\". BOD enabled by BODLEVEL (high fuse 0xFB); " +
                 "60 us is 576 cycles at 9.6 MHz, taken in place of the 6 CK of Table 6-5")]
    public void BodOffWakeUpTakesSixtyMicroseconds(int k)
    {
        var cycles = WakeUpAfterBods(k, 0xFB, 0x30);
        Assert.That(cycles, Is.EqualTo((k <= 3 ? 576UL : 6UL) + SeenHaltResponse));
    }

    [TestCase((byte)0xFF, (byte)0x30, 6, TestName = "BODLEVEL 11, the BOD disabled by the fuses: BODS changes nothing")]
    [TestCase((byte)0xFB, (byte)0x20, 0, TestName = "Idle: BODS acts in power-down only")]
    [Description("7.2: \"When the Brown-out Detector (BOD) is enabled by BODLEVEL fuses ... It is possible to save power by disabling the BOD " +
                 "by software in Power-Down sleep mode\": with the BOD off by its fuses, or in idle, the wake-up after BODS is the usual one")]
    public void BodsOutsideItsConditionsChangesNothing(byte highFuse, byte mcucr, int startUp)
    {
        Assert.That(WakeUpAfterBods(2, highFuse, mcucr), Is.EqualTo((ulong)startUp + SeenHaltResponse));
    }

    // ── 8 System Control and Reset ──────────────────────────────────────────

    // 38399 turns of SBIW and BRNE: 4 * 38399 - 1 cycles, after two LDIs
    const int Turns = 38_399;
    const string Delay = "ldi r24, 0xFF\nldi r25, 0x95\nd: sbiw r24, 1\nbrne d";

    // Pads so that an access made after the delay is in W + target, the write (or WDR) in W being the line before the delay
    static string PadTo(ulong target, bool twoCycleAccess) => Nops((int)(target - 2 - 4 * Turns - (twoCycleAccess ? 1UL : 0UL)));

    [Test, Combinatorial]
    [Description("8.4: \"The WDT is a timer counting cycles of a separate on-chip 128 kHz oscillator. The WDT gives an interrupt or a system " +
                 "reset when the counter reaches a given time-out value\"; 8.5.2 WDTIF: \"This bit is set when a time-out occurs in the " +
                 "Watchdog Timer and the Watchdog Timer is configured for interrupt\"; Table 8-2: 2K cycles, 153,600 CPU cycles at 9.6 MHz. " +
                 "WDTCR written in W starts the count at the landing, so WDTIF reads zero in W + 153,600 and one in W + 153,601 and after")]
    public void WatchdogCountStartsAtTheLandingOfTheWrite([Values(false, true)] bool sts, [Values(false, true)] bool lds, [Values(0, 1, 2)] int d)
    {
        var sim = new ATtiny13Simulation();
        var target = Period + (ulong)d;
        var program = $"ldi r16, 0x40\n@{Write(sts, WDTCR, "r16")}\n{Delay}\n{PadTo(target, lds)}@{Read(lds, "r20", WDTCR)}\nbreak";
        var access = Run(sim, program);
        Assert.That(access[1] - access[0], Is.EqualTo(target));
        Assert.That(sim.Data[20] & 0x80, Is.EqualTo(d >= 1 ? 0x80 : 0x00));
    }

    [Test, Combinatorial]
    [Description("8.4: \"it is required that the system uses the WDR - Watchdog Timer Reset - instruction to restart the counter before the " +
                 "time-out value is reached\": WDR in cycle W (one cycle, Table 21) restarts the count at its end, so WDTIF reads zero in " +
                 "W + 153,600 and one in W + 153,601")]
    public void WdrRestartsTheCountAtTheEndOfItsCycle([Values(false, true)] bool lds, [Values(0, 1)] int d)
    {
        var sim = new ATtiny13Simulation();
        var target = Period + (ulong)d;
        var program = $"ldi r16, 0x40\nout 0x21, r16\n{Nops(500)}@wdr\n{Delay}\n{PadTo(target, lds)}@{Read(lds, "r20", WDTCR)}\nbreak";
        var access = Run(sim, program);
        Assert.That(access[1] - access[0], Is.EqualTo(target));
        Assert.That(sim.Data[20] & 0x80, Is.EqualTo(d == 1 ? 0x80 : 0x00));
    }

    [TestCase(0, TestName = "WDTIF cleared in the cycle before the time-out: the time-out sets it again")]
    [TestCase(1, TestName = "WDTIF cleared in the cycle of the time-out: it stays clear")]
    [Description("8.5.2 WDTIF: \"WDTIF is cleared by writing a logic one to the flag\"; docs/compat/index.md: \"A write in cycle C and a clock " +
                 "event on C + 1 are the same instant, and the write is first\". The time-out of a count started in W is at W + 153,601")]
    public void WdtifClearedAroundTheTimeOut(int d)
    {
        var sim = new ATtiny13Simulation();
        var program = $"ldi r16, 0x40\nldi r17, 0xC0\n@out 0x21, r16\n{Delay}\n{PadTo(Period + (ulong)d, false)}@out 0x21, r17\nin r20, 0x21\nbreak";
        var access = Run(sim, program);
        Assert.That(access[1] - access[0], Is.EqualTo(Period + (ulong)d));
        Assert.That(sim.Data[20] & 0x80, Is.EqualTo(d == 0 ? 0x80 : 0x00));
    }

    [Test, Combinatorial]
    [Description("8.4: \"1. In the same operation, write a logic one to the Watchdog change enable bit (WDCE) and WDE ... 2. Within the next four " +
                 "clock cycles, write the WDE and Watchdog prescaler bits (WDP) as desired, but with the WDCE bit cleared\"; 8.5.2 WDCE: " +
                 "\"Once written to one, hardware will clear WDCE after four clock cycles\". The first write in W: WDCE reads one in W + 4, " +
                 "zero in W + 5; the write that clears WDE is taken in W + 4 and refused in W + 5")]
    public void WdceWindowByFirmware([Values(false, true)] bool firstSts, [Values(false, true)] bool secondSts, [Values(4, 5)] int k)
    {
        var reads = new ATtiny13Simulation();
        var readAccess = Run(reads, $"ldi r16, 0x18\n@{Write(firstSts, WDTCR, "r16")}\n{Nops(k - (secondSts ? 2 : 1))}" +
                                        $"@{Read(secondSts, "r20", WDTCR)}\nbreak");
        var writes = new ATtiny13Simulation();
        var writeAccess = Run(writes, $"ldi r16, 0x18\nldi r17, 0x00\n@{Write(firstSts, WDTCR, "r16")}\n{Nops(k - (secondSts ? 2 : 1))}" +
                                          $"@{Write(secondSts, WDTCR, "r17")}\nin r20, 0x21\nbreak");
        Assert.Multiple(() =>
        {
            Assert.That(readAccess[1] - readAccess[0], Is.EqualTo((ulong)k));
            Assert.That(writeAccess[1] - writeAccess[0], Is.EqualTo((ulong)k));
            Assert.That(reads.Data[20] & 0x10, Is.EqualTo(k <= 4 ? 0x10 : 0x00), "WDCE");
            Assert.That(writes.Data[20] & 0x08, Is.EqualTo(k <= 4 ? 0x00 : 0x08), "WDE after the second write");
            Assert.That(writes.Watchdog.Enabled, Is.EqualTo(k > 4));
        });
    }

    [TestCase(false, TestName = "System reset mode started by OUT")]
    [TestCase(true, TestName = "System reset mode started by STS")]
    [Description("8.2.4: \"When the Watchdog times out, it will generate a short reset pulse of one CK cycle duration. On the falling edge of " +
                 "this pulse, the delay timer starts counting the Time-out period tTOUT\" (Table 6-5 with the preset's fuses: 14CK + 64 ms " +
                 "after the 6 CK); 8.4: \"the device will be reset and the Watchdog Timer will stay enabled\"; 8.5.2 WDE: \"WDE is always " +
                 "set when WDRF is set\". The count started in W times out at W + 153,601; the reset vector runs one CK and the time-out " +
                 "later; the count then starts again at the release, and the next reset follows 153,600 cycles after it")]
    public void WatchdogResetHoldsOneCkAndTheTimeOutThenCountsFromTheRelease(bool sts)
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        var starts = new List<ulong>();
        var program = $"""
            rjmp main
            main: in r17, 0x34
            andi r17, 0x08
            brne loop
            ldi r16, 0x08
            @{Write(sts, WDTCR, "r16")}
            loop: rjmp loop
            """;
        var access = Run(sim, program, c =>
        {
            if (c.Pc == 0) starts.Add(c.Cycles);
            return starts.Count == 3;
        }, 1_000_000);
        var timeOut = access[0] + 1 + Period;
        var release = timeOut + 1 + PresetTimeOut;
        Assert.Multiple(() =>
        {
            Assert.That(starts, Has.Count.EqualTo(3));
            Assert.That(starts[1], Is.EqualTo(release), "the first instruction after the watchdog reset");
            Assert.That(starts[2], Is.EqualTo(release + Period + 1 + PresetTimeOut), "the count restarted at the release");
            Assert.That(cpu.ReadData(0x54) & 0x08, Is.EqualTo(0x08), "WDRF");
            Assert.That(cpu.ReadData(0x41) & 0x08, Is.EqualTo(0x08), "WDE set while WDRF is set");
        });
    }
}
