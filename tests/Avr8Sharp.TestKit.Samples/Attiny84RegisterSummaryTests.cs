using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapter 22, Register Summary, with the register descriptions it points to, on the ATtiny84 preset:
/// what each register reads after 0xFF and 0x00 are written to it, and its initial value at power-on and after an external reset
/// that follows a firmware write of 0xFF everywhere.
/// </summary>
[TestFixture]
public class Attiny84RegisterSummaryTests
{
    // Address, name, read after 0xFF, read after 0x00 (written one after the other on a fresh chip)
    private static IEnumerable<TestCaseData> Plain()
    {
        TestCaseData R(ushort a, string name, byte ff, byte zero, string why = "") =>
            new TestCaseData(a, ff, zero).SetName($"{name}_0x{a:X2}").SetDescription($"22: {name}{(why == "" ? "" : ": " + why)}");
        yield return R(0x5F, "SREG", 0xFF, 0x00, "I T H S V N Z C, all R/W");
        yield return R(0x5D, "SPL", 0xFF, 0x00);
        yield return R(0x5E, "SPH", 0x03, 0x00, "SP9 SP8 only");
        yield return R(0x5C, "OCR0B", 0xFF, 0x00);
        yield return R(0x5B, "GIMSK", 0x70, 0x00, "INT0 PCIE1 PCIE0; bits 7, 3:0 \"will always read as zero\"");
        yield return R(0x5A, "GIFR", 0x00, 0x00, "INTF0 PCIF1 PCIF0 cleared by writing a logical one");
        yield return R(0x59, "TIMSK0", 0x07, 0x00, "OCIE0B OCIE0A TOIE0");
        yield return R(0x58, "TIFR0", 0x00, 0x00, "flags cleared by writing a one");
        yield return R(0x56, "OCR0A", 0xFF, 0x00);
        yield return R(0x55, "MCUCR", 0x7F, 0x00, "BODS is set only by its timed sequence; BODSE reads one through its four cycles");
        yield return R(0x54, "MCUSR", 0x01, 0x00, "WDRF BORF EXTRF PORF: a flag is reset by writing a logic zero to it; PORF set at power-on");
        yield return R(0x53, "TCCR0B", 0x0F, 0x00, "FOC0A, FOC0B write-only strobes read zero; bits 5:4 reserved");
        yield return R(0x52, "TCNT0", 0xFF, 0x00);
        yield return R(0x51, "OSCCAL", 0xFF, 0x00, "CAL7:0 R/W");
        yield return R(0x50, "TCCR0A", 0xF3, 0x00, "COM0A1:0 COM0B1:0 - - WGM01:0");
        yield return R(0x4F, "TCCR1A", 0xF3, 0x00, "COM1A1:0 COM1B1:0 - - WGM11:10");
        yield return R(0x4E, "TCCR1B", 0xDF, 0x00, "ICNC1 ICES1 - WGM13:12 CS12:0");
        yield return R(0x47, "DWDR", 0xFF, 0x00, "debugWIRE data register: plain memory in the emulator");
        yield return R(0x43, "GTCCR", 0x81, 0x00, "TSM - ... - PSR10; PSR10 stays set while TSM is");
        yield return R(0x42, "TCCR1C", 0x00, 0x00, "FOC1A FOC1B write-only strobes read zero; bits 5:0 reserved");
        yield return R(0x40, "PCMSK1", 0x0F, 0x00, "PCINT11:8; bits 7:4 reserved");
        yield return R(0x3F, "EEARH", 0x01, 0x00, "EEAR8 on the ATtiny84");
        yield return R(0x3E, "EEARL", 0xFF, 0x00);
        yield return R(0x3D, "EEDR", 0xFF, 0x00);
        yield return R(0x3B, "PORTA", 0xFF, 0x00);
        yield return R(0x3A, "DDRA", 0xFF, 0x00);
        yield return R(0x38, "PORTB", 0x0F, 0x00, "PORTB3:0; bits 7:4 reserved");
        yield return R(0x37, "DDRB", 0x0F, 0x00, "DDB3:0; bits 7:4 reserved");
        yield return R(0x35, "GPIOR2", 0xFF, 0x00);
        yield return R(0x34, "GPIOR1", 0xFF, 0x00);
        yield return R(0x33, "GPIOR0", 0xFF, 0x00);
        yield return R(0x32, "PCMSK0", 0xFF, 0x00);
        yield return R(0x30, "USIBR", 0x00, 0x00, "read-only (14.5.2: every bit R)");
        yield return R(0x2F, "USIDR", 0xFF, 0x00);
        yield return R(0x2E, "USISR", 0x0F, 0x00, "USISIF USIOIF USIPF cleared by writing a one, USIDC read-only, USICNT3:0 R/W");
        yield return R(0x2D, "USICR", 0xFC, 0x00, "USICLK, USITC write-only: \"The bit will be read as zero\"");
        yield return R(0x2C, "TIMSK1", 0x27, 0x00, "ICIE1 OCIE1B OCIE1A TOIE1");
        yield return R(0x2B, "TIFR1", 0x00, 0x00, "flags cleared by writing a one");
        yield return R(0x28, "ACSR", 0xCF, 0x00, "ACO read-only (comparator off, inputs equal), ACI cleared by writing a one");
        yield return R(0x27, "ADMUX", 0xFF, 0x00);
        yield return R(0x26, "ADCSRA", 0xEF, 0x00, "ADIF cleared by writing a one; ADSC reads one while the conversion it started runs, until ADEN is cleared");
        yield return R(0x23, "ADCSRB", 0xFF, 0x00, "16.13.4: bits 5 and 3 R/W, the register's own description wins over the summary's \"-\"");
        yield return R(0x21, "DIDR0", 0xFF, 0x00);
        yield return R(0x20, "PRR", 0x0F, 0x00, "PRTIM1 PRTIM0 PRUSI PRADC; bits 7:4 reserved");
    }

    [TestCaseSource(nameof(Plain))]
    public void RegisterReadsItsImplementedBits(ushort address, byte afterFf, byte afterZero)
    {
        var cpu = ATtinyX4Simulation.ATtiny84().Cpu;
        cpu.WriteData(address, 0xFF);
        var ff = cpu.ReadData(address);
        cpu.WriteData(address, 0x00);
        Assert.Multiple(() =>
        {
            Assert.That(ff, Is.EqualTo(afterFf), "after 0xFF");
            Assert.That(cpu.ReadData(address), Is.EqualTo(afterZero), "after 0x00");
        });
    }

    [TestCase((ushort)0x4C, (byte)0x00, Description = "22: TCNT1H:L through TEMP: high byte first, low byte read first")]
    [TestCase((ushort)0x4A, (byte)0x00, Description = "22: OCR1AH:L")]
    [TestCase((ushort)0x48, (byte)0x00, Description = "22: OCR1BH:L")]
    [TestCase((ushort)0x44, (byte)0x18, Description = "22: ICR1H:L, written in mode 12 where ICR1 is TOP (12.11.8)")]
    public void SixteenBitRegisterReadsAllItsBits(ushort low, byte tccr1b)
    {
        var cpu = ATtinyX4Simulation.ATtiny84().Cpu;
        cpu.WriteData(0x4E, tccr1b);
        ushort Write(ushort value)
        {
            cpu.WriteData((ushort)(low + 1), (byte)(value >> 8));
            cpu.WriteData(low, (byte)value);
            var l = cpu.ReadData(low);
            return (ushort)(cpu.ReadData((ushort)(low + 1)) << 8 | l);
        }
        Assert.Multiple(() =>
        {
            Assert.That(Write(0xFFFF), Is.EqualTo((ushort)0xFFFF));
            Assert.That(Write(0x0000), Is.EqualTo((ushort)0x0000));
        });
    }

    [Test(Description = "22 / 6.5.2 CLKPR: CLKPCE - - - CLKPS3:0; \"The CLKPCE bit is only updated when the other bits in CLKPR are simultaneously " +
                        "written to zero\"; CLKPS written with CLKPCE zero within four cycles; bits 6:4 read zero")]
    public void ClkprReadsItsBits()
    {
        var cpu = ATtinyX4Simulation.ATtiny84().Cpu;
        cpu.WriteData(0x46, 0xFF);
        var ff = cpu.ReadData(0x46);
        cpu.WriteData(0x46, 0x80);
        var clkpce = cpu.ReadData(0x46);
        cpu.WriteData(0x46, 0x08);
        var divided = cpu.ReadData(0x46);
        cpu.WriteData(0x46, 0x80);
        cpu.WriteData(0x46, 0x00);
        Assert.Multiple(() =>
        {
            Assert.That(ff, Is.Zero, "0xFF changes nothing");
            Assert.That(clkpce, Is.EqualTo(0x80));
            Assert.That(divided, Is.EqualTo(0x08));
            Assert.That(cpu.ReadData(0x46), Is.Zero);
        });
    }

    [Test(Description = "22 / 8.5.2 WDTCSR: WDIF WDIE WDP3 WDCE WDE WDP2 WDP1 WDP0, all R/W; WDE set freely, WDP and the clearing of WDE through " +
                        "WDCE; WDIF cleared by writing a one")]
    public void WdtcsrReadsItsBits()
    {
        var cpu = ATtinyX4Simulation.ATtiny84().Cpu;
        void Wait() { cpu.Cycles += 5; cpu.Tick(); }
        cpu.WriteData(0x41, 0x48);              // WDIE | WDE
        var set = cpu.ReadData(0x41);
        cpu.WriteData(0x41, 0x18);              // WDCE | WDE
        cpu.WriteData(0x41, 0xE7);              // WDIF (clears) WDIE WDP3 WDP2:0, WDE 0
        Wait();
        var all = cpu.ReadData(0x41);
        cpu.WriteData(0x41, 0x18);
        cpu.WriteData(0x41, 0x00);
        Wait();
        Assert.Multiple(() =>
        {
            Assert.That(set, Is.EqualTo(0x48));
            Assert.That(all, Is.EqualTo(0x67));
            Assert.That(cpu.ReadData(0x41), Is.Zero);
        });
    }

    [Test(Description = "22 / 5.5.4 EECR: - - EEPM1 EEPM0 EERIE EEMPE EEPE EERE; EEMPE \"cleared by hardware\" four cycles after it is written")]
    public void EecrReadsItsBits()
    {
        var cpu = ATtinyX4Simulation.ATtiny84().Cpu;
        cpu.WriteData(0x3C, 0xF8);
        var bits = cpu.ReadData(0x3C);
        cpu.WriteData(0x3C, 0x00);
        var zero = cpu.ReadData(0x3C);
        cpu.WriteData(0x3C, 0x04);
        var eempe = cpu.ReadData(0x3C);
        cpu.Cycles += 5; cpu.Tick();
        Assert.Multiple(() =>
        {
            Assert.That(bits, Is.EqualTo(0x38), "EEPM1:0 EERIE; bits 7:6 read zero");
            Assert.That(zero, Is.Zero);
            Assert.That(eempe, Is.EqualTo(0x04));
            Assert.That(cpu.ReadData(0x3C), Is.Zero);
        });
    }

    [TestCase((byte)0x01)]
    [TestCase((byte)0x03)]
    [TestCase((byte)0x05)]
    [TestCase((byte)0x09)]
    [TestCase((byte)0x11)]
    [TestCase((byte)0x21)]
    [Description("22 / 18.9.1 SPMCSR: - - RSIG CTPB RFLB PGWRT PGERS SPMEN: each command reads back until its SPM or LPM window ends; bits 7:6 " +
                 "\"will always read as zero\" (RSIG is marked R but 18.6.3 has software set it: the emulator takes the write)")]
    public void SpmcsrReadsItsCommand(byte command)
    {
        var cpu = ATtinyX4Simulation.ATtiny84().Cpu;
        cpu.WriteData(0x57, (byte)(command | 0xC0));
        var read = cpu.ReadData(0x57);
        cpu.Cycles += 5; cpu.Tick();
        Assert.Multiple(() =>
        {
            Assert.That(read, Is.EqualTo(command));
            Assert.That(cpu.ReadData(0x57), Is.Zero, "cleared by hardware");
        });
    }

    [Test(Description = "22 / 10.3.4, 10.3.7 PINA, PINB: \"Writing a logic one to PINxn toggles the value of PORTxn\", a zero changes nothing; PINB bits " +
                        "7:4 read zero; PB3 is RESET with the default fuses and reads zero")]
    public void PinRegistersToggleThePort()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(0x39, 0xFF);
        cpu.WriteData(0x36, 0xFF);
        cpu.WriteData(0x39, 0x00);
        cpu.WriteData(0x36, 0x00);
        cpu.Cycles += 3; cpu.Tick();
        Assert.Multiple(() =>
        {
            Assert.That(cpu.ReadData(0x3B), Is.EqualTo(0xFF), "PORTA toggled");
            Assert.That(cpu.ReadData(0x38), Is.EqualTo(0x0F), "PORTB toggled");
            Assert.That(cpu.ReadData(0x39), Is.EqualTo(0xFF), "inputs with pull-ups");
            Assert.That(cpu.ReadData(0x36), Is.EqualTo(0x07), "PB3 is RESET; bits 7:4 zero");
        });
    }

    [Test(Description = "5.5.2 EEARL: \"EEAR7 is unused in ATtiny24 and will always read zero\"; 5.5.1 EEARH: \"EEAR8 ... is reserved in ATtiny24 and ATtiny44\"")]
    public void SmallerChipsHaveFewerAddressBits()
    {
        var t24 = ATtinyX4Simulation.ATtiny24().Cpu;
        var t44 = ATtinyX4Simulation.ATtiny44().Cpu;
        foreach (var c in new[] { t24, t44 }) { c.WriteData(0x3E, 0xFF); c.WriteData(0x3F, 0xFF); }
        Assert.Multiple(() =>
        {
            Assert.That(t24.ReadData(0x3E), Is.EqualTo(0x7F));
            Assert.That(t24.ReadData(0x3F), Is.Zero);
            Assert.That(t44.ReadData(0x3E), Is.EqualTo(0xFF));
            Assert.That(t44.ReadData(0x3F), Is.Zero);
        });
    }

    // Initial values that are not zero, and the bits whose initial value is X or N/A
    private static readonly Dictionary<ushort, byte> NonZero = new()
    {
        [0x5D] = 0x5F, [0x5E] = 0x02,   // SP = RAMEND 0x25F
        [0x51] = 0x80,                  // OSCCAL = the calibration byte of the preset
    };
    private static readonly Dictionary<ushort, byte> Determinate = new()
    {
        [0x41] = 0xF7,                  // WDTCSR: WDE X
        [0x3C] = 0xCD,                  // EECR: EEPM1:0 X, EEPE X
        [0x28] = 0xDF,                  // ACSR: ACO N/A
    };
    // PINA, PINB (N/A), EEARL, EEARH (X) and the reserved addresses 0x02, 0x09, 0x0A, 0x11
    private static readonly ushort[] Skipped = [0x39, 0x36, 0x3E, 0x3F, 0x22, 0x29, 0x2A, 0x31];

    [TestCase(false, (byte)0x01, Description = "22 and the register descriptions: the initial value of every register at power-on; MCUSR PORF " +
                                               "(8.5.1 \"set if a Power-on Reset occurs\")")]
    [TestCase(true, (byte)0x03, Description = "8.1 \"During reset, all I/O Registers are set to their initial values\": after firmware writes 0xFF to " +
                                              "every register (SREG 0x7F) and an external reset, MCUSR PORF | EXTRF (PORF \"only reset by writing a logic zero\")")]
    public void RegistersHoldTheirInitialValues(bool afterReset, byte mcusr)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        if (afterReset)
        {
            // From 0x5C down to PRR, so that PRR stops nothing before its registers are written
            sim.WithAsm(@"
                ldi r16, 0xFF
                ldi r26, 0x5D
                ldi r27, 0
            loop:
                st -X, r16
                cpi r26, 0x20
                brne loop
                ldi r16, 0x7F
                out 0x3F, r16
                break");
            sim.RunToBreak();
            sim.Reset();
        }
        var cpu = sim.Cpu;
        Assert.Multiple(() =>
        {
            for (ushort a = 0x20; a < 0x60; a++)
            {
                if (Skipped.Contains(a)) continue;
                var mask = Determinate.GetValueOrDefault(a, (byte)0xFF);
                var expected = a == 0x54 ? mcusr : NonZero.GetValueOrDefault(a);
                Assert.That(cpu.ReadData(a) & mask, Is.EqualTo(expected & mask), $"0x{a:X2}");
            }
        });
    }
}
