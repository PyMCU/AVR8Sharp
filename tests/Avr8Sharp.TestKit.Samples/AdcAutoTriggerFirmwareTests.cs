using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>Compiled C that samples the ADC at a fixed rate, with a timer flag as the trigger of each conversion.</summary>
[TestFixture]
public class AdcAutoTriggerFirmwareTests
{
    // avr-gcc 8.5 -Os for the ATmega328P:
    //   ISR(ADC_vect) { LAST = ADC; COUNT++; TIFR1 = _BV(OCF1B); }
    //   ADMUX = _BV(REFS0) | 3; ADCSRB = _BV(ADTS2) | _BV(ADTS0);   // Timer/Counter1 compare match B
    //   ADCSRA = _BV(ADEN) | _BV(ADATE) | _BV(ADIE) | 7;
    //   TCCR1B = _BV(WGM12) | _BV(CS11) | _BV(CS10); OCR1A = OCR1B = 249;   // 1 kHz
    //   sei(); for (;;) ;
    // COUNT is the word at 0x0700, LAST the word at 0x0702.
    private const string SampleAt1Khz = """
        :100000000C9434000C943E000C943E000C943E0082
        :100010000C943E000C943E000C943E000C943E0068
        :100020000C943E000C943E000C943E000C943E0058
        :100030000C943E000C943E000C943E000C943E0048
        :100040000C943E000C943E000C943E000C943E0038
        :100050000C943E000C9440000C943E000C943E0026
        :100060000C943E000C943E0011241FBECFEFD8E04C
        :10007000DEBFCDBF0E945E000C9476000C940000A1
        :100080008F938FB78F939F93EF93FF938091780017
        :10009000909179009093030780930207E0E0F7E0E6
        :1000A0008081918101969183808384E086BBFF915A
        :1000B000EF919F918F918FBF8F91189583E48093DB
        :1000C0007C0085E080937B008FEA80937A008BE050
        :1000D0008093810089EF90E090938900809388005D
        :1000E00090938B0080938A007894FFCFF894FFCF91
        :00000001FF
        """;

    [Test]
    public void Timer1CompareMatchB_StartsOneConversionPerMillisecond()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(SampleAt1Khz);
        uno.Adc.ChannelValues[3] = 2.5;

        uno.RunMilliseconds(100.5);

        var count = uno.Data[0x700] | uno.Data[0x701] << 8;
        var last = uno.Data[0x702] | uno.Data[0x703] << 8;
        Assert.Multiple(() =>
        {
            Assert.That(count, Is.EqualTo(100));
            Assert.That(last, Is.EqualTo(512), "2.5 V against AVcc = 5 V");
        });
    }
}
