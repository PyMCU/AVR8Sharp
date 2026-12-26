using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) statements of chapters 6 to 10 and 20 whose earlier tests ran on another chip's
/// configuration: the system clock prescaler, sleep entry and wake-up, the reset time-out, the external interrupts,
/// the port pins and SBI on a flag register, all on the ATtiny13 preset.
/// </summary>
[TestFixture]
public class Attiny13SystemAuditTests
{
    const ushort PCMSK = 0x35, PINB = 0x36, DDRB = 0x37, PORTB = 0x38, CLKPR = 0x46, MCUSR = 0x54,
        MCUCR = 0x55, GIFR = 0x5A, WDTCR = 0x41;
    const byte CLKPCE = 0x80;
    // Preset fuses (low 0x7A): SUT = 10, "14CK + 64 ms" (Table 6-5) after the 6 CK start-up, at 9.6 MHz
    const ulong PresetTimeOut = 6 + 14 + 614_400;

    static void Step(Cpu cpu, int instructions)
    {
        var decoder = new NativeLutDecoder();
        for (var i = 0; i < instructions; i++)
        {
            decoder.Decode(cpu);
            cpu.Tick();
        }
    }

    static void StepUntilAwake(Cpu cpu)
    {
        cpu.SleepLimit = ulong.MaxValue;
        for (var i = 0; cpu.IsSleeping; i++)
        {
            Assert.That(i, Is.LessThan(100), "still asleep");
            Step(cpu, 1);
        }
        cpu.SleepLimit = 0;
    }

    // ── 6 System Clock and Clock Options ────────────────────────────────────

    [TestCase(0, 1), TestCase(1, 2), TestCase(2, 4), TestCase(3, 8), TestCase(4, 16), TestCase(5, 32), TestCase(6, 64),
     TestCase(7, 128), TestCase(8, 256)]
    [Description("6.4.2 Table 6-8: CLKPS3:0 = 0000 to 1000 give the division factors 1 to 256; 6.3: \"clkI/O, clkADC, clkCPU, " +
                 "and clkFLASH are divided by a factor as shown in Table 6-8\"; 6.2.1: \"the System Clock Prescaler can be used to " +
                 "implement run-time changes of the internal clock frequency\"")]
    public void ClkpsSelectsTheFactorOfTable6_8(int clkps, int factor)
    {
        var sim = new ATtiny13Simulation();
        // The NOP: the new division is active from the end of the cycle after the write
        sim.WithAsm($"ldi r16, 0x80\nldi r17, {clkps}\nout 0x26, r16\nout 0x26, r17\nnop\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Clock!.Prescaler, Is.EqualTo(factor));
            Assert.That(sim.Clock.Frequency, Is.EqualTo(9_600_000u / (uint)factor));
            Assert.That(sim.Cpu.ReadData(CLKPR), Is.EqualTo(clkps));
        });
    }

    [Test(Description = "6.4.2 CLKPCE: \"The CLKPCE bit is only updated when the other bits in CLKPR are simultaneously written to " +
                        "zero\"; procedure step 1: \"Write the Clock Prescaler Change Enable (CLKPCE) bit to one and all other bits in " +
                        "CLKPR to zero\"")]
    public void ClkpceIsOnlyUpdatedWithTheOtherBitsZero()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(CLKPR, CLKPCE | 0x01);
        var afterMixed = cpu.ReadData(CLKPR);
        cpu.WriteData(CLKPR, 0x03);
        Assert.Multiple(() =>
        {
            Assert.That(afterMixed & CLKPCE, Is.Zero, "CLKPCE written with CLKPS bits is not set");
            Assert.That(sim.Clock!.Prescaler, Is.EqualTo(1), "and the CLKPS write after it is refused");
            Assert.That(cpu.ReadData(CLKPR), Is.Zero);
        });
    }

    [Test(Description = "6.4.2: \"If CKDIV8 is programmed, CLKPS bits are reset to 0011, giving a division factor of eight at start up ... " +
                        "Note that any value can be written to the CLKPS bits regardless of the CKDIV8 Fuse setting\"")]
    public void AnyClkpsValueWhateverCkdiv8()
    {
        var programmed = new ATtiny13Simulation();
        programmed.SelfProgramming.LowFuse = 0x6A;     // CKDIV8 (bit 4) programmed, the factory value of Table 17-4
        programmed.Reset();
        var atReset = programmed.Clock!.Prescaler;
        programmed.Cpu.WriteData(CLKPR, CLKPCE);
        programmed.Cpu.WriteData(CLKPR, 0x00);
        var unprogrammed = new ATtiny13Simulation();
        unprogrammed.Cpu.WriteData(CLKPR, CLKPCE);
        unprogrammed.Cpu.WriteData(CLKPR, 0x08);
        Assert.Multiple(() =>
        {
            Assert.That(atReset, Is.EqualTo(8));
            Assert.That(programmed.Clock.Prescaler, Is.EqualTo(1), "CKDIV8 programmed, factor 1 written");
            Assert.That(unprogrammed.Clock!.Prescaler, Is.EqualTo(256), "CKDIV8 unprogrammed, factor 256 written");
        });
    }

    // ── 7 Power Management and Sleep Modes ──────────────────────────────────

    [Test(Description = "7.1: \"To enter any of the three sleep modes, the SE bit in MCUCR must be written to logic one and a SLEEP " +
                        "instruction must be executed\"; 7.5.2 SE: \"The SE bit must be written to logic one to make the MCU enter the " +
                        "sleep mode when the SLEEP instruction is executed\"")]
    public void SleepNeedsSe()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("ldi r16, 0x10\nout 0x35, r16\nsleep\nldi r20, 1\nldi r16, 0x30\nout 0x35, r16\nsleep\nldi r21, 1\nbreak");
        sim.RunInstructions(4);
        var ranOn = sim.Data[20];
        sim.RunInstructions(3);
        Assert.Multiple(() =>
        {
            Assert.That(ranOn, Is.EqualTo(1), "SM1:0 = 10 without SE: SLEEP does nothing");
            Assert.That(sim.Cpu.IsSleeping, Is.True, "with SE the same SLEEP sleeps");
            Assert.That(sim.Cpu.SleepMode, Is.EqualTo(SleepMode.PowerDown));
            Assert.That(sim.Data[21], Is.Zero);
        });
    }

    // INT0 low level enabled, the mode's MCUCR, SEI, SLEEP; the vector at word 1 sets r21, the main line r20
    static Cpu SleepOnInt0(ATtiny13Simulation sim, byte mcucr)
    {
        sim.PortB.SetPinValue(1, true);
        sim.WithAsm($"""
                rjmp main
                rjmp v1
            v1: ldi r21, 1
                ldi r16, 0
                out 0x3B, r16
                reti
            main:
                ldi r16, 0x40
                out 0x3B, r16
                ldi r16, 0x{mcucr:X2}
                out 0x35, r16
                sei
                sleep
                ldi r20, 1
            loop: rjmp loop
            """);
        var cpu = sim.Cpu;
        Step(cpu, 7);
        Assert.That(cpu.IsSleeping, Is.True);
        return cpu;
    }

    [TestCase((byte)0x30, 6, TestName = "Power-down: 6 CK of Table 6-5, four of halt, four of response")]
    [TestCase((byte)0x20, 0, TestName = "Idle: no start-up, four of halt, four of response")]
    [Description("7.1: \"If an enabled interrupt occurs while the MCU is in a sleep mode, the MCU wakes up. The MCU is then halted for four " +
                 "cycles in addition to the start-up time, executes the interrupt routine, and resumes execution from the instruction " +
                 "following SLEEP\"; Table 6-5: start-up time from power-down 6 CK; 6.2: the wake-up from power-down timed by the " +
                 "selected clock source")]
    public void WakeUpTakesTheStartUpAndFourCycles(byte mcucr, int startUp)
    {
        var sim = new ATtiny13Simulation();
        var cpu = SleepOnInt0(sim, mcucr);
        Step(cpu, 10);
        var raisedAt = cpu.Cycles;
        sim.PortB.SetPinValue(1, false);
        StepUntilAwake(cpu);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.Pc, Is.EqualTo(1u), "in the INT0 vector");
            // as on the other presets: one cycle in which the request is seen, the start-up time, four of halt, four of response
            Assert.That(cpu.Cycles - raisedAt, Is.EqualTo(1UL + (ulong)startUp + 4 + 4));
        });
        sim.PortB.SetPinValue(1, true);
        Step(cpu, 6);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[21], Is.EqualTo(1), "the routine ran");
            Assert.That(sim.Data[20], Is.EqualTo(1), "then the instruction after SLEEP");
        });
    }

    [Test(Description = "7.1: \"If a reset occurs during sleep mode, the MCU wakes up and executes from the Reset Vector\"")]
    public void ResetDuringSleepRunsTheResetVector()
    {
        var sim = new ATtiny13Simulation();
        var cpu = SleepOnInt0(sim, 0x30);
        sim.Data[20] = 0x55;
        sim.Reset();
        var pc = cpu.Pc;
        var sleeping = cpu.IsSleeping;
        Step(cpu, 1);
        Assert.Multiple(() =>
        {
            Assert.That(sleeping, Is.False);
            Assert.That(pc, Is.Zero, "at the reset vector");
            Assert.That(cpu.Pc, Is.EqualTo(6u), "the RJMP at 0 ran: main");
        });
    }

    [TestCase(true, TestName = "A low level on INT0 held through the start-up time is served")]
    [TestCase(false, TestName = "A low level on INT0 that ends in the start-up time wakes the CPU without an interrupt")]
    [Description("9.2.1: \"If the level disappears before the end of the Start-up Time, the MCU will still wake up, but no interrupt will be " +
                 "generated ... If the low level on the interrupt pin is removed before the device has woken up then program execution will " +
                 "not be diverted to the interrupt service routine but continue from the instruction following the SLEEP command\"; 7.1: " +
                 "\"the changed level must be held for some time to wake up the MCU\"")]
    public void LowLevelDuringTheStartUp(bool held)
    {
        var sim = new ATtiny13Simulation();
        var cpu = SleepOnInt0(sim, 0x30);
        sim.PortB.SetPinValue(1, false);
        Step(cpu, 2);                       // the request starts the oscillator: 6 CK
        Assert.That(cpu.IsSleeping, Is.True);
        if (!held) sim.PortB.SetPinValue(1, true);
        StepUntilAwake(cpu);
        Step(cpu, 3);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[21], Is.EqualTo(held ? 1 : 0), held ? "in the handler" : "no interrupt");
            if (!held) Assert.That(sim.Data[20], Is.EqualTo(1), "the main line went on after the SLEEP");
        });
    }

    // ── 8 System Control and Reset ──────────────────────────────────────────

    [Test(Description = "8.2.2: an External Reset, \"the delay counter starts the MCU after the Time-out period - tTOUT - has expired\"; " +
                        "8.1: \"After all reset sources have gone inactive, a delay counter is invoked, stretching the internal reset\" " +
                        "(SUT and CKSEL, Table 6-5: 14CK + 64 ms with the preset's fuses)")]
    public void ExternalResetHoldsForTheTimeOut()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(MCUSR, 0);
        var before = cpu.Cycles;
        sim.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(cpu.Cycles - before, Is.EqualTo(PresetTimeOut), "the reset is held for the time-out");
            Assert.That(cpu.ReadData(MCUSR), Is.EqualTo(0x02), "EXTRF");
            Assert.That(cpu.Pc, Is.Zero);
        });
    }

    [Test(Description = "8.2.4: \"When a Watchdog times out, it will generate a short reset pulse of one CK cycle duration. On the falling " +
                        "edge of this pulse, the delay timer starts counting the Time-out period tTOUT\"; 8.4: \"If the Watchdog is " +
                        "accidentally enabled ... the device will be reset and the Watchdog Timer will stay enabled\"")]
    public void WatchdogResetHoldsForTheTimeOutAndStaysEnabled()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        cpu.Pc = 0x20;
        cpu.WriteData(MCUSR, 0);
        cpu.WriteData(WDTCR, 0x08);              // WDE, 16 ms
        var start = cpu.Cycles;
        cpu.Cycles += 153_600;                   // 2K cycles of the 128 kHz oscillator at 9.6 MHz
        cpu.Tick();
        var first = cpu.Cycles;
        var wdtcr = cpu.ReadData(WDTCR);
        cpu.WriteData(MCUSR, 0);                 // WDE stays set: the watchdog was not turned off
        cpu.Cycles += 153_600;
        cpu.Tick();
        Assert.Multiple(() =>
        {
            Assert.That(first - start, Is.EqualTo(153_600 + 1 + PresetTimeOut), "the one-CK pulse and the time-out follow the watchdog reset");
            Assert.That(wdtcr & 0x08, Is.EqualTo(0x08), "WDE set after the watchdog reset");
            Assert.That(cpu.ReadData(MCUSR), Is.EqualTo(0x08), "a second watchdog reset 16 ms later");
        });
    }

    // ── 9 Interrupts ────────────────────────────────────────────────────────

    [Test(Description = "9.2.2 Figure 9-1: PCIF rises two clocks after pin_sync, the value PINB reads; 9.2: \"the interrupts will trigger " +
                        "even if the INT0 or PCINT[5:0] pins are configured as outputs\"")]
    public void PinChangeFlagFollowsFigure9_1()
    {
        var sim = new ATtiny13Simulation();
        sim.Cpu.WriteData(PCMSK, 0x01);
        sim.Cpu.WriteData(DDRB, 0x01);
        var reads = string.Concat(Enumerable.Range(17, 6).Select(k => $"in r{k}, 0x3A\n"));
        var pins = string.Concat(Enumerable.Range(23, 3).Select(k => $"in r{k}, 0x16\n"));
        sim.WithAsm($"ldi r16, 1\nout 0x18, r16\n{reads}break");
        sim.RunToBreak();
        var flags = Enumerable.Range(17, 6).Select(k => (sim.Data[k] >> 5) & 1).ToArray();
        var pinSim = new ATtiny13Simulation();
        pinSim.Cpu.WriteData(DDRB, 0x01);
        pinSim.WithAsm($"ldi r16, 1\nout 0x18, r16\n{pins}break");
        pinSim.RunToBreak();
        var pinReads = Enumerable.Range(23, 3).Select(k => pinSim.Data[k] & 1).ToArray();
        Assert.Multiple(() =>
        {
            // OUT in cycle c: PINB from c + 2, PCIF from c + 4; the first IN reads in c + 1
            Assert.That(pinReads, Is.EqualTo(new[] { 0, 1, 1 }), "PINB");
            Assert.That(flags, Is.EqualTo(new[] { 0, 0, 0, 1, 1, 1 }), "PCIF");
        });
    }

    [Test(Description = "9.3.2 INT0: \"Activity on the pin will cause an interrupt request even if INT0 is configured as an output\"")]
    public void Int0DrivenAsOutputSetsIntf0()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(MCUCR, 0x03);              // rising edge
        cpu.WriteData(DDRB, 0x02);
        cpu.WriteData(PORTB, 0x02);
        cpu.Cycles += 4;
        cpu.Tick();
        Assert.That(cpu.ReadData(GIFR) & 0x40, Is.EqualTo(0x40));
    }

    // ── 10 I/O Ports ────────────────────────────────────────────────────────

    [TestCase(0, 0, false, PinState.Input, TestName = "Table 10-1: DDxn 0, PORTxn 0: input, tri-state")]
    [TestCase(0, 1, false, PinState.InputPullup, TestName = "Table 10-1: DDxn 0, PORTxn 1, PUD 0: input with pull-up")]
    [TestCase(0, 1, true, PinState.Input, TestName = "Table 10-1: DDxn 0, PORTxn 1, PUD 1: input, tri-state")]
    [TestCase(1, 0, false, PinState.Low, TestName = "Table 10-1: DDxn 1, PORTxn 0: output low")]
    [TestCase(1, 1, false, PinState.High, TestName = "Table 10-1: DDxn 1, PORTxn 1: output high")]
    [Description("10.2.1: \"If DDxn is written logic one, Pxn is configured as an output pin ... If PORTxn is written logic one when the pin is " +
                 "configured as an input pin, the pull-up resistor is activated\"; 10.1/10.4.1 PUD: \"When this bit is written to one, the " +
                 "pull-ups in the I/O ports are disabled\"; Table 10-1")]
    public void PortPinConfigurationsOfTable10_1(int ddr, int port, bool pud, PinState state)
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        if (pud) cpu.WriteData(MCUCR, 0x40);
        cpu.WriteData(DDRB, (byte)(ddr << 2));
        cpu.WriteData(PORTB, (byte)(port << 2));
        Assert.That(sim.PortB.GetPinState(2), Is.EqualTo(state));
    }

    [Test(Description = "10.2.2: \"Writing a logic one to PINxn toggles the value of PORTxn, independent on the value of DDRxn. Note that the " +
                        "SBI instruction can be used to toggle one single bit in a port\"; 10.1: \"the SBI and CBI instructions\" change " +
                        "one pin without touching the others")]
    public void PinWriteTogglesPortAndSbiCbiTouchOnePin()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
                ldi r16, 0x05
                out 0x16, r16       ; PINB: PORTB0 and PORTB2 toggle, all pins inputs
                in r20, 0x18
                sbi 0x16, 0         ; toggles PORTB0 only
                in r21, 0x18
                sbi 0x18, 4
                cbi 0x18, 2
                in r22, 0x18
                break
            """);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo(0x05), "written ones toggle, inputs or not");
            Assert.That(sim.Data[21], Is.EqualTo(0x04), "SBI on PINB toggles one bit");
            Assert.That(sim.Data[22], Is.EqualTo(0x10), "SBI and CBI on PORTB change one bit each");
        });
    }

    [Test(Description = "10.2.4: \"Independent of the setting of Data Direction bit DDxn, the port pin can be read through the PINxn Register " +
                        "bit\"; Figure 10-3: an external transition is delayed by the synchroniser; Figure 10-4 and the code example: OUT, " +
                        "NOP, IN reads the value written, an IN right after the OUT the old one")]
    public void PinReadsThroughTheSynchroniser()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
                in r17, 0x16
                in r18, 0x16
                ldi r16, 0x01
                out 0x17, r16
                out 0x18, r16
                in r19, 0x16
                nop
                in r20, 0x16
                break
            """);
        sim.PortB.SetPinValue(3, true);      // between instructions, before the first IN
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[17] & 0x08, Is.Zero, "the IN in the cycle the level arrives reads the old level");
            Assert.That(sim.Data[18] & 0x08, Is.EqualTo(0x08), "the next IN reads it");
            Assert.That(sim.Data[19] & 0x01, Is.Zero, "IN right after OUT: the old value");
            Assert.That(sim.Data[20] & 0x01, Is.EqualTo(0x01), "OUT, NOP, IN: the new value, output pin read back");
        });
    }

    // ── 20 Register Summary ─────────────────────────────────────────────────

    [Test(Description = "20 note 2 (and 5.4): \"Some of the Status Flags are cleared by writing a logical one to them. Note that, unlike most " +
                        "other AVRs, the CBI and SBI instructions will only operate on the specified bit, and can therefore be used on " +
                        "registers containing such Status Flags\": SBI of ACIE in ACSR keeps ACI, SBI of ACI clears it")]
    public void SbiOnAcsrActsOnTheAddressedBitOnly()
    {
        var sim = new ATtiny13Simulation();
        sim.Comparator.Ain0Volts = 1.0;
        sim.Comparator.Ain1Volts = 2.0;
        sim.WithAsm("nop\nnop\nnop\nnop\nin r20, 0x08\nsbi 0x08, 3\nin r21, 0x08\nsbi 0x08, 4\nin r22, 0x08\nbreak");
        sim.RunInstructions(1);
        sim.Comparator.Ain0Volts = 3.0;          // output toggles: ACI (ACIS = 00)
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20] & 0x10, Is.EqualTo(0x10), "ACI set");
            Assert.That(sim.Data[21] & 0x18, Is.EqualTo(0x18), "SBI ACIE: ACI kept");
            Assert.That(sim.Data[22] & 0x18, Is.EqualTo(0x08), "SBI ACI: ACI cleared, ACIE kept");
        });
    }
}
