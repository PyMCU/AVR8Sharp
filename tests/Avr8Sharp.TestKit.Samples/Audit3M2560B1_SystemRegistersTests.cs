using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Third datasheet audit, ATmega2560 10.13 (OSCCAL, CLKPR), 11.1 to 11.7 and 11.10.1 (SMCR, the wake-up time of each
/// sleep mode) and 12.5.1 (MCUSR), on the Mega preset.
/// </summary>
[TestFixture]
public class Audit3M2560B1_SystemRegistersTests
{
    private const int SMCR = 0x53, MCUSR = 0x54, CLKPR = 0x61, OSCCAL = 0x66;

    [Test(Description = "11.10.1 SMCR: bits 7:4 R, initial 0; SM2:0 and SE R/W, initial 0")]
    public void SmcrLayout()
    {
        var mega = new ArduinoMegaSimulation();
        var initial = mega.Cpu.ReadData(SMCR);
        mega.Cpu.WriteData(SMCR, 0xFE);
        Assert.Multiple(() =>
        {
            Assert.That(initial, Is.Zero);
            Assert.That(mega.Cpu.ReadData(SMCR), Is.EqualTo(0x0E));
        });
    }

    private static ulong CyclesToTheVector(int smcr)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            .org 0
            jmp main
            .org 0x30
            break              ; WDT vector
        main:
            ldi r16, 0x40
            sts 0x60, r16      ; WDIE: Interrupt mode, 16 ms
            ldi r16, " + smcr + @"
            out 0x33, r16
            sei
            sleep
            rjmp main");
        mega.RunToBreak();
        return mega.Cpu.Cycles;
    }

    [TestCase(0x03, 0, TestName = "ADC Noise Reduction (001): none")]
    [TestCase(0x05, 16384, TestName = "Power-down (010): 16K CK, the crystal of the Mega")]
    [TestCase(0x07, 16384, TestName = "Power-save (011): 16K CK")]
    [TestCase(0x0D, 6, TestName = "Standby (110): six clock cycles")]
    [TestCase(0x0F, 6, TestName = "Extended Standby (111): six clock cycles")]
    [TestCase(0x09, 0, TestName = "Reserved (100): the emulator sleeps as in idle")]
    [TestCase(0x0B, 0, TestName = "Reserved (101): the emulator sleeps as in idle")]
    [Description("The watchdog interrupt wakes each mode (11.1: \"The MCU is then halted for four cycles in addition to the start-up time\"), " +
                 "measured against idle: 11.4 \"The wake-up period is defined by the same CKSEL Fuses that define the Reset Time-out period\" " +
                 "(Table 10-4, CKSEL0 = 1, SUT = 11: 16K CK), 11.5 \"identical to Power-down\", 11.6 and 11.7 \"From Standby mode, the " +
                 "device wakes up in six clock cycles\"")]
    public void WakeUpTimeOfEachMode(int smcr, int startUp)
    {
        var idle = CyclesToTheVector(0x01);
        Assert.That(CyclesToTheVector(smcr) - idle, Is.EqualTo((ulong)startUp));
    }

    [Test(Description = "11.1: \"The contents of the Register File and SRAM are unaltered when the device wakes up from sleep\": a power-down " +
                        "woken by the watchdog interrupt, whose vector touches neither")]
    public void WakeUpLeavesRegistersAndSram()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            .org 0
            jmp main
            .org 0x30
            reti               ; WDT vector
        main:
            ldi r21, 0x5A
            sts 0x0300, r21
            ldi r16, 0x40
            sts 0x60, r16
            ldi r16, 0x05
            out 0x33, r16      ; power-down, SE
            sei
            sleep
            lds r22, 0x0300
            break");
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[21], Is.EqualTo(0x5A));
            Assert.That(mega.Data[22], Is.EqualTo(0x5A));
            Assert.That(mega.Cpu.SleepMode, Is.EqualTo(AVR8Sharp.Core.SleepMode.PowerDown));
        });
    }

    [TestCase(0, 0x69, 0x02, 0x01, true, TestName = "INT0 falling edge wakes from power-down")]
    [TestCase(4, 0x6A, 0x02, 0x10, false, TestName = "INT4 falling edge does not wake from power-down")]
    [Description("11.4: \"Only an External Reset, a Watchdog Reset, a Brown-out Reset, 2-wire Serial Interface address match, an external " +
                 "level interrupt on INT7:4, an external interrupt on INT3:0, or a pin change interrupt can wake up the MCU\"; Table 11-1 " +
                 "note 3: \"For INT7:4, only level interrupt\"; 10.2.2: \"some external interrupts are detected by asynchronous logic\"")]
    public void ExternalInterruptEdgeInPowerDown(int intn, int eicr, int isc, int eimsk, bool wakes)
    {
        var mega = new ArduinoMegaSimulation();
        var port = intn == 0 ? mega.PortD : mega.PortE;
        var pin = (byte)(intn == 0 ? 0 : 4);
        mega.WithAsm(@"
            .org 0
            jmp main
            .org 0x04
            inc r20            ; INT0
            reti
            .org 0x14
            inc r20            ; INT4
            reti
        main:
            ldi r20, 0
            ldi r16, " + isc + @"
            sts " + eicr + @", r16
            ldi r16, " + eimsk + @"
            out 0x1D, r16
            ldi r16, 0x05
            out 0x33, r16      ; power-down, SE
            sei
        loop:
            sleep
            rjmp loop");
        port.SetPinValue(pin, true);
        mega.RunCycles(1000);
        port.SetPinValue(pin, false);
        mega.RunCycles(40_000);
        Assert.That(mega.Data[20], Is.EqualTo(wakes ? 1 : 0));
    }

    [Test(Description = "10.10: \"The clock also will be output during reset, and the normal operation of I/O pin will be overridden when the " +
                        "fuse is programmed\": with CKOUT programmed PE7 stays the clock output through a reset, PINE7 reading 0 (the " +
                        "emulator shows no clock edges, docs/peripherals/index.md)")]
    public void CkoutKeepsPe7ThroughAReset()
    {
        var mega = new ArduinoMegaSimulation();
        mega.SelfProgramming.LowFuse = 0xBF;
        mega.Reset();
        var cpu = mega.Cpu;
        cpu.WriteData(0x2D, 0x00);          // DDRE: inputs
        cpu.WriteData(0x2E, 0xFF);          // PORTE: pull-ups
        mega.RunCycles(4);
        Assert.That(cpu.ReadData(0x2C), Is.EqualTo(0x7F));
    }

    [Test(Description = "12.5.1 MCUSR: bits 7:5 R, read 0; \"PORF: This bit is set if a Power-on Reset occurs. The bit is reset only by " +
                        "writing a logic zero to the flag\"; JTRF, WDRF, BORF, EXTRF are reset by writing a logic zero. Writing ones sets nothing")]
    public void McusrFlagsAreClearedByZeroOnly()
    {
        var mega = new ArduinoMegaSimulation();
        var cpu = mega.Cpu;
        var powerOn = cpu.ReadData(MCUSR);
        cpu.WriteData(MCUSR, 0xFF);
        var afterOnes = cpu.ReadData(MCUSR);
        mega.Reset();
        var afterReset = cpu.ReadData(MCUSR);
        cpu.WriteData(MCUSR, 0xFD);
        var extrfCleared = cpu.ReadData(MCUSR);
        cpu.WriteData(MCUSR, 0x00);
        Assert.Multiple(() =>
        {
            Assert.That(powerOn, Is.EqualTo(0x01), "PORF");
            Assert.That(afterOnes, Is.EqualTo(0x01), "ones set nothing, bits 7:5 read 0");
            Assert.That(afterReset, Is.EqualTo(0x03), "an external reset adds EXTRF and keeps PORF");
            Assert.That(extrfCleared, Is.EqualTo(0x01), "a zero clears EXTRF only");
            Assert.That(cpu.ReadData(MCUSR), Is.Zero, "PORF cleared by a zero");
        });
    }

    [Test(Description = "10.13.1 OSCCAL: R/W, initial value the device specific calibration value; \"A pre-programmed calibration value is " +
                        "automatically written to this register during chip reset\"; \"The application software can write this register\"")]
    public void OsccalIsWritableAndReloadedByAReset()
    {
        var mega = new ArduinoMegaSimulation();
        var cpu = mega.Cpu;
        var calibration = cpu.ReadData(OSCCAL);
        cpu.WriteData(OSCCAL, 0x55);
        var written = cpu.ReadData(OSCCAL);
        mega.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(written, Is.EqualTo(0x55));
            Assert.That(cpu.ReadData(OSCCAL), Is.EqualTo(calibration));
        });
    }

    [Test(Description = "10.13.2 CLKPR: \"The CLKPCE bit is only updated when the other bits in CLKPR are simultaneously written to zero\": " +
                        "0x81 opens no window and a CLKPS write after it is not taken; bits 6:4 are R and read 0")]
    public void ClkpceOnlyWithTheOtherBitsZero()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            LDI r16, 0x81
            LDI r17, 0x01
            STS 0x61, r16
            LDS r20, 0x61
            STS 0x61, r17
            LDS r21, 0x61
            LDI r16, 0x80
            LDI r17, 0x7F      ; CLKPS 1111 with bits 6:4
            STS 0x61, r16
            STS 0x61, r17
            LDS r22, 0x61
            BREAK");
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.Zero, "CLKPCE not set");
            Assert.That(mega.Data[21], Is.Zero, "CLKPS not changed");
            Assert.That(mega.Data[22], Is.EqualTo(0x0F), "bits 6:4 read zero");
        });
    }

    [Test(Description = "10.13.2: \"If CKDIV8 is programmed, CLKPS bits are reset to '0011' ... Note that any value can be written to the " +
                        "CLKPS bits regardless of the CKDIV8 Fuse setting\": with CKDIV8 programmed the Mega resets to 0011 and the timed " +
                        "sequence writes 0000")]
    public void AnyClkpsRegardlessOfCkdiv8()
    {
        var mega = new ArduinoMegaSimulation();
        mega.SelfProgramming.LowFuse &= 0x7F;
        mega.Reset();
        var atReset = mega.Cpu.ReadData(CLKPR);
        mega.WithAsm(@"
            LDI r16, 0x80
            LDI r17, 0x00
            STS 0x61, r16
            STS 0x61, r17
            LDS r20, 0x61
            BREAK");
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(atReset, Is.EqualTo(0x03));
            Assert.That(mega.Data[20], Is.Zero);
        });
    }
}
