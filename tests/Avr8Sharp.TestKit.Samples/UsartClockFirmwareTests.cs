using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Two Unos wired pin to pin through XCK: the USART in master SPI mode clocking the SPI of the other chip as a
/// slave, and two USARTs in synchronous mode, one clocking and one clocked. The chips are stepped in turns, as
/// a circuit simulator steps them, and each edge reaches the other chip on its own cycle.
/// </summary>
[TestFixture]
public class UsartClockFirmwareTests
{
    // avr-gcc 8.5 -Os -mmcu=atmega328p -DF_CPU=16000000UL:
    //   #include <avr/io.h>
    //   #include <util/delay.h>
    //   #define OUT ((volatile uint8_t *)0x300)
    //   static const uint8_t sent[8] = {0xA5, 0x3C, 0x01, 0x80, 0xFF, 0x00, 0x96, 0x69};
    //   int main(void)
    //   {
    //       uint8_t cfg = GPIOR1; /* bit 0 UCPHA, bit 1 UCPOL, bit 2 LSB first */
    //       DDRB |= _BV(PB2);
    //       PORTB |= _BV(PB2);
    //       UBRR0 = 0;
    //       DDRD |= _BV(PD4);
    //       UCSR0C = _BV(UMSEL01) | _BV(UMSEL00) | ((cfg & 4) ? _BV(UDORD0) : 0) |
    //                ((cfg & 1) ? _BV(UCPHA0) : 0) | ((cfg & 2) ? _BV(UCPOL0) : 0);
    //       UCSR0B = _BV(RXEN0) | _BV(TXEN0);
    //       UBRR0 = 15;
    //       _delay_us(50);
    //       PORTB &= ~_BV(PB2);
    //       _delay_us(5);
    //       for (uint8_t i = 0; i < sizeof sent; i++) {
    //           while (!(UCSR0A & _BV(UDRE0)));
    //           UDR0 = sent[i];
    //           while (!(UCSR0A & _BV(RXC0)));
    //           OUT[i] = UDR0;
    //           _delay_us(5);
    //       }
    //       PORTB |= _BV(PB2);
    //       GPIOR0 = 0xA5;
    //       for (;;);
    //   }
    private const string MspimMaster = """
        :100000000C9434000C9449000C9449000C94490061
        :100010000C9449000C9449000C9449000C9449003C
        :100020000C9449000C9449000C9449000C9449002C
        :100030000C9449000C9449000C9449000C9449001C
        :100040000C9449000C9449000C9449000C9449000C
        :100050000C9449000C9449000C9449000C944900FC
        :100060000C9449000C94490011241FBECFEFD8E036
        :10007000DEBFCDBF11E0A0E0B1E0EAE2F1E002C0F6
        :1000800005900D92A830B107D9F70E944B000C944F
        :1000900093000C9400002AB5229A2A9A1092C50067
        :1000A0001092C400549A822F90E0AC01440F551F67
        :1000B000427086958170842B2470822B806C809393
        :1000C000C20088E18093C1008FE090E09093C5006A
        :1000D0008093C40087EC90E00197F1F700C0000026
        :1000E0002A989AE19A95F1F700C0A0E0B1E0E0E02B
        :1000F000F3E08091C00085FFFCCF8D918093C60016
        :100100008091C00087FFFCCF8091C60081938AE177
        :100110008A95F1F700C0E83093E0F90751F72A9A81
        :0A01200085EA8EBBFFCFF894FFCFF5
        :08012A00A53C0180FF0096696D
        :00000001FF
        """;

    // avr-gcc 8.5 -Os -mmcu=atmega328p:
    //   #include <avr/io.h>
    //   #define OUT ((volatile uint8_t *)0x300)
    //   int main(void)
    //   {
    //       uint8_t cfg = GPIOR1; /* bit 0 CPHA, bit 1 CPOL, bit 2 LSB first */
    //       DDRB |= _BV(PB4);
    //       SPCR = _BV(SPE) | ((cfg & 4) ? _BV(DORD) : 0) | ((cfg & 2) ? _BV(CPOL) : 0) | ((cfg & 1) ? _BV(CPHA) : 0);
    //       SPDR = 0x5A;
    //       for (uint8_t i = 0; i < 8; i++) {
    //           while (!(SPSR & _BV(SPIF)));
    //           uint8_t b = SPDR;
    //           OUT[i] = b;
    //           SPDR = (uint8_t)~b;
    //       }
    //       GPIOR0 = 0xA5;
    //       for (;;);
    //   }
    private const string SpiSlave = """
        :100000000C9434000C943E000C943E000C943E0082
        :100010000C943E000C943E000C943E000C943E0068
        :100020000C943E000C943E000C943E000C943E0058
        :100030000C943E000C943E000C943E000C943E0048
        :100040000C943E000C943E000C943E000C943E0038
        :100050000C943E000C943E000C943E000C943E0028
        :100060000C943E000C943E0011241FBECFEFD8E04C
        :10007000DEBFCDBF0E9440000C9467000C940000CE
        :100080008AB5249A90E09C01220F331F220F331F60
        :1000900053E0880F991F5A95E1F78072922F947060
        :1000A000892B2870822B80648CBD8AE58EBDE0E0B0
        :1000B000F3E00DB407FEFDCF8EB5819380958EBD24
        :1000C000E83083E0F807A9F785EA8EBBFFCFF89404
        :0200D000FFCF60
        :00000001FF
        """;

    // avr-gcc 8.5 -Os -mmcu=atmega328p -DF_CPU=16000000UL:
    //   #include <avr/io.h>
    //   #include <util/delay.h>
    //   #define OUT ((volatile uint8_t *)0x300)
    //   static const uint8_t sent[4] = {0x55, 0xA3, 0x01, 0x7E};
    //   static uint8_t n;
    //   static void put(uint8_t b)
    //   {
    //       UCSR0A = _BV(TXC0);
    //       UDR0 = b;
    //       while (!(UCSR0A & _BV(TXC0)));
    //       while (UCSR0A & _BV(RXC0)) OUT[n++] = UDR0;
    //       _delay_us(5);
    //   }
    //   int main(void)
    //   {
    //       DDRD |= _BV(PD4); /* XCK an output: master */
    //       UBRR0 = 15;
    //       UCSR0C = _BV(UMSEL00) | _BV(UPM01) | _BV(UCSZ01) | _BV(UCSZ00) | (GPIOR1 & 1);
    //       UCSR0B = _BV(RXEN0) | _BV(TXEN0);
    //       _delay_us(50);
    //       /* XCK runs from UCSR0C on: drop what the receiver made of RXD before the slave drove it */
    //       while (UCSR0A & _BV(RXC0)) (void)UDR0;
    //       for (uint8_t i = 0; i < sizeof sent; i++) put(sent[i]);
    //       /* odd parity for one frame: a parity error at the slave */
    //       UCSR0C |= _BV(UPM00);
    //       put(0x0F);
    //       UCSR0C &= ~_BV(UPM00);
    //       /* nine bits, TXB8 = 0, even parity 0: the slave reads bit 8 as parity and the parity bit as its stop bit */
    //       UCSR0B |= _BV(UCSZ02);
    //       put(0x81);
    //       UCSR0B &= ~_BV(UCSZ02);
    //       put(0x42);
    //       GPIOR2 = n;
    //       GPIOR0 = 0xA5;
    //       for (;;);
    //   }
    private const string SyncMaster = """
        :100000000C9434000C9446000C9446000C9446006A
        :100010000C9446000C9446000C9446000C94460048
        :100020000C9446000C9446000C9446000C94460038
        :100030000C9446000C9446000C9446000C94460028
        :100040000C9446000C9446000C9446000C94460018
        :100050000C9446000C9446000C9446000C94460008
        :100060000C9446000C94460011241FBECFEFD8E03C
        :10007000DEBFCDBF21E0A0E0B1E001C01D92A13004
        :10008000B207E1F70E9466000C94B1000C940000E6
        :1000900090E49093C0008093C6008091C00086FFDA
        :1000A000FCCF8091C00087FD05C08AE18A95F1F7F9
        :1000B00000C00895E091000181E08E0F809300015F
        :1000C000F0E0FD5F8091C6008083EBCF549A8FE013
        :1000D00090E09093C5008093C4008AB581708666D5
        :1000E0008093C20088E18093C10087EC90E0019783
        :1000F000F1F700C000008091C00087FD2FC085E5AA
        :100100000E94480083EA0E94480081E00E94480063
        :100110008EE70E9448008091C20080618093C200F7
        :100120008FE00E9448008091C2008F7E8093C200C1
        :100130008091C10084608093C10081E80E944800E2
        :100140008091C1008B7F8093C10082E40E944800AF
        :10015000809100018BBD85EA8EBBFFCF8091C600E8
        :06016000CACFF894FFCFA6
        :00000001FF
        """;

    // avr-gcc 8.5 -Os -mmcu=atmega328p:
    //   #include <avr/io.h>
    //   #define OUT ((volatile uint8_t *)0x300)
    //   #define STATUS ((volatile uint8_t *)0x310)
    //   static const uint8_t reply[4] = {0xC4, 0x12, 0x80, 0xFF};
    //   int main(void)
    //   {
    //       /* DDRD4 stays clear: XCK is an input and this USART a slave */
    //       UCSR0C = _BV(UMSEL00) | _BV(UPM01) | _BV(UCSZ01) | _BV(UCSZ00) | (GPIOR1 & 1);
    //       UCSR0B = _BV(RXEN0) | _BV(TXEN0);
    //       for (uint8_t i = 0; i < 7; i++) {
    //           uint8_t s;
    //           while (!((s = UCSR0A) & _BV(RXC0)));
    //           STATUS[i] = s & (_BV(FE0) | _BV(UPE0));
    //           OUT[i] = UDR0;
    //           /* the master's XCK runs on between its frames: the reply goes out at once */
    //           if (i < sizeof reply) UDR0 = reply[i];
    //       }
    //       GPIOR0 = 0xA5;
    //       for (;;);
    //   }
    private const string SyncSlave = """
        :100000000C9434000C9449000C9449000C94490061
        :100010000C9449000C9449000C9449000C9449003C
        :100020000C9449000C9449000C9449000C9449002C
        :100030000C9449000C9449000C9449000C9449001C
        :100040000C9449000C9449000C9449000C9449000C
        :100050000C9449000C9449000C9449000C944900FC
        :100060000C9449000C94490011241FBECFEFD8E036
        :10007000DEBFCDBF11E0A0E0B1E0E0EEF0E002C0F5
        :1000800005900D92A430B107D9F70E944B000C9453
        :100090006E000C9400008AB5817086668093C20061
        :1000A00088E18093C100A0E0B1E0E0E0F3E080915E
        :1000B000C00087FFFCCF8471808B8091C600808355
        :1000C000E43018F48C918093C60011963196E73095
        :1000D00083E0F80761F785EA8EBBFFCFF894FFCF86
        :0400E000C41280FFC7
        :00000001FF
        """;

    private const ushort Gpior0 = 0x3E;
    private const ushort Gpior1 = 0x4A;
    private const ushort Gpior2 = 0x4B;

    private static ArduinoUnoSimulation Uno(string hex, int config)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(hex);
        uno.Data[Gpior1] = (byte)config;
        return uno;
    }

    // From a pin of one chip to a pin of the other, dated with the cycle of the edge
    private static void Wire(ArduinoUnoSimulation from, GpioPort fromPort, byte fromPin, ArduinoUnoSimulation to, GpioPort toPort, byte toPin)
    {
        toPort.SetPinValue(toPin, fromPort.GetPinState(fromPin) is PinState.High or PinState.InputPullup);
        fromPort.AddPinInputListener(fromPin, level => toPort.SetPinValue(toPin, level, from.Cpu.EventCycle));
    }

    // Slices of 4 cycles, under the half period of XCK (16 cycles at UBRR 15), so a reply set up on one edge
    // reaches the master before the edge that samples it
    private static void RunBoth(ArduinoUnoSimulation a, ArduinoUnoSimulation b, ulong cycles)
    {
        for (var now = a.Cpu.Cycles; now < cycles;)
        {
            now += 4;
            a.RunCycles((long)(now - a.Cpu.Cycles));
            b.RunCycles((long)(now - b.Cpu.Cycles));
        }
    }

    [TestCase(0, false)]
    [TestCase(1, false)]
    [TestCase(2, false)]
    [TestCase(3, false)]
    [TestCase(0, true)]
    [TestCase(1, true)]
    [TestCase(2, true)]
    [TestCase(3, true)]
    public void MasterSpiUsart_ClocksTheSpiOfAnotherChip(int mode, bool lsbFirst)
    {
        var config = mode | (lsbFirst ? 4 : 0);
        var master = Uno(MspimMaster, config);
        var slave = Uno(SpiSlave, config);
        Wire(master, master.PortD, 4, slave, slave.PortB, 5);    // XCK to SCK
        Wire(master, master.PortD, 1, slave, slave.PortB, 3);    // TXD to MOSI
        Wire(master, master.PortB, 2, slave, slave.PortB, 2);    // PB2 to SS
        Wire(slave, slave.PortB, 4, master, master.PortD, 0);    // MISO to RXD

        RunBoth(master, slave, 40_000);

        byte[] sent = [0xA5, 0x3C, 0x01, 0x80, 0xFF, 0x00, 0x96, 0x69];
        Assert.Multiple(() =>
        {
            Assert.That(master.Data[Gpior0], Is.EqualTo(0xA5), "the master finished");
            Assert.That(slave.Data[Gpior0], Is.EqualTo(0xA5), "the slave finished");
            Assert.That(slave.Data[0x300..0x308], Is.EqualTo(sent));
            Assert.That(master.Data[0x300..0x308], Is.EqualTo(sent[..7].Select(b => (byte)~b).Prepend((byte)0x5A)));
        });
    }

    [TestCase(0)]
    [TestCase(1)]
    public void SynchronousUsarts_OneClocksTheOther(int ucpol)
    {
        var master = Uno(SyncMaster, ucpol);
        var slave = Uno(SyncSlave, ucpol);
        Wire(master, master.PortD, 4, slave, slave.PortD, 4);    // XCK to XCK
        Wire(master, master.PortD, 1, slave, slave.PortD, 0);    // TXD to RXD
        Wire(slave, slave.PortD, 1, master, master.PortD, 0);    // TXD to RXD

        RunBoth(master, slave, 40_000);

        const int FE = 0x10, UPE = 0x04;
        Assert.Multiple(() =>
        {
            Assert.That(master.Data[Gpior0], Is.EqualTo(0xA5), "the master finished");
            Assert.That(slave.Data[Gpior0], Is.EqualTo(0xA5), "the slave finished");
            Assert.That(slave.Data[0x300..0x307], Is.EqualTo(new byte[] { 0x55, 0xA3, 0x01, 0x7E, 0x0F, 0x81, 0x42 }));
            Assert.That(slave.Data[0x310..0x317], Is.EqualTo(new byte[] { 0, 0, 0, 0, UPE, FE, 0 }), "odd parity, then a nine-bit frame");
            Assert.That(master.Data[Gpior2], Is.EqualTo(4), "the slave's frames, clocked by the master");
            Assert.That(master.Data[0x300..0x304], Is.EqualTo(new byte[] { 0xC4, 0x12, 0x80, 0xFF }));
        });
    }
}
