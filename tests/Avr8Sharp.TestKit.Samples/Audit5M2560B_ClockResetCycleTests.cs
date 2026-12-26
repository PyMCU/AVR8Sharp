using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth datasheet audit, ATmega2560 chapters 10 to 12 on the Mega preset: the cycle counts of the watchdog's time-out and
/// reset, the power reduction bits, OSCCAL and the CLKPS switch, against the model of time (a write in cycle C lands at
/// the start of C + 1; an STS or LDS makes its access in its second cycle).
/// </summary>
[TestFixture]
public class Audit5M2560B_ClockResetCycleTests
{
    [Test(Description = "12.2.4: \"When the Watchdog times out, it will generate a short reset pulse of one CK cycle duration. On the falling " +
                        "edge of this pulse, the delay timer starts counting the Time-out period tTOUT\"; 10.3.2: \"The start-up sequence for " +
                        "the clock includes both the time-out delay and the start-up time when the device starts up from reset\"; Table 10-4 " +
                        "(the Mega's CKSEL0 = 1, SUT1:0 = 11): 16K CK and 14CK + 65 ms, 65 ms being 8K cycles of the watchdog oscillator " +
                        "(Table 10-2), 1,024,000 CPU cycles at 16 MHz. STS WDE writes in cycle 5, the 2K-cycle time-out (256,000 CPU cycles) " +
                        "is at the start of cycle 6 + 256,000, the pulse lasts that cycle, and the first instruction after the reset runs " +
                        "16,384 + 14 + 1,024,000 cycles after its falling edge")]
    public void WatchdogResetToTheCycle()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            in r16, 0x34       ; cycle 0, and the first cycle after the reset
            sbrc r16, 3        ; WDRF clear at power-on: skips, cycles 1 and 2
            rjmp after
            ldi r16, 0x08      ; cycle 3
            sts 0x60, r16      ; WDE: the write is in cycle 5
        spin:
            rjmp spin
        after:
            break");
        mega.RunToBreak(3_000_000);
        const ulong timeOut = 6 + 256_000;
        const ulong release = timeOut + 1 + 16_384 + 14 + 1_024_000;
        // after the reset: IN (1 cycle), SBRC with WDRF set (1), RJMP (2), then BREAK
        Assert.That(mega.Cpu.Cycles, Is.EqualTo(release + 4));
    }

    [TestCase(-1, 0x00, TestName = "WDR restarts the count: LDS in the cycle before the time-out reads WDIF clear")]
    [TestCase(0, 0x80, TestName = "WDR restarts the count: LDS in the cycle of the time-out reads WDIF set")]
    [Description("12.4.2: \"it is required that the system uses the WDR - Watchdog Timer Reset - instruction to restart the counter\"; " +
                 "Table 12-2: WDP = 0000, 2K cycles of the 128 kHz oscillator, 256,000 CPU cycles at 16 MHz. WDR in cycle C restarts the " +
                 "count at its landing, C + 1, and WDIF is set from the start of C + 1 + 256,000")]
    public void WdrRestartsTheCountAtItsLanding(int offset, int expected)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm("ldi r16, 0x40\nsts 0x60, r16\nwdr\nlds r17, 0x60\nbreak");
        mega.RunInstructions(2);
        var wdr = mega.Cpu.Cycles;      // the cycle WDR runs in
        mega.RunInstructions(1);
        var due = wdr + 1 + 256_000;
        // the LDS reads in its second cycle; place its first so that the read falls on due + offset
        mega.Cpu.Cycles = (ulong)((long)due + offset - 1);
        mega.Cpu.Tick();
        mega.RunInstructions(1);
        Assert.That(mega.Data[17] & 0x80, Is.EqualTo(expected));
    }

    [TestCase(0x00, 2048)]
    [TestCase(0x01, 4096)]
    [TestCase(0x02, 8192)]
    [TestCase(0x03, 16384)]
    [TestCase(0x04, 32768)]
    [TestCase(0x05, 65536)]
    [TestCase(0x06, 131072)]
    [TestCase(0x07, 262144)]
    [TestCase(0x20, 524288)]
    [TestCase(0x21, 1048576)]
    [Description("Table 12-2 Watchdog Timer Prescale Select, every row, to the cycle: WDP3:0 = 0000 to 1001 give 2K to 1024K cycles of the " +
                 "128 kHz oscillator, 125 CPU cycles each at 16 MHz. The timed sequence selects the row and puts the watchdog in Interrupt " +
                 "mode, WDR in cycle C restarts the count, and WDIF read by LDS is clear in the cycle before C + 1 + 125 x cycles and set in it")]
    public void TimeOutOfEachPrescalerToTheCycle(int wdp, int oscillatorCycles)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm($"ldi r16, 0x18\nldi r17, {0x40 | wdp}\nsts 0x60, r16\nsts 0x60, r17\nwdr\nlds r20, 0x60\nlds r21, 0x60\nbreak");
        mega.RunInstructions(4);
        var wdr = mega.Cpu.Cycles;
        mega.RunInstructions(1);
        var due = wdr + 1 + (ulong)oscillatorCycles * 125;
        mega.Cpu.Cycles = due - 2;          // the first LDS reads in due - 1, the second in due + 1
        mega.Cpu.Tick();
        mega.RunInstructions(2);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20] & 0x80, Is.Zero, "the cycle before");
            Assert.That(mega.Data[21] & 0x80, Is.EqualTo(0x80), "after");
            Assert.That(mega.Data[20] & 0x6F, Is.EqualTo(0x40 | wdp), "Interrupt mode with the row selected");
        });
    }

    [TestCase(0x64, 0x08, 0x84, 0x81, TestName = "PRR0 PRTIM1 by STS: TCNT1L frozen from the landing")]
    [TestCase(0x65, 0x08, 0x94, 0x91, TestName = "PRR1 PRTIM3 by STS: TCNT3L frozen from the landing")]
    [TestCase(0x65, 0x20, 0x124, 0x121, TestName = "PRR1 PRTIM5 by STS: TCNT5L frozen from the landing")]
    [Description("11.8: \"Note that when the clock for a peripheral is stopped, then: The current state of the peripheral is frozen\"; " +
                 "11.10.3 PRTIM3/PRTIM5: \"Writing a logic one to this bit shuts down the Timer/Counter\". No cycle count is given: by the " +
                 "rule the clock stops at the landing of the STS and runs through the cycle that writes: the timer at clk/1 keeps the " +
                 "count a running timer has in the cycle after the write (one less than the running timer read by the LDS, whose read " +
                 "is two cycles after the write), and keeps it two and four cycles later")]
    public void PowerReductionFreezesAtTheLanding(int prr, int bit, int tcntl, int tccrb)
    {
        string Program(bool stop) => $@"
            ldi r16, 0x01
            sts {tccrb}, r16    ; clk/1
            ldi r17, {bit}
            {(stop ? $"sts {prr}, r17" : "nop\nnop")}
            lds r20, {tcntl}
            lds r21, {tcntl}
            lds r22, {tcntl}
            break";
        var running = new ArduinoMegaSimulation();
        running.WithAsm(Program(false));
        running.RunToBreak();
        var stopped = new ArduinoMegaSimulation();
        stopped.WithAsm(Program(true));
        stopped.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(stopped.Data[20], Is.EqualTo(running.Data[20] - 1), "the count of the cycle after the write");
            Assert.That(stopped.Data[21], Is.EqualTo(stopped.Data[20]), "two cycles later: frozen");
            Assert.That(stopped.Data[22], Is.EqualTo(stopped.Data[20]), "four cycles later: frozen");
            Assert.That(running.Data[21], Is.EqualTo(running.Data[20] + 2), "control: the running timer counts");
        });
    }

    [Test(Description = "11.10.2 PRTIM0: \"Writing a logic one to this bit shuts down the Timer/Counter0 module\"; 11.8: \"The current state " +
                        "of the peripheral is frozen\". By the rule the clock runs through the cycle of the STS's write: TCNT0 at clk/1 read " +
                        "by IN in the cycle after the write has the count of a running timer, and the same count in the two cycles after")]
    public void PowerReductionFreezesTimer0ReadByIn()
    {
        string Program(bool stop) => $@"
            ldi r16, 0x01
            out 0x25, r16      ; TCCR0B clk/1
            ldi r17, 0x20
            {(stop ? "sts 0x64, r17" : "nop\nnop")}
            in r20, 0x26
            in r21, 0x26
            in r22, 0x26
            break";
        var running = new ArduinoMegaSimulation();
        running.WithAsm(Program(false));
        running.RunToBreak();
        var stopped = new ArduinoMegaSimulation();
        stopped.WithAsm(Program(true));
        stopped.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(stopped.Data[20], Is.EqualTo(running.Data[20]), "the cycle after the write");
            Assert.That(stopped.Data[21], Is.EqualTo(stopped.Data[20]), "the next cycle: frozen");
            Assert.That(stopped.Data[22], Is.EqualTo(stopped.Data[20]), "and the one after");
            Assert.That(running.Data[22], Is.EqualTo(running.Data[20] + 2), "control: the running timer counts");
        });
    }

    [Test(Description = "11.10.2 PRTIM0: \"When the Timer/Counter0 is enabled, operation will continue like before the shutdown\" and 11.8: " +
                        "\"Waking up a module, which is done by cleaning the bit in PRR, puts the module in the same state as before shutdown\", " +
                        "read by IN: a timer at clk/1 stopped for some cycles and started again has lost exactly the cycles from the landing of " +
                        "the write that stops it to the landing of the write that starts it")]
    public void PowerReductionResumesWithTheCyclesLost()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0x01
            out 0x25, r16      ; TCCR0B clk/1
            ldi r17, 0x20
            ldi r18, 0x00
            in r19, 0x26
            sts 0x64, r17      ; PRTIM0, written 2 cycles after the IN, landing at 3
            nop
            nop
            nop
            nop
            sts 0x64, r18      ; started again, written at 8, landing at 9
            nop
            in r20, 0x26       ; 10 cycles after the first IN
            break");
        mega.RunToBreak();
        // 10 cycles, of which the 6 from the first landing to the second the timer did not count
        Assert.That(mega.Data[20], Is.EqualTo((mega.Data[19] + 10 - 6) & 0xFF));
    }

    [Test(Description = "10.13.1 OSCCAL: \"The CAL7 bit determines the range of operation for the oscillator ... The two frequency ranges are " +
                        "overlapping, in other words a setting of OSCCAL = 0x7F gives a higher frequency than OSCCAL = 0x80. The CAL6..0 bits " +
                        "are used to tune the frequency within the selected range. A setting of 0x00 gives the lowest frequency in that range, " +
                        "and a setting of 0x7F gives the highest frequency in the range\"; 10.7: with CKSEL = 0010 the calibrated RC oscillator " +
                        "is the system clock, so the CPU clock follows OSCCAL written by STS")]
    public void OsccalRangesOnTheRcOscillator()
    {
        uint FrequencyAt(byte osccal)
        {
            var mega = new ArduinoMegaSimulation();
            mega.SelfProgramming.LowFuse = 0xE2;    // CKSEL = 0010
            mega.WithAsm($"ldi r16, {osccal}\nsts 0x66, r16\nbreak");
            mega.RunToBreak();
            return mega.Clock!.Frequency;
        }
        Assert.Multiple(() =>
        {
            Assert.That(FrequencyAt(0x7F), Is.GreaterThan(FrequencyAt(0x80)), "0x7F above 0x80");
            for (var v = 1; v < 0x80; v++)
            {
                Assert.That(FrequencyAt((byte)v), Is.GreaterThan(FrequencyAt((byte)(v - 1))), $"low range rises at {v:X2}");
                Assert.That(FrequencyAt((byte)(0x80 + v)), Is.GreaterThan(FrequencyAt((byte)(0x7F + v))), $"high range rises at {0x80 + v:X2}");
            }
        });
    }

    [Test(Description = "10.13.1 OSCCAL: \"Note that this oscillator is used to time EEPROM and Flash write accesses, and these write times will " +
                        "be affected accordingly\": on the Mega's crystal the CPU clock stays and an EEPROM write lasts fewer CPU cycles at " +
                        "OSCCAL = 0xFF than at the calibration value, and more at 0x00")]
    public void OsccalMovesTheEepromWriteTimeOnTheCrystal()
    {
        (long Cycles, uint Frequency) WriteAt(byte osccal)
        {
            var mega = new ArduinoMegaSimulation();
            mega.WithAsm($@"
                ldi r16, {osccal}
                sts 0x66, r16
                ldi r16, 0
                out 0x21, r16
                out 0x20, r16
                sbi 0x1f, 2
                sbi 0x1f, 1
            loop:
                rjmp loop");
            mega.RunUntil(s => (s.Data[0x3f] & 0x02) != 0, 100);
            var started = mega.Cpu.Cycles;
            mega.RunUntil(s => (s.Data[0x3f] & 0x02) == 0, 1_000_000);
            return ((long)(mega.Cpu.Cycles - started), mega.Clock!.Frequency);
        }
        var nominal = WriteAt(0x80);
        var fast = WriteAt(0xFF);
        var slow = WriteAt(0x00);
        Assert.Multiple(() =>
        {
            Assert.That(fast.Cycles, Is.LessThan(nominal.Cycles));
            Assert.That(slow.Cycles, Is.GreaterThan(nominal.Cycles));
            Assert.That(fast.Frequency, Is.EqualTo(16_000_000u), "the crystal's clock does not move");
        });
    }

    [Test(Description = "10.12: \"From the time the CLKPS values are written, it takes between T1 + T2 and T1 + 2 x T2 before the new clock " +
                        "frequency is active\": the emulator takes the lower bound, one more cycle at the old period after the cycle of the " +
                        "write, so a CLKPS write by STS in cycle C gives the new frequency from cycle C + 2")]
    public void ClkpsSwitchIsActiveTwoCyclesAfterTheWrite()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm("ldi r16, 0x80\nldi r17, 0x03\nsts 0x61, r16\nsts 0x61, r17\nnop\nnop\nbreak");
        mega.RunInstructions(4);
        var write = mega.Cpu.Cycles - 1;    // the second STS writes in its second cycle
        Assert.That(mega.Clock!.PendingSwitchAt, Is.EqualTo(write + 2));
        mega.RunInstructions(2);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Clock.Frequency, Is.EqualTo(2_000_000u));
            Assert.That(mega.Clock.FrequencyChangedAt, Is.EqualTo(write + 2));
        });
    }

    [Test(Description = "10.13.1 OSCCAL: \"The application software can write this register to change the oscillator frequency\", with no " +
                        "cycle count: by the rule the new frequency counts from the landing of the STS, the cycle after its write")]
    public void OsccalMovesTheClockFromTheLanding()
    {
        var mega = new ArduinoMegaSimulation();
        mega.SelfProgramming.LowFuse = 0xE2;    // CKSEL = 0010
        mega.WithAsm("ldi r16, 0x00\nsts 0x66, r16\nnop\nbreak");
        mega.RunInstructions(2);
        var write = mega.Cpu.Cycles - 1;
        Assert.Multiple(() =>
        {
            Assert.That(mega.Clock!.FrequencyChangedAt, Is.EqualTo(write + 1));
            Assert.That(mega.Clock.Frequency, Is.LessThan(16_000_000u));
        });
    }
}
