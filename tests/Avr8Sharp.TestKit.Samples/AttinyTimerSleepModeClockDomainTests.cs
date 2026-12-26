using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The timers of the ATtiny25/45/85, ATtiny24/44/84 and ATtiny13A in each sleep mode, by firmware: the timer at its
/// fastest clock with its overflow interrupt enabled, then SLEEP. Table 7-1 of each datasheet ("Active Clock Domains and
/// Wake-up Sources in the Different Sleep Modes") has clkI/O, and on the ATtiny85 clkPCK, only in idle, and "Other I/O"
/// as a wake-up source only in idle; 7.1.2 "This sleep mode halts clkI/O" and lists the only sources that wake the MCU
/// from ADC noise reduction; 7.1.3 power-down "halts all generated clocks"; t84 7.1.4 standby "is identical to
/// Power-down with the exception that the Oscillator is kept running".
/// </summary>
[TestFixture]
public class AttinyTimerSleepModeClockDomainTests
{
    private const int Idle = 0x20, AdcNoiseReduction = 0x28, PowerDown = 0x30, Standby = 0x38;

    // The timer, its overflow vector, the setup that starts it at clk/1 (PCK/1 for the PCK case) with TOIEn set, its TCNTn
    private static (AvrTestSimulation Sim, int Vector, string Setup, ushort Tcnt) Timer(string timer) => timer switch
    {
        "t85 TC0" => (new ATtiny85Simulation(), 5, "ldi r16, 1\nout 0x33, r16\nldi r16, 0x02\nout 0x39, r16", 0x52),
        "t85 TC1 CK" => (new ATtiny85Simulation(), 4, "ldi r16, 1\nout 0x30, r16\nldi r16, 0x04\nout 0x39, r16", 0x4F),
        // PLLE, 768 cycles (96 us at 8 MHz, PLOCK not needed for PCKE), then PCKE: TC1 on the 64 MHz PCK
        "t85 TC1 PCK" => (new ATtiny85Simulation(), 4,
            "ldi r16, 0x02\nout 0x27, r16\nldi r18, 0\nw1: dec r18\nbrne w1\nldi r16, 0x06\nout 0x27, r16\n" +
            "ldi r16, 1\nout 0x30, r16\nldi r16, 0x04\nout 0x39, r16", 0x4F),
        "t84 TC0" => (ATtinyX4Simulation.ATtiny84(), 11, "ldi r16, 1\nout 0x33, r16\nldi r16, 0x01\nout 0x39, r16", 0x52),
        "t84 TC1" => (ATtinyX4Simulation.ATtiny84(), 8, "ldi r16, 1\nout 0x2E, r16\nldi r16, 0x01\nout 0x0C, r16", 0x4C),
        _ => (new ATtiny13Simulation(), 3, "ldi r16, 1\nout 0x33, r16\nldi r16, 0x02\nout 0x39, r16", 0x52),
    };

    private static (byte BeforeSleep, byte Asleep, byte Later, bool Woke) Run(string timer, int mcucr)
    {
        var (sim, vector, setup, tcnt) = Timer(timer);
        sim.WithAsm($@"
            rjmp main
            .org {vector * 2}
            reti
        main:
            {setup}
            ldi r16, {mcucr}
            out 0x35, r16
            sei
            in r20, {tcnt - 0x20}
            sleep
            ldi r17, 1
        loop: rjmp loop");
        sim.RunUntil(s => s.Cpu.IsSleeping, 100_000);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "asleep");
        var asleep = sim.Cpu.ReadData(tcnt);
        sim.RunCycles(100);
        var later = sim.Cpu.ReadData(tcnt);
        sim.RunCycles(200_000);
        return (sim.Data[20], asleep, later, sim.Data[17] == 1);
    }

    [TestCase("t85 TC0")]
    [TestCase("t85 TC1 CK")]
    [TestCase("t85 TC1 PCK")]
    [TestCase("t84 TC0")]
    [TestCase("t84 TC1")]
    [TestCase("t13A TC0")]
    [Description("7.1.1 Idle: \"stopping the CPU but allowing ... Timer/Counter ... to continue operating\"; \"Idle mode enables the MCU " +
                 "to wake up from ... internal ones like the Timer Overflow\"; t85 Table 7-1: clkI/O and clkPCK active in idle")]
    public void IdleKeepsTheTimerCountingAndItsOverflowWakesTheMcu(string timer)
    {
        var r = Run(timer, Idle);
        Assert.Multiple(() =>
        {
            Assert.That(r.Later, Is.Not.EqualTo(r.Asleep), "counts while the CPU sleeps");
            Assert.That(r.Woke, Is.True, "the overflow interrupt wakes the MCU");
        });
    }

    [TestCase("t85 TC0", AdcNoiseReduction)]
    [TestCase("t85 TC0", PowerDown)]
    [TestCase("t85 TC1 CK", AdcNoiseReduction)]
    [TestCase("t85 TC1 CK", PowerDown)]
    [TestCase("t85 TC1 PCK", AdcNoiseReduction)]
    [TestCase("t85 TC1 PCK", PowerDown)]
    [TestCase("t84 TC0", AdcNoiseReduction)]
    [TestCase("t84 TC0", PowerDown)]
    [TestCase("t84 TC0", Standby)]
    [TestCase("t84 TC1", AdcNoiseReduction)]
    [TestCase("t84 TC1", PowerDown)]
    [TestCase("t84 TC1", Standby)]
    [TestCase("t13A TC0", AdcNoiseReduction)]
    [TestCase("t13A TC0", PowerDown)]
    [Description("Table 7-1: no clkI/O (and on the ATtiny85 no clkPCK) in ADC noise reduction, power-down and standby, and no \"Other I/O\" " +
                 "wake-up source; 7.1.2 \"This sleep mode halts clkI/O\"; 7.1.3 \"halts all generated clocks\": the timer stands and its " +
                 "overflow never comes. Entry by the rule: an IN of TCNTn in the cycle before SLEEP reads one count less than the timer " +
                 "holds asleep, so it counts through that cycle and stops from the cycle of SLEEP")]
    public void DeeperModesStopTheTimerAndItsOverflowWakesNothing(string timer, int mode)
    {
        var r = Run(timer, mode);
        var perCycle = timer == "t85 TC1 PCK" ? 8 : 1;
        Assert.Multiple(() =>
        {
            Assert.That(r.Later, Is.EqualTo(r.Asleep), "no count while asleep");
            Assert.That(r.Asleep, Is.EqualTo((byte)(r.BeforeSleep + perCycle)), "counted through the cycle before SLEEP");
            Assert.That(r.Woke, Is.False, "nothing wakes the MCU");
        });
    }

    [TestCase(AdcNoiseReduction, true)]
    [TestCase(Idle, true)]
    [TestCase(PowerDown, false)]
    [Description("ATtiny85 6.1.5: \"Both internal RC oscillator and PLL are switched off in power down and stand-by sleep modes\": " +
                 "PLOCK, set before SLEEP, reads set at once after a wake-up from idle and ADC noise reduction (the PLL ran, only " +
                 "clkPCK to the timer is halted, Table 7-1), and cleared after one from power-down, the PLL locking again")]
    public void Attiny85PllKeepsItsLockOutsidePowerDown(int mode, bool keeps)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm($@"
            rjmp main
            .org 4
            reti                ; PCINT0
        main:
            ldi r16, 0x02
            out 0x27, r16       ; PLLE
            ldi r18, 0
        w1: dec r18
            brne w1
        w2: dec r18
            brne w2             ; 1536 cycles, past the 100 us lock time
            in r21, 0x27
            ldi r16, 0x08
            out 0x15, r16       ; PCMSK: PCINT3
            ldi r16, 0x20
            out 0x3B, r16       ; GIMSK: PCIE
            ldi r16, {mode}
            out 0x35, r16
            sei
            sleep
            in r20, 0x27
            break");
        sim.RunUntil(s => s.Cpu.IsSleeping, 100_000);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "asleep");
        sim.RunCycles(1000);
        sim.PortB.SetPinValue(3, true);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[21] & 0x01, Is.EqualTo(0x01), "locked before SLEEP");
            Assert.That(sim.Data[20] & 0x01, Is.EqualTo(keeps ? 0x01 : 0x00), "PLOCK right after the wake-up");
        });
    }
}
