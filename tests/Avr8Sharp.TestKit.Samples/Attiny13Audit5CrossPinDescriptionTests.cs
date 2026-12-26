using Avr8Sharp.TestKit.Boards;
using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) chapter 1, Pin Description, on the ATtiny13 preset: what the firmware and the hardware on the
/// pins see of Port B through a reset that comes while the clock is stopped.
/// </summary>
[TestFixture]
public class Attiny13Audit5CrossPinDescriptionTests
{
    [Test(Description = "1.1.3 Port B: \"The Port B pins are tri-stated when a reset condition becomes active, even if the clock " +
                        "is not running\" (the clock stopped by power-down, 7.1.3: \"the oscillator is stopped\")")]
    public void PortBIsTriStatedByAResetInPowerDown()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        sim.WithAsm("""
            ldi r16, 0x02
            out 0x17, r16       ; DDRB: PB1 output
            ldi r16, 0x03
            out 0x18, r16       ; PB1 driven high, PB0 pulled up
            ldi r16, 0x30
            out 0x35, r16       ; SE, power-down
            sleep
            break
            """);
        sim.RunCycles(20);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.IsSleeping, Is.True, "asleep in power-down");
            Assert.That(sim.PortB.GetPinState(1), Is.EqualTo(PinState.High));
            Assert.That(sim.PortB.GetPinState(0), Is.EqualTo(PinState.InputPullup));
        });
        cpu.Reset();                                         // the reset goes active; its time-out begins
        Assert.Multiple(() =>
        {
            Assert.That(cpu.InReset, Is.True, "held in reset");
            Assert.That(sim.PortB.GetPinState(1), Is.EqualTo(PinState.Input), "PB1 tri-stated");
            Assert.That(sim.PortB.GetPinState(0), Is.EqualTo(PinState.Input), "PB0 tri-stated, pull-up off");
        });
    }
}
