using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The ATtiny85 preset against the cycle counts of chapters 6 to 8 of its datasheet (Atmel-2586Q): the CLKPR switching interval,
/// the timed sequences of CLKPR, WDTCR and MCUCR, the watchdog's time-out and reset pulse, and every start-up and reset table row,
/// each written by OUT and by STS (whose write is in its second cycle) and read by IN and by LDS (whose read is in its second
/// cycle) at the cycle before, of and after the one the text gives.
/// </summary>
[TestFixture]
public class Attiny85ClockSleepResetCycleTests
{
    // The first write lands in cycle C (an OUT in C, or an STS whose second cycle is C); `nops` NOPs follow; then the second
    // write or the read: by OUT or IN in C + nops + 1, by STS or LDS in C + nops + 2
    private static string Write(bool sts, int io, string reg) => sts ? $"sts 0x{io + 0x20:X2}, {reg}" : $"out 0x{io:X2}, {reg}";
    private static string Read(bool lds, int io, string reg) => lds ? $"lds {reg}, 0x{io + 0x20:X2}" : $"in {reg}, 0x{io:X2}";
    private static string Nops(int n) => string.Concat(Enumerable.Repeat("nop\n", n));

    private static ATtiny85Simulation RunToBreak(string asm)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(asm + "\nbreak");
        sim.RunToBreak(10_000);
        return sim;
    }

    // ── 6.5.2: CLKPCE and its four cycles ───────────────────────────────────────

    [TestCase(false, false, 4, true)]
    [TestCase(false, true, 4, true)]
    [TestCase(true, false, 4, true)]
    [TestCase(true, true, 4, true)]
    [TestCase(false, false, 5, false)]
    [TestCase(false, true, 5, false)]
    [TestCase(true, false, 5, false)]
    [TestCase(true, true, 5, false)]
    [Description("6.5.2: \"1. Write the Clock Prescaler Change Enable (CLKPCE) bit to one and all other bits in CLKPR to zero. 2. Within four " +
                 "cycles, write the desired value to CLKPS while writing a zero to CLKPCE\": CLKPCE written in C, CLKPS = 0011 in C + 4 taken, " +
                 "in C + 5 refused (\"within four cycles\" takes the second write up to the fourth cycle, docs/compat/index.md)")]
    public void Clkps_Write_In_The_Window(bool firstSts, bool secondSts, int k, bool taken)
    {
        var sim = RunToBreak($"ldi r16, 0x80\nldi r17, 0x03\n{Write(firstSts, 0x26, "r16")}\n{Nops(k - (secondSts ? 2 : 1))}" +
                             $"{Write(secondSts, 0x26, "r17")}\nnop\nnop\nnop\nnop\nnop\nin r20, 0x26");
        Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(taken ? 0x03 : 0x00));
    }

    [TestCase(false, false, 4, 0x80)]
    [TestCase(false, true, 4, 0x80)]
    [TestCase(true, false, 4, 0x80)]
    [TestCase(true, true, 4, 0x80)]
    [TestCase(false, false, 5, 0x00)]
    [TestCase(false, true, 5, 0x00)]
    [TestCase(true, false, 5, 0x00)]
    [TestCase(true, true, 5, 0x00)]
    [Description("6.5.2: \"CLKPCE is cleared by hardware four cycles after it is written\": written in C, it reads one in C + 4 and zero in C + 5")]
    public void Clkpce_Reads_One_For_Four_Cycles(bool firstSts, bool lds, int k, int expected)
    {
        var sim = RunToBreak($"ldi r16, 0x80\n{Write(firstSts, 0x26, "r16")}\n{Nops(k - (lds ? 2 : 1))}{Read(lds, 0x26, "r20")}");
        Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(expected));
    }

    // ── 8.4.1.1 / 8.5.2: WDCE and its four cycles ───────────────────────────────

    [TestCase(false, false, 4, true)]
    [TestCase(false, true, 4, true)]
    [TestCase(true, false, 4, true)]
    [TestCase(true, true, 4, true)]
    [TestCase(false, false, 5, false)]
    [TestCase(false, true, 5, false)]
    [TestCase(true, false, 5, false)]
    [TestCase(true, true, 5, false)]
    [Description("8.4.1.1: \"1. In the same operation, write a logic one to WDCE and WDE ... 2. Within the next four clock cycles, in the same " +
                 "operation, write the WDE and WDP bits as desired, but with the WDCE bit cleared\": WDE cleared by a write in C + 4, kept by " +
                 "one in C + 5 (8.5.2 WDE: \"WDE can only be cleared if the WDCE bit has logic level one\")")]
    public void Wde_Cleared_In_The_Window(bool firstSts, bool secondSts, int k, bool cleared)
    {
        var sim = RunToBreak($"out 0x34, r1\nldi r16, 0x08\nout 0x21, r16\nldi r16, 0x18\n{Write(firstSts, 0x21, "r16")}\n" +
                             $"{Nops(k - (secondSts ? 2 : 1))}{Write(secondSts, 0x21, "r1")}\nin r20, 0x21");
        Assert.That(sim.Cpu.ReadData(20) & 0x08, Is.EqualTo(cleared ? 0 : 0x08));
    }

    [TestCase(false, false, 4, 0x10)]
    [TestCase(false, true, 4, 0x10)]
    [TestCase(true, false, 4, 0x10)]
    [TestCase(true, true, 4, 0x10)]
    [TestCase(false, false, 5, 0x00)]
    [TestCase(false, true, 5, 0x00)]
    [TestCase(true, false, 5, 0x00)]
    [TestCase(true, true, 5, 0x00)]
    [Description("8.5.2 WDCE: \"Once written to one, hardware will clear this bit after four clock cycles\": written in C, it reads one in " +
                 "C + 4 and zero in C + 5")]
    public void Wdce_Reads_One_For_Four_Cycles(bool firstSts, bool lds, int k, int expected)
    {
        var sim = RunToBreak($"out 0x34, r1\nldi r16, 0x18\n{Write(firstSts, 0x21, "r16")}\n{Nops(k - (lds ? 2 : 1))}{Read(lds, 0x21, "r20")}");
        Assert.That(sim.Cpu.ReadData(20) & 0x10, Is.EqualTo(expected));
    }

    // ── 7.5.1: the BODS sequence ────────────────────────────────────────────────

    [TestCase(false, false, 4, true)]
    [TestCase(false, true, 4, true)]
    [TestCase(true, false, 4, true)]
    [TestCase(true, true, 4, true)]
    [TestCase(false, false, 5, false)]
    [TestCase(false, true, 5, false)]
    [TestCase(true, false, 5, false)]
    [TestCase(true, true, 5, false)]
    [Description("7.5.1 BODS: \"First, both BODS and BODSE must be set to one. Second, within four clock cycles, BODS must be set to one and " +
                 "BODSE must be set to zero\": the second write in C + 4 sets BODS, in C + 5 it does not")]
    public void Bods_Set_In_The_Window(bool firstSts, bool secondSts, int k, bool set)
    {
        var sim = RunToBreak($"ldi r16, 0x84\nldi r17, 0x80\n{Write(firstSts, 0x35, "r16")}\n{Nops(k - (secondSts ? 2 : 1))}" +
                             $"{Write(secondSts, 0x35, "r17")}\nin r20, 0x35");
        Assert.That(sim.Cpu.ReadData(20) & 0x80, Is.EqualTo(set ? 0x80 : 0));
    }

    [TestCase(false, false, 3, 0x80)]
    [TestCase(false, true, 3, 0x80)]
    [TestCase(true, false, 3, 0x80)]
    [TestCase(true, true, 3, 0x80)]
    [TestCase(false, false, 4, 0x00)]
    [TestCase(false, true, 4, 0x00)]
    [TestCase(true, false, 4, 0x00)]
    [TestCase(true, true, 4, 0x00)]
    [Description("7.5.1 BODS: \"The BODS bit is active three clock cycles after it is set ... The BODS bit is automatically cleared after three " +
                 "clock cycles\": set by a write in D, it reads one in D + 3 and zero in D + 4")]
    public void Bods_Reads_One_For_Three_Cycles(bool secondSts, bool lds, int k, int expected)
    {
        var sim = RunToBreak($"ldi r16, 0x84\nldi r17, 0x80\nout 0x35, r16\n{Write(secondSts, 0x35, "r17")}\n{Nops(k - (lds ? 2 : 1))}" +
                             $"{Read(lds, 0x35, "r20")}");
        Assert.That(sim.Cpu.ReadData(20) & 0x80, Is.EqualTo(expected));
    }

    // INT0 low level wakes a power-down sleep entered `after` cycles after the BODS write; the cycles from the level to the vector
    private static long BodsSleepWakeUp(int after, int mcucr = 0x30)
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.HighFuse = 0xDD;    // BODLEVEL 101: the BOD is enabled by the fuses
        sim.WithAsm($@"
            rjmp main
            reti
        .org 0x40
        main:
            ldi r16, 0x40
            out 0x3b, r16       ; GIMSK: INT0, low level
            ldi r16, 0x{mcucr:X2}
            out 0x35, r16       ; MCUCR: SE and the mode
            ldi r17, 0x{mcucr | 0x84:X2}       ; BODS, BODSE
            ldi r18, 0x{mcucr | 0x80:X2}       ; BODS
            sei
            out 0x35, r17
            out 0x35, r18
            {Nops(after - 1)}
            sleep
        loop:
            rjmp loop");
        ulong dispatched = 0;
        sim.Cpu.OnInterruptDispatch += (_, _) => { if (dispatched == 0) dispatched = sim.Cpu.Cycles; };
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(200);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "asleep");
        var low = sim.Cpu.Cycles;
        sim.PortB.SetPinValue(2, false);
        sim.RunCycles(600_000);
        Assert.That(dispatched, Is.Not.Zero, "woken");
        return (long)(dispatched - low);
    }

    [Test]
    [Description("7.5.1 BODS: \"A sleep instruction must be executed while BODS is active in order to turn off the BOD for the actual sleep mode\"; " +
                 "7.2: \"When the BOD has been disabled, the wake-up time from sleep mode will be the same as that for wakeing up from RESET\": " +
                 "BODS set in D, a SLEEP in D + 3 turns the BOD off (the wake-up takes 14CK + 64 ms more), a SLEEP in D + 4 does not")]
    public void Sleep_In_The_Third_Cycle_Of_Bods_Turns_The_Bod_Off()
    {
        var third = BodsSleepWakeUp(3);
        var fourth = BodsSleepWakeUp(4);
        Assert.That(third - fourth, Is.EqualTo(14L + 512_000));
    }

    [TestCase(0x20, TestName = "Idle")]
    [TestCase(0x28, TestName = "ADC_noise_reduction")]
    [Description("7.2: \"it is possible to save power by disabling the BOD by software in Power-Down sleep mode\"; 7.5.1: \"Writing this bit to one " +
                 "turns off BOD in Power-Down\": BODS active at the SLEEP of another mode leaves the wake-up as it is (no start-up: the clock " +
                 "source runs, Table 7-1)")]
    public void Bods_Acts_In_Power_Down_Only(int mcucr)
    {
        Assert.That(BodsSleepWakeUp(1, mcucr), Is.EqualTo(BodsSleepWakeUp(5, mcucr)));
    }

    // ── 6.3.1: the CLKPR switching interval ─────────────────────────────────────

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    [Description("6.3.1: \"From the time the CLKPS values are written, it takes between T1 + T2 and T1 + 2*T2 before the new clock frequency is " +
                 "active. In this interval, 2 active clock edges are produced\": the watchdog's 16 ms (128,000 periods of the 8 MHz clock, on its " +
                 "own oscillator) started by WDTCR in W at division by 256 (500 CPU cycles); CLKPS = 0000 written in S. From W + 1 to S + 1, " +
                 "S - W + 1 cycles of 256 periods, then one period a cycle: WDIF reads set from S + 2 + 128,000 - 256 (S - W + 1). That is the " +
                 "lower bound T1 + T2; the upper bound would put it one cycle later")]
    public void Clkpr_Switch_Is_Active_After_T1_Plus_T2(bool sts, bool lds)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm($@"
            ldi r16, 0x80
            ldi r17, 0x08
            out 0x26, r16
            out 0x26, r17       ; CLKPR /256
            ldi r16, 0x40
            out 0x21, r16       ; WDIE, 16 ms: W
            {Nops(20)}
            ldi r16, 0x80
            ldi r17, 0x00
            out 0x26, r16
            {Write(sts, 0x26, "r17")}       ; CLKPR /1: S
            {Read(lds, 0x21, "r20")}
            {Read(lds, 0x21, "r21")}
            break");
        var cpu = sim.Cpu;
        sim.RunInstructions(5);
        var w = cpu.Cycles;
        sim.RunInstructions(1 + 20 + 4);
        var s = w + 24 + (sts ? 1UL : 0UL);
        var due = s + 2 + 128_000 - 256 * (s - w + 1);
        var offset = lds ? 1UL : 0UL;
        cpu.Cycles = due - 1 - offset;
        cpu.Tick();
        sim.RunInstructions(1);
        cpu.Cycles = due - offset;
        cpu.Tick();
        sim.RunInstructions(1);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.ReadData(20) & 0x80, Is.Zero, "the cycle before");
            Assert.That(cpu.ReadData(21) & 0x80, Is.EqualTo(0x80), "the cycle of the time-out");
        });
    }

    // ── 8.4 / 8.2.4: the watchdog's time-out and its reset ──────────────────────

    [TestCase(false)]
    [TestCase(true)]
    [Description("8.4: \"The Watchdog Timer is clocked from an On-chip Oscillator which runs at 128 kHz\"; Table 8-3: 2K cycles, 16 ms. WDTCR = WDIE " +
                 "written by STS in its second cycle C: WDIF reads clear in C + 128,000 and set in C + 1 + 128,000, by IN or by LDS (the count " +
                 "starts where the write lands, docs/compat/index.md)")]
    public void Watchdog_Time_Out_From_An_Sts(bool lds)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm($"ldi r16, 0x40\nsts 0x41, r16\n{Read(lds, 0x21, "r20")}\n{Read(lds, 0x21, "r21")}\nbreak");
        var cpu = sim.Cpu;
        sim.RunInstructions(1);
        var c = cpu.Cycles + 1;
        sim.RunInstructions(1);
        var due = c + 1 + 128_000;
        var offset = lds ? 1UL : 0UL;
        cpu.Cycles = due - 1 - offset;
        cpu.Tick();
        sim.RunInstructions(1);
        cpu.Cycles = due - offset;
        cpu.Tick();
        sim.RunInstructions(1);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.ReadData(20) & 0x80, Is.Zero, "the cycle before");
            Assert.That(cpu.ReadData(21) & 0x80, Is.EqualTo(0x80), "the cycle of the time-out");
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    [Description("8.2.4: \"When the Watchdog times out, it will generate a short reset pulse of one CK cycle duration. On the falling edge of this " +
                 "pulse, the delay timer starts counting the Time-out period tTOUT\"; Table 6-7 SUT 10: 6 CK and 14CK + 64 ms. WDE written in W " +
                 "(by OUT, or by STS in its second cycle): the time-out at W + 1 + 128,000, the ports reset there, and the first instruction " +
                 "from the reset vector one CK and 6 + 14 + 512,000 cycles later")]
    public void Watchdog_Reset_Is_One_Ck_Then_The_Time_Out(bool sts)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm($"out 0x34, r1\nsbi 0x17, 0\nldi r16, 0x08\n{Write(sts, 0x21, "r16")}\nloop: rjmp loop");
        var cpu = sim.Cpu;
        sim.RunInstructions(3);
        var w = cpu.Cycles + (sts ? 1UL : 0UL);
        var passes = new List<(ulong At, AVR8Sharp.Core.Peripherals.PinState Pb0)>();
        cpu.OnPeripheralReset += () => passes.Add((cpu.EventCycle, sim.PortB.GetPinState(0)));
        sim.RunCycles(128_000 + 512_100);
        Assert.Multiple(() =>
        {
            Assert.That(passes, Has.Count.EqualTo(2));
            Assert.That(passes[0], Is.EqualTo((w + 1 + 128_000, AVR8Sharp.Core.Peripherals.PinState.Input)), "the time-out; the ports reset at once");
            Assert.That(passes[1].At, Is.EqualTo(w + 1 + 128_000 + 1 + 6 + 14 + 512_000), "the release");
        });
    }

    [Test]
    [Description("6.2.3: \"When this Oscillator is used as the chip clock, the Watchdog Oscillator will still be used for the Watchdog Timer\": " +
                 "with OSCCAL at 0x00 the CPU clock is slower, and the 16 ms of the watchdog are 16 ms of that clock")]
    public void Watchdog_Keeps_Its_Time_When_Osccal_Moves_The_Clock()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm("ldi r16, 0x00\nout 0x31, r16\nldi r16, 0x40\nout 0x21, r16\nloop: rjmp loop");
        sim.RunInstructions(4);
        var start = sim.Cpu.Cycles;
        var hz = sim.Clock!.Frequency;
        sim.RunUntil(s => (s.Cpu.ReadData(0x41) & 0x80) != 0, 1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(hz, Is.LessThan(6_000_000u), "OSCCAL 0x00 slows the clock");
            Assert.That((double)(sim.Cpu.Cycles - start), Is.EqualTo(0.016 * hz).Within(2));
        });
    }

    // ── Tables 6-3 to 6-13 by firmware: the wake-up from power-down and the reset ──

    // Cycles from an INT0 low level to its vector, the CPU asleep in power-down or awake on NOPs
    private static long Int0Response(byte lowFuse, byte highFuse, bool asleep)
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.LowFuse = lowFuse;
        sim.SelfProgramming.HighFuse = highFuse;
        sim.WithAsm($@"
            rjmp main
            reti
        .org 0x40
        main:
            ldi r16, 0x40
            out 0x3b, r16       ; GIMSK: INT0, low level
            ldi r16, 0x{(asleep ? 0x30 : 0x00):X2}
            out 0x35, r16
            sei
            sleep
            {Nops(300)}
        loop:
            rjmp loop");
        ulong dispatched = 0;
        sim.Cpu.OnInterruptDispatch += (_, _) => { if (dispatched == 0) dispatched = sim.Cpu.Cycles; };
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(100);
        Assert.That(sim.Cpu.IsSleeping, Is.EqualTo(asleep));
        var low = sim.Cpu.Cycles;
        sim.PortB.SetPinValue(2, false);
        sim.RunCycles(700_000);
        Assert.That(dispatched, Is.Not.Zero, "dispatched");
        return (long)(dispatched - low);
    }

    // The rows of Attiny85InterruptsClockAndResetTests at the board's 8 MHz, but those of the 128 kHz oscillator (CKSEL 0100): that one is
    // the watchdog oscillator (Figure 6-1), so its CK and the watchdog oscillator's cycles are the same clock, which 8 MHz contradicts
    public static IEnumerable<TestCaseData> ClockSourcesBut128kHz() =>
        ((IEnumerable<TestCaseData>)typeof(Attiny85InterruptsClockAndResetTests)
            .GetMethod("ClockSources", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, null)!)
        .Where(row => ((int)row.Arguments[0]! & 0x0f) != 4);

    [TestCaseSource(nameof(ClockSourcesBut128kHz))]
    public void Start_Up_And_Reset_Tables_By_Firmware(int low, int high, int startUp, int reset)
    {
        // 7.1: "The MCU is then halted for four cycles in addition to the start-up time"; 6.2: "When the CPU wakes up from Power-down, the
        // selected clock source is used to time the start-up"; 8.2.2: the first instruction tTOUT after the RESET pin is released
        var wakeUp = Int0Response((byte)low, (byte)high, true) - Int0Response((byte)low, (byte)high, false);
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.LowFuse = (byte)low;
        sim.SelfProgramming.HighFuse = (byte)high;
        sim.WithAsm("sbi 0x17, 0\nloop: rjmp loop");
        sim.RunInstructions(2);
        var asserted = sim.Cpu.Cycles;
        sim.Reset();
        var released = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        Assert.Multiple(() =>
        {
            Assert.That(wakeUp, Is.EqualTo(4L + startUp), "start-up from power-down, then four cycles");
            Assert.That(released - asserted, Is.EqualTo((ulong)reset), "delay from reset");
            Assert.That(sim.Cpu.ReadData(0x37) & 1, Is.EqualTo(1), "the first instruction runs at the release");
        });
    }

    // ── Table 7-1: ADC noise reduction ──────────────────────────────────────────

    public static IEnumerable<TestCaseData> AdcNoiseReductionSources()
    {
        TestCaseData C(string name, string setup, bool wakes, Action<ATtiny85Simulation>? host = null) =>
            new TestCaseData(setup, wakes, host).SetName(name);
        yield return C("Watchdog_interrupt_wakes", "ldi r16, 0x40\nout 0x21, r16", true);
        yield return C("EEPROM_ready_wakes", "ldi r16, 0x55\nout 0x1D, r16\nldi r16, 0x04\nout 0x1C, r16\nldi r16, 0x0C\nout 0x1C, r16\nsbi 0x1C, 1", true);
        yield return C("Pin_change_wakes", "ldi r16, 0x01\nout 0x15, r16\nldi r16, 0x20\nout 0x3B, r16", true, s => s.PortB.SetPinValue(0, true));
        yield return C("INT0_low_level_wakes", "ldi r16, 0x40\nout 0x3B, r16", true, s => s.PortB.SetPinValue(2, false));
        yield return C("Analog_comparator_does_not_wake", "ldi r16, 0x08\nout 0x08, r16", false, s =>
        {
            s.Comparator.Ain0Volts = 3.0;
            s.Comparator.Update();
        });
    }

    [TestCaseSource(nameof(AdcNoiseReductionSources))]
    [Description("Table 7-1, ADC Noise Reduction: INT0 (level only) and pin change, SPM/EEPROM ready, USI start condition, ADC and the watchdog " +
                 "interrupt wake the chip, \"Other I/O\" does not; 7.1.2: \"Apart form the ADC Conversion Complete interrupt, only an External " +
                 "Reset, a Watchdog Reset, a Brown-out Reset, an SPM/EEPROM ready interrupt, an external level interrupt on INT0 or a pin change " +
                 "interrupt can wake up the MCU from ADC Noise Reduction mode\" (the two statements of the table outweigh the text's list for the " +
                 "watchdog interrupt)")]
    public void Source_Wakes_From_Adc_Noise_Reduction(string setup, bool wakes, Action<ATtiny85Simulation>? host)
    {
        var sim = new ATtiny85Simulation();
        sim.Comparator.Ain0Volts = 1.0;
        sim.Comparator.Ain1Volts = 2.5;
        sim.PortB.SetPinValue(2, true);
        sim.WithAsm($@"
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
            clr r16
            out 0x3B, r16
            reti
        main:
            {setup}
            in r16, 0x35
            ori r16, 0x28
            out 0x35, r16       ; SE, ADC noise reduction
            sei
            sleep
        done:
            rjmp done");
        sim.RunCycles(100);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "asleep");
        host?.Invoke(sim);
        sim.RunCycles(300_000);
        Assert.That(sim.Cpu.ReadData(21) > 0, Is.EqualTo(wakes));
    }

    [Test]
    [Description("7.1: \"The MCU is then halted for four cycles in addition to the start-up time\"; Table 7-1: the main clock source runs in ADC " +
                 "noise reduction, so there is no start-up time: the same pin change on PB0 reaches its vector four cycles later than with the " +
                 "CPU awake")]
    public void Wake_Up_From_Adc_Noise_Reduction_Takes_Four_Cycles()
    {
        ulong AtVector(int mode)
        {
            var sim = new ATtiny85Simulation();
            sim.WithAsm($@"
                rjmp main
                rjmp main
                inc r21             ; PCINT0
                reti
            main:
                ldi r16, 0x01
                out 0x15, r16
                ldi r16, 0x20
                out 0x3B, r16
                ldi r16, 0x{mode:X2}
                out 0x35, r16
                sei
                sleep
                {Nops(50)}
                break");
            sim.PortB.SetPinValue(0, true, 60);
            sim.RunUntil(s => s.Cpu.Pc == 2, 10_000);
            return sim.Cpu.Cycles;
        }
        Assert.That((long)(AtVector(0x28) - AtVector(0x00)), Is.EqualTo(4));
    }

    [Test]
    [Description("Table 7-1: clkPCK is active in idle only; 7.1.2: ADC noise reduction \"halts clkI/O, clkCPU, and clkFLASH\": Timer/Counter1 on " +
                 "PCK/128 stands still in ADC noise reduction")]
    public void Pck_Stops_In_Adc_Noise_Reduction()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(@"
            ldi r16, 0x02
            out 0x27, r16       ; PLLCSR: PLLE
        wait:
            in r17, 0x27
            sbrs r17, 0
            rjmp wait
            ldi r16, 0x06
            out 0x27, r16       ; PCKE
            ldi r16, 0x08
            out 0x30, r16       ; TCCR1: PCK/128
            ldi r16, 0x28
            out 0x35, r16       ; SE, ADC noise reduction
        loop:
            sleep
            rjmp loop");
        sim.RunUntil(s => s.Cpu.IsSleeping, 100_000);
        sim.RunCycles(16);
        var before = sim.Cpu.ReadData(0x4F);
        sim.RunCycles(160);
        Assert.That(sim.Cpu.ReadData(0x4F) - before, Is.Zero);
    }

    // ── Lines no ledger had ─────────────────────────────────────────────────────

    [Test]
    [Description("7.3: \"Resources used by the peripheral when stopping the clock will remain occupied\": OC0A toggling on PB0 keeps the pin when " +
                 "PRTIM0 stops Timer/Counter0; a PORTB0 write does not reach the pin, and the level stays where the timer left it")]
    public void Prr_Leaves_The_Timer_Its_Pin()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(@"
            sbi 0x17, 0         ; DDRB0
            ldi r16, 10
            out 0x29, r16       ; OCR0A
            ldi r16, 0x42
            out 0x2A, r16       ; TCCR0A: COM0A0 toggle, CTC
            ldi r16, 0x01
            out 0x33, r16       ; TCCR0B: clk/1
        loop:
            rjmp loop");
        sim.RunCycles(25);
        sim.Cpu.WriteData(0x40, 0x04);          // PRR: PRTIM0
        var level = sim.PortB.GetPinState(0);
        var port = sim.Cpu.ReadData(0x38);
        sim.Cpu.WriteData(0x38, (byte)(port ^ 1));
        sim.RunCycles(100);
        Assert.That(sim.PortB.GetPinState(0), Is.EqualTo(level));
    }

    [Test]
    [Description("7.4.1: \"When the ADC is turned off and on again, the next conversion will be an extended conversion\" (25 ADC clocks, against " +
                 "13): ADC clock = clk/2")]
    public void Adc_Turned_Off_And_On_Gives_An_Extended_Conversion()
    {
        var sim = new ATtiny85Simulation();
        long Convert(byte adcsra)
        {
            var start = (long)sim.Cpu.Cycles;
            sim.Cpu.WriteData(0x26, adcsra);
            sim.RunUntil(s => (s.Cpu.ReadData(0x26) & 0x40) == 0, 10_000);
            return (long)sim.Cpu.Cycles - start;
        }
        sim.WithAsm("loop: nop\nrjmp loop");
        var first = Convert(0xC1);
        var second = Convert(0xC1);
        sim.Cpu.WriteData(0x26, 0x00);
        sim.RunCycles(10);
        var again = Convert(0xC1);
        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(50).Within(3), "first conversion");
            Assert.That(second, Is.EqualTo(26).Within(3), "normal conversion");
            Assert.That(again, Is.EqualTo(50).Within(3), "after ADEN off and on");
        });
    }

    [Test]
    [Description("8.2.3: \"When VCC increases above the trigger level (VBOT+ in Figure 8-5), the delay counter starts the MCU after the Time-out " +
                 "period tTOUT has expired\": BODLEVEL 101, the host's brown-out reset holds 6 + 14 + 512,000 cycles (Table 6-7 SUT 10)")]
    public void Brown_Out_Reset_Holds_For_The_Time_Out()
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.HighFuse = 0xDD;
        sim.WithAsm("loop: rjmp loop");
        sim.RunCycles(10);
        var at = sim.Cpu.Cycles;
        var passes = new List<ulong>();
        sim.Cpu.OnPeripheralReset += () => passes.Add(sim.Cpu.EventCycle);
        sim.Watchdog.BrownOutReset();
        sim.RunCycles(600_000);
        Assert.Multiple(() =>
        {
            Assert.That(passes, Has.Count.EqualTo(2));
            Assert.That(passes[1] - at, Is.EqualTo(6UL + 14 + 512_000));
            Assert.That(sim.Cpu.ReadData(0x54) & 0x04, Is.EqualTo(0x04), "BORF");
        });
    }

    [Test]
    [Description("7.1: \"If a reset occurs during sleep mode, the MCU wakes up and executes from the Reset Vector\"; 8.2.2: reset pulses \"will " +
                 "generate a reset, even if the clock is not running\": an external reset in power-down")]
    public void External_Reset_In_Power_Down()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm("out 0x34, r1\nldi r16, 0x30\nout 0x35, r16\nsleep\ninc r20\nloop: rjmp loop");
        sim.RunCycles(50);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        sim.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.IsSleeping, Is.False);
            Assert.That(sim.Cpu.Pc, Is.Zero);
            Assert.That(sim.Cpu.ReadData(0x54), Is.EqualTo(0x02), "EXTRF");
            Assert.That(sim.Cpu.ReadData(20), Is.Zero, "the instruction after SLEEP never ran");
        });
    }

    [Test]
    [Description("Table 7-1: in power-down \"Other I/O\" wakes nothing; 7.4.2: \"In the other sleep modes, the Analog Comparator is automatically " +
                 "disabled\": a comparator change in power-down neither wakes the chip nor sets ACI")]
    public void Comparator_Does_Not_Wake_From_Power_Down()
    {
        var sim = new ATtiny85Simulation();
        sim.Comparator.Ain0Volts = 1.0;
        sim.Comparator.Ain1Volts = 2.5;
        sim.WithAsm(@"
            rjmp main
        .org 0x0E               ; ANA_COMP, vector 7
            inc r21
            reti
        .org 0x20
        main:
            ldi r16, 0x08
            out 0x08, r16       ; ACSR: ACIE
            ldi r16, 0x30
            out 0x35, r16       ; SE, power-down
            sei
            sleep
        loop:
            rjmp loop");
        sim.RunCycles(100);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        sim.Comparator.Ain0Volts = 3.0;
        sim.Comparator.Update();
        sim.RunCycles(10_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.IsSleeping, Is.True, "asleep");
            Assert.That(sim.Cpu.ReadData(21), Is.Zero, "no interrupt");
            Assert.That(sim.Cpu.ReadData(0x28) & 0x10, Is.Zero, "ACI");
        });
    }

    [Test]
    [Description("Table 6-15 note: \"The prescaler is disabled in ATtiny15 compatibility mode and neither writing to CLKPR, nor programming the " +
                 "CKDIV8 fuse has any effect on the system clock (which will always be 1.6 MHz)\": CLKPR = /8 written by firmware, and past the " +
                 "switching interval 100 us are still 160 cycles")]
    public void Clkpr_Has_No_Effect_In_Attiny15_Mode()
    {
        var sim = new ATtiny85Simulation();
        sim.WithFrequency(1_600_000);
        sim.SelfProgramming.LowFuse = 0xE3;
        sim.WithAsm("ldi r16, 0x80\nldi r17, 3\nout 0x26, r16\nout 0x26, r17\nloop: rjmp loop");
        sim.RunInstructions(4);
        sim.RunCycles(10);
        var before = sim.Cpu.Cycles;
        sim.RunMicroseconds(100);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Clock!.Frequency, Is.EqualTo(1_600_000u));
            Assert.That(sim.Cpu.Cycles - before, Is.EqualTo(160UL));
        });
    }
}
