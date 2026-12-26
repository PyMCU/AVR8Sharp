using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 Timer/Counter1: what a TCCR1 or TCNT1 write starts reaches the counter after the synchronisation delays
/// of Figure 12-2 (1/2 CK + 1 CK in, 1 CK + 1/2 CK out, on CK), counted in clock cycles; 12.3.3: the TCNT1 write "is delayed
/// by 1.5 CPU clock cycles"; Table 12-5, CS13:0 = 0001: the counter is clocked by CK. None of it depends on the instruction
/// the CPU runs meanwhile: a program with RJMP .+0 in place of NOP NOP reads the same TCNT1 at the same cycle.
/// </summary>
[TestFixture]
public class Attiny85Timer1InstructionIndependenceTests
{
    private static (byte, byte) Read(string program)
    {
        var t = new ATtiny85Simulation();
        t.WithAsm(program + "loop: rjmp loop\n");
        t.RunCycles(200);
        return (t.Cpu.Mmio.Data[20], t.Cpu.Mmio.Data[21]);
    }

    private static string Repeat(string s, int n) => string.Concat(Enumerable.Repeat(s, n));

    // TCCR1 = PWM1A | CK/1 written in cycle 3: NOP 0, NOP 1, LDI 2, OUT 3; or NOP 0, LDI 1, STS 2-3
    private static string Start(bool sts) => sts ? "nop\nldi r16, 0x41\nsts 0x50, r16\n" : "nop\nnop\nldi r16, 0x41\nout 0x30, r16\n";

    [TestCase(false, "nop\nnop\n")]
    [TestCase(false, "rjmp .+0\n")]
    [TestCase(true, "nop\nnop\n")]
    [TestCase(true, "rjmp .+0\n")]
    [Description("Figure 12-2 and Table 12-5 (CK): TCCR1 = PWM1A | CK/1 written in cycle 3, by OUT or by STS whose second cycle " +
                 "is 3; then ten pairs of cycles, NOP NOP or RJMP .+0; IN TCNT1 in cycles 24 and 25 reads 17 and 18 either way " +
                 "(the values of the NOP program, which the committed firmware tests pin)")]
    public void ClockSelectStartsTheCounterWhateverTheNextInstruction(bool sts, string pair)
    {
        Assert.That(Read(Start(sts) + Repeat(pair, 10) + "in r20, 0x2F\nin r21, 0x2F\n"), Is.EqualTo(((byte)17, (byte)18)));
    }

    [TestCase(false, "nop\nnop\n")]
    [TestCase(false, "rjmp .+0\n")]
    [TestCase(true, "nop\nnop\n")]
    [TestCase(true, "rjmp .+0\n")]
    [Description("12.3.3: the TCNT1 write \"is delayed by 1.5 CPU clock cycles\" (Figure 12-2): with the counter running at CK/1, " +
                 "TCNT1 = 50 written in cycle 25, by OUT or by STS whose second cycle is 25; cycles 26 and 27 are NOP NOP or " +
                 "RJMP .+0; IN TCNT1 in cycle 28 reads 21 and in cycle 29 reads 50 either way")]
    public void TcntWriteLandsWhateverTheNextInstruction(bool sts, string pair)
    {
        var write = sts ? Repeat("nop\n", 19) + "ldi r17, 50\nsts 0x4F, r17\n" : Repeat("nop\n", 20) + "ldi r17, 50\nout 0x2F, r17\n";
        Assert.That(Read(Start(false) + write + pair + "in r20, 0x2F\nin r21, 0x2F\n"), Is.EqualTo(((byte)21, (byte)50)));
    }

    [TestCase(0)]
    [TestCase(1)]
    [Description("12.2.2, Table 12-1 COM1A1:0 = 01: OC1A cleared on the compare match with OCR1A, set at $00, inverted OC1A the " +
                 "opposite: the edges of PB1 and PB0 come on the same cycles whether the CPU runs NOPs or a loop of RJMPs after " +
                 "the TCCR1 write (with a leading NOP or not, so that the loop starts in either phase)")]
    public void PwmEdgesDoNotDependOnTheInstruction(int shift)
    {
        var setup = "ldi r16, 0x03\nout 0x17, r16\nldi r16, 99\nout 0x2D, r16\nldi r16, 43\nout 0x2E, r16\nldi r16, 0x51\nout 0x30, r16\n" +
                    (shift == 1 ? "nop\n" : "");
        var reference = Edges(setup + Repeat("nop\n", 800));
        var looped = Edges(setup);
        Assert.That(reference, Has.Count.GreaterThan(8), "the PWM runs");
        Assert.That(looped, Is.EqualTo(reference));
    }

    [TestCase("nop\nnop\n")]
    [TestCase("rjmp .+0\n")]
    [Description("13.3.3 (ATtiny15 mode, CKSEL = 0011): the TCNT1 write is delayed by one CPU clock cycle in synchronous mode " +
                 "(Figure 13-2); TCCR1 = PWM1A | CK (CS1 = 0101) written by OUT in cycle 3, ten pairs of cycles, NOP NOP or " +
                 "RJMP .+0, then IN TCNT1 in cycles 24 and 25: the same values either way, those of the NOP program")]
    public void Attiny15ModeCountsWhateverTheNextInstruction(string pair)
    {
        (byte, byte) Run(string p)
        {
            var t = new ATtiny85Simulation();
            t.WithFrequency(1_600_000);
            t.SelfProgramming.LowFuse = 0xe3;
            t.WithAsm("nop\nnop\nldi r16, 0x45\nout 0x30, r16\n" + Repeat(p, 10) + "in r20, 0x2F\nin r21, 0x2F\nloop: rjmp loop\n");
            t.RunCycles(200);
            return (t.Cpu.Mmio.Data[20], t.Cpu.Mmio.Data[21]);
        }
        var reference = Run("nop\nnop\n");
        Assert.That(reference.Item2, Is.Not.Zero, "the counter runs");
        Assert.That(Run(pair), Is.EqualTo(reference));
    }

    internal static List<(ulong Cycle, int Pin, bool High)> Edges(string program)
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
