using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 datasheet (2586Q) 12.2.2 and 12.3.1, on the preset at 8 MHz: every worked row of Table 12-3, and the
/// asynchronous column of Table 12-5. The rows with the undivided PCK decide how long the counter stays at OCR1C: a
/// whole timer clock, as f_PWM = f_TCK1 / (OCR1C + 1) says, not until "the CPU clock cycle after a compare match",
/// eight PCK periods later at 8 MHz, which would give 243 kHz for the 250 kHz row and 474 kHz for the 500 kHz one.
/// </summary>
[TestFixture]
public class ATtiny85Timer1PwmFrequencyTableTests
{
    const ushort TCCR1 = 0x50, TCNT1 = 0x4F, OCR1A = 0x4E, OCR1C = 0x4D, PLLCSR = 0x47, DDRB = 0x37;
    const int PWM1A = 0x40, COM1A1 = 0x20, PCKE = 0x04, PLLE = 0x02;

    static byte R(ATtiny85Simulation t, ushort a) => t.Cpu.ReadData(a);
    static void W(ATtiny85Simulation t, ushort a, int v) => t.Cpu.WriteData(a, (byte)v);

    // 12.2.1: "first enable PLL and then wait 100 us for PLL to stabilize. Next, poll the PLOCK bit until it is set and
    // then set the PCKE bit"
    static ATtiny85Simulation WithPck()
    {
        var t = new ATtiny85Simulation();
        W(t, PLLCSR, PLLE);
        t.RunCycles(1000);
        W(t, PLLCSR, PLLE | PCKE);
        return t;
    }

    [TestCase(20, 5, 199)]
    [TestCase(30, 5, 132)]
    [TestCase(40, 4, 199)]
    [TestCase(50, 4, 159)]
    [TestCase(60, 4, 132)]
    [TestCase(70, 3, 228)]
    [TestCase(80, 3, 199)]
    [TestCase(90, 3, 177)]
    [TestCase(100, 3, 159)]
    [TestCase(110, 3, 144)]
    [TestCase(120, 3, 132)]
    [TestCase(130, 2, 245)]
    [TestCase(140, 2, 228)]
    [TestCase(150, 2, 212)]
    [TestCase(160, 2, 199)]
    [TestCase(170, 2, 187)]
    [TestCase(180, 2, 177)]
    [TestCase(190, 2, 167)]
    [TestCase(200, 2, 159)]
    [TestCase(250, 1, 255)]
    [TestCase(300, 1, 212)]
    [TestCase(350, 1, 182)]
    [TestCase(400, 1, 159)]
    [TestCase(450, 1, 141)]
    [TestCase(500, 1, 127)]
    [Description("12.2.2 Table 12-3, \"Timer/Counter1 Clock Prescale Select in the Asynchronous Mode\": each row's PWM " +
                 "frequency from its CS1[3:0] and OCR1C, by \"The frequency of the PWM will be Timer Clock 1 Frequency " +
                 "divided by (OCR1C value + 1)\" at a 64 MHz PCK; the table's frequencies are rounded to its 10 kHz and " +
                 "50 kHz steps, so the measured one is within 0.5 % of the row and exactly f_PCK / N / (OCR1C + 1)")]
    public void EveryRowOfTable12_3(int kHz, int cs, int ocr1c)
    {
        var t = WithPck();
        var oc1a = new PinEdges(t, t.PortB, 1);
        W(t, DDRB, 0x02);
        W(t, OCR1C, ocr1c);
        W(t, OCR1A, ocr1c / 2);
        W(t, TCCR1, PWM1A | COM1A1 | cs);
        var divider = 1 << (cs - 1);
        // 80 periods are 10 * N * (OCR1C + 1) CPU cycles at eight PCK periods to a cycle
        var span = 10L * divider * (ocr1c + 1);
        t.RunCycles((int)(span + span / 4 + 2000));
        var rises = oc1a.Rises.Where(c => c > 1500).ToList();
        Assert.That(rises.Count, Is.GreaterThan(80));
        var measured = (long)(rises[80] - rises[0]);
        var frequency = 8e6 * 80 / measured;
        Assert.Multiple(() =>
        {
            Assert.That(measured, Is.InRange(span - 1, span + 1), "80 periods of N * (OCR1C + 1) PCK clocks");
            Assert.That(frequency, Is.EqualTo(kHz * 1000.0).Within(0.5).Percent, "the row's frequency");
        });
    }

    [TestCase(1, 80)]
    [TestCase(2, 40)]
    [TestCase(3, 20)]
    [Description("12.3.1 Table 12-5, asynchronous column: CS1 = 0001 PCK, 0010 PCK/2, 0011 PCK/4, counts in ten 8 MHz CPU cycles")]
    public void AsynchronousSelectionsAboveTheCpuClock(int cs, int counts)
    {
        var t = WithPck();
        W(t, TCCR1, cs);
        t.RunCycles(20);
        var a = R(t, TCNT1);
        t.RunCycles(10);
        Assert.That((R(t, TCNT1) - a) & 0xFF, Is.EqualTo(counts));
    }

    [TestCase(4)]
    [TestCase(5)]
    [TestCase(6)]
    [TestCase(7)]
    [TestCase(8)]
    [TestCase(9)]
    [TestCase(10)]
    [TestCase(11)]
    [TestCase(12)]
    [TestCase(13)]
    [TestCase(14)]
    [TestCase(15)]
    [Description("12.3.1 Table 12-5, asynchronous column: CS1 = 0100 to 1111 select PCK/8 to PCK/16384: one count every " +
                 "2^(CS1 - 1) / 8 CPU cycles at 8 MHz, the time between two counts")]
    public void AsynchronousSelectionsFromPckOver8ToPckOver16384(int cs)
    {
        var t = WithPck();
        W(t, TCCR1, cs);
        var period = (1 << (cs - 1)) / 8;
        // to the first count, then from one count to the next
        Next(t, period * 2 + 10);
        Assert.Multiple(() =>
        {
            Assert.That(Next(t, period * 2 + 10), Is.EqualTo(period));
            Assert.That(Next(t, period * 2 + 10), Is.EqualTo(period));
        });
    }

    static int Next(ATtiny85Simulation t, int limit)
    {
        var start = R(t, TCNT1);
        for (var i = 1; i <= limit; i++)
        {
            t.RunCycles(1);
            if (R(t, TCNT1) != start) return i;
        }
        return -1;
    }
}
