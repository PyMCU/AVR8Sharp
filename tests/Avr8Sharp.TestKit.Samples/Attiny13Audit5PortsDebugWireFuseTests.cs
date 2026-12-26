using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) chapter 15, what firmware can see of a programmed DWEN fuse on the ATtiny13 preset.
/// </summary>
[TestFixture]
public class Attiny13Audit5PortsDebugWireFuseTests
{
    [TestCase((byte)0x7A, TestName = "DWEN programmed, CKSEL 10: the clock is the one without DWEN")]
    [TestCase((byte)0x79, TestName = "DWEN programmed, CKSEL 01: the clock is the one without DWEN")]
    [Description("15.3: \"The system clock is not affected by debugWIRE and will always be the clock source selected by the CKSEL " +
                 "fuses.\" Table 17-3: DWEN is bit 3 of the high fuse")]
    public void DwenLeavesTheSystemClockToCksel(byte lowFuse)
    {
        var plain = new ATtiny13Simulation();
        plain.SelfProgramming.LowFuse = lowFuse;
        var debug = new ATtiny13Simulation();
        debug.SelfProgramming.LowFuse = lowFuse;
        debug.SelfProgramming.HighFuse = 0xF7;
        // The frequency CKSEL gives is chapter 6's; here only that DWEN leaves it as it is
        Assert.That(debug.SelfProgramming.FrequencyHz, Is.EqualTo(plain.SelfProgramming.FrequencyHz));
    }
}
