using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 (2586Q) 11.6: "The general I/O port function is overridden by the Output Compare (OC0x) from the
/// Waveform Generator if either of the COM0x[1:0] bits are set"; Table 10-5, PB1 "PVOV = OC0B + OC1A + DO", PB0 "PVOV
/// = OC0A + OC1A" (inverted OC1A). Timer/Counter0 alone on PB0 and PB1, after Timer/Counter1 has driven and released
/// them, and beside Timer/Counter1 running with its outputs disconnected.
/// </summary>
[TestFixture]
public class ATtiny85Timer0PinsBesideTimer1Tests
{
    const ushort DDRB = 0x37, TCCR0A = 0x4A, TCCR0B = 0x53, OCR0A = 0x49, OCR0B = 0x48;
    const ushort TCCR1 = 0x50, OCR1A = 0x4E, OCR1C = 0x4D, GTCCR = 0x4C;

    static void W(ATtiny85Simulation t, ushort a, int v) => t.Cpu.WriteData(a, (byte)v);

    static void AssertTimer0Alone(ATtiny85Simulation t)
    {
        var pb0 = new PinEdges(t, t.PortB, 0);
        var pb1 = new PinEdges(t, t.PortB, 1);
        W(t, OCR0A, 64); W(t, OCR0B, 192);
        W(t, TCCR0A, 0x80 | 0x20 | 3);           // fast PWM, both non-inverting
        W(t, TCCR0B, 1);
        var from = t.Cpu.Cycles + 600;
        t.RunCycles(3000);
        Assert.Multiple(() =>
        {
            Assert.That(pb0.Periods(from).Distinct(), Is.EqualTo(new[] { 256L }), "OC0A period");
            Assert.That(pb1.Periods(from).Distinct(), Is.EqualTo(new[] { 256L }), "OC0B period");
            Assert.That(pb0.Duty(from), Is.EqualTo(65.0 / 256).Within(1e-9), "OC0A high for OCR0A + 1 clocks");
            Assert.That(pb1.Duty(from), Is.EqualTo(193.0 / 256).Within(1e-9), "OC0B high for OCR0B + 1 clocks");
        });
    }

    [Test(Description = "11.6 and Table 10-5: Timer/Counter1 in PWM with COM1A = 01 drives OC1A on PB1 and the inverted " +
                        "OC1A on PB0; TCCR1 = 0 releases both, and Timer/Counter0's OC0A and OC0B then have the pins alone")]
    public void Timer0DrivesThePinsTimer1HasReleased()
    {
        var t = new ATtiny85Simulation();
        W(t, DDRB, 3);
        W(t, OCR1C, 99); W(t, OCR1A, 30);
        W(t, TCCR1, 0x40 | 0x10 | 1);
        t.RunCycles(1000);
        W(t, TCCR1, 0);
        t.RunCycles(10);
        AssertTimer0Alone(t);
    }

    [Test(Description = "11.6 and Table 10-5: Timer/Counter1 counting with COM1A and COM1B zero (PWM1B set, OC1B on PB4) " +
                        "leaves PB0 and PB1 to Timer/Counter0")]
    public void Timer0DrivesThePinsBesideARunningTimer1()
    {
        var t = new ATtiny85Simulation();
        W(t, DDRB, 0x13);
        W(t, OCR1C, 99); W(t, OCR1A, 30); W(t, 0x4B, 50);
        W(t, GTCCR, 0x40 | 0x20);                 // PWM1B, COM1B = 10
        W(t, TCCR1, 0x40 | 1);                    // PWM1A, COM1A = 00
        AssertTimer0Alone(t);
    }
}
