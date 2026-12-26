using Avr8Sharp.TestKit.Boards;
using static Avr8Sharp.TestKit.Samples.Audit5M2560W_WakeUpCycleTests;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q-AVR-02/2014) on the Mega preset: the wake-up by the sources of Table 11-1's columns "Other I/O"
/// (X in idle only) and Timer2 (X in idle, power-save and extended standby, X(2) "If Timer/Counter2 is running in
/// asynchronous mode" in ADCNRM), to the cycle: the USARTs, the SPI, the analog comparator, the compare matches and
/// input captures of Timer/Counters 0, 1 and 4, and the compare matches of Timer/Counter2. For an interrupt in effect
/// from cycle F the vector's first instruction starts in F + S + 4 + 5 (11.1, 7.8.1; S as in
/// <see cref="Audit5M2560W_WakeUpCycleTests"/>); each vector holds a BREAK, so equality on the cycle is the cycle
/// before (not yet), of, and after (not late). The modes the table excludes must sleep on.
/// </summary>
[TestFixture]
public class Audit5M2560W2_OtherIoWakeUpTests
{
    static readonly Mode[] IdleOnly = { Mode.Idle };
    static readonly Mode[] Timer2Sync = { Mode.Idle, Mode.PowerSave, Mode.ExtendedStandby };

    // UBRR 0 (1 Mbaud at 16 MHz), 8N1. USART0 at 0xC0, USART1 at 0xC8: UCSRnA +0, UCSRnB +1, UDRn +6
    static string UsartTx(int b, int ucsrb) => $"ldi r16,0x{ucsrb:X2}\n sts 0x{b + 1:X2},r16\n ldi r17,0x55\n sts 0x{b + 6:X2},r17";
    // Two bytes so that the transmit buffer is full (UDRE clear), then UDRIE: UDRE sets when the first frame ends
    static string UsartUdre(int b) => $"ldi r16,0x08\n sts 0x{b + 1:X2},r16\n ldi r17,0x55\n sts 0x{b + 6:X2},r17\n nop\n nop\n nop\n nop\n sts 0x{b + 6:X2},r17\n ldi r16,0x28\n sts 0x{b + 1:X2},r16";

    // The sources, each with what starts it: the firmware before the SLEEP, or the host during the sleep (Host)
    public static readonly (string Name, int Vector, string Setup, Mode[] Wakes, Action<ArduinoMegaSimulation>? Host)[] Sources =
    {
        ("USART0 receive complete", 0x32, "ldi r16,0x90\n sts 0xC1,r16", IdleOnly, m => m.Serial0.Usart.WriteByte(0x5A)),
        ("USART0 data register empty", 0x34, UsartUdre(0xC0), IdleOnly, null),
        ("USART0 transmit complete", 0x36, UsartTx(0xC0, 0x48), IdleOnly, null),
        ("USART1 receive complete", 0x48, "ldi r16,0x90\n sts 0xC9,r16", IdleOnly, m => m.Serial1.Usart.WriteByte(0x5A)),
        ("USART1 data register empty", 0x4A, UsartUdre(0xC8), IdleOnly, null),
        ("USART1 transmit complete", 0x4C, UsartTx(0xC8, 0x48), IdleOnly, null),
        // SPE, SPIE, MSTR, fosc/128; SS, SCK and MOSI outputs
        ("SPI master transfer complete", 0x30, "ldi r16,0x07\n out 0x04,r16\n ldi r16,0xD3\n out 0x2C,r16\n ldi r16,0xA5\n out 0x2E,r16", IdleOnly, null),
        // ACIE, toggle; the host raises AIN0 above AIN1
        ("analog comparator", 0x38, "ldi r16,0x08\n out 0x30,r16", IdleOnly, m => m.Comparator.Ain0Volts = 2.0),
        // OCR0x 100, clk/1
        ("Timer/Counter0 compare A", 0x2A, "ldi r16,100\n out 0x27,r16\n ldi r16,0x02\n sts 0x6E,r16\n ldi r16,0x01\n out 0x25,r16", IdleOnly, null),
        ("Timer/Counter0 compare B", 0x2C, "ldi r16,100\n out 0x28,r16\n ldi r16,0x04\n sts 0x6E,r16\n ldi r16,0x01\n out 0x25,r16", IdleOnly, null),
        // OCR1x 0x0100, clk/1
        ("Timer/Counter1 compare A", 0x22, "ldi r16,0x01\n sts 0x89,r16\n ldi r16,0\n sts 0x88,r16\n ldi r16,0x02\n sts 0x6F,r16\n ldi r16,0x01\n sts 0x81,r16", IdleOnly, null),
        ("Timer/Counter1 compare B", 0x24, "ldi r16,0x01\n sts 0x8B,r16\n ldi r16,0\n sts 0x8A,r16\n ldi r16,0x04\n sts 0x6F,r16\n ldi r16,0x01\n sts 0x81,r16", IdleOnly, null),
        ("Timer/Counter1 compare C", 0x26, "ldi r16,0x01\n sts 0x8D,r16\n ldi r16,0\n sts 0x8C,r16\n ldi r16,0x08\n sts 0x6F,r16\n ldi r16,0x01\n sts 0x81,r16", IdleOnly, null),
        // ICIE1, falling edge on ICP1 (PD4)
        ("Timer/Counter1 input capture", 0x20, "ldi r16,0x20\n sts 0x6F,r16\n ldi r16,0x01\n sts 0x81,r16", IdleOnly, m => m.PortD.SetPinValue(4, false)),
        ("Timer/Counter4 compare A", 0x54, "ldi r16,0x01\n sts 0xA9,r16\n ldi r16,0\n sts 0xA8,r16\n ldi r16,0x02\n sts 0x72,r16\n ldi r16,0x01\n sts 0xA1,r16", IdleOnly, null),
        // ICIE4, falling edge on ICP4 (PL0)
        ("Timer/Counter4 input capture", 0x52, "ldi r16,0x20\n sts 0x72,r16\n ldi r16,0x01\n sts 0xA1,r16", IdleOnly, m => m.PortL.SetPinValue(0, false)),
        // OCR2x 100, clkT2S/8
        ("Timer/Counter2 compare A, synchronous", 0x1A, "ldi r16,100\n sts 0xB3,r16\n ldi r16,0x02\n sts 0x70,r16\n ldi r16,0x02\n sts 0xB1,r16", Timer2Sync, null),
        ("Timer/Counter2 compare B, synchronous", 0x1C, "ldi r16,100\n sts 0xB4,r16\n ldi r16,0x04\n sts 0x70,r16\n ldi r16,0x02\n sts 0xB1,r16", Timer2Sync, null),
        // AS2, OCR2x 10, TOSC1 / 1; the firmware waits for the update busy flags (20.8)
        ("Timer/Counter2 compare A, asynchronous", 0x1A, Async(0xB3, 0x02), IdleOnly, null),
        ("Timer/Counter2 compare B, asynchronous", 0x1C, Async(0xB4, 0x04), IdleOnly, null),
    };

    internal static string Async(int ocr, int mask) =>
        $"ldi r16,0x20\n sts 0xB6,r16\n ldi r16,10\n sts 0x{ocr:X2},r16\n ldi r16,0x01\n sts 0xB1,r16\n ldi r16,0x{mask:X2}\n sts 0x70,r16\nw2: lds r17,0xB6\n andi r17,0x1F\n brne w2";

    // AssertNoWake looks only at the end: a wake whose vector's BREAK runs as a NOP under RunCycles falls through to the
    // reset vector and sleeps again on the same SLEEP. Here no SLEEP may be entered again either
    internal static void StrictNoWake(ArduinoMegaSimulation mega, ulong cycles)
    {
        var sleeps = 0;
        mega.Cpu.OnSleep += _ => sleeps++;
        var sleepPc = mega.Cpu.Pc;
        mega.RunCycles((long)cycles);
        Assert.That((mega.Cpu.IsSleeping, mega.Cpu.Pc, sleeps), Is.EqualTo((true, sleepPc, 0)), "(asleep, on the SLEEP, SLEEPs entered again)");
    }

    internal static ArduinoMegaSimulation Board(int vector, string setup, Mode mode)
    {
        var mega = Mega(vector, setup, mode);
        mega.PortD.SetPinValue(4, true);
        mega.PortL.SetPinValue(0, true);
        return mega;
    }

    public static IEnumerable<TestCaseData> Cases()
    {
        foreach (Mode mode in Enum.GetValues(typeof(Mode)))
            for (var i = 0; i < Sources.Length; i++)
            {
                // The asynchronous Timer/Counter2 in its deep modes is in the finding tests
                if (Sources[i].Name.EndsWith("asynchronous") && mode is Mode.AdcNoiseReduction or Mode.PowerSave or Mode.ExtendedStandby) continue;
                yield return new TestCaseData(mode, i).SetName($"{mode}: {Sources[i].Name} {(Sources[i].Wakes.Contains(mode) ? "wakes" : "does not wake")}");
            }
    }

    [TestCaseSource(nameof(Cases))]
    [Description("Table 11-1: \"Other I/O\" X in idle only (11.2: idle \"allowing the SPI, USART, Analog Comparator, ADC, 2-wire Serial " +
                 "Interface, Timer/Counters ... to continue operating\"; \"internal ones like the Timer Overflow and USART Transmit Complete " +
                 "interrupts\"); Timer2 X in idle, power-save and extended standby, X(2) in ADCNRM; 11.5 \"wake up from either Timer Overflow " +
                 "or Output Compare event from Timer/Counter2\". The vector in F + S + 4 + 5 for the flag set in F; the excluded modes sleep on")]
    public void SourceOfEachMode(Mode mode, int sourceIndex)
    {
        var s = Sources[sourceIndex];
        var mega = Board(s.Vector, s.Setup, mode);
        ulong flagAt = 0;
        mega.Cpu.InterruptFlagRaised += c => { if (flagAt == 0 && c.Address == s.Vector && mega.Cpu.IsSleeping) flagAt = mega.Cpu.EventCycle; };
        RunToSleep(mega);
        s.Host?.Invoke(mega);
        if (!s.Wakes.Contains(mode))
        {
            StrictNoWake(mega, 200_000);
            Assert.That(flagAt, Is.Zero, "no flag set during the sleep: the source's clock is stopped");
            return;
        }
        mega.RunToBreak(1_000_000);
        Assert.That(flagAt, Is.Not.Zero, "the flag was set during the sleep");
        Assert.That((mega.Cpu.Pc, mega.Cpu.Cycles), Is.EqualTo(((uint)s.Vector, flagAt + StartUp(mode) + 9)), "(the vector's first instruction, its cycle)");
    }

    // A request already standing when the SLEEP runs ("the instruction following SEI will be executed before any pending
    // interrupts"): a level (UDRE with UDRIE) or a flag set before the interrupt was enabled
    public static readonly (string Name, int Vector, string Setup)[] Standing =
    {
        ("USART0 UDRE level", 0x34, "ldi r16,0x28\n sts 0xC1,r16"),
        ("USART1 UDRE level", 0x4A, "ldi r16,0x28\n sts 0xC9,r16"),
        // TXC0 polled set, then TXCIE0
        ("USART0 TXC flag", 0x36, "ldi r16,0x08\n sts 0xC1,r16\n sts 0xC6,r16\nt0: lds r17,0xC0\n sbrs r17,6\n rjmp t0\n ldi r16,0x48\n sts 0xC1,r16"),
        // OCF0A polled set, then OCIE0A
        ("Timer/Counter0 OCF0A flag", 0x2A, "ldi r16,20\n out 0x27,r16\n ldi r16,0x01\n out 0x25,r16\no0: sbis 0x15,1\n rjmp o0\n out 0x25,r1\n ldi r16,0x02\n sts 0x6E,r16"),
        // SPIF polled set, then SPIE
        ("SPI SPIF flag", 0x30, "ldi r16,0x07\n out 0x04,r16\n ldi r16,0x50\n out 0x2C,r16\n out 0x2E,r16\ns0: in r17,0x2D\n sbrs r17,7\n rjmp s0\n ldi r16,0xD0\n out 0x2C,r16"),
    };

    public static IEnumerable<TestCaseData> StandingCases()
    {
        // The other modes are in Audit5M2560W2_StandingRequest_FindingTests
        for (var i = 0; i < Standing.Length; i++)
            yield return new TestCaseData(Mode.Idle, i).SetName($"Idle: {Standing[i].Name} standing at the SLEEP wakes");
    }

    [TestCaseSource(nameof(StandingCases))]
    [Description("Table 11-1, \"Other I/O\" X in idle only, read as for SPM/EEPROM Ready: a request of an Other I/O source that stands " +
                 "when the SLEEP runs ends an idle sleep at once (the vector in s + 1 + 4 + 5 for the SLEEP in s)")]
    public void StandingRequestOfEachMode(Mode mode, int index)
    {
        var s = Standing[index];
        var mega = Board(s.Vector, s.Setup, mode);
        ulong sleepAt = 0;
        mega.Cpu.OnSleep += _ => sleepAt = mega.Cpu.Cycles;
        mega.RunToBreak(1_000_000);
        Assert.That(sleepAt, Is.Not.Zero, "the SLEEP was entered");
        Assert.That((mega.Cpu.Pc, mega.Cpu.Cycles), Is.EqualTo(((uint)s.Vector, sleepAt + 1 + 9)), "(the vector's first instruction, its cycle)");
    }

    // The SPI slave from its pins: SS low, then eight SCK periods of mode 0, edges dated
    [TestCase(Mode.Idle)]
    [TestCase(Mode.AdcNoiseReduction)]
    [TestCase(Mode.PowerDown)]
    [TestCase(Mode.PowerSave)]
    [TestCase(Mode.Standby)]
    [TestCase(Mode.ExtendedStandby)]
    [Description("Table 11-1, \"Other I/O\" X in idle only; 21: \"In SPI Slave mode, the control logic will sample the incoming signal of the " +
                 "SCK pin\" (on the I/O clock). SS dated low, eight rising SCK edges 20 cycles apart, the last dated L: SPIF from L, the " +
                 "vector in L + 9 in idle; in the other modes the slave takes no bit and the part sleeps on")]
    public void SpiSlaveFromItsPinsOfEachMode(Mode mode)
    {
        var mega = Board(0x30, "ldi r16,0xC0\n out 0x2C,r16", mode);
        RunToSleep(mega);
        var t = mega.Cpu.Cycles + 20;
        mega.PortB.SetPinValue(1, false, t);       // SCK low, CPOL 0
        mega.PortB.SetPinValue(0, false, t += 20); // SS low
        for (var i = 0; i < 8; i++)
        {
            mega.PortB.SetPinValue(1, true, t += 20);
            if (i < 7) mega.PortB.SetPinValue(1, false, t + 10);
        }
        if (mode != Mode.Idle) { StrictNoWake(mega, 100_000); return; }
        AssertVectorAt(mega, 0x30, t + 9);
    }

    [TestCase(Mode.Idle)]
    [TestCase(Mode.AdcNoiseReduction)]
    [TestCase(Mode.PowerDown)]
    [TestCase(Mode.PowerSave)]
    [TestCase(Mode.Standby)]
    [TestCase(Mode.ExtendedStandby)]
    [Description("Table 11-1, \"Other I/O\" X in idle only. The SPI master: OUT SPDR in cycle C at fosc/2 (SPI2X, SPR 00), SPIF due in " +
                 "C + 17 (docs/compat/index.md, The model of time); the vector in C + 17 + 9 in idle, and no wake in the other modes")]
    public void SpiMasterAtFoscOver2FromTheWrite(Mode mode)
    {
        // SPI2X, then SPE SPIE MSTR; the SPDR write is the last instruction before the SLEEP's preamble
        var mega = Board(0x30, "ldi r16,0x07\n out 0x04,r16\n ldi r16,0x01\n out 0x2D,r16\n ldi r16,0xD0\n out 0x2C,r16\n out 0x2E,r16", mode);
        ulong c = 0;
        var device = mega.Spi.OnTransfer;
        mega.Spi.OnTransfer = b => { c = mega.Cpu.Cycles; return device(b); };
        if (mode != Mode.Idle)
        {
            mega.RunUntil(m => m.Cpu.IsSleeping, 10_000);
            StrictNoWake(mega, 100_000);
            return;
        }
        mega.RunToBreak(1_000_000);
        Assert.That(c, Is.Not.Zero, "the transfer started");
        Assert.That((mega.Cpu.Pc, mega.Cpu.Cycles), Is.EqualTo((0x30u, c + 17 + 9)), "(the vector's first instruction, its cycle)");
    }
}
