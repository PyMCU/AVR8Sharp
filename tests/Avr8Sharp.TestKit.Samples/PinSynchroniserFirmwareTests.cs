using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Compiled C that reads back a pin it has just written: "When reading back a software assigned pin value, a nop
/// instruction must be inserted ... The out instruction sets the SYNC LATCH signal at the positive edge of the clock.
/// In this case, the delay tpd through the synchronizer is 1 system clock period" (ATmega328P datasheet, 14.2.4 and
/// Figure 14-4). Without the nop the IN reads the level from before the OUT.
/// </summary>
[TestFixture]
public class PinSynchroniserFirmwareTests
{
    // avr-gcc 8.5 -Os for the ATmega328P:
    //   DDRB = _BV(PB0);
    //   PORTB = _BV(PB0); uint8_t without = PINB;                    // out 0x05, r24; in r25, 0x03
    //   PORTB = 0; __builtin_avr_nop(); __builtin_avr_nop();
    //   PORTB = _BV(PB0); __builtin_avr_nop(); uint8_t with = PINB;  // out 0x05, r24; nop; in r24, 0x03
    //   *(volatile uint8_t *)0x0700 = without; *(volatile uint8_t *)0x0701 = with; for (;;) {}
    private const string ReadBack = """
        :100000000C9434000C943E000C943E000C943E0082
        :100010000C943E000C943E000C943E000C943E0068
        :100020000C943E000C943E000C943E000C943E0058
        :100030000C943E000C943E000C943E000C943E0048
        :100040000C943E000C943E000C943E000C943E0038
        :100050000C943E000C943E000C943E000C943E0028
        :100060000C943E000C943E0011241FBECFEFD8E04C
        :10007000DEBFCDBF0E9440000C944F000C940000E6
        :1000800081E084B985B993B115B80000000085B945
        :10009000000083B19093000780930107FFCFF8948D
        :0200A000FFCF90
        :00000001FF
        """;

    [Test]
    public void ReadingBackAnOutputNeedsANop()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(ReadBack);

        uno.RunCycles(200);

        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[0x700] & 1, Is.Zero, "PINB0 read right after the OUT that sets it");
            Assert.That(uno.Data[0x701] & 1, Is.EqualTo(1), "PINB0 read one nop after the OUT");
            Assert.That(uno.PortB.GetPinState(0), Is.EqualTo(AVR8Sharp.Core.Peripherals.PinState.High), "the pin itself");
        });
    }
}
