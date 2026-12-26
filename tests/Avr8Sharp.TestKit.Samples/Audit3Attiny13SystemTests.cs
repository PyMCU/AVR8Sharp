using Avr8Sharp.TestKit.Boards;
using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) chapters 8, 9, 10, 16 and 17 against the ATtiny13 preset: reset sources, the watchdog, the
/// interrupt vectors, the external interrupts, the port overrides, self-programming and what firmware reads of the fuses.
/// </summary>
[TestFixture]
public class Audit3Attiny13SystemTests
{
    const ushort SREG = 0x5F, GIMSK = 0x5B, GIFR = 0x5A, TIMSK0 = 0x59, SPMCSR = 0x57, OCR0A = 0x56, MCUCR = 0x55,
        MCUSR = 0x54, TCCR0B = 0x53, TCNT0 = 0x52, OSCCAL = 0x51, TCCR0A = 0x4F, OCR0B = 0x49, WDTCR = 0x41, EECR = 0x3C,
        PORTB = 0x38, DDRB = 0x37, PINB = 0x36, PCMSK = 0x35, DIDR0 = 0x34, ACSR = 0x28, ADCSRA = 0x26;
    const byte WDTIF = 0x80, WDTIE = 0x40, WDCE = 0x10, WDE = 0x08, WDRF = 0x08;
    const int Wdt16Ms = 153_600;   // 2K cycles of the 128 kHz oscillator at 9.6 MHz

    static void Advance(AVR8Sharp.Core.Cpu cpu, int cycles)
    {
        cpu.Cycles += (ulong)cycles;
        cpu.Tick();
    }

    static ATtiny13Simulation Idle()
    {
        var sim = new ATtiny13Simulation();
        sim.Cpu.Pc = 0x20;
        return sim;
    }

    // ── 8 System Control and Reset ──────────────────────────────────────────

    [Test(Description = "8.2: four sources of reset; 8.5.1 MCUSR: \"WDRF/BORF/EXTRF: This bit is set if a Watchdog/Brown-out/" +
                        "External Reset occurs. The bit is reset by a Power-on Reset, or by writing a logic zero to the flag.\" " +
                        "\"PORF: This bit is set if a Power-on Reset occurs. The bit is reset only by writing a logic zero to the flag.\"")]
    public void ResetSourcesSetTheirFlagsInMcusr()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        var powerOn = cpu.ReadData(MCUSR);
        sim.Reset();
        var external = cpu.ReadData(MCUSR);
        sim.Watchdog.BrownOutReset();
        var brownOut = cpu.ReadData(MCUSR);
        cpu.WriteData(MCUSR, 0x0F);              // writing ones sets nothing
        var ones = cpu.ReadData(MCUSR);
        cpu.WriteData(MCUSR, 0x0E);              // PORF only by writing a zero to it
        var porfCleared = cpu.ReadData(MCUSR);
        cpu.WriteData(MCUSR, 0);
        cpu.Pc = 0x20;
        cpu.WriteData(WDTCR, WDE);               // reset mode, 16 ms
        Advance(cpu, Wdt16Ms + 2);
        var watchdog = cpu.ReadData(MCUSR);
        sim.Watchdog.PowerOnReset();
        Assert.Multiple(() =>
        {
            Assert.That(powerOn, Is.EqualTo(0x01), "power-on: PORF");
            Assert.That(external, Is.EqualTo(0x03), "external reset: EXTRF, PORF kept");
            Assert.That(brownOut, Is.EqualTo(0x07), "brown-out reset: BORF");
            Assert.That(ones, Is.EqualTo(0x07), "a one written sets nothing and clears nothing");
            Assert.That(porfCleared, Is.EqualTo(0x06), "PORF cleared by writing zero to it");
            Assert.That(watchdog, Is.EqualTo(WDRF), "watchdog reset: WDRF");
            Assert.That(cpu.ReadData(MCUSR), Is.EqualTo(0x01), "a power-on reset clears WDRF, BORF and EXTRF");
        });
    }

    [Test(Description = "8.1: \"The I/O ports of the AVR are immediately reset to their initial state when a reset source goes " +
                        "active\"; 10.2.6: \"the pull-up will be disabled during reset\"")]
    public void ResetReleasesThePortsAtOnce()
    {
        var sim = Idle();
        var cpu = sim.Cpu;
        cpu.WriteData(DDRB, 0x02);
        cpu.WriteData(PORTB, 0x03);              // PB1 high output, PB0 pulled up
        var before = (sim.PortB.GetPinState(0), sim.PortB.GetPinState(1));
        cpu.Reset();                             // the hold of the time-out begins
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo((PinState.InputPullup, PinState.High)));
            Assert.That(sim.PortB.GetPinState(0), Is.EqualTo(PinState.Input), "pull-up off in reset");
            Assert.That(sim.PortB.GetPinState(1), Is.EqualTo(PinState.Input), "output released in reset");
        });
    }

    [TestCase(0), TestCase(1), TestCase(2), TestCase(3), TestCase(4), TestCase(5), TestCase(6), TestCase(7), TestCase(8), TestCase(9)]
    [Description("8.4 Figure 8-7 OSC/2K to OSC/1024K; Table 8-2: WDP3:0 = 0000 to 1001 give 2K to 1024K cycles of the 128 kHz " +
                 "oscillator; 8.5.2 WDTIF: \"This bit is set when a time-out occurs in the Watchdog Timer and the Watchdog Timer " +
                 "is configured for interrupt\"")]
    public void WatchdogTimeOutFollowsTable8_2(int wdp)
    {
        var cpu = Idle().Cpu;
        cpu.WriteData(WDTCR, WDCE | WDE);         // changing WDP takes the timed sequence (8.4)
        cpu.WriteData(WDTCR, (byte)(WDTIE | ((wdp & 8) << 2) | (wdp & 7)));
        var period = Wdt16Ms << wdp;
        Advance(cpu, period - 1);
        var before = cpu.ReadData(WDTCR) & WDTIF;
        Advance(cpu, 1);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero);
            Assert.That(cpu.ReadData(WDTCR) & WDTIF, Is.EqualTo(WDTIF), $"{2 << wdp}K oscillator cycles");
        });
    }

    [Test(Description = "Table 8-1: WDE = 0, WDTIE = 0 \"Stopped\", no action; WDE = 0, WDTIE = 1 \"Interrupt Mode\", interrupt " +
                        "(8.5.2: \"If WDE is cleared in combination with this setting, the Watchdog Timer is in Interrupt Mode\"); " +
                        "WDE = 1, WDTIE = 0 \"System Reset Mode\", reset")]
    public void Table8_1Modes()
    {
        var stopped = Idle().Cpu;
        Advance(stopped, 20 * Wdt16Ms);
        var interrupt = Idle().Cpu;
        interrupt.WriteData(MCUSR, 0);
        interrupt.WriteData(WDTCR, WDTIE);
        Advance(interrupt, 3 * Wdt16Ms + 2);
        var reset = Idle().Cpu;
        reset.WriteData(MCUSR, 0);
        reset.WriteData(WDTCR, WDE);
        Advance(reset, Wdt16Ms - 1);
        var resetBefore = reset.ReadData(MCUSR);
        Advance(reset, 1);
        Assert.Multiple(() =>
        {
            Assert.That(stopped.ReadData(WDTCR) & WDTIF, Is.Zero, "stopped: no flag");
            Assert.That(stopped.ReadData(MCUSR), Is.EqualTo(0x01), "stopped: no reset");
            Assert.That(interrupt.ReadData(WDTCR), Is.EqualTo(WDTIF | WDTIE), "interrupt mode: the flag");
            Assert.That(interrupt.ReadData(MCUSR), Is.Zero, "interrupt mode: no reset");
            Assert.That(resetBefore, Is.Zero);
            Assert.That(reset.ReadData(MCUSR), Is.EqualTo(WDRF), "system reset mode: reset at the time-out");
        });
    }

    [Test(Description = "8.5.2 WDTIF: \"WDTIF is cleared by hardware when executing the corresponding interrupt handling vector. " +
                        "Alternatively, WDTIF is cleared by writing a logic one to the flag.\"")]
    public void WdtifClearsByWritingOne()
    {
        var cpu = Idle().Cpu;
        cpu.WriteData(WDTCR, WDTIE);
        Advance(cpu, Wdt16Ms + 1);
        var set = cpu.ReadData(WDTCR);
        cpu.WriteData(WDTCR, WDTIE);             // a zero keeps it
        var kept = cpu.ReadData(WDTCR);
        cpu.WriteData(WDTCR, WDTIF | WDTIE);
        Assert.Multiple(() =>
        {
            Assert.That(set, Is.EqualTo(WDTIF | WDTIE));
            Assert.That(kept, Is.EqualTo(WDTIF | WDTIE));
            Assert.That(cpu.ReadData(WDTCR), Is.EqualTo(WDTIE));
        });
    }

    [Test(Description = "8.4: \"In Interrupt mode, the WDT gives an interrupt when the timer expires. This interrupt can be used to " +
                        "wake the device from sleep-modes\"; Table 9-1: WDT is vector 9 at 0x0008; 8.5.2: WDTIF \"is cleared by " +
                        "hardware when executing the corresponding interrupt handling vector\"")]
    public void WatchdogInterruptWakesFromPowerDown()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
                rjmp main
            .org 0x10
                rjmp wdt
            main:
                ldi r16, 0x40
                out 0x21, r16       ; WDTCR: WDTIE
                ldi r16, 0x30
                out 0x35, r16       ; MCUCR: SE, power-down
                sei
                sleep
                in r21, 0x21
                break
            wdt:
                ldi r20, 1
                reti
            """);
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo(1), "the WDT vector ran");
            Assert.That(sim.Data[21], Is.EqualTo(WDTIE), "the vector cleared WDTIF");
            Assert.That(sim.Cpu.Cycles, Is.GreaterThanOrEqualTo((ulong)Wdt16Ms));
        });
    }

    [Test(Description = "8.5.2 WDTIE: \"If WDE is set, the Watchdog Timer is in Interrupt and System Reset Mode. The first time-out " +
                        "in the Watchdog Timer will set WDTIF. Executing the corresponding interrupt vector will clear WDTIE and WDTIF " +
                        "automatically by hardware (the Watchdog goes to System Reset Mode).\" Table 8-1: \"Interrupt, then go to " +
                        "System Reset Mode\"")]
    public void InterruptAndResetModeVectorClearsWdtieThenResets()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
                rjmp main
            .org 0x10
                rjmp wdt
            main:
                ldi r16, 0x48
                out 0x21, r16       ; WDTCR: WDTIE, WDE
                sei
            loop:
                rjmp loop
            wdt:
                inc r20
                in r21, 0x34
                reti
            """);
        sim.Cpu.WriteData(MCUSR, 0);
        sim.RunCycles(Wdt16Ms + 200);
        var afterFirst = (sim.Data[20], sim.Cpu.ReadData(WDTCR), sim.Cpu.ReadData(MCUSR));
        sim.RunCycles(Wdt16Ms);
        Assert.Multiple(() =>
        {
            Assert.That(afterFirst.Item1, Is.EqualTo(1), "the first time-out interrupts");
            Assert.That(afterFirst.Item2 & (WDTIF | WDTIE | WDE), Is.EqualTo(WDE), "the vector cleared WDTIE and WDTIF");
            Assert.That(afterFirst.Item3, Is.Zero, "no reset at the first time-out");
            Assert.That(sim.Cpu.ReadData(MCUSR), Is.EqualTo(WDRF), "the next time-out resets");
        });
    }

    [Test(Description = "8.5.2 WDTIE: \"To stay in Interrupt and System Reset Mode, WDTIE must be set after each interrupt ... If " +
                        "the interrupt is not executed before the next time-out, a System Reset will be applied.\"")]
    public void InterruptAndResetModeWithoutTheVectorResetsAtTheNextTimeOut()
    {
        var cpu = Idle().Cpu;                    // I clear: the vector never runs
        cpu.WriteData(MCUSR, 0);
        cpu.WriteData(WDTCR, WDE | WDTIE);
        Advance(cpu, Wdt16Ms + 1);
        var first = (cpu.ReadData(WDTCR), cpu.ReadData(MCUSR));
        Advance(cpu, Wdt16Ms);
        Assert.Multiple(() =>
        {
            Assert.That(first.Item1, Is.EqualTo(WDTIF | WDTIE | WDE), "first time-out: WDTIF, WDTIE still set");
            Assert.That(first.Item2, Is.Zero);
            Assert.That(cpu.ReadData(MCUSR), Is.EqualTo(WDRF), "second time-out without the vector: reset");
        });
    }

    [Test(Description = "8.4: \"it is required that the system uses the WDR - Watchdog Timer Reset - instruction to restart the " +
                        "counter before the time-out value is reached\": a write of WDTCR that leaves the watchdog running (setting " +
                        "WDTIE again, as 8.5.2 asks after each interrupt) does not restart it")]
    public void WdtcrWriteDoesNotRestartTheCount()
    {
        var cpu = Idle().Cpu;
        cpu.WriteData(MCUSR, 0);
        cpu.WriteData(WDTCR, WDE);
        Advance(cpu, Wdt16Ms / 2);
        cpu.WriteData(WDTCR, WDE | WDTIE);
        Advance(cpu, Wdt16Ms / 2 - 1);
        var before = cpu.ReadData(WDTCR) & WDTIF;
        Advance(cpu, 1);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero);
            Assert.That(cpu.ReadData(WDTCR) & WDTIF, Is.EqualTo(WDTIF), "16 ms after the write that started it");
        });
    }

    [Test(Description = "8.4: WDR restarts the counter")]
    public void WdrRestartsTheCount()
    {
        var sim = new ATtiny13Simulation();
        // 10 + 3 * 255 * 256 cycles of delay (about 196,000) before the WDR, with a 32K-cycle (250 ms) time-out
        sim.WithAsm("""
                ldi r16, 0x18
                out 0x21, r16       ; WDTCR: WDCE, WDE
                ldi r16, 0x44
                out 0x21, r16       ; WDTCR: WDTIE, WDP2 (32K cycles)
                ldi r17, 0
                ldi r18, 0
            delay:
                dec r17
                brne delay
                dec r18
                brne delay
                wdr
                break
            """);
        sim.RunToBreak(1_000_000);
        var wdrAt = sim.Cpu.Cycles;
        var cpu = sim.Cpu;
        cpu.Pc = 0x20;
        var period = Wdt16Ms << 4;
        Assert.That(wdrAt, Is.LessThan((ulong)period));
        Advance(cpu, (int)((ulong)period - (cpu.Cycles - wdrAt)) - 2);
        var before = cpu.ReadData(WDTCR) & WDTIF;
        Advance(cpu, 4);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero, "no time-out one period after the start: the WDR restarted it");
            Assert.That(cpu.ReadData(WDTCR) & WDTIF, Is.EqualTo(WDTIF), "time-out one period after the WDR");
        });
    }

    [Test(Description = "8.4: \"The Watchdog Timer should be reset before any change of the WDP bits, since a change in the WDP bits " +
                        "can result in a time-out when switching to a shorter time-out period.\"")]
    public void SwitchingToAShorterPeriodTimesOut()
    {
        var cpu = Idle().Cpu;
        cpu.WriteData(WDTCR, WDCE | WDE);
        cpu.WriteData(WDTCR, WDTIE | 0x06);      // 128K cycles, 1 s
        Advance(cpu, 4 * Wdt16Ms);               // 64 ms gone
        cpu.WriteData(WDTCR, WDCE | WDE | WDTIE | 0x06);
        cpu.WriteData(WDTCR, WDTIE);             // 16 ms, within the four cycles
        Advance(cpu, 2);
        Assert.That(cpu.ReadData(WDTCR) & WDTIF, Is.EqualTo(WDTIF), "the count is past the new time-out");
    }

    [Test(Description = "8.5.2 WDE: \"WDE is overridden by WDRF in MCUSR. This means that WDE is always set when WDRF is set. To " +
                        "clear WDE, WDRF must be cleared first.\"")]
    public void WdrfOverridesWde()
    {
        var cpu = Idle().Cpu;
        cpu.WriteData(MCUSR, 0);
        cpu.WriteData(WDTCR, WDE);
        Advance(cpu, Wdt16Ms + 2);               // watchdog reset: WDRF
        cpu.Pc = 0x20;
        var afterReset = cpu.ReadData(WDTCR);
        cpu.WriteData(WDTCR, WDCE | WDE);
        cpu.WriteData(WDTCR, 0);
        var whileWdrf = cpu.ReadData(WDTCR) & WDE;
        cpu.WriteData(MCUSR, 0);
        cpu.WriteData(WDTCR, WDCE | WDE);
        cpu.WriteData(WDTCR, 0);
        Assert.Multiple(() =>
        {
            Assert.That(afterReset & WDE, Is.EqualTo(WDE), "WDE set after the watchdog reset");
            Assert.That(whileWdrf, Is.EqualTo(WDE), "cannot be cleared while WDRF is set");
            Assert.That(cpu.ReadData(WDTCR) & WDE, Is.Zero, "cleared once WDRF is");
        });
    }

    [Test(Description = "8.4: \"Within the next four clock cycles, write the WDE and Watchdog prescaler bits (WDP) as desired, but " +
                        "with the WDCE bit cleared\"; a write in the fourth cycle after the first is taken, one in the fifth is not " +
                        "(docs/compat/index.md, one count for every timed sequence)")]
    [TestCase(3, true), TestCase(4, false)]
    public void WatchdogTimedSequenceWindow(int nops, bool taken)
    {
        var sim = new ATtiny13Simulation();
        sim.Cpu.WriteData(MCUSR, 0);
        sim.Cpu.WriteData(WDTCR, WDE);
        // The second OUT runs in cycle 1 + nops after the first
        sim.WithAsm($"""
                ldi r16, 0x18
                ldi r17, 0x00
                out 0x21, r16
                {string.Concat(Enumerable.Repeat("nop\n", nops))}
                out 0x21, r17
                break
            """);
        sim.RunToBreak();
        Assert.That(sim.Cpu.ReadData(WDTCR) & WDE, Is.EqualTo(taken ? 0 : WDE));
    }

    // ── 9 Interrupts ────────────────────────────────────────────────────────

    [TestCase(1, "INT0"), TestCase(2, "PCINT0"), TestCase(3, "TIM0_OVF"), TestCase(4, "EE_RDY"), TestCase(5, "ANA_COMP"),
     TestCase(6, "TIM0_COMPA"), TestCase(7, "TIM0_COMPB"), TestCase(8, "WDT"), TestCase(9, "ADC")]
    [Description("9.1 Table 9-1: vector 2 0x0001 INT0, 3 0x0002 PCINT0, 4 0x0003 TIM0_OVF, 5 0x0004 EE_RDY, 6 0x0005 ANA_COMP, " +
                 "7 0x0006 TIM0_COMPA, 8 0x0007 TIM0_COMPB, 9 0x0008 WDT, 10 0x0009 ADC, with the RJMP table of 9.1")]
    public void EachSourceRunsItsVector(int address, string source)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
                rjmp main
                rjmp h1
                rjmp h2
                rjmp h3
                rjmp h4
                rjmp h5
                rjmp h6
                rjmp h7
                rjmp h8
                rjmp h9
            h1: ldi r20, 1
                break
            h2: ldi r20, 2
                break
            h3: ldi r20, 3
                break
            h4: ldi r20, 4
                break
            h5: ldi r20, 5
                break
            h6: ldi r20, 6
                break
            h7: ldi r20, 7
                break
            h8: ldi r20, 8
                break
            h9: ldi r20, 9
                break
            main:
                sei
            loop:
                rjmp loop
            """);
        sim.RunCycles(20);
        var cpu = sim.Cpu;
        switch (source)
        {
            case "INT0": cpu.WriteData(MCUCR, 0x03); cpu.WriteData(GIMSK, 0x40); sim.PortB.SetPinValue(1, true); break;
            case "PCINT0": cpu.WriteData(PCMSK, 0x01); cpu.WriteData(GIMSK, 0x20); sim.PortB.SetPinValue(0, true); break;
            case "TIM0_OVF": cpu.WriteData(TIMSK0, 0x02); cpu.WriteData(TCCR0B, 0x01); break;
            case "EE_RDY": cpu.WriteData(EECR, 0x08); break;
            case "ANA_COMP": cpu.WriteData(ACSR, 0x08); sim.Comparator.Ain0Volts = 2.0; break;
            case "TIM0_COMPA": cpu.WriteData(OCR0A, 10); cpu.WriteData(TIMSK0, 0x04); cpu.WriteData(TCCR0B, 0x01); break;
            case "TIM0_COMPB": cpu.WriteData(OCR0B, 10); cpu.WriteData(TIMSK0, 0x08); cpu.WriteData(TCCR0B, 0x01); break;
            case "WDT": cpu.WriteData(WDTCR, WDTIE); break;
            case "ADC": cpu.WriteData(ADCSRA, 0xC8); break;
        }
        sim.RunToBreak(1_000_000);
        Assert.That(sim.Data[20], Is.EqualTo(address), source);
    }

    [Test(Description = "9.1 Table 9-1: vector 1, program address 0x0000, RESET")]
    public void ResetStartsAtZero()
    {
        var sim = Idle();
        sim.Reset();
        Assert.That(sim.Cpu.Pc, Is.Zero);
    }

    [TestCase(0, false, false), TestCase(1, true, true), TestCase(2, false, true), TestCase(3, true, false)]
    [Description("9.3.1 Table 9-2: ISC01:00 in MCUCR bits 1:0; 00 low level, 01 any logical change, 10 falling edge, 11 rising edge; " +
                 "9.3.3 INTF0: \"When an edge or logic change on the INT0 pin triggers an interrupt request, INTF0 becomes set\", " +
                 "\"always cleared when INT0 is configured as a level interrupt\"")]
    public void Int0SenseControl(int isc, bool onRise, bool onFall)
    {
        var sim = Idle();
        var cpu = sim.Cpu;
        cpu.WriteData(MCUCR, (byte)isc);
        sim.PortB.SetPinValue(1, true);
        sim.RunCycles(4);
        var rise = cpu.ReadData(GIFR) & 0x40;
        cpu.WriteData(GIFR, 0x40);
        sim.PortB.SetPinValue(1, false);
        sim.RunCycles(4);
        var fall = cpu.ReadData(GIFR) & 0x40;
        Assert.Multiple(() =>
        {
            Assert.That(rise != 0, Is.EqualTo(onRise), "rising edge");
            Assert.That(fall != 0, Is.EqualTo(onFall), "falling edge");
        });
    }

    [Test(Description = "9.3.1: \"If edge or toggle interrupt is selected, pulses that last longer than one clock period will generate " +
                        "an interrupt.\"")]
    public void Int0TwoCyclePulseSetsTheFlag()
    {
        var sim = Idle();
        sim.Cpu.WriteData(MCUCR, 0x03);
        sim.PortB.SetPinValue(1, true);
        sim.RunCycles(2);
        sim.PortB.SetPinValue(1, false);
        sim.RunCycles(4);
        Assert.That(sim.Cpu.ReadData(GIFR) & 0x40, Is.EqualTo(0x40));
    }

    [Test(Description = "9.2: \"When the INT0 interrupt is enabled and is configured as level triggered, the interrupt will trigger as " +
                        "long as the pin is held low\"; 9.3.1: \"the low level must be held until the completion of the currently " +
                        "executing instruction to generate an interrupt\"")]
    public void Int0LowLevelTriggersAsLongAsLow()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
                rjmp main
                rjmp int0
            main:
                sei
            loop:
                rjmp loop
            int0:
                inc r20
                reti
            """);
        sim.PortB.SetPinValue(1, true);
        sim.RunCycles(10);
        sim.Cpu.WriteData(GIMSK, 0x40);          // ISC01:00 = 00, low level
        sim.PortB.SetPinValue(1, false);
        sim.RunCycles(200);
        var whileLow = sim.Data[20];
        sim.PortB.SetPinValue(1, true);
        sim.RunCycles(20);
        var released = sim.Data[20];
        sim.RunCycles(200);
        Assert.Multiple(() =>
        {
            Assert.That(whileLow, Is.GreaterThan(5), "served again and again while low");
            Assert.That(sim.Data[20], Is.EqualTo(released), "no more once high");
            Assert.That(sim.Cpu.ReadData(GIFR) & 0x40, Is.Zero, "no flag in level mode");
        });
    }

    [TestCase(0), TestCase(1), TestCase(2), TestCase(3), TestCase(4), TestCase(5)]
    [Description("9.2: \"The External Interrupts are triggered by the INT0 pin or any of the PCINT[5:0] pins. Observe that, if " +
                 "enabled, the interrupts will trigger even if the INT0 or PCINT[5:0] pins are configured as outputs.\" 9.3.4: " +
                 "\"If PCINT[5:0] is set and the PCIE bit in GIMSK is set, pin change interrupt is enabled on the corresponding I/O " +
                 "pin\" (PB5 with RSTDISBL programmed, Table 10-4)")]
    public void EachPcintPinDrivenAsOutputSetsPcif(int pin)
    {
        var sim = Idle();
        sim.SelfProgramming.HighFuse = 0xFE;     // RSTDISBL: PB5 is an I/O pin
        var cpu = sim.Cpu;
        cpu.WriteData(DDRB, 0x3F);
        cpu.WriteData(PCMSK, (byte)(1 << pin));
        cpu.WriteData(GIMSK, 0x20);
        sim.RunCycles(4);
        var quiet = cpu.ReadData(GIFR);
        cpu.WriteData(PORTB, (byte)(1 << pin));
        sim.RunCycles(4);
        var flag = cpu.ReadData(GIFR) & 0x20;
        cpu.WriteData(GIFR, 0x20);
        cpu.WriteData(PCMSK, (byte)(0x3F & ~(1 << pin)));
        cpu.WriteData(PORTB, 0);
        sim.RunCycles(4);
        Assert.Multiple(() =>
        {
            Assert.That(quiet, Is.Zero);
            Assert.That(flag, Is.EqualTo(0x20), "the output's change sets PCIF");
            Assert.That(cpu.ReadData(GIFR) & 0x20, Is.Zero, "a pin whose PCINT bit is clear sets nothing");
        });
    }

    [Test(Description = "9.2: \"Note that recognition of falling or rising edge interrupts on INT0 requires the presence of an I/O " +
                        "clock\"; 9.2.1: \"The I/O clock is halted in all sleep modes except Idle mode.\" An INT0 edge in power-down is " +
                        "not seen; the pin change of the same pin wakes the chip")]
    public void Int0EdgeInPowerDownIsNotSeen()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
                rjmp main
                rjmp int0
                rjmp pcint
            .org 0x10
                rjmp wdt
            main:
                ldi r16, 0x03
                out 0x35, r16       ; MCUCR: rising edge
                ldi r16, 0x40
                out 0x3B, r16       ; GIMSK: INT0
                out 0x21, r16       ; WDTCR: WDTIE, the way out
                ldi r16, 0x33
                out 0x35, r16       ; MCUCR: SE, power-down, rising edge
                sei
                sleep
                in r22, 0x3A
                break
            int0:
                inc r20
                reti
            pcint:
                inc r21
                reti
            wdt:
                reti
            """);
        sim.RunCycles(200);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        sim.PortB.SetPinValue(1, true);
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.Zero, "no INT0 interrupt");
            Assert.That(sim.Data[22] & 0x40, Is.Zero, "no INTF0");
            Assert.That(sim.Cpu.Cycles, Is.GreaterThanOrEqualTo((ulong)Wdt16Ms), "the watchdog woke it");
        });
    }

    // ── 10 I/O Ports ────────────────────────────────────────────────────────

    [Test(Description = "10.1: \"Each port pin's alternate function does not affect the other pins\"; Table 10-5 PB0 PVOE OC0A Enable, " +
                        "PVOV OC0A, PB1 PVOE OC0B Enable, PVOV OC0B, DDOE 0 (DDRB keeps the direction)")]
    public void CompareOutputsDriveOnlyTheirPins()
    {
        var sim = Idle();
        var cpu = sim.Cpu;
        cpu.WriteData(DDRB, 0x1D);               // PB0, PB2, PB3, PB4 outputs; PB1 input
        cpu.WriteData(PORTB, 0x14);              // PB2, PB4 high, PB3 low
        cpu.WriteData(OCR0A, 9);
        cpu.WriteData(OCR0B, 9);
        cpu.WriteData(TCCR0A, 0x52);             // COM0A0, COM0B0 toggle; WGM01 CTC
        cpu.WriteData(TCCR0B, 0x01);
        var states = new HashSet<PinState>();
        for (var i = 0; i < 6; i++)
        {
            sim.RunCycles(10);
            states.Add(sim.PortB.GetPinState(0));
            Assert.That(sim.PortB.GetPinState(1), Is.EqualTo(PinState.Input), "PB1: OC0B does not set the direction");
            Assert.That(sim.PortB.GetPinState(2), Is.EqualTo(PinState.High));
            Assert.That(sim.PortB.GetPinState(3), Is.EqualTo(PinState.Low));
            Assert.That(sim.PortB.GetPinState(4), Is.EqualTo(PinState.High));
        }
        cpu.WriteData(DDRB, 0x1F);
        var pb1 = new HashSet<PinState>();
        for (var i = 0; i < 6; i++) { sim.RunCycles(10); pb1.Add(sim.PortB.GetPinState(1)); }
        Assert.Multiple(() =>
        {
            Assert.That(states, Is.EquivalentTo(new[] { PinState.High, PinState.Low }), "OC0A toggles PB0");
            Assert.That(pb1, Is.EquivalentTo(new[] { PinState.High, PinState.Low }), "OC0B toggles PB1 once it is an output");
        });
    }

    [Test(Description = "Table 10-3 PB2: \"T0: Timer/Counter0 Clock Source\"; Table 10-5 PB2 DI \"T0/PCINT2 Input\"")]
    public void T0OnPb2ClocksTimer0()
    {
        var sim = Idle();
        sim.Cpu.WriteData(TCCR0B, 0x07);         // external clock on T0, rising edge
        sim.RunCycles(10);
        for (var i = 0; i < 3; i++)
        {
            sim.PortB.SetPinValue(2, true);
            sim.RunCycles(5);
            sim.PortB.SetPinValue(2, false);
            sim.RunCycles(5);
        }
        Assert.That(sim.Cpu.ReadData(TCNT0), Is.EqualTo(3));
    }

    [Test(Description = "Table 10-4 PB3/ADC3/CLKI/PCINT3: every override 0, so an external clock (CKSEL = 00) leaves PB3 to the port")]
    public void ExternalClockLeavesPb3ToThePort()
    {
        var sim = Idle();
        sim.SelfProgramming.LowFuse = 0x78;      // CKSEL = 00
        sim.Cpu.WriteData(DDRB, 0x08);
        sim.Cpu.WriteData(PORTB, 0x08);
        sim.RunCycles(2);
        Assert.Multiple(() =>
        {
            Assert.That(sim.PortB.GetPinState(3), Is.EqualTo(PinState.High));
            Assert.That(sim.Cpu.ReadData(PINB) & 0x08, Is.EqualTo(0x08));
        });
    }

    [Test(Description = "Table 10-4 PB5: with RSTDISBL programmed every override is 0 but DIEOE's PCINT5 and ADC0D terms: PB5 is an " +
                        "I/O pin. Unprogrammed, it is RESET (Table 10-3) and the port reads 0 there")]
    public void Pb5IsAPortPinOnlyWithRstdisbl()
    {
        var sim = Idle();
        var cpu = sim.Cpu;
        cpu.WriteData(DDRB, 0x20);
        cpu.WriteData(PORTB, 0x20);
        sim.RunCycles(2);
        var asReset = (sim.PortB.GetPinState(5), cpu.ReadData(PINB) & 0x20);
        sim.SelfProgramming.HighFuse = 0xFE;
        cpu.WriteData(PORTB, 0x20);
        sim.RunCycles(2);
        Assert.Multiple(() =>
        {
            Assert.That(asReset.Item1, Is.Not.EqualTo(PinState.High), "RESET: not driven by the port");
            Assert.That(asReset.Item2, Is.Zero, "RESET: PINB5 reads 0");
            Assert.That(sim.PortB.GetPinState(5), Is.EqualTo(PinState.High), "I/O pin");
            Assert.That(cpu.ReadData(PINB) & 0x20, Is.EqualTo(0x20));
        });
    }

    [TestCase(0), TestCase(1), TestCase(2), TestCase(3), TestCase(4), TestCase(5)]
    [Description("13.2.3/14.12.5 DIDR0: \"When this bit is written logic one, the digital input buffer on the corresponding ... pin " +
                 "is disabled\", bit n is PBn (AIN0D PB0, AIN1D PB1, ADC1D PB2, ADC3D PB3, ADC2D PB4, ADC0D PB5); Tables 10-4/10-5 " +
                 "DIEOE: \"PCINTn \u2022 PCIE + ADCnD\": an enabled pin change keeps the input")]
    public void Didr0DisablesItsPinUnlessThePinChangeIsEnabled(int pin)
    {
        var sim = Idle();
        sim.SelfProgramming.HighFuse = 0xFE;     // RSTDISBL: PB5 is an I/O pin
        var cpu = sim.Cpu;
        var bit = (byte)(1 << pin);
        sim.PortB.SetPinValue((byte)pin, true);
        sim.RunCycles(2);
        var enabled = cpu.ReadData(PINB) & bit;
        cpu.WriteData(DIDR0, bit);
        sim.RunCycles(2);
        var disabled = cpu.ReadData(PINB) & bit;
        cpu.WriteData(PCMSK, bit);
        cpu.WriteData(GIMSK, 0x20);
        sim.RunCycles(2);
        Assert.Multiple(() =>
        {
            Assert.That(enabled, Is.EqualTo(bit));
            Assert.That(disabled, Is.Zero, "DIDR0 disables the input");
            Assert.That(cpu.ReadData(PINB) & bit, Is.EqualTo(bit), "PCINTn and PCIE keep it");
        });
    }

    const string PowerDownWithWatchdog = """
            rjmp main
            rjmp int0
            rjmp pcint
        .org 0x10
            rjmp wdt
        main:
            ldi r16, 0x40
            out 0x21, r16       ; WDTCR: WDTIE, the way out
            in r16, 0x35
            ori r16, 0x30
            out 0x35, r16       ; MCUCR: SE, power-down
            sei
            sleep
            in r22, 0x3A
            break
        done:
            rjmp done           ; a run past BREAK must not fall into a handler and RETI from RAMEND
        int0:
            inc r20
            reti
        pcint:
            inc r21
            reti
        wdt:
            reti
        """;

    [TestCase(false), TestCase(true)]
    [Description("10.2.5: \"The signal denoted SLEEP in the figure, is set by the MCU Sleep Controller in Power-down mode ... SLEEP is " +
                 "overridden for port pins enabled as external interrupt pins. If the external interrupt request is not enabled, " +
                 "SLEEP is active also for these pins.\" Table 10-4 DIEOE PCINT3 \u2022 PCIE: with PCIE clear PB3 is clamped, an " +
                 "edge in the sleep is not seen, and the clamp's release under a high pin is a change (docs/peripherals/power.md)")]
    public void PinChangePinWithItsInterruptOffIsClamped(bool highAtTheEnd)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(PowerDownWithWatchdog);
        sim.Cpu.WriteData(PCMSK, 0x08);          // PCINT3, PCIE clear
        sim.RunCycles(200);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        sim.PortB.SetPinValue(3, true);
        sim.RunCycles(100);
        if (!highAtTheEnd) sim.PortB.SetPinValue(3, false);
        sim.RunToBreak(1_000_000);
        Assert.That(sim.Data[22] & 0x20, Is.EqualTo(highAtTheEnd ? 0x20 : 0));
    }

    [Test(Description = "10.2.5: SLEEP \"is overridden for port pins enabled as external interrupt pins\"; 9.2: \"Pin change " +
                        "interrupts on PCINT[5:0] are detected asynchronously\": with PCIE set the pin wakes the chip from power-down")]
    public void EnabledPinChangeWakesFromPowerDown()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(PowerDownWithWatchdog);
        sim.Cpu.WriteData(PCMSK, 0x08);
        sim.Cpu.WriteData(GIMSK, 0x20);
        sim.RunCycles(200);
        sim.PortB.SetPinValue(3, true);
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[21], Is.EqualTo(1), "PCINT0 vector");
            Assert.That(sim.Cpu.Cycles, Is.LessThan((ulong)Wdt16Ms), "before the watchdog");
        });
    }

    [Test(Description = "10.2.5: SLEEP is overridden for an enabled external interrupt pin; 9.2.1: \"A low level interrupt on INT0 is " +
                        "detected asynchronously. This implies that this interrupt can be used for waking the part also from sleep " +
                        "modes other than Idle mode.\"")]
    public void EnabledInt0LowLevelWakesFromPowerDown()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(PowerDownWithWatchdog);
        sim.PortB.SetPinValue(1, true);
        sim.Cpu.WriteData(GIMSK, 0x40);          // INT0, low level
        sim.RunCycles(200);
        sim.PortB.SetPinValue(1, false);
        sim.RunCycles(100);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.IsSleeping, Is.False);
            Assert.That(sim.Data[20], Is.GreaterThan(0), "INT0 vector");
        });
    }

    // ── 16 Self-Programming the Flash ───────────────────────────────────────

    const string LoadOne = """
            ldi r17, 0x01       ; SELFPRGEN alone: buffer load
            out 0x37, r17
            spm
        """;
    const string EraseWrite = """
            ldi r17, 0x03       ; PGERS
            out 0x37, r17
            spm
            ldi r17, 0x05       ; PGWRT
            out 0x37, r17
            spm
        """;

    static ATtiny13Simulation Programmer(string asm)
    {
        var sim = new ATtiny13Simulation();
        sim.SelfProgramming.HighFuse = 0xEF;     // SELFPRGEN programmed
        sim.WithAsm(asm);
        return sim;
    }

    [Test(Description = "16.2: \"Note that it is not possible to write more than one time to each address without erasing the temporary " +
                        "buffer.\"; 16.9.1 SELFPRGEN: \"The LSB of the Z-pointer is ignored\" (Z = 0x201 loads word 0x100)")]
    public void SecondLoadOfAWordIsIgnored()
    {
        var sim = Programmer($"""
                ldi r30, 0x01
                ldi r31, 0x02
                ldi r16, 0x11
                mov r0, r16
                ldi r16, 0x22
                mov r1, r16
            {LoadOne}
                ldi r16, 0x33
                mov r0, r16
                mov r1, r16
            {LoadOne}
            {EraseWrite}
                break
            """);
        sim.RunToBreak();
        Assert.That(sim.Cpu.ProgramMemory[0x100], Is.EqualTo(0x2211));
    }

    [Test(Description = "16.9.1 CTPB: \"If the CTPB bit is written while filling the temporary page buffer, the temporary page buffer " +
                        "will be cleared and the data will be lost\" (CTPB with SELFPRGEN, 10001)")]
    public void CtpbClearsTheBuffer()
    {
        var sim = Programmer($"""
                ldi r30, 0x00
                ldi r31, 0x02
                ldi r16, 0x11
                mov r0, r16
                mov r1, r16
            {LoadOne}
                ldi r17, 0x11       ; CTPB, SELFPRGEN
                out 0x37, r17
                spm
                ldi r30, 0x02
                ldi r16, 0x33
                mov r0, r16
                mov r1, r16
            {LoadOne}
                ldi r30, 0x00
            {EraseWrite}
                break
            """);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ProgramMemory[0x100], Is.EqualTo(0xFFFF), "lost");
            Assert.That(sim.Cpu.ProgramMemory[0x101], Is.EqualTo(0x3333), "loaded after the clear");
        });
    }

    [Test(Description = "16.2: \"If the EEPROM is written in the middle of an SPM Page Load operation, all data loaded will be lost.\"")]
    public void EepromWriteLosesTheLoadedData()
    {
        var sim = Programmer($"""
                ldi r30, 0x00
                ldi r31, 0x02
                ldi r16, 0x11
                mov r0, r16
                mov r1, r16
            {LoadOne}
                ldi r16, 5
                out 0x1E, r16       ; EEARL
                out 0x1D, r16       ; EEDR
                sbi 0x1C, 2         ; EEMPE
                sbi 0x1C, 1         ; EEPE
            wait:
                sbic 0x1C, 1
                rjmp wait
                ldi r30, 0x02
                ldi r16, 0x33
                mov r0, r16
                mov r1, r16
            {LoadOne}
                ldi r30, 0x00
            {EraseWrite}
                break
            """);
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ProgramMemory[0x100], Is.EqualTo(0xFFFF), "lost");
            Assert.That(sim.Cpu.ProgramMemory[0x101], Is.EqualTo(0x3333));
        });
    }

    [Test(Description = "16.2: the temporary buffer \"is also erased after a system reset\"")]
    public void ResetErasesTheBuffer()
    {
        var sim = Programmer($"""
                ldi r30, 0x00
                ldi r31, 0x02
                ldi r16, 0x11
                mov r0, r16
                mov r1, r16
            {LoadOne}
                break
            .org 0x100
                ldi r30, 0x00
                ldi r31, 0x02
            {EraseWrite}
                break
            """);
        sim.RunToBreak();
        sim.Reset();
        sim.Cpu.Pc = 0x80;
        sim.RunToBreak();
        Assert.That(sim.Cpu.ProgramMemory[0x100], Is.EqualTo(0xFFFF));
    }

    [Test(Description = "16.1: \"The page address must be written to PCPAGE in the Z-register. Other bits in the Z-pointer will be " +
                        "ignored\"; 17.5 Table 17-5: 16-word pages, PCWORD PC[3:0]; 16.2: \"The temporary buffer will auto-erase after " +
                        "a Page Write operation\"")]
    public void PageEraseTakesTheWholeSixteenWordPage()
    {
        var sim = Programmer("""
                ldi r30, 0x0A
                ldi r31, 0x02       ; word 0x105, inside page 0x100
                ldi r17, 0x03
                out 0x37, r17
                spm
                ldi r30, 0x00
                ldi r17, 0x05       ; a page write of the erased buffer
                out 0x37, r17
                spm
                break
            """);
        for (var w = 0xF0; w < 0x120; w++) sim.Cpu.ProgramMemory[w] = 0x1234;
        sim.RunToBreak();
        var flash = sim.Cpu.ProgramMemory;
        Assert.Multiple(() =>
        {
            Assert.That(flash[0xFF], Is.EqualTo(0x1234), "previous page untouched");
            for (var w = 0x100; w < 0x110; w++) Assert.That(flash[w], Is.EqualTo(0xFFFF), $"word 0x{w:X3}");
            Assert.That(flash[0x110], Is.EqualTo(0x1234), "next page untouched");
        });
    }

    [Test(Description = "16.1/16.3 notes: \"The CPU is halted during the Page Erase operation\"; 16.9.1: \"During Page Erase and Page " +
                        "Write, the SELFPRGEN bit remains high until the operation is completed\"; 16.8 Table 16-1: 3.7 to 4.5 ms")]
    public void PageEraseHaltsTheCpuWithSelfprgenHigh()
    {
        var sim = Programmer("""
                ldi r30, 0x00
                ldi r31, 0x02
                ldi r17, 0x03
                out 0x37, r17
                spm
                break
            """);
        sim.RunInstructions(4);
        var start = sim.Cpu.Cycles;
        sim.RunCycles(1000);
        var during = sim.Cpu.ReadData(SPMCSR);
        sim.RunToBreak();
        var ms = (sim.Cpu.Cycles - start) / 9600.0;
        Assert.Multiple(() =>
        {
            Assert.That(during, Is.EqualTo(0x03), "PGERS and SELFPRGEN high during the erase");
            Assert.That(ms, Is.InRange(3.7, 4.5), "halted for the erase");
            Assert.That(sim.Cpu.ReadData(SPMCSR), Is.Zero, "auto-cleared on completion");
        });
    }

    [Test(Description = "16.5: \"an EEPROM write operation will block all software programming to Flash. Reading the fuses and lock " +
                        "bits from software will also be prevented during the EEPROM write operation.\"")]
    public void EepromWriteBlocksSpmcsr()
    {
        var sim = Programmer("""
                ldi r16, 0x55
                out 0x1D, r16       ; EEDR
                sbi 0x1C, 2
                sbi 0x1C, 1         ; EEPROM write under way
                ldi r30, 0x00
                ldi r31, 0x00
                ldi r17, 0x09       ; RFLB, SELFPRGEN
                out 0x37, r17
                in r21, 0x37
                lpm r20, Z
                break
            """);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[21], Is.Zero, "SPMCSR not written");
            Assert.That(sim.Data[20], Is.EqualTo(sim.Cpu.ProgramMemory[0] & 0xFF), "LPM reads the flash, not the low fuse");
        });
    }

    [Test(Description = "16.9.1: \"Writing any other combination than \"10001\", \"01001\", \"00101\", \"00011\" or \"00001\" in the " +
                        "lower five bits will have no effect.\" PGWRT, PGERS and SELFPRGEN together: the SPM does nothing")]
    public void OtherCombinationsHaveNoEffect()
    {
        var sim = Programmer("""
                ldi r30, 0x00
                ldi r31, 0x02
                ldi r17, 0x07
                out 0x37, r17
                in r21, 0x37
                spm
                break
            """);
        sim.Cpu.ProgramMemory[0x100] = 0x1234;
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ProgramMemory[0x100], Is.EqualTo(0x1234));
            Assert.That(sim.Data[21], Is.Zero);
        });
    }

    [Test(Description = "16.6.1: \"Issuing an LPM instruction within three CPU cycles after RFLB and SELFPRGEN bits have been set in " +
                        "SPMCSR will return lock bit values\" (Z = 0x0001, LB2 bit 1, LB1 bit 0); 16.6.2: Z = 0x0000 FLB, Z = 0x0003 " +
                        "FHB; 17.2: \"the fuses are read as logical zero, \"0\", if they are programmed\"")]
    public void RflbReadsLockBitsAndFuses()
    {
        var sim = new ATtiny13Simulation();
        sim.SelfProgramming.LockBits = 0xFC;     // LB mode 3
        sim.SelfProgramming.HighFuse = 0xEF;     // SELFPRGEN
        sim.WithAsm("""
                ldi r16, 0x09
                ldi r31, 0
                ldi r30, 1
                out 0x37, r16
                lpm r20, Z
                ldi r30, 0
                out 0x37, r16
                lpm r21, Z
                ldi r30, 3
                out 0x37, r16
                lpm r22, Z
                ldi r30, 3
                lpm r23, Z          ; RFLB cleared by the read: the flash again
                break
            """);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo(0xFC), "lock bits");
            Assert.That(sim.Data[21], Is.EqualTo(0x7A), "low fuse");
            Assert.That(sim.Data[22], Is.EqualTo(0xEF), "high fuse");
            Assert.That(sim.Data[23], Is.EqualTo(sim.Cpu.ProgramMemory[1] >> 8), "LPM functions normally after");
        });
    }

    [Test(Description = "16.7: \"If a reset occurs while a write operation is in progress, the write operation will be completed\"")]
    public void ResetDuringAPageWriteCompletesIt()
    {
        var sim = Programmer($"""
                ldi r30, 0x00
                ldi r31, 0x02
                ldi r16, 0x5A
                mov r0, r16
                mov r1, r16
            {LoadOne}
                ldi r17, 0x05       ; PGWRT
                out 0x37, r17
                spm
                break
            """);
        sim.RunInstructions(10);
        sim.RunCycles(1000);                     // halted in the page write
        var during = sim.Cpu.ProgramMemory[0x100];
        sim.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(during, Is.EqualTo(0xFFFF), "not yet written");
            Assert.That(sim.Cpu.ProgramMemory[0x100], Is.EqualTo(0x5A5A), "completed at the reset");
        });
    }

    [Test(Description = "17.1 Table 17-1: LB2 and LB1 default \"1 (unprogrammed)\", bits 7:2 \"1\"; read by RFLB with Z = 0x0001 (16.6.1)")]
    public void DefaultLockBitsReadOne()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
                ldi r16, 0x09
                ldi r31, 0
                ldi r30, 1
                out 0x37, r16
                lpm r20, Z
                break
            """);
        sim.RunToBreak();
        Assert.That(sim.Data[20], Is.EqualTo(0xFF));
    }

    // ── 17 Memory Programming ───────────────────────────────────────────────

    [Test(Description = "17.1 Table 17-2: lock bit modes 2 and 3 disable programming and verification \"in High-voltage and Serial " +
                        "Programming mode\" only: with LB2:1 = 00 firmware still reads the flash by LPM and writes it by SPM")]
    public void LockBitsLeaveLpmAndSpmAlone()
    {
        var sim = Programmer($"""
                ldi r30, 0x00
                ldi r31, 0x02
                lpm r20, Z
                ldi r16, 0x77
                mov r0, r16
                mov r1, r16
            {LoadOne}
            {EraseWrite}
                break
            """);
        sim.SelfProgramming.LockBits = 0xFC;
        sim.Cpu.ProgramMemory[0x100] = 0x00AB;
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo(0xAB), "LPM reads");
            Assert.That(sim.Cpu.ProgramMemory[0x100], Is.EqualTo(0x7777), "SPM writes");
        });
    }

    [TestCase((byte)0x7A), TestCase((byte)0x79)]
    [Description("17.3: \"The calibration data in the high byte of address 0x00 is for use with the oscillator set to 9.6 MHz " +
                 "operation. During reset, this byte is automatically written into the OSCCAL register ... The hardware always loads " +
                 "the 9.6 MHz calibration data during reset\" (also with CKSEL = 01, 4.8 MHz); the 4.8 MHz byte at the high byte of " +
                 "0x01 is not loaded")]
    public void ResetLoadsTheNinePointSixMegahertzCalibrationByte(byte lowFuse)
    {
        var sim = Idle();
        sim.SelfProgramming.LowFuse = lowFuse;
        sim.SelfProgramming.SignatureRow = [0x1E, 0x31, 0x90, 0x52, 0x07];
        sim.Cpu.WriteData(OSCCAL, 0x10);
        sim.Reset();
        Assert.That(sim.Cpu.ReadData(OSCCAL), Is.EqualTo(0x31));
    }

    [Test(Description = "17.4: \"For the ATtiny13A the signature bytes are: 0x000: 0x1E, 0x001: 0x90, 0x002: 0x07\" (the signature " +
                        "row interleaves them with the calibration bytes)")]
    public void SignatureBytes()
    {
        var row = new ATtiny13Simulation().SelfProgramming.SignatureRow;
        Assert.That(new[] { row[0], row[2], row[4] }, Is.EqualTo(new byte[] { 0x1E, 0x90, 0x07 }));
    }

    [Test(Description = "17.2 Table 17-4: CKDIV8 bit 4 of the low fuse \"Divide clock by 8\" (6.4.2: programmed, CLKPS resets to " +
                        "0011); Table 17-3: RSTDISBL bit 0 of the high fuse; WDTON bit 5 of the low fuse (8.4)")]
    public void FuseBitPositions()
    {
        var ckdiv8 = Idle();
        ckdiv8.SelfProgramming.LowFuse = 0x6A;
        ckdiv8.Reset();
        var wdton = Idle();
        wdton.SelfProgramming.LowFuse = 0x5A;
        Assert.Multiple(() =>
        {
            Assert.That(ckdiv8.Cpu.ReadData(0x46), Is.EqualTo(0x03), "CLKPR after a reset with CKDIV8 programmed");
            Assert.That(wdton.Cpu.ReadData(WDTCR) & WDE, Is.EqualTo(WDE), "WDTON forces WDE");
        });
    }
}
