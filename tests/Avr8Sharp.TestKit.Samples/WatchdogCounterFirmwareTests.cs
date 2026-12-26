using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>Only WDR restarts the watchdog counter, by firmware on the Mega preset (ATmega2560 12.4.2).</summary>
[TestFixture]
public class WatchdogCounterFirmwareTests
{
    [Test(Description = "ATmega2560 12.4.2: \"In normal operation mode, it is required that the system uses the WDR - Watchdog Timer Reset - " +
                        "instruction to restart the counter before the time-out value is reached. If the system doesn't restart the " +
                        "counter, an interrupt or system reset will be issued.\" Interrupt mode at 16 ms; the firmware writes " +
                        "WDTCSR = WDIE every 8 ms for 40 ms and never executes WDR: WDIF is set.")]
    public void WritingWdtcsrDoesNotRestartTheCounter()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            CLI
            LDI r16, 0x40
            STS 0x60, r16      ; WDIE: interrupt mode, 16 ms
            LDI r18, 5
        outer:
            LDI r24, lo8(32000)
            LDI r25, hi8(32000)
        inner:
            SBIW r24, 1        ; 4 cycles an iteration: 8 ms at 16 MHz
            BRNE inner
            STS 0x60, r16      ; WDIE again, WDIF written 0: no WDR
            DEC r18
            BRNE outer
            LDS r20, 0x60
            BREAK");
        mega.RunToBreak(1_000_000);
        Assert.That(mega.Data[20] & 0x80, Is.EqualTo(0x80), "40 ms without WDR: the 16 ms time-out has set WDIF");
    }
}
