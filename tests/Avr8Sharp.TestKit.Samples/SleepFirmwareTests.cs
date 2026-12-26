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
