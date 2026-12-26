using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>TestKit runs that end while a reset still holds the chip.</summary>
[TestFixture]
public class ResetHoldRunTests
{
    // ldi r16, WDCE|WDE; sts WDTCSR; ldi r16, WDE; sts WDTCSR (16 ms, reset mode); rjmp .
    private const string WatchdogResetLoop = @"
        ldi r16, 0x18
        sts 0x60, r16
        ldi r16, 0x08
        sts 0x60, r16
    loop:
        rjmp loop";

    [Test(Description = "A RunUntilMs that times out inside a reset hold must not pass the rest of the hold")]
    public void RunUntilMs_TimingOutInTheHold_StopsAtItsTarget()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(WatchdogResetLoop);
        var start = uno.Cpu.Cycles;

        // The watchdog resets the chip at 16 ms; the hold lasts 65 ms more. 20 ms ends in the hold.
        Assert.Throws<TimeoutException>(() => uno.RunUntilMs(_ => false, 20));

        var target = start + 20 * 16_000UL;
        Assert.Multiple(() =>
        {
            Assert.That(uno.Cpu.Cycles, Is.LessThanOrEqualTo(target), "cycles after a 20 ms RunUntilMs");
            Assert.That(uno.Cpu.InReset, Is.True, "the rest of the hold is left to the next run");
        });
    }
}

