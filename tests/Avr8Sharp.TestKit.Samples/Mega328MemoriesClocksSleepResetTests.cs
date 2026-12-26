using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;
using AVR8Sharp.Core;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) chapters 8 (AVR Memories), 9 (System Clock and Clock Options), 10 (Power Management and Sleep
/// Modes) and 11 (System Control and Reset), by firmware on the Uno preset: the statements the earlier audits had only read
/// in the code.
/// </summary>
[TestFixture]
public class Mega328MemoriesClocksSleepResetTests
{
    // ── 8 AVR Memories ───────────────────────────────────────────────────────

    [Test(Description = "8.2: \"the Flash is organized as 2/4/8/16K x 16\" and \"The ... Program Counter (PC) is 11/12/13/14 bits wide, " +
                        "thus addressing the 2/4/8/16K program memory locations\": 16K words, and the PC wraps at 14 bits both ways")]
    public void Flash_Is16KWords_AndThePcWrapsAtFourteenBits()
    {
        var uno = new ArduinoUnoSimulation();
        uno.Cpu.ProgramMemory[0] = 0xCFFE;   // RJMP .-2: PC + 1 - 2 from address 0
        uno.RunInstructions(1);
        var afterRjmp = uno.Cpu.Pc;
        uno.RunInstructions(1);              // the NOP at 0x3FFF
        Assert.Multiple(() =>
        {
            Assert.That(uno.Cpu.ProgramMemory.Length, Is.EqualTo(0x4000));
            Assert.That(afterRjmp, Is.EqualTo(0x3FFF), "backwards from 0");
            Assert.That(uno.Cpu.Pc, Is.Zero, "forwards from 0x3FFF");
        });
    }

    [Test(Description = "8.2: \"Constant tables can be allocated within the entire program memory address space (see the LPM - Load " +
                        "Program Memory instruction description)\": LPM reads both bytes of the last flash word")]
    public void Lpm_ReadsTheWholeProgramMemory()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            ldi r30, 0xFE
            ldi r31, 0x7F
            lpm r16, Z+
            lpm r17, Z
            break");
        uno.Cpu.ProgramMemory[0x3FFF] = 0xABCD;
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[16], Is.EqualTo(0xCD), "low byte at 0x7FFE");
            Assert.That(uno.Data[17], Is.EqualTo(0xAB), "high byte at 0x7FFF");
        });
    }

    [Test(Description = "8.3, Figure 8-3: 32 registers 0x0000-0x001F, 64 I/O 0x0020-0x005F, 160 extended I/O 0x0060-0x00FF, SRAM " +
                        "0x0100-0x08FF. \"The direct addressing reaches the entire data space\", \"The Indirect with Displacement mode " +
                        "reaches 63 address locations from the base address given by the Y- or Z-register\", \"For the Extended I/O " +
                        "space from 0x60 - 0xFF in SRAM, only the ST/STS/STD and LD/LDS/LDD instructions can be used\" (8.5: \"All I/O " +
                        "locations may be accessed by the LD/LDS/LDD and ST/STS/STD instructions\", \"When using the I/O specific " +
                        "commands IN and OUT, the I/O addresses 0x00 - 0x3F must be used. When addressing I/O Registers as data space " +
                        "using LD and ST instructions, 0x20 must be added to these addresses\")")]
    public void DataSpace_FollowsTheMemoryMap()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            ldi r16, 0x5A
            sts 0x0100, r16     ; first SRAM byte
            sts 0x08FF, r16     ; RAMEND
            lds r17, 0x08FF
            lds r18, 0x0010     ; r16 by its data address
            ldi r26, 0x25       ; X = PORTB as data
            ldi r27, 0x00
            ldi r19, 0x0F
            st X, r19
            ldi r28, 0x00       ; Y = 0x0100
            ldi r29, 0x01
            std Y+63, r16
            ldd r20, Y+63
            sts 0x00B3, r16     ; OCR2A, extended I/O
            lds r21, 0x00B3
            out 0x1E, r16       ; GPIOR0, I/O 0x1E = data 0x3E
            sec
            in r22, 0x3F        ; SREG, I/O 0x3F = data 0x5F
            break");
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[0x100], Is.EqualTo(0x5A));
            Assert.That(uno.Data[0x8FF], Is.EqualTo(0x5A));
            Assert.That(uno.Data[17], Is.EqualTo(0x5A), "LDS 0x08FF");
            Assert.That(uno.Data[18], Is.EqualTo(0x5A), "LDS of a register");
            Assert.That(uno.Data[0x25], Is.EqualTo(0x0F), "ST X to PORTB");
            Assert.That(uno.Data[0x13F], Is.EqualTo(0x5A), "STD Y+63");
            Assert.That(uno.Data[20], Is.EqualTo(0x5A), "LDD Y+63");
            Assert.That(uno.Data[0xB3], Is.EqualTo(0x5A), "STS to extended I/O");
            Assert.That(uno.Data[21], Is.EqualTo(0x5A), "LDS from extended I/O");
            Assert.That(uno.Data[0x3E], Is.EqualTo(0x5A), "OUT 0x1E");
            Assert.That(uno.Data[22] & 1, Is.EqualTo(1), "IN 0x3F reads SREG");
        });
    }

    [Test(Description = "8.3 beyond Figure 8-3: a data address past 0x08FF has no memory; the emulator stops the run with an exception " +
                        "(docs/compat/index.md, Known limitations)")]
    public void DataAddressPastRamend_Throws()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            ldi r16, 1
            sts 0x0900, r16
            break");
        Assert.That(() => uno.RunToBreak(), Throws.Exception.Not.TypeOf<TimeoutException>());
    }

    [Test(Description = "8.5/8.5.1: \"I/O Registers within the address range 0x00 - 0x1F are directly bit-accessible using the SBI and CBI " +
                        "instructions. In these registers, the value of single bits can be checked by using the SBIS and SBIC instructions\"; " +
                        "three General Purpose I/O Registers \"can be used for storing any information\"; 8.6.4-8.6.6 GPIOR2 0x2B, GPIOR1 " +
                        "0x2A, GPIOR0 0x1E, all bits R/W, initial value 0")]
    public void GeneralPurposeIoRegisters()
    {
        var uno = new ArduinoUnoSimulation();
        var initial = (uno.Data[0x3E], uno.Data[0x4A], uno.Data[0x4B]);
        uno.WithAsm(@"
            sbi 0x1E, 7
            in r21, 0x1E
            sbis 0x1E, 7
            ldi r16, 1          ; skipped
            cbi 0x1E, 7
            sbic 0x1E, 7
            ldi r17, 1          ; skipped
            ldi r18, 0xA5
            out 0x2A, r18
            out 0x2B, r18
            in r19, 0x2A
            in r20, 0x2B
            break");
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(initial, Is.EqualTo(((byte)0, (byte)0, (byte)0)), "initial values");
            Assert.That(uno.Data[21], Is.EqualTo(0x80), "SBI on GPIOR0");
            Assert.That(uno.Data[16], Is.Zero, "SBIS skipped");
            Assert.That(uno.Data[17], Is.Zero, "SBIC skipped");
            Assert.That(uno.Data[0x3E], Is.Zero, "CBI on GPIOR0");
            Assert.That(uno.Data[19], Is.EqualTo(0xA5), "GPIOR1");
            Assert.That(uno.Data[20], Is.EqualTo(0xA5), "GPIOR2");
        });
    }

    [Test(Description = "8.4: 1 Kbyte of EEPROM, \"a separate data space, in which single bytes can be read and written\"; 8.4.1 \"The EEPROM " +
                        "Access Registers are accessible in the I/O space\"; 8.6.1 \"The EEPROM data bytes are addressed linearly between " +
                        "0 and ... 1023\". The datasheet's EEPROM_write and EEPROM_read, word for word, at address 1023")]
    public void DatasheetEepromRoutines_ReachAddress1023()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            ldi r18, 3
            ldi r17, 0xFF
            ldi r16, 0x5A
            call EEPROM_write
            ldi r16, 0
            call EEPROM_read
            break
        EEPROM_write:
            sbic 0x1F, 1
            rjmp EEPROM_write
            out 0x22, r18
            out 0x21, r17
            out 0x20, r16
            sbi 0x1F, 2
            sbi 0x1F, 1
            ret
        EEPROM_read:
            sbic 0x1F, 1
            rjmp EEPROM_read
            out 0x22, r18
            out 0x21, r17
            sbi 0x1F, 0
            in r16, 0x20
            ret");
        uno.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(uno.Eeprom.Backend.ReadMemory(1023), Is.EqualTo(0x5A));
            Assert.That(uno.Eeprom.Backend.ReadMemory(0x3FF & 0xFF), Is.EqualTo(0xFF), "not at 255");
            Assert.That(uno.Data[16], Is.EqualTo(0x5A), "read back");
        });
    }

    [Test(Description = "8.4.1/8.6.3: \"When the EEPROM is written, the CPU is halted for two clock cycles before the next instruction is " +
                        "executed\": SBI EECR,EEPE takes its two cycles and two more")]
    public void EepeHaltsTheCpuForTwoCycles()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            sbi 0x1F, 2
            sbi 0x1F, 1
            sbi 0x1E, 0
            break");
        var c0 = uno.Cpu.Cycles;
        uno.RunInstructions(1);
        var c1 = uno.Cpu.Cycles;
        uno.RunInstructions(1);
        var c2 = uno.Cpu.Cycles;
        uno.RunInstructions(1);
        var c3 = uno.Cpu.Cycles;
        Assert.Multiple(() =>
        {
            Assert.That(c1 - c0, Is.EqualTo(2), "SBI EEMPE");
            Assert.That(c2 - c1, Is.EqualTo(4), "SBI EEPE and the halt");
            Assert.That(c3 - c2, Is.EqualTo(2), "SBI on GPIOR0");
            Assert.That(uno.Data[0x3F] & 0x02, Is.EqualTo(0x02), "the write runs");
        });
    }

    [Test(Description = "8.6.3 EEMPE: \"When EEMPE has been written to one by software, hardware clears the bit to zero after four clock " +
                        "cycles\" and \"setting EEPE within four clock cycles will write data\": EEMPE reads one through the fourth cycle " +
                        "after the write and zero in the fifth (docs/compat/index.md, \"Within four clock cycles\"); EEPE written in the " +
                        "fourth cycle starts the write")]
    public void Eempe_ReadsOneThroughTheFourthCycle_AndEepeThereStartsTheWrite()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            ldi r16, 0x04
            out 0x1F, r16       ; EEMPE
            nop
            nop
            nop
            in r20, 0x1F        ; fourth cycle after the write
            in r21, 0x1F        ; fifth
            ldi r17, 0x02
            out 0x1F, r16       ; EEMPE
            nop
            nop
            nop
            out 0x1F, r17       ; EEPE in the fourth cycle
            in r22, 0x1F
            break");
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[20] & 0x04, Is.EqualTo(0x04), "fourth cycle");
            Assert.That(uno.Data[21] & 0x04, Is.Zero, "fifth cycle");
            Assert.That(uno.Data[22] & 0x02, Is.EqualTo(0x02), "EEPE: the write runs");
        });
    }

    // ── 9 System Clock and Clock Options ─────────────────────────────────────

    // INT0 low level enabled, the sleep mode given, sleep for ever
    private static string SleepFirmware(int smcr) => $@"
        rjmp main
.org 0x04
        reti
.org 0x100
main:   ldi r16, 1
        out 0x1d, r16
        ldi r16, {smcr}
        out 0x33, r16
        sei
loop:   sleep
        rjmp loop
";

    // Cycles from the INT0 level that wakes the chip to the dispatch of its vector
    private static long WakeLatency(byte lowFuse, int smcr = 0x05)
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = lowFuse;
        uno.WithAsm(SleepFirmware(smcr));
        ulong dispatched = 0;
        uno.Cpu.OnInterruptDispatch += (_, _) => { if (dispatched == 0) dispatched = uno.Cpu.Cycles; };
        uno.PortD.SetPinValue(2, true);
        uno.RunMilliseconds(1);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep before the level");
        var low = uno.Cpu.Cycles;
        uno.PortD.SetPinValue(2, false);
        uno.RunMilliseconds(20);
        Assert.That(dispatched, Is.Not.Zero, "woken");
        return (long)(dispatched - low);
    }

    // CKSEL3:0 and SUT1:0 in the low fuse (CKDIV8 and CKOUT unprogrammed), and the start-up time from power-down in CK
    [TestCase(0xCE, 258, TestName = "T9-4 low power crystal, CKSEL0 0, SUT 00: ceramic resonator 258 CK")]
    [TestCase(0xDE, 258, TestName = "T9-4 low power crystal, CKSEL0 0, SUT 01: 258 CK")]
    [TestCase(0xEE, 1024, TestName = "T9-4 low power crystal, CKSEL0 0, SUT 10: 1K CK")]
    [TestCase(0xFE, 1024, TestName = "T9-4 low power crystal, CKSEL0 0, SUT 11: 1K CK")]
    [TestCase(0xCF, 1024, TestName = "T9-4 low power crystal, CKSEL0 1, SUT 00: 1K CK")]
    [TestCase(0xDF, 16384, TestName = "T9-4 low power crystal, CKSEL0 1, SUT 01: crystal 16K CK")]
    [TestCase(0xC8, 258, TestName = "T9-3/T9-4 CKSEL3:1 100 (0.4-0.9 MHz): 258 CK")]
    [TestCase(0xDA, 258, TestName = "T9-3/T9-4 CKSEL3:1 101: 258 CK")]
    [TestCase(0xC6, 258, TestName = "T9-6 full swing crystal, CKSEL0 0, SUT 00: 258 CK")]
    [TestCase(0xF7, 16384, TestName = "T9-6 full swing crystal, CKSEL0 1, SUT 11: 16K CK")]
    [TestCase(0xE4, 1024, TestName = "T9-10 low frequency crystal 0100: 1K CK")]
    [TestCase(0xE5, 32768, TestName = "T9-10 low frequency crystal 0101: 32K CK")]
    [TestCase(0xD3, 6, TestName = "T9-14 128 kHz oscillator: 6 CK")]
    [TestCase(0xD0, 6, TestName = "T9-16 external clock: 6 CK")]
    [Description("Tables 9-4, 9-6, 9-10, 9-12, 9-14, 9-16, column \"Start-up Time from Power-down and Power-save\": a power-down wake-up " +
                 "takes the start-up time of the clock source the fuses select longer than with the calibrated RC oscillator (6 CK, " +
                 "Table 9-12); 10.5: \"The wake-up period is defined by the same CKSEL Fuses that define the Reset Time-out period\"")]
    public void PowerDownWakeUp_TakesTheStartUpTimeOfTheClockSource(int lowFuse, int ck)
    {
        var rc = WakeLatency(0xE2);
        Assert.That(WakeLatency((byte)lowFuse), Is.EqualTo(rc - 6 + ck));
    }

    [Test(Description = "10.7: \"From Standby mode, the device wakes up in six clock cycles\"; 10.8: \"From Extended Standby mode, the device " +
                        "wakes up in six clock cycles\": with the Uno's crystal (16K CK from power-down) both wake as fast as power-down " +
                        "on a 6 CK clock source")]
    public void StandbyAndExtendedStandby_WakeInSixCycles()
    {
        var sixCk = WakeLatency(0xE2);
        Assert.Multiple(() =>
        {
            Assert.That(WakeLatency(0xFF, 0x0D), Is.EqualTo(sixCk), "standby");
            Assert.That(WakeLatency(0xFF, 0x0F), Is.EqualTo(sixCk), "extended standby");
        });
    }

    // 16 MHz: 512 watchdog oscillator cycles are 64,000 CPU cycles, 8K are 1,024,000
    [TestCase(0xC8, 258 + 14 + 64_000, TestName = "T9-4 CKSEL 1000, SUT 00: 258 CK, 14CK + 4.1 ms")]
    [TestCase(0xD8, 258 + 14 + 1_024_000, TestName = "T9-4 CKSEL 1000, SUT 01: 258 CK, 14CK + 65 ms")]
    [TestCase(0xE8, 1024 + 14, TestName = "T9-4 CKSEL 1000, SUT 10: 1K CK, 14CK")]
    [TestCase(0xD9, 16384 + 14, TestName = "T9-4 CKSEL 1001, SUT 01: 16K CK, 14CK")]
    [TestCase(0xD4, 1024 + 4 + 64_000, TestName = "T9-9/T9-10 low frequency crystal 0100, SUT 01: 4 CK + 4.1 ms")]
    [TestCase(0xD5, 32768 + 4 + 64_000, TestName = "T9-9/T9-10 low frequency crystal 0101, SUT 01: 4 CK + 4.1 ms")]
    [Description("9.2.2: \"The start-up sequence for the clock includes both the time-out delay and the start-up time when the device starts " +
                 "up from reset\": the rows of Tables 9-4 and 9-9 that ResetTimeOutTests.DelayFromTheFuses does not take")]
    public void ResetHold_TheRowsOfTheTables(int lowFuse, int cycles)
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = (byte)lowFuse;
        var before = uno.Cpu.Cycles;
        uno.Cpu.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(uno.Cpu.ResetDelayCycles, Is.EqualTo(cycles));
            Assert.That(uno.Cpu.Cycles - before, Is.EqualTo((ulong)cycles), "the hold");
        });
    }

    [Test(Description = "9.6: \"During reset, hardware loads the pre-programmed calibration value into the OSCCAL Register\"; 9.12.1 OSCCAL " +
                        "initial value \"Device Specific Calibration Value\": at power-on and after a reset that follows a firmware write")]
    public void Osccal_HoldsTheCalibrationByte_AtPowerOnAndAfterAReset()
    {
        var uno = new ArduinoUnoSimulation();
        var calibration = uno.SelfProgramming.SignatureRow[1];
        var atPowerOn = uno.Data[0x66];
        uno.WithAsm(@"
            ldi r16, 0x00
            sts 0x66, r16
            lds r17, 0x66
            break");
        uno.RunToBreak();
        var written = uno.Data[17];
        uno.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(atPowerOn, Is.EqualTo(calibration), "power-on");
            Assert.That(written, Is.Zero, "firmware writes it");
            Assert.That(uno.Data[0x66], Is.EqualTo(calibration), "reset");
        });
    }

    [Test(Description = "9.12.2 CLKPR: bits 6:4 read zero (R, initial 0); \"Note that any value can be written to the CLKPS bits " +
                        "regardless of the CKDIV8 Fuse setting\": with CKDIV8 programmed CLKPR resets to 0011 and firmware sets 0000")]
    public void Clkpr_ReservedBitsReadZero_AndCkdiv8LeavesClkpsFree()
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = 0x7F;   // CKDIV8 programmed
        uno.Reset();
        var atReset = uno.Data[0x61];
        uno.WithAsm(@"
            ldi r16, 0x80
            ldi r17, 0x7F
            sts 0x61, r16
            sts 0x61, r17
            lds r18, 0x61
            ldi r17, 0x00
            sts 0x61, r16
            sts 0x61, r17
            lds r19, 0x61
            break");
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(atReset, Is.EqualTo(0x03), "CKDIV8: 0011 at reset");
            Assert.That(uno.Data[18], Is.EqualTo(0x0F), "bits 6:4 read zero");
            Assert.That(uno.Data[19], Is.Zero, "CLKPS 0000 written");
            Assert.That(uno.Clock!.Prescaler, Is.EqualTo(1));
        });
    }

    // ── 10 Power Management and Sleep Modes ─────────────────────────────────

    [TestCase(0x01, SleepMode.Idle)]
    [TestCase(0x03, SleepMode.AdcNoiseReduction)]
    [TestCase(0x05, SleepMode.PowerDown)]
    [TestCase(0x07, SleepMode.PowerSave)]
    [TestCase(0x0D, SleepMode.Standby)]
    [TestCase(0x0F, SleepMode.ExtendedStandby)]
    [Description("Table 10-1, column WDT: the watchdog wakes the chip from every sleep mode; 10.10.5 \"If the Watchdog Timer is enabled, it " +
                 "will be enabled in all sleep modes\"; 11.8.2 \"In Interrupt mode, the WDT gives an interrupt when the timer expires. " +
                 "This interrupt can be used to wake the device from sleep-modes\"")]
    public void WatchdogInterrupt_WakesFromEverySleepMode(int smcr, SleepMode mode)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($@"
            rjmp main
.org 0x18
            ldi r20, 1
            reti
.org 0x100
main:       ldi r16, 0x40       ; WDIE: interrupt mode, 16 ms
            sts 0x60, r16
            ldi r16, {smcr}
            out 0x33, r16
            sei
            sleep
            ldi r21, 1
            break");
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(uno.Cpu.SleepMode, Is.EqualTo(mode));
            Assert.That(uno.Data[20], Is.EqualTo(1), "WDT vector");
            Assert.That(uno.Data[21], Is.EqualTo(1), "resumed after SLEEP");
            Assert.That(uno.Cpu.Cycles, Is.GreaterThan(250_000UL), "after the 16 ms time-out");
        });
    }

    [Test(Description = "10.1: \"If a reset occurs during sleep mode, the MCU wakes up and executes from the Reset Vector\", here a " +
                        "watchdog system reset (11.2) in power-down, which sets WDRF")]
    public void WatchdogSystemReset_WakesFromPowerDown()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            in r16, 0x34
            sbrc r16, 3         ; WDRF: the watchdog reset us
            rjmp done
            ldi r16, 0x08       ; WDE: system reset mode, 16 ms
            sts 0x60, r16
            ldi r16, 0x05
            out 0x33, r16
            sleep
            ldi r22, 1          ; never
        done:
            break");
        uno.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[0x54] & 0x08, Is.EqualTo(0x08), "WDRF");
            Assert.That(uno.Data[22], Is.Zero);
        });
    }

    [TestCase(0x01, true, TestName = "AdcInterrupt_WakesFromIdle")]
    [TestCase(0x03, true, TestName = "AdcInterrupt_WakesFromAdcNoiseReduction")]
    [TestCase(0x05, false, TestName = "AdcInterrupt_DoesNotWakeFromPowerDown")]
    [Description("Table 10-1, column ADC: the ADC conversion complete interrupt wakes the chip from idle and ADC noise reduction only; 10.3 " +
                 "and 10.4: \"If the ADC is enabled, a conversion starts automatically when this mode is entered\" (no ADSC written)")]
    public void AdcInterruptWake(int smcr, bool wakes)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($@"
            rjmp main
.org 0x54
            ldi r20, 1
            reti
.org 0x100
main:       ldi r16, 0x8F       ; ADEN, ADIE, clk/128
            sts 0x7A, r16
            ldi r16, {smcr}
            out 0x33, r16
            sei
            sleep
            ldi r21, 1
            break");
        uno.RunMilliseconds(10);
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[20], Is.EqualTo(wakes ? 1 : 0), "ADC vector");
            Assert.That(uno.Data[21], Is.EqualTo(wakes ? 1 : 0), "resumed");
            Assert.That(uno.Cpu.IsSleeping, Is.EqualTo(!wakes));
        });
    }

    [Test(Description = "10.1: \"The contents of the Register File and SRAM are unaltered when the device wakes up from sleep\": a " +
                        "power-down left by INT0 and its RETI")]
    public void Sleep_LeavesRegistersAndSramAsTheyWere()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(SleepFirmware(0x05) + @"
.org 0x200
        break");
        uno.PortD.SetPinValue(2, true);
        uno.RunMilliseconds(1);
        Assert.That(uno.Cpu.IsSleeping, Is.True);
        var rnd = new Random(328);
        for (var a = 0; a < 32; a++) uno.Data[a] = (byte)rnd.Next(256);
        for (var a = 0x100; a < 0x8F0; a++) uno.Data[a] = (byte)rnd.Next(256);
        var registers = uno.Data[..32].ToArray();
        var sram = uno.Data[0x100..0x8F0].ToArray();
        uno.PortD.SetPinValue(2, false);
        uno.RunMilliseconds(2);
        uno.PortD.SetPinValue(2, true);
        uno.RunMilliseconds(1);
        Assert.Multiple(() =>
        {
            Assert.That(uno.Cpu.IsSleeping, Is.True, "back asleep after the ISR");
            Assert.That(uno.Data[..32].ToArray(), Is.EqualTo(registers), "register file");
            Assert.That(uno.Data[0x100..0x8F0].ToArray(), Is.EqualTo(sram), "SRAM below the stack");
        });
    }

    // PRR bit, and a register of the peripheral behind it
    private static readonly (int Bit, ushort Register, string Name)[] PrrMap =
    [
        (7, 0xB8, "TWBR"), (6, 0xB3, "OCR2A"), (5, 0x47, "OCR0A"), (3, 0x88, "OCR1AL"),
        (2, 0x4C, "SPCR"), (1, 0xC4, "UBRR0L"), (0, 0x7C, "ADMUX"),
    ];

    [TestCase(7)]
    [TestCase(6)]
    [TestCase(5)]
    [TestCase(3)]
    [TestCase(2)]
    [TestCase(1)]
    [TestCase(0)]
    [Description("10.11.3 PRR: bit 7 PRTWI, 6 PRTIM2, 5 PRTIM0, 4 reserved, 3 PRTIM1, 2 PRSPI, 1 PRUSART0, 0 PRADC; 10.9 \"the I/O registers " +
                 "can not be read or written\": each bit freezes the registers of its own peripheral and of no other")]
    public void PrrBit_FreezesItsOwnPeripheral(int bit)
    {
        var uno = new ArduinoUnoSimulation();
        var writes = string.Join("\n", PrrMap.Select(p => $"sts 0x{p.Register:X2}, r17"));
        uno.WithAsm($@"
            ldi r16, {1 << bit}
            sts 0x64, r16
            ldi r17, 0x03
            {writes}
            break");
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            foreach (var (b, register, name) in PrrMap)
                Assert.That(uno.Data[register], Is.EqualTo(b == bit ? 0x00 : 0x03), name);
        });
    }

    // ── 11 System Control and Reset ──────────────────────────────────────────

    [Test(Description = "11.1: \"If the program never enables an interrupt source, the Interrupt Vectors are not used, and regular program " +
                        "code can be placed at these locations\": straight-line code through the vector table")]
    public void UnusedVectors_HoldRegularCode()
    {
        var uno = new ArduinoUnoSimulation();
        var body = string.Join("\n", Enumerable.Range(0, 60).Select(_ => "inc r20"));
        uno.WithAsm(body + "\nbreak");
        uno.RunToBreak();
        Assert.That(uno.Data[20], Is.EqualTo(60));
    }

    [Test(Description = "11.9.1 MCUSR: PORF \"is set if a Power-on Reset occurs. The bit is reset only by writing a logic zero to the flag\"; " +
                        "a one written sets no flag; WDRF, BORF and EXTRF \"reset by a Power-on Reset\"")]
    public void Mcusr_PowerOnAndWrites()
    {
        var uno = new ArduinoUnoSimulation();
        var atPowerOn = uno.Data[0x54];
        uno.WithAsm(@"
            ldi r16, 0xFF
            out 0x34, r16
            in r17, 0x34
            ldi r16, 0x00
            out 0x34, r16
            in r18, 0x34
            break");
        uno.RunToBreak();
        uno.Watchdog.BrownOutReset();
        uno.Reset();
        var afterResets = uno.Data[0x54];
        uno.Watchdog.PowerOnReset();
        Assert.Multiple(() =>
        {
            Assert.That(atPowerOn, Is.EqualTo(0x01), "PORF");
            Assert.That(uno.Data[17], Is.EqualTo(0x01), "ones written set nothing");
            Assert.That(uno.Data[18], Is.Zero, "zero written clears");
            Assert.That(afterResets, Is.EqualTo(0x06), "BORF and EXTRF; PORF stays clear");
            Assert.That(uno.Data[0x54], Is.EqualTo(0x01), "a power-on reset clears them, sets PORF");
        });
    }

    [Test(Description = "11.5: \"When VCC increases above the trigger level ... the delay counter starts the MCU after the Time-out period " +
                        "tTOUT has expired\": a brown-out reset holds the chip for the delay of the fuses")]
    public void BrownOutReset_HoldsForTheTimeOut()
    {
        var uno = new ArduinoUnoSimulation();
        var before = uno.Cpu.Cycles;
        uno.Watchdog.BrownOutReset();
        Assert.Multiple(() =>
        {
            Assert.That(uno.Cpu.ResetDelayCycles, Is.EqualTo(16384 + 14 + 1_024_000));
            Assert.That(uno.Cpu.Cycles - before, Is.EqualTo((ulong)uno.Cpu.ResetDelayCycles));
        });
    }

    [Test(Description = "11.8.2: \"The Watchdog always on (WDTON) fuse, if programmed, will force the Watchdog Timer to System Reset mode. " +
                        "With the fuse programmed the System Reset mode bit (WDE) and Interrupt mode bit (WDIE) are locked to 1 and 0 " +
                        "respectively\"; Table 11-1, WDTON 0: System Reset Mode whatever WDE and WDIE")]
    public void Wdton_LocksWdeAndWdie_AndResets()
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.HighFuse = 0xCF;   // WDTON programmed: the watchdog runs from the power-on
        uno.WithAsm(@"
            in r16, 0x34
            sbrc r16, 3
            rjmp done
            lds r20, 0x60
            ldi r17, 0x40       ; WDIE alone
            sts 0x60, r17
            lds r21, 0x60
            ldi r17, 0x18       ; WDCE | WDE
            ldi r18, 0x40       ; WDE cleared, WDIE set, inside the window
            sts 0x60, r17
            sts 0x60, r18
            lds r22, 0x60
            break
        loop:
            rjmp loop
        done:
            break");
        uno.RunToBreak();
        var (r20, r21, r22) = (uno.Data[20], uno.Data[21], uno.Data[22]);
        uno.Cpu.Pc++;
        uno.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(r20 & 0x48, Is.EqualTo(0x08), "WDE 1, WDIE 0 after the reset");
            Assert.That(r21 & 0x48, Is.EqualTo(0x08), "WDIE stays 0");
            Assert.That(r22 & 0x48, Is.EqualTo(0x08), "the timed sequence clears neither");
            Assert.That(uno.Data[0x54] & 0x08, Is.EqualTo(0x08), "the time-out resets");
        });
    }

    [Test(Description = "11.8.2: \"it is required that the system uses the WDR ... instruction to restart the counter before the time-out " +
                        "value is reached. If the system doesn't restart the counter, an interrupt or system reset will be issued\": in " +
                        "system reset mode, WDTCSR = WDE written every 8 ms without WDR resets the chip within 40 ms")]
    public void SystemResetMode_WritesWithoutWdrDoNotRestartTheCounter()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            in r16, 0x34
            sbrc r16, 3
            rjmp done
            cli
            wdr
            ldi r16, 0x08
            sts 0x60, r16       ; WDE: system reset mode, 16 ms
            ldi r18, 5
        outer:
            ldi r24, lo8(32000)
            ldi r25, hi8(32000)
        inner:
            sbiw r24, 1
            brne inner
            sts 0x60, r16       ; WDE again, no WDR
            dec r18
            brne outer
            ldi r30, 1          ; 40 ms without a reset
        done:
            break");
        uno.RunToBreak(2_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[0x54] & 0x08, Is.EqualTo(0x08), "WDRF");
            Assert.That(uno.Data[30], Is.Zero);
        });
    }

    [Test(Description = "11.8.2 (the count is restarted only by WDR): interrupt mode at 16 ms started at cycle 0; 10 ms later the timed " +
                        "sequence selects 32 ms. The count keeps its start, so the time-out comes 32 ms after it, not 10 + 32 ms")]
    public void PrescalerChange_KeepsTheStartOfTheCount()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            cli
            ldi r16, 0x40
            sts 0x60, r16       ; WDIE: interrupt mode, 16 ms, the count starts
            ldi r24, lo8(40000)
            ldi r25, hi8(40000)
        wait:
            sbiw r24, 1         ; 160,000 cycles: 10 ms
            brne wait
            ldi r16, 0x18
            ldi r17, 0x41
            sts 0x60, r16       ; WDCE | WDE
            sts 0x60, r17       ; WDIE, WDP0: 32 ms
        poll:
            lds r18, 0x60
            sbrs r18, 7
            rjmp poll
            break");
        uno.RunToBreak(1_000_000);
        Assert.That(uno.Cpu.Cycles, Is.InRange(512_000UL, 512_020UL));
    }

    [Test(Description = "11.8.2 step 1: \"In the same operation, write a logic one to the Watchdog change enable bit (WDCE) and WDE. A " +
                        "logic one must be written to WDE regardless of the previous value of the WDE bit\": with WDE already set, WDCE " +
                        "written alone opens no window, and the prescaler written next is not taken")]
    public void WdceWithoutWde_OpensNoWindow()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            ldi r16, 0x08
            sts 0x60, r16       ; WDE
            ldi r16, 0x10       ; WDCE alone
            ldi r17, 0x0F       ; WDE, WDP2:0
            sts 0x60, r16
            sts 0x60, r17
            lds r20, 0x60
            ldi r16, 0x18       ; WDCE | WDE
            sts 0x60, r16
            sts 0x60, r17
            lds r21, 0x60
            break");
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[20] & 0x27, Is.Zero, "WDCE alone: WDP unchanged");
            Assert.That(uno.Data[21] & 0x27, Is.EqualTo(0x07), "WDCE with WDE: WDP taken");
        });
    }
}
