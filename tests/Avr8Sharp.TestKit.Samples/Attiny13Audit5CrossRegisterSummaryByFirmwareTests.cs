using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) chapter 20, Register Summary, row by row on the ATtiny13 preset, with every write made by the
/// firmware (OUT, and STS writing in its second cycle) and every read made by the firmware (IN, and LDS reading in its
/// second cycle): each implemented bit written one and zero and read back, each bit the summary marks "-" read as zero,
/// and the Initial Value rows read by the firmware at power-on and after a reset that follows a firmware write of 0xFF
/// to every I/O address. Registers whose bits are flags, strobes or timed sequences have a test of their own.
/// </summary>
[TestFixture]
public class Attiny13Audit5CrossRegisterSummaryByFirmwareTests
{
    static string Write(int io, string reg, bool sts) => sts ? $"sts 0x{io + 0x20:X4}, {reg}" : $"out 0x{io:X2}, {reg}";
    static string Read(string reg, int io, bool sts) => sts ? $"lds {reg}, 0x{io + 0x20:X4}" : $"in {reg}, 0x{io:X2}";

    static byte[] Run(ATtiny13Simulation sim, string asm, int count = 8)
    {
        sim.WithAsm(asm + "\nbreak");
        sim.RunToBreak();
        return Enumerable.Range(17, count).Select(r => sim.Cpu.ReadData((ushort)r)).ToArray();
    }

    // I/O address, name, what reads back after 0xFF, the bits looked at (0xFF but where a bit is the hardware's)
    static readonly (int Io, string Name, byte AfterOnes, byte Looked)[] Plain =
    [
        (0x3F, "SREG", 0xFF, 0xFF), (0x3D, "SPL", 0xFF, 0xFF), (0x3B, "GIMSK", 0x60, 0xFF), (0x39, "TIMSK0", 0x0E, 0xFF),
        (0x36, "OCR0A", 0xFF, 0xFF), (0x35, "MCUCR", 0x7B, 0xFF),
        (0x33, "TCCR0B", 0x0F, 0xFF),   // 11.9.2: "The FOC0A bit is always read as zero"
        (0x32, "TCNT0", 0xFF, 0xFF),
        (0x31, "OSCCAL", 0x7F, 0xFF),   // 6.4.1: bit 7 "will always read zero"
        (0x2F, "TCCR0A", 0xF3, 0xFF), (0x2E, "DWDR", 0xFF, 0xFF), (0x29, "OCR0B", 0xFF, 0xFF),
        (0x28, "GTCCR", 0x81, 0xFF),    // PSR10 kept while TSM is set (12.4.1)
        (0x25, "PRR", 0x03, 0xFF),      // Table 18-1 note 7 writes "PRR = 0xFF"
        (0x1E, "EEARL", 0x3F, 0xFF), (0x1D, "EEDR", 0xFF, 0xFF), (0x18, "PORTB", 0x3F, 0xFF), (0x17, "DDRB", 0x3F, 0xFF),
        (0x15, "PCMSK", 0x3F, 0xFF), (0x14, "DIDR0", 0x3F, 0xFF),
        (0x08, "ACSR", 0xCB, 0xCF),     // ACO is the comparator's output; ACI a flag a one clears
        (0x07, "ADMUX", 0x63, 0xFF),
        (0x06, "ADCSRA", 0xEF, 0xFF),   // ADSC reads one while the conversion it started runs; ADIF a flag a one clears
        (0x03, "ADCSRB", 0x47, 0xFF),
    ];

    static IEnumerable<TestCaseData> PlainRows()
    {
        foreach (var row in Plain)
            foreach (var sts in new[] { false, true })
                yield return new TestCaseData(row.Io, row.AfterOnes, row.Looked, sts)
                    .SetName($"{row.Name} by {(sts ? "STS and LDS" : "OUT and IN")}");
    }

    [TestCaseSource(nameof(PlainRows))]
    [Description("20 Register Summary and the register descriptions it points to: an R/W bit takes what the firmware writes, " +
                 "and a bit shown as \"-\" (\"reserved ... and will always read as zero\") reads zero whatever is written")]
    public void ImplementedBitsByFirmware(int io, byte afterOnes, byte looked, bool sts)
    {
        var r = Run(new ATtiny13Simulation(), $"""
            ldi r16, 0xFF
            {Write(io, "r16", sts)}
            {Read("r17", io, sts)}
            ldi r16, 0x00
            {Write(io, "r16", sts)}
            {Read("r18", io, sts)}
            """);
        Assert.Multiple(() =>
        {
            Assert.That(r[0] & looked, Is.EqualTo(afterOnes), "after 0xFF");
            Assert.That(r[1] & looked, Is.Zero, "after 0x00");
        });
    }

    [TestCase(false, TestName = "GIFR flags by OUT and IN")]
    [TestCase(true, TestName = "GIFR flags by STS and LDS")]
    [Description("9.3.3 GIFR: bits 7 and 4:0 \"reserved ... and will always read as zero\"; INTF0 and PCIF are set by their " +
                 "events and \"cleared by writing a logical one\"; a zero leaves them")]
    public void GifrFlagsByFirmware(bool sts)
    {
        var r = Run(new ATtiny13Simulation(), $"""
            ldi r16, 0x03
            out 0x35, r16       ; MCUCR: INT0 on a rising edge
            out 0x17, r16       ; DDRB: PB1 and PB0 outputs
            ldi r16, 0x01
            out 0x15, r16       ; PCMSK: PCINT0
            ldi r16, 0x03
            out 0x18, r16       ; PB0 changes (PCIF), PB1 rises (INTF0)
            nop
            nop
            nop
            {Read("r17", 0x3A, sts)}
            ldi r16, 0x00
            {Write(0x3A, "r16", sts)}
            {Read("r18", 0x3A, sts)}
            ldi r16, 0x9F
            {Write(0x3A, "r16", sts)}
            {Read("r19", 0x3A, sts)}
            ldi r16, 0xFF
            {Write(0x3A, "r16", sts)}
            {Read("r20", 0x3A, sts)}
            """);
        Assert.That(r[..4], Is.EqualTo(new byte[] { 0x60, 0x60, 0x60, 0x00 }));
    }

    [TestCase(false, TestName = "TIFR0 flags by OUT and IN")]
    [TestCase(true, TestName = "TIFR0 flags by STS and LDS")]
    [Description("11.9.7 TIFR0: bits 7:4 and 0 read zero; OCF0B, OCF0A and TOV0 are set by the timer and cleared by " +
                 "\"writing a logic one to the flag\"; a zero leaves them")]
    public void Tifr0FlagsByFirmware(bool sts)
    {
        var r = Run(new ATtiny13Simulation(), $"""
            ldi r16, 0x10
            out 0x36, r16       ; OCR0A
            ldi r16, 0x20
            out 0x29, r16       ; OCR0B
            ldi r16, 0x01
            out 0x33, r16       ; clk/1
            ldi r20, 120
            wait:
            dec r20
            brne wait           ; 360 cycles: past both matches and the overflow
            ldi r16, 0x00
            out 0x33, r16       ; stopped
            {Read("r17", 0x38, sts)}
            {Write(0x38, "r16", sts)}
            {Read("r18", 0x38, sts)}
            ldi r16, 0xF1
            {Write(0x38, "r16", sts)}
            {Read("r19", 0x38, sts)}
            ldi r16, 0xFF
            {Write(0x38, "r16", sts)}
            {Read("r20", 0x38, sts)}
            """);
        Assert.That(r[..4], Is.EqualTo(new byte[] { 0x0E, 0x0E, 0x0E, 0x00 }));
    }

    [TestCase(false, TestName = "MCUSR by OUT and IN")]
    [TestCase(true, TestName = "MCUSR by STS and LDS")]
    [Description("8.5.1 MCUSR: bits 7:4 \"will always read as zero\"; EXTRF \"is reset by a Power-on Reset, or by writing a " +
                 "logic zero to the flag\"; PORF \"is reset only by writing a logic zero to the flag\"")]
    public void McusrByFirmware(bool sts)
    {
        var sim = new ATtiny13Simulation();
        sim.Reset();                                         // PORF from the power-on, EXTRF from this reset
        var r = Run(sim, $"""
            {Read("r17", 0x34, sts)}
            ldi r16, 0xF1
            {Write(0x34, "r16", sts)}
            {Read("r18", 0x34, sts)}
            ldi r16, 0xF0
            {Write(0x34, "r16", sts)}
            {Read("r19", 0x34, sts)}
            """);
        Assert.That(r[..3], Is.EqualTo(new byte[] { 0x03, 0x01, 0x00 }), "EXTRF written zero alone, then PORF; bits 7:4 zero");
    }

    [TestCase(false, TestName = "SPMCSR by OUT and IN")]
    [TestCase(true, TestName = "SPMCSR by STS and LDS")]
    [Description("16.9.1 SPMCSR: bits 7:5 \"always read as zero\"; SELFPRGEN, PGERS, PGWRT and RFLB are R/W, written with " +
                 "SELFPRGEN; \"Writing any other combination than 10001, 01001, 00101, 00011 or 00001 in the lower five bits " +
                 "will have no effect\"")]
    public void SpmcsrByFirmware(bool sts)
    {
        var sim = new ATtiny13Simulation();
        sim.SelfProgramming.HighFuse = 0xEF;                 // SELFPRGEN programmed
        var r = Run(sim, $"""
            ldi r16, 0xE1
            {Write(0x37, "r16", sts)}
            {Read("r17", 0x37, sts)}
            ldi r16, 0x03
            {Write(0x37, "r16", sts)}
            {Read("r18", 0x37, sts)}
            nop
            nop
            nop
            nop
            ldi r16, 0x05
            {Write(0x37, "r16", sts)}
            {Read("r19", 0x37, sts)}
            nop
            nop
            nop
            nop
            ldi r16, 0x09
            {Write(0x37, "r16", sts)}
            {Read("r20", 0x37, sts)}
            nop
            nop
            nop
            nop
            ldi r16, 0x00
            {Write(0x37, "r16", sts)}
            {Read("r21", 0x37, sts)}
            ldi r16, 0xFF
            {Write(0x37, "r16", sts)}
            {Read("r22", 0x37, sts)}
            ldi r16, 0x02
            {Write(0x37, "r16", sts)}
            {Read("r23", 0x37, sts)}
            """);
        Assert.That(r[..7], Is.EqualTo(new byte[] { 0x01, 0x03, 0x05, 0x09, 0x00, 0x00, 0x00 }),
            "SELFPRGEN (bits 7:5 dropped), PGERS, PGWRT, RFLB, then zero; 11111 and 00010 have no effect");
    }

    [TestCase(false, TestName = "BODCR by OUT and IN")]
    [TestCase(true, TestName = "BODCR by STS and LDS")]
    [Description("7.5.1 BODCR: bits 7:2 read zero; \"First, both BODS and BODSE must be set to one. Second, within four " +
                 "clock cycles, BODS must be set to one and BODSE must be set to zero\"; BODS \"is automatically cleared after " +
                 "three clock cycles\"")]
    public void BodcrByFirmware(bool sts)
    {
        var r = Run(new ATtiny13Simulation(), $"""
            ldi r16, 0xFF
            ldi r19, 0x02
            {Write(0x30, "r16", sts)}
            {Read("r17", 0x30, sts)}
            {Write(0x30, "r19", sts)}
            {Read("r18", 0x30, sts)}
            nop
            nop
            nop
            nop
            {Read("r19", 0x30, sts)}
            """);
        Assert.Multiple(() =>
        {
            Assert.That(r[0] & 0xFD, Is.EqualTo(0x01), "BODSE set, bits 7:2 zero");
            Assert.That(r[1], Is.EqualTo(0x02), "BODS set, BODSE written zero");
            Assert.That(r[2], Is.Zero, "BODS cleared");
        });
    }

    [TestCase(false, TestName = "CLKPR by OUT and IN")]
    [TestCase(true, TestName = "CLKPR by STS and LDS")]
    [Description("6.4.2 CLKPR: bits 6:4 read zero; \"The CLKPCE bit is only updated when the other bits in CLKPR are " +
                 "simultaneously written to zero\"; CLKPS written within four cycles of CLKPCE")]
    public void ClkprByFirmware(bool sts)
    {
        var r = Run(new ATtiny13Simulation(), $"""
            ldi r16, 0xFF
            ldi r20, 0x80
            ldi r21, 0x7F
            ldi r22, 0x00
            {Write(0x26, "r16", sts)}
            {Read("r17", 0x26, sts)}
            {Write(0x26, "r20", sts)}
            {Read("r18", 0x26, sts)}
            {Write(0x26, "r21", sts)}
            {Read("r19", 0x26, sts)}
            {Write(0x26, "r20", sts)}
            {Write(0x26, "r22", sts)}
            {Read("r20", 0x26, sts)}
            """);
        Assert.That(r[..4], Is.EqualTo(new byte[] { 0x00, 0x80, 0x0F, 0x00 }),
            "0xFF changes nothing; CLKPCE alone; CLKPS 1111 with bits 6:4 dropped; back to 0000");
    }

    [TestCase(false, TestName = "WDTCR by OUT and IN")]
    [TestCase(true, TestName = "WDTCR by STS and LDS")]
    [Description("8.5.2 WDTCR: every bit R/W; WDTIF cleared by writing a one; 8.4: WDE set freely, WDP3:0 and the clearing of " +
                 "WDE through WDCE and WDE written together, then within four cycles with WDCE zero")]
    public void WdtcrByFirmware(bool sts)
    {
        var r = Run(new ATtiny13Simulation(), $"""
            ldi r16, 0xFF
            ldi r20, 0x21
            ldi r21, 0x18
            ldi r22, 0x00
            {Write(0x21, "r16", sts)}
            {Read("r17", 0x21, sts)}
            {Write(0x21, "r20", sts)}
            {Read("r18", 0x21, sts)}
            nop
            nop
            nop
            nop
            nop
            {Read("r19", 0x21, sts)}
            {Write(0x21, "r21", sts)}
            {Write(0x21, "r22", sts)}
            nop
            nop
            nop
            nop
            nop
            {Read("r20", 0x21, sts)}
            """);
        Assert.Multiple(() =>
        {
            Assert.That(r[0], Is.EqualTo(0x58), "WDTIE, WDCE, WDE (WDTIF a flag a one clears, WDP held without the sequence)");
            // WDCE written zero inside its four cycles: what it reads is the choice line of part5-choices.md
            Assert.That(r[1] & 0xEF, Is.EqualTo(0x21), "WDP3 and WDP0, WDE cleared, WDTIE written zero");
            Assert.That(r[2], Is.EqualTo(0x21), "WDCE cleared by hardware");
            Assert.That(r[3], Is.Zero, "every bit written zero through the sequence");
        });
    }

    [TestCase(false, TestName = "EECR by OUT and IN")]
    [TestCase(true, TestName = "EECR by STS and LDS")]
    [Description("5.5.3 EECR: bits 7:6 \"will always read as zero\"; EEPM1:0, EERIE and EEMPE are R/W")]
    public void EecrByFirmware(bool sts)
    {
        var r = Run(new ATtiny13Simulation(), $"""
            ldi r16, 0xF8
            {Write(0x1C, "r16", sts)}
            {Read("r17", 0x1C, sts)}
            ldi r16, 0x04
            {Write(0x1C, "r16", sts)}
            {Read("r18", 0x1C, sts)}
            ldi r16, 0x00
            {Write(0x1C, "r16", sts)}
            {Read("r19", 0x1C, sts)}
            """);
        Assert.That(r[..3], Is.EqualTo(new byte[] { 0x38, 0x04, 0x00 }));
    }

    [TestCase(false, TestName = "PINB by OUT and IN")]
    [TestCase(true, TestName = "PINB by STS and LDS")]
    [Description("10.4.4 PINB: bits 7:6 read zero; 10.2.2: \"Writing a logic one to PINxn toggles the value of PORTxn\", a zero " +
                 "nothing; Table 10-4: PB5 is RESET with RSTDISBL unprogrammed and PINB5 reads zero")]
    public void PinbByFirmware(bool sts)
    {
        var r = Run(new ATtiny13Simulation(), $"""
            ldi r16, 0x3F
            out 0x17, r16       ; DDRB: all outputs
            ldi r16, 0xFF
            {Write(0x16, "r16", sts)}
            in r17, 0x18
            nop
            {Read("r18", 0x16, sts)}
            ldi r16, 0x00
            {Write(0x16, "r16", sts)}
            in r19, 0x18
            nop
            {Read("r20", 0x16, sts)}
            """);
        Assert.That(r[..4], Is.EqualTo(new byte[] { 0x3F, 0x1F, 0x3F, 0x1F }));
    }

    [TestCase(false, TestName = "ADCH and ADCL by OUT and IN")]
    [TestCase(true, TestName = "ADCH and ADCL by STS and LDS")]
    [Description("14.12.3 ADCL and ADCH: every bit R (Read/Write row): a firmware write changes neither; 0x05 ADCH, 0x04 ADCL " +
                 "in the Register Summary")]
    public void AdcDataRegistersByFirmware(bool sts)
    {
        var sim = new ATtiny13Simulation();
        sim.Adc.ChannelValues[0] = 5.0 * 291.0 / 1024;        // 0x123
        var r = Run(sim, $"""
            ldi r16, 0xC0
            out 0x06, r16       ; ADEN, ADSC: channel 0
            wait:
            sbic 0x06, 6
            rjmp wait
            ldi r16, 0x00
            ldi r20, 0xFF
            {Write(0x04, "r16", sts)}
            {Write(0x05, "r20", sts)}
            {Read("r17", 0x04, sts)}
            {Read("r18", 0x05, sts)}
            """);
        Assert.That(r[..2], Is.EqualTo(new byte[] { 0x23, 0x01 }));
    }

    // Initial Value rows (X and N/A left out: EEDR, EEPM1:0 and EEPE of EECR, PINB, ACO of ACSR, EEARL's bits 5:0)
    static readonly (int Io, string Name, byte Value, byte Looked)[] Initial =
    [
        (0x3F, "SREG", 0x00, 0xFF), (0x3E, "0x3E (no SPH)", 0x00, 0xFF), (0x3D, "SPL", 0x9F, 0xFF),
        (0x3B, "GIMSK", 0x00, 0xFF), (0x3A, "GIFR", 0x00, 0xFF), (0x39, "TIMSK0", 0x00, 0xFF), (0x38, "TIFR0", 0x00, 0xFF),
        (0x37, "SPMCSR", 0x00, 0xFF), (0x36, "OCR0A", 0x00, 0xFF), (0x35, "MCUCR", 0x00, 0xFF), (0x33, "TCCR0B", 0x00, 0xFF),
        (0x32, "TCNT0", 0x00, 0xFF), (0x30, "BODCR", 0x00, 0xFF), (0x2F, "TCCR0A", 0x00, 0xFF), (0x2E, "DWDR", 0x00, 0xFF),
        (0x29, "OCR0B", 0x00, 0xFF), (0x28, "GTCCR", 0x00, 0xFF),
        (0x26, "CLKPR", 0x00, 0xFF),   // CKDIV8 unprogrammed on the preset: CLKPS 0000
        (0x25, "PRR", 0x00, 0xFF),
        (0x21, "WDTCR", 0x00, 0xF7),   // 0000X000: WDE follows WDRF, checked below
        (0x1E, "EEARL", 0x00, 0xC0), (0x1C, "EECR", 0x00, 0xCD), (0x18, "PORTB", 0x00, 0xFF), (0x17, "DDRB", 0x00, 0xFF),
        (0x15, "PCMSK", 0x00, 0xFF), (0x14, "DIDR0", 0x00, 0xFF), (0x08, "ACSR", 0x00, 0xDF), (0x07, "ADMUX", 0x00, 0xFF),
        (0x06, "ADCSRA", 0x00, 0xFF), (0x05, "ADCH", 0x00, 0xFF), (0x04, "ADCL", 0x00, 0xFF), (0x03, "ADCSRB", 0x00, 0xFF),
        (0x31, "OSCCAL", 0x00, 0x80),  // the calibration byte, checked below
        (0x34, "MCUSR", 0x00, 0xF0),   // the flags, checked below
    ];

    [Test(Description = "8.1: \"During reset, all I/O Registers are set to their initial values\"; the Initial Value rows of the " +
                        "register descriptions, read by the firmware (IN, and LDS for every other row) at power-on and after an " +
                        "external reset that follows a firmware write of 0xFF to every I/O address but SREG")]
    public void InitialValuesReadByFirmware()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        var capture = string.Join("\n", Initial.Select((row, i) =>
            (i % 2 == 0 ? $"in r16, 0x{row.Io:X2}" : $"lds r16, 0x{row.Io + 0x20:X4}") + $"\nsts 0x{0x60 + i:X4}, r16"));
        sim.WithAsm($"""
            {capture}
            break
            ldi r16, 0xFF
            ldi r30, 0x20
            ldi r31, 0
            fill:
            st Z+, r16
            cpi r30, 0x5F
            brne fill
            break
            """);
        byte[] Captured() => Enumerable.Range(0, Initial.Length).Select(i => cpu.ReadData((ushort)(0x60 + i))).ToArray();

        sim.RunToBreak();
        var atPowerOn = Captured();
        cpu.Pc++;                                            // past the BREAK: the fill
        sim.RunToBreak();
        sim.Reset();
        sim.RunToBreak();
        var afterReset = Captured();

        var calibration = sim.SelfProgramming.SignatureRow[1] & 0x7F;
        Assert.Multiple(() =>
        {
            foreach (var (label, got, mcusr) in new[] { ("power-on", atPowerOn, 0x01), ("after the reset", afterReset, 0x03) })
            {
                for (var i = 0; i < Initial.Length; i++)
                    Assert.That(got[i] & Initial[i].Looked, Is.EqualTo(Initial[i].Value), $"{Initial[i].Name}, {label}");
                Assert.That(got[^2], Is.EqualTo(calibration), $"OSCCAL: the 9.6 MHz calibration byte, {label}");
                Assert.That(got[^1], Is.EqualTo(mcusr), $"MCUSR, {label}");
                Assert.That(got[19] & 0x08, Is.EqualTo((got[^1] & 0x08) != 0 ? 0x08 : 0), $"WDTCR WDE follows WDRF, {label}");
            }
        });
    }
}
