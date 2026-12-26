using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Timer/Counter0 of the ATtiny13A (DS40002307A, 11.7.4) and the ATtiny85 (2586Q, 11.7.4) in phase correct PWM with
/// TCNT0 written above OCR0x: "The timer starts counting from a value higher than the one in OCR0A, and for that reason
/// misses the Compare Match and hence the OC0A change that would have happened on the way up", since "To ensure
/// symmetry around BOTTOM the OC0x value at MAX must correspond to the result of an up-counting Compare Match". The
/// fixed TOP (0xFF, mode 1) written included, on both channels, non-inverted and inverted, written while counting up
/// and while counting down.
/// </summary>
public abstract class ATtinyTimer0WrittenAboveTheMatch
{
    protected const ushort DDRB = 0x37, TCCR0B = 0x53, TCNT0 = 0x52;
    protected abstract AvrTestSimulation New();
    protected abstract GpioPort Port(AvrTestSimulation s);
    protected abstract ushort TCCR0A { get; }
    protected abstract ushort OCR0A { get; }
    protected abstract ushort OCR0B { get; }

    static byte R(AvrTestSimulation s, ushort a) => s.Cpu.ReadData(a);
    static void W(AvrTestSimulation s, ushort a, int v) => s.Cpu.WriteData(a, (byte)v);

    // Runs until TCNT0 reads `at` while counting in the given direction
    static void RunTo(AvrTestSimulation s, int at, bool up)
    {
        for (var i = 0; i < 5000; i++)
        {
            var n = R(s, TCNT0);
            s.RunCycles(1);
            if (n == at && (R(s, TCNT0) > n) == up) return;
        }
        Assert.Fail($"never at {at}");
    }

    [TestCase(0, 0x80, true, 0xFF, TestName = "{m}(OC0A non-inverted, up, written 0xFF)")]
    [TestCase(0, 0x80, false, 0xFF, TestName = "{m}(OC0A non-inverted, down, written 0xFF)")]
    [TestCase(0, 0xC0, true, 0xFF, TestName = "{m}(OC0A inverted, up, written 0xFF)")]
    [TestCase(0, 0xC0, false, 0xFF, TestName = "{m}(OC0A inverted, down, written 0xFF)")]
    [TestCase(1, 0x20, true, 0xFF, TestName = "{m}(OC0B non-inverted, up, written 0xFF)")]
    [TestCase(1, 0x20, false, 0xFF, TestName = "{m}(OC0B non-inverted, down, written 0xFF)")]
    [TestCase(1, 0x30, true, 0xFF, TestName = "{m}(OC0B inverted, up, written 0xFF)")]
    [TestCase(1, 0x30, false, 0xFF, TestName = "{m}(OC0B inverted, down, written 0xFF)")]
    [TestCase(0, 0x80, true, 0xA0, TestName = "{m}(OC0A non-inverted, up, written 0xA0)")]
    [TestCase(1, 0x30, true, 0xA0, TestName = "{m}(OC0B inverted, up, written 0xA0)")]
    [Description("11.7.4, mode 1 (TOP = 0xFF): written above OCR0x (0x80) from below it, the counter misses the up-counting " +
                 "match, and at TOP the output takes the level that match would have given (cleared non-inverted, set " +
                 "inverted); the down-counting match then gives the other level. Written to the fixed TOP itself, the " +
                 "same, counting up or down before the write")]
    public void Mode1OutputTakesTheUpLevelAtTop(int channel, int com, bool up, int written)
    {
        var s = New();
        W(s, DDRB, 3);
        W(s, OCR0A, 0x80); W(s, OCR0B, 0x80);
        W(s, TCCR0A, com | 1);
        W(s, TCCR0B, 1);
        s.RunCycles(600);
        RunTo(s, 0x40, up);                     // below OCR0x: the down-counting level
        var inverted = (com & 0x50) != 0;
        bool Level() => Port(s).GetPinState((byte)channel) == PinState.High;
        Assert.That(Level(), Is.EqualTo(!inverted), "below OCR0x after the down-counting match");
        W(s, TCNT0, written);
        var trace = new List<(int n, bool level)>();
        for (var i = 0; i < 600; i++) { s.RunCycles(1); trace.Add((R(s, TCNT0), Level())); }
        var top = Math.Max(0, trace.FindIndex(x => x.n == 0xFF));
        var leftTop = trace.FindIndex(top, x => x.n == 0xFE);
        var downMatch = trace.FindIndex(leftTop, x => x.n == 0x7F);
        Assert.Multiple(() =>
        {
            Assert.That(trace.Take(top).Select(x => x.level), Is.All.EqualTo(!inverted), "no match on the way up");
            Assert.That(trace.Skip(leftTop).Take(downMatch - leftTop).Select(x => x.level), Is.All.EqualTo(inverted), "the up-counting level from TOP down to OCR0x");
            Assert.That(trace[downMatch].level, Is.EqualTo(!inverted), "the down-counting match");
        });
    }

    [TestCase(0x20, TestName = "{m}(non-inverted)")]
    [TestCase(0x30, TestName = "{m}(inverted)")]
    [Description("11.7.4, mode 5 (TOP = OCR0A = 0xC0, OCR0B = 0x40): TCNT0 written to 0x60 from below OCR0B while counting " +
                 "up misses the up-counting match, and OC0B takes its level at TOP")]
    public void Mode5Oc0bTakesTheUpLevelAtTop(int com)
    {
        var s = New();
        W(s, DDRB, 3);
        W(s, OCR0A, 0xC0); W(s, OCR0B, 0x40);
        W(s, TCCR0A, com | 1);
        W(s, TCCR0B, 8 | 1);
        s.RunCycles(600);
        RunTo(s, 0x20, true);
        var inverted = com == 0x30;
        bool Level() => Port(s).GetPinState(1) == PinState.High;
        Assert.That(Level(), Is.EqualTo(!inverted));
        W(s, TCNT0, 0x60);
        var trace = new List<(int n, bool level)>();
        for (var i = 0; i < 400; i++) { s.RunCycles(1); trace.Add((R(s, TCNT0), Level())); }
        var top = trace.FindIndex(x => x.n == 0xC0);
        var downMatch = trace.FindIndex(top, x => x.n == 0x3F);
        Assert.Multiple(() =>
        {
            Assert.That(trace.Take(top).Select(x => x.level), Is.All.EqualTo(!inverted), "up to TOP: no match on the way");
            Assert.That(trace.Skip(top + 1).Take(downMatch - top - 1).Select(x => x.level), Is.All.EqualTo(inverted), "the up-counting level from TOP");
            Assert.That(trace[downMatch].level, Is.EqualTo(!inverted), "the down-counting match");
        });
    }
}

[TestFixture]
public class ATtiny13Timer0WrittenAboveTheMatchTests : ATtinyTimer0WrittenAboveTheMatch
{
    protected override AvrTestSimulation New() => new ATtiny13Simulation();
    protected override GpioPort Port(AvrTestSimulation s) => ((ATtiny13Simulation)s).PortB;
    protected override ushort TCCR0A => 0x4F;
    protected override ushort OCR0A => 0x56;
    protected override ushort OCR0B => 0x49;
}

[TestFixture]
public class ATtiny85Timer0WrittenAboveTheMatchTests : ATtinyTimer0WrittenAboveTheMatch
{
    protected override AvrTestSimulation New() => new ATtiny85Simulation();
    protected override GpioPort Port(AvrTestSimulation s) => ((ATtiny85Simulation)s).PortB;
    protected override ushort TCCR0A => 0x4A;
    protected override ushort OCR0A => 0x49;
    protected override ushort OCR0B => 0x48;
}
