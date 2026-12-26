using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A): the OSCCAL curve of the preset against Figure 19-61, and what the preset does where the
/// Instruction Set Summary gives SPM no clock count.
/// </summary>
[TestFixture]
public class Attiny13OscillatorCurveAndSpmCycleTests
{
    const ushort OSCCAL = 0x51;

    // Figure 19-61 "Calibrated 9.6 MHz RC Oscillator Frequency vs. Osccal Value" (VCC = 3 V, 25 C), read off the PDF page
    [TestCase(0x00, 4.4), TestCase(0x10, 4.9), TestCase(0x20, 5.5), TestCase(0x30, 6.2), TestCase(0x3F, 7.1), TestCase(0x40, 7.2),
     TestCase(0x50, 8.5), TestCase(0x60, 10.4), TestCase(0x70, 13.0), TestCase(0x7F, 17.4)]
    [Description("6.4.1: \"When OSCCAL is zero, the lowest available frequency is chosen. Writing non-zero values to this register will " +
                 "increase the frequency\"; Figure 19-61 (typical): the preset's frequency at an OSCCAL value, relative to the one at " +
                 "its calibration byte 0x58, is the figure's within 3 % (the figure gives 9.40 MHz at 0x58)")]
    public void OsccalFollowsFigure19_61(int osccal, double figureMHz)
    {
        var sim = new ATtiny13Simulation();
        var atCalibration = (double)sim.Clock!.Frequency;
        sim.Cpu.WriteData(OSCCAL, (byte)osccal);
        var ratio = sim.Clock.Frequency / atCalibration;
        Assert.That(ratio, Is.EqualTo(figureMHz / 9.40).Within(3).Percent);
    }

    [Test(Description = "Chapter 21: SPM \"Store Program Memory\" with no clock count; 16.1 and 16.3 halt the CPU through a page erase " +
                        "and write: the preset charges one cycle for a page buffer load (a choice, written in this test only)")]
    public void SpmPageLoadTakesOneCycle()
    {
        var sim = new ATtiny13Simulation();
        sim.SelfProgramming.HighFuse = 0xEF;    // SELFPRGEN programmed
        sim.WithAsm("ldi r16, 1\nout 0x37, r16\nspm\nbreak");
        sim.RunInstructions(2);
        var c = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        Assert.That(sim.Cpu.Cycles - c, Is.EqualTo(1UL));
    }
}
