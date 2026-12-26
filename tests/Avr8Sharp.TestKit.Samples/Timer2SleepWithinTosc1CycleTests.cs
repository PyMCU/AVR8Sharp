using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// A sleep entered too soon after Timer/Counter2 on its crystal woke the chip, on the presets and their oscillator
/// start-up. The two datasheets measure from different moments and say different things.
/// ATmega2560 20.8: "The interrupt logic needs one TOSC1 cycle to be reset. If the time between wake-up and re-entering
/// sleep mode is less than one TOSC1 cycle, the interrupt will not occur, and the device will fail to wake up", where
/// the wake-up comes after the start-up time and before the halt: "After wake-up, the MCU is halted for four cycles"
/// (20.8), "halted for four cycles in addition to the start-up time" (11.1). The TOSC1 cycle (488.28 CPU cycles at
/// 16 MHz) is counted from the end of the start-up, the four cycles of the halt included.
/// ATmega328P 18.9: "If re-entering sleep mode within the TOSC1 cycle, the interrupt will immediately occur and the
/// device wake up again. The result is multiple interrupts and wake-ups within one TOSC1 cycle from the first
/// interrupt": counted from the interrupt, so with the crystal's 16K CK start-up it is over before the CPU runs, and
/// with a 6 CK start-up it is not.
/// </summary>
[TestFixture]
public class Timer2SleepWithinTosc1CycleTests
{
    // The overflow wakes the chip; the main line spends "delay" loops of 3 cycles awake before it sleeps again
    private static string Loop(int ovf, int smcr, int delay) => $@"
        .org 0
        jmp main
        .org {ovf}
        inc r21
        reti
main:   ldi r16, 0x20
        sts 0xb6, r16       ; ASSR = AS2
        ldi r16, 0x01
        sts 0xb1, r16       ; TCCR2B: the crystal undivided, an overflow every 125,000 cycles
        sts 0x70, r16       ; TIMSK2 = TOIE2
wait:   lds r17, 0xb6
        andi r17, 0x1f
        brne wait
        ldi r16, {smcr}
        out 0x33, r16
        sei
loop:   sleep
        inc r20
        ldi r24, {delay}
d:      dec r24
        brne d
        rjmp loop
";

    [Test(Description = "ATmega2560 20.8 with the Mega's 16K CK start-up: back in power-save some ten cycles after the wake-up, " +
                        "within one TOSC1 cycle of it, the first overflow wakes the device and no later one does")]
    public void MegaPowerSaveReenteredRightAfterTheStartUpFailsToWakeUp()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Timer2AsyncSleepBothChipsTests.OverflowLoop(0x3c, 0x07, false));
        mega.RunCycles(1_100_000);
        Assert.That(mega.Data[21], Is.EqualTo(1));
    }

    // From the wake-up to the SLEEP: the four cycles of the halt, five of the interrupt response, RETI (5), INC (1), LDI (1),
    // the loop (3 n - 1), RJMP (2) and one more: SLEEP runs in cycle W + 3 n + 18, and the chip is awake 3 n + 19 cycles,
    // to the end of SLEEP's own. A TOSC1 cycle is 488.28 of them: n = 156 is awake 487, n = 158 is awake 493
    [TestCase(156, 1, TestName = "MegaAwake487CyclesFromTheWakeUpFailsToWakeUp")]
    [TestCase(158, 8, TestName = "MegaAwake493CyclesFromTheWakeUpIsWokenByEachOverflow")]
    public void MegaBoundaryOfTheTosc1Cycle(int delay, int wakes)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Loop(0x3c, 0x07, delay));
        mega.RunCycles(1_100_000);
        Assert.That(mega.Data[21], Is.EqualTo(wakes));
    }

    [TestCase(16384, 8, TestName = "UnoWith16KCkStartUpIsWokenOncePerOverflow")]
    [TestCase(6, 8, TestName = "UnoWith6CkStartUpIsWokenAgainWithinTheTosc1CycleOfTheInterrupt")]
    [Description("ATmega328P 18.9: within the TOSC1 cycle of the interrupt a sleep entered again is ended by the same " +
                 "interrupt at once. With 16K CK the cycle is over when the CPU runs: one wake-up per overflow. With 6 CK " +
                 "the CPU is back in it: several wake-ups per overflow")]
    public void UnoReenteringWithinTheTosc1CycleOfTheInterrupt(int startUp, int overflows)
    {
        var uno = new ArduinoUnoSimulation();
        uno.Cpu.OscillatorStartUpCycles = startUp;
        uno.WithAsm(Timer2AsyncSleepBothChipsTests.OverflowLoop(0x24, 0x07, false));
        uno.RunCycles(1_100_000);
        if (startUp > 488) Assert.That(uno.Data[21], Is.EqualTo(overflows));
        else Assert.That(uno.Data[21], Is.GreaterThan(overflows), "more interrupts than overflows");
    }
}
