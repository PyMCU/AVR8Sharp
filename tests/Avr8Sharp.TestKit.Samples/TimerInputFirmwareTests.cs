using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Compiled C that clocks Timer1 from T1 and captures it from ICP1. "The synchronization and edge detector logic
/// introduces a delay of 2.5 to 3.5 system clock cycles from an edge has been applied to the T1/T0 pin to the counter
/// is updated", and ICP1 is "sampled using the same technique as for the T1 pin" (ATmega328P datasheet, 17.3 and
/// 16.6): three cycles from an edge the host applies on a cycle. Both firmwares wait in idle sleep, where the timers
/// run and every clock event is served on its own cycle.
/// </summary>
[TestFixture]
public class TimerInputFirmwareTests
{
    // avr-gcc 8.5 -Os for the ATmega328P:
    //   TCCR1B = _BV(CS12) | _BV(CS11) | _BV(CS10);   // clocked by the rising edges of T1 (PD5)
    //   set_sleep_mode(SLEEP_MODE_IDLE); sleep_enable(); for (;;) sleep_cpu();
    private const string CountT1 = """
        :100000000C9434000C943E000C943E000C943E0082
        :100010000C943E000C943E000C943E000C943E0068
        :100020000C943E000C943E000C943E000C943E0058
        :100030000C943E000C943E000C943E000C943E0048
        :100040000C943E000C943E000C943E000C943E0038
        :100050000C943E000C943E000C943E000C943E0028
        :100060000C943E000C943E0011241FBECFEFD8E04C
        :10007000DEBFCDBF0E9440000C944B000C940000EA
        :1000800087E08093810083B7817F83BF83B78160DE
        :0A00900083BF8895FECFF894FFCFE0
        :00000001FF
        """;

    // avr-gcc 8.5 -Os for the ATmega328P:
    //   ISR(TIMER1_CAPT_vect) { uint8_t n = COUNT; if (n < 8) { STAMPS[n] = ICR1; COUNT = n + 1; } }
    //   TCCR1B = _BV(ICES1) | _BV(CS10); TIMSK1 = _BV(ICIE1); set_sleep_mode(SLEEP_MODE_IDLE); sei();
    //   for (;;) sleep_mode();
    //   with STAMPS the 16-bit words from 0x0700 and COUNT the byte at 0x0710
    private const string CaptureIcp1 = """
        :100000000C9434000C943E000C943E000C943E0082
        :100010000C943E000C943E000C943E000C943E0068
        :100020000C943E000C943E000C9440000C943E0056
        :100030000C943E000C943E000C943E000C943E0048
        :100040000C943E000C943E000C943E000C943E0038
        :100050000C943E000C943E000C943E000C943E0028
        :100060000C943E000C943E0011241FBECFEFD8E04C
        :10007000DEBFCDBF0E9461000C9473000C940000A1
        :100080002F932FB72F933F938F93EF93FF938091ED
        :100090001007883070F4E82FF0E0EE0FFF1FF95FD3
        :1000A0002091860030918700318320838F5F809379
        :1000B0001007FF91EF918F913F912F912FBF2F91BB
        :1000C000189581E48093810080E280936F0083B76C
        :1000D000817F83BF789483B7816083BF889583B71E
        :0A00E0008E7F83BFF8CFF894FFCFA6
        :00000001FF
        """;

    private const ushort TCNT1 = 0x84;

    private static int Tcnt1(ArduinoUnoSimulation uno)
    {
        var low = uno.Cpu.ReadData(TCNT1);
        return low | uno.Cpu.ReadData(TCNT1 + 1) << 8;
    }

    [Test]
    public void T1Pulses_EachCountsThreeCyclesAfterItsEdge_AtTheFastestRateAllowed()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(CountT1);
        uno.RunCycles(1000);

        // 50 pulses with half periods of two cycles, "longer than one system clock cycle"
        var start = uno.Cpu.Cycles + 100;
        for (var k = 0UL; k < 50; k++)
        {
            uno.PortD.SetPinValue(5, true, start + 4 * k);
            uno.PortD.SetPinValue(5, false, start + 4 * k + 2);
        }

        uno.RunCycles((long)(start + 2 - uno.Cpu.Cycles));
        var beforeCount = Tcnt1(uno);
        uno.RunCycles(1);
        var afterCount = Tcnt1(uno);
        uno.RunCycles(4 * 50 + 10);

        Assert.Multiple(() =>
        {
            Assert.That(beforeCount, Is.Zero, "TCNT1 two cycles after the first edge");
            Assert.That(afterCount, Is.EqualTo(1), "TCNT1 three cycles after the first edge");
            Assert.That(Tcnt1(uno), Is.EqualTo(50), "every pulse counted");
        });
    }

    [Test]
    public void Icp1Period_StampsAreExactlyOnePeriodApart_AndThreeCyclesLate()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(CaptureIcp1);
        uno.RunCycles(1000);
        var reference = uno.Cpu.Cycles;
        var tcntAtReference = Tcnt1(uno);

        const ulong Period = 1000;
        var first = reference + 1000;
        for (var k = 0UL; k < 6; k++)
        {
            uno.PortB.SetPinValue(0, true, first + k * Period);
            uno.PortB.SetPinValue(0, false, first + k * Period + Period / 2);
        }
        uno.RunCycles((long)(7 * Period));

        var stamps = Enumerable.Range(0, uno.Data[0x710]).Select(k => uno.Data[0x700 + 2 * k] | uno.Data[0x701 + 2 * k] << 8).ToArray();
        var expected = Enumerable.Range(0, 6).Select(k => (int)((ulong)tcntAtReference + first + (ulong)k * Period + 3 - reference) & 0xffff).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(stamps.Zip(stamps.Skip(1), (a, b) => (b - a) & 0xffff), Is.All.EqualTo((int)Period), "periods");
            Assert.That(stamps, Is.EqualTo(expected), "TCNT1 three cycles after each edge");
        });
    }
}
