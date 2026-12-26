using Avr8Sharp.TestKit.Boards;
using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) 10.2.5 and Tables 10-4 and 10-5 on the preset, at the edges of three fixes: one sleep clamp per
/// pin kept by any term of its DIEOE (an enabled INT0 included), DIDR0 yielding to the same terms, and the RESET pin's
/// pull-up, which is the reset circuit's (Figure 8-1) whatever the port says.
/// </summary>
[TestFixture]
public class Attiny13SleepClampDidrAndResetPullUpTests
{
    const ushort GIMSK = 0x5B, MCUCR = 0x55, PORTB = 0x38, DDRB = 0x37, PINB = 0x36, PCMSK = 0x35, DIDR0 = 0x34;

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
        int0:
            inc r20
            reti
        pcint:
            inc r21
            reti
        wdt:
            reti
        """;

    [TestCase(true), TestCase(false)]
    [Description("10.2.5: \"SLEEP is overridden for port pins enabled as external interrupt pins. If the external interrupt request is " +
                 "not enabled, SLEEP is active also for these pins\"; Table 7-1: an INT0 level wakes the chip from power-down. PB1 " +
                 "high through a power-down, PCINT1 in PCMSK and PCIE clear: with INT0 enabled (low level) its input is kept and the " +
                 "pin change logic sees no change; with INT0 masked the clamp falls and rises under a high pin and PCIF is set " +
                 "(docs/compat/index.md: the sentence and the wake-up table against a row that leaves the INT0 term out)")]
    public void EnabledInt0KeepsPb1FromTheClamp(bool int0Enabled)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(PowerDownWithWatchdog);
        sim.PortB.SetPinValue(1, true);
        sim.Cpu.WriteData(PCMSK, 0x02);
        if (int0Enabled) sim.Cpu.WriteData(GIMSK, 0x40);
        sim.RunCycles(200);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.Zero, "no INT0 interrupt: the pin stayed high");
            Assert.That(sim.Data[22] & 0x20, Is.EqualTo(int0Enabled ? 0 : 0x20));
        });
    }

    [Test(Description = "13.2.3 DIDR0 AIN1D: \"the digital input buffer on the AIN1 pin is disabled\"; Table 10-5 PB1 DIEOE \"PCINT1 " +
                        "\u2022 PCIE + AIN1D\", DIEOV read without the misprint (docs/compat/index.md); 10.2.5: an enabled external interrupt " +
                        "keeps its pin's input: with AIN1D set PINB1 reads 0, and reads the pin again while INT0 is enabled")]
    public void Ain1dYieldsToAnEnabledInt0()
    {
        var sim = new ATtiny13Simulation();
        sim.Cpu.Pc = 0x20;
        var cpu = sim.Cpu;
        sim.PortB.SetPinValue(1, true);
        cpu.WriteData(DIDR0, 0x02);
        sim.RunCycles(2);
        var disabled = cpu.ReadData(PINB) & 0x02;
        cpu.WriteData(GIMSK, 0x40);
        sim.RunCycles(2);
        var kept = cpu.ReadData(PINB) & 0x02;
        cpu.WriteData(GIMSK, 0x00);
        sim.RunCycles(2);
        Assert.Multiple(() =>
        {
            Assert.That(disabled, Is.Zero, "AIN1D disables PB1's input");
            Assert.That(kept, Is.EqualTo(0x02), "INT0 enabled keeps it");
            Assert.That(cpu.ReadData(PINB) & 0x02, Is.Zero, "masked again: disabled again");
        });
    }

    [Test(Description = "Table 10-4 PB5: PUOV = 1; Figure 8-1 draws the reset circuit's pull-up on the RESET pin: with RSTDISBL " +
                        "unprogrammed PB5 is an input with pull-up whatever DDRB5, PORTB5 and PUD (10.4.1: PUD disables \"the pull-ups in " +
                        "the I/O ports\"), during the reset hold (8.1: the I/O ports are reset, not the reset circuit) and in power-down, " +
                        "with or without DWEN programmed; with RSTDISBL programmed PB5 is a port pin whose pull-up PORTB5 and PUD decide")]
    public void ResetPinKeepsTheResetCircuitsPullUp()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        cpu.Pc = 0x20;
        var atStart = sim.PortB.GetPinState(5);
        cpu.WriteData(DDRB, 0x20);
        cpu.WriteData(PORTB, 0x00);
        var drivenLow = sim.PortB.GetPinState(5);
        cpu.WriteData(DDRB, 0x00);
        cpu.WriteData(MCUCR, 0x40);              // PUD
        var withPud = sim.PortB.GetPinState(5);
        sim.WithAsm("ldi r16, 0x70\nout 0x35, r16\nsleep\nbreak");   // PUD, SE, power-down
        cpu.Pc = 0;
        sim.RunCycles(10);
        var asleep = (cpu.IsSleeping, sim.PortB.GetPinState(5));
        cpu.Reset();                             // the hold of the time-out begins
        var inReset = (cpu.InReset, sim.PortB.GetPinState(5));
        sim.SelfProgramming.HighFuse = 0xF7;     // DWEN programmed
        var withDwen = sim.PortB.GetPinState(5);
        sim.SelfProgramming.HighFuse = 0xFE;     // RSTDISBL programmed: a port pin
        var portPin = sim.PortB.GetPinState(5);
        Assert.Multiple(() =>
        {
            Assert.That(atStart, Is.EqualTo(PinState.InputPullup), "after the power-on");
            Assert.That(drivenLow, Is.EqualTo(PinState.InputPullup), "DDRB5 and PORTB5 do not drive RESET");
            Assert.That(withPud, Is.EqualTo(PinState.InputPullup), "PUD does not reach the reset circuit's pull-up");
            Assert.That(asleep, Is.EqualTo((true, PinState.InputPullup)), "in power-down");
            Assert.That(inReset, Is.EqualTo((true, PinState.InputPullup)), "while the reset holds the chip");
            Assert.That(withDwen, Is.EqualTo(PinState.InputPullup), "DWEN programmed");
            Assert.That(portPin, Is.EqualTo(PinState.Input), "RSTDISBL programmed, PORTB5 0 after the reset: no pull-up");
        });
    }
}
