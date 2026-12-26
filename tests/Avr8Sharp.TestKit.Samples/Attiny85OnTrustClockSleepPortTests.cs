using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The ATtiny85 preset against the statements of chapters 6, 7, 10, 18 and 23 of its datasheet (Atmel-2586Q) that the
/// earlier ledgers took on trust from tests run on a bare CPU or on an ATmega328P configuration.
/// </summary>
[TestFixture]
public class Attiny85OnTrustClockSleepPortTests
{
    const ushort PINB = 0x36, DDRB = 0x37, PORTB = 0x38, PCMSK = 0x35, GIMSK = 0x5B, GIFR = 0x5A, MCUCR = 0x55, PRR = 0x40;
    const ushort TCNT0 = 0x52, TCNT1 = 0x4F, OSCCAL = 0x51, CLKPR = 0x46, PLLCSR = 0x47, ACSR = 0x28, USIDR = 0x2F, USICR = 0x2D;

    // One vector per word: every source but RESET jumps to isr, which counts in r21
    private static string Vectors(string main) => $@"
            rjmp main
            rjmp isr
            rjmp isr
            rjmp isr
            rjmp isr
            rjmp isr
            rjmp isr
            rjmp isr
            rjmp isr
            rjmp isr
            rjmp isr
            rjmp isr
            rjmp isr
            rjmp isr
            rjmp isr
        isr:
            inc r21
            reti
        main:
{main}";

    // ── 6.1 / 7.1: the clock domains in the sleep modes ─────────────────────────

    [TestCase(0x20, true, TestName = "Idle_leaves_both_timers_counting")]
    [TestCase(0x30, false, TestName = "Power_down_stops_both_timers")]
    [Description("6.1: \"the clocks to modules not being used can be halted by using different sleep modes\"; 6.1.1: \"Halting the CPU clock " +
                 "inhibits the core from performing general operations\"; 6.1.3: \"The Flash clock is usually active simultaneously with the CPU " +
                 "clock\"; 7.1.1: Idle \"stopping the CPU but allowing ... Timer/Counter ... to continue operating. This sleep mode basically " +
                 "halts clkCPU and clkFLASH\"; 7.1.3: power-down \"halts all generated clocks\"; Table 7-1: clkIO in idle only")]
    public void Sleep_Mode_Halts_Its_Clocks(int mcucr, bool timersRun)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm($@"
            ldi r16, 0x02
            out 0x33, r16       ; TCCR0B: clk/8
            ldi r16, 0x04
            out 0x30, r16       ; TCCR1: CK/8
            ldi r16, 0x{mcucr:X2}
            out 0x35, r16
            clr r20
        loop:
            sleep
            inc r20
            rjmp loop");
        sim.RunCycles(200);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        var t0 = sim.Cpu.ReadData(TCNT0);
        var t1 = sim.Cpu.ReadData(TCNT1);
        var pc = sim.Cpu.Pc;
        sim.RunCycles(800);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(TCNT0) - t0, Is.EqualTo(timersRun ? 100 : 0), "Timer/Counter0 on clkI/O");
            Assert.That(sim.Cpu.ReadData(TCNT1) - t1, Is.EqualTo(timersRun ? 100 : 0), "Timer/Counter1");
            Assert.That(sim.Cpu.ReadData(20), Is.Zero, "no instruction after SLEEP ran");
            Assert.That(sim.Cpu.Pc, Is.EqualTo(pc), "no instruction fetched");
        });
    }

    [TestCase(0x20, true, TestName = "Idle_leaves_PCK_running")]
    [TestCase(0x30, false, TestName = "Power_down_stops_the_PLL")]
    [Description("6.1.5: \"Both internal RC oscillator and PLL are switched off in power down and stand-by sleep modes\"; Table 7-1: clkPCK " +
                 "active in idle only. Timer/Counter1 on PCK/128 (PCKE)")]
    public void Pck_Runs_In_Idle_Only(int mcucr, bool runs)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm($@"
            ldi r16, 0x02
            out 0x27, r16       ; PLLCSR: PLLE
        wait:
            in r17, 0x27
            sbrs r17, 0
            rjmp wait           ; until PLOCK
            ldi r16, 0x06
            out 0x27, r16       ; PCKE
            ldi r16, 0x08
            out 0x30, r16       ; TCCR1: PCK/128
            ldi r16, 0x{mcucr:X2}
            out 0x35, r16
        loop:
            sleep
            rjmp loop");
        sim.RunUntil(s => s.Cpu.IsSleeping, 100_000);
        sim.RunCycles(16);
        var before = sim.Cpu.ReadData(TCNT1);
        sim.RunCycles(160);
        Assert.That(sim.Cpu.ReadData(TCNT1) - before, Is.EqualTo(runs ? 10 : 0), "64 MHz / 128 is one count in 16 CPU cycles");
    }

    // ── Table 7-1, 7.1.1: what wakes the chip from idle ─────────────────────────

    public static IEnumerable<TestCaseData> IdleWakeSources()
    {
        TestCaseData C(string name, string setup, Action<ATtiny85Simulation>? host = null) =>
            new TestCaseData(setup, host).SetName(name);
        yield return C("Timer0_overflow", "ldi r16, 0x02\nout 0x39, r16\nldi r16, 0x01\nout 0x33, r16");
        yield return C("Timer1_overflow", "ldi r16, 0x04\nout 0x39, r16\nldi r16, 0x01\nout 0x30, r16");
        yield return C("Watchdog_interrupt", "ldi r16, 0x40\nout 0x21, r16");
        yield return C("EEPROM_ready", "ldi r16, 0x55\nout 0x1D, r16\nldi r16, 0x04\nout 0x1C, r16\nldi r16, 0x02\nout 0x1C, r16\nsbi 0x1C, 3");
        yield return C("Analog_comparator", "ldi r16, 0x08\nout 0x08, r16", s =>
        {
            s.Comparator.Ain0Volts = 3.0;
            s.Comparator.Update();
        });
        yield return C("INT0_falling_edge", "ldi r16, 0x40\nout 0x3B, r16\nldi r16, 0x22\nout 0x35, r16",
            s => s.PortB.SetPinValue(2, false));
    }

    [TestCaseSource(nameof(IdleWakeSources))]
    [Description("Table 7-1: in idle every wake-up source is marked (INT0 and pin change without the level-only note, SPM/EEPROM ready, ADC, " +
                 "Other I/O, watchdog interrupt); 7.1.1: \"Idle mode enables the MCU to wake up from external triggered interrupts as well as " +
                 "internal ones like the Timer Overflow\"; \"allowing Analog Comparator, ADC, USI, Timer/Counter, Watchdog, and the interrupt " +
                 "system to continue operating\"")]
    public void Source_Wakes_From_Idle(string setup, Action<ATtiny85Simulation>? host)
    {
        var sim = new ATtiny85Simulation();
        sim.Comparator.Ain0Volts = 1.0;
        sim.Comparator.Ain1Volts = 2.5;
        sim.PortB.SetPinValue(2, true);
        sim.WithAsm(Vectors($@"
            {setup}
            in r16, 0x35
            ori r16, 0x20
            out 0x35, r16       ; SE, idle
            sei
            sleep
            break"));
        sim.RunCycles(100);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "asleep");
        host?.Invoke(sim);
        sim.RunToBreak(1_000_000);
        Assert.That(sim.Cpu.ReadData(21), Is.EqualTo(1));
    }

    // ── 7.1: entering the sleep modes ───────────────────────────────────────────

    [TestCase(0x00, false, SleepMode.Idle, TestName = "SE_clear_SLEEP_does_nothing")]
    [TestCase(0x20, true, SleepMode.Idle, TestName = "SM_00_idle")]
    [TestCase(0x28, true, SleepMode.AdcNoiseReduction, TestName = "SM_01_ADC_noise_reduction")]
    [TestCase(0x30, true, SleepMode.PowerDown, TestName = "SM_10_power_down")]
    [Description("7.1: \"To enter any of the three sleep modes, the SE bit in MCUCR must be written to logic one and a SLEEP instruction must be " +
                 "executed. The SM[1:0] bits in the MCUCR Register select which sleep mode (Idle, ADC Noise Reduction or Power-down)\"; Table 7-2")]
    public void Se_And_Sm_Select_The_Mode(int mcucr, bool sleeps, SleepMode mode)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm($@"
            ldi r16, 0x{mcucr:X2}
            out 0x35, r16
            clr r20
        loop:
            sleep
            inc r20
            rjmp loop");
        sim.RunCycles(200);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.IsSleeping, Is.EqualTo(sleeps));
            if (sleeps) Assert.That(sim.Cpu.SleepMode, Is.EqualTo(mode));
            else Assert.That(sim.Cpu.ReadData(20), Is.GreaterThan(20), "the loop kept running");
        });
    }

    // ── 7.1: the wake-up ────────────────────────────────────────────────────────

    [TestCase(0x20, 4, TestName = "Idle_four_cycles_more")]
    [TestCase(0x30, 4 + 6, TestName = "Power_down_four_cycles_and_6_CK_of_the_RC_oscillator_more")]
    [Description("7.1: \"If an enabled interrupt occurs while the MCU is in a sleep mode, the MCU wakes up. The MCU is then halted for four " +
                 "cycles in addition to the start-up time, executes the interrupt routine, and resumes execution from the instruction following " +
                 "SLEEP. The contents of the Register File and SRAM are unaltered when the device wakes up from sleep\"; 4.8.1: \"If an interrupt " +
                 "occurs when the MCU is in sleep mode, the interrupt execution response time is increased by four clock cycles. This increase " +
                 "comes in addition to the start-up time\"; Table 6-7: 6 CK from power-down with the RC oscillator. The same pin change on PB0, " +
                 "at the same cycle, reaches the vector that many cycles later than with the CPU awake on NOPs")]
    public void Wake_Up_Takes_Four_Cycles_And_The_Start_Up(int mcucr, int later)
    {
        (ulong AtVector, ATtiny85Simulation Sim) Run(int mode)
        {
            var sim = new ATtiny85Simulation();
            sim.WithAsm($@"
                rjmp main
                rjmp main
                inc r21             ; PCINT0, vector 2
                reti
            main:
                ldi r16, 0x01
                out 0x15, r16       ; PCMSK: PCINT0
                ldi r16, 0x20
                out 0x3B, r16       ; GIMSK: PCIE
                ldi r16, 0xA5
                mov r5, r16
                sts 0x0100, r16
                ldi r16, 0x{mode:X2}
                out 0x35, r16
                sei
                sleep
                inc r20
                {string.Concat(Enumerable.Repeat("nop\n", 100))}
                break");
            sim.PortB.SetPinValue(0, true, 60);
            sim.RunUntil(s => s.Cpu.Pc == 2, 10_000);
            var atVector = sim.Cpu.Cycles;
            sim.RunToBreak();
            return (atVector, sim);
        }
        var awake = Run(0x00).AtVector;
        var (asleep, sim) = Run(mcucr);
        Assert.Multiple(() =>
        {
            Assert.That((long)(asleep - awake), Is.EqualTo(later));
            Assert.That(sim.Cpu.ReadData(21), Is.EqualTo(1), "interrupt routine");
            Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(1), "the instruction after SLEEP");
            Assert.That(sim.Cpu.ReadData(5), Is.EqualTo(0xA5), "register file");
            Assert.That(sim.Cpu.ReadData(0x100), Is.EqualTo(0xA5), "SRAM");
        });
    }

    [Test]
    [Description("7.1: \"If a reset occurs during sleep mode, the MCU wakes up and executes from the Reset Vector\": a watchdog system reset " +
                 "in power-down (7.1.3 \"Only an External Reset, a Watchdog Reset ... can wake up the MCU\")")]
    public void Watchdog_Reset_During_Power_Down_Starts_At_The_Reset_Vector()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(@"
            in r16, 0x34
            sbrc r16, 3         ; MCUSR WDRF
            rjmp done
            ldi r16, 0x08
            out 0x21, r16       ; WDTCR: WDE, 16 ms
            ldi r16, 0x30
            out 0x35, r16       ; SE, power-down
            sleep
            inc r20
        done:
            break");
        sim.RunCycles(1000);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(0x54) & 0x08, Is.EqualTo(0x08), "WDRF");
            Assert.That(sim.Cpu.ReadData(20), Is.Zero, "the instruction after SLEEP never ran");
        });
    }

    [TestCase(true, TestName = "Level_held_through_the_start_up_is_served")]
    [TestCase(false, TestName = "Level_gone_before_the_end_of_the_start_up_wakes_without_interrupt")]
    [Description("7.1: \"if a level triggered interrupt is used for wake-up the changed level must be held for some time to wake up the MCU (and " +
                 "for the MCU to enter the interrupt service routine)\"; 9.2.1: \"If the level disappears before the end of the Start-up Time, the " +
                 "MCU will still wake up, but no interrupt will be generated\" and \"continue from the instruction following the SLEEP command\". " +
                 "Crystal, CKSEL 1111 SUT 11: 16K CK from power-down (Table 6-13)")]
    public void Int0_Level_Must_Last_Through_The_Start_Up(bool held)
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.LowFuse = 0xFF;
        sim.PortB.SetPinValue(2, true);
        sim.WithAsm(@"
            rjmp main
            inc r21             ; INT0
            clr r16
            out 0x3B, r16
            reti
        main:
            ldi r16, 0x40
            out 0x3B, r16       ; GIMSK: INT0, low level
            ldi r16, 0x30
            out 0x35, r16       ; SE, power-down
            sei
            sleep
            inc r20
            break");
        sim.RunCycles(200);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        sim.PortB.SetPinValue(2, false);
        sim.RunCycles(100);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "in the start-up");
        if (!held) sim.PortB.SetPinValue(2, true);
        sim.RunToBreak(100_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(21), Is.EqualTo(held ? 1 : 0), "interrupt routine");
            Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(1), "the instruction after SLEEP");
        });
    }

    // ── 7.2 / 7.5.1: BODS ───────────────────────────────────────────────────────

    [TestCase(0, true, TestName = "Second_write_in_the_next_cycle")]
    [TestCase(3, true, TestName = "Second_write_in_the_fourth_cycle")]
    [TestCase(4, false, TestName = "Second_write_in_the_fifth_cycle")]
    [Description("7.5.1 BODS: \"First, both BODS and BODSE must be set to one. Second, within four clock cycles, BODS must be set to one and " +
                 "BODSE must be set to zero. The BODS bit is active three clock cycles after it is set ... The BODS bit is automatically cleared " +
                 "after three clock cycles\"; 7.2: \"Writing to the BODS bit is controlled by a timed sequence and an enable bit\"")]
    public void Bods_Timed_Sequence(int nops, bool taken)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm($@"
            ldi r16, 0x84
            ldi r17, 0x80
            out 0x35, r16
            {string.Concat(Enumerable.Repeat("nop\n", nops))}
            out 0x35, r17
            in r18, 0x35
            in r19, 0x35
            in r20, 0x35
            in r22, 0x35
            break");
        sim.RunToBreak();
        var reads = new[] { 18, 19, 20, 22 }.Select(r => sim.Cpu.ReadData((ushort)r) & 0x80).ToArray();
        Assert.That(reads, Is.EqualTo(taken ? new[] { 0x80, 0x80, 0x80, 0 } : new[] { 0, 0, 0, 0 }));
    }

    [Test]
    [Description("7.2: \"Writing to the BODS bit is controlled by a timed sequence and an enable bit\": BODS written alone stays 0")]
    public void Bods_Without_The_Sequence_Is_Ignored()
    {
        var sim = new ATtiny85Simulation();
        sim.Cpu.WriteData(MCUCR, 0x80);
        Assert.That(sim.Cpu.ReadData(MCUCR) & 0x80, Is.Zero);
    }

    // ── 7.3 / 7.5.2: PRR ────────────────────────────────────────────────────────

    [TestCase(0x04, 0x33, 0x32, TestName = "PRTIM0")]
    [TestCase(0x08, 0x30, 0x2F, TestName = "PRTIM1")]
    [Description("7.3: \"The current state of the peripheral is frozen and the I/O registers can not be read or written ... Waking up a module, " +
                 "which is done by clearing the bit in PRR, puts the module in the same state as before shutdown\"; 7.5.2 PRTIM1/PRTIM0: " +
                 "\"When the Timer/Counter is enabled, operation will continue like before the shutdown\". The counter at CK/1 stands still for " +
                 "the 24 cycles between the two PRR writes, and a TCNT write made in between is lost")]
    public void Prr_Freezes_The_Timer(int bit, int tccr, int tcnt)
    {
        int Run(bool freeze)
        {
            var sim = new ATtiny85Simulation();
            sim.WithAsm($@"
                ldi r16, 0x01
                out 0x{tccr:X2}, r16
                ldi r16, 0x{(freeze ? bit : 0):X2}
                ldi r17, 0x55
                out 0x20, r16
                {(freeze ? $"out 0x{tcnt:X2}, r17" : "nop")}
                {string.Concat(Enumerable.Repeat("nop\n", 21))}
                clr r16
                out 0x20, r16
                {string.Concat(Enumerable.Repeat("nop\n", 8))}
                in r20, 0x{tcnt:X2}
                break");
            sim.RunToBreak();
            return sim.Cpu.ReadData(20);
        }
        var running = Run(false);
        Assert.That(Run(true), Is.EqualTo(running - 24));
    }

    // ── 6.2.3, 6.5.1, 6.5.2: OSCCAL and CLKPR ───────────────────────────────────

    [Test]
    [Description("6.2.3: \"During reset, hardware loads the pre-programmed calibration value into the OSCCAL Register\"; 6.5.1: \"A " +
                 "pre-programmed calibration value is automatically written to this register during chip reset\"")]
    public void Reset_Loads_Osccal_From_The_Calibration_Byte()
    {
        var sim = new ATtiny85Simulation();
        Assert.That(sim.Cpu.ReadData(OSCCAL), Is.EqualTo(sim.SelfProgramming.SignatureRow[1]), "at power-on");
        sim.SelfProgramming.SignatureRow[1] = 0x9C;
        sim.Cpu.WriteData(OSCCAL, 0x12);
        sim.Cpu.Reset();
        Assert.That(sim.Cpu.ReadData(OSCCAL), Is.EqualTo(0x9C));
    }

    [Test]
    [Description("6.5.1: \"The CAL7 bit determines the range of operation for the oscillator. Setting this bit to 0 gives the lowest frequency " +
                 "range, setting this bit to 1 gives the highest frequency range. The two frequency ranges are overlapping, in other words a " +
                 "setting of OSCCAL = 0x7F gives a higher frequency than OSCCAL = 0x80. The CAL[6:0] bits are used to tune the frequency within " +
                 "the selected range. A setting of 0x00 gives the lowest frequency in that range, and a setting of 0x7F gives the highest\"")]
    public void Osccal_Ranges()
    {
        var sim = new ATtiny85Simulation();
        double F(byte osccal)
        {
            sim.Cpu.WriteData(OSCCAL, osccal);
            return sim.Clock!.Frequency;
        }
        var low = new[] { F(0x00), F(0x3F), F(0x7F) };
        var high = new[] { F(0x80), F(0xC0), F(0xFF) };
        Assert.Multiple(() =>
        {
            Assert.That(low, Is.Ordered.Ascending.And.Unique, "CAL6:0 within CAL7 = 0");
            Assert.That(high, Is.Ordered.Ascending.And.Unique, "CAL6:0 within CAL7 = 1");
            Assert.That(low[0], Is.LessThan(high[0]), "0x00 lowest of the low range, below 0x80");
            Assert.That(high[2], Is.GreaterThan(low[2]), "0xFF highest");
            Assert.That(low[2], Is.GreaterThan(high[0]), "0x7F above 0x80");
        });
    }

    [TestCase(0x62, 3, 1_000_000u, TestName = "CKDIV8_programmed_CLKPS_0011")]
    [TestCase(0xE2, 0, 8_000_000u, TestName = "CKDIV8_unprogrammed_CLKPS_0000")]
    [Description("6.5.2: \"The CKDIV8 Fuse determines the initial value of the CLKPS bits. If CKDIV8 is unprogrammed, the CLKPS bits will be " +
                 "reset to \"0000\". If CKDIV8 is programmed, CLKPS bits are reset to \"0011\", giving a division factor of eight at start up ... " +
                 "Note that any value can be written to the CLKPS bits regardless of the CKDIV8 Fuse setting\"")]
    public void Ckdiv8_Sets_The_Reset_Value_Of_Clkps(int lowFuse, int clkps, uint hz)
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.LowFuse = (byte)lowFuse;
        sim.Cpu.WriteData(CLKPR, 0x80);
        sim.Cpu.WriteData(CLKPR, 0x01);
        sim.Cpu.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(CLKPR), Is.EqualTo(clkps));
            Assert.That(sim.Clock!.Frequency, Is.EqualTo(hz));
        });
        sim.Cpu.WriteData(CLKPR, 0x80);
        sim.Cpu.WriteData(CLKPR, 0x00);
        sim.Cpu.Cycles += 2; sim.Cpu.Tick(); // the new division is active from the end of the cycle after the write
        Assert.That(sim.Clock!.Frequency, Is.EqualTo(8_000_000u), "any value can be written");
    }

    [TestCase(0, TestName = "CLKPS_1")]
    [TestCase(2, TestName = "CLKPS_4")]
    [Description("6.3: \"clkI/O, clkADC, clkCPU, and clkFLASH are divided by a factor as shown in Table 6-15\": 0.1 ms is 800 >> CLKPS CPU " +
                 "cycles, and Timer/Counter0 at clk/1 and an ADC conversion (prescaler 2, first conversion 25 ADC clocks) keep their count in CPU cycles")]
    public void Clock_Prescaler_Divides_Io_And_Adc_With_The_Cpu(int clkps)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm($@"
            ldi r16, 0x80
            ldi r17, {clkps}
            out 0x26, r16
            out 0x26, r17
            ldi r16, 0x01
            out 0x33, r16       ; TCCR0B: clk/1
        loop:
            rjmp loop");
        sim.RunInstructions(6);
        var c0 = (long)sim.Cpu.Cycles;
        var t0 = sim.Cpu.ReadData(TCNT0);
        sim.RunMicroseconds(100);
        var cycles = (long)sim.Cpu.Cycles - c0;
        var counted = (byte)(sim.Cpu.ReadData(TCNT0) - t0);
        sim.Cpu.WriteData(0x26, 0xC1);   // ADCSRA: ADEN, ADSC, prescaler 2
        var start = (long)sim.Cpu.Cycles;
        sim.RunUntil(s => (s.Cpu.ReadData(0x26) & 0x40) == 0, 10_000);
        var conversion = (long)sim.Cpu.Cycles - start;
        Assert.Multiple(() =>
        {
            Assert.That(cycles, Is.EqualTo(800 >> clkps), "CPU cycles in 0.1 ms");
            Assert.That(counted, Is.EqualTo((byte)cycles), "Timer/Counter0 counts once per CPU cycle");
            Assert.That(conversion, Is.EqualTo(50).Within(2), "25 ADC clocks of 2 CPU cycles");
        });
    }

    // ── 6.4: CLKO ───────────────────────────────────────────────────────────────

    [TestCase(0xA2, TestName = "Calibrated_RC")]
    [TestCase(0xA4, TestName = "WDT_oscillator_128_kHz")]
    [TestCase(0xA1, TestName = "PLL")]
    [TestCase(0xA0, TestName = "External_clock")]
    [Description("6.4: \"To enable the output, the CKOUT Fuse has to be programmed ... the normal operation of the I/O pin will be overridden " +
                 "when the fuse is programmed. Internal RC Oscillator, WDT Oscillator, PLL, and external clock (CLKI) can be selected when the " +
                 "clock is output on CLKO\"; 10.3.1 PB4 CLKO: \"regardless of the PORTB4 and DDB4 settings\". The emulator gives the clock pin a " +
                 "fixed driven level; the input with pull-up that DDB4 = 0, PORTB4 = 1 would give is not seen")]
    public void Ckout_Drives_Pb4_With_The_Internal_And_External_Clocks(int lowFuse)
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.LowFuse = (byte)lowFuse;
        sim.Cpu.WriteData(DDRB, 0x00);
        sim.Cpu.WriteData(PORTB, 0x10);
        sim.RunCycles(4);
        Assert.That(sim.PortB.GetPinState(4), Is.EqualTo(PinState.Low).Or.EqualTo(PinState.High));
    }

    // ── 10.1, 10.2: general digital I/O ─────────────────────────────────────────

    [TestCase(0, 0, false, PinState.Input, TestName = "DD0_PORT0_tri_state")]
    [TestCase(0, 1, false, PinState.InputPullup, TestName = "DD0_PORT1_PUD0_pull_up")]
    [TestCase(0, 1, true, PinState.Input, TestName = "DD0_PORT1_PUD1_tri_state")]
    [TestCase(1, 0, false, PinState.Low, TestName = "DD1_PORT0_output_low")]
    [TestCase(1, 1, false, PinState.High, TestName = "DD1_PORT1_output_high")]
    [TestCase(1, 1, true, PinState.High, TestName = "DD1_PORT1_PUD1_output_high")]
    [Description("Table 10-1 Port Pin Configurations; 10.2.1: \"If DDxn is written logic one, Pxn is configured as an output pin ... If PORTxn " +
                 "is written logic one when the pin is configured as an input pin, the pull-up resistor is activated ... If PORTxn is written logic " +
                 "one when the pin is configured as an output pin, the port pin is driven high\"; 10.4.1 PUD (bit 6): \"the pull-ups in the " +
                 "I/O ports are disabled even if the DDxn and PORTxn Registers are configured to enable the pull-ups\"")]
    public void Port_Pin_Configurations(int ddr, int port, bool pud, PinState state)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm($@"
            ldi r16, {(pud ? 0x40 : 0)}
            out 0x35, r16
            ldi r16, {port}
            out 0x18, r16
            ldi r16, {ddr}
            out 0x17, r16
            break");
        sim.RunToBreak();
        Assert.That(sim.PortB.GetPinState(0), Is.EqualTo(state));
    }

    [Test]
    [Description("10.2.1: \"The port pins are tri-stated when reset condition becomes active, even if no clocks are running\"; 10.2.6: \"enable " +
                 "the internal pull-up. In this case, the pull-up will be disabled during reset\"; 10.4.2/10.4.3 initial value 0")]
    public void Reset_Tri_States_The_Pins()
    {
        var sim = new ATtiny85Simulation();
        sim.Cpu.WriteData(PORTB, 0x1D);
        sim.Cpu.WriteData(DDRB, 0x05);
        sim.RunCycles(2);
        Assert.That((sim.PortB.GetPinState(0), sim.PortB.GetPinState(3)), Is.EqualTo((PinState.High, PinState.InputPullup)), "before");
        sim.Cpu.Reset();
        Assert.That(Enumerable.Range(0, 5).Select(p => sim.PortB.GetPinState((byte)p)), Is.All.EqualTo(PinState.Input));
    }

    [Test]
    [Description("10.1: \"the direction of one port pin can be changed without unintentionally changing the direction of any other pin with the " +
                 "SBI and CBI instructions. The same applies when changing drive value\"; 10.2.2: \"the SBI instruction can be used to toggle one " +
                 "single bit in a port\" (on PINB, whose other bits read one)")]
    public void Sbi_And_Cbi_Change_One_Pin()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(@"
            ldi r16, 0x05
            out 0x17, r16
            ldi r16, 0x0F
            out 0x18, r16
            sbi 0x17, 1
            cbi 0x18, 2
            sbi 0x16, 0
            nop
            in r20, 0x17
            in r21, 0x18
            break");
        sim.PortB.SetPinValue(3, true);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(0x07), "DDRB");
            Assert.That(sim.Cpu.ReadData(21), Is.EqualTo(0x0A), "PORTB: bit 2 cleared, bit 0 toggled, bits 1 and 3 kept");
        });
    }

    [Test]
    [Description("10.2.4 Figure 10-3: \"a single signal transition on the pin will be delayed between 1/2 and 1 1/2 system clock period\": a " +
                 "level put on PB0 at the start of a cycle is not read by an IN in that cycle and is read by the IN of the next")]
    public void Host_Level_Reaches_Pinb_Through_The_Synchroniser()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(@"
            in r20, 0x16
            in r21, 0x16
            in r22, 0x16
            in r23, 0x16
            in r24, 0x16
            break");
        var start = sim.Cpu.Cycles;
        sim.PortB.SetPinValue(0, true, start + 2);
        sim.RunToBreak();
        Assert.That(Enumerable.Range(20, 5).Select(r => sim.Cpu.ReadData((ushort)r) & 1), Is.EqualTo(new[] { 0, 0, 0, 1, 1 }));
    }

    [Test]
    [Description("10.2.4 Figure 10-4: \"When reading back a software assigned pin value, a nop instruction must be inserted ... the delay tpd " +
                 "through the synchronizer is one system clock period\"")]
    public void Reading_Back_An_Output_Needs_A_Nop()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(@"
            ldi r16, 0x01
            out 0x17, r16
            nop
            out 0x18, r16
            in r20, 0x16
            nop
            in r21, 0x16
            break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(20) & 1, Is.Zero, "IN right after OUT");
            Assert.That(sim.Cpu.ReadData(21) & 1, Is.EqualTo(1), "after the nop");
        });
    }

    // ── 10.3.1: the alternate functions ─────────────────────────────────────────

    [TestCase(1)]
    [TestCase(3)]
    [TestCase(4)]
    [Description("10.3.1: \"PCINT1/PCINT3/PCINT4: Pin Change Interrupt source 1/3/4\"; Table 10-4/10-5 DI \"PCINTn Input\"")]
    public void Pin_Change_Source(int pin)
    {
        var sim = new ATtiny85Simulation();
        sim.Cpu.WriteData(PCMSK, (byte)(1 << pin));
        sim.Cpu.WriteData(GIMSK, 0x20);
        sim.RunCycles(4);
        sim.Cpu.WriteData(GIFR, 0x20);
        sim.PortB.SetPinValue((byte)pin, true);
        sim.RunCycles(10);
        Assert.That(sim.Cpu.ReadData(GIFR) & 0x20, Is.EqualTo(0x20));
    }

    [TestCase(0x10, PinState.High, TestName = "DDB4_set_OC1B_drives_PB4")]
    [TestCase(0x00, PinState.Input, TestName = "DDB4_clear_PB4_not_driven")]
    [Description("10.3.1 PB4 OC1B: \"The PB4 pin can serve as an external output for the Timer/Counter1 Compare Match B when configured as an " +
                 "output (DDB4 set)\"; Table 10-4 PB4: PVOE OC1B Enable, PVOV OC1B, DDOE 0. COM1B = 01 toggles OC1B on a forced match (FOC1B)")]
    public void Oc1b_On_Pb4(int ddrb, PinState state)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm($@"
            ldi r16, 0x{ddrb:X2}
            out 0x17, r16
            ldi r16, 0x10
            out 0x2C, r16       ; GTCCR: COM1B0
            nop
            nop
            nop
            ldi r16, 0x18
            out 0x2C, r16       ; FOC1B
        loop:
            rjmp loop");
        sim.RunCycles(20);      // past the input synchronisation of Timer/Counter1 (12.2)
        Assert.That(sim.PortB.GetPinState(4), Is.EqualTo(state));
    }

    [TestCase(false, TestName = "OC1A_on_PB1_inverted_on_PB0")]
    [TestCase(true, TestName = "OC1B_on_PB4_inverted_on_PB3")]
    [Description("10.3.1 PB3: \"/OC1B: Inverted Output Compare Match output ... when configured as an output (DDB3 set). The /OC1B pin is also " +
                 "the inverted output pin for the PWM mode timer function\"; PB0: \"/OC1A ... The /OC1A pin is also the inverted output pin for the " +
                 "PWM mode timer function\"; Table 12-1 COM1x = 01: \"OC1x cleared on compare match. Set when TCNT1 = $00. /OC1x set on compare " +
                 "match. Cleared when TCNT1 = $00\"; Tables 10-4/10-5 PVOE /OC1x Enable. OCR1x = 0x80, OCR1C = 0xFF, CK/1, no dead time")]
    public void Pwm_Puts_The_Inverted_Output_On_Its_Pin(bool channelB)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(channelB
            ? @"
            ldi r16, 0x18
            out 0x17, r16
            ldi r16, 0x80
            out 0x2B, r16       ; OCR1B
            ldi r16, 0x50
            out 0x2C, r16       ; GTCCR: PWM1B, COM1B0
            ldi r16, 0x01
            out 0x30, r16       ; TCCR1: CK/1
        loop:
            rjmp loop"
            : @"
            ldi r16, 0x03
            out 0x17, r16
            ldi r16, 0x80
            out 0x2E, r16       ; OCR1A
            ldi r16, 0x51
            out 0x30, r16       ; TCCR1: PWM1A, COM1A0, CK/1
        loop:
            rjmp loop");
        var (direct, inverted) = channelB ? ((byte)4, (byte)3) : ((byte)1, (byte)0);
        sim.RunUntil(s => s.Cpu.ReadData(TCNT1) is > 0x30 and < 0x50, 10_000);
        var early = (sim.PortB.GetPinState(direct), sim.PortB.GetPinState(inverted));
        sim.RunUntil(s => s.Cpu.ReadData(TCNT1) is > 0xB0 and < 0xD0, 10_000);
        var late = (sim.PortB.GetPinState(direct), sim.PortB.GetPinState(inverted));
        Assert.Multiple(() =>
        {
            Assert.That(early, Is.EqualTo((PinState.High, PinState.Low)), "before the match");
            Assert.That(late, Is.EqualTo((PinState.Low, PinState.High)), "after the match");
        });
    }

    [TestCase("ldi r16, 0x10\nout 0x2A, r16\nldi r16, 0x40\nout 0x33, r16", 1, TestName = "OC0B_on_PB1")]
    [TestCase("ldi r16, 0x40\nout 0x2A, r16\nldi r16, 0x80\nout 0x33, r16", 0, TestName = "OC0A_on_PB0")]
    [TestCase("ldi r16, 0x10\nout 0x30, r16\nnop\nnop\nnop\nldi r16, 0x04\nout 0x2C, r16", 1, TestName = "OC1A_on_PB1")]
    [Description("10.3.1 PB1 OC0B: \"The PB1 pin has to be configured as an output (DDB1 set (one)) to serve this function\"; PB0 OC0A: \"when " +
                 "configured as an output (DDB0 set (one))\"; PB1 OC1A: \"when configured as an output (DDB1 set)\"; Table 10-5 PVOE OC0B Enable + " +
                 "OC1A Enable, OC0A Enable. A toggle on a forced match (FOC) drives the pin high though PORTBn is 0")]
    public void Compare_Output_Drives_Its_Pin(string setup, int pin)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm($@"
            ldi r16, 0x03
            out 0x17, r16
            {setup}
        loop:
            rjmp loop");
        sim.RunCycles(20);      // past the input synchronisation of Timer/Counter1 (12.2)
        Assert.That(sim.PortB.GetPinState((byte)pin), Is.EqualTo(PinState.High));
    }

    [TestCase(0x80, 0x02, PinState.High, TestName = "DO_one_drives_PB1_high_over_PORTB1_0")]
    [TestCase(0x00, 0x02, PinState.Low, TestName = "DO_zero_drives_PB1_low")]
    [TestCase(0x80, 0x00, PinState.InputPullup, TestName = "DDB1_clear_PORTB1_still_enables_the_pull_up")]
    [Description("10.3.1 PB1 DO: \"Three-wire mode Data output overrides PORTB1 value and it is driven to the port when data direction bit DDB1 " +
                 "is set (one). PORTB1 still enables the pull-up, if the direction is input and PORTB1 is set (one)\"; Table 10-5 PB1 PVOE " +
                 "USI_THREE_WIRE, PVOV DO; 15.5.1: \"The output will be changed immediately when a new MSB is written as long as the latch is open\"")]
    public void Do_On_Pb1(int usidr, int ddrb, PinState state)
    {
        var sim = new ATtiny85Simulation();
        sim.Cpu.WriteData(PORTB, (byte)(ddrb == 0 ? 0x02 : 0x00));
        sim.Cpu.WriteData(DDRB, (byte)ddrb);
        sim.Cpu.WriteData(USICR, 0x10);     // three-wire, software strobe
        sim.Cpu.WriteData(USIDR, (byte)usidr);
        sim.RunCycles(4);
        Assert.That(sim.PortB.GetPinState(1), Is.EqualTo(state));
    }

    [Test]
    [Description("10.3.1 PB0 DI: \"Data Input in USI Three-wire mode\"; Table 10-5 PB0 DI \"DI/SDA/PCINT0 Input\": a software strobe (USICLK) " +
                 "shifts the level of PB0 into bit 0 of USIDR")]
    public void Di_On_Pb0()
    {
        var sim = new ATtiny85Simulation();
        sim.PortB.SetPinValue(0, true);
        sim.Cpu.WriteData(USICR, 0x10);
        sim.Cpu.WriteData(USIDR, 0x00);
        sim.RunCycles(4);
        sim.Cpu.WriteData(USICR, 0x12);     // USICLK
        sim.RunCycles(2);
        Assert.That(sim.Cpu.ReadData(USIDR), Is.EqualTo(0x01));
    }

    [Test]
    [Description("Table 10-5 PB2: PTOE = USITC; 15.5.4 USITC: \"Writing a one to this bit location toggles the USCK/SCL value either from 0 to " +
                 "1, or from 1 to 0\"")]
    public void Usitc_Toggles_Portb2()
    {
        var sim = new ATtiny85Simulation();
        sim.Cpu.WriteData(USICR, 0x01);
        Assert.That(sim.Cpu.ReadData(PORTB) & 0x04, Is.EqualTo(0x04), "toggled on");
        sim.Cpu.WriteData(USICR, 0x01);
        Assert.That(sim.Cpu.ReadData(PORTB) & 0x04, Is.Zero, "toggled off");
    }

    [TestCase(2, 0, 1, 0x80, PinState.Input, TestName = "PB2_input_PORTB2_1_no_pull_up")]
    [TestCase(2, 1, 1, 0x80, PinState.Input, TestName = "PB2_output_PORTB2_1_released")]
    [TestCase(2, 1, 0, 0x80, PinState.Low, TestName = "PB2_output_PORTB2_0_driven_low")]
    [TestCase(0, 0, 1, 0x80, PinState.Input, TestName = "PB0_input_PORTB0_1_no_pull_up")]
    [TestCase(0, 1, 1, 0x80, PinState.Input, TestName = "PB0_output_PORTB0_1_SDA_1_released")]
    [TestCase(0, 1, 1, 0x00, PinState.Low, TestName = "PB0_output_PORTB0_1_SDA_0_driven_low")]
    [TestCase(0, 1, 0, 0x80, PinState.Low, TestName = "PB0_output_PORTB0_0_driven_low")]
    [Description("Table 10-5, two-wire mode: PB2 PUOE USI_TWO_WIRE, PUOV 0, DDOE USI_TWO_WIRE, DDOV (USI_SCL_HOLD + /PORTB2) • DDB2, PVOE " +
                 "USI_TWO_WIRE • DDB2, PVOV 0; PB0 PUOE USI_TWO_WIRE, PUOV 0, DDOE USI_TWO_WIRE, DDOV (/SDA + /PORTB0) • DDB0, PVOE " +
                 "(USI_TWO_WIRE • DDB0), PVOV 0 there (OC0A and /OC1A off)")]
    public void Two_Wire_Mode_Overrides(int pin, int ddr, int port, int usidr, PinState state)
    {
        var sim = new ATtiny85Simulation();
        sim.Cpu.WriteData(USICR, 0x20);     // two-wire, software strobe
        sim.Cpu.WriteData(USIDR, (byte)usidr);
        sim.Cpu.WriteData(PORTB, (byte)(port << pin));
        sim.Cpu.WriteData(DDRB, (byte)(ddr << pin));
        sim.RunCycles(4);
        Assert.That(sim.PortB.GetPinState((byte)pin), Is.EqualTo(state));
    }

    // ── 18.4: BREAK ─────────────────────────────────────────────────────────────

    [Test]
    [Description("18.4: \"debugWIRE supports Program memory Break Points by the AVR Break instruction ... A break can be inserted manually by " +
                 "putting the BREAK instruction in the program\"; chapter 24: BREAK \"For On-chip Debug Only\". The preset hands the BREAK, with " +
                 "its address, to the debugger's hook; with no debugger attached execution goes on with the next instruction")]
    public void Break_Reaches_The_Debugger_Hook()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(@"
            nop
            break
            ldi r21, 1
        loop:
            rjmp loop");
        var hits = new List<uint>();
        sim.Cpu.OnBreakpoint += hits.Add;
        sim.RunInstructions(3);
        Assert.Multiple(() =>
        {
            Assert.That(hits, Is.EqualTo(new[] { 1u }), "word address of the BREAK");
            Assert.That(sim.Cpu.ReadData(21), Is.EqualTo(1));
        });
    }

    // ── 23, note 3: SBI and CBI on flag registers ───────────────────────────────

    [Test]
    [Description("23 Register Summary, note 3: \"Some of the Status Flags are cleared by writing a logical one to them. Note that, unlike most other " +
                 "AVRs, the CBI and SBI instructions will only operation the specified bit, and can therefore be used on registers containing such " +
                 "Status Flags\": ACI (ACSR bit 4) survives SBI and CBI on ACIE and is cleared by SBI on itself")]
    public void Sbi_And_Cbi_Leave_The_Other_Flags_Of_Acsr()
    {
        var sim = new ATtiny85Simulation();
        sim.Comparator.Ain0Volts = 1.0;
        sim.Comparator.Ain1Volts = 2.5;
        sim.RunCycles(10);
        sim.Comparator.Ain0Volts = 3.0;
        sim.Comparator.Update();
        sim.RunCycles(10);
        Assert.That(sim.Cpu.ReadData(ACSR) & 0x10, Is.EqualTo(0x10), "ACI set by the toggle");
        sim.Cpu.Pc = 0;
        sim.WithAsm(@"
            sbi 0x08, 3
            in r20, 0x08
            cbi 0x08, 3
            in r21, 0x08
            sbi 0x08, 4
            in r22, 0x08
            break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(20) & 0x18, Is.EqualTo(0x18), "SBI ACIE: ACI kept");
            Assert.That(sim.Cpu.ReadData(21) & 0x18, Is.EqualTo(0x10), "CBI ACIE: ACI kept");
            Assert.That(sim.Cpu.ReadData(22) & 0x10, Is.Zero, "SBI ACI clears it");
        });
    }
}
