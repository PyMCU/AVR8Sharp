using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 datasheet (2586Q), checked as the ATtiny84 finding: same sentences. 7.3 Power Reduction Register: the PRR works "by stopping the clock to individual
/// peripherals. The current state of the peripheral is frozen ... Module shutdown can be used in Idle mode and Active mode ...
/// In all other sleep modes, the clock is already stopped"; 7.5.2 PRUSI: "shuts down the USI by stopping the clock to the
/// module"; 7.1.2 ADC Noise Reduction "halts clkI/O, clkCPU, and clkFLASH"; 7.1.3 Power-down "halts all generated clocks,
/// allowing operation of asynchronous modules only". Of the USI only the start condition detector is called asynchronous
/// (15.3.5). So in ADC noise reduction and power-down the USI's counter and data register are frozen, as with PRUSI: USCK
/// edges neither count nor shift.
/// </summary>
[TestFixture]
public class Audit5UsiTiny85SleepCountFindingTests
{
    const int USISR = 0x2E, USIDR = 0x2F;
    const byte DI = 0, USCK = 2;

    [TestCase("0x28", "0x18", Description = "ATtiny85 7.3 / 7.1.2: in ADC noise reduction the USI's clock is stopped: 16 USCK edges in three-wire mode, external clock, leave USICNT, USIOIF and USIDR as they were")]
    [TestCase("0x30", "0x98", Description = "ATtiny85 7.3 / 7.1.3: in power-down (USISIE set, so the pins are not clamped) the same edges leave the counter and USIDR as they were")]
    public void UsckEdgesDoNotClockTheUsiWhileItsClockIsStopped(string mcucr, string usicr)
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(DI, true);
        tiny.PortB.SetPinValue(USCK, false);
        tiny.WithAsm(@"
            rjmp main
            .org 0x1E
            reti
            reti
        main:
            ldi r16, " + usicr + @"   ; USIWM0 | USICS1 (and USISIE in power-down)
            out 0x0D, r16
            ldi r16, " + mcucr + @"
            out 0x35, r16
            sleep
        loop:
            rjmp loop
        ");
        tiny.RunCycles(100);
        Assert.That(tiny.Cpu.IsSleeping, Is.True);
        for (var edge = 0; edge < 16; edge++)
        {
            tiny.PortB.SetPinValue(USCK, edge % 2 == 0);
            tiny.RunCycles(50);
        }

        Assert.Multiple(() =>
        {
            Assert.That(tiny.Cpu.IsSleeping, Is.True, "still asleep");
            Assert.That(tiny.Data[USISR] & 0x4F, Is.Zero, "USICNT and USIOIF unchanged");
            Assert.That(tiny.Data[USIDR], Is.Zero, "USIDR not shifted");
        });
    }
}
