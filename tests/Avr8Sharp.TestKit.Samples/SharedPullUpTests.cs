using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// PB0 of the ATtiny85 is both AREF ("Pullup and output driver are disabled on PB0 when the pin is used as an external
/// reference") and SDA ("Pull-ups on the SDA and SCL port pin are disabled in Two-wire mode"): its pull-up stays off
/// while either holds it.
/// </summary>
[TestFixture]
public class SharedPullUpTests
{
    private const ushort PORTB85 = 0x38;
    private const ushort ADMUX85 = 0x27;
    private const ushort USICR85 = 0x2D;

    // From the review, as written there
    [Test(Description = "AREF (REFS0) keeps PB0's pull-up off after the USI leaves two-wire mode")]
    public void ReviewArefPullUp_SurvivesUsiLeavingTwoWire()
    {
        var tiny = new ATtiny85Simulation();
        tiny.Cpu.WriteData(0x26, 0x80);     // ADCSRA: ADEN; "Voltage reference and input channel selections will not go into effect until ADEN is set" (17.3)
        tiny.Cpu.WriteData(PORTB85, 0x01);
        tiny.Cpu.WriteData(ADMUX85, 0x40);   // REFS2:0 = 001, external reference at PB0 (AREF)
        tiny.Cpu.WriteData(USICR85, 0x20);   // two-wire mode
        tiny.Cpu.WriteData(USICR85, 0x00);   // leaves it
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.Input), "PB0 is still AREF");
    }

    // From the review, as written there
    [Test(Description = "Two-wire mode keeps SDA's (PB0) pull-up off after the ADC lets AREF go")]
    public void ReviewTwoWirePullUp_SurvivesArefRelease()
    {
        var tiny = new ATtiny85Simulation();
        tiny.Cpu.WriteData(0x26, 0x80);     // ADCSRA: ADEN; "Voltage reference and input channel selections will not go into effect until ADEN is set" (17.3)
        tiny.Cpu.WriteData(PORTB85, 0x01);
        tiny.Cpu.WriteData(USICR85, 0x20);
        tiny.Cpu.WriteData(ADMUX85, 0x40);
        tiny.Cpu.WriteData(ADMUX85, 0x00);   // VCC reference: AREF released
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.Input), "PB0 is still SDA in two-wire mode");
    }

    [Test(Description = "When both have let go the pull-up is back, and the pin reads it")]
    public void Both_Released_Gives_The_Pull_Up_Back()
    {
        var tiny = new ATtiny85Simulation();
        tiny.Cpu.WriteData(0x26, 0x80);     // ADCSRA: ADEN; "Voltage reference and input channel selections will not go into effect until ADEN is set" (17.3)
        tiny.Cpu.WriteData(PORTB85, 0x05);
        tiny.Cpu.WriteData(USICR85, 0x20);
        tiny.Cpu.WriteData(ADMUX85, 0x40);
        tiny.Cpu.WriteData(USICR85, 0x00);
        Assert.That(tiny.PortB.GetPinState(2), Is.EqualTo(PinState.InputPullup), "SCL is the USI's alone");
        tiny.Cpu.WriteData(ADMUX85, 0x00);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.InputPullup));
            Assert.That(tiny.Cpu.Mmio.Data[0x36] & 0x05, Is.EqualTo(0x05));
        });
    }
}
