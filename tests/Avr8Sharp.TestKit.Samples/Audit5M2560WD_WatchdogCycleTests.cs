using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth datasheet audit, second round, ATmega2560 12.4 and 12.5.2 on the Mega preset: the watchdog's time-outs by firmware,
/// to the cycle, counted from the landing of the write or WDR that starts them (a write in cycle C lands at the start of
/// C + 1; an STS or LDS makes its access in its second cycle; WDTCSR at 0x60 is beyond OUT and IN). At 16 MHz one cycle of
/// the 128 kHz oscillator is 125 CPU cycles. After a watchdog reset the Mega's fuses (CKSEL0 = 1, SUT1:0 = 11) give a pulse
/// of one CK, then 16K CK + 14 CK + 1,024,000 cycles before the first instruction (12.2.4, Table 10-4).
/// </summary>
[TestFixture]
public class Audit5M2560WD_WatchdogCycleTests
{
    private const ulong ResetToFirstInstruction = 1 + 16_384 + 14 + 1_024_000;
    private const ulong TwoK = 2048 * 125;

    // A reset-vector prologue: JMP (3 cycles) to main, the WDT vector at word 0x18
    private const string Vectors = ".org 0\njmp main\n.org 0x30\n";

    private static ArduinoMegaSimulation Mega(string asm)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(asm);
        return mega;
    }

    // Moves time so that the next instruction, an LDS, reads in cycle `read`
    private static void PlaceLdsRead(ArduinoMegaSimulation mega, ulong read)
    {
        mega.Cpu.Cycles = read - 1;
        mega.Cpu.Tick();
        mega.RunInstructions(1);
    }

    public static IEnumerable<TestCaseData> RowCases()
    {
        (int Wdp, int Cycles)[] rows =
        {
            (0x00, 2048), (0x01, 4096), (0x02, 8192), (0x03, 16384), (0x04, 32768),
            (0x05, 65536), (0x06, 131072), (0x07, 262144), (0x20, 524288), (0x21, 1048576),
        };
        foreach (var (wdp, cycles) in rows)
            foreach (var offset in new[] { -1, 0, 1 })
                yield return new TestCaseData(wdp, cycles, offset)
                    .SetName($"Table 12-2 WDP {((wdp >> 2) & 8) | (wdp & 7):D2}: LDS at the landing + {cycles} x 125 {(offset < 0 ? "- 1" : offset > 0 ? "+ 1" : "")}");
    }

    [TestCaseSource(nameof(RowCases))]
    [Description("Table 12-2 Watchdog Timer Prescale Select, every row, and 12.4.2: \"The WDT is a timer counting cycles of a separate " +
                 "on-chip 128kHz oscillator. The WDT gives an interrupt or a system reset when the counter reaches a given time-out " +
                 "value\": the timed sequence's first STS (WDCE | WDE) writes in cycle 3 and starts the stopped watchdog at its landing, " +
                 "4; the second, inside the window, selects the row and Interrupt mode without restarting the count. WDIF read by LDS is " +
                 "clear in the cycle before 4 + 125 x N, set in it and after it")]
    public void TimeOutOfEachRowFromTheLanding(int wdp, int oscillatorCycles, int offset)
    {
        var mega = Mega($"ldi r16, 0x18\nldi r17, {0x40 | wdp}\nsts 0x60, r16\nsts 0x60, r17\nlds r20, 0x60\nbreak");
        mega.RunInstructions(4);
        Assert.That(mega.Cpu.Cycles, Is.EqualTo(6ul), "precondition: the two STS took cycles 2 to 5");
        var due = 4 + (ulong)oscillatorCycles * 125;
        PlaceLdsRead(mega, due + (ulong)(long)offset);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20] & 0x80, Is.EqualTo(offset < 0 ? 0 : 0x80), "WDIF");
            Assert.That(mega.Data[20] & 0x6F, Is.EqualTo(0x40 | wdp), "Interrupt mode with the row selected");
        });
    }

    [TestCase(-1, 0x00, TestName = "WDR: LDS in the cycle before the time-out reads WDIF clear")]
    [TestCase(0, 0x80, TestName = "WDR: LDS in the cycle of the time-out reads WDIF set")]
    [TestCase(1, 0x80, TestName = "WDR: LDS in the cycle after the time-out reads WDIF set")]
    [Description("12.4.2: \"it is required that the system uses the WDR - Watchdog Timer Reset - instruction to restart the counter before " +
                 "the time-out value is reached\": Interrupt mode started by STS in cycle 2; WDR runs 100,000 cycles later in cycle W and " +
                 "restarts the count at its landing, so WDIF comes at W + 1 + 256,000, not at 3 + 256,000")]
    public void WdrRestartsTheCountAtItsLanding(int offset, int expected)
    {
        var mega = Mega("ldi r16, 0x40\nsts 0x60, r16\nwdr\nlds r20, 0x60\nlds r21, 0x60\nbreak");
        mega.RunInstructions(2);
        mega.Cpu.Cycles = 100_000;
        mega.Cpu.Tick();
        mega.RunInstructions(1);            // WDR in cycle 100,000
        PlaceLdsRead(mega, 3 + TwoK);
        PlaceLdsRead(mega, (ulong)((long)(100_001 + TwoK) + offset));
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20] & 0x80, Is.Zero, "the time-out of the first start has gone");
            Assert.That(mega.Data[21] & 0x80, Is.EqualTo(expected));
        });
    }

    [TestCase(-1, 0x40, TestName = "Interrupt mode: LDS in the cycle before the second time-out reads WDIE only")]
    [TestCase(0, 0xC0, TestName = "Interrupt mode: LDS in the cycle of the second time-out reads WDIF set")]
    [TestCase(1, 0xC0, TestName = "Interrupt mode: LDS in the cycle after the second time-out reads WDIF set")]
    [Description("12.4.2: \"In Interrupt mode, the WDT gives an interrupt when the timer expires\" and \"also as a general system timer\"; " +
                 "12.5.2 WDIF: \"This bit is set when a time-out occurs ... Alternatively, WDIF is cleared by writing a logic one to the " +
                 "flag\". With I clear: STS WDIE lands at 4, WDIF reads set at 4 + 256,000; an STS of WDIF | WDIE clears it from its landing " +
                 "(the next LDS reads 0x40); the time-out comes again a period later, at 4 + 512,000, with no WDR")]
    public void InterruptModeRepeatsAndWdifIsClearedByAOne(int offset, int expected)
    {
        var mega = Mega("ldi r16, 0x40\nldi r17, 0xC0\nsts 0x60, r16\nlds r20, 0x60\nsts 0x60, r17\nlds r21, 0x60\nlds r22, 0x60\nbreak");
        mega.RunInstructions(3);
        PlaceLdsRead(mega, 4 + TwoK);
        mega.RunInstructions(2);
        PlaceLdsRead(mega, (ulong)((long)(4 + 2 * TwoK) + offset));
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0xC0), "the first time-out sets WDIF, WDIE kept");
            Assert.That(mega.Data[21], Is.EqualTo(0x40), "cleared by writing a one");
            Assert.That(mega.Data[22], Is.EqualTo(expected), "the second time-out");
        });
    }

    [TestCase(true, TestName = "Interrupt and System Reset mode: the vector runs, the second time-out resets to the cycle")]
    [TestCase(false, TestName = "Interrupt and System Reset mode with I clear: WDIF stands, the second time-out resets to the cycle")]
    [Description("12.5.2 WDIE: \"If WDE is set, the Watchdog Timer is in Interrupt and System Reset Mode. The first time-out in the Watchdog " +
                 "Timer will set WDIF. Executing the corresponding interrupt vector will clear WDIE and WDIF automatically by hardware (the " +
                 "Watchdog goes to System Reset Mode) ... If the interrupt is not executed before the next time-out, a System Reset will " +
                 "be applied\"; Table 12-1 (1, 1, 1): \"Interrupt, then go to System Reset Mode\". STS WDE | WDIE lands at 9: the first " +
                 "time-out at 9 + 256,000 gives the interrupt (or only WDIF with I clear) and no reset, the second at 9 + 512,000 resets, " +
                 "and the first instruction after the reset comes 1 + 16K + 14 + 1,024,000 cycles later")]
    public void InterruptAndResetModeToTheCycle(bool interruptsOn)
    {
        var mega = Mega(Vectors + $@"
            lds r20, 0x60      ; WDT vector
            reti
        main:
            in r16, 0x34       ; cycle 3
            sbrc r16, 3        ; skips at power-on: 4, 5
            rjmp second
            ldi r16, 0x48      ; 6
            sts 0x60, r16      ; 7, 8: lands at 9
            {(interruptsOn ? "sei" : "nop")}
        spin:
            lds r21, 0x60
            rjmp spin
        second:
            break");
        mega.RunToBreak(3_000_000);
        var release = 9 + 2 * TwoK + ResetToFirstInstruction;
        Assert.Multiple(() =>
        {
            // after the reset: JMP (3), IN (1), SBRC not skipping (1), RJMP (2)
            Assert.That(mega.Cpu.Cycles, Is.EqualTo(release + 7));
            Assert.That(mega.Data[0x54] & 0x08, Is.EqualTo(0x08), "WDRF");
            if (interruptsOn)
            {
                Assert.That(mega.Data[20], Is.EqualTo(0x08), "in the vector: WDIE and WDIF cleared by hardware");
                Assert.That(mega.Data[21], Is.EqualTo(0x08), "after it: System Reset mode");
            }
            else
                Assert.That(mega.Data[21], Is.EqualTo(0xC8), "the vector not executed: WDIF and WDIE stand until the reset");
        });
    }

    [Test(Description = "Figure 12-7 Watchdog Timer: INTERRUPT is the AND of the time-out, WDIE and NAND(WDE, WDIF); MCU RESET the AND of " +
                        "the time-out, WDE and NOT INTERRUPT. So in Interrupt and System Reset mode a time-out finding WDIF set resets, and one " +
                        "finding WDIF clear gives the interrupt, whoever cleared it. With I clear: STS WDE | WDIE lands at 9; the first time-out " +
                        "(9 + 256,000) sets WDIF; the firmware clears it by writing a one with WDE | WDIE; the second (9 + 512,000) sets it again " +
                        "and does not reset; the third (9 + 768,000) finds it set and resets")]
    public void WdifClearedByAOneKeepsInterruptAndResetMode()
    {
        var mega = Mega(Vectors + @"
            reti
        main:
            in r16, 0x34       ; 3
            sbrc r16, 3        ; 4, 5
            rjmp second
            ldi r16, 0x48      ; 6
            sts 0x60, r16      ; 7, 8: lands at 9
            ldi r17, 0xC8
        w1:
            lds r20, 0x60
            sbrs r20, 7
            rjmp w1
            sts 0x60, r17      ; WDIF cleared by a one, WDE and WDIE kept
            lds r21, 0x60
        w2:
            lds r22, 0x60
            sbrs r22, 7
            rjmp w2
            inc r23            ; the second time-out has not reset
        spin:
            rjmp spin
        second:
            break");
        mega.RunToBreak(4_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[21], Is.EqualTo(0x48), "WDIF cleared by the one");
            Assert.That(mega.Data[22], Is.EqualTo(0xC8), "the second time-out: WDIF again, WDIE kept");
            Assert.That(mega.Data[23], Is.EqualTo(1), "no reset at the second time-out");
            Assert.That(mega.Cpu.Cycles, Is.EqualTo(9 + 3 * TwoK + ResetToFirstInstruction + 7), "the reset at the third time-out");
        });
    }

    [TestCase(0x40, TestName = "WDTON: WDIE written alone, no sequence: System Reset mode, reset at WDR + 256,000")]
    [TestCase(0x18, TestName = "WDTON: the timed sequence writing WDE 0 and WDIE 1: System Reset mode, reset at WDR + 256,000")]
    [Description("12.4.2: \"The Watchdog always on (WDTON) fuse, if programmed, will force the Watchdog Timer to System Reset mode. With the " +
                 "fuse programmed the System Reset mode bit (WDE) and Interrupt mode bit (WDIE) are locked to 1 and 0 respectively\"; Table " +
                 "12-1 (WDTON 0, x, x): System Reset Mode, Reset. Firmware writes WDIE (with or without the sequence), sets I, and WDR in cycle " +
                 "13 restarts the count at 14: no interrupt, WDTCSR reads WDE only, and the reset comes at 14 + 256,000")]
    public void WdtonForcesSystemResetMode(int first)
    {
        var mega = new ArduinoMegaSimulation();
        mega.SelfProgramming.HighFuse &= 0xEF;
        Assert.That(mega.Watchdog.Enabled, Is.True, "precondition: WDTON programmed runs the watchdog from power-on");
        mega.WithAsm(Vectors + $@"
            inc r21            ; WDT vector
            reti
        main:
            in r16, 0x34       ; 3
            sbrc r16, 3        ; 4, 5
            rjmp second
            ldi r16, {first}   ; 6
            ldi r17, 0x40      ; 7
            sts 0x60, r16      ; 8, 9
            sts 0x60, r17      ; 10, 11
            sei                ; 12
            wdr                ; 13: the count restarts at 14
            lds r20, 0x60
        spin:
            rjmp spin
        second:
            break");
        mega.RunToBreak(3_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Cpu.Cycles, Is.EqualTo(14 + TwoK + ResetToFirstInstruction + 7));
            Assert.That(mega.Data[20], Is.EqualTo(0x08), "WDE 1, WDIE 0");
            Assert.That(mega.Data[21], Is.Zero, "no interrupt");
        });
    }

    [TestCase(true, TestName = "WDTON: WDP changed by the timed sequence, reset at WDR + 512,000")]
    [TestCase(false, TestName = "WDTON: WDP written without the sequence is refused, reset at WDR + 256,000")]
    [Description("12.4.2, with WDTON programmed: \"To further ensure program security, alterations to the Watchdog set-up must follow timed " +
                 "sequences. The sequence for clearing WDE and changing time-out configuration is as follows\". WDR in cycle 8 restarts the " +
                 "count at 9; the write of WDE | WDP0 (4K cycles) is taken only after WDCE | WDE")]
    public void WdtonPrescalerNeedsTheSequence(bool sequence)
    {
        var mega = new ArduinoMegaSimulation();
        mega.SelfProgramming.HighFuse &= 0xEF;
        mega.WithAsm(Vectors + $@"
            reti
        main:
            in r16, 0x34       ; 3
            sbrc r16, 3        ; 4, 5
            rjmp second
            ldi r16, {(sequence ? 0x18 : 0x08)}   ; 6
            ldi r17, 0x09      ; 7
            wdr                ; 8: restarts at 9
            sts 0x60, r16
            sts 0x60, r17
        spin:
            rjmp spin
        second:
            break");
        mega.RunToBreak(3_000_000);
        Assert.That(mega.Cpu.Cycles, Is.EqualTo(9 + (sequence ? 2ul : 1ul) * TwoK + ResetToFirstInstruction + 7));
    }

    [Test(Description = "12.4.2 note 2: \"If the Watchdog is accidentally enabled ... the device will be reset and the Watchdog Timer will stay " +
                        "enabled. If the code is not set up to handle the Watchdog, this might lead to an eternal loop of time-out resets\"; " +
                        "12.5.2 WDE: \"WDE is always set when WDRF is set\" (the initial value X). Firmware that sets WDE once (landing at 10) " +
                        "and never clears WDRF is reset at 10 + 256,000 and again 256,000 cycles after the first instruction of its second " +
                        "run, where WDTCSR reads WDE alone (the prescaler at its reset value); the third run begins on the cycle the two " +
                        "resets and their time-outs give")]
    public void WdrfLeftSetGivesALoopOfResets()
    {
        var mega = Mega(Vectors + @"
            reti
        main:
            inc r25            ; 3: runs counted in a register, which a reset keeps
            in r16, 0x34       ; 4
            sbrc r16, 3        ; 5, 6
            rjmp second
            ldi r16, 0x08      ; 7
            sts 0x60, r16      ; 8, 9: lands at 10
        spin:
            rjmp spin
        second:
            lds r20, 0x60
            cpi r25, 3
            breq done
            rjmp spin
        done:
            break");
        mega.RunToBreak(5_000_000);
        var release1 = 10 + TwoK + ResetToFirstInstruction;
        var release2 = release1 + TwoK + ResetToFirstInstruction;
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[25], Is.EqualTo(3));
            Assert.That(mega.Data[20], Is.EqualTo(0x08), "WDE set by WDRF, WDP 0000");
            // JMP 3, INC 1, IN 1, SBRC 1, RJMP 2, LDS 2, CPI 1, BREQ taken 2
            Assert.That(mega.Cpu.Cycles, Is.EqualTo(release2 + 13));
        });
    }

    [TestCase(300_000ul, 1, TestName = "Note 2: a shorter prescaler whose time has passed times out at the landing of its write")]
    [TestCase(100_000ul, 0, TestName = "Note 2: a shorter prescaler whose time has not passed times out at the start + 256,000")]
    [Description("12.4.2 code example note 2: \"a change in the WDP bits can result in a time-out when switching to a shorter time-out " +
                 "period\", and only WDR restarts the counter. Interrupt mode with WDP = 0001 (4K cycles) started at the landing of the " +
                 "first STS, 6; at about `at` cycles later the timed sequence of the code example (the opening write keeps WDP) selects " +
                 "0000 (2K, 256,000 cycles). Passed: WDIF is raised at the landing of the second write of the sequence; not passed: at " +
                 "6 + 256,000, the count kept")]
    public void ShorterPrescalerTimesOut(ulong at, int passed)
    {
        var mega = Mega("ldi r16, 0x18\nldi r17, 0x41\nldi r18, 0x40\nldi r19, 0x59\n" +
                        "sts 0x60, r16\nsts 0x60, r17\nsts 0x60, r19\nsts 0x60, r18\nlds r20, 0x60\nbreak");
        ulong flagAt = 0;
        mega.Cpu.InterruptFlagRaised += c => { if (flagAt == 0 && c.Address == 0x18) flagAt = mega.Cpu.EventCycle; };
        mega.RunInstructions(6);
        Assert.That(mega.Cpu.Cycles, Is.EqualTo(8ul), "precondition: the start took cycles 4 to 7");
        mega.Cpu.Cycles = 6 + at;
        mega.Cpu.Tick();
        Assert.That(flagAt, Is.Zero, "precondition: no time-out under 4K before the switch");
        mega.RunInstructions(2);           // the switch writes in 6 + at + 3, lands at 6 + at + 4
        mega.Cpu.Cycles = 6 + 2 * TwoK + 10;
        mega.Cpu.Tick();
        Assert.That(flagAt, Is.EqualTo(passed == 1 ? 6 + at + 4 : 6 + TwoK));
    }

    [Test(Description = "12.4.2 code example WDT_Prescaler_Change, run as printed with LDS and STS for IN and OUT (WDTCSR at 0x60 is beyond " +
                        "them): \"Got four cycles to set the new values from here\"; with STS the second write comes three cycles after the " +
                        "first and is taken: WDTCSR reads WDE | WDP2 | WDP0 (64K cycles), and the watchdog, in System Reset mode, resets " +
                        "64K x 125 cycles after the landing of the example's WDR")]
    public void WdtPrescalerChangeCodeExample()
    {
        var mega = Mega(Vectors + @"
            reti
        main:
            in r16, 0x34       ; 3
            sbrc r16, 3        ; 4, 5
            rjmp second
            ldi r16, 0x08      ; 6
            sts 0x60, r16      ; 7, 8: System Reset mode, 2K
        WDT_Prescaler_Change:
            cli                ; 9
            wdr                ; 10: restarts at 11
            lds r16, 0x60
            ori r16, 0x18
            sts 0x60, r16
            ldi r16, 0x0D
            sts 0x60, r16
            sei
            lds r20, 0x60
        spin:
            rjmp spin
        second:
            break");
        mega.RunToBreak(10_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x0D));
            Assert.That(mega.Cpu.Cycles, Is.EqualTo(11 + 65536ul * 125 + ResetToFirstInstruction + 7));
        });
    }

    [Test(Description = "12.4.2: \"The WDT is a timer counting cycles of a separate on-chip 128kHz oscillator\", so its time-out does not follow " +
                        "the CPU clock: CLKPR divides by 2 (8 MHz from cycle 8), STS WDIE lands at 9, and WDIF is raised 2048 x 62.5 = 128,000 " +
                        "CPU cycles later")]
    public void TimeOutFollowsTheOscillatorNotTheCpuClock()
    {
        var mega = Mega("ldi r16, 0x80\nldi r17, 0x01\nldi r18, 0x40\nsts 0x61, r16\nsts 0x61, r17\nsts 0x60, r18\nbreak");
        ulong flagAt = 0;
        mega.Cpu.InterruptFlagRaised += c => { if (flagAt == 0 && c.Address == 0x18) flagAt = mega.Cpu.EventCycle; };
        mega.RunInstructions(6);
        Assert.That(mega.Clock!.Frequency, Is.EqualTo(8_000_000u), "precondition");
        mega.Cpu.Cycles = 200_000;
        mega.Cpu.Tick();
        Assert.That(flagAt, Is.EqualTo(9ul + 128_000));
    }

    [TestCase(0x01, TestName = "Idle: the watchdog times out on its cycle and wakes the chip")]
    [TestCase(0x03, TestName = "ADC noise reduction: the watchdog times out on its cycle and wakes the chip")]
    [TestCase(0x05, TestName = "Power-down: the watchdog times out on its cycle and wakes the chip")]
    [TestCase(0x07, TestName = "Power-save: the watchdog times out on its cycle and wakes the chip")]
    [TestCase(0x0D, TestName = "Standby: the watchdog times out on its cycle and wakes the chip")]
    [TestCase(0x0F, TestName = "Extended standby: the watchdog times out on its cycle and wakes the chip")]
    [Description("12.4.2: \"In Interrupt mode, the WDT gives an interrupt when the timer expires. This interrupt can be used to wake the device " +
                 "from sleep-modes\"; 11.9.5: \"If the Watchdog Timer is enabled, it will be enabled in all sleep modes\"; Table 11-1, WDT " +
                 "Interrupt in every mode. STS WDIE lands at 6, the chip sleeps, WDIF is raised during the sleep at 6 + 256,000, and the " +
                 "vector runs")]
    public void InterruptModeInEverySleepMode(int smcr)
    {
        var mega = Mega(Vectors + $@"
            inc r20            ; WDT vector
            break
        main:
            ldi r16, 0x40      ; 3
            sts 0x60, r16      ; 4, 5: lands at 6
            ldi r16, {smcr}
            out 0x33, r16
            sei
            sleep
        spin:
            rjmp spin");
        ulong flagAt = 0;
        var asleep = false;
        mega.Cpu.InterruptFlagRaised += c =>
        {
            if (flagAt != 0 || c.Address != 0x18) return;
            flagAt = mega.Cpu.EventCycle;
            asleep = mega.Cpu.IsSleeping;
        };
        mega.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(flagAt, Is.EqualTo(6 + TwoK));
            Assert.That(asleep, Is.True, "the time-out came during the sleep");
            Assert.That(mega.Data[20], Is.EqualTo(1), "the vector ran");
        });
    }

    [TestCase(0x01, TestName = "Idle: the watchdog in System Reset mode resets on its cycle")]
    [TestCase(0x03, TestName = "ADC noise reduction: the watchdog in System Reset mode resets on its cycle")]
    [TestCase(0x05, TestName = "Power-down: the watchdog in System Reset mode resets on its cycle")]
    [TestCase(0x07, TestName = "Power-save: the watchdog in System Reset mode resets on its cycle")]
    [TestCase(0x0D, TestName = "Standby: the watchdog in System Reset mode resets on its cycle")]
    [TestCase(0x0F, TestName = "Extended standby: the watchdog in System Reset mode resets on its cycle")]
    [Description("11.9.5: \"If the Watchdog Timer is enabled, it will be enabled in all sleep modes\"; 12.4.2: \"In System Reset mode, the " +
                 "WDT gives a reset when the timer expires\"; 11.1: \"If a reset occurs during sleep mode, the MCU wakes up and executes from " +
                 "the Reset Vector\". STS WDE lands at 9, the chip sleeps, and the reset at 9 + 256,000 is followed by the first instruction " +
                 "1 + 16K + 14 + 1,024,000 cycles later, as when awake")]
    public void SystemResetModeInEverySleepMode(int smcr)
    {
        var mega = Mega(Vectors + $@"
            reti
        main:
            in r16, 0x34       ; 3
            sbrc r16, 3        ; 4, 5
            rjmp second
            ldi r16, 0x08      ; 6
            sts 0x60, r16      ; 7, 8: lands at 9
            ldi r16, {smcr}
            out 0x33, r16
            sleep
        spin:
            rjmp spin
        second:
            break");
        mega.RunToBreak(3_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[0x54] & 0x08, Is.EqualTo(0x08), "WDRF");
            Assert.That(mega.Cpu.Cycles, Is.EqualTo(9 + TwoK + ResetToFirstInstruction + 7));
        });
    }
    [Test(Description = "12.4.2 code example WDT_off exactly as printed, \"ldi r16, WDTCSR\" included: it loads the address 0x60, not the " +
                        "register, so the opening STS writes 0x78 (WDIE | WDP3 | WDCE | WDE). WDCE and WDE are written, so the window opens " +
                        "(step 1), WDP3 is held by the protection, and the STS of 0 three cycles later is taken: the watchdog, in System Reset " +
                        "mode before, reads 0 and gives no time-out in 600,000 cycles")]
    public void WdtOffCodeExampleAsPrinted()
    {
        var mega = Mega(@"
            ldi r16, 0x08
            sts 0x60, r16      ; WDE: System Reset mode, 16 ms
            cli
            wdr
            in r16, 0x34
            andi r16, 0xF7
            out 0x34, r16
            ldi r16, 0x60      ; ldi r16, WDTCSR
            ori r16, 0x18
            sts 0x60, r16
            ldi r16, 0x00
            sts 0x60, r16
            sei
            lds r20, 0x60
        spin:
            rjmp spin");
        mega.RunCycles(600_000);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.Zero);
            Assert.That(mega.Watchdog.Enabled, Is.False);
            Assert.That(mega.Data[0x54] & 0x08, Is.Zero, "no watchdog reset");
        });
    }
}
