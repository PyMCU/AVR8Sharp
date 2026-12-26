using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q-AVR-02/2014) on the Mega preset: the wake-up from each sleep mode by each source of Table 11-1,
/// to the cycle. 11.1: "If an enabled interrupt occurs while the MCU is in a sleep mode, the MCU wakes up. The MCU is
/// then halted for four cycles in addition to the start-up time, executes the interrupt routine"; 7.8.1: "The
/// interrupt execution response for all the enabled AVR interrupts is five clock cycles minimum. After five clock
/// cycles the program vector address for the actual interrupt handling routine is executed". So for an interrupt that
/// occurs in cycle t (a level or a flag in effect from the start of t) the vector's first instruction starts in
/// t + S + 4 + 5, with S none for idle and ADC noise reduction, the "Start-up Time from Power-down and Power-save" of
/// the clock fuses (16K CK for the Mega's low fuse 0xFF, Table 10-4: CKSEL0 1, SUT1:0 11), and six clock cycles from
/// standby and extended standby (11.6, 11.7). Each vector's first instruction is a BREAK, so the run stops at the
/// start of the cycle in which it would run: equality there is the cycle before (not yet), of, and after (not late).
/// </summary>
[TestFixture]
public class Audit5M2560W_WakeUpCycleTests
{
    public enum Mode { Idle = 0x01, AdcNoiseReduction = 0x03, PowerDown = 0x05, PowerSave = 0x07, Standby = 0x0D, ExtendedStandby = 0x0F }

    internal const ulong MegaStartUp = 16384;

    internal static ulong StartUp(Mode mode) => mode switch
    {
        Mode.PowerDown or Mode.PowerSave => MegaStartUp,
        Mode.Standby or Mode.ExtendedStandby => 6,
        _ => 0,
    };

    internal static string Program(int vectorWord, string setup, Mode mode) => $@"
            jmp main
            .org {vectorWord * 2}
            break
            .org 0x200
        main:
            ldi r16, 0x21
            out 0x3E, r16
            ldi r16, 0xFF
            out 0x3D, r16
            {setup}
            ldi r16, {(int)mode}
            out 0x33, r16
            sei
            sleep
            ldi r24, 1
            break
        ";

    internal static ArduinoMegaSimulation Mega(int vectorWord, string setup, Mode mode, byte? lowFuse = null)
    {
        var mega = new ArduinoMegaSimulation();
        if (lowFuse is { } fuse) mega.SelfProgramming.LowFuse = fuse;
        // the pins of the external and pin change interrupts high before the firmware runs
        for (byte i = 0; i < 4; i++) mega.PortD.SetPinValue(i, true);
        for (byte i = 4; i < 8; i++) mega.PortE.SetPinValue(i, true);
        mega.PortE.SetPinValue(0, true);
        for (byte i = 0; i < 8; i++) { mega.PortB.SetPinValue(i, true); mega.PortJ.SetPinValue(i, true); mega.PortK.SetPinValue(i, true); }
        mega.WithAsm(Program(vectorWord, setup, mode));
        return mega;
    }

    internal static void RunToSleep(ArduinoMegaSimulation mega)
    {
        mega.RunUntil(m => m.Cpu.IsSleeping, 10_000);
        mega.RunCycles(20);
        Assert.That(mega.Cpu.IsSleeping, Is.True, "asleep before the source acts");
    }

    // An excluded source: asleep, the PC still on the SLEEP, for long past the moment the source would have acted
    internal static void AssertNoWake(ArduinoMegaSimulation mega, ulong cycles)
    {
        var sleepPc = mega.Cpu.Pc;
        mega.RunCycles((long)cycles);
        Assert.That((mega.Cpu.IsSleeping, mega.Cpu.Pc), Is.EqualTo((true, sleepPc)), "(asleep, on the SLEEP)");
    }

    internal static void AssertVectorAt(ArduinoMegaSimulation mega, int vectorWord, ulong expected)
    {
        mega.RunToBreak(1_000_000);
        Assert.That((mega.Cpu.Pc, mega.Cpu.Cycles), Is.EqualTo(((uint)vectorWord, expected)), "(the vector's first instruction, its cycle)");
    }

    // The external interrupts and pin change interrupts, with the pin that drives each and its setup
    public static readonly (string Name, int Vector, string Setup, Func<ArduinoMegaSimulation, GpioPort> Port, byte Pin, bool Edge, int Sync)[] Pins =
    {
        ("INT0 falling edge", 0x02, "ldi r16,0x02\n sts 0x69,r16\n ldi r16,0x01\n out 0x1D,r16", m => m.PortD, 0, true, 0),
        ("INT1 low level", 0x04, "ldi r16,0x02\n out 0x1D,r16", m => m.PortD, 1, false, 0),
        ("INT2 low level", 0x06, "ldi r16,0x04\n out 0x1D,r16", m => m.PortD, 2, false, 0),
        ("INT3 falling edge", 0x08, "ldi r16,0x80\n sts 0x69,r16\n ldi r16,0x08\n out 0x1D,r16", m => m.PortD, 3, true, 0),
        ("INT4 low level", 0x0A, "ldi r16,0x10\n out 0x1D,r16", m => m.PortE, 4, false, 0),
        ("INT5 low level", 0x0C, "ldi r16,0x20\n out 0x1D,r16", m => m.PortE, 5, false, 0),
        ("INT6 low level", 0x0E, "ldi r16,0x40\n out 0x1D,r16", m => m.PortE, 6, false, 0),
        ("INT7 low level", 0x10, "ldi r16,0x80\n out 0x1D,r16", m => m.PortE, 7, false, 0),
        // EICRB: "The value on the INT7:4 pins are sampled before detecting edges": the port's synchroniser and the
        // edge detector's register, so the flag two clocks after the level
        ("INT4 falling edge", 0x0A, "ldi r16,0x02\n sts 0x6A,r16\n ldi r16,0x10\n out 0x1D,r16", m => m.PortE, 4, true, 2),
        ("INT7 any change", 0x10, "ldi r16,0x40\n sts 0x6A,r16\n ldi r16,0x80\n out 0x1D,r16", m => m.PortE, 7, true, 2),
        ("PCINT0 (PB0)", 0x12, "ldi r16,0x01\n sts 0x6B,r16\n sts 0x68,r16", m => m.PortB, 0, true, 3),
        ("PCINT8 (PE0)", 0x14, "ldi r16,0x01\n sts 0x6C,r16\n ldi r16,0x02\n sts 0x68,r16", m => m.PortE, 0, true, 3),
        ("PCINT15 (PJ6)", 0x14, "ldi r16,0x80\n sts 0x6C,r16\n ldi r16,0x02\n sts 0x68,r16", m => m.PortJ, 6, true, 3),
        ("PCINT23 (PK7)", 0x16, "ldi r16,0x80\n sts 0x6D,r16\n ldi r16,0x04\n sts 0x68,r16", m => m.PortK, 7, true, 3),
    };

    // Table 11-1 note 3: "For INT7:4, only level interrupt" in every mode but idle; 15: "Low level interrupts and the
    // edge interrupt on INT3:0 are detected asynchronously ... The I/O clock is halted in all sleep modes except Idle"
    internal static bool PinWakes(int pinIndex, Mode mode) => mode == Mode.Idle || !(Pins[pinIndex].Name.StartsWith("INT4 falling") || Pins[pinIndex].Name.StartsWith("INT7 any"));

    public static IEnumerable<TestCaseData> PinCases()
    {
        foreach (Mode mode in Enum.GetValues(typeof(Mode)))
            for (var i = 0; i < Pins.Length; i++)
                yield return new TestCaseData(mode, i).SetName($"{mode}: {Pins[i].Name} {(PinWakes(i, mode) ? "wakes" : "does not wake")}");
    }

    [TestCaseSource(nameof(PinCases))]
    [Description("Table 11-1, the column \"INT7:0 and Pin Change\": X in every mode, note 3 \"For INT7:4, only level interrupt\" in all but " +
                 "idle; 11.1 \"halted for four cycles in addition to the start-up time\"; 7.8.1 five cycles of response. The pin dated t " +
                 "in the middle of the sleep: the vector in t + S + 9; for a pin change, PCIF three clocks after the pin (Figure 15-1: pin " +
                 "after edge 1, PCIF at edge 4) and the wake-up after it, in every mode")]
    public void PinSourceOfEachMode(Mode mode, int pinIndex)
    {
        var p = Pins[pinIndex];
        var mega = Mega(p.Vector, p.Setup, mode);
        RunToSleep(mega);
        var t = mega.Cpu.Cycles + 7;
        p.Port(mega).SetPinValue(p.Pin, false, t);
        if (!PinWakes(pinIndex, mode)) { AssertNoWake(mega, 100_000); return; }
        AssertVectorAt(mega, p.Vector, t + (ulong)p.Sync + StartUp(mode) + 9);
    }

    public static IEnumerable<TestCaseData> PinChangeCases()
    {
        foreach (Mode mode in Enum.GetValues(typeof(Mode)))
            for (var i = 0; i < Pins.Length; i++)
                if (Pins[i].Name.StartsWith("PCINT"))
                    yield return new TestCaseData(mode, i).SetName($"{mode}: {Pins[i].Name} changed by the host now");
    }

    [TestCaseSource(nameof(PinChangeCases))]
    [Description("Figure 15-1 and 11.1 with the model of time: a pin change the host makes between two instructions in cycle t during " +
                 "the sleep is in effect from t, as one dated t: PCIF from t + 3, the vector's first instruction in t + 3 + S + 9")]
    public void PinChangeSetNowWakesAsOneDatedNow(Mode mode, int pinIndex)
    {
        var p = Pins[pinIndex];
        var mega = Mega(p.Vector, p.Setup, mode);
        RunToSleep(mega);
        var t = mega.Cpu.Cycles;
        p.Port(mega).SetPinValue(p.Pin, false);
        AssertVectorAt(mega, p.Vector, t + 3 + StartUp(mode) + 9);
    }

    public static IEnumerable<TestCaseData> LowLevelCases()
    {
        foreach (Mode mode in Enum.GetValues(typeof(Mode)))
            for (var i = 0; i < Pins.Length; i++)
                if (!Pins[i].Edge)
                    yield return new TestCaseData(mode, i).SetName($"{mode}: {Pins[i].Name} dated, low for one cycle");
    }

    [TestCaseSource(nameof(LowLevelCases))]
    [Description("15: \"If the level disappears before the end of the Start-up Time, the MCU will still wake up, but no interrupt will be " +
                 "generated\": a low level dated t during the sleep and gone in t + 1 wakes the part, which goes on after the SLEEP " +
                 "without the interrupt")]
    public void DatedLowLevelOfOneCycleWakesWithoutTheInterrupt(Mode mode, int pinIndex)
    {
        var p = Pins[pinIndex];
        var mega = Mega(p.Vector, p.Setup, mode);
        RunToSleep(mega);
        var t = mega.Cpu.Cycles + 7;
        p.Port(mega).SetPinValue(p.Pin, false, t);
        p.Port(mega).SetPinValue(p.Pin, true, t + 1);
        mega.RunToBreak(1_000_000);
        Assert.That((mega.Cpu.Pc == (uint)p.Vector, mega.Cpu.ReadData(24)), Is.EqualTo((false, (byte)1)), "(in the vector, the main line went on after the SLEEP)");
    }

    [TestCase(Mode.Idle, 4, false)]
    [TestCase(Mode.Idle, 5, true)]
    [TestCase(Mode.AdcNoiseReduction, 4, false)]
    [TestCase(Mode.AdcNoiseReduction, 5, true)]
    [TestCase(Mode.PowerDown, 4, false)]
    [TestCase(Mode.PowerDown, 5, true)]
    [TestCase(Mode.PowerSave, 4, false)]
    [TestCase(Mode.PowerSave, 5, true)]
    [TestCase(Mode.Standby, 4, false)]
    [TestCase(Mode.Standby, 5, true)]
    [TestCase(Mode.ExtendedStandby, 4, false)]
    [TestCase(Mode.ExtendedStandby, 5, true)]
    [Description("15: \"the required level must be held long enough for the MCU to complete the wake-up to trigger the level interrupt\": " +
                 "INT2 low dated t, released at t + S + 4 (the start-up and the four halted cycles of 11.1 over, at the very instant the " +
                 "response would sample it: a read samples at the end of its cycle) no interrupt; released at t + S + 5, served")]
    public void DatedLowLevelMustLastThroughTheWakeUp(Mode mode, int afterStartUp, bool served)
    {
        var mega = Mega(0x06, "ldi r16,0x04\n out 0x1D,r16", mode);
        RunToSleep(mega);
        var t = mega.Cpu.Cycles + 7;
        mega.PortD.SetPinValue(2, false, t);
        mega.PortD.SetPinValue(2, true, t + StartUp(mode) + (ulong)afterStartUp);
        mega.RunToBreak(1_000_000);
        Assert.That((mega.Cpu.Pc == 0x06u, mega.Cpu.ReadData(24)), Is.EqualTo((served, (byte)(served ? 0 : 1))), "(in the vector, the main line went on after the SLEEP)");
    }

    public static IEnumerable<TestCaseData> EdgePulseCases()
    {
        foreach (Mode mode in Enum.GetValues(typeof(Mode)))
            for (var i = 0; i < Pins.Length; i++)
                if (Pins[i].Edge && PinWakes(i, mode))
                    yield return new TestCaseData(mode, i).SetName($"{mode}: {Pins[i].Name} dated pulse of one cycle");
    }

    [TestCaseSource(nameof(EdgePulseCases))]
    [Description("15.2.1: \"Pulses on INT3:0 pins wider than the minimum pulse width given in Table 15-2 will generate an interrupt\" " +
                 "(50 ns, under the 62.5 ns of a 16 MHz cycle); 15.2.2 for INT7:4 in idle; a pin change of one cycle sets PCIF. The pulse " +
                 "dated t to t + 1 during the sleep: the flag stays, the vector in t + S + 9 (a pin change: three clocks later)")]
    public void DatedEdgePulseOfOneCycleIsServed(Mode mode, int pinIndex)
    {
        var p = Pins[pinIndex];
        var mega = Mega(p.Vector, p.Setup, mode);
        RunToSleep(mega);
        var t = mega.Cpu.Cycles + 7;
        p.Port(mega).SetPinValue(p.Pin, false, t);
        p.Port(mega).SetPinValue(p.Pin, true, t + 1);
        AssertVectorAt(mega, p.Vector, t + (ulong)p.Sync + StartUp(mode) + 9);
    }

    // The internal sources. Setup leaves the request to come after the SLEEP; the origin is the cycle from whose start
    // the flag is set (Cpu.EventCycle where Cpu.SetInterruptFlag raises it)
    public static readonly (string Name, int Vector, string Setup, Mode[] Wakes)[] Internal =
    {
        // WDIE alone, 16 ms
        ("watchdog interrupt", 0x18, "ldi r16,0x40\n sts 0x60,r16",
            new[] { Mode.Idle, Mode.AdcNoiseReduction, Mode.PowerDown, Mode.PowerSave, Mode.Standby, Mode.ExtendedStandby }),
        // Timer/Counter2 on clkI/O / 8, overflow: 11.5 "The Timer/Counter2 can be clocked both synchronously and asynchronously in
        // Power-save mode"; Table 11-1 note 2 on the ADCNRM row
        ("Timer/Counter2 overflow, synchronous", 0x1E, "ldi r16,0x01\n sts 0x70,r16\n ldi r16,0x02\n sts 0xB1,r16",
            new[] { Mode.Idle, Mode.PowerSave, Mode.ExtendedStandby }),
        // Timer/Counter2 from its 32,768 Hz crystal, overflow every 256 TOSC1 cycles; the firmware waits for TCR2BUB
        ("Timer/Counter2 overflow, asynchronous", 0x1E,
            "ldi r16,0x20\n sts 0xB6,r16\n ldi r16,0x01\n sts 0xB1,r16\n sts 0x70,r16\nw2: lds r17,0xB6\n andi r17,0x1F\n brne w2",
            new[] { Mode.Idle, Mode.AdcNoiseReduction, Mode.PowerSave, Mode.ExtendedStandby }),
        // Timer/Counter0 on clkI/O / 64 ("Other I/O")
        ("Timer/Counter0 overflow", 0x2E, "ldi r16,0x01\n sts 0x6E,r16\n ldi r16,0x03\n out 0x25,r16", new[] { Mode.Idle }),
        // ADC on, ADIE, clk/128; 11.2 and 11.3 "If the ADC is enabled, a conversion starts automatically when this mode is entered"
        ("ADC conversion complete", 0x3A, "ldi r16,0x40\n sts 0x7C,r16\n ldi r16,0x8F\n sts 0x7A,r16",
            new[] { Mode.Idle, Mode.AdcNoiseReduction }),
    };

    public static IEnumerable<TestCaseData> InternalCases()
    {
        foreach (Mode mode in Enum.GetValues(typeof(Mode)))
            for (var i = 0; i < Internal.Length; i++)
                yield return new TestCaseData(mode, i).SetName($"{mode}: {Internal[i].Name} {(Internal[i].Wakes.Contains(mode) ? "wakes" : "does not wake")}");
    }

    [TestCaseSource(nameof(InternalCases))]
    [Description("Table 11-1, the columns Timer2 (X in idle, power-save and extended standby; X(2), asynchronous only, in ADCNRM), ADC " +
                 "(idle and ADCNRM), WDT Interrupt (every mode) and Other I/O (idle only); the vector in F + S + 4 + 5 for the flag set in F")]
    public void InternalSourceOfEachMode(Mode mode, int sourceIndex)
    {
        var s = Internal[sourceIndex];
        var mega = Mega(s.Vector, s.Setup, mode);
        ulong flagAt = 0;
        // The asynchronous Timer/Counter2 out of idle starts the wake-up on the timer clock edge E and sets its flag in
        // E + 3 (20.8, Timer2AsyncWakeUpTests): with no start-up time the MCU is halted then, no longer asleep
        var async = s.Name.EndsWith("asynchronous") && mode != Mode.Idle;
        var slept = false;
        mega.Cpu.OnSleep += _ => slept = true;
        mega.Cpu.InterruptFlagRaised += c => { if (flagAt == 0 && c.Address == s.Vector && (mega.Cpu.IsSleeping || async && slept)) flagAt = mega.Cpu.EventCycle; };
        RunToSleep(mega);
        if (!s.Wakes.Contains(mode)) { AssertNoWake(mega, 600_000); return; }
        mega.RunToBreak(10_000_000);
        Assert.That(flagAt, Is.Not.Zero, "the flag was set during the sleep");
        var start = async ? flagAt - 3 : flagAt;
        Assert.That((mega.Cpu.Pc, mega.Cpu.Cycles), Is.EqualTo(((uint)s.Vector, start + StartUp(mode) + 9)), "(the vector's first instruction, its cycle)");
    }

    [TestCase(Mode.Idle, 0x84)]
    [TestCase(Mode.AdcNoiseReduction, 0x84)]
    [TestCase(Mode.PowerDown, 0x84)]
    [TestCase(Mode.PowerSave, 0x84)]
    [TestCase(Mode.Standby, 0x84)]
    [TestCase(Mode.ExtendedStandby, 0x84)]
    [TestCase(Mode.PowerDown, 0x86)]
    [Description("Table 11-1, the column TWI Address Match: X in every mode. The slave at 0x42 (TWAR 0x84, TWEN, TWEA, TWIE), a host " +
                 "master on PD1 (SDA) and PD0 (SCL) sends START and SLA+W, edges 40 cycles apart: the vector in F + S + 9 where TWINT " +
                 "is set in F; SLA+W to another address (0x43) wakes nothing")]
    public void TwiAddressMatchOfEachMode(Mode mode, int slaW)
    {
        var mega = Mega(0x4E, "ldi r16,0x84\n sts 0xBA,r16\n ldi r16,0x45\n sts 0xBC,r16", mode);
        mega.Twi.EventHandler = new NoopTwiEventHandler(mega.Twi);
        ulong flagAt = 0;
        mega.Cpu.InterruptFlagRaised += c => { if (flagAt == 0 && c.Address == 0x4E) flagAt = mega.Cpu.EventCycle; };
        RunToSleep(mega);
        var t = mega.Cpu.Cycles + 40;
        void Edge(byte pin, bool level) { mega.PortD.SetPinValue(pin, level, t); t += 40; }
        Edge(1, false);                     // START: SDA falls while SCL is high
        Edge(0, false);
        for (var i = 7; i >= 0; i--)
        {
            Edge(1, (slaW >> i & 1) != 0);
            Edge(0, true);
            Edge(0, false);
        }
        Edge(0, true);                      // the ninth clock, of the acknowledge
        Edge(0, false);
        if (slaW != 0x84) { AssertNoWake(mega, 100_000); Assert.That(flagAt, Is.Zero, "TWINT not set"); return; }
        mega.RunToBreak(1_000_000);
        Assert.That(flagAt, Is.Not.Zero, "TWINT set");
        Assert.That((mega.Cpu.Pc, mega.Cpu.Cycles), Is.EqualTo((0x4Eu, flagAt + StartUp(mode) + 9)), "(the vector's first instruction, its cycle)");
    }

    [TestCase(Mode.Idle, true)]
    [TestCase(Mode.AdcNoiseReduction, true)]
    [TestCase(Mode.PowerDown, false)]
    [TestCase(Mode.PowerSave, false)]
    [TestCase(Mode.Standby, false)]
    [TestCase(Mode.ExtendedStandby, false)]
    [Description("Table 11-1, the column SPM/EEPROM Ready: X in idle and ADCNRM only. An EEPROM write started before the SLEEP with " +
                 "EERIE set: the vector in E + 9 where EEPE clears in E; in the other modes EEPE clears and the part sleeps on")]
    public void EepromReadyOfEachMode(Mode mode, bool wakes)
    {
        // EEAR 0, EEDR 0, EEMPE then EEPE, then EERIE
        var mega = Mega(0x3C, "ldi r16,0x00\n out 0x21,r16\n out 0x22,r16\n out 0x20,r16\n sbi 0x1F,2\n sbi 0x1F,1\n sbi 0x1F,3", mode);
        RunToSleep(mega);
        Assert.That(mega.Cpu.ReadData(0x3F) & 0x02, Is.Not.Zero, "EEPE set: the write in progress");
        while ((mega.Cpu.ReadData(0x3F) & 0x02) != 0 && mega.Cpu.IsSleeping) mega.RunCycles(1);
        var e = mega.Cpu.Cycles;
        Assert.That(e, Is.GreaterThan(50_000UL), "EEPE cleared at the end of the write, 3.3 ms");
        if (!wakes) { AssertNoWake(mega, 100_000); return; }
        AssertVectorAt(mega, 0x3C, e + 9);
    }

    [TestCase(Mode.Idle, true)]
    [TestCase(Mode.AdcNoiseReduction, true)]
    [TestCase(Mode.PowerDown, false)]
    [TestCase(Mode.PowerSave, false)]
    [TestCase(Mode.Standby, false)]
    [TestCase(Mode.ExtendedStandby, false)]
    [Description("Table 11-1, the column SPM/EEPROM Ready: SPMIE set with SPMEN clear requests SPM READY at once; SEI, then SLEEP " +
                 "(\"the instruction following SEI will be executed before any pending interrupts\"): the sleep that starts in s + 1 " +
                 "ends at once in idle and ADCNRM, the vector in s + 1 + 4 + 5; the other modes do not wake")]
    public void SpmReadyOfEachMode(Mode mode, bool wakes)
    {
        var mega = Mega(0x50, "ldi r16,0x80\n out 0x37,r16", mode);
        ulong sleepAt = 0;
        mega.Cpu.OnSleep += _ => sleepAt = mega.Cpu.Cycles;
        if (!wakes)
        {
            RunToSleep(mega);
            AssertNoWake(mega, 100_000);
            return;
        }
        mega.RunToBreak();
        Assert.That(sleepAt, Is.Not.Zero, "the SLEEP was entered");
        Assert.That((mega.Cpu.Pc, mega.Cpu.Cycles), Is.EqualTo((0x50u, sleepAt + 1 + 9)), "(the vector's first instruction, its cycle)");
    }

    // Low fuse: CKDIV8 and CKOUT unprogrammed (bits 7:6 = 11), SUT1:0, CKSEL3:0
    [TestCase(0xC6, 258, TestName = "Table 10-6 full swing, CKSEL0 0 SUT 00: 258 CK")]
    [TestCase(0xD6, 258, TestName = "Table 10-6 full swing, CKSEL0 0 SUT 01: 258 CK")]
    [TestCase(0xE6, 1024, TestName = "Table 10-6 full swing, CKSEL0 0 SUT 10: 1K CK")]
    [TestCase(0xF6, 1024, TestName = "Table 10-6 full swing, CKSEL0 0 SUT 11: 1K CK")]
    [TestCase(0xC7, 1024, TestName = "Table 10-6 full swing, CKSEL0 1 SUT 00: 1K CK")]
    [TestCase(0xD7, 16384, TestName = "Table 10-6 full swing, CKSEL0 1 SUT 01: 16K CK")]
    [TestCase(0xC8, 258, TestName = "Table 10-4 low power, CKSEL0 0 SUT 00: 258 CK")]
    [TestCase(0xE8, 1024, TestName = "Table 10-4 low power, CKSEL0 0 SUT 10: 1K CK")]
    [TestCase(0xCF, 1024, TestName = "Table 10-4 low power, CKSEL0 1 SUT 00: 1K CK")]
    [TestCase(0xEF, 16384, TestName = "Table 10-4 low power, CKSEL0 1 SUT 10: 16K CK")]
    [TestCase(0xC4, 1024, TestName = "Table 10-8 low frequency crystal, CKSEL0 0 SUT 00: 1K CK")]
    [TestCase(0xE4, 1024, TestName = "Table 10-8 low frequency crystal, CKSEL0 0 SUT 10: 1K CK")]
    [TestCase(0xC5, 32768, TestName = "Table 10-8 low frequency crystal, CKSEL0 1 SUT 00: 32K CK")]
    [TestCase(0xE5, 32768, TestName = "Table 10-8 low frequency crystal, CKSEL0 1 SUT 10: 32K CK")]
    [TestCase(0xC2, 6, TestName = "Table 10-10 calibrated RC, SUT 00: 6 CK")]
    [TestCase(0xE2, 6, TestName = "Table 10-10 calibrated RC, SUT 10: 6 CK")]
    [TestCase(0xD3, 6, TestName = "Table 10-12 128 kHz oscillator, SUT 01: 6 CK")]
    [TestCase(0xE0, 6, TestName = "Table 10-14 external clock, SUT 10: 6 CK")]
    [TestCase(0x7F, 2048, TestName = "CKDIV8 programmed with the Mega's crystal: 16K CK at CLKPR 8 are 2,048 CPU cycles")]
    [Description("10.3.2: \"When starting up from Power-save or Power-down mode, VCC is assumed to be at a sufficient level and only the " +
                 "start-up time is included\"; the column \"Start-up Time from Power-down and Power-save\" of Tables 10-4, 10-6, 10-8, " +
                 "10-10, 10-12 and 10-14; INT2 low level dated t in power-down and in power-save: the vector in t + S + 9")]
    public void StartUpOfEachFuseRow(int lowFuse, int startUp)
    {
        foreach (var mode in new[] { Mode.PowerDown, Mode.PowerSave })
        {
            var mega = Mega(0x06, "ldi r16,0x04\n out 0x1D,r16", mode, (byte)lowFuse);
            RunToSleep(mega);
            var t = mega.Cpu.Cycles + 7;
            mega.PortD.SetPinValue(2, false, t);
            AssertVectorAt(mega, 0x06, t + (ulong)startUp + 9);
        }
    }

    [TestCase(Mode.Idle, 0)]
    [TestCase(Mode.AdcNoiseReduction, 0)]
    [TestCase(Mode.Standby, 6)]
    [TestCase(Mode.ExtendedStandby, 6)]
    [Description("11.6 and 11.7: \"From Standby mode, the device wakes up in six clock cycles\", the same with the 6 CK calibrated RC, the " +
                 "16K CK crystal and the 1K CK low frequency crystal: the fuses' start-up does not apply; idle and ADCNRM have none")]
    public void StartUpOfTheModesThatKeepTheOscillator(Mode mode, int startUp)
    {
        foreach (var lowFuse in new byte[] { 0xE2, 0xFF, 0xC4 })
        {
            var mega = Mega(0x06, "ldi r16,0x04\n out 0x1D,r16", mode, lowFuse);
            RunToSleep(mega);
            var t = mega.Cpu.Cycles + 7;
            mega.PortD.SetPinValue(2, false, t);
            AssertVectorAt(mega, 0x06, t + (ulong)startUp + 9);
        }
    }
}
