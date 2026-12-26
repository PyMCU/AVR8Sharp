using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) 10.2.1 PA0 and Table 10-6, on the ATtiny84 preset: the pull-up half of the AREF override, which the
/// cited tests left out (they check the driver only).
/// </summary>
[TestFixture]
public class Audit5bAttiny84ArefPullUpTests
{
    [TestCase((byte)0x40, true, TestName = "REFS1:0 = 01: the pull-up is off")]
    [TestCase((byte)0xC0, true, TestName = "REFS1:0 = 11: the pull-up is off")]
    [TestCase((byte)0x80, false, TestName = "REFS1:0 = 10: the pull-up stays on")]
    [TestCase((byte)0x00, false, TestName = "REFS1:0 = 00: the pull-up stays on")]
    [Description("10.2.1 Port A, Bit 0: \"AREF: External Analog Reference for ADC. Pullup and output driver are disabled on PA0 when the pin is used as an " +
                 "external reference or Internal Voltage Reference with external capacitor at the AREF pin by setting (one) the bit REFS0 in the ADC " +
                 "Multiplexer Selection Register (ADMUX)\"; Table 10-6 PA0: PUOE /RESET • (/REFS1 • REFS0 + REFS1 • REFS0), PUOV 0. PA0 an input with " +
                 "PORTA0 set by OUT, then ADMUX written by OUT")]
    public void Refs0TurnsOffThePullUpOfPa0(byte admux, bool off)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm($"ldi r16, 0x01\nout 0x1B, r16\nnop\nldi r16, 0x{admux:X2}\nout 0x07, r16\nnop\nbreak");
        sim.RunInstructions(3);
        Assert.That(sim.PortA.GetPinState(0), Is.EqualTo(PinState.InputPullup), "PORTA0 set: the pull-up on before");
        sim.RunToBreak();
        Assert.That(sim.PortA.GetPinState(0), Is.EqualTo(off ? PinState.Input : PinState.InputPullup));
    }
}
