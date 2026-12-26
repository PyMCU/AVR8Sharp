using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Compiled C whose conversions start by entering idle mode, timed with Timer/Counter1: each ends on the grid
/// of the ADC clock that ADEN laid down. "The prescaler starts counting from the moment the ADC is switched on by
/// setting the ADEN bit in ADCSRA ... the conversion starts at the following rising edge of the ADC clock cycle."
/// </summary>
[TestFixture]
public class AdcPrescalerFirmwareTests
{
    // avr-gcc 8.5 -Os -mmcu=atmega328p -DF_CPU=16000000UL:
    //   ISR(ADC_vect) { uint16_t t = TCNT1; if (N == 0) END1 = t; else END2 = t; N++; }
    //   TCCR1B = _BV(CS10); ADMUX = _BV(REFS0); ADCSRA = _BV(ADEN) | _BV(ADIE) | 7; ON = TCNT1;
    //   set_sleep_mode(SLEEP_MODE_IDLE); sei(); sleep_mode(); __builtin_avr_delay_cycles(37); sleep_mode(); for (;;) ;
    // ON is the word at 0x0700, END1 at 0x0702, END2 at 0x0704, N the byte at 0x0706.
    private const string ConversionsOnTheGrid = """
        :100000000C9434000C943E000C943E000C943E0082
        :100010000C943E000C943E000C943E000C943E0068
        :100020000C943E000C943E000C943E000C943E0058
        :100030000C943E000C943E000C943E000C943E0048
        :100040000C943E000C943E000C943E000C943E0038
        :100050000C943E000C9440000C943E000C943E0026
        :100060000C943E000C943E0011241FBECFEFD8E04C
        :10007000DEBFCDBF0E9464000C948C000C94000085
        :100080001F921FB61F9211242F938F939F938091DD
        :1000900084009091850020910607211110C0909353
        :1000A000030780930207809106078F5F80930607FE
        :1000B0009F918F912F911F901FBE1F901895909325
        :1000C000050780930407EFCF81E08093810080E4EF
        :1000D00080937C008FE880937A00809184009091D7
        :1000E0008500909301078093000783B7817F83BFCA
        :1000F000789483B7816083BF889583B78E7F83BFF1
        :100100008CE08A95F1F7000083B7816083BF889502
        :0C01100083B78E7F83BFFFCFF894FFCF32
        :00000001FF
        """;

    [Test]
    public void Conversions_End_On_The_Adc_Clock_Grid()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(ConversionsOnTheGrid);

        uno.RunMilliseconds(1);

        int Word(int address) => uno.Data[address] | uno.Data[address + 1] << 8;
        var end1 = Word(0x702);
        var end2 = Word(0x704);
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[0x706], Is.EqualTo(2), "two conversions");
            // Both interrupts come the same number of cycles after their conversion ends, so the ends are a whole
            // number of ADC clocks (128 CPU cycles) apart: the second SLEEP comes 98 cycles after the first conversion
            // ends, the second conversion waits for the next rising edge and takes 13 clocks
            Assert.That(end2 - end1, Is.EqualTo(14 * 128));
        });
    }
}
