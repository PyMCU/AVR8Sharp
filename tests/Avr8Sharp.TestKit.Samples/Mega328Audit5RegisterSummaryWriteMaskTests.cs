using System.Text;
using Avr8Sharp.TestKit.Boards;
using AVR8Sharp.Core.Utils;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) chapter 36 against the access row of each register's description, by firmware: a write of
/// 0xFF by OUT (data addresses 0x20 to 0x5F) or STS, read back by IN or LDS. Reserved bits "will always read as zero";
/// bits marked R take no write; W bits (FOCnx) "are always read as zero"; flags marked R/W are cleared by the one
/// written.
/// </summary>
[TestFixture]
public class Mega328Audit5RegisterSummaryWriteMaskTests
{
    private static string Write(ushort a) => a < 0x60 ? $"out 0x{a - 0x20:X2}, r16" : $"sts 0x{a:X4}, r16";
    private static string Read(ushort a) => a < 0x60 ? $"in r17, 0x{a - 0x20:X2}" : $"lds r17, 0x{a:X4}";

    [Test(Description = "36 note 1 and the register descriptions: the bits marked \"–\" in a register's description are reserved and " +
                        "\"will always read as zero\" (e.g. 13.2.1 EICRA bits 7:4, 22.9.2 TWCR bit 1, 11.9.1 MCUSR bits 7:4): firmware " +
                        "writes 0xFF to every register that has such bits and reads each back")]
    public void Reserved_Bits_Read_Zero_After_Firmware_Writes_Ones()
    {
        // PRR last: what it switches off is not written after it
        var rows = ReservedBits.ATmega328P.Where(r => r.Bits != 0xFF).OrderBy(r => r.Name == "PRR").ToArray();
        var s = new StringBuilder("ldi r16, 0xFF\n");
        foreach (var (a, _, _) in rows) s.AppendLine(Write(a)).AppendLine(Read(a)).AppendLine($"sts 0x{0x400 + a:X4}, r17");
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(s + "break");
        uno.RunToBreak();
        Assert.That(rows, Has.Length.EqualTo(40), "precondition: every register with reserved bits");
        var failures = rows.Where(r => (uno.Data[0x400 + r.Address] & ~r.Bits) != 0)
            .Select(r => $"{r.Name}: read 0x{uno.Data[0x400 + r.Address]:X2}, bits 0x{r.Bits:X2}").ToList();
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }

    private static IEnumerable<TestCaseData> ReadOnlyAndFlagBits()
    {
        TestCaseData Case(ushort a, byte expected, string name, string sentence) =>
            new TestCaseData(a, expected, sentence).SetName($"{name}_Reads_0x{expected:X2}");
        yield return Case(0x78, 0x00, "ADCL", "24.9.3: ADCL Read/Write R R R R R R R R, initial 0");
        yield return Case(0x79, 0x00, "ADCH", "24.9.3: ADCH Read/Write R R R R R R R R, initial 0");
        yield return Case(0xB9, 0xFB, "TWSR", "22.9.3: TWS7:3 R (initial 11111), bit 2 \"reserved and will always read as zero\", TWPS1:0 R/W");
        yield return Case(0xC0, 0x23, "UCSR0A", "20.11.2: RXC0 R, TXC0 \"cleared by writing a one to its bit location\", UDRE0 R (1 after reset), FE0 DOR0 UPE0 R, U2X0 MPCM0 R/W");
        yield return Case(0xC1, 0xFD, "UCSR0B", "20.11.3: RXB80 R, every other bit R/W");
        yield return Case(0xB6, 0x60, "ASSR", "18.11.8: bit 7 reserved, EXCLK AS2 R/W, TCN2UB OCR2AUB OCR2BUB TCR2AUB TCR2BUB R");
        yield return Case(0x45, 0x0F, "TCCR0B", "15.9.2: FOC0A/FOC0B W, \"always read as zero\"; bits 5:4 reserved");
        yield return Case(0xB1, 0x0F, "TCCR2B", "18.11.2: FOC2A/FOC2B W, \"always read as zero\"; bits 5:4 reserved");
        yield return Case(0x82, 0x00, "TCCR1C", "16.11.3: \"The FOC1A/FOC1B bits are always read as zero\"; bits 5:0 R");
        yield return Case(0x81, 0xDF, "TCCR1B", "16.11.2: bit 5 R, every other bit R/W");
        yield return Case(0x4D, 0x01, "SPSR", "19.5.2: SPIF WCOL R, bits 5:1 reserved, SPI2X R/W");
        yield return Case(0x54, 0x01, "MCUSR", "11.9.1: bits 7:4 reserved; the flags are \"reset ... by writing a logic zero\": ones leave PORF alone and set none");
        yield return Case(0x3C, 0x00, "EIFR", "13.2.3: INTF1:0 R/W, cleared by writing a logical one; bits 7:2 R");
        yield return Case(0x3B, 0x00, "PCIFR", "13.2.5: PCIF2:0 R/W, cleared by writing a logical one; bits 7:3 R");
        yield return Case(0x35, 0x00, "TIFR0", "15.9.7: flags cleared by writing a logic one; bits 7:3 R");
        yield return Case(0x36, 0x00, "TIFR1", "16.11.9: flags cleared by writing a logic one; bits 7:6, 4:3 R");
        yield return Case(0x37, 0x00, "TIFR2", "18.11.7: flags cleared by writing a logic one; bits 7:3 R");
        yield return Case(0x42, 0x03, "EEARH", "8.6.1: bits 15:10 R, \"will always read as zero\"; EEAR9:8 R/W");
        yield return Case(0xC5, 0x0F, "UBRR0H", "20.11.5: bits 15:12 R");
        yield return Case(0x61, 0x00, "CLKPR", "9.12.2: \"The CLKPCE bit is only updated when the other bits in CLKPR are simultaneously written to zero\"; CLKPS change only with CLKPCE set; bits 6:4 R");
        yield return Case(0x53, 0x0F, "SMCR", "10.11.1: bits 7:4 R");
        yield return Case(0x64, 0xEF, "PRR", "10.11.3: bit 4 R");
        yield return Case(0x7B, 0x47, "ADCSRB", "24.9.4: bits 7, 5:3 R");
        yield return Case(0x7C, 0xEF, "ADMUX", "24.9.1: bit 4 R");
        yield return Case(0x7E, 0x3F, "DIDR0", "24.9.5: bits 7:6 R");
        yield return Case(0x7F, 0x03, "DIDR1", "23.3.3: bits 7:2 R");
        yield return Case(0xBD, 0xFE, "TWAMR", "22.9.6: bit 0 R, \"will always read as zero\"");
    }

    [TestCaseSource(nameof(ReadOnlyAndFlagBits))]
    public void Firmware_Writes_0xFF_And_Reads_The_Description_Access(ushort address, byte expected, string sentence)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($"ldi r16, 0xFF\n{Write(address)}\n{Read(address)}\nbreak");
        uno.RunToBreak();
        Assert.That(uno.Data[17], Is.EqualTo(expected), sentence);
    }

    [Test(Description = "23.3.2: ACSR ACO is R (\"The output of the Analog Comparator is synchronized and then directly connected to ACO\"), " +
                        "ACI is \"cleared by writing a logic one to the flag\", the other bits R/W: 0xFF reads 0xCF outside ACO")]
    public void Acsr_Takes_Every_Write_But_Aco_And_Aci()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm("ldi r16, 0xFF\nout 0x30, r16\nin r17, 0x30\nbreak");
        uno.RunToBreak();
        Assert.That(uno.Data[17] & 0xDF, Is.EqualTo(0xCF));
    }
}
