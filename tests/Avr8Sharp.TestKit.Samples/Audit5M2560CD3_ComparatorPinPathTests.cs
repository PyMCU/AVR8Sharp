namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 13.3.5 and Table 13-17: AIN1 and AIN0 reach the comparator by the pad's analog path (AIO), not through the
/// digital input buffer, so DIDR1 silences PINE3:2 and leaves the comparison alone.
/// </summary>
[TestFixture]
public class Audit5M2560CD3_ComparatorPinPathTests
{
    const int ACO = 0x20;

    [Test(Description = "13.3.5: \"AIN1/OC3A, Port E, Bit 3: AIN1 - Analog Comparator Negative input. This pin is directly connected " +
                        "to the negative input of the Analog Comparator\" (and AIN0 to the positive); Table 13-17 PE3:2 AIO = AIN1 INPUT, " +
                        "AIN0 INPUT: with DIDR1 = 0x03 PINE3:2 read zero while ACO still follows AIN0 against AIN1")]
    public void ComparatorFollowsTheAinPinsWithTheirDigitalInputsDisabled()
    {
        var r = Audit3ComparatorTests.Make("m2560");
        r.AinPort.SetPinValue(2, true);
        r.AinPort.SetPinValue(3, true);
        r.Cpu.WriteData(r.Didr, 0x03);
        r.Ac.Ain1Volts = 1.0;
        r.Ac.Ain0Volts = 2.0;
        r.Step(4);
        Assert.That(r.Cpu.ReadData(r.Pin) & 0x0C, Is.Zero, "precondition: the digital inputs of PE3:2 are off");
        Assert.That(r.Acsr_ & ACO, Is.EqualTo(ACO), "AIN0 above AIN1: ACO one");
        r.Ac.Ain0Volts = 0.5;
        r.Step(4);
        Assert.That(r.Acsr_ & ACO, Is.Zero, "AIN0 below AIN1: ACO zero");
    }
}
