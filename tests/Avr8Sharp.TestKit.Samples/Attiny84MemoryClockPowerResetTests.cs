using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapters 5 (Memories), 6 (System Clock and Clock Options), 7 (Power Management and Sleep
/// Modes) and 8 (System Control and Reset), on the ATtiny84 preset: the lines the second audit had read in the code only.
/// </summary>
[TestFixture]
public class Attiny84MemoryClockPowerResetTests
{
    const ushort MCUCR = 0x55, MCUSR = 0x54, WDTCSR = 0x41, CLKPR = 0x46, OSCCAL = 0x51, PRR = 0x20;
    const ushort TCCR0B = 0x53, TCNT0 = 0x52, ACSR = 0x28, ADCSRA = 0x26, USICR = 0x2D, USISR = 0x2E;

    static void Step(Cpu cpu, int cycles)
    {
        for (var i = 0; i < cycles; i++) { cpu.Cycles++; cpu.Tick(); }
    }

    // ── 5 Memories ──────────────────────────────────────────────────────────

    [TestCase("24", 1024, 0x0DF)]
    [TestCase("44", 2048, 0x15F)]
    [TestCase("84", 4096, 0x25F)]
    [Description("5.1: \"the Flash is organized as 1024/2048/4096 x 16\"; 5.2 / Figure 5-2: 32 registers, 64 I/O registers, then the internal SRAM " +
                 "from 0x0060 to 0x00DF/0x015F/0x025F")]
    public void FlashAndSramSizes(string chip, int words, int ramEnd)
    {
        var sim = chip switch { "24" => ATtinyX4Simulation.ATtiny24(), "44" => ATtinyX4Simulation.ATtiny44(), _ => ATtinyX4Simulation.ATtiny84() };
        sim.WithAsm($"ldi r16, 0xA5\nsts 0x60, r16\nsts 0x{ramEnd:X4}, r16\nlds r17, 0x60\nlds r18, 0x{ramEnd:X4}\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ProgramMemory.Length, Is.EqualTo(words));
            Assert.That(sim.Cpu.RamStart, Is.EqualTo(0x60));
            Assert.That(sim.Cpu.RamEnd, Is.EqualTo(ramEnd));
            Assert.That(sim.Cpu.Mmio.Data[17], Is.EqualTo(0xA5));
            Assert.That(sim.Cpu.Mmio.Data[18], Is.EqualTo(0xA5));
        });
    }

    [Test(Description = "5.2: \"The direct addressing reaches the entire data space\": past RAMEND there is no memory, and the emulator stops the run " +
                        "(docs/compat/index.md, \"a data address beyond the internal RAM ... stops the run with an exception\")")]
    public void DirectAddressPastTheSramStopsTheRun()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("ldi r16, 1\nsts 0x0300, r16\nbreak");
        Assert.That(() => sim.RunToBreak(), Throws.InstanceOf<Exception>());
    }

    [Test(Description = "5.1: \"The ATtiny84's Program Counter (PC) is 12 bits wide, thus addressing the 4096 Program memory locations\": an RJMP " +
                        "back from word 0 lands on word 4095")]
    public void ProgramCounterHasTwelveBits()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithProgram([0xFE, 0xCF]);      // RJMP .-4: PC + (-2) + 1
        sim.Cpu.SetProgramWord(4095, 0x9598);
        sim.RunInstructions(1);
        Assert.That(sim.Cpu.Pc, Is.EqualTo(4095u));
    }

    [Test(Description = "5.5.1/5.5.2: \"The EEPROM data bytes are addressed linearly between 0 and 128/256/512\", EEAR8 the ninth bit on the " +
                        "ATtiny84: firmware writes and reads back the last byte, 0x1FF, apart from byte 0xFF")]
    public void EepromIsAddressedLinearly()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            ldi r16, 1
            out 0x1F, r16       ; EEARH
            ldi r16, 0xFF
            out 0x1E, r16       ; EEARL
            ldi r16, 0x5A
            out 0x1D, r16
            sbi 0x1C, 2         ; EEMPE
            sbi 0x1C, 1         ; EEPE
        wait:
            sbic 0x1C, 1
            rjmp wait
            ldi r16, 0
            out 0x1F, r16
            sbi 0x1C, 0         ; EERE at 0x0FF
            in r17, 0x1D
            ldi r16, 1
            out 0x1F, r16
            sbi 0x1C, 0         ; EERE at 0x1FF
            in r18, 0x1D
            break");
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Eeprom.Backend.ReadMemory(0x1FF), Is.EqualTo(0x5A));
            Assert.That(sim.Cpu.Mmio.Data[17], Is.EqualTo(0xFF), "byte 0xFF untouched");
            Assert.That(sim.Cpu.Mmio.Data[18], Is.EqualTo(0x5A));
        });
    }

    [Test(Description = "5.3.5 EEPM = 10, write only: \"the user must ensure that the location is erased before writing ... the data must be " +
                        "considered lost\" otherwise: the emulator programs the AND of old and new (a choice, Eeprom.cs)")]
    public void WriteOnlyOverUnerasedByteAndsTheBits()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.Eeprom.Backend.WriteMemory(3, 0xF0);
        sim.WithAsm(@"
            ldi r16, 3
            out 0x1E, r16
            ldi r16, 0x3C
            out 0x1D, r16
            ldi r16, 0x20       ; EEPM = 10
            out 0x1C, r16
            sbi 0x1C, 2
            sbi 0x1C, 1
        wait:
            sbic 0x1C, 1
            rjmp wait
            break");
        sim.RunToBreak(1_000_000);
        Assert.That(sim.Eeprom.Backend.ReadMemory(3), Is.EqualTo(0x30));
    }

    // ── 6 Clock System ──────────────────────────────────────────────────────

    [Test(Description = "6 Figure 6-1 / 6.1.2 / 6.1.4 / 7.1.2: ADC Noise Reduction \"halts clkI/O, clkCPU, and clkFLASH, while allowing the other clocks " +
                        "to run\": Timer0 stands still, the ADC converts on clkADC and its interrupt wakes the CPU; \"If the ADC is enabled, a conversion starts " +
                        "automatically when this mode is entered\"")]
    public void AdcNoiseReductionStopsTheIoClockNotTheAdcClock()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            rjmp main
            .org 0x1A
            rjmp adc_isr        ; vector 13
        adc_isr:
            in r20, 0x32        ; TCNT0 at the wake-up
            ldi r21, 1
            reti
        main:
            ldi r16, 0x01
            out 0x33, r16       ; Timer0 clk/1
            ldi r16, 0x8B
            out 0x06, r16       ; ADEN, ADIE, clk/8
            ldi r16, 0x28
            out 0x35, r16       ; SE, SM = 01
            sei
            in r19, 0x32
            sleep
            break");
        sim.RunToBreak();
        var asleep = (sim.Cpu.Mmio.Data[20] - sim.Cpu.Mmio.Data[19]) & 0xFF;
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Mmio.Data[21], Is.EqualTo(1), "the conversion started by SLEEP woke the CPU");
            Assert.That(asleep, Is.LessThan(30), "Timer0 did not count the 25 x 8 cycles of the conversion");
        });
    }

    [Test(Description = "6.1.1: \"Halting the CPU clock inhibits the core from performing general operations and calculations\"; 7.1.1 Idle \"halts " +
                        "clkCPU and clkFLASH, while allowing the other clocks to run\": in idle no instruction runs and Timer0 counts on")]
    public void IdleStopsTheCpuNotTheIoClock()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("ldi r16, 0x01\nout 0x33, r16\nldi r16, 0x20\nout 0x35, r16\nsleep\nloop: inc r20\nrjmp loop");
        sim.RunCycles(300);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.IsSleeping, Is.True);
            Assert.That(sim.Cpu.Mmio.Data[20], Is.Zero, "no instruction after SLEEP");
            Assert.That(sim.Cpu.ReadData(TCNT0), Is.Not.Zero, "Timer0 counts");
        });
    }

    [TestCase((byte)0x00, 6, 14 + 6, 0)]
    [TestCase((byte)0x10, 6, 14 + 6, 512)]
    [TestCase((byte)0x20, 6, 14 + 6, 8192)]
    [TestCase((byte)0x02, 6, 14 + 6, 0)]
    [TestCase((byte)0x12, 6, 14 + 6, 512)]
    [TestCase((byte)0x22, 6, 14 + 6, 8192)]
    [TestCase((byte)0x04, 6, 14 + 6, 0)]
    [TestCase((byte)0x14, 6, 14 + 6, 512)]
    [TestCase((byte)0x24, 6, 14 + 6, 8192)]
    [TestCase((byte)0x06, 1024, 1024, 512)]
    [TestCase((byte)0x16, 1024, 1024, 8192)]
    [TestCase((byte)0x26, 32768, 32768, 8192)]
    [TestCase((byte)0x08, 258, 258 + 14, 512)]
    [TestCase((byte)0x18, 258, 258 + 14, 8192)]
    [TestCase((byte)0x28, 1024, 1024 + 14, 0)]
    [TestCase((byte)0x38, 1024, 1024 + 14, 512)]
    [TestCase((byte)0x09, 1024, 1024 + 14, 8192)]
    [TestCase((byte)0x19, 16384, 16384 + 14, 0)]
    [TestCase((byte)0x29, 16384, 16384 + 14, 512)]
    [TestCase((byte)0x39, 16384, 16384 + 14, 8192)]
    [Description("6.2 Table 6-2 (4 ms = 512, 64 ms = 8K watchdog oscillator cycles) with Table 6-3 (external clock: 6 CK; 14CK, 14CK + 4 ms, 14CK + 64 ms), " +
                 "6-5 (calibrated RC, the same), 6-6 (128 kHz, the same), 6-7 (32 kHz crystal: 1K CK 4 ms, 1K CK 64 ms, 32K CK 64 ms) and 6-10 (crystal by " +
                 "CKSEL0 and SUT: 258/258/1K/1K/1K/16K/16K/16K CK; 14CK + 4 ms, + 64 ms, 14CK, + 4 ms, + 64 ms, 14CK, + 4 ms, + 64 ms)")]
    public void StartUpAndResetTimeOutFollowTheClockTables(byte lowFuse, int startUp, int resetCk, int resetWdt)
    {
        Assert.Multiple(() =>
        {
            Assert.That(SelfProgrammingPeripheral.AttinyStartUpCycles(lowFuse, 8_000_000), Is.EqualTo(startUp), "from power-down");
            Assert.That(SelfProgrammingPeripheral.AttinyResetTimeOut(lowFuse, false), Is.EqualTo((resetCk, resetWdt)), "from reset");
        });
    }

    [TestCase((byte)0x30, 6, 14 + 6, 8192)]
    [TestCase((byte)0x32, 6, 14 + 6, 8192)]
    [TestCase((byte)0x34, 6, 14 + 6, 8192)]
    [TestCase((byte)0x36, 1024, 1024, 8192)]
    [Description("Tables 6-3, 6-5, 6-6 and 6-7: SUT1:0 = 11 is \"Reserved\"; the emulator takes the longest delay of the table for it (a choice, " +
                 "SelfProgramming.cs, TimeOutBySut)")]
    public void ReservedSutTakesTheLongestDelay(byte lowFuse, int startUp, int resetCk, int resetWdt) =>
        StartUpAndResetTimeOutFollowTheClockTables(lowFuse, startUp, resetCk, resetWdt);

    [TestCase((byte)0x02, 0)]
    [TestCase((byte)0x04, 0)]
    [TestCase((byte)0x00, 0)]
    [Description("Tables 6-5 and 6-6, note: \"If the RSTDISBL fuse is programmed, this start-up time will be increased to 14CK + 4 ms\" for the calibrated " +
                 "RC and the 128 kHz oscillator; Table 6-3 (external clock) has no such note")]
    public void RstdisblLengthensTheShortestRcTimeOut(byte lowFuse, int _)
    {
        var wdt = SelfProgrammingPeripheral.AttinyResetTimeOut(lowFuse, true).Wdt;
        Assert.That(wdt, Is.EqualTo(lowFuse == 0 ? 0 : 512));
    }

    [Test(Description = "Table 6-5 on the preset: with SUT = 01 a reset holds the chip 6 + 14 CK and 4 ms (512 cycles of the 128 kHz watchdog " +
                        "oscillator) before the first instruction; from power-down it wakes after 6 CK")]
    public void PresetResetHoldFollowsTheFuses()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = 0xD2;
        sim.WithAsm("loop: rjmp loop");
        var c = sim.Cpu.Cycles;
        sim.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Cycles - c, Is.EqualTo((ulong)(20 + 32000)));
            Assert.That(sim.Cpu.OscillatorStartUpCycles, Is.EqualTo(6));
        });
    }

    [TestCase((byte)0xE0, (byte)0x01)]
    [TestCase((byte)0xE6, (byte)0x03)]
    [TestCase((byte)0xEF, (byte)0x03)]
    [TestCase((byte)0xE2, (byte)0x00)]
    [TestCase((byte)0xE4, (byte)0x00)]
    [Description("6.2.1 \"CLKI\" for the external clock (CKSEL 0000), 6.2.4/6.2.5 XTAL1 and XTAL2 for the 32 kHz crystal (0110) and the crystal " +
                 "(1000-1111); 10.2.2 \"XTAL1: Chip clock Oscillator pin 1. Used for all chip clock sources except internal calibrated RC Oscillator\", " +
                 "\"XTAL2 ... Used as clock pin for all chip clock sources except internal calibrated RC Oscillator and external clock\": a taken pin " +
                 "is not driven by PORTB and reads 0 in PINB")]
    public void ClockSourcesTakeTheirPins(byte lowFuse, byte taken)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = lowFuse;
        sim.Cpu.WriteData(0x37, 0x03);
        sim.Cpu.WriteData(0x38, 0x03);
        Step(sim.Cpu, 3);
        Assert.That(sim.Cpu.ReadData(0x36) & 0x03, Is.EqualTo(0x03 & ~taken), "PINB");
    }

    [Test(Description = "6.2.2: \"When this Oscillator is used as the chip clock, the Watchdog Oscillator will still be used for the Watchdog Timer and for " +
                        "the Reset Time-out\": the 16 ms watchdog interrupt comes after 16 ms whatever CLKPR and OSCCAL do to the CPU clock")]
    public void WatchdogRunsOnItsOwnOscillator()
    {
        foreach (var (clkps, osccal) in new[] { (0, -1), (2, -1), (0, 0x40) })
        {
            var sim = ATtinyX4Simulation.ATtiny84();
            var cpu = sim.Cpu;
            if (clkps != 0) { cpu.WriteData(CLKPR, 0x80); cpu.WriteData(CLKPR, (byte)clkps); cpu.Cycles += 2; cpu.Tick(); } // the new division is active from the end of the cycle after the write
            if (osccal >= 0) cpu.WriteData(OSCCAL, (byte)osccal);
            sim.WithAsm("loop: rjmp loop");
            cpu.WriteData(WDTCSR, 0x40);    // WDIE, 2K cycles: 16 ms
            var t0 = cpu.Cycles;
            var hz = sim.Clock!.Frequency;
            sim.RunUntil(s => (s.Cpu.ReadData(WDTCSR) & 0x80) != 0, 1_000_000);
            var ms = (cpu.Cycles - t0) * 1000.0 / hz;
            Assert.That(ms, Is.EqualTo(16.0).Within(0.1), $"CLKPS {clkps}, OSCCAL {osccal}: {hz} Hz");
        }
    }

    [Test(Description = "6.5.1: \"The CAL7 bit determines the range of operation for the oscillator. Setting this bit to 0 gives the lowest frequency range, " +
                        "setting this bit to 1 gives the highest frequency range ... OSCCAL = 0x7F gives a higher frequency than OSCCAL = 0x80. The CAL6:0 bits " +
                        "are used to tune the frequency within the selected range. A setting of 0x00 gives the lowest frequency in that range, and a setting of " +
                        "0x7F gives the highest\"")]
    public void OsccalRangesOverlap()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        uint F(byte v) { sim.Cpu.WriteData(OSCCAL, v); return sim.Clock!.Frequency; }
        var low = Enumerable.Range(0, 128).Select(v => F((byte)v)).ToArray();
        var high = Enumerable.Range(128, 128).Select(v => F((byte)v)).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(low, Is.Ordered, "CAL6:0 within the low range");
            Assert.That(high, Is.Ordered, "CAL6:0 within the high range");
            Assert.That(low[127], Is.GreaterThan(high[0]), "0x7F above 0x80");
            Assert.That(high[127], Is.GreaterThan(low[127]), "the high range reaches higher");
            Assert.That(high[0], Is.GreaterThan(low[0]), "and starts higher");
        });
    }

    [Test(Description = "6.5.2 Table 6-11: CLKPS 0000 to 1000 divide by 1, 2, 4, 8, 16, 32, 64, 128 and 256")]
    public void ClkpsDivisionFactors()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var f = new List<uint>();
        for (var clkps = 0; clkps <= 8; clkps++)
        {
            sim.Cpu.WriteData(CLKPR, 0x80);
            sim.Cpu.WriteData(CLKPR, (byte)clkps);
            sim.Cpu.Cycles += 2; sim.Cpu.Tick(); // the new division is active from the end of the cycle after the write
            f.Add(sim.Clock!.Frequency);
        }
        Assert.That(f, Is.EqualTo(Enumerable.Range(0, 9).Select(n => 8_000_000u >> n)));
    }

    // ── 7 Power Management and Sleep Modes ──────────────────────────────────

    [TestCase(0x00, SleepMode.Idle)]
    [TestCase(0x08, SleepMode.AdcNoiseReduction)]
    [TestCase(0x10, SleepMode.PowerDown)]
    [TestCase(0x18, SleepMode.Standby)]
    [Description("7.5.1 Table 7-2: SM1:0 = 00 Idle, 01 ADC Noise Reduction, 10 Power-down, 11 Standby")]
    public void SleepModeSelect(int sm, SleepMode mode)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm($"ldi r16, 0x{0x20 | sm:X2}\nout 0x35, r16\nsleep\nloop: rjmp loop");
        sim.RunInstructions(3);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.IsSleeping, Is.True);
            Assert.That(sim.Cpu.SleepMode, Is.EqualTo(mode));
        });
    }

    [Test(Description = "7.1.4: Standby \"is identical to Power-down with the exception that the Oscillator is kept running. From Standby mode, the device " +
                        "wakes up in six clock cycles\": Timer0 stands still, an INT0 low level wakes the CPU, and the handler starts 6 + 4 cycles after the request")]
    public void StandbyIsPowerDownThatWakesInSixCycles()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            rjmp main
            rjmp isr
        isr:
            ldi r21, 1
            break
        main:
            ldi r16, 0x40
            out 0x3B, r16       ; INT0, low level
            ldi r16, 0x01
            out 0x33, r16       ; Timer0 clk/1
            ldi r16, 0x38
            out 0x35, r16       ; SE, SM = 11
            sei
            sleep
            rjmp main");
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(100);
        var tcnt = sim.Cpu.ReadData(TCNT0);
        sim.RunCycles(300);
        Assert.That(sim.Cpu.ReadData(TCNT0), Is.EqualTo(tcnt), "Timer0 stopped in standby");
        var dispatched = 0UL;
        sim.Cpu.OnInterruptDispatch += (_, _) => dispatched = sim.Cpu.Cycles;
        var request = sim.Cpu.Cycles;
        sim.PortB.SetPinValue(2, false);
        sim.RunToBreak();
        Assert.That(dispatched - request, Is.InRange(6UL + 4, 6UL + 4 + 2));
    }

    [Test(Description = "7.1 Table 7-1: the watchdog interrupt wakes the MCU from ADC Noise Reduction, where 7.1.2's list leaves it out; the table, " +
                        "with docs/peripherals/power.md (\"What each mode stops\"), is followed")]
    public void WatchdogInterruptWakesFromAdcNoiseReduction()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            rjmp main
            .org 0x08
            rjmp wdt
        wdt:
            ldi r21, 1
            reti
        main:
            ldi r16, 0x40
            out 0x21, r16       ; WDIE
            ldi r16, 0x28
            out 0x35, r16       ; SE, ADC noise reduction
            sei
            sleep
            break");
        sim.RunToBreak();
        Assert.That(sim.Cpu.Mmio.Data[21], Is.EqualTo(1));
    }

    [Test(Description = "7.1.1: \"the Analog Comparator can be powered down by setting the ACD bit in ACSR\": with ACD set a crossing sets no ACI")]
    public void AcdPowersTheComparatorDown()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.Comparator.Ain0Volts = 1;
        sim.Comparator.Ain1Volts = 2;
        cpu.WriteData(ACSR, 0x80);
        Step(cpu, 4);
        sim.Comparator.Ain0Volts = 3;
        sim.Comparator.Update();
        Step(cpu, 4);
        var off = cpu.ReadData(ACSR);
        cpu.WriteData(ACSR, 0x10);      // ACD clear, ACI cleared
        Step(cpu, 4);
        sim.Comparator.Ain0Volts = 1;
        sim.Comparator.Update();
        Step(cpu, 4);
        Assert.Multiple(() =>
        {
            Assert.That(off & 0x10, Is.Zero, "no ACI with ACD set");
            Assert.That(cpu.ReadData(ACSR) & 0x10, Is.EqualTo(0x10), "ACI with ACD clear");
        });
    }

    [Test(Description = "7.1.1 Idle: \"If the ADC is enabled, a conversion starts automatically when this mode is entered\"")]
    public void IdleStartsAnAdcConversion()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            rjmp main
            .org 0x1A
            rjmp adc_isr
        adc_isr:
            ldi r21, 1
            reti
        main:
            ldi r16, 0x8B
            out 0x06, r16       ; ADEN, ADIE, no ADSC
            ldi r16, 0x20
            out 0x35, r16       ; SE, idle
            sei
            sleep
            break");
        sim.RunToBreak();
        Assert.That(sim.Cpu.Mmio.Data[21], Is.EqualTo(1));
    }

    [Test(Description = "7.4.1: \"When the ADC is turned off and on again, the next conversion will be an extended conversion\" (25 ADC clocks, against 13)")]
    public void AdcOffAndOnGivesAnExtendedConversion()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        long Convert()
        {
            cpu.WriteData(ADCSRA, (byte)(cpu.ReadData(ADCSRA) | 0x40));
            var t = (long)cpu.Cycles;
            while ((cpu.ReadData(ADCSRA) & 0x40) != 0) Step(cpu, 1);
            return (long)cpu.Cycles - t;
        }
        cpu.WriteData(ADCSRA, 0x81);    // ADEN, clk/2
        var first = Convert();
        var second = Convert();
        cpu.WriteData(ADCSRA, 0x01);
        Step(cpu, 10);
        cpu.WriteData(ADCSRA, 0x81);
        var again = Convert();
        Assert.Multiple(() =>
        {
            Assert.That(first, Is.InRange(50, 52));
            Assert.That(second, Is.InRange(26, 28));
            Assert.That(again, Is.InRange(50, 52));
        });
    }

    [Test(Description = "7.3: \"Waking up a module, which is done by clearing the bit in PRR, puts the module in the same state as before shutdown. Module " +
                        "shutdown can be used in Idle mode and Active mode\"; 7.5.2 PRTIM0 \"When the Timer/Counter0 is enabled, operation will continue like " +
                        "before the shutdown\": Timer0 stopped by PRTIM0 keeps TCNT0 and goes on from it; in idle it then does not wake the CPU")]
    public void PrrFreezesAndResumes()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(TCCR0B, 0x01);
        Step(cpu, 50);
        cpu.WriteData(PRR, 0x04);
        var frozen = cpu.ReadData(TCNT0);
        Step(cpu, 100);
        var still = cpu.ReadData(TCNT0);
        cpu.WriteData(PRR, 0x00);
        Step(cpu, 10);
        var resumed = cpu.ReadData(TCNT0);
        Assert.Multiple(() =>
        {
            Assert.That(still, Is.EqualTo(frozen));
            Assert.That(resumed, Is.InRange(frozen + 9, frozen + 11));
        });

        var idle = ATtinyX4Simulation.ATtiny84();
        idle.WithAsm(@"
            rjmp main
            .org 0x16
            rjmp ovf            ; TIM0_OVF, vector 11
        ovf:
            ldi r21, 1
            reti
        main:
            ldi r16, 1
            out 0x39, r16       ; TOIE0
            out 0x33, r16       ; clk/1
            ldi r16, 0x04
            out 0x00, r16       ; PRTIM0
            ldi r16, 0x20
            out 0x35, r16
            sei
            sleep
            ldi r22, 1
        loop: rjmp loop");
        idle.RunCycles(2000);
        Assert.That(idle.Cpu.Mmio.Data[21] | idle.Cpu.Mmio.Data[22], Is.Zero, "no overflow wakes the idle CPU");
    }

    [Test(Description = "7.5.2 PRUSI: \"Writing a logic one to this bit shuts down the USI by stopping the clock to the module\": a USICLK strobe does not " +
                        "count while PRUSI is set")]
    public void PrusiStopsTheUsi()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(USICR, 0x02);     // software clock strobe, three-wire off
        Step(cpu, 2);
        var running = cpu.ReadData(USISR) & 0x0F;
        cpu.WriteData(PRR, 0x02);
        cpu.WriteData(USICR, 0x02);
        Step(cpu, 2);
        var stopped = cpu.Mmio.Data[USISR] & 0x0F;
        Assert.Multiple(() =>
        {
            Assert.That(running, Is.EqualTo(1), "the strobe counts");
            Assert.That(stopped, Is.EqualTo(1), "not under PRUSI");
        });
    }

    // ── 8 System Control and Reset ──────────────────────────────────────────

    [Test(Description = "8.5.1: PORF \"is set if a Power-on Reset occurs. The bit is reset only by writing a logic zero to the flag\"; EXTRF \"is set if " +
                        "an External Reset occurs\": PORF survives an external reset")]
    public void PorfIsClearedOnlyByWritingZero()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var power = sim.Cpu.ReadData(MCUSR);
        sim.Reset();
        var external = sim.Cpu.ReadData(MCUSR);
        sim.Cpu.WriteData(MCUSR, 0x02);
        var written = sim.Cpu.ReadData(MCUSR);
        Assert.Multiple(() =>
        {
            Assert.That(power, Is.EqualTo(0x01));
            Assert.That(external, Is.EqualTo(0x03));
            Assert.That(written, Is.EqualTo(0x02), "PORF cleared by its zero, EXTRF kept by its one");
        });
    }

    [Test(Description = "8.4.1.2 Safety level 2 (WDTON programmed): \"the Watchdog Timer is always enabled, and the WDE bit will always read as one. A timed " +
                        "sequence is needed when changing the Watchdog Time-out period ... The value written to the WDE bit is irrelevant\"")]
    public void SafetyLevel2()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.HighFuse = 0xCF;    // WDTON programmed
        var cpu = sim.Cpu;
        var initial = cpu.ReadData(WDTCSR);
        cpu.WriteData(WDTCSR, 0x00);
        var afterZero = cpu.ReadData(WDTCSR);
        cpu.WriteData(WDTCSR, 0x07);            // WDP without WDCE: refused
        var withoutSequence = cpu.ReadData(WDTCSR) & 0x27;
        cpu.WriteData(WDTCSR, 0x18);
        cpu.WriteData(WDTCSR, 0x01);            // WDP = 1 with WDE written 0
        var withSequence = cpu.ReadData(WDTCSR);
        Assert.Multiple(() =>
        {
            Assert.That(initial & 0x08, Is.EqualTo(0x08), "enabled from the start");
            Assert.That(afterZero & 0x08, Is.EqualTo(0x08), "WDE reads one");
            Assert.That(withoutSequence, Is.Zero, "the time-out needs the sequence");
            Assert.That(withSequence & 0x2F, Is.EqualTo(0x09), "changed, WDE still one");
            Assert.That(sim.Watchdog.Enabled, Is.True);
        });
    }

    [Test(Description = "Table 8-1: WDTON unprogrammed, safety level 1, \"How to Change Time-out: No limitations\"; 8.4.1.1 asks the timed " +
                        "sequence only for disabling, and the section WDCE's \"must also be set when changing the prescaler bits\" points to gives it " +
                        "to level 2: a WDP change of a running watchdog is taken with or without WDCE")]
    public void SafetyLevel1PrescalerChangesWithoutWdce()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(WDTCSR, 0x08);            // WDE without restriction
        cpu.WriteData(WDTCSR, 0x0F);            // WDP = 7 without WDCE
        var plain = cpu.ReadData(WDTCSR);
        cpu.WriteData(WDTCSR, 0x18);
        cpu.WriteData(WDTCSR, 0x09);
        var sequenced = cpu.ReadData(WDTCSR);
        Assert.Multiple(() =>
        {
            Assert.That(plain & 0x27, Is.EqualTo(0x07), "taken without the sequence");
            Assert.That(sequenced & 0x27, Is.EqualTo(0x01), "and within it");
        });
    }

    [TestCase(false, false, false, false)]
    [TestCase(false, true, true, false)]
    [TestCase(true, false, false, true)]
    [TestCase(true, true, true, false)]
    [Description("8.5.2 Table 8-2: WDE/WDIE 00 stopped, no action; 01 running, interrupt; 10 running, reset; 11 running, interrupt (the first time-out)")]
    public void WatchdogConfigurationTable(bool wde, bool wdie, bool interrupt, bool reset)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("rjmp main\n.org 0x08\nrjmp wdt\nwdt: ldi r21, 1\nreti\nmain: sei\nloop: rjmp loop");
        var resets = 0;
        sim.Cpu.OnPeripheralReset += () => resets++;
        sim.RunInstructions(2);
        sim.Cpu.WriteData(WDTCSR, (byte)((wde ? 0x08 : 0) | (wdie ? 0x40 : 0)));
        sim.RunMilliseconds(20);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Mmio.Data[21] == 1, Is.EqualTo(interrupt), "interrupt");
            Assert.That(resets > 0, Is.EqualTo(reset), "reset");
        });
    }
}
