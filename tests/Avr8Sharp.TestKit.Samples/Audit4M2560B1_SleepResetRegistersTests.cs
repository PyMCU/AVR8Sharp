using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fourth datasheet audit, ATmega2560 (2549Q) chapters 10 to 12: the readings the third pass left as choices where the
/// datasheet decides them after all (SE in bit 0, MCUSR at 0x34, WDCE alone opening no window, the CLKPR switch with no
/// intermediate frequency), on the Mega preset.
/// </summary>
[TestFixture]
public class Audit4M2560B1_SleepResetRegistersTests
{
    private const int WDTCSR = 0x60, MCUSR = 0x54;

    [TestCase(0x01, true, TestName = "SMCR 0x01: SE alone, SLEEP enters idle")]
    [TestCase(0x02, false, TestName = "SMCR 0x02: SM0 alone, SLEEP does nothing")]
    [TestCase(0x0E, false, TestName = "SMCR 0x0E: SM2:0 without SE, SLEEP does nothing")]
    [Description("11.10.1 SMCR: the register diagram has SE in bit 0 and \"Bits 3, 2, 1 - SM2:0\", the Register Summary the same, " +
                 "against the heading \"Bit 1 - SE\"; \"The SE bit must be written to logic one to make the MCU enter the sleep mode " +
                 "when the SLEEP instruction is executed\"")]
    public void SeIsBitZero(int smcr, bool sleeps)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, " + smcr + @"
            out 0x33, r16
            sleep
            ldi r20, 0x5A
            break");
        mega.RunCycles(2_000);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Cpu.IsSleeping, Is.EqualTo(sleeps));
            Assert.That(mega.Data[20], Is.EqualTo(sleeps ? 0x00 : 0x5A));
        });
    }

    [Test(Description = "12.5.1 prints MCUSR at \"0x35 (0x55)\"; 28.6.2 and the Register Summary give MCUSR at 0x34 (0x54), and " +
                        "13.4.1, 14.3.1, 28.6.1 and the Register Summary give MCUCR at 0x35 (0x55). By IN/OUT: 0x34 reads PORF after " +
                        "power-on and takes a zero; 0x35 is MCUCR (PUD written and read back) and leaves MCUSR alone")]
    public void McusrIsAt0x34AndMcucrAt0x35()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            in r20, 0x34       ; MCUSR: PORF
            ldi r16, 0x10
            out 0x35, r16      ; MCUCR: PUD
            in r21, 0x35
            in r22, 0x34       ; MCUSR untouched
            clr r16
            out 0x34, r16      ; PORF cleared by a zero
            in r23, 0x34
            break");
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x01), "MCUSR at 0x34 reads PORF");
            Assert.That(mega.Data[21], Is.EqualTo(0x10), "0x35 is MCUCR: PUD");
            Assert.That(mega.Data[22], Is.EqualTo(0x01), "a write of 0x35 leaves MCUSR");
            Assert.That(mega.Data[23], Is.Zero, "PORF cleared through 0x34");
        });
    }

    [Test(Description = "12.4.2: \"1. In the same operation, write a logic one to the Watchdog change enable bit (WDCE) and WDE. A logic one " +
                        "must be written to WDE regardless of the previous value of the WDE bit\": with WDE set, a write of WDCE alone " +
                        "(WDE written 0) opens no window, so neither the WDE clear nor the WDP change of the next write, in the second " +
                        "cycle after it, is taken")]
    public void WdceWithoutWdeOpensNoWindow()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0x08
            sts 0x60, r16      ; WDE: System Reset mode, 16 ms
            wdr
            ldi r16, 0x10
            ldi r17, 0x07
            sts 0x60, r16      ; WDCE alone
            sts 0x60, r17      ; WDE cleared, WDP = 0111
            lds r20, 0x60
            break");
        mega.RunToBreak();
        Assert.That(mega.Data[20], Is.EqualTo(0x08));
    }

    [Test(Description = "12.4.2 code example WDT_off, run as printed (with STS, since WDTCSR is beyond OUT's reach) on a watchdog in System " +
                        "Reset mode: after it WDTCSR reads 0 and no reset comes")]
    public void WdtOffCodeExampleTurnsTheWatchdogOff()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0x08
            sts 0x60, r16      ; WDE: System Reset mode, 16 ms
        WDT_off:
            cli
            wdr
            in r16, 0x34
            andi r16, 0xF7
            out 0x34, r16
            lds r16, 0x60
            ori r16, 0x18
            sts 0x60, r16
            ldi r16, 0x00
            sts 0x60, r16
            sei
            lds r20, 0x60
            ldi r21, 0x5A
        loop:
            rjmp loop");
        mega.RunMilliseconds(40);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.Zero);
            Assert.That(mega.Data[21], Is.EqualTo(0x5A));
            Assert.That(mega.Data[MCUSR] & 0x08, Is.Zero, "no watchdog reset");
        });
    }

    [Test(Description = "12.5.2 WDIE: \"If WDE is cleared in combination with this setting, the Watchdog Timer is in Interrupt Mode, and the " +
                        "corresponding interrupt is executed if time-out in the Watchdog Timer occurs\"; WDIF: \"WDIF is cleared by " +
                        "hardware when executing the corresponding interrupt handling vector\"; Table 12-1 (WDTON 1, WDE 0, WDIE 1): " +
                        "Interrupt, no reset. In the vector WDTCSR reads WDIE (WDIF cleared), and WDIE stays set after it")]
    public void InterruptModeTakesTheVectorAndKeepsWdie()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            .org 0
            jmp main
            .org 0x30
            lds r20, 0x60      ; WDT vector
            inc r22
            reti
        main:
            clr r22
            ldi r16, 0x40
            sts 0x60, r16      ; WDIE: Interrupt mode, 16 ms
            sei
        wait:
            tst r22
            breq wait
            lds r21, 0x60
            in r23, 0x34
            break");
        mega.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x40), "in the vector: WDIF cleared, WDIE set");
            Assert.That(mega.Data[21], Is.EqualTo(0x40), "Interrupt mode keeps WDIE");
            Assert.That(mega.Data[23] & 0x08, Is.Zero, "no reset");
        });
    }

    [Test(Description = "12.5.2 WDIE: \"If WDE is set, the Watchdog Timer is in Interrupt and System Reset Mode. The first time-out in the " +
                        "Watchdog Timer will set WDIF. Executing the corresponding interrupt vector will clear WDIE and WDIF automatically " +
                        "by hardware (the Watchdog goes to System Reset Mode)\"; the second time-out then resets: WDRF set (12.5.1), and " +
                        "WDE set after the reset since \"WDE is always set when WDRF is set\" (12.5.2 WDE)")]
    public void InterruptAndResetModeVectorThenReset()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            .org 0
            jmp main
            .org 0x30
            lds r20, 0x60      ; WDT vector
            inc r22
            reti
        main:
            in r16, 0x34
            sbrc r16, 3        ; WDRF: the second run
            rjmp second
            clr r22
            ldi r16, 0x48
            sts 0x60, r16      ; WDE | WDIE, 16 ms
            sei
        wait:
            tst r22
            breq wait
            lds r21, 0x60
        spin:
            rjmp spin
        second:
            lds r24, 0x60
            break");
        mega.RunToBreak(2_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x08), "in the vector: WDIE and WDIF cleared, WDE kept");
            Assert.That(mega.Data[21], Is.EqualTo(0x08), "after the vector: System Reset mode");
            Assert.That(mega.Data[MCUSR] & 0x08, Is.EqualTo(0x08), "WDRF after the second time-out");
            Assert.That(mega.Data[24] & 0x08, Is.EqualTo(0x08), "WDE set while WDRF is set");
        });
    }

    [Test(Description = "12.5.2 WDE: \"WDE is overridden by WDRF in MCUSR. This means that WDE is always set when WDRF is set. To clear WDE, " +
                        "WDRF must be cleared first\": after a watchdog reset the timed sequence does not clear WDE while WDRF is set, " +
                        "and does once WDRF is written 0")]
    public void WdrfKeepsWdeUntilCleared()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            in r16, 0x34
            sbrc r16, 3
            rjmp after
            ldi r16, 0x08
            sts 0x60, r16      ; WDE, 16 ms
        spin:
            rjmp spin
        after:
            wdr
            ldi r16, 0x18
            ldi r17, 0x00
            sts 0x60, r16
            sts 0x60, r17      ; timed sequence with WDRF set
            lds r20, 0x60
            out 0x34, r17      ; WDRF cleared
            sts 0x60, r16
            sts 0x60, r17      ; timed sequence again
            lds r21, 0x60
            break");
        mega.RunToBreak(2_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20] & 0x08, Is.EqualTo(0x08), "WDE kept while WDRF is set");
            Assert.That(mega.Data[21] & 0x08, Is.Zero, "WDE cleared once WDRF is clear (WDCE still reads one inside its four cycles)");
        });
    }

    [Test(Description = "12.4.2: \"The sequence for clearing WDE and changing time-out configuration is as follows\" (the timed sequence); " +
                        "12.5.2 WDCE: \"To clear the WDE bit, and/or change the prescaler bits, WDCE must be set\": without it neither the " +
                        "WDE clear nor the WDP change is taken, while setting WDE needs no sequence")]
    public void ClearingWdeAndChangingWdpNeedTheSequence()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0x08
            sts 0x60, r16      ; WDE set without the sequence
            lds r20, 0x60
            ldi r16, 0x0F
            sts 0x60, r16      ; WDP = 0111 without WDCE
            lds r21, 0x60
            ldi r16, 0x00
            sts 0x60, r16      ; WDE clear without WDCE
            lds r22, 0x60
            break");
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x08));
            Assert.That(mega.Data[21], Is.EqualTo(0x08));
            Assert.That(mega.Data[22], Is.EqualTo(0x08));
        });
    }

    [Test(Description = "12.5.2 WDIF: \"Alternatively, WDIF is cleared by writing a logic one to the flag\", with interrupts disabled in " +
                        "Interrupt mode: the flag set by the time-out is polled, and a write of WDIF | WDIE clears it and keeps WDIE")]
    public void WdifIsClearedByWritingOne()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            cli
            ldi r16, 0x40
            sts 0x60, r16      ; WDIE: Interrupt mode, 16 ms
        wait:
            lds r20, 0x60
            sbrs r20, 7
            rjmp wait
            ldi r16, 0xC0
            sts 0x60, r16
            lds r21, 0x60
            break");
        mega.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0xC0));
            Assert.That(mega.Data[21], Is.EqualTo(0x40));
        });
    }

    [Test(Description = "12.2 / 12.5.1 BORF: \"This bit is set if a Brown-out Reset occurs. The bit is reset by a Power-on Reset, or by " +
                        "writing a logic zero to the flag\"; WDRF and EXTRF likewise reset by a Power-on Reset, which sets PORF")]
    public void BrownOutSetsBorfAndPowerOnResetClearsTheFlags()
    {
        var mega = new ArduinoMegaSimulation();
        mega.Data[MCUSR] = 0;
        mega.Watchdog.BrownOutReset();
        var afterBrownOut = mega.Data[MCUSR];
        mega.Reset();
        var withExternal = mega.Data[MCUSR];
        mega.Watchdog.PowerOnReset();
        Assert.Multiple(() =>
        {
            Assert.That(afterBrownOut, Is.EqualTo(0x04), "BORF");
            Assert.That(withExternal, Is.EqualTo(0x06), "EXTRF added, BORF kept");
            Assert.That(mega.Data[MCUSR], Is.EqualTo(0x01), "a power-on reset leaves PORF only");
        });
    }

    [Test(Description = "10.12: \"When switching between prescaler settings, the System Clock Prescaler ensures that no glitches occurs in " +
                        "the clock system. It also ensures that no intermediate frequency is higher than neither the clock frequency " +
                        "corresponding to the previous setting, nor the clock frequency corresponding to the new setting\": a switch from " +
                        "/1 to /256 and back gives each frequency once, with nothing in between")]
    public void ClkprSwitchHasNoIntermediateFrequency()
    {
        var mega = new ArduinoMegaSimulation();
        var seen = new List<uint>();
        mega.Clock!.FrequencyChanged += seen.Add;
        mega.WithAsm(@"
            ldi r16, 0x80
            ldi r17, 0x08
            sts 0x61, r16
            sts 0x61, r17      ; /256
            ldi r17, 0x00
            sts 0x61, r16
            sts 0x61, r17      ; /1
            nop                ; the cycle after the write keeps the old period
            break");
        mega.RunToBreak();
        Assert.That(seen, Is.EqualTo(new uint[] { 16_000_000 / 256, 16_000_000 }));
    }
    [Test(Description = "12.1: \"The I/O ports of the AVR are immediately reset to their initial state when a reset source goes active. This " +
                        "does not require any clock source to be running\": PB7 driven high, then a reset: before any instruction, DDRB " +
                        "and PORTB read 0 and the pin is a plain input")]
    public void PortsAreResetAtOnceInsideTheHold()
    {
        var mega = new ArduinoMegaSimulation();
        var cpu = mega.Cpu;
        cpu.WriteData(0x24, 0x80);          // DDRB
        cpu.WriteData(0x25, 0x80);          // PORTB
        var before = mega.PortB.GetPinState(7);
        cpu.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo(AVR8Sharp.Core.Peripherals.PinState.High));
            Assert.That(cpu.ReadData(0x24), Is.Zero);
            Assert.That(cpu.ReadData(0x25), Is.Zero);
            Assert.That(mega.PortB.GetPinState(7), Is.EqualTo(AVR8Sharp.Core.Peripherals.PinState.Input));
        });
    }

    [Test(Description = "11.1: \"If a reset occurs during sleep mode, the MCU wakes up and executes from the Reset Vector\", in extended " +
                        "standby, whose clamp (11.9.6) holds PB0 low: after the reset PINB0 reads the high pin and no PCIF0 is set")]
    public void ResetDuringExtendedStandbyLeavesNoClamp()
    {
        var mega = new ArduinoMegaSimulation();
        mega.PortB.SetPinValue(0, false);
        mega.WithAsm(@"
            in r16, 0x34
            sbrc r16, 1        ; EXTRF: after the reset
            rjmp after
            ldi r16, 0x01
            sts 0x6B, r16      ; PCMSK0: PCINT0, PCIE0 clear
            ldi r16, 0x0F
            out 0x33, r16      ; extended standby, SE
            sleep
        after:
            nop
            in r20, 0x03       ; PINB
            in r21, 0x1B       ; PCIFR
            break");
        mega.RunCycles(200);
        Assert.That(mega.Cpu.IsSleeping, Is.True);
        mega.PortB.SetPinValue(0, true);
        mega.RunCycles(200);
        mega.Reset();
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20] & 0x01, Is.EqualTo(0x01));
            Assert.That(mega.Data[21], Is.Zero);
        });
    }
    [Test(Description = "12.2.4: \"On the falling edge of this pulse, the delay timer starts counting the Time-out period tTOUT\"; 10.3.2: " +
                        "\"The start-up sequence for the clock includes both the time-out delay and the start-up time when the device starts " +
                        "up from reset\"; Table 10-4 (the Mega's CKSEL0 = 1, SUT = 11): 16K CK and 14CK + 65 ms (8K watchdog oscillator " +
                        "cycles, Table 10-2). A watchdog reset 2K oscillator cycles (256,000 CPU cycles) after WDE is set: the first " +
                        "instruction after it comes 16,384 + 14 + 1,024,000 cycles after the time-out")]
    public void WatchdogResetPassesTheTimeOutAndTheStartUp()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            in r16, 0x34
            sbrc r16, 3        ; WDRF: after the reset
            rjmp after
            ldi r16, 0x08
            sts 0x60, r16      ; WDE, 2K cycles; this write ends on cycle 4
        spin:
            rjmp spin
        after:
            break");
        mega.RunToBreak(3_000_000);
        // in (1), sbrc (1), ldi (1), sts (2): the count starts at the end of cycle 5; the second run's in and sbrc take 2 more
        const long expected = 5 + 256_000 + 16_384 + 14 + 1_024_000 + 3;
        Assert.That((long)mega.Cpu.Cycles, Is.InRange(expected - 16, expected + 16));
    }
    [TestCase(0, 0x03, true, TestName = "ADC noise reduction: an INT0 falling edge wakes")]
    [TestCase(4, 0x03, false, TestName = "ADC noise reduction: an INT4 falling edge does not wake")]
    [TestCase(4, 0x01, true, TestName = "Idle: an INT4 falling edge wakes")]
    [TestCase(4, 0x0F, false, TestName = "Extended standby: an INT4 falling edge does not wake")]
    [Description("Table 11-1, the ADCNRM, power-save and extended standby rows: INT7:0 and pin change with note 3, \"For INT7:4, only level " +
                 "interrupt\"; 11.3: \"an external level interrupt on INT7:4 ... can wakeup the MCU from ADC Noise Reduction mode\"; idle " +
                 "has every source")]
    public void Int4EdgeWakesOnlyFromIdle(int intn, int smcr, bool wakes)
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
            ldi r16, 0x02
            sts 0x69, r16      ; EICRA: INT0 falling
            sts 0x6A, r16      ; EICRB: INT4 falling
            ldi r16, " + (intn == 0 ? 0x01 : 0x10) + @"
            out 0x1D, r16
            ldi r16, " + smcr + @"
            out 0x33, r16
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
}
