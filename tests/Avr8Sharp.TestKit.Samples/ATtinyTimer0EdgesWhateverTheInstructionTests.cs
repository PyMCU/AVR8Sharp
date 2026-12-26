using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The ATtiny85's Timer/Counter0 (Timer.cs, shared with the other chips) moves with its clock, not with the instruction the
/// CPU runs: the same writes at the same cycles give the same counts and output edges whether the CPU then runs NOPs or
/// two-cycle RJMPs.
/// </summary>
[TestFixture]
public class ATtinyTimer0EdgesWhateverTheInstructionTests
{
    private static string Repeat(string s, int n) => string.Concat(Enumerable.Repeat(s, n));

    [TestCase(0)]
    [TestCase(1)]
    [Description("11.7.3: fast PWM, COM0A1:0 = 10: OC0A cleared on the compare match, set at BOTTOM: the edges of PB0 come on " +
                 "the same cycles with the CPU on NOPs and on a loop of RJMPs, in either phase")]
    public void Timer0PwmEdgesDoNotDependOnTheInstruction(int shift)
    {
        var setup = "ldi r16, 0x01\nout 0x17, r16\nldi r16, 43\nout 0x29, r16\nldi r16, 0x83\nout 0x2A, r16\nldi r16, 0x01\nout 0x33, r16\n" +
                    (shift == 1 ? "nop\n" : "");
        var reference = Edges(setup + Repeat("nop\n", 800));
        var looped = Edges(setup);
        Assert.That(reference, Has.Count.GreaterThan(3), "the PWM runs");
        Assert.That(looped, Is.EqualTo(reference));
    }

    [TestCase("nop\nnop\n")]
    [TestCase("rjmp .+0\n")]
    [Description("11.4 and 11.7.1: TCCR0B = clk/1 written by OUT in cycle 1, then TCNT0 = 50 written by OUT in cycle 22 with the " +
                 "counter running; whether the cycles after each write are NOP NOP or RJMP .+0, IN TCNT0 reads the same values " +
                 "(10 and 11 in cycles 12 and 13; 52 and 53 in cycles 25 and 26)")]
    public void Timer0CountsWhateverTheNextInstruction(string pair)
    {
        var t = new ATtiny85Simulation();
        t.WithAsm("ldi r16, 1\nout 0x33, r16\n" + Repeat(pair, 5) + "in r20, 0x32\nin r21, 0x32\n" + Repeat("nop\n", 7) +
                  "ldi r17, 50\nout 0x32, r17\n" + pair + "in r22, 0x32\nin r23, 0x32\nloop: rjmp loop\n");
        t.RunCycles(100);
        var d = t.Cpu.Mmio.Data;
        Assert.That(new[] { d[20], d[21], d[22], d[23] }, Is.EqualTo(new byte[] { 10, 11, 52, 53 }));
    }

    private static List<(ulong Cycle, int Pin, bool High)> Edges(string program)
    {
        var t = new ATtiny85Simulation();
        t.WithAsm(program + "loop: rjmp loop\n");
        var edges = new List<(ulong, int, bool)>();
        t.PortB.AddListener((value, old) =>
        {
            for (var pin = 0; pin < 5; pin++)
                if (((value ^ old) & (1 << pin)) != 0) edges.Add((t.Cpu.EventCycle, pin, (value & (1 << pin)) != 0));
        });
        t.RunCycles(700);
        return edges;
    }
}
