using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapters 6 (System Clock), 7 (Power Management and Sleep Modes) and 8 (System Control and Reset) on the
/// ATtiny84 preset, for the ledger lines whose cited tests ran on a bare core or on another chip (fourth audit).
/// </summary>
[TestFixture]
public class Audit4Attiny84CoreClockPowerResetTests
{
    const ushort MCUCR = 0x55, MCUSR = 0x54, WDTCSR = 0x41, CLKPR = 0x46, PRR = 0x20;
    const ushort TCCR0A = 0x50, TCCR0B = 0x53, TCNT0 = 0x52, OCR0A = 0x56, TCCR1B = 0x4E, TCNT1L = 0x4C, TCNT1H = 0x4D;
    const byte WDIF = 0x80, WDIE = 0x40, WDCE = 0x10, WDE = 0x08, WDRF = 0x08;
    const int Timeout16Ms = 128_000;    // 2K cycles of the 128 kHz oscillator at 8 MHz

    static byte R(AvrTestSimulation sim, int reg) => sim.Cpu.Mmio.Data[reg];

    static void Pass(Cpu cpu, int cycles)
    {
        cpu.Cycles += (ulong)cycles;
        cpu.Tick();
    }

    // ── 6 System Clock ──────────────────────────────────────────────────────

    [Test(Description = "6.3: \"clkI/O, clkADC, clkCPU, and clkFLASH are divided by a factor as shown in Table 6-11\": with CLKPS = 0001 a millisecond " +
                        "holds 4000 CPU cycles and Timer/Counter1 at clk/1 counts 4000, and an ADC conversion takes as many CPU cycles as undivided, so " +
                        "twice the time")]
    public void PrescalerDividesTheCpuIoAndAdcClocks()
    {
        (ulong Cycles, int Tcnt1, long AdcCycles) Measure(bool divided)
        {
            var sim = ATtinyX4Simulation.ATtiny84();
            var cpu = sim.Cpu;
            sim.WithAsm("loop: rjmp loop");
            if (divided) { cpu.WriteData(CLKPR, 0x80); cpu.WriteData(CLKPR, 0x01); Pass(cpu, 2); } // the new division is active from the end of the cycle after the write
            cpu.WriteData(TCCR1B, 0x01);
            var start = cpu.Cycles;
            sim.RunMilliseconds(1);
            var cycles = cpu.Cycles - start;
            var low = cpu.ReadData(TCNT1L);
            var tcnt1 = low | cpu.ReadData(TCNT1H) << 8;
            cpu.WriteData(0x26, 0xC1);      // ADEN, ADSC, clk/2
            var t = cpu.Cycles;
            while ((cpu.ReadData(0x26) & 0x40) != 0) Pass(cpu, 1);
            return (cycles, tcnt1, (long)(cpu.Cycles - t));
        }
        var full = Measure(false);
        var half = Measure(true);
        Assert.Multiple(() =>
        {
            Assert.That(full.Cycles, Is.EqualTo(8000UL));
            Assert.That(half.Cycles, Is.EqualTo(4000UL), "clkCPU halved");
            Assert.That(half.Tcnt1, Is.InRange(3995, 4005), "clkI/O halved");
            Assert.That(full.Tcnt1, Is.InRange(7995, 8005));
            Assert.That(half.AdcCycles, Is.EqualTo(full.AdcCycles), "clkADC follows the CPU clock: twice the time");
        });
    }

    [TestCase(4, true)]
    [TestCase(5, false)]
    [Description("6.5.2: \"1. Write the Clock Prescaler Change Enable (CLKPCE) bit to one and all other bits in CLKPR to zero. 2. Within four cycles, " +
                 "write the desired value to CLKPS while writing a zero to CLKPCE\": the CLKPS write is taken four cycles after CLKPCE and not five")]
    public void ClkpsWriteWithinFourCycles(int cycles, bool taken)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(CLKPR, 0x80);
        Pass(cpu, cycles);
        cpu.WriteData(CLKPR, 0x03);
        Pass(cpu, 2); // the new division is active from the end of the cycle after the write
        Assert.Multiple(() =>
        {
            Assert.That(sim.Clock!.Frequency, Is.EqualTo(taken ? 1_000_000u : 8_000_000u));
            Assert.That(cpu.ReadData(CLKPR), Is.EqualTo(taken ? 3 : 0));
        });
    }

    [TestCase((byte)0x62, (byte)0x03)]
    [TestCase((byte)0xE2, (byte)0x00)]
    [Description("6.5.2: \"If CKDIV8 is unprogrammed, the CLKPS bits will be reset to \"0000\". If CKDIV8 is programmed, CLKPS bits are reset to " +
                 "\"0011\" ... Note that any value can be written to the CLKPS bits regardless of the CKDIV8 Fuse setting\"")]
    public void Ckdiv8SetsTheResetValueOnly(byte lowFuse, byte clkps)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = lowFuse;
        sim.WithAsm("loop: rjmp loop");
        sim.Cpu.WriteData(CLKPR, 0x80);
        sim.Cpu.WriteData(CLKPR, 0x05);
        sim.Reset();
        var afterReset = (sim.Cpu.ReadData(CLKPR), sim.Clock!.Frequency);
        sim.Cpu.WriteData(CLKPR, 0x80);
        sim.Cpu.WriteData(CLKPR, (byte)(clkps ^ 0x03));
        sim.Cpu.Cycles += 2; sim.Cpu.Tick(); // the new division is active from the end of the cycle after the write
        Assert.Multiple(() =>
        {
            Assert.That(afterReset.Item1, Is.EqualTo(clkps), "CLKPS at the reset");
            Assert.That(afterReset.Frequency, Is.EqualTo(8_000_000u >> clkps));
            Assert.That(sim.Clock.Frequency, Is.EqualTo(8_000_000u >> (clkps ^ 0x03)), "then any value");
        });
    }

    // ── 7 Power Management and Sleep Modes ──────────────────────────────────

    private static IEnumerable<TestCaseData> WakeSources()
    {
        // Mode (SM1:0), source, wakes: Table 7-1, note 1 "For INT0, only level interrupt"; 7.4.2 "In the other sleep modes, the Analog
        // Comparator is automatically disabled"
        var table = new (int Sm, string Mode, bool Level, bool Edge, bool Pcint, bool EeReady, bool Adc, bool Timer, bool? Comparator, bool Wdt)[]
        {
            (0, "Idle", true, true, true, true, true, true, true, true),
            (1, "AdcNoiseReduction", true, false, true, true, true, false, null, true),
            (2, "PowerDown", true, false, true, false, false, false, false, true),
            (3, "Standby", true, false, true, false, false, false, false, true),
        };
        foreach (var r in table)
        {
            TestCaseData T(string source, bool wakes) => new TestCaseData(r.Sm, source, wakes).SetName($"{r.Mode}_{source}_{(wakes ? "Wakes" : "Sleeps")}");
            yield return T("Int0Level", r.Level);
            yield return T("Int0Edge", r.Edge);
            yield return T("PinChange", r.Pcint);
            yield return T("EepromReady", r.EeReady);
            yield return T("Adc", r.Adc);
            yield return T("Timer0Overflow", r.Timer);
            if (r.Comparator is { } c) yield return T("AnalogComparator", c);
            yield return T("Watchdog", r.Wdt);
        }
    }

    [TestCaseSource(nameof(WakeSources))]
    [Description("7.1 Table 7-1: wake-up sources: Idle \"INT0 and Pin Change\", \"SPM/EEPROM Ready Interrupt\", \"ADC Interrupt\", \"Other I/O\", " +
                 "\"Watchdog Interrupt\"; ADC Noise Reduction INT0 (level only) and pin change, SPM/EEPROM ready, ADC, watchdog; Power-down and " +
                 "Stand-by INT0 (level only) and pin change, watchdog; 7.1.1 Idle keeps \"Analog Comparator, ADC, Timer/Counter, Watchdog, and the " +
                 "interrupt system\" running; 7.1.3 \"Only an External Reset, a Watchdog Reset, a Brown-out Reset, an external level interrupt on " +
                 "INT0, or a pin change interrupt can wake up the MCU\"")]
    public void WakeUpSourcesFollowTable71(int sm, string source, bool wakes)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.WithAsm("rjmp main\n" + string.Concat(Enumerable.Repeat("rjmp isr\n", 16)) + "isr: ldi r21, 1\nreti\nmain: sei\nsleep\nloop: rjmp loop");
        var mcucr = (byte)(0x20 | sm << 3);
        Action? stimulus = null;
        switch (source)
        {
            case "Int0Level":
                sim.PortB.SetPinValue(2, true);
                cpu.WriteData(0x5B, 0x40);
                stimulus = () => sim.PortB.SetPinValue(2, false);
                break;
            case "Int0Edge":
                mcucr |= 0x03;
                sim.PortB.SetPinValue(2, false);
                cpu.WriteData(0x5B, 0x40);
                stimulus = () => sim.PortB.SetPinValue(2, true);
                break;
            case "PinChange":
                sim.PortA.SetPinValue(0, false);
                cpu.WriteData(0x32, 0x01);
                cpu.WriteData(0x5B, 0x10);
                stimulus = () => sim.PortA.SetPinValue(0, true);
                break;
            case "EepromReady":
                cpu.WriteData(0x3C, 0x08);
                break;
            case "Adc":
                cpu.WriteData(0x26, 0x8B);      // ADEN, ADIE, clk/8: the conversion starts with the sleep
                break;
            case "Timer0Overflow":
                cpu.WriteData(0x59, 0x01);
                cpu.WriteData(TCCR0B, 0x01);
                break;
            case "AnalogComparator":
                sim.Comparator.Ain0Volts = 1;
                sim.Comparator.Ain1Volts = 2;
                cpu.WriteData(0x28, 0x08);      // ACIE
                stimulus = () => { sim.Comparator.Ain0Volts = 3; sim.Comparator.Update(); };
                break;
            case "Watchdog":
                cpu.WriteData(WDTCSR, WDIE);
                break;
        }
        cpu.WriteData(MCUCR, mcucr);
        sim.RunCycles(100);
        Assert.That(cpu.IsSleeping || wakes, Is.True, "asleep before the stimulus");
        stimulus?.Invoke();
        sim.RunCycles(Timeout16Ms + 10_000);
        Assert.That(R(sim, 21) == 1, Is.EqualTo(wakes));
    }

    [Test(Description = "7.1: \"To enter any of the three sleep modes, the SE bit in MCUCR must be written to logic one and a SLEEP instruction must be " +
                        "executed\"; 7.5.1 SE: \"The SE bit must be written to logic one to make the MCU enter the sleep mode when the SLEEP instruction is " +
                        "executed\": with SE clear SLEEP goes on to the next instruction")]
    public void SleepWithoutSeDoesNotSleep()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("ldi r16, 0x10\nout 0x35, r16\nsleep\nldi r20, 1\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.IsSleeping, Is.False);
            Assert.That(R(sim, 20), Is.EqualTo(1));
        });
    }

    [Test(Description = "7.1: \"The contents of the Register File and SRAM are unaltered when the device wakes up from sleep. If a reset occurs during " +
                        "sleep mode, the MCU wakes up and executes from the Reset Vector\"")]
    public void SleepKeepsRegistersAndAResetWakesToTheVector()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            rjmp main
            rjmp isr
        isr:
            out 0x3B, r1
            reti
        main:
            inc r23             ; counts the starts from the reset vector
            ldi r17, 0xA5
            sts 0x0150, r17
            ldi r16, 0x40
            out 0x3B, r16
            ldi r16, 0x30
            out 0x35, r16       ; power-down
            sei
            sleep
            lds r18, 0x0150
            mov r19, r17
            break");
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(200);
        sim.PortB.SetPinValue(2, false);
        sim.RunToBreak();
        var kept = (R(sim, 18), R(sim, 19));

        var reset = ATtinyX4Simulation.ATtiny84();
        reset.WithAsm("rjmp main\nmain: ldi r16, 0x30\nout 0x35, r16\nsleep\nloop: rjmp loop");
        reset.RunCycles(200);
        var asleep = reset.Cpu.IsSleeping;
        reset.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(kept, Is.EqualTo(((byte)0xA5, (byte)0xA5)), "SRAM and register after the wake-up");
            Assert.That(asleep, Is.True);
            Assert.That(reset.Cpu.IsSleeping, Is.False, "the reset wakes the MCU");
            Assert.That(reset.Cpu.Pc, Is.Zero, "at the reset vector");
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    [Description("7.1: \"if a level triggered interrupt is used for wake-up the changed level must be held for some time to wake up the MCU (and for the " +
                 "MCU to enter the interrupt service routine)\"; 9.3.1 (to which 7.1 sends): \"If the level disappears before the end of the Start-up " +
                 "Time, the MCU will still wake up, but no interrupt will be generated\". Power-down on a crystal with a 16K CK start-up")]
    public void LevelMustBeHeldThroughTheStartUp(bool held)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = 0xF9;
        sim.WithAsm(@"
            rjmp main
            rjmp isr
        isr:
            ldi r21, 1
            out 0x3B, r1
            reti
        main:
            ldi r16, 0x40
            out 0x3B, r16
            ldi r16, 0x30
            out 0x35, r16
            sei
            sleep
            ldi r22, 1
        loop:
            rjmp loop");
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(100);
        sim.PortB.SetPinValue(2, false);
        sim.RunCycles(10);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "in the start-up time");
        if (!held) sim.PortB.SetPinValue(2, true);
        sim.RunCycles(20_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.IsSleeping, Is.False, "awake either way");
            Assert.That(R(sim, 21), Is.EqualTo(held ? 1 : 0), "the interrupt only with the level held");
            Assert.That(R(sim, 22), Is.EqualTo(1));
        });
    }

    [Test(Description = "7.2: \"The default setting is zero ... Writing to the BODS bit is controlled by a timed sequence and an enable bit\"; 7.5.1 " +
                        "BODS: \"First, both BODS and BODSE must be set to one. Second, within four clock cycles, BODS must be set to one and BODSE must be " +
                        "set to zero. The BODS bit is active three clock cycles after it is set ... The BODS bit is automatically cleared after three clock " +
                        "cycles\"; BODSE \"enables setting of BODS control bit\"")]
    public void BodsNeedsItsTimedSequence()
    {
        var cpu = ATtinyX4Simulation.ATtiny84().Cpu;
        var initial = cpu.ReadData(MCUCR);
        cpu.WriteData(MCUCR, 0x80);
        var alone = cpu.ReadData(MCUCR) & 0x80;
        cpu.WriteData(MCUCR, 0x84);
        Pass(cpu, 4);
        cpu.WriteData(MCUCR, 0x80);
        var set = cpu.ReadData(MCUCR) & 0x84;
        Pass(cpu, 3);
        var third = cpu.ReadData(MCUCR) & 0x80;
        Pass(cpu, 1);
        var cleared = cpu.ReadData(MCUCR) & 0x80;
        cpu.WriteData(MCUCR, 0x84);
        Pass(cpu, 5);
        cpu.WriteData(MCUCR, 0x80);
        var late = cpu.ReadData(MCUCR) & 0x80;
        Assert.Multiple(() =>
        {
            Assert.That(initial, Is.Zero);
            Assert.That(alone, Is.Zero, "BODS without BODSE");
            Assert.That(set, Is.EqualTo(0x80), "BODS within four cycles, BODSE cleared");
            Assert.That(third, Is.EqualTo(0x80), "through the third cycle");
            Assert.That(cleared, Is.Zero, "cleared after three cycles");
            Assert.That(late, Is.Zero, "five cycles after BODSE: refused");
        });
    }

    [Test(Description = "7.3: \"The current state of the peripheral is frozen and the I/O registers can not be read or written\": with PRTIM0 set, " +
                        "writes to TCNT0 and TCCR0A change nothing")]
    public void PrrRefusesTheTimerRegisterWrites()
    {
        var cpu = ATtinyX4Simulation.ATtiny84().Cpu;
        cpu.WriteData(TCNT0, 0x12);
        cpu.WriteData(PRR, 0x04);
        cpu.WriteData(TCNT0, 0x55);
        cpu.WriteData(TCCR0A, 0x42);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.Mmio.Data[TCNT0], Is.EqualTo(0x12));
            Assert.That(cpu.Mmio.Data[TCCR0A], Is.Zero);
        });
    }

    [Test(Description = "7.3: \"Resources used by the peripheral when stopping the clock will remain occupied\": OC0A keeps PB2 high under PRTIM0, " +
                        "whatever PORTB and TCCR0A are then written")]
    public void PrrLeavesTheOutputOccupied()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(0x37, 0x04);          // DDRB: PB2 output
        cpu.WriteData(OCR0A, 10);
        cpu.WriteData(TCCR0A, 0xC0);        // set OC0A on compare match
        cpu.WriteData(TCCR0B, 0x01);
        sim.RunCycles(50);
        var before = sim.PortB.GetPinState(2);
        cpu.WriteData(PRR, 0x04);
        cpu.WriteData(TCCR0A, 0x00);
        cpu.WriteData(0x38, 0x00);
        sim.RunCycles(50);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo(PinState.High));
            Assert.That(sim.PortB.GetPinState(2), Is.EqualTo(PinState.High), "OC0A still drives PB2");
        });
    }

    [Test(Description = "7.5.2 PRTIM1: \"Writing a logic one to this bit shuts down the Timer/Counter1 module. When the Timer/Counter1 is enabled, " +
                        "operation will continue like before the shutdown\"")]
    public void Prtim1FreezesAndResumesTimer1()
    {
        var cpu = ATtinyX4Simulation.ATtiny84().Cpu;
        int Tcnt1() { var l = cpu.ReadData(TCNT1L); return l | cpu.ReadData(TCNT1H) << 8; }
        cpu.WriteData(TCCR1B, 0x01);
        Pass(cpu, 50);
        cpu.WriteData(PRR, 0x08);
        var frozen = Tcnt1();
        Pass(cpu, 100);
        var still = Tcnt1();
        cpu.WriteData(PRR, 0x00);
        Pass(cpu, 10);
        Assert.Multiple(() =>
        {
            Assert.That(still, Is.EqualTo(frozen));
            Assert.That(Tcnt1(), Is.InRange(frozen + 9, frozen + 11));
        });
    }

    // ── 8 System Control and Reset ──────────────────────────────────────────

    [Test(Description = "8.1: \"The I/O ports of the AVR are immediately reset to their initial state when a reset source goes active\": PA0, driven " +
                        "high, is released at the cycle of the reset, before the reset time-out")]
    public void PortsResetWhenTheResetGoesActive()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("loop: rjmp loop");
        sim.Cpu.WriteData(0x3A, 0x01);
        sim.Cpu.WriteData(0x3B, 0x01);
        var changes = new List<(ulong Cycle, byte Value)>();
        sim.PortA.AddListener((value, _) => changes.Add((sim.Cpu.Cycles, value)));
        var resetAt = sim.Cpu.Cycles;
        sim.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(changes, Is.Not.Empty);
            Assert.That(changes[0], Is.EqualTo((resetAt, (byte)0)), "released at the reset");
            Assert.That(sim.Cpu.Cycles - resetAt, Is.GreaterThan(500_000UL), "the time-out came after");
            Assert.That(sim.PortA.GetPinState(0), Is.Not.EqualTo(PinState.High));
        });
    }

    [Test(Description = "8.2: \"Brown-out Reset. The MCU is reset when the supply voltage VCC is below the Brown-out Reset threshold\"; 8.5.1 BORF: " +
                        "\"This bit is set if a Brown-out Reset occurs. The bit is reset by a Power-on Reset, or by writing a logic zero to the flag\" (the " +
                        "host says when the supply fell, Watchdog.BrownOutReset)")]
    public void BrownOutResetSetsBorf()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("loop: rjmp loop");
        sim.Cpu.WriteData(MCUSR, 0);
        sim.Watchdog.BrownOutReset();
        var after = sim.Cpu.ReadData(MCUSR);
        sim.Cpu.WriteData(MCUSR, 0);
        Assert.Multiple(() =>
        {
            Assert.That(after, Is.EqualTo(0x04), "BORF");
            Assert.That(sim.Cpu.Pc, Is.Zero);
            Assert.That(sim.Cpu.ReadData(MCUSR), Is.Zero, "cleared by its zero");
        });
    }

    [Test(Description = "8.2.4: \"When the Watchdog times out, it will generate a short reset pulse of one CK cycle duration. On the falling edge of " +
                        "this pulse, the delay timer starts counting the Time-out period tTOUT\" (Figure 8-6); 8.4: \"If the reset period expires without " +
                        "another Watchdog Reset, the ATtiny24/44/84 resets and executes from the Reset Vector\", \"The Watchdog Timer is also reset when ... " +
                        "a Chip Reset occurs\"; 8.5.1 WDRF \"set if a Watchdog Reset occurs ... reset by a Power-on Reset, or by writing a logic zero\". " +
                        "SUT = 01: tTOUT = 14 + 6 CK and 4 ms, as an external reset holds")]
    public void WatchdogResetPulseThenTimeOut()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.SelfProgramming.LowFuse = 0xD2;
        sim.WithAsm("loop: rjmp loop");
        var c = cpu.Cycles;
        sim.Reset();
        var tTout = cpu.Cycles - c;
        cpu.WriteData(MCUSR, 0);
        var passes = new List<(ulong Cycle, bool InReset, uint Pc)>();
        cpu.OnPeripheralReset += () => passes.Add((cpu.Cycles, cpu.InReset, cpu.Pc));
        cpu.WriteData(WDTCSR, WDE);         // 16 ms, reset mode
        var enabledAt = cpu.Cycles;
        while (passes.Count < 2) sim.RunCycles(363);
        var resetAt = passes[0].Cycle;
        var releasedAt = passes[1].Cycle;
        var wdrf = cpu.ReadData(MCUSR);
        var pcAtRelease = cpu.Pc;
        while (passes.Count < 3) sim.RunCycles(363);
        var next = passes[2].Cycle;
        cpu.WriteData(MCUSR, 0);
        Assert.Multiple(() =>
        {
            Assert.That(tTout, Is.EqualTo(20UL + 32_000), "the external reset's hold");
            Assert.That((double)(resetAt - enabledAt), Is.EqualTo(Timeout16Ms).Within(4), "the time-out");
            Assert.That(wdrf, Is.EqualTo(WDRF), "WDRF");
            Assert.That(pcAtRelease, Is.Zero, "from the reset vector");
            Assert.That((double)(next - releasedAt), Is.EqualTo(Timeout16Ms).Within(4), "the count restarted with the chip reset");
            Assert.That(cpu.ReadData(MCUSR), Is.Zero, "WDRF cleared by its zero");
        });
    }

    [Test(Description = "8.4.1.1: \"the Watchdog Timer is initially disabled, but can be enabled by writing the WDE bit to one without any restriction. " +
                        "A timed sequence is needed when disabling an enabled Watchdog Timer ... 1. In the same operation, write a logic one to WDCE and " +
                        "WDE ... 2. Within the next four clock cycles, in the same operation, write the WDE and WDP bits as desired, but with the WDCE bit " +
                        "cleared\"; 8.5.2 WDE \"can only be cleared if the WDCE bit has logic level one\"")]
    public void Level1EnablesFreelyAndDisablesBySequence()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(WDTCSR, WDE);
        var enabled = (cpu.ReadData(WDTCSR), sim.Watchdog.Enabled);
        cpu.WriteData(WDTCSR, 0);
        var plain = cpu.ReadData(WDTCSR) & WDE;
        cpu.WriteData(WDTCSR, WDCE | WDE);
        Pass(cpu, 5);
        cpu.WriteData(WDTCSR, 0);
        var late = cpu.ReadData(WDTCSR) & WDE;
        cpu.WriteData(WDTCSR, WDCE | WDE);
        Pass(cpu, 4);
        cpu.WriteData(WDTCSR, 0);
        Assert.Multiple(() =>
        {
            Assert.That(enabled, Is.EqualTo(((byte)WDE, true)), "WDE written without restriction");
            Assert.That(plain, Is.EqualTo(WDE), "a plain zero does not clear it");
            Assert.That(late, Is.EqualTo(WDE), "five cycles after WDCE: refused");
            Assert.That(cpu.ReadData(WDTCSR) & WDE, Is.Zero, "four cycles after WDCE: cleared");
            Assert.That(sim.Watchdog.Enabled, Is.False);
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    [Description("8.4.2 code example WDT_off: \"wdr ; ldi r16, (0<<WDRF) ; out MCUSR, r16 ; in r16, WDTCSR ; ori r16, (1<<WDCE)|(1<<WDE) ; out WDTCSR, " +
                 "r16 ; ldi r16, (0<<WDE) ; out WDTCSR, r16\"; 8.5.2: \"In safety level 1, WDE is overridden by WDRF in MCUSR ... To clear WDE, WDRF " +
                 "must be cleared before disabling the Watchdog\": after a watchdog reset the example turns the watchdog off; without its MCUSR " +
                 "write WDE stays set and the chip keeps resetting")]
    public void WdtOffExampleAfterAWatchdogReset(bool clearWdrf)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = 0xC2;     // SUT = 00: a short reset hold
        sim.WithAsm($@"
            in r16, 0x34
            sbrs r16, 3
            rjmp arm
            wdr
            ldi r16, 0
            {(clearWdrf ? "out 0x34, r16" : "nop")}
            in r16, 0x21
            ori r16, 0x18
            out 0x21, r16
            ldi r16, 0
            out 0x21, r16
            in r20, 0x21
        done:
            rjmp done
        arm:
            ldi r16, 0x08
            out 0x21, r16       ; WDE: 16 ms, reset mode
        loop:
            rjmp loop");
        var passes = 0;     // two per reset: at the assertion and at the release
        sim.Cpu.OnPeripheralReset += () => passes++;
        sim.RunMilliseconds(20);
        var first = passes / 2;
        sim.RunMilliseconds(40);
        var resets = passes / 2;
        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(1), "the armed watchdog reset the chip");
            Assert.That(R(sim, 20) & WDE, Is.EqualTo(clearWdrf ? 0 : WDE));
            Assert.That(resets, Is.EqualTo(clearWdrf ? 1 : 3), clearWdrf ? "off" : "WDRF keeps WDE set");
        });
    }

    [Test(Description = "8.5.2 WDIF: \"This bit is set when a time-out occurs in the Watchdog Timer and the Watchdog Timer is configured for interrupt. " +
                        "WDIF is cleared by hardware when executing the corresponding interrupt handling vector. Alternatively, WDIF is cleared by writing " +
                        "a logic one to the flag\"")]
    public void WdifSetByTimeOutClearedByVectorOrOne()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.WithAsm("rjmp main\n.org 0x08\nrjmp wdt\nwdt: inc r20\nin r21, 0x21\nreti\nmain:\nloop: rjmp loop");
        cpu.WriteData(WDTCSR, WDIE);
        sim.RunCycles(Timeout16Ms + 100);
        var set = cpu.ReadData(WDTCSR);
        cpu.WriteData(WDTCSR, WDIF | WDIE);
        var byOne = cpu.ReadData(WDTCSR);
        cpu.WriteData(0x5F, 0x80);          // I
        sim.RunCycles(Timeout16Ms + 100);
        Assert.Multiple(() =>
        {
            Assert.That(set & (WDIF | WDIE), Is.EqualTo(WDIF | WDIE), "set at the time-out, I clear: no vector");
            Assert.That(byOne & (WDIF | WDIE), Is.EqualTo(WDIE), "cleared by a one");
            Assert.That(R(sim, 20), Is.EqualTo(1), "the vector ran");
            Assert.That(R(sim, 21) & WDIF, Is.Zero, "cleared by the vector");
        });
    }

    [Test(Description = "8.5.2 WDIE: \"If WDE is set, WDIE is automatically cleared by hardware when a time-out occurs ... After the WDIE bit is cleared, " +
                        "the next time-out will generate a reset\"")]
    public void WdeAndWdieInterruptOnceThenReset()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.WithAsm("rjmp main\n.org 0x08\nrjmp wdt\nwdt: inc r20\nreti\nmain: sei\nloop: rjmp loop");
        sim.SelfProgramming.LowFuse = 0xC2;     // SUT = 00: a short reset hold
        var passes = 0;     // two per reset: at the assertion and at the release
        cpu.OnPeripheralReset += () => passes++;
        sim.RunInstructions(2);
        cpu.WriteData(MCUSR, 0);
        cpu.WriteData(WDTCSR, WDE | WDIE);
        sim.RunCycles(Timeout16Ms + 100);
        var afterFirst = (R(sim, 20), cpu.ReadData(WDTCSR) & WDIE, passes / 2);
        sim.RunCycles(Timeout16Ms);
        var resets = passes / 2;
        Assert.Multiple(() =>
        {
            Assert.That(afterFirst, Is.EqualTo(((byte)1, 0, 0)), "first time-out: the interrupt, WDIE cleared, no reset");
            Assert.That(resets, Is.EqualTo(1), "the next one resets");
            Assert.That(cpu.ReadData(MCUSR) & WDRF, Is.EqualTo(WDRF));
        });
    }

    [Test(Description = "8.4: \"Ten different clock cycle periods can be selected\"; 8.5.2 Table 8-3: WDP3:0 0000 to 1001 = 2K, 4K, 8K, 16K, 32K, 64K, " +
                        "128K, 256K, 512K, 1024K cycles of the 128 kHz oscillator; WDP3 is bit 5: the interrupt comes at that count and not one cycle before")]
    public void TenPrescalerPeriods([Range(0, 9)] int wdp)
    {
        var cpu = ATtinyX4Simulation.ATtiny84().Cpu;
        cpu.Pc = 0x20;
        cpu.WriteData(WDTCSR, WDCE | WDE);
        cpu.WriteData(WDTCSR, (byte)(WDIE | (wdp & 8) << 2 | wdp & 7));
        var period = Timeout16Ms << wdp;
        Pass(cpu, period - 1);
        var before = cpu.ReadData(WDTCSR) & WDIF;
        Pass(cpu, 1);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero);
            Assert.That(cpu.ReadData(WDTCSR) & WDIF, Is.EqualTo(WDIF));
        });
    }
}
