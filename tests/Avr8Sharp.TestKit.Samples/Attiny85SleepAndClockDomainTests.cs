using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The ATtiny85 preset against the clock domains and sleep modes of its datasheet (Atmel-2586Q, sections 6.1, 6.2.3,
/// 7.1 and 10.2.5): the ADC clock in ADC noise reduction, the watchdog oscillator, and the clamp of the inputs in
/// power-down.
/// </summary>
[TestFixture]
public class Attiny85SleepAndClockDomainTests
{
    [TestCase(0x20, TestName = "Idle")]
    [TestCase(0x28, TestName = "ADC_noise_reduction")]
    [Description("7.1.1/7.1.2: \"If the ADC is enabled, a conversion starts automatically when this mode is entered\"; 6.1.4: \"The ADC is " +
                 "provided with a dedicated clock domain. This allows halting the CPU and I/O clocks in order to reduce noise\"; Table 7-1: " +
                 "the ADC interrupt wakes from idle and ADC noise reduction")]
    public void Entering_The_Mode_Starts_A_Conversion_Whose_Interrupt_Wakes(int mcucr)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm($@"
            rjmp main
        .org 0x10
            ldi r20, 1          ; ADC vector 8
            reti
        .org 0x20
        main:
            ldi r16, 0x8C
            out 0x06, r16       ; ADCSRA: ADEN, ADIE, clk/16, no ADSC
            ldi r16, 0x{mcucr:X2}
            out 0x35, r16
            sei
            sleep
            break");
        sim.RunToBreak(100_000);
        Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(1));
    }

    [Test]
    [Description("6.2.3: \"When this Oscillator is used as the chip clock, the Watchdog Oscillator will still be used for the Watchdog Timer\": " +
                 "with CLKPR at 8 the 2K-cycle time-out (16 ms) is 16,000 CPU cycles at 1 MHz")]
    public void Watchdog_Runs_On_Its_Own_Oscillator()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(@"
            ldi r16, 0x80
            ldi r17, 0x03
            out 0x26, r16
            out 0x26, r17       ; CLKPR /8
            ldi r16, 0x40
            out 0x21, r16       ; WDIE, 16 ms
        loop:
            rjmp loop");
        sim.RunInstructions(6);
        var start = sim.Cpu.Cycles;
        sim.RunUntil(s => (s.Cpu.ReadData(0x41) & 0x80) != 0, 1_000_000);
        Assert.That((double)(sim.Cpu.Cycles - start), Is.EqualTo(16_000).Within(4));
    }

    // INT0 low level wakes the chip; PB0 is in PCMSK but PCIE is clear
    private static ATtiny85Simulation ClampFirmware(bool pb0High)
    {
        var sim = new ATtiny85Simulation();
        sim.PortB.SetPinValue(0, pb0High);
        sim.PortB.SetPinValue(2, true);
        sim.WithAsm(@"
            rjmp main
            clr r17             ; INT0
            out 0x3b, r17
            reti
        .org 0x20
        main:
            ldi r16, 0x01
            out 0x15, r16       ; PCMSK: PCINT0; GIMSK PCIE stays 0
            ldi r16, 0x20
            out 0x3a, r16       ; GIFR: clear PCIF
            ldi r16, 0x40
            out 0x3b, r16       ; GIMSK: INT0, low level
            ldi r16, 0x30
            out 0x35, r16       ; MCUCR: SE, power-down
            sei
            sleep
            in r20, 0x3a
            break");
        sim.RunCycles(200);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "asleep in power-down");
        return sim;
    }

    [Test]
    [Description("10.2.5: \"the digital input signal can be clamped to ground at the input of the schmitt-trigger. The signal denoted SLEEP " +
                 "in the figure, is set by the MCU Sleep Controller in Power-down mode ... SLEEP is also overridden by various other alternate " +
                 "functions\"; Table 10-5 PB0 DIEOE = PCINT0 • PCIE + ...: with PCIE clear a pulse on PB0 during power-down sets no PCIF")]
    public void Pulse_On_A_Clamped_Pin_Change_Pin_Sets_No_Flag()
    {
        var sim = ClampFirmware(false);
        sim.PortB.SetPinValue(0, true);
        sim.RunCycles(10);
        sim.PortB.SetPinValue(0, false);
        sim.RunCycles(10);
        sim.PortB.SetPinValue(2, false);
        sim.RunToBreak();
        Assert.That(sim.Cpu.ReadData(20) & 0x20, Is.Zero);
    }

    [Test]
    [Description("10.2.5: a clamped pin that is high through the sleep is released as the sleep ends; the pin change logic sees the rise " +
                 "(docs/compat/index.md: \"a pin change flag is set by the sleep clamp going on or off under a high pin\")")]
    public void High_Clamped_Pin_Change_Pin_Sets_The_Flag_On_Waking()
    {
        var sim = ClampFirmware(true);
        sim.PortB.SetPinValue(2, false);
        sim.RunToBreak();
        Assert.That(sim.Cpu.ReadData(20) & 0x20, Is.EqualTo(0x20));
    }
}
