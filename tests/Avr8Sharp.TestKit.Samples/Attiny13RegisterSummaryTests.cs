using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) section 20, Register Summary, with the register descriptions it points to: every register
/// the preset mounts keeps the bits it has (0xFF and 0x00 written, read back) and holds its "Initial Value" at power-on
/// and after a reset that follows a firmware write of 0xFF everywhere.
/// </summary>
[TestFixture]
public class Attiny13RegisterSummaryTests
{
    // Data address, name, the value read back after 0xFF (after 0x00 every one reads 0), and the bits looked at.
    // Left out, with the test that pins them: GIFR, TIFR0 (flags cleared by a one), SPMCSR (SpmCommandBitsTests),
    // BODCR (BodSleepTests), CLKPR (ClockPrescalerChangeEnableTests), WDTCR (WatchdogChangeEnableTests), EECR (EepromTests),
    // PINB (a one toggles PORTB). OSCCAL is in OscillatorCalibrationTests.
    private static readonly (ushort Address, string Name, byte AfterOnes, byte Looked)[] ReadBack =
    [
        (0x5F, "SREG", 0xFF, 0xFF),
        (0x5D, "SPL", 0xFF, 0xFF),
        (0x5B, "GIMSK", 0x60, 0xFF),
        (0x59, "TIMSK0", 0x0E, 0xFF),
        (0x56, "OCR0A", 0xFF, 0xFF),
        (0x55, "MCUCR", 0x7B, 0xFF),
        // FOC0A and FOC0B: "The FOC0A bit is always read as zero" (11.9.2)
        (0x53, "TCCR0B", 0x0F, 0xFF),
        (0x52, "TCNT0", 0xFF, 0xFF),
        (0x4F, "TCCR0A", 0xF3, 0xFF),
        (0x4E, "DWDR", 0xFF, 0xFF),
        (0x49, "OCR0B", 0xFF, 0xFF),
        // PSR10 stays set while TSM is set (11.9.x GTCCR)
        (0x48, "GTCCR", 0x81, 0xFF),
        (0x45, "PRR", 0x03, 0xFF),
        (0x3E, "EEARL", 0x3F, 0xFF),
        (0x3D, "EEDR", 0xFF, 0xFF),
        (0x38, "PORTB", 0x3F, 0xFF),
        (0x37, "DDRB", 0x3F, 0xFF),
        (0x35, "PCMSK", 0x3F, 0xFF),
        (0x34, "DIDR0", 0x3F, 0xFF),
        // ACO is the comparator's output and ACI a flag cleared by a one
        (0x28, "ACSR", 0xCB, 0xCF),
        (0x27, "ADMUX", 0x63, 0xFF),
        // ADSC starts a conversion and ADIF is a flag cleared by a one
        (0x26, "ADCSRA", 0xAF, 0xAF),
        (0x23, "ADCSRB", 0x47, 0xFF),
    ];

    [Test(Description = "Register Summary: each register's R/W bits take what firmware writes and the bits marked '-' read zero")]
    public void ImplementedBitsReadBack()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        Assert.Multiple(() =>
        {
            foreach (var (address, name, afterOnes, looked) in ReadBack)
            {
                cpu.WriteData(address, 0xFF);
                Assert.That(cpu.ReadData(address) & looked, Is.EqualTo(afterOnes), $"{name} after 0xFF");
                cpu.WriteData(address, 0x00);
                Assert.That(cpu.ReadData(address) & looked, Is.Zero, $"{name} after 0x00");
            }
        });
    }

    [Test(Description = "8.5.1 MCUSR: WDRF, BORF, EXTRF and PORF are R/W: a firmware write of zero clears each, and only that one")]
    public void McusrFlagsClearByWritingZero()
    {
        var sim = new ATtiny13Simulation();
        sim.Reset();                                   // PORF from the power-on, EXTRF from this reset
        Assert.That(sim.Cpu.ReadData(0x54), Is.EqualTo(0x03));
        sim.Cpu.WriteData(0x54, 0x01);                 // EXTRF written zero
        Assert.That(sim.Cpu.ReadData(0x54), Is.EqualTo(0x01));
        sim.Cpu.WriteData(0x54, 0x00);
        Assert.That(sim.Cpu.ReadData(0x54), Is.Zero);
    }

    // Initial values of the register descriptions; X and N/A (EEARL, EEDR, EEPM1:0 and EEPE of EECR, PINB) and the
    // calibration byte of OSCCAL apart. MCUSR is checked on its own.
    private static readonly (ushort Address, string Name, byte Value, byte Looked)[] Initial =
    [
        (0x5F, "SREG", 0x00, 0xFF), (0x5D, "SPL", 0x9F, 0xFF), (0x5E, "0x3E (no SPH)", 0x00, 0xFF),
        (0x5B, "GIMSK", 0x00, 0xFF), (0x5A, "GIFR", 0x00, 0xFF), (0x59, "TIMSK0", 0x00, 0xFF),
        (0x58, "TIFR0", 0x00, 0xFF), (0x57, "SPMCSR", 0x00, 0xFF), (0x56, "OCR0A", 0x00, 0xFF),
        (0x55, "MCUCR", 0x00, 0xFF), (0x53, "TCCR0B", 0x00, 0xFF), (0x52, "TCNT0", 0x00, 0xFF),
        (0x50, "BODCR", 0x00, 0xFF), (0x4F, "TCCR0A", 0x00, 0xFF), (0x4E, "DWDR", 0x00, 0xFF),
        (0x49, "OCR0B", 0x00, 0xFF), (0x48, "GTCCR", 0x00, 0xFF),
        (0x46, "CLKPR", 0x00, 0xFF),   // CKDIV8 unprogrammed on the preset: CLKPS 0000
        (0x45, "PRR", 0x00, 0xFF),
        (0x41, "WDTCR", 0x00, 0xF7),   // 0000X000: WDE follows WDRF (checked in the test)
        (0x3E, "EEARL", 0x00, 0xC0), (0x3C, "EECR", 0x00, 0xCD),
        (0x38, "PORTB", 0x00, 0xFF), (0x37, "DDRB", 0x00, 0xFF), (0x35, "PCMSK", 0x00, 0xFF),
        (0x34, "DIDR0", 0x00, 0xFF),
        (0x28, "ACSR", 0x00, 0xDF),    // ACO is the comparator's output, N/A
        (0x27, "ADMUX", 0x00, 0xFF), (0x26, "ADCSRA", 0x00, 0xFF), (0x25, "ADCH", 0x00, 0xFF),
        (0x24, "ADCL", 0x00, 0xFF), (0x23, "ADCSRB", 0x00, 0xFF),
    ];

    [TestCase(false, TestName = "InitialValues_AtPowerOn")]
    [TestCase(true, TestName = "InitialValues_AfterAResetThatFollowsAWriteOf0xFFEverywhere")]
    [Description("8.1: \"During reset, all I/O Registers are set to their initial values\"; the Initial Value rows of the register descriptions")]
    public void InitialValues(bool afterWrite)
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        if (afterWrite)
        {
            sim.WithAsm("""
                ldi r16, 0xFF
                ldi r30, 0x20
                ldi r31, 0
            loop:
                st Z+, r16
                cpi r30, 0x5F       ; SREG left alone: I set would let an interrupt push onto SP = 0xFF, past RAMEND
                brne loop
                break
            """);
            sim.RunToBreak();
            sim.Reset();
        }
        var mcusr = cpu.ReadData(0x54);
        Assert.Multiple(() =>
        {
            foreach (var (address, name, value, looked) in Initial)
                Assert.That(cpu.ReadData(address) & looked, Is.EqualTo(value), name);
            Assert.That(cpu.ReadData(0x51), Is.EqualTo(sim.SelfProgramming.SignatureRow[1] & 0x7F), "OSCCAL: the 9.6 MHz calibration byte");
            // WDE: "This bit is overridden by WDRF in MCUSR"
            Assert.That(cpu.ReadData(0x41) & 0x08, Is.EqualTo((mcusr & 0x08) != 0 ? 0x08 : 0), "WDTCR WDE follows WDRF");
            if (!afterWrite) Assert.That(mcusr, Is.EqualTo(0x01), "MCUSR at power-on: PORF");
            else Assert.That(mcusr & 0x03, Is.EqualTo(0x03), "MCUSR after an external reset: EXTRF set, PORF kept");
        });
    }
}
