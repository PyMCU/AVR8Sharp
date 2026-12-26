using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Compiled C on the ATtiny85 that writes TCNT1 and reads it back. "The read back values are delayed for the
/// Timer/Counter1 (TCNT1) register and flags (OCF1A, OCF1B, and TOV1), because of the input and output
/// synchronization" (datasheet 12.2 and Figure 12-2): on the system clock a write is in the counter from the third
/// cycle after the OUT and an IN sees it from the fourth, so OUT, IN reads the old count and OUT, three NOPs, IN the
/// written one.
/// </summary>
[TestFixture]
public class Attiny85Timer1SynchronisationFirmwareTests
{
    // avr-gcc 8.5 -Os for the ATtiny85:
    //   TCNT1 = 0x55; a = TCNT1;                             // out 0x2f, r24; in r25, 0x2f
    //   TCNT1 = 0xAA; nop; nop; nop; b = TCNT1;              // out 0x2f, r24; nop; nop; nop; in r24, 0x2f
    //   *(volatile uint8_t *)0x0100 = a; *(volatile uint8_t *)0x0101 = b; for (;;) {}
    private const string ReadBack = """
        :100000000EC015C014C013C012C011C010C00FC064
        :100010000EC00DC00CC00BC00AC009C008C011241E
        :100020001FBECFE5D2E0DEBFCDBF02D00FC0E8CF0C
        :1000300085E58FBD9FB58AEA8FBD000000000000F6
        :100040008FB59093000180930101FFCFF894FFCF0B
        :00000001FF
        """;

    [Test]
    public void ReadingTcnt1BackTakesThreeClocks()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithHex(ReadBack);

        tiny.RunCycles(200);

        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[0x100], Is.Zero, "IN right after OUT: the count from before the write");
            Assert.That(tiny.Data[0x101], Is.EqualTo(0xaa), "IN three NOPs after OUT");
        });
    }
}
