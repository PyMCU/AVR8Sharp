using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 datasheet (2586Q) Table 10-5, PB1: "PVOE = OC0B Enable + OC1A Enable + USI_THREE_WIRE", "PVOV = OC0B +
/// OC1A + DO", with Timer/Counter1's OC1A (12.2.2) and Timer/Counter0's OC0B (11.6) both enabled on the pin.
/// </summary>
[TestFixture]
public class ATtiny85Pb1SharedByBothTimersTests
{
    const ushort TCCR1 = 0x50, OCR1A = 0x4E, OCR1C = 0x4D, TCCR0A = 0x4A, TCCR0B = 0x53, DDRB = 0x37, PORTB = 0x38;
    const int PWM1A = 0x40, COM1A1 = 0x20, COM0B1 = 0x20, COM0B0 = 0x10, FOC0B = 0x40;

    static void W(ATtiny85Simulation t, ushort a, int v) => t.Cpu.WriteData(a, (byte)v);
    static bool High(ATtiny85Simulation t) => t.PortB.GetPinState(1) == PinState.High;

    [Test(Description = "Table 10-5, PB1, PVOV = OC0B + OC1A + DO: with OC0B enabled and low the pin follows Timer/Counter1's " +
                        "PWM on OC1A; with OC0B forced high the pin stays high through the PWM; with COM1A = 00 the pin is " +
                        "OC0B alone; with both disconnected it is PORTB1 again")]
    public void Pb1IsTheOrOfOc0bAndOc1a()
    {
        var t = new ATtiny85Simulation();
        W(t, DDRB, 0x02);
        W(t, PORTB, 0x02);
        W(t, TCCR0A, COM0B1); // OC0B enabled, low after the reset
        W(t, OCR1C, 99);
        W(t, OCR1A, 50);
        W(t, TCCR1, PWM1A | COM1A1 | 1);
        var edges = new PinEdges(t, t.PortB, 1);
        t.RunCycles(1000);
        Assert.That(edges.Periods(200).Distinct(), Is.EqualTo(new[] { 100L }), "OC1A's PWM with OC0B low");

        W(t, TCCR0A, COM0B1 | COM0B0);
        W(t, TCCR0B, FOC0B); // OC0B set
        var high = true;
        for (var i = 0; i < 300; i++)
        {
            t.RunCycles(1);
            high &= High(t);
        }
        Assert.That(high, Is.True, "OC0B high holds the pin through the PWM");

        W(t, TCCR1, PWM1A | 1); // COM1A = 00
        t.RunCycles(300);
        Assert.That(High(t), Is.True, "OC0B alone, high");
        W(t, TCCR0A, COM0B1);
        W(t, TCCR0B, FOC0B); // OC0B cleared
        t.RunCycles(5);
        Assert.That(High(t), Is.False, "OC0B alone, low, though PORTB1 is one");

        W(t, TCCR0A, 0);
        t.RunCycles(5);
        Assert.That(High(t), Is.True, "PORTB1 once both are disconnected");
    }
}
