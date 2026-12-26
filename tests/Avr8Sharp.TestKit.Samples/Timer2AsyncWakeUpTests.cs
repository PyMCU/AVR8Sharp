using static Avr8Sharp.TestKit.Samples.Audit5M2560W_WakeUpCycleTests;
using static Avr8Sharp.TestKit.Samples.Audit5M2560W2_OtherIoWakeUpTests;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

[TestFixture]
public class Timer2AsyncWakeUpTests
{
    public static IEnumerable<TestCaseData> AsyncCases()
    {
        var sources = new[]
        {
            ("Timer/Counter2 overflow", 0x1E, "ldi r16,0x20\n sts 0xB6,r16\n ldi r16,0x01\n sts 0xB1,r16\n sts 0x70,r16\nw2: lds r17,0xB6\n andi r17,0x1F\n brne w2"),
            ("Timer/Counter2 compare A", 0x1A, Async(0xB3, 0x02)),
            ("Timer/Counter2 compare B", 0x1C, Async(0xB4, 0x04)),
        };
        foreach (var mode in new[] { Mode.AdcNoiseReduction, Mode.PowerSave, Mode.ExtendedStandby })
            foreach (var (name, vector, setup) in sources)
                yield return new TestCaseData(mode, vector, setup).SetName($"{mode}: {name}, asynchronous, wake-up from the timer clock edge");
    }

    [TestCaseSource(nameof(AsyncCases))]
    [Description("The fifth audit's finding, from Audit5M2560W2_WakeUp_FindingTests.AsyncTimer2WakeUpStartsOnTheTimerClock, the flag taken after the SLEEP whether asleep or halted. " +
                 "20.8: \"When the interrupt condition is met, the wake up process is started on the following cycle of the timer clock ... " +
                 "After wake-up, the MCU is halted for four cycles\"; 11.7 extended standby is power-save with the oscillator running. " +
                 "The flag is set in E + 3 for the timer clock edge E; the vector belongs in E + S + 4 + 5")]
    public void AsyncTimer2WakeUpStartsOnTheTimerClock(Mode mode, int vector, string setup)
    {
        var mega = Board(vector, setup, mode);
        ulong flagAt = 0;
        RunToSleep(mega);
        // The first flag after the SLEEP: with no start-up time it is set in the four cycles the MCU is halted for, no
        // longer asleep
        mega.Cpu.InterruptFlagRaised += c => { if (flagAt == 0 && c.Address == vector) flagAt = mega.Cpu.EventCycle; };
        mega.RunToBreak(10_000_000);
        Assert.That(flagAt, Is.Not.Zero, "the flag was set during the sleep");
        var edge = flagAt - 3;
        Assert.That((mega.Cpu.Pc, mega.Cpu.Cycles), Is.EqualTo(((uint)vector, edge + StartUp(mode) + 9)), "(the vector's first instruction, its cycle)");
    }

    // Both megas, each source and mode: the wake-up starts on the timer clock that follows the condition (E, the flag
    // three cycles later), the vector's first instruction runs in E + S + 9, and an LDS of TCNT2 there reads the count
    // as 20.8 gives it: "TCNT2 will read as the previous value (before entering sleep) until the next rising TOSC1 edge",
    // the current one (advanced by one past the condition: OCR2x + 1, or 1 after the overflow) once one has come
    public static IEnumerable<TestCaseData> BothMegas()
    {
        foreach (var mega in new[] { false, true })
            foreach (var mode in new[] { Mode.AdcNoiseReduction, Mode.PowerSave, Mode.ExtendedStandby })
                foreach (var (name, mask) in new[] { ("overflow", 0x01), ("compare A", 0x02), ("compare B", 0x04) })
                    yield return new TestCaseData(mega, mode, mask).SetName($"{(mega ? "Mega" : "Uno")} {mode}: Timer/Counter2 {name}");
    }

    [TestCaseSource(nameof(BothMegas))]
    public void WakeUpStartsOnTheFollowingTimerClockAndTheRoutineReadsTcnt2(bool isMega, Mode mode, int mask)
    {
        AvrTestSimulation sim = isMega ? new ArduinoMegaSimulation() : new ArduinoUnoSimulation();
        // Vectors (words): TIMER2 COMPA, COMPB, OVF
        var vector = mask switch { 0x01 => isMega ? 0x1E : 0x12, 0x02 => isMega ? 0x1A : 0x0E, _ => isMega ? 0x1C : 0x10 };
        sim.WithAsm($@"
            jmp main
            .org {vector * 2}
            lds r20, 0xB2
            ldi r24, 200
        d:  dec r24
            nop
            brne d              ; 799 cycles: a rising TOSC1 edge has come
            lds r21, 0xB2
            break
            .org 0x200
        main:
            ldi r16, 0x08
            out 0x3E, r16
            ldi r16, 0xFF
            out 0x3D, r16
            ldi r16, 0x20
            sts 0xB6, r16       ; ASSR: AS2
            ldi r16, 10
            sts 0xB3, r16       ; OCR2A
            sts 0xB4, r16       ; OCR2B
            ldi r16, 0x01
            sts 0xB1, r16       ; TCCR2B: clkT2S/1
            ldi r16, {mask}
            sts 0x70, r16       ; TIMSK2
        w2: lds r17, 0xB6
            andi r17, 0x1F
            brne w2
            ldi r16, {(int)mode}
            out 0x33, r16
            sei
            sleep
            break
        ");
        sim.RunUntil(m => m.Cpu.IsSleeping, 10_000);
        var tcntAtSleep = sim.Cpu.ReadData(0xB2);
        ulong flagAt = 0;
        sim.Cpu.InterruptFlagRaised += c => { if (flagAt == 0 && c.Address == vector) flagAt = sim.Cpu.EventCycle; };
        sim.RunToBreak(10_000_000);
        var edge = flagAt - 3;
        var startUp = mode switch { Mode.PowerSave => (ulong)sim.Cpu.OscillatorStartUpCycles, Mode.ExtendedStandby => 6UL, _ => 0UL };
        // Halted four cycles, then the entry: five cycles with the ATmega2560's three-byte PC, four on the ATmega328P
        var entry = isMega ? 5UL : 4UL;
        var vectorCycle = sim.Cpu.Cycles - 2 - 1 - 799 - 2;
        // The count at the following timer clock (E): one past the condition
        var atE = mask == 0x01 ? 1 : 11;
        // One TOSC1 cycle is 488.28 CPU cycles; the second read lands 802 cycles after the first
        var ticks = (int)((sim.Cpu.Cycles - edge) * 32768 / 16_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Pc, Is.EqualTo((uint)vector + 8), "the routine's BREAK");
            Assert.That(vectorCycle, Is.EqualTo(edge + startUp + 4 + entry), "the vector's first instruction in E + S + 4 + the entry");
            Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(tcntAtSleep), "TCNT2 read at once: the value before the sleep, no TOSC1 edge since clkI/O is back");
            Assert.That((int)sim.Cpu.ReadData(21), Is.InRange(atE + ticks - 1, atE + ticks), "TCNT2 after a TOSC1 edge: advanced past the condition by one and by the clocks since");
        });
    }
}
