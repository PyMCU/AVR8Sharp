using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>Compiled C that uses <c>avr/sleep.h</c>: the main loop must pass once per wake-up, not flat out.</summary>
[TestFixture]
public class SleepFirmwareTests
{
    // avr-gcc 8.5 -Os for the ATmega328P:
    //   ISR(TIMER0_OVF_vect) { GPIOR0++; }
    //   TCCR0B = clk/64; TIMSK0 = TOIE0; set_sleep_mode(SLEEP_MODE_IDLE); sei();
    //   for (;;) { sleep_mode(); (*(volatile unsigned int *)0x0700)++; }
    private const string SleepIdle = """
        :100000000C9434000C943E000C943E000C943E0082
        :100010000C943E000C943E000C943E000C943E0068
        :100020000C943E000C943E000C943E000C943E0058
        :100030000C943E000C943E000C943E000C943E0048
        :100040000C9440000C943E000C943E000C943E0036
        :100050000C943E000C943E000C943E000C943E0028
        :100060000C943E000C943E0011241FBECFEFD8E04C
        :10007000DEBFCDBF0E944A000C9464000C940000C7
        :100080008F938FB78F938EB38F5F8EBB8F918FBF00
        :100090008F91189583E085BD81E080936E0083B7D2
        :1000A000817F83BF789483B7816083BF889583B74E
        :1000B0008E7F83BF809100079091010701969093F6
        :0C00C000010780930007EFCFF894FFCFFA
        :00000001FF
        """;

    // avr-gcc 8.5 -Os for the ATmega328P:
    //   ISR(WDT_vect) { GPIOR0++; }   ISR(TIMER0_OVF_vect) { GPIOR1++; }
    //   TCCR0B = clk/64; TIMSK0 = TOIE0;                        // Timer0 as the Arduino core leaves it
    //   MCUSR = 0; WDTCSR = WDCE | WDE; WDTCSR = WDIE | WDP2 | WDP1;   // watchdog interrupt every second
    //   set_sleep_mode(SLEEP_MODE_PWR_DOWN); sei();
    //   for (;;) { sleep_mode(); (*(volatile unsigned int *)0x0700)++; }
    private const string SleepPowerDown = """
        :100000000C9434000C943E000C943E000C943E0082
        :100010000C943E000C943E000C9440000C943E0066
        :100020000C943E000C943E000C943E000C943E0058
        :100030000C943E000C943E000C943E000C943E0048
        :100040000C944A000C943E000C943E000C943E002C
        :100050000C943E000C943E000C943E000C943E0028
        :100060000C943E000C943E0011241FBECFEFD8E04C
        :10007000DEBFCDBF0E9454000C9476000C940000AB
        :100080008F938FB78F938EB38F5F8EBB8F918FBF00
        :100090008F9118958F938FB78F938AB58F5F8ABD95
        :1000A0008F918FBF8F91189583E085BD81E08093FC
        :1000B0006E0014BE88E18093600086E48093600047
        :1000C00083B7817F846083BF789483B7816083BF67
        :1000D000889583B78E7F83BF809100079091010739
        :1000E00001969093010780930007EFCFF894FFCF1C
        :00000001FF
        """;

    [Test]
    public void SleepMode_PowerDown_OnlyTheWatchdogWakesTheChip()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(SleepPowerDown);

        uno.RunMilliseconds(3500);

        var passes = uno.Data[0x700] | uno.Data[0x701] << 8;
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[0x3E], Is.EqualTo(3), "watchdog interrupts, one a second");
            Assert.That(passes, Is.EqualTo(3), "the Timer0 tick did not wake the chip");
            Assert.That(uno.Data[0x4A], Is.Zero, "Timer0 stood still: its clock stops in power-down");
            Assert.That(uno.Cpu.SleepMode, Is.EqualTo(AVR8Sharp.Core.SleepMode.PowerDown));
        });
    }

    [Test(Description = "A host that steps the chip a few hundred cycles at a time sees the same sleep: every step ends on its cycle, also in the middle of a wake-up")]
    public void SleepMode_PowerDown_InShortSteps()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(SleepPowerDown);
        var whole = new ArduinoUnoSimulation();
        whole.WithHex(SleepPowerDown);
        whole.RunCycles(56_000_000);

        // 363 cycles: one step of a circuit simulator at 44.1 kHz
        var late = 0L;
        for (var target = 363L; target <= 56_000_000; target += 363)
        {
            uno.RunCycles(target - (long)uno.Cpu.Cycles);
            late = Math.Max(late, (long)uno.Cpu.Cycles - target);
        }
        uno.RunCycles(56_000_000 - (long)uno.Cpu.Cycles);

        Assert.Multiple(() =>
        {
            Assert.That(late, Is.LessThan(8), "no step ran on past its end by more than an instruction");
            Assert.That(uno.Data[0x3E], Is.EqualTo(3), "watchdog interrupts");
            Assert.That(uno.Data[0x700] | uno.Data[0x701] << 8, Is.EqualTo(3));
            Assert.That(uno.Cpu.Cycles, Is.EqualTo(whole.Cpu.Cycles));
            Assert.That(uno.Cpu.Pc, Is.EqualTo(whole.Cpu.Pc));
        });
    }

    [Test(Description = "A timed run whose condition comes true as the chip falls asleep returns, and leaves the CPU's sleep limit as it found it")]
    public void RunUntilMs_ReturnsWhenTheSleepItselfSatisfiesIt()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(SleepPowerDown);

        uno.RunUntilMs(s => s.Cpu.IsSleeping, maxMs: 100);

        Assert.Multiple(() =>
        {
            Assert.That(uno.Cpu.IsSleeping, Is.True);
            Assert.That(uno.Cpu.SleepLimit, Is.Zero);
            Assert.That(uno.Cpu.Cycles, Is.LessThan(16_000UL), "at the SLEEP, not at the end of the 100 ms");
        });
    }

    [Test(Description = "Runs that count instructions pass a sleep too: a second asleep costs a handful of them, not sixteen million")]
    public void SleepMode_PowerDown_InstructionBudgetedRunsPassTheSleep()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(SleepPowerDown);

        uno.RunUntil(s => s.Data[0x3E] == 2);   // the default budget of 100,000 instructions
        var afterTwo = uno.Cpu.Cycles;
        uno.RunInstructions(1000);

        Assert.Multiple(() =>
        {
            // 131,072 cycles of the 128 kHz oscillator a period, and the start-up time before the second handler
            Assert.That(afterTwo, Is.InRange(2 * 16_384_000UL, 2 * 16_384_000UL + 20_000), "two periods of the watchdog");
            Assert.That(uno.Data[0x3E], Is.GreaterThan(2), "and more of them in the next thousand instructions");
        });
    }

    [Test]
    public void SleepMode_Idle_OnePassPerTimerInterrupt()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(SleepIdle);

        uno.RunMilliseconds(100);   // Timer0 overflows every 16,384 cycles: 97 times in 100 ms

        var passes = uno.Data[0x700] | uno.Data[0x701] << 8;
        var overflows = uno.Data[0x3E];   // GPIOR0
        Assert.Multiple(() =>
        {
            Assert.That(overflows, Is.EqualTo(97));
            Assert.That(passes, Is.EqualTo(97));
            Assert.That(uno.Cpu.IsSleeping, Is.True);
        });
    }
}
