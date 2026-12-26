using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) section 36: the other half of each row's bit names. ReservedBitsTests shows that the bits a
/// row leaves out read zero; this shows that the bits it names, where their own description makes them R/W storage,
/// are there: firmware writes 0xFF and reads back every one of them, writes 0x00 and reads zero. Bits the register
/// descriptions make read-only, strobes that read zero (FOCnx) or flags cleared by a one are left out of the expected
/// value. The 16-bit timer registers (written through TEMP), the timed sequences (CLKPR, WDTCSR, MCUCR's IVCE and
/// BODS) and the registers whose writes start a transfer (UDR0, SPDR, TWDR, TWCR, SPCR, ADCSRA) are covered by their
/// own chapters. RSTDISBL programmed and the calibrated RC oscillator, as in ReservedBitsTests, free PC6, PB6 and PB7.
/// </summary>
[TestFixture]
public class M328RegisterSummaryNamedBitsReadBackTests
{
    // Data address, name, value read after 0xFF is written. Timer registers come before their control registers,
    // so that no PWM mode buffers a compare register while it is written.
    private static readonly (ushort Address, string Name, byte AfterOnes)[] Rows =
    [
        (0xC5, "UBRR0H", 0x0F), (0xC4, "UBRR0L", 0xFF), (0xC2, "UCSR0C", 0xFF),
        (0xC1, "UCSR0B", 0xFD),   // RXB80 is read-only
        (0xBD, "TWAMR", 0xFE), (0xBA, "TWAR", 0xFF), (0xB8, "TWBR", 0xFF),
        (0xB4, "OCR2B", 0xFF), (0xB3, "OCR2A", 0xFF), (0xB2, "TCNT2", 0xFF),
        (0xB0, "TCCR2A", 0xF3),
        (0xB1, "TCCR2B", 0x0F),   // FOC2A and FOC2B "will always read as zero"
        (0x81, "TCCR1B", 0xDF), (0x80, "TCCR1A", 0xF3),
        (0x7F, "DIDR1", 0x03), (0x7E, "DIDR0", 0x3F), (0x7C, "ADMUX", 0xEF), (0x7B, "ADCSRB", 0x47),
        (0x70, "TIMSK2", 0x07), (0x6F, "TIMSK1", 0x27), (0x6E, "TIMSK0", 0x07),
        (0x6D, "PCMSK2", 0xFF), (0x6C, "PCMSK1", 0x7F), (0x6B, "PCMSK0", 0xFF),
        (0x69, "EICRA", 0x0F), (0x68, "PCICR", 0x07), (0x66, "OSCCAL", 0xFF), (0x64, "PRR", 0xEF),
        (0x53, "SMCR", 0x0F),
        (0x4D, "SPSR", 0x01),     // SPIF and WCOL are read-only
        (0x4B, "GPIOR2", 0xFF), (0x4A, "GPIOR1", 0xFF),
        (0x48, "OCR0B", 0xFF), (0x47, "OCR0A", 0xFF), (0x46, "TCNT0", 0xFF),
        (0x44, "TCCR0A", 0xF3),
        (0x45, "TCCR0B", 0x0F),   // FOC0A and FOC0B read zero
        (0x43, "GTCCR", 0x83),    // with TSM set, PSRASY and PSRSYNC stay set
        (0x42, "EEARH", 0x03), (0x41, "EEARL", 0xFF), (0x40, "EEDR", 0xFF), (0x3E, "GPIOR0", 0xFF),
        (0x3D, "EIMSK", 0x03),
        (0x2B, "PORTD", 0xFF), (0x2A, "DDRD", 0xFF), (0x28, "PORTC", 0x7F), (0x27, "DDRC", 0x7F),
        (0x25, "PORTB", 0xFF), (0x24, "DDRB", 0xFF),
    ];

    [Test(Description = "36: every bit a row names that its register description gives as R/W reads back what firmware writes (LDS after STS of 0xFF, then of 0x00)")]
    public void Every_Named_Read_Write_Bit_Holds_What_Firmware_Writes()
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = 0xE2;
        uno.SelfProgramming.HighFuse = 0x5E;
        var asm = string.Concat(Rows.Select((r, i) => $@"
            ldi r16, 0xff
            sts 0x{r.Address:X4}, r16
            lds r17, 0x{r.Address:X4}
            sts 0x{0x100 + 2 * i:X4}, r17
            clr r16
            sts 0x{r.Address:X4}, r16
            lds r17, 0x{r.Address:X4}
            sts 0x{0x101 + 2 * i:X4}, r17"));
        uno.WithAsm(asm + "\nbreak");
        uno.RunToBreak();
        var failures = new List<string>();
        for (var i = 0; i < Rows.Length; i++)
        {
            var (address, name, ones) = Rows[i];
            var a = uno.Cpu.ReadData((ushort)(0x100 + 2 * i));
            var b = uno.Cpu.ReadData((ushort)(0x101 + 2 * i));
            if (a != ones || b != 0) failures.Add($"{name} (0x{address:X2}): 0xFF -> 0x{a:X2} (expected 0x{ones:X2}), 0x00 -> 0x{b:X2}");
        }
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }
}
