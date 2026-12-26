using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 datasheet (2586Q) 15.5.3 USISIF, on the <see cref="ATtiny85Simulation"/> preset: the flag is the
/// start condition interrupt flag whatever set it, and "A start condition interrupt will wakeup the processor from all
/// sleep modes".
/// </summary>
[TestFixture]
public class Audit5UsiTiny85StartInterruptWakeTests
{
    [TestCase("0x20", Description = "idle")]
    [TestCase("0x28", Description = "ADC noise reduction")]
    [TestCase("0x30", Description = "power-down")]
    [Description("15.5.3 USISIF: \"When three-wire mode or output disable mode has been selected any edge on the SCK pin will set the flag. If USISIE bit in USICR and the Global Interrupt Enable Flag are set, an interrupt will be generated when this flag is set ... A start condition interrupt will wakeup the processor from all sleep modes\": a USCK edge in three-wire mode takes USI_START (0x000D) and wakes the chip")]
    public void UsckEdgeInThreeWireModeWakesFromEverySleepMode(string mcucr)
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(2, false);
        tiny.WithAsm(@"
            rjmp main
            .org 0x1A               ; USI_START, word 0x000D
            rjmp start
        start:
            inc r21
            ldi r17, 0x80
            out 0x0E, r17          ; clear USISIF
            reti
        main:
            ldi r16, 0x90          ; USISIE | USIWM0: three-wire, no clock
            out 0x0D, r16
            ldi r16, 0xF0
            out 0x0E, r16
            ldi r16, " + mcucr + @"
            out 0x35, r16          ; MCUCR: SE and the mode
            sei
            sleep
            ldi r22, 1
        halt:
            rjmp halt
        ");
        tiny.RunCycles(200);
        Assert.That(tiny.Cpu.IsSleeping, Is.True, "asleep");
        Assert.That(tiny.Data[21], Is.Zero);
        tiny.PortB.SetPinValue(2, true);
        tiny.RunMilliseconds(0.5);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[21], Is.EqualTo(1), "USI_START served");
            Assert.That(tiny.Data[22], Is.EqualTo(1), "woken: the instruction after SLEEP ran");
        });
    }
}
