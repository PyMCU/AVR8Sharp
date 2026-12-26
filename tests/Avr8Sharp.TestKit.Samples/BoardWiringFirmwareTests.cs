using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The peripherals a board wires for itself, seen from compiled C: the power reduction register, the
/// configuration memory, the analog comparator and the USI.
/// </summary>
[TestFixture]
public class BoardWiringFirmwareTests
{
    // avr-gcc 8.5 -Os for the ATmega328P:
    //   ISR(WDT_vect) { GPIOR0++; }   ISR(TIMER0_OVF_vect) { GPIOR1++; }
    //   TCCR0B = clk/64; TIMSK0 = TOIE0;
    //   MCUSR = 0; WDTCSR = WDCE | WDE; WDTCSR = WDIE | WDP2;     // watchdog interrupt every 250 ms
    //   power_timer0_disable(); set_sleep_mode(SLEEP_MODE_IDLE); sei();
    //   for (;;) { sleep_mode(); (*(volatile unsigned int *)0x0700)++; }
    private const string IdleWithTimer0Off = """
        :100000000C9434000C943E000C943E000C943E0082
        :100010000C943E000C943E000C9440000C943E0066
        :100020000C943E000C943E000C943E000C943E0058
        :100030000C943E000C943E000C943E000C943E0048
        :100040000C944A000C943E000C943E000C943E002C
        :100050000C943E000C943E000C943E000C943E0028
        :100060000C943E000C943E0011241FBECFEFD8E04C
        :10007000DEBFCDBF0E9454000C947A000C940000A7
        :100080008F938FB78F938EB38F5F8EBB8F918FBF00
        :100090008F9118958F938FB78F938AB58F5F8ABD95
        :1000A0008F918FBF8F91189583E085BD81E08093FC
        :1000B0006E0014BE88E18093600084E48093600049
        :1000C0008091640080628093640083B7817F83BFE6
        :1000D000789483B7816083BF889583B78E7F83BF11
        :1000E00080910007909101070196909301078093FA
        :0800F0000007EFCFF894FFCFE9
        :00000001FF
        """;

    // avr-gcc 8.5 -Os for the ATmega328P, with avr/boot.h: at 0x0700 the three signature bytes
    // (boot_signature_byte_get 0, 2, 4), then the low, high and extended fuses (boot_lock_fuse_bits_get).
    private const string ReadSignatureAndFuses = """
        :100000000C9434000C943E000C943E000C943E0082
        :100010000C943E000C943E000C943E000C943E0068
        :100020000C943E000C943E000C943E000C943E0058
        :100030000C943E000C943E000C943E000C943E0048
        :100040000C943E000C943E000C943E000C943E0038
        :100050000C943E000C943E000C943E000C943E0028
        :100060000C943E000C943E0011241FBECFEFD8E04C
        :10007000DEBFCDBF0E9440000C946F000C940000C6
        :1000800091E230E020E0F901909357008491809351
        :10009000000742E050E0FA0190935700849180936A
        :1000A0000107E4E0F0E090935700949190930207E9
        :1000B00089E0F90180935700249120930307E3E03E
        :1000C000F0E080935700E491E0930407FA018093F5
        :1000D000570084918093050785EA8EBBFFCFF89483
        :0200E000FFCF50
        :00000001FF
        """;

    // avr-gcc 8.5 -Os for the ATmega328P:
    //   ISR(ANALOG_COMP_vect) { GPIOR0++; }
    //   ACSR = ACIE | ACIS1 | ACIS0; sei(); for (;;) GPIOR1 = ACSR;      // interrupt on a rising output edge
    private const string ComparatorRisingEdge = """
        :100000000C9434000C943E000C943E000C943E0082
        :100010000C943E000C943E000C943E000C943E0068
        :100020000C943E000C943E000C943E000C943E0058
        :100030000C943E000C943E000C943E000C943E0048
        :100040000C943E000C943E000C943E000C943E0038
        :100050000C943E000C943E000C943E000C94400026
        :100060000C943E000C943E0011241FBECFEFD8E04C
        :10007000DEBFCDBF0E944A000C9450000C940000DB
        :100080008F938FB78F938EB38F5F8EBB8F918FBF00
        :100090008F9118958BE080BF789480B78ABDFDCF93
        :0400A000F894FFCF02
        :00000001FF
        """;

    [Test]
    public void Uno_IdleWithTimer0SwitchedOffInPrr_OnlyTheWatchdogWakes()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(IdleWithTimer0Off);

        uno.RunMilliseconds(1100);

        var passes = uno.Data[0x700] | uno.Data[0x701] << 8;
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[0x3E], Is.EqualTo(4), "watchdog interrupts, one every 250 ms");
            Assert.That(passes, Is.EqualTo(4));
            Assert.That(uno.Data[0x4A], Is.Zero, "Timer0 has no clock: power_timer0_disable()");
        });
    }

    [Test]
    public void Uno_FirmwareReadsItsSignatureAndFuses()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(ReadSignatureAndFuses);

        uno.RunMilliseconds(1);

        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[0x3E], Is.EqualTo(0xA5), "the program finished");
            Assert.That(uno.Data[0x700..0x703], Is.EqualTo(new byte[] { 0x1E, 0x95, 0x0F }), "ATmega328P");
            Assert.That(uno.Data[0x703], Is.EqualTo(uno.SelfProgramming.LowFuse));
            Assert.That(uno.Data[0x704], Is.EqualTo(uno.SelfProgramming.HighFuse));
            Assert.That(uno.Data[0x705], Is.EqualTo(uno.SelfProgramming.ExtendedFuse));
        });
    }

    [Test]
    public void Uno_ComparatorInterruptOnARisingOutput()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(ComparatorRisingEdge);
        uno.Comparator.Ain0Volts = 1.0;
        uno.Comparator.Ain1Volts = 2.0;
        uno.RunMilliseconds(1);
        Assert.That(uno.Data[0x3E], Is.Zero);

        uno.Comparator.Ain0Volts = 3.0;
        uno.RunMilliseconds(1);

        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[0x3E], Is.EqualTo(1), "one interrupt for the rising edge");
            Assert.That(uno.Data[0x4A] & 0x20, Is.EqualTo(0x20), "ACO as the firmware reads it");
        });
    }

    [Test]
    public void ATtiny85_UsiDrivesDoInThreeWireMode()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(@"
            ldi r16, 0x02
            out 0x17, r16       ; DDRB: PB1 (DO) as output
            ldi r16, 0x80
            out 0x0F, r16       ; USIDR: the top bit goes out first
            ldi r16, 0x10
            out 0x0D, r16       ; USICR: USIWM0, three-wire mode
            break
        ");

        tiny.RunToBreak();

        Assert.Multiple(() =>
        {
            Assert.That(tiny.PortB.GetPinState(1), Is.EqualTo(PinState.High), "DO shows USIDR bit 7");
            Assert.That(tiny.Data[0x38], Is.Zero, "PORTB keeps its value: the USI overrides the pin");
        });
    }
}
