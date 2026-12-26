using System.Text;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Firmware for chapter 14, "Dead Time Generator", of the ATtiny25/45/85: a straight run of one-cycle instructions (and
/// STS, two) from cycle 0 that ends with OUT TCCR1 in cycle S, then the NOPs of the empty flash. Edges of OC1A (PB1),
/// inverted OC1A (PB0), OC1B (PB4) and inverted OC1B (PB3) are dated as the port dates them, Cpu.EventCycle: an edge
/// dated E is the level from the start of cycle E, and IN PINB reads it from E + 1 (PinLandingRouteTests). Timer/Counter1
/// started at CK/1 in S has the count k on the clock dated S + 3 + k: the compare match with OCR1x is dated
/// M = S + 3 + OCR1x and the wrap after OCR1C is dated S + 4 + OCR1C.
/// </summary>
internal static class DeadTimeFirmware
{
    public const int DTPS1 = 0x23, DT1A = 0x25, DT1B = 0x24, TCCR1 = 0x30, GTCCR = 0x2C, OCR1A = 0x2E, OCR1B = 0x2B,
        OCR1C = 0x2D, DDRB = 0x17, PINB = 0x16, PLLCSR = 0x27;

    /// <summary>A program of straight-line instructions whose cycles are counted as they are added.</summary>
    public sealed class Program
    {
        private readonly StringBuilder _src = new();
        public int Cycles { get; private set; }
        public bool Counted { get; private set; } = true;

        public Program Asm(string line, int cycles) { _src.AppendLine(line); Cycles += cycles; return this; }
        /// <summary>Code whose cycles are not counted (a polling loop): Cycles means nothing after it.</summary>
        public Program Uncounted(string code) { _src.AppendLine(code); Counted = false; return this; }
        public Program Nops(int n) { for (var i = 0; i < n; i++) Asm("nop", 1); return this; }

        /// <summary>LDI then OUT, or LDI then STS: returns the cycle of the OUT, or of the STS's second cycle.</summary>
        public int Write(int io, int value, bool sts = false, string reg = "r16")
        {
            Asm($"ldi {reg}, {value}", 1);
            if (sts) Asm($"sts {io + 0x20}, {reg}", 2);
            else Asm($"out {io}, {reg}", 1);
            return Cycles - 1;
        }

        /// <summary>Pads with NOPs so that the next instruction starts in <paramref name="cycle"/>.</summary>
        public Program PadTo(int cycle)
        {
            Assert.That(cycle, Is.GreaterThanOrEqualTo(Cycles), "the program is already past that cycle");
            return Nops(cycle - Cycles);
        }

        public override string ToString() => _src.ToString();
    }

    public sealed record Edge(ulong Cycle, int Pin, bool High);

    /// <summary>Runs the program and returns the edges of PB0, PB1, PB3 and PB4, and the board.</summary>
    public static List<Edge> Run(Program program, long cycles, out ATtiny85Simulation sim)
    {
        var t = new ATtiny85Simulation();
        t.WithAsm(program.ToString());
        var edges = new List<Edge>();
        t.PortB.AddListener((value, old) =>
        {
            foreach (var pin in new[] { 0, 1, 3, 4 })
            {
                if (((value ^ old) & (1 << pin)) != 0) edges.Add(new Edge(t.Cpu.EventCycle, pin, (value & (1 << pin)) != 0));
            }
        });
        t.RunCycles(cycles);
        sim = t;
        return edges;
    }

    /// <summary>
    /// Figure 14-2 as a reference: OC1x is PWM1x AND "the counter has counted to zero", inverted OC1x is NOT PWM1x AND
    /// the same; the counter starts at each edge of PWM1x with DT1xH (rising edge) or DT1xL (falling edge) prescaled
    /// clocks, here <paramref name="high"/> and <paramref name="low"/> cycles. PWM1x edges: up at each of
    /// <paramref name="ups"/>, down at each of <paramref name="downs"/>. Returns the edges of both outputs dated from
    /// <paramref name="from"/> (inclusive) to <paramref name="to"/> (exclusive).
    /// </summary>
    public static List<Edge> Reference(IEnumerable<long> ups, IEnumerable<long> downs, long high, long low, int pin,
        int invertedPin, long from, long to)
    {
        var pwm = ups.Select(c => (Cycle: c, Up: true)).Concat(downs.Select(c => (Cycle: c, Up: false)))
            .OrderBy(e => e.Cycle).ToList();
        (bool, bool) Levels(long c)
        {
            var last = pwm.LastOrDefault(e => e.Cycle <= c);
            if (last == default) return (false, false);
            return last.Up ? (c - last.Cycle >= high, false) : (false, c - last.Cycle >= low);
        }

        var edges = new List<Edge>();
        var before = Levels(from - 1);
        for (var c = from; c < to; c++)
        {
            var now = Levels(c);
            if (now.Item1 != before.Item1) edges.Add(new Edge((ulong)c, pin, now.Item1));
            if (now.Item2 != before.Item2) edges.Add(new Edge((ulong)c, invertedPin, now.Item2));
            before = now;
        }
        return edges.OrderBy(e => e.Cycle).ThenBy(e => e.Pin).ToList();
    }

    public static List<Edge> Window(IEnumerable<Edge> edges, IEnumerable<int> pins, long from, long to) =>
        edges.Where(e => pins.Contains(e.Pin) && (long)e.Cycle >= from && (long)e.Cycle < to)
            .OrderBy(e => e.Cycle).ThenBy(e => e.Pin).ToList();
}

[TestFixture]
public class Attiny85DeadTimeByFirmwareTests
{
    const int Ocr1c = 99, Period = Ocr1c + 1, Ocr = 43;

    // DDRB, DTPS1, DT1x, OCR1C, OCR1x (and GTCCR for channel B), then OUT TCCR1 in S; returns S
    static int Setup(DeadTimeFirmware.Program p, bool channelA, int dtps1, int dt, bool sts, int com = 1, int cs = 1,
        int ocr = Ocr)
    {
        p.Write(DeadTimeFirmware.DDRB, 0x1B);
        p.Write(DeadTimeFirmware.DTPS1, dtps1, sts);
        p.Write(channelA ? DeadTimeFirmware.DT1A : DeadTimeFirmware.DT1B, dt, sts);
        p.Write(DeadTimeFirmware.OCR1C, Ocr1c);
        p.Write(channelA ? DeadTimeFirmware.OCR1A : DeadTimeFirmware.OCR1B, ocr);
        if (!channelA) p.Write(DeadTimeFirmware.GTCCR, 0x40 | com << 4);
        return p.Write(DeadTimeFirmware.TCCR1, (channelA ? 0x40 | com << 4 : 0) | cs);
    }

    [Test, Description("14: \"Depending on the edge, one of the transitions on the rising edges, OC1x or inverted OC1x is " +
                       "delayed until the counter has counted to zero ... The counter is loaded with a 4-bit DT1xH or DT1xL " +
                       "value ... depending on the edge of the PWM generator output\"; Figure 14-2 (each output is PWM1x, or " +
                       "its complement, AND the counter at zero), Figure 14-3 (falling edges at once); 14.1.1 Table 14-1 " +
                       "(DTPS1 00 1x, 01 2x, 10 4x, 11 8x); 14.1.2 and 14.1.3 (DT1xH for OC1x, DT1xL for inverted OC1x, zero to " +
                       "fifteen prescaled clocks); 14.1.1 \"divide the Timer/Counter1 clock (PCK or CK)\": here CK. DTPS1 and " +
                       "DT1x written by OUT or STS before the timer starts; every edge of both outputs over two periods dated " +
                       "against the compare match M = S + 3 + OCR1x and the wrap S + 4 + OCR1C, so an edge one cycle early or " +
                       "late fails. With DT1xH x prescaler above the 43 clocks of the pulse, OC1x stays low")]
    public void EdgesOnCk([Values(true, false)] bool channelA, [Values(0, 1, 2, 3)] int dtps1,
        [Values(0x00, 0xF0, 0x0F, 0xFF, 0x5A, 0x11)] int dt, [Values(false, true)] bool sts)
    {
        var p = new DeadTimeFirmware.Program();
        var s = Setup(p, channelA, dtps1, dt, sts);
        var edges = DeadTimeFirmware.Run(p, s + 3 * Period + 200, out _);
        var scale = 1 << dtps1;
        long high = (dt >> 4) * scale, low = (dt & 15) * scale;
        Assert.That(high != Ocr && low != Period - Ocr, "no dead time ends on the opposite edge");
        var (pin, inv) = channelA ? (1, 0) : (4, 3);
        var downs = Enumerable.Range(0, 4).Select(k => (long)(s + 3 + Ocr + k * Period)).ToList();
        var ups = Enumerable.Range(0, 4).Select(k => (long)(s + 4 + Ocr1c + k * Period)).ToList();
        var from = downs[1];
        var to = from + 2 * Period;
        var expected = DeadTimeFirmware.Reference(ups, downs, high, low, pin, inv, from, to);
        Assert.That(DeadTimeFirmware.Window(edges, [pin, inv], from, to), Is.EqualTo(expected));
    }

    [Test, Description("Figure 14-2 and Table 12-1: the dead time generator sits between PWM1x and OC1x whatever COM1x1:0 " +
                       "selects. COM1A = 10 (OC1A only, inverted OC1A not connected): the rise of OC1A at the wrap is held back " +
                       "by DT1AH and PB0 stays with PORTB; COM1A = 11 (OC1A set on compare match, cleared at $00): PWM1A rises " +
                       "at the match, so OC1A rises DT1AH after it and inverted OC1A is not connected either")]
    public void DeadTimeOnOc1aAloneWithCom1a1([Values(2, 3)] int com, [Values(0, 1)] int dtps1)
    {
        var p = new DeadTimeFirmware.Program();
        var s = Setup(p, true, dtps1, 0x5A, false, com);
        var edges = DeadTimeFirmware.Run(p, s + 3 * Period + 200, out _);
        var scale = 1 << dtps1;
        var matches = Enumerable.Range(0, 4).Select(k => (long)(s + 3 + Ocr + k * Period)).ToList();
        var wraps = Enumerable.Range(0, 4).Select(k => (long)(s + 4 + Ocr1c + k * Period)).ToList();
        var (ups, downs) = com == 2 ? (wraps, matches) : (matches, wraps);
        var from = matches[1];
        var to = from + 2 * Period;
        var expected = DeadTimeFirmware.Reference(ups, downs, 5 * scale, 1000, 1, 0, from, to);
        Assert.Multiple(() =>
        {
            Assert.That(DeadTimeFirmware.Window(edges, [1], from, to), Is.EqualTo(expected), "OC1A");
            Assert.That(edges.Where(e => e.Pin == 0), Is.Empty, "inverted OC1A not connected: PB0 at PORTB");
        });
    }

    [Test, Description("14.1.1: the dead time prescaler divides \"the Timer/Counter1 clock (PCK or CK)\", the clock ahead " +
                       "of the CS13:0 prescaler (Figure 12-1 T1CK): with TCCR1 at CK/2 and CK/8, DT1AL = 3 and DT1AH = 5 at " +
                       "DTPS1 = 00 are still three and five CK after the falling edge they follow, not six and ten or 24 " +
                       "and 40")]
    public void DeadTimeCountsCkNotTheCounterClock([Values(2, 4)] int cs)
    {
        var p = new DeadTimeFirmware.Program();
        Setup(p, true, 0, 0x53, false, cs: cs, ocr: 50);
        var edges = DeadTimeFirmware.Run(p, 3 * 100 * (1 << (cs - 1)) + 500, out _);
        var a = edges.Where(e => e.Pin == 1).ToList();
        var b = edges.Where(e => e.Pin == 0).ToList();
        var lows = b.Where(e => e.High).Select(r => (long)r.Cycle - (long)a.Last(f => !f.High && f.Cycle <= r.Cycle).Cycle);
        var highs = a.Where(e => e.High && e.Cycle > 20).Select(r => (long)r.Cycle - (long)b.Last(f => !f.High && f.Cycle <= r.Cycle).Cycle);
        Assert.Multiple(() =>
        {
            Assert.That(lows.Distinct(), Is.EqualTo(new[] { 3L }), "DT1AL");
            Assert.That(highs.Distinct(), Is.EqualTo(new[] { 5L }), "DT1AH");
            Assert.That(a.Count(e => e.High), Is.GreaterThanOrEqualTo(3), "several periods");
        });
    }

    [Test, Description("14: the dead time delays the rise of inverted OC1A; seen by firmware through PINB, which lags the " +
                       "pin by the synchroniser (an edge dated E reads from E + 1). DT1AL = 3 at /1: the compare match is " +
                       "dated M, inverted OC1A rises dated M + 3: IN or LDS reading in M + 3 sees PB0 low, in M + 4 high, and " +
                       "OC1A (PB1) reads low from M + 1")]
    public void FirmwareReadsTheDelayedEdgeInPinb([Values(false, true)] bool lds, [Values(0, 1, 3, 4)] int offset)
    {
        var p = new DeadTimeFirmware.Program();
        var s = Setup(p, true, 0, 0x03, false);
        var m = s + 3 + Ocr;
        // IN reads in its cycle, LDS in its second
        p.PadTo(m + offset - (lds ? 1 : 0));
        if (lds) p.Asm($"lds r20, {DeadTimeFirmware.PINB + 0x20}", 2);
        else p.Asm($"in r20, {DeadTimeFirmware.PINB}", 1);
        DeadTimeFirmware.Run(p, m + 50, out var sim);
        var expected = offset switch { 0 => 0x02, 1 or 3 => 0x00, _ => 0x01 };
        Assert.That(sim.Cpu.Mmio.Data[20] & 0x03, Is.EqualTo(expected));
    }

    [Test, Description("14: \"The counter is loaded with a 4-bit DT1xH or DT1xL value from DT1x I/O register, depending on " +
                       "the edge of the PWM generator output when the dead time insertion is started\": DT1A written by OUT or " +
                       "STS while the rise of inverted OC1A is held back (DT1AL = 15, written in M + 3) does not change that " +
                       "dead time, M + 15; the next edges use the new value (DT1A = 0x33: OC1A three cycles after the wrap, " +
                       "inverted OC1A three after the next match)")]
    public void Dt1aWrittenDuringTheDeadTimeActsFromTheNextEdge([Values(false, true)] bool sts)
    {
        var p = new DeadTimeFirmware.Program();
        var s = Setup(p, true, 0, 0x0F, false);
        var m = s + 3 + Ocr;
        p.PadTo(m + 3 - (sts ? 2 : 1));
        Assert.That(p.Write(DeadTimeFirmware.DT1A, 0x33, sts), Is.EqualTo(m + 3));
        var edges = DeadTimeFirmware.Run(p, m + 2 * Period, out _);
        var wrap = s + 4 + Ocr1c;
        var expected = new List<DeadTimeFirmware.Edge>
        {
            new((ulong)m, 1, false), new((ulong)(m + 15), 0, true),
            new((ulong)wrap, 0, false), new((ulong)(wrap + 3), 1, true),
            new((ulong)(m + Period), 1, false), new((ulong)(m + Period + 3), 0, true),
        };
        Assert.That(DeadTimeFirmware.Window(edges, [0, 1], m, m + Period + 10), Is.EqualTo(expected));
    }

    [Test, Description("14: the counter is loaded \"when the dead time insertion is started\", at the edge. DT1A = 0x0F, then " +
                       "DT1A = 0x03 written by OUT so that it lands one cycle before the compare match M (OUT in M - 2: the " +
                       "new value, M + 3), or one cycle after it (OUT in M: the old value, M + 15). The write that lands at the " +
                       "very instant of the edge (OUT in M - 1) is not decided by the text; the emulator stores it before it " +
                       "serves the edge and the new value counts (a choice, pinned here)")]
    public void Dt1aWrittenAroundTheEdge([Values(-2, -1, 0)] int outAt)
    {
        var p = new DeadTimeFirmware.Program();
        var s = Setup(p, true, 0, 0x0F, false);
        var m = s + 3 + Ocr;
        p.PadTo(m + outAt - 1);
        Assert.That(p.Write(DeadTimeFirmware.DT1A, 0x03), Is.EqualTo(m + outAt));
        var edges = DeadTimeFirmware.Run(p, m + Period, out _);
        var rise = edges.First(e => e.Pin == 0 && e.High && (long)e.Cycle >= m);
        Assert.That((long)rise.Cycle - m, Is.EqualTo(outAt < 0 ? 3 : 15));
    }

    [Test, Description("14: the dead time prescaler is \"in front of the Dead Time Generator\" (Figure 14-2: DEAD TIME " +
                       "PRESCALER into CLOCK CONTROL of the 4-bit counter). The chapter does not say what a DTPS1 write does to " +
                       "a dead time already counting; the emulator keeps the length worked out at the edge: DT1AL = 15 at /1, " +
                       "DTPS1 = 11 written by OUT or STS in M + 3, inverted OC1A still rises at M + 15 (a choice, pinned here). " +
                       "The next falling edge counts 15 x 8 = 120 clocks, longer than the 57 low clocks: inverted OC1A stays " +
                       "low")]
    public void Dtps1WrittenDuringTheDeadTime([Values(false, true)] bool sts)
    {
        var p = new DeadTimeFirmware.Program();
        var s = Setup(p, true, 0, 0x0F, false);
        var m = s + 3 + Ocr;
        p.PadTo(m + 3 - (sts ? 2 : 1));
        Assert.That(p.Write(DeadTimeFirmware.DTPS1, 3, sts), Is.EqualTo(m + 3));
        var edges = DeadTimeFirmware.Run(p, m + 3 * Period, out _);
        var inverted = DeadTimeFirmware.Window(edges, [0], m, m + 3 * Period);
        Assert.That(inverted, Is.EqualTo(new[]
        {
            new DeadTimeFirmware.Edge((ulong)(m + 15), 0, true),
            new DeadTimeFirmware.Edge((ulong)(s + 4 + Ocr1c), 0, false),
        }));
    }

    [Test, Description("14 and 12.3.1: the chapter says what the generator does at an edge of PWM1x, not what OC1x and " +
                       "inverted OC1x show when PWM1A and COM1A are first set; the emulator gives each output the level of " +
                       "the waveform at once, with no dead time: TCCR1 = PWM1A | COM1A0 | CK/1 by OUT in S with DT1A = 0xFF " +
                       "sets OC1A high dated S + 2, where TCCR1 reaches the counter, and the first dead time is the one of the " +
                       "first compare match (a choice, pinned here)")]
    public void EnablingThePwmOutputSetsItsLevelWithoutDeadTime()
    {
        var p = new DeadTimeFirmware.Program();
        var s = Setup(p, true, 0, 0xFF, false);
        var edges = DeadTimeFirmware.Run(p, s + 3 + Ocr + 20, out _);
        Assert.That(edges, Is.EqualTo(new[]
        {
            new DeadTimeFirmware.Edge((ulong)(s + 2), 1, true),
            new DeadTimeFirmware.Edge((ulong)(s + 3 + Ocr), 1, false),
            new DeadTimeFirmware.Edge((ulong)(s + 3 + Ocr + 15), 0, true),
        }));
    }

    // Enables the PLL, waits for PLOCK, sets PCKE (12.2.1), then DTPS1, DT1A, OCR1C, OCR1A and TCCR1 at PCK/8
    static List<DeadTimeFirmware.Edge> RunOnPck(int dtps1, int dt, out ATtiny85Simulation sim)
    {
        var p = new DeadTimeFirmware.Program();
        p.Write(DeadTimeFirmware.DDRB, 0x1B);
        p.Write(DeadTimeFirmware.PLLCSR, 0x02);
        p.Uncounted("w: in r16, 0x27\nsbrs r16, 0\nrjmp w");
        p.Write(DeadTimeFirmware.PLLCSR, 0x06);
        p.Write(DeadTimeFirmware.DTPS1, dtps1);
        p.Write(DeadTimeFirmware.DT1A, dt);
        p.Write(DeadTimeFirmware.OCR1C, Ocr1c);
        p.Write(DeadTimeFirmware.OCR1A, Ocr);
        p.Write(DeadTimeFirmware.TCCR1, 0x50 | 4);
        return DeadTimeFirmware.Run(p, 2000 + 4 * Period, out sim);
    }

    [Test, Description("14.1.1: the dead time prescaler divides \"the Timer/Counter1 clock (PCK or CK)\"; Figure 14-1 feeds " +
                       "PCK to the generators. With PCKE set (12.2.1: PLLE, wait for PLOCK, then PCKE) PCK is 64 MHz, eight per " +
                       "8 MHz CK, and TCCR1 at PCK/8 counts once a CK: a dead time of n PCK is n/8 CK after the edge it " +
                       "follows, whatever the tap of the counter (the 9 PCK of DT1AH = 9 at /1 are not 9 x 8). Edges are " +
                       "dated in whole cycles: an edge inside a cycle is dated the next one, as a write lands at the end of " +
                       "its cycle (docs/compat/index.md, half clock cycles). Reference: the falling edges, PWM1A's own " +
                       "(compare match and wrap), which the generator passes at once")]
    public void EdgesOnPck([Values(0x11, 0x91, 0x4C, 0xFF, 0x00)] int dt, [Values(0, 1, 2, 3)] int dtps1)
    {
        var scale = 1 << dtps1;
        long highPck = (dt >> 4) * scale, lowPck = (dt & 15) * scale;
        // in CK, rounded up; skip settings whose dead time outlasts the pulse (EdgesOnCk covers those)
        long high = (highPck + 7) / 8, low = (lowPck + 7) / 8;
        Assert.That(high < Ocr && low < Period - Ocr, "both outputs rise");
        var edges = RunOnPck(dtps1, dt, out var sim);
        Assert.That(sim.Cpu.ReadData(0x47) & 0x07, Is.EqualTo(0x07), "PLLE, PCKE and PLOCK");
        var falls = edges.Where(e => e.Pin == 1 && !e.High).Select(e => (long)e.Cycle).Skip(1).Take(3).ToList();
        var wraps = edges.Where(e => e.Pin == 0 && !e.High).Select(e => (long)e.Cycle).Skip(1).Take(3).ToList();
        Assert.That(falls.Count == 3 && wraps.Count == 3, "three periods");
        Assert.That(falls.Zip(falls.Skip(1), (x, y) => y - x).Distinct(), Is.EqualTo(new[] { (long)Period }), "PCK/8: one count a CK");
        Assert.That(wraps.Select((w, k) => w - falls[k]).Distinct(), Is.EqualTo(new[] { (long)(Period - Ocr) }), "the wrap 57 after the match");
        var from = falls[0];
        var to = from + 2 * Period;
        var expected = DeadTimeFirmware.Reference(wraps.Prepend(wraps[0] - Period), falls, high, low, 1, 0, from, to);
        Assert.That(DeadTimeFirmware.Window(edges, [0, 1], from, to), Is.EqualTo(expected));
    }
}
