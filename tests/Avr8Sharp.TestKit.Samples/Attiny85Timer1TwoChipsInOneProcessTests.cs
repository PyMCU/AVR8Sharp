using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Two ATtiny85 boards in one process: Timer/Counter1 of each keeps its own state (no static mutable state, no shared
/// configuration object), so the edges one chip's PWM and dead time give do not depend on what the other runs.
/// </summary>
[TestFixture]
public class Attiny85Timer1TwoChipsInOneProcessTests
{
    // DDRB, DTPS1 = /2, DT1A = 0x35, OCR1C = 99, OCR1A = 43, TCCR1 = PWM1A | COM1A0 | CK/1 (one chip), or the PLL and
    // PCK/8 with OCR1C = 20 and normal mode (the other)
    const string PwmWithDeadTime = """
        ldi r16, 0x1B
        out 0x17, r16
        ldi r16, 1
        out 0x23, r16
        ldi r16, 0x35
        out 0x25, r16
        ldi r16, 99
        out 0x2D, r16
        ldi r16, 43
        out 0x2E, r16
        ldi r16, 0x51
        out 0x30, r16
        """;

    const string OtherSetUp = """
        ldi r16, 0x1B
        out 0x17, r16
        ldi r16, 0x0F
        out 0x25, r16
        ldi r16, 2
        out 0x27, r16
        ldi r16, 20
        out 0x2D, r16
        ldi r16, 0x9C
        out 0x30, r16
        """;

    static List<(ulong, int)> Edges(ATtiny85Simulation t)
    {
        var edges = new List<(ulong, int)>();
        t.PortB.AddListener((value, old) => edges.Add((t.Cpu.EventCycle, value & 0x1B)));
        return edges;
    }

    [Test, Description("Chapter 12 and 14 of the ATtiny25/45/85 describe one chip: a second chip in the same process, with " +
                       "another mode, clock and dead time, leaves the first chip's OC1A and inverted OC1A edges as they are " +
                       "when the first runs alone")]
    public void ASecondChipLeavesTheFirstChipsEdgesAlone()
    {
        var alone = new ATtiny85Simulation();
        alone.WithAsm(PwmWithDeadTime);
        var aloneEdges = Edges(alone);
        alone.RunCycles(1000);

        var first = new ATtiny85Simulation();
        first.WithAsm(PwmWithDeadTime);
        var second = new ATtiny85Simulation();
        second.WithAsm(OtherSetUp);
        var firstEdges = Edges(first);
        var secondEdges = Edges(second);
        for (var i = 0; i < 100; i++)
        {
            first.RunCycles(7);
            second.RunCycles(13);
            first.RunCycles(3);
        }

        Assert.Multiple(() =>
        {
            Assert.That(aloneEdges, Has.Count.GreaterThan(10), "the PWM runs");
            Assert.That(firstEdges, Is.EqualTo(aloneEdges));
            Assert.That(secondEdges.Select(e => e.Item2), Is.Not.EqualTo(firstEdges.Select(e => e.Item2)), "the other chip runs its own set-up");
        });
    }
}
