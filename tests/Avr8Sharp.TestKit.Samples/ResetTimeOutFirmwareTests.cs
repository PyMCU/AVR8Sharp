using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// "To ensure sufficient VCC, the device issues an internal reset with a time-out delay (tTOUT) after the device reset
/// is released by all other reset sources", and "The start-up sequence for the clock includes both the time-out delay
/// and the start-up time when the device starts up from reset" (ATmega328P, Clock Start-up Sequence). The Uno's low fuse
/// 0xFF selects a crystal with "16K CK" from power-down and "14CK + 65ms" (8K watchdog oscillator cycles) from reset.
/// </summary>
[TestFixture]
public class ResetTimeOutFirmwareTests
{
    // 16K CK + 14 CK + 8,192 cycles of the 128 kHz watchdog oscillator, at 16 MHz
    private const long UnoResetDelay = 16_384 + 14 + 1_024_000;

    // avr-gcc 8.5 -Os for the ATmega328P:
    //   DDRB = _BV(PB5); PORTB = _BV(PB5); GPIOR0++; MCUSR = 0; wdt_enable(WDTO_15MS); PORTB = 0; for (;;);
    private const string WatchdogLoop = """
        :100000000C9434000C943E000C943E000C943E0082
        :100010000C943E000C943E000C943E000C943E0068
        :100020000C943E000C943E000C943E000C943E0058
        :100030000C943E000C943E000C943E000C943E0048
        :100040000C943E000C943E000C943E000C943E0038
        :100050000C943E000C943E000C943E000C943E0028
        :100060000C943E000C943E0011241FBECFEFD8E04C
        :10007000DEBFCDBF0E9440000C9453000C940000E2
        :1000800080E284B985B98EB38F5F8EBB14BE88E1E0
        :1000900098E00FB6F894A895809360000FBE9093F7
        :0A00A000600015B8FFCFF894FFCF01
        :00000001FF
        """;

    [Test(Description = "A watchdog reset restarts the firmware the time-out later: 16 ms, then 16K CK + 14 CK + 65 ms")]
    public void Uno_WatchdogResetRestartsTheFirmwareAfterTheTimeOut()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(WatchdogLoop);
        var led = new PinEdges(uno, uno.PortB, 5);

        uno.RunMilliseconds(100);

        var rises = led.Rises;
        Assert.That(rises, Has.Count.EqualTo(2), "two boots in 100 ms");
        var firstBoot = (long)rises[0];
        var fall = (long)led.Edges.First(e => !e.High).Cycle;
        // From the fall the watchdog runs its 256,000 cycles (it was restarted by the STS two cycles before), the reset
        // is held, and the firmware runs from the reset vector to the rise as it did at power-on
        Assert.That((long)rises[1] - fall, Is.EqualTo(256_000 + UnoResetDelay + firstBoot - 2).Within(4), "cycles from the fall to the next boot");
    }

    [Test(Description = "Reset() passes the time-out before it returns: the clock shows it and the next run executes from the first instruction")]
    public void Uno_ResetPassesTheTimeOut()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(WatchdogLoop);
        uno.RunMilliseconds(1);
        var before = uno.Cpu.Cycles;

        uno.Reset();

        Assert.Multiple(() =>
        {
            Assert.That((long)(uno.Cpu.Cycles - before), Is.EqualTo(UnoResetDelay));
            Assert.That(uno.Cpu.InReset, Is.False);
            Assert.That(uno.Cpu.Pc, Is.Zero);
        });
        uno.RunMilliseconds(1);
        Assert.That(uno.PortB.GetPinState(5), Is.Not.EqualTo(AVR8Sharp.Core.Peripherals.PinState.Input), "the firmware ran after the reset");
    }
}
