using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The ATtiny85's Register Summary (Atmel-2586Q section 23) on the preset, register by register: what firmware reads
/// back after writing 0xFF and 0x00 (the bits the summary names, as the register descriptions give their access), and
/// the "Initial Value" of every register, at power-on and after an external reset that follows a firmware write of 0xFF
/// to every register.
/// </summary>
[TestFixture]
public class Attiny85RegisterSummaryTests
{
    // I/O address, name, read after 0xFF, read after 0x00, and the sentence of the register description behind a
    // value that is not the summary's bits
    private static IEnumerable<TestCaseData> Registers()
    {
        TestCaseData R(int io, string name, int ff, int zero, string why = "all named bits R/W")
            => new TestCaseData(io, ff, zero).SetName($"{name}_0x{io:X2}").SetDescription($"23 Register Summary, {name}: {why}");
        yield return R(0x3F, "SREG", 0xFF, 0x00);
        yield return R(0x3E, "SPH", 0x03, 0x00, "SP9 SP8 only (4.6.1)");
        yield return R(0x3D, "SPL", 0xFF, 0x00);
        yield return R(0x3B, "GIMSK", 0x60, 0x00, "INT0 PCIE");
        yield return R(0x3A, "GIFR", 0x00, 0x00, "INTF0, PCIF: \"the flag can be cleared by writing a logical one to it\"");
        yield return R(0x39, "TIMSK", 0x7E, 0x00);
        yield return R(0x38, "TIFR", 0x00, 0x00, "flags cleared by writing a logic one");
        yield return R(0x37, "SPMCSR", 0x00, 0x00, "SELFPRGEN unprogrammed; the command bits clear after four cycles");
        yield return R(0x35, "MCUCR", 0x7F, 0x00, "BODS set only by the timed sequence (7.5.1); BODSE, R in the table but written by the sequence the text gives, keeps what is written");
        yield return R(0x34, "MCUSR", 0x01, 0x00, "PORF \"is reset only by writing a logic zero to the flag\"");
        yield return R(0x33, "TCCR0B", 0x0F, 0x00, "FOC0A FOC0B are W (strobes), bits 5:4 R");
        yield return R(0x32, "TCNT0", 0xFF, 0x00);
        yield return R(0x31, "OSCCAL", 0xFF, 0x00);
        yield return R(0x30, "TCCR1", 0xFF, 0x00);
        yield return R(0x2F, "TCNT1", 0xFF, 0x00);
        yield return R(0x2E, "OCR1A", 0xFF, 0x00);
        yield return R(0x2D, "OCR1C", 0xFF, 0x00);
        yield return R(0x2C, "GTCCR", 0xF1, 0x00, "FOC1B FOC1A are W; PSR1 \"will always read as zero\" (12.3.2); PSR0 stays set while TSM is set (11.9.1)");
        yield return R(0x2B, "OCR1B", 0xFF, 0x00);
        yield return R(0x2A, "TCCR0A", 0xF3, 0x00, "bits 3:2 R");
        yield return R(0x29, "OCR0A", 0xFF, 0x00);
        yield return R(0x28, "OCR0B", 0xFF, 0x00);
        yield return R(0x27, "PLLCSR", 0x82, 0x00, "LSM PLLE R/W, PLOCK R (the PLL locks later); \"The bit PCKE can only be set, if the PLL has been enabled earlier\"");
        yield return R(0x26, "CLKPR", 0x00, 0x00, "\"CLKPCE bit is only updated when the other bits in CLKPR are simultaneously written to zero\"; CLKPS needs CLKPCE");
        yield return R(0x25, "DT1A", 0xFF, 0x00);
        yield return R(0x24, "DT1B", 0xFF, 0x00);
        yield return R(0x23, "DTPS1", 0x03, 0x00);
        yield return R(0x22, "DWDR", 0xFF, 0x00);
        yield return R(0x21, "WDTCR", 0x6F, 0x08, "WDIF cleared by a one, WDCE clears after four cycles, the clear of WDE needs WDCE; WDP is free at safety level 1 (Table 8-1: \"No limitations\")");
        yield return R(0x20, "PRR", 0x0F, 0x00);
        yield return R(0x1F, "EEARH", 0x01, 0x00);
        yield return R(0x1E, "EEARL", 0xFF, 0x00);
        yield return R(0x1D, "EEDR", 0xFF, 0x00);
        yield return R(0x18, "PORTB", 0x3F, 0x00);
        yield return R(0x17, "DDRB", 0x3F, 0x00);
        yield return R(0x15, "PCMSK", 0x3F, 0x00);
        yield return R(0x14, "DIDR0", 0x3F, 0x00);
        yield return R(0x13, "GPIOR2", 0xFF, 0x00);
        yield return R(0x12, "GPIOR1", 0xFF, 0x00);
        yield return R(0x11, "GPIOR0", 0xFF, 0x00);
        yield return R(0x10, "USIBR", 0x00, 0x00, "15.5.2: all bits R");
        yield return R(0x0F, "USIDR", 0xFF, 0x00);
        yield return R(0x0E, "USISR", 0x0F, 0x00, "flags cleared by a one, USIDC R");
        yield return R(0x0D, "USICR", 0xFC, 0x00, "USICLK and USITC are W (strobes)");
        yield return R(0x08, "ACSR", 0xCB, 0x00, "ACO R (0 with ACD set), ACI cleared by a one, bit 2 R");
        yield return R(0x07, "ADMUX", 0xFF, 0x00);
        yield return R(0x06, "ADCSRA", 0xEF, 0x00, "ADSC reads one while the conversion it started runs; ADIF cleared by a one; ADEN clear stops it");
        yield return R(0x03, "ADCSRB", 0xE7, 0x00, "bits 4:3 R");
    }

    [TestCaseSource(nameof(Registers))]
    public void Register_Reads_Back_Its_Implemented_Bits(int io, int ff, int zero)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm($@"
            ldi r16, 0xFF
            out 0x{io:X2}, r16
            nop
            nop
            nop
            nop
            in r17, 0x{io:X2}
            ldi r16, 0x00
            out 0x{io:X2}, r16
            nop
            nop
            nop
            nop
            in r18, 0x{io:X2}
            break");
        sim.RunToBreak();
        Assert.That((sim.Cpu.ReadData(17), sim.Cpu.ReadData(18)), Is.EqualTo(((byte)ff, (byte)zero)));
    }

    [Test]
    [Description("5.5.4 EECR: EEPM1:0 and EERIE R/W; \"When EEMPE has been written to one by software, hardware clears the bit to zero " +
                 "after four clock cycles\"; \"The EEMPE bit must be written to one before a logical one is written to EEPE, otherwise no " +
                 "EEPROM write takes place\": 0xFE (no EERE) reads 0x38")]
    public void Eecr_Reads_Back_Its_Mode_And_Enable_Bits()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm("ldi r16, 0xFE\nout 0x1C, r16\nnop\nnop\nnop\nnop\nin r17, 0x1C\nldi r16, 0\nout 0x1C, r16\nin r18, 0x1C\nbreak");
        sim.RunToBreak();
        Assert.That((sim.Cpu.ReadData(17), sim.Cpu.ReadData(18)), Is.EqualTo(((byte)0x38, (byte)0x00)));
    }

    [Test]
    [Description("10.4.4 PINB: bits 5:0 R (writing a one toggles PORTBn, 10.2.2), bits 7:6 R; PB5 is RESET, whose digital input is off")]
    public void Pinb_Is_Read_Only_And_Toggles_Portb()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(@"
            ldi r16, 0xFF
            out 0x16, r16
            nop
            in r17, 0x18
            in r18, 0x16
            ldi r16, 0x00
            out 0x16, r16
            nop
            in r19, 0x18
            break");
        sim.RunToBreak();
        // PORTB toggled to 0x3F: inputs with pull-ups read one, PB5 (RESET) reads zero
        Assert.That(new[] { sim.Cpu.ReadData(17), sim.Cpu.ReadData(18), sim.Cpu.ReadData(19) }, Is.EqualTo(new byte[] { 0x3F, 0x1F, 0x3F }));
    }

    // Initial values from the register descriptions; X and N/A (EEARH, EEARL, EECR EEPM/EEPE, PINB, ACSR ACO) left out
    private static readonly Dictionary<int, byte> Initial = new()
    {
        [0x3E] = 0x02, [0x3D] = 0x5F,      // SP = RAMEND 0x25F (4.6.1)
        [0x31] = 0x80,                     // OSCCAL = the 8 MHz calibration byte of the preset's signature row
        [0x2D] = 0xFF,                     // OCR1C (12.3.6)
    };

    [TestCase(false, (byte)0x01)]
    [TestCase(true, (byte)0x03)]
    [Description("23 Register Summary with the initial values of the register descriptions; MCUSR: PORF at power-on, PORF and " +
                 "EXTRF after an external reset (8.5.1); WDTCR: WDE \"X\" reads 0 without WDRF (8.5.2)")]
    public void Registers_Hold_Their_Initial_Values(bool reset, byte mcusr)
    {
        var sim = new ATtiny85Simulation();
        if (reset)
        {
            // Firmware writes 0xFF to every register but SP and SREG, PRR last but one so that nothing is frozen first,
            // then SREG
            var addresses = Enumerable.Range(0x00, 0x3D).Where(a => a != 0x20).Append(0x20).Append(0x3F);
            sim.WithAsm("ldi r16, 0xFF\n" + string.Join("\n", addresses.Select(a => $"out 0x{a:X2}, r16")) + "\nbreak");
            sim.RunToBreak();
            sim.Reset();
        }
        Assert.Multiple(() =>
        {
            for (var io = 0x00; io <= 0x3F; io++)
            {
                if (io is 0x1F or 0x1E or 0x1C or 0x16 or 0x08) continue;
                var expected = io == 0x34 ? mcusr : Initial.GetValueOrDefault(io);
                Assert.That(sim.Cpu.ReadData((ushort)(io + 0x20)), Is.EqualTo(expected), $"I/O 0x{io:X2}");
            }
            Assert.That(sim.Cpu.ReadData(0x3C) & 0xCB, Is.Zero, "EECR without EEPM and EEPE");
            Assert.That(sim.Cpu.ReadData(0x28) & 0xDF, Is.Zero, "ACSR without ACO");
        });
    }
}
