using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 datasheet (2586Q) chapter 12 on the preset: the "disconnected" rows of Tables 12-1, 12-4 and 12-6 with
/// the port driving the pin high (OC1x is low after a reset, so a low pin shows nothing), Table 12-2 on channel B, and
/// a counter that passes OCR1C with CTC1 cleared. Lines the earlier ledgers closed with tests that did not show them.
/// </summary>
[TestFixture]
public class ATtiny85Timer1DisconnectAndChannelBTests
{
    const ushort TCCR1 = 0x50, GTCCR = 0x4C, TCNT1 = 0x4F, OCR1A = 0x4E, OCR1B = 0x4B, OCR1C = 0x4D, TIFR = 0x58;
    const ushort DDRB = 0x37, PORTB = 0x38;
    const int CTC1 = 0x80, PWM1A = 0x40, PWM1B = 0x40, COM1A0 = 0x10, COM1B0 = 0x10, OCF1A = 0x40, TOV1 = 0x04;

    static byte R(ATtiny85Simulation t, ushort a) => t.Cpu.ReadData(a);
    static void W(ATtiny85Simulation t, ushort a, int v) => t.Cpu.WriteData(a, (byte)v);
    static bool High(ATtiny85Simulation t, int pin) => t.PortB.GetPinState((byte)pin) == PinState.High;

    [Test(Description = "12.3.1 CTC1: \"If the control bit is cleared, Timer/Counter1 continues counting and is unaffected " +
                        "by a compare match\": with OCR1C = 9 the counter runs on through 10 to $FF, and TOV1 comes only at " +
                        "the wrap from $FF (12.2: \"In the normal mode an overflow interrupt (TOV1) is generated when " +
                        "Timer/Counter1 counts from $FF to $00\")")]
    public void NormalModeCountsPastOcr1c()
    {
        var t = new ATtiny85Simulation();
        W(t, OCR1C, 9);
        W(t, TCCR1, 1);
        var max = 0;
        var tov1At = -1;
        for (var i = 0; i < 300 && tov1At < 0; i++)
        {
            t.RunCycles(1);
            var n = R(t, TCNT1);
            if (n > max) max = n;
            if ((R(t, TIFR) & TOV1) != 0) tov1At = n;
        }
        Assert.Multiple(() =>
        {
            Assert.That(max, Is.EqualTo(255), "past OCR1C to $FF");
            Assert.That(tov1At, Is.EqualTo(0), "TOV1 with the count at $00 after $FF");
        });
    }

    [TestCase(true, Description = "12.2.2 Table 12-1, COM1A1:0 = 00 in PWM mode: \"OC1x not connected\" for OC1A and its " +
                                  "inverse: PB1 and PB0 stay at PORTB = 1 through the matches of PWM1A")]
    [TestCase(false, Description = "12.2.2 Table 12-1, COM1B1:0 = 00 in PWM mode: OC1B (PB4) and its inverse (PB3) stay at PORTB = 1")]
    public void PwmWithCom00LeavesBothPinsToPortb(bool channelA)
    {
        var t = new ATtiny85Simulation();
        W(t, DDRB, 0x1B);
        W(t, PORTB, 0x1B);
        W(t, OCR1C, 20);
        W(t, OCR1A, 10);
        W(t, OCR1B, 10);
        if (channelA) W(t, TCCR1, PWM1A | 1);
        else
        {
            W(t, GTCCR, PWM1B);
            W(t, TCCR1, 1);
        }
        var matches = 0;
        for (var i = 0; i < 200; i++)
        {
            t.RunCycles(1);
            if ((R(t, TIFR) & (channelA ? OCF1A : 0x20)) != 0)
            {
                matches++;
                W(t, TIFR, 0x60);
            }
            Assert.That(High(t, channelA ? 1 : 4) && High(t, channelA ? 0 : 3), Is.True, $"cycle {i}");
        }
        Assert.That(matches, Is.GreaterThan(5), "the compare matches happen");
    }

    [TestCase(true, Description = "12.3.1 Table 12-4, COM1A1:0 = 00: \"Timer/Counter Comparator A disconnected from output " +
                                  "pin OC1A\": PB1 stays at PORTB = 1 through the matches of normal mode")]
    [TestCase(false, Description = "12.3.2 Table 12-6, COM1B1:0 = 00: \"Timer/Counter Comparator B disconnected from output " +
                                   "pin OC1B\": PB4 stays at PORTB = 1")]
    public void NormalModeWithCom00LeavesThePinToPortb(bool channelA)
    {
        var t = new ATtiny85Simulation();
        W(t, DDRB, 0x12);
        W(t, PORTB, 0x12);
        W(t, OCR1C, 20);
        W(t, OCR1A, 10);
        W(t, OCR1B, 10);
        W(t, TCCR1, CTC1 | 1);
        for (var i = 0; i < 200; i++)
        {
            t.RunCycles(1);
            Assert.That(High(t, channelA ? 1 : 4), Is.True, $"cycle {i}");
        }
        // and the same pin follows the comparator once connected (toggle)
        if (channelA) W(t, TCCR1, CTC1 | COM1A0 | 1);
        else W(t, GTCCR, COM1B0);
        var edges = new PinEdges(t, t.PortB, channelA ? 1 : 4);
        t.RunCycles(200);
        Assert.That(edges.Edges.Count, Is.GreaterThan(5));
    }

    [Test(Description = "12.3.2 FOC1A: \"The automatic action programmed in COM1A1 and COM1A0 takes place as if a compare " +
                        "match had occurred, but no interrupt is generated. The FOC1A bit always reads as zero\": in normal " +
                        "mode with OCIE1A set, COM1A = 01 toggles PB1 twice and OCF1A stays clear, the counter stopped")]
    public void Foc1aInNormalModeSetsNoFlag()
    {
        var t = new ATtiny85Simulation();
        W(t, DDRB, 0x02);
        W(t, 0x59, 0x40); // TIMSK: OCIE1A
        W(t, TCCR1, COM1A0);
        W(t, GTCCR, 0x04);
        Assert.That(R(t, GTCCR), Is.Zero, "FOC1A reads zero");
        t.RunCycles(5);
        var first = High(t, 1);
        W(t, GTCCR, 0x04);
        t.RunCycles(5);
        Assert.Multiple(() =>
        {
            Assert.That(first, Is.True, "toggled from the low of the reset");
            Assert.That(High(t, 1), Is.False, "toggled back");
            Assert.That(R(t, TIFR) & OCF1A, Is.Zero, "no OCF1A");
        });
    }

    [TestCase(0x10, 0, false, true, Description = "Table 12-2 on channel B: COM1B = 01, OCR1B = $00: OC1B L, inverted OC1B H")]
    [TestCase(0x10, 20, true, false, Description = "Table 12-2 on channel B: COM1B = 01, OCR1B = OCR1C: OC1B H, inverted OC1B L")]
    [TestCase(0x20, 0, false, null, Description = "Table 12-2 on channel B: COM1B = 10, $00: OC1B L, inverted not connected")]
    [TestCase(0x20, 20, true, null, Description = "Table 12-2 on channel B: COM1B = 10, OCR1C: OC1B H, inverted not connected")]
    [TestCase(0x30, 0, true, null, Description = "Table 12-2 on channel B: COM1B = 11, $00: OC1B H, inverted not connected")]
    [TestCase(0x30, 20, false, null, Description = "Table 12-2 on channel B: COM1B = 11, OCR1C: OC1B L, inverted not connected")]
    public void Table12_2OnChannelB(int com, int ocr1b, bool oc1b, bool? inverted)
    {
        var t = new ATtiny85Simulation();
        W(t, DDRB, 0x18);
        // PB3 high from the port: "not connected" leaves it there
        W(t, PORTB, 0x08);
        W(t, OCR1C, 20);
        W(t, OCR1B, ocr1b);
        W(t, GTCCR, PWM1B | com);
        W(t, TCCR1, 1);
        t.RunCycles(10);
        for (var i = 0; i < 100; i++)
        {
            t.RunCycles(1);
            Assert.That(High(t, 4), Is.EqualTo(oc1b), $"OC1B, cycle {i}");
            Assert.That(High(t, 3), Is.EqualTo(inverted ?? true), $"inverted OC1B, cycle {i}");
        }
    }
}
