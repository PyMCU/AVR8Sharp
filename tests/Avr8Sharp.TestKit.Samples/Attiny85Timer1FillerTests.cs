using System.Text;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// What Timer/Counter1 of the ATtiny25/45/85 does is a function of its own clock and of the cycles its registers are
/// written in, not of the instructions that run meanwhile: Figure 12-2 gives the synchronisation delays in clock cycles,
/// Table 12-5 clocks the counter from CK or PCK, and chapter 14's dead time counter counts the Timer/Counter1 clock.
/// One program shape, the same writes at the same cycles, and between them fourteen cycles of filler of one kind:
/// NOPs, RJMP .+0 (two cycles), LPM (three), RCALL and RET (three and four), LDS and STS of SRAM (two each, their access in
/// the second). TCNT1 and TIFR are read by IN at the same cycles in every program, the pin edges are dated by
/// Cpu.EventCycle in a listener, and all of it must be the same for every filler. An interrupt entry and RETI, and SLEEP
/// in idle, move the reads; for them the dated edges must be the same.
/// </summary>
[TestFixture]
public class Attiny85Timer1FillerTests
{
    public enum Filler { Nop, Rjmp, Lpm, RcallRet, Lds, Sts }

    public enum Setup { CkPwmDeadTime, PckPwm, Attiny15Pwm, CkOver8Ctc, Psr1EachPeriod, FlagClearEachPeriod }

    private static string FillerCode(Filler f) => f switch
    {
        Filler.Nop => Repeat("nop\n", 14),
        Filler.Rjmp => Repeat("rjmp .+0\n", 7),
        Filler.Lpm => Repeat("lpm\n", 4) + "nop\nnop\n",
        Filler.RcallRet => Repeat("rcall sub\n", 2),   // 3 + 4 each
        Filler.Lds => Repeat("lds r2, 0x0180\n", 7),
        Filler.Sts => Repeat("sts 0x0180, r2\n", 7),
        _ => throw new ArgumentOutOfRangeException(nameof(f)),
    };

    private static string Repeat(string s, int n) => string.Concat(Enumerable.Repeat(s, n));

    // The writes that set the timer up, the same in every program; then 24 periods of 14 filler cycles, the two reads and
    // their stores (6 cycles), and for some set-ups one more write (1 cycle)
    private static string Program(Setup setup, Filler filler)
    {
        var src = new StringBuilder();
        src.AppendLine("rjmp main");
        src.AppendLine("sub: ret");
        src.AppendLine("main:");
        src.AppendLine("ldi r26, 0x00\nldi r27, 0x01");   // X = 0x100, where the reads go
        src.AppendLine("ldi r16, 0x1b\nout 0x17, r16");    // DDRB: PB0, PB1, PB3, PB4
        switch (setup)
        {
            case Setup.CkPwmDeadTime:
                src.AppendLine("ldi r16, 0x23\nout 0x25, r16");   // DT1A: DT1AH = 2, DT1AL = 3
                src.AppendLine("ldi r16, 39\nout 0x2d, r16\nldi r16, 17\nout 0x2e, r16\nldi r16, 0x51\nout 0x30, r16");
                break;
            case Setup.PckPwm:
                src.AppendLine("ldi r16, 0x02\nout 0x27, r16\nnop\nnop\nldi r16, 0x06\nout 0x27, r16");
                src.AppendLine("ldi r16, 0x11\nout 0x25, r16");   // one dead time clock each way, of PCK
                src.AppendLine("ldi r16, 199\nout 0x2d, r16\nldi r16, 77\nout 0x2e, r16\nldi r16, 0x52\nout 0x30, r16");
                break;
            case Setup.Attiny15Pwm:
                src.AppendLine("ldi r16, 49\nout 0x2d, r16\nldi r16, 20\nout 0x2e, r16\nldi r16, 0x63\nout 0x30, r16"); // PCK/4
                break;
            case Setup.CkOver8Ctc:
            case Setup.Psr1EachPeriod:
                src.AppendLine("ldi r16, 9\nout 0x2d, r16\nldi r16, 4\nout 0x2e, r16\nldi r16, 0x94\nout 0x30, r16"); // CTC1, COM1A = 01, CK/8
                break;
            case Setup.FlagClearEachPeriod:
                src.AppendLine("ldi r16, 5\nout 0x2d, r16\nldi r16, 3\nout 0x2e, r16\nldi r16, 0x81\nout 0x30, r16"); // CTC1, CK/1
                break;
        }
        src.AppendLine("ldi r18, 0x02\nldi r19, 0x44");   // PSR1; OCF1A | TOV1
        for (var i = 0; i < 24; i++)
        {
            src.Append(FillerCode(filler));
            src.AppendLine("in r20, 0x2f\nin r21, 0x38\nst X+, r20\nst X+, r21");
            if (setup == Setup.Psr1EachPeriod) src.AppendLine("out 0x2c, r18");
            if (setup == Setup.FlagClearEachPeriod) src.AppendLine("out 0x38, r19");
        }
        src.AppendLine("loop: rjmp loop");
        return src.ToString();
    }

    private static ATtiny85Simulation Board(Setup setup)
    {
        var t = new ATtiny85Simulation();
        if (setup == Setup.Attiny15Pwm)
        {
            t.WithFrequency(1_600_000);
            t.SelfProgramming.LowFuse = 0xe3;
        }
        return t;
    }

    private static (byte[] Reads, List<(ulong, int, bool)> Edges) Run(Setup setup, string program)
    {
        var t = Board(setup);
        t.WithAsm(program);
        var edges = new List<(ulong, int, bool)>();
        t.PortB.AddListener((value, old) =>
        {
            for (var pin = 0; pin < 5; pin++)
                if (((value ^ old) & (1 << pin)) != 0) edges.Add((t.Cpu.EventCycle, pin, (value & (1 << pin)) != 0));
        });
        t.RunCycles(1200);
        return (t.Cpu.Mmio.Data[0x100..0x130].ToArray(), edges);
    }

    [Test, Description("The same writes at the same cycles: TCNT1 and TIFR read at the same cycles and the dated pin edges are the same whatever fills the cycles between")]
    public void TheTimerDoesNotDependOnTheInstructions([Values] Setup setup, [Values] Filler filler)
    {
        var reference = Run(setup, Program(setup, Filler.Nop));
        Assert.That(reference.Reads.Distinct().Count(), Is.GreaterThan(2), "the counter runs");
        var run = Run(setup, Program(setup, filler));
        Assert.Multiple(() =>
        {
            Assert.That(run.Reads, Is.EqualTo(reference.Reads), "TCNT1 and TIFR");
            Assert.That(run.Edges, Is.EqualTo(reference.Edges), "the pin edges and their cycles");
        });
    }

    // Timer/Counter0 overflows every 256 cycles (clk/1) and its routine is RETI alone; in idle the CPU sleeps until it
    private static string WithInterrupts(Setup setup, bool sleep)
    {
        var p = Program(setup, Filler.Nop);
        var main = p.IndexOf("main:", StringComparison.Ordinal) + "main:".Length;
        p = p[..main] + "\nldi r16, 0x02\nout 0x39, r16\nldi r16, 0x01\nout 0x33, r16\nsei\n" +
            (sleep ? "ldi r16, 0x20\nout 0x35, r16\n" : "") + p[main..];
        // vector 5, TIMER0_OVF: rjmp main at 0, then four words to reach it
        p = p.Replace("rjmp main\nsub: ret\n", "rjmp main\nreti\nreti\nreti\nreti\nreti\nsub: ret\n");
        if (sleep) p = p.Replace("loop: rjmp loop", "loop: sleep\nrjmp loop");
        return p;
    }

    [Test, Description("An interrupt entry and RETI of another peripheral, or SLEEP in idle, between the writes: the dated pin edges of Timer/Counter1 are those of the program without them")]
    public void InterruptEntriesAndSleepLeaveTheEdges([Values(Setup.CkPwmDeadTime, Setup.PckPwm, Setup.Attiny15Pwm, Setup.CkOver8Ctc)] Setup setup, [Values(false, true)] bool sleep)
    {
        var reference = Run(setup, Program(setup, Filler.Nop)).Edges;
        var run = Run(setup, WithInterrupts(setup, sleep)).Edges;
        // The set-up of Timer/Counter0 shifts the writes by its instructions: compare from the timer's own first edge
        Assert.That(reference, Has.Count.GreaterThan(4), "the outputs move");
        var shift = (long)run[0].Item1 - (long)reference[0].Item1;
        // Over the span both runs cover: the shifted one ends its 1200 cycles that much earlier in the timer's time
        var end = Math.Min((long)reference[^1].Item1, (long)run[^1].Item1 - shift);
        var a = run.Select(e => ((long)e.Item1 - shift, e.Item2, e.Item3)).Where(e => e.Item1 <= end).ToList();
        var b = reference.Select(e => ((long)e.Item1, e.Item2, e.Item3)).Where(e => e.Item1 <= end).ToList();
        Assert.That(a, Is.EqualTo(b));
    }
}
