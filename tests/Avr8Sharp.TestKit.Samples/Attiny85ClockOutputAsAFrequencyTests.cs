using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 6.4, Clock Output Buffer, and 10.3.1 PB4 (CLKO). A clock with two edges in every CPU cycle is below the cycle the
/// emulator counts in: the pin is taken and driven, no edge is reported, and the clock on it is given as a frequency
/// (ClockPeripheral.Frequency, which follows CLKPR).
/// </summary>
[TestFixture]
public class Attiny85ClockOutputAsAFrequencyTests
{
    private const int DDRB = 0x37, PORTB = 0x38;

    [TestCase(1)]
    [TestCase(4)]
    [Description("6.4: \"To enable the output, the CKOUT Fuse has to be programmed ... If the System Clock Prescaler is used, it is the divided " +
                 "system clock that is output\"; 10.3.1 PB4: \"The divided system clock will be output if the CKOUT Fuse is " +
                 "programmed, regardless of the PORTB4 and DDB4 settings. It will also be output during reset\": PB4 is taken as a driven output, " +
                 "through a reset too, no edge is reported, and the clock is the divided system clock as a frequency")]
    public void Ckout_Takes_Pb4_And_Gives_The_Divided_Clock_As_A_Frequency(int division)
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.LowFuse = 0xA2; // CKOUT programmed, calibrated RC oscillator
        var undivided = sim.Clock!.Frequency;
        Assert.That(undivided, Is.EqualTo(8_000_000u), "CLKPS reset value 0000 with CKDIV8 unprogrammed");
        var clkps = System.Numerics.BitOperations.Log2((uint)division);
        sim.WithAsm($"ldi r16, 0x80\nldi r17, {clkps}\nldi r18, 0x10\nout 0x17, r1\nout 0x18, r18\nout 0x26, r16\nout 0x26, r17\nloop: rjmp loop");
        var changes = 0;
        var last = sim.PortB.GetPinState(4);
        Assert.That(last, Is.EqualTo(PinState.Low), "PB4 taken by CLKO from the start");
        sim.PortB.AddListener((_, _) =>
        {
            var now = sim.PortB.GetPinState(4);
            if (now != last) changes++;
            last = now;
        });
        sim.RunCycles(50);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(DDRB) & 0x10, Is.EqualTo(0), "DDB4 is an input");
            Assert.That(sim.Cpu.ReadData(PORTB) & 0x10, Is.EqualTo(0x10), "PORTB4 asks for the pull-up");
            Assert.That(sim.PortB.GetPinState(4), Is.EqualTo(PinState.Low), "PB4 driven by CLKO, whatever PORTB4 and DDB4");
            Assert.That(sim.Clock.Frequency, Is.EqualTo(undivided / (uint)division), "the divided system clock");
        });
        sim.Cpu.Reset();
        Assert.That(sim.Cpu.InReset, Is.True, "the reset holds the chip");
        var held = sim.PortB.GetPinState(4);
        sim.RunCycles(1000);
        Assert.Multiple(() =>
        {
            Assert.That(held, Is.EqualTo(PinState.Low), "PB4 still driven by CLKO as the reset begins");
            Assert.That(sim.Cpu.InReset, Is.True, "still inside the reset hold");
            Assert.That(sim.PortB.GetPinState(4), Is.EqualTo(PinState.Low), "PB4 still driven by CLKO during the reset");
            Assert.That(sim.Clock.Frequency, Is.EqualTo(undivided), "the reset puts CLKPS back to 0000");
            Assert.That(changes, Is.EqualTo(0), "no edge reported on PB4");
        });
    }
}
