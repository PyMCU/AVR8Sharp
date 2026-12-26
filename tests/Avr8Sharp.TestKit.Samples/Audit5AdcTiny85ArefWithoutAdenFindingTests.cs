using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth audit, ATtiny25/45/85: the reference selection takes PB0 from the port only once it is in effect, which it is not
/// while ADEN is clear.
/// </summary>
[TestFixture]
public class Audit5AdcTiny85ArefWithoutAdenFindingTests
{
    [TestCase(0x40, Description = "REFS2:0 = 001, external reference at PB0")]
    [TestCase(0xD0, Description = "REFS2:0 = 111, 2.56 V with the bypass capacitor at PB0")]
    [Description("17.3 Operation (p. 124): \"Voltage reference and input channel selections will not go into effect until ADEN is set.\" " +
                 "10.3.1 Port B, Bit 0 (p. 62): \"AREF: External Analog Reference for ADC. Pullup and output driver are disabled on PB0 " +
                 "when the pin is used as an external reference or Internal Voltage Reference with external capacitor at the AREF pin.\" " +
                 "With ADEN clear the selection is not in effect, so PB0 is not used as a reference and keeps its driver; with ADEN set it loses it")]
    public void Pb0_Keeps_Its_Driver_Until_Aden_Is_Set(int admux)
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm($@"
            ldi  r16, 0x01
            out  0x17, r16      ; DDRB: DDB0
            out  0x18, r16      ; PORTB: PORTB0
            ldi  r16, 0x{admux:X2}
            out  0x07, r16      ; ADMUX, ADEN still clear
            break
        ");
        tiny.RunCycles(10);
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.High), "ADEN clear: the selection is not in effect");
        tiny.Cpu.WriteData(0x26, 0x80);   // ADCSRA: ADEN
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.Input), "ADEN set: PB0 is the reference pin");
    }
}
