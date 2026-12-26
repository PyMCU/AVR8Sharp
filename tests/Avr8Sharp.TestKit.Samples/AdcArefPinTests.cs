using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>The external reference takes its pin from the port on the ATtiny85 (PB0) and the ATtiny24/44/84 (PA0).</summary>
[TestFixture]
public class AdcArefPinTests
{
    private const ushort Admux = 0x27, Ddra = 0x3A, Porta = 0x3B, Ddrb = 0x37, Portb = 0x38;

    // From the audit of the ATtiny chapters, as written there
    [Test(Description = "ATtiny24/44/84 10.2.1, Port A Bit 0, p. 61: \"AREF: External Analog Reference for ADC. Pullup and " +
                        "output driver are disabled on PA0 when the pin is used as an external reference ... by setting (one) " +
                        "the bit REFS0 in the ADC Multiplexer Selection Register (ADMUX).\" (Table 10-6: PUOE, DDOE, PVOE.)")]
    public void Refs0_DisablesTheDriverAndPullUpOfPa0()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.Cpu.WriteData(Ddra, 0x01);
        tiny.Cpu.WriteData(Porta, 0x01);
        Assert.That(tiny.PortA.GetPinState(0), Is.EqualTo(PinState.High), "an output driven high before");

        tiny.Cpu.WriteData(Admux, 0x40);   // REFS1:0 = 01, the AREF pin

        Assert.That(tiny.PortA.GetPinState(0), Is.EqualTo(PinState.Input));
    }

    // From the audit of the ATtiny chapters, as written there
    [Test(Description = "10.3.1 Port B, Bit 0, p.62: \"AREF: External Analog Reference for ADC. Pullup and output driver are disabled " +
                        "on PB0 when the pin is used as an external reference\": REFS2:0 = 001 with DDB0 and PORTB0 set leaves PB0 undriven")]
    public void ArefTakesTheOutputDriverOfPb0()
    {
        var tiny = new ATtiny85Simulation();
        tiny.Cpu.WriteData(0x26, 0x80);   // ADCSRA: ADEN
        tiny.Cpu.WriteData(0x27, 0x40);   // ADMUX: REFS0, the AREF pin
        tiny.Cpu.WriteData(0x37, 0x01);   // DDRB: DDB0
        tiny.Cpu.WriteData(0x38, 0x01);   // PORTB: PORTB0
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.Input));
    }

    [TestCase(0x40, true, Description = "REFS2:0 = 001, external reference at PB0")]
    [TestCase(0x50, true, Description = "REFS2:0 = 101, the same (X01)")]
    [TestCase(0xd0, true, Description = "REFS2:0 = 111, \"Internal 2.56V Voltage Reference with external bypass capacitor at PB0 (AREF) pin\"")]
    [TestCase(0xc0, false, Description = "REFS2:0 = 011, reserved: not listed as taking the pin")]
    [TestCase(0x90, false, Description = "REFS2:0 = 110, \"Internal 2.56V Voltage Reference without external bypass capacitor, disconnected from PB0 (AREF)\"")]
    [TestCase(0x80, false, Description = "REFS2:0 = 010, internal 1.1 V")]
    [TestCase(0x00, false, Description = "REFS2:0 = 000, \"VCC used as Voltage Reference, disconnected from PB0 (AREF)\"")]
    public void Attiny85_The_Selections_That_Take_Pb0(int admux, bool taken)
    {
        var tiny = new ATtiny85Simulation();
        tiny.Cpu.WriteData(0x26, 0x80);     // ADCSRA: ADEN; "Voltage reference and input channel selections will not go into effect until ADEN is set" (17.3)
        tiny.Cpu.WriteData(Ddrb, 0x01);
        tiny.Cpu.WriteData(Portb, 0x01);
        tiny.Cpu.WriteData(Admux, (byte)admux);
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(taken ? PinState.Input : PinState.High));
    }

    [Test(Description = "ATtiny85: the pull-up of PB0 is off as well, and both come back with another reference")]
    public void Attiny85_The_Pull_Up_Goes_And_Comes_Back()
    {
        var tiny = new ATtiny85Simulation();
        tiny.Cpu.WriteData(0x26, 0x80);     // ADCSRA: ADEN; "Voltage reference and input channel selections will not go into effect until ADEN is set" (17.3)
        tiny.Cpu.WriteData(Portb, 0x01);   // input with pull-up
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.InputPullup));
        tiny.Cpu.WriteData(Admux, 0x40);
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.Input));
        Assert.That(tiny.Cpu.Mmio.Data[0x36] & 0x01, Is.Zero, "PINB0 floats");
        tiny.Cpu.WriteData(Admux, 0x00);
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.InputPullup));
        tiny.Cpu.WriteData(Ddrb, 0x01);
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.High));
    }

    [Test(Description = "ATtiny24/44/84: REFS0 in the reserved selection 11 takes PA0 too (Table 10-6); a reset gives it back")]
    public void AttinyX4_Reserved_Selection_And_Reset()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.Cpu.WriteData(Admux, 0xc0);
        tiny.Cpu.WriteData(Ddra, 0x01);
        tiny.Cpu.WriteData(Porta, 0x01);
        Assert.That(tiny.PortA.GetPinState(0), Is.EqualTo(PinState.Input));
        tiny.Cpu.WriteData(Admux, 0x80);   // 1.1 V: REFS0 clear
        Assert.That(tiny.PortA.GetPinState(0), Is.EqualTo(PinState.High));
        tiny.Cpu.WriteData(Admux, 0x40);
        tiny.Cpu.Reset();
        tiny.Cpu.WriteData(Ddra, 0x01);
        tiny.Cpu.WriteData(Porta, 0x01);
        Assert.That(tiny.PortA.GetPinState(0), Is.EqualTo(PinState.High), "after a reset ADMUX is zero and the port has PA0");
    }

    [Test(Description = "ATtiny85: the USI leaving two-wire mode does not give back the pull-up the ADC holds off on PB0")]
    public void Attiny85_Usi_Leaves_The_Aref_Pull_Up_Alone()
    {
        var tiny = new ATtiny85Simulation();
        tiny.Cpu.WriteData(0x26, 0x80);     // ADCSRA: ADEN; "Voltage reference and input channel selections will not go into effect until ADEN is set" (17.3)
        tiny.Cpu.WriteData(Portb, 0x01);
        tiny.Cpu.WriteData(Admux, 0x40);
        tiny.Cpu.WriteData(0x2d, 0x10);   // USICR: three-wire mode
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.Input));
    }
}
