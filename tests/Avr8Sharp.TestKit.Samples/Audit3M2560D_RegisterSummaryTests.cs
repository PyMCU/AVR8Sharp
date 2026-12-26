using AVR8Sharp.Core.Utils;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 chapter 33, Register Summary (Atmel-2549Q pages 399 to 403): the bits each row shows, and the initial value the
/// register's own description gives. ReservedBitsTests shows the preset follows <see cref="ReservedBits.ATmega2560"/>; this
/// pins that table to the summary. Initial value -1: none to check (PINx "N/A", EEAR and EECR "X", MCUSR by reset source,
/// OSCCAL the calibration byte).
/// </summary>
[TestFixture]
public class Audit3M2560D_RegisterSummaryTests
{
    [TestCase(0x136, "UDR3", 0b1111_1111, 0x00)]
    [TestCase(0x135, "UBRR3H", 0b0000_1111, 0x00)]
    [TestCase(0x134, "UBRR3L", 0b1111_1111, 0x00)]
    [TestCase(0x132, "UCSR3C", 0b1111_1111, 0x06)]
    [TestCase(0x131, "UCSR3B", 0b1111_1111, 0x00)]
    [TestCase(0x130, "UCSR3A", 0b1111_1111, 0x20)]
    [TestCase(0x12D, "OCR5CH", 0b1111_1111, 0x00)]
    [TestCase(0x12C, "OCR5CL", 0b1111_1111, 0x00)]
    [TestCase(0x12B, "OCR5BH", 0b1111_1111, 0x00)]
    [TestCase(0x12A, "OCR5BL", 0b1111_1111, 0x00)]
    [TestCase(0x129, "OCR5AH", 0b1111_1111, 0x00)]
    [TestCase(0x128, "OCR5AL", 0b1111_1111, 0x00)]
    [TestCase(0x127, "ICR5H", 0b1111_1111, 0x00)]
    [TestCase(0x126, "ICR5L", 0b1111_1111, 0x00)]
    [TestCase(0x125, "TCNT5H", 0b1111_1111, 0x00)]
    [TestCase(0x124, "TCNT5L", 0b1111_1111, 0x00)]
    [TestCase(0x122, "TCCR5C", 0b1110_0000, 0x00)]
    [TestCase(0x121, "TCCR5B", 0b1101_1111, 0x00)]
    [TestCase(0x120, "TCCR5A", 0b1111_1111, 0x00)]
    [TestCase(0x10B, "PORTL", 0b1111_1111, 0x00)]
    [TestCase(0x10A, "DDRL", 0b1111_1111, 0x00)]
    [TestCase(0x109, "PINL", 0b1111_1111, -1)]
    [TestCase(0x108, "PORTK", 0b1111_1111, 0x00)]
    [TestCase(0x107, "DDRK", 0b1111_1111, 0x00)]
    [TestCase(0x106, "PINK", 0b1111_1111, -1)]
    [TestCase(0x105, "PORTJ", 0b1111_1111, 0x00)]
    [TestCase(0x104, "DDRJ", 0b1111_1111, 0x00)]
    [TestCase(0x103, "PINJ", 0b1111_1111, -1)]
    [TestCase(0x102, "PORTH", 0b1111_1111, 0x00)]
    [TestCase(0x101, "DDRH", 0b1111_1111, 0x00)]
    [TestCase(0x100, "PINH", 0b1111_1111, -1)]
    [TestCase(0x0D6, "UDR2", 0b1111_1111, 0x00)]
    [TestCase(0x0D5, "UBRR2H", 0b0000_1111, 0x00)]
    [TestCase(0x0D4, "UBRR2L", 0b1111_1111, 0x00)]
    [TestCase(0x0D2, "UCSR2C", 0b1111_1111, 0x06)]
    [TestCase(0x0D1, "UCSR2B", 0b1111_1111, 0x00)]
    [TestCase(0x0D0, "UCSR2A", 0b1111_1111, 0x20)]
    [TestCase(0x0CE, "UDR1", 0b1111_1111, 0x00)]
    [TestCase(0x0CD, "UBRR1H", 0b0000_1111, 0x00)]
    [TestCase(0x0CC, "UBRR1L", 0b1111_1111, 0x00)]
    [TestCase(0x0CA, "UCSR1C", 0b1111_1111, 0x06)]
    [TestCase(0x0C9, "UCSR1B", 0b1111_1111, 0x00)]
    [TestCase(0x0C8, "UCSR1A", 0b1111_1111, 0x20)]
    [TestCase(0x0C6, "UDR0", 0b1111_1111, 0x00)]
    [TestCase(0x0C5, "UBRR0H", 0b0000_1111, 0x00)]
    [TestCase(0x0C4, "UBRR0L", 0b1111_1111, 0x00)]
    [TestCase(0x0C2, "UCSR0C", 0b1111_1111, 0x06)]
    [TestCase(0x0C1, "UCSR0B", 0b1111_1111, 0x00)]
    [TestCase(0x0C0, "UCSR0A", 0b1111_1111, 0x20)]
    [TestCase(0x0BD, "TWAMR", 0b1111_1110, 0x00)]
    [TestCase(0x0BC, "TWCR", 0b1111_1101, 0x00)]
    [TestCase(0x0BB, "TWDR", 0b1111_1111, 0xFF)]
    [TestCase(0x0BA, "TWAR", 0b1111_1111, 0xFE)]
    [TestCase(0x0B9, "TWSR", 0b1111_1011, 0xF8)]
    [TestCase(0x0B8, "TWBR", 0b1111_1111, 0x00)]
    [TestCase(0x0B6, "ASSR", 0b0111_1111, 0x00)]
    [TestCase(0x0B4, "OCR2B", 0b1111_1111, 0x00)]
    [TestCase(0x0B3, "OCR2A", 0b1111_1111, 0x00)]
    [TestCase(0x0B2, "TCNT2", 0b1111_1111, 0x00)]
    [TestCase(0x0B1, "TCCR2B", 0b1100_1111, 0x00)]
    [TestCase(0x0B0, "TCCR2A", 0b1111_0011, 0x00)]
    [TestCase(0x0AD, "OCR4CH", 0b1111_1111, 0x00)]
    [TestCase(0x0AC, "OCR4CL", 0b1111_1111, 0x00)]
    [TestCase(0x0AB, "OCR4BH", 0b1111_1111, 0x00)]
    [TestCase(0x0AA, "OCR4BL", 0b1111_1111, 0x00)]
    [TestCase(0x0A9, "OCR4AH", 0b1111_1111, 0x00)]
    [TestCase(0x0A8, "OCR4AL", 0b1111_1111, 0x00)]
    [TestCase(0x0A7, "ICR4H", 0b1111_1111, 0x00)]
    [TestCase(0x0A6, "ICR4L", 0b1111_1111, 0x00)]
    [TestCase(0x0A5, "TCNT4H", 0b1111_1111, 0x00)]
    [TestCase(0x0A4, "TCNT4L", 0b1111_1111, 0x00)]
    [TestCase(0x0A2, "TCCR4C", 0b1110_0000, 0x00)]
    [TestCase(0x0A1, "TCCR4B", 0b1101_1111, 0x00)]
    [TestCase(0x0A0, "TCCR4A", 0b1111_1111, 0x00)]
    [TestCase(0x09D, "OCR3CH", 0b1111_1111, 0x00)]
    [TestCase(0x09C, "OCR3CL", 0b1111_1111, 0x00)]
    [TestCase(0x09B, "OCR3BH", 0b1111_1111, 0x00)]
    [TestCase(0x09A, "OCR3BL", 0b1111_1111, 0x00)]
    [TestCase(0x099, "OCR3AH", 0b1111_1111, 0x00)]
    [TestCase(0x098, "OCR3AL", 0b1111_1111, 0x00)]
    [TestCase(0x097, "ICR3H", 0b1111_1111, 0x00)]
    [TestCase(0x096, "ICR3L", 0b1111_1111, 0x00)]
    [TestCase(0x095, "TCNT3H", 0b1111_1111, 0x00)]
    [TestCase(0x094, "TCNT3L", 0b1111_1111, 0x00)]
    [TestCase(0x092, "TCCR3C", 0b1110_0000, 0x00)]
    [TestCase(0x091, "TCCR3B", 0b1101_1111, 0x00)]
    [TestCase(0x090, "TCCR3A", 0b1111_1111, 0x00)]
    [TestCase(0x08D, "OCR1CH", 0b1111_1111, 0x00)]
    [TestCase(0x08C, "OCR1CL", 0b1111_1111, 0x00)]
    [TestCase(0x08B, "OCR1BH", 0b1111_1111, 0x00)]
    [TestCase(0x08A, "OCR1BL", 0b1111_1111, 0x00)]
    [TestCase(0x089, "OCR1AH", 0b1111_1111, 0x00)]
    [TestCase(0x088, "OCR1AL", 0b1111_1111, 0x00)]
    [TestCase(0x087, "ICR1H", 0b1111_1111, 0x00)]
    [TestCase(0x086, "ICR1L", 0b1111_1111, 0x00)]
    [TestCase(0x085, "TCNT1H", 0b1111_1111, 0x00)]
    [TestCase(0x084, "TCNT1L", 0b1111_1111, 0x00)]
    [TestCase(0x082, "TCCR1C", 0b1110_0000, 0x00)]
    [TestCase(0x081, "TCCR1B", 0b1101_1111, 0x00)]
    [TestCase(0x080, "TCCR1A", 0b1111_1111, 0x00)]
    [TestCase(0x07F, "DIDR1", 0b0000_0011, 0x00)]
    [TestCase(0x07E, "DIDR0", 0b1111_1111, 0x00)]
    [TestCase(0x07D, "DIDR2", 0b1111_1111, 0x00)]
    [TestCase(0x07C, "ADMUX", 0b1111_1111, 0x00)]
    [TestCase(0x07B, "ADCSRB", 0b0100_1111, 0x00)]
    [TestCase(0x07A, "ADCSRA", 0b1111_1111, 0x00)]
    [TestCase(0x079, "ADCH", 0b1111_1111, 0x00)]
    [TestCase(0x078, "ADCL", 0b1111_1111, 0x00)]
    [TestCase(0x075, "XMCRB", 0b1000_0111, 0x00)]
    [TestCase(0x074, "XMCRA", 0b1111_1111, 0x00)]
    [TestCase(0x073, "TIMSK5", 0b0010_1111, 0x00)]
    [TestCase(0x072, "TIMSK4", 0b0010_1111, 0x00)]
    [TestCase(0x071, "TIMSK3", 0b0010_1111, 0x00)]
    [TestCase(0x070, "TIMSK2", 0b0000_0111, 0x00)]
    [TestCase(0x06F, "TIMSK1", 0b0010_1111, 0x00)]
    [TestCase(0x06E, "TIMSK0", 0b0000_0111, 0x00)]
    [TestCase(0x06D, "PCMSK2", 0b1111_1111, 0x00)]
    [TestCase(0x06C, "PCMSK1", 0b1111_1111, 0x00)]
    [TestCase(0x06B, "PCMSK0", 0b1111_1111, 0x00)]
    [TestCase(0x06A, "EICRB", 0b1111_1111, 0x00)]
    [TestCase(0x069, "EICRA", 0b1111_1111, 0x00)]
    [TestCase(0x068, "PCICR", 0b0000_0111, 0x00)]
    [TestCase(0x066, "OSCCAL", 0b1111_1111, -1)]
    [TestCase(0x065, "PRR1", 0b0011_1111, 0x00)]
    [TestCase(0x064, "PRR0", 0b1110_1111, 0x00)]
    [TestCase(0x061, "CLKPR", 0b1000_1111, 0x00)]
    [TestCase(0x060, "WDTCSR", 0b1111_1111, 0x00)]
    [TestCase(0x05F, "SREG", 0b1111_1111, 0x00)]
    [TestCase(0x05D, "SPL", 0b1111_1111, 0xFF)]
    [TestCase(0x05C, "EIND", 0b0000_0001, 0x00)]
    [TestCase(0x05B, "RAMPZ", 0b0000_0011, 0x00)]
    [TestCase(0x057, "SPMCSR", 0b1111_1111, 0x00)]
    [TestCase(0x055, "MCUCR", 0b1001_0011, 0x00)]
    [TestCase(0x054, "MCUSR", 0b0001_1111, -1)]
    [TestCase(0x053, "SMCR", 0b0000_1111, 0x00)]
    [TestCase(0x051, "OCDR", 0b1111_1111, 0x00)]
    [TestCase(0x050, "ACSR", 0b1111_1111, 0x00)]
    [TestCase(0x04E, "SPDR", 0b1111_1111, 0x00)]
    [TestCase(0x04D, "SPSR", 0b1100_0001, 0x00)]
    [TestCase(0x04C, "SPCR", 0b1111_1111, 0x00)]
    [TestCase(0x04B, "GPIOR2", 0b1111_1111, 0x00)]
    [TestCase(0x04A, "GPIOR1", 0b1111_1111, 0x00)]
    [TestCase(0x048, "OCR0B", 0b1111_1111, 0x00)]
    [TestCase(0x047, "OCR0A", 0b1111_1111, 0x00)]
    [TestCase(0x046, "TCNT0", 0b1111_1111, 0x00)]
    [TestCase(0x045, "TCCR0B", 0b1100_1111, 0x00)]
    [TestCase(0x044, "TCCR0A", 0b1111_0011, 0x00)]
    [TestCase(0x043, "GTCCR", 0b1000_0011, 0x00)]
    [TestCase(0x042, "EEARH", 0b0000_1111, -1)]
    [TestCase(0x041, "EEARL", 0b1111_1111, -1)]
    [TestCase(0x040, "EEDR", 0b1111_1111, 0x00)]
    [TestCase(0x03F, "EECR", 0b0011_1111, -1)]
    [TestCase(0x03E, "GPIOR0", 0b1111_1111, 0x00)]
    [TestCase(0x03D, "EIMSK", 0b1111_1111, 0x00)]
    [TestCase(0x03C, "EIFR", 0b1111_1111, 0x00)]
    [TestCase(0x03B, "PCIFR", 0b0000_0111, 0x00)]
    [TestCase(0x03A, "TIFR5", 0b0010_1111, 0x00)]
    [TestCase(0x039, "TIFR4", 0b0010_1111, 0x00)]
    [TestCase(0x038, "TIFR3", 0b0010_1111, 0x00)]
    [TestCase(0x037, "TIFR2", 0b0000_0111, 0x00)]
    [TestCase(0x036, "TIFR1", 0b0010_1111, 0x00)]
    [TestCase(0x035, "TIFR0", 0b0000_0111, 0x00)]
    [TestCase(0x034, "PORTG", 0b0011_1111, 0x00)]
    [TestCase(0x033, "DDRG", 0b0011_1111, 0x00)]
    [TestCase(0x032, "PING", 0b0011_1111, -1)]
    [TestCase(0x031, "PORTF", 0b1111_1111, 0x00)]
    [TestCase(0x030, "DDRF", 0b1111_1111, 0x00)]
    [TestCase(0x02F, "PINF", 0b1111_1111, -1)]
    [TestCase(0x02E, "PORTE", 0b1111_1111, 0x00)]
    [TestCase(0x02D, "DDRE", 0b1111_1111, 0x00)]
    [TestCase(0x02C, "PINE", 0b1111_1111, -1)]
    [TestCase(0x02B, "PORTD", 0b1111_1111, 0x00)]
    [TestCase(0x02A, "DDRD", 0b1111_1111, 0x00)]
    [TestCase(0x029, "PIND", 0b1111_1111, -1)]
    [TestCase(0x028, "PORTC", 0b1111_1111, 0x00)]
    [TestCase(0x027, "DDRC", 0b1111_1111, 0x00)]
    [TestCase(0x026, "PINC", 0b1111_1111, -1)]
    [TestCase(0x025, "PORTB", 0b1111_1111, 0x00)]
    [TestCase(0x024, "DDRB", 0b1111_1111, 0x00)]
    [TestCase(0x023, "PINB", 0b1111_1111, -1)]
    [TestCase(0x022, "PORTA", 0b1111_1111, 0x00)]
    [TestCase(0x021, "DDRA", 0b1111_1111, 0x00)]
    [TestCase(0x020, "PINA", 0b1111_1111, -1)]
    public void RowBitsAndInitialValue(int address, string name, int bits, int initial)
    {
        var row = ReservedBits.ATmega2560.Single(r => r.Address == address);
        var mega = new ArduinoMegaSimulation();
        var atConstruction = mega.Data[address];
        mega.RunCycles(100);
        mega.Cpu.Reset();
        var afterReset = mega.Data[address];

        Assert.Multiple(() =>
        {
            Assert.That((row.Name, (int)row.Bits), Is.EqualTo((name, bits)), "the bits of the summary row");
            if (initial < 0) return;
            Assert.That((int)atConstruction, Is.EqualTo(initial), "initial value");
            Assert.That((int)afterReset, Is.EqualTo(initial), "after a reset");
        });
    }

    [Test(Description = "33: SPH (0x3E (0x5E)) shows SP15:8, all eight bits; its initial value is the high byte of RAMEND, 0x21")]
    public void SphHasEightBitsAndStartsAtRamendHigh()
    {
        var mega = new ArduinoMegaSimulation();
        var initial = mega.Data[0x5E];
        mega.WithAsm("ldi r16, 0xFF\nout 0x3E, r16\nin r20, 0x3E\nbreak");
        mega.RunToBreak();
        Assert.That((initial, mega.Cpu.ReadData(20)), Is.EqualTo(((byte)0x21, (byte)0xFF)));
    }

    [Test(Description = "33 note 3 against 8.4: \"unlike most other AVRs, the CBI and SBI instructions will only operate on the specified " +
                        "bit\" (8.4) is followed, though note 3 says they write a one back into every flag read as set: SBI on INTF1 leaves " +
                        "INTF0 set")]
    public void SbiOnEifrLeavesTheOtherFlag()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0x03
            sts 0x69, r16       ; INT0 rising
        w:  sbis 0x1C, 0
            rjmp w
            sbi 0x1C, 1         ; INTF1, clear already
            in r20, 0x1C
            break");
        mega.RunInstructions(10);
        mega.PortD.SetPinValue(0, true);
        mega.RunToBreak();
        Assert.That(mega.Cpu.ReadData(20), Is.EqualTo(0x01));
    }
}
