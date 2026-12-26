using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The prescaler is not part of a timer's module: PRTIMn "shuts down the Timer/Counter n module" and stops its counter,
/// and the prescaler, "free running" and shared (ATmega328P 17.1 "Timer/Counter1 and Timer/Counter0 share the same
/// prescaler module"; ATmega2560 16, the same for Timer/Counter0, 1, 3, 4 and 5), runs on for the others. Once the bit is
/// cleared the timer counts on the ticks of that prescaler again, on the same cycles as a timer at the same clock select
/// that was never stopped. Timer/Counter2's prescaler is its own; PRTIM2 stops its counter and leaves the prescaler as
/// well. A PSRSYNC, or TSM with PSRSYNC, while one timer is stopped resets the prescaler for both.
/// </summary>
[TestFixture]
public class MegaSharedPrescalerUnderPowerReductionTests
{
    public record Tc(string Name, int Tccrb, int Tcnt, int Cs64);

    private static readonly Tc T0 = new("Timer/Counter0", 0x45, 0x46, 3);
    private static readonly Tc T1 = new("Timer/Counter1", 0x81, 0x84, 3);
    private static readonly Tc T2 = new("Timer/Counter2", 0xB1, 0xB2, 4);
    private static readonly Tc T3 = new("Timer/Counter3", 0x91, 0x94, 3);
    private static readonly Tc T4 = new("Timer/Counter4", 0xA1, 0xA4, 3);
    private static readonly Tc T5 = new("Timer/Counter5", 0x121, 0x124, 3);

    // The timers at clk/64, a power reduction bit set for 23 cycles with `during` in its middle, then cleared; the
    // cycles on which each counter moves after that
    private static List<List<ulong>> Counts(bool mega, Tc[] timers, int prr, int bit, string during = "")
    {
        AvrTestSimulation sim = mega ? new ArduinoMegaSimulation() : new ArduinoUnoSimulation();
        var setup = string.Concat(timers.Select(t => $"ldi r16, {t.Cs64}\n sts 0x{t.Tccrb:X}, r16\n"));
        sim.WithAsm($@"
            {setup}
            ldi r17, {bit}
            sts 0x{prr:X}, r17
            {string.Concat(Enumerable.Repeat("nop\n", 8))}
            {during}
            {string.Concat(Enumerable.Repeat("nop\n", 8))}
            clr r1
            sts 0x{prr:X}, r1
            ldi r16, 0
            sts 0x43, r16       ; GTCCR: TSM released (a no-op without it)
        stop:
            {string.Concat(Enumerable.Repeat("nop\n", 400))}
            break");
        sim.RunInstructions(2 * timers.Length + 2 + 16 + (during == "" ? 0 : 2) + 4);
        var seen = timers.Select(t => sim.Cpu.ReadData((ushort)t.Tcnt)).ToArray();
        var counts = timers.Select(_ => new List<ulong>()).ToList();
        for (var i = 0; i < 300; i++)
        {
            sim.RunInstructions(1);
            for (var k = 0; k < timers.Length; k++)
            {
                var n = sim.Cpu.ReadData((ushort)timers[k].Tcnt);
                if (n != seen[k]) counts[k].Add(sim.Cpu.Cycles);
                seen[k] = n;
            }
        }
        return counts;
    }

    public static IEnumerable<TestCaseData> Cases()
    {
        // (board, power reduction register and bit, the timer it stops, the timers that share its prescaler)
        yield return new TestCaseData(false, 0x64, 0x20, new[] { T0, T1 }).SetName("Uno PRTIM0");
        yield return new TestCaseData(false, 0x64, 0x08, new[] { T1, T0 }).SetName("Uno PRTIM1");
        yield return new TestCaseData(false, 0x64, 0x40, new[] { T2, T0 }).SetName("Uno PRTIM2, Timer2's own prescaler");
        yield return new TestCaseData(true, 0x64, 0x20, new[] { T0, T1, T3, T4, T5 }).SetName("Mega PRTIM0");
        yield return new TestCaseData(true, 0x64, 0x08, new[] { T1, T0, T3, T4, T5 }).SetName("Mega PRTIM1");
        yield return new TestCaseData(true, 0x64, 0x40, new[] { T2, T0 }).SetName("Mega PRTIM2, Timer2's own prescaler");
        yield return new TestCaseData(true, 0x65, 0x08, new[] { T3, T0, T1, T4, T5 }).SetName("Mega PRTIM3");
        yield return new TestCaseData(true, 0x65, 0x10, new[] { T4, T0, T1, T3, T5 }).SetName("Mega PRTIM4");
        yield return new TestCaseData(true, 0x65, 0x20, new[] { T5, T0, T1, T3, T4 }).SetName("Mega PRTIM5");
    }

    [TestCaseSource(nameof(Cases))]
    public void TheStoppedTimerCountsAgainInThePrescalersPhase(bool mega, int prr, int bit, Tc[] timers)
    {
        var counts = Counts(mega, timers, prr, bit);
        for (var k = 1; k < timers.Length; k++)
            Assert.That(counts[0].Take(3), Is.EqualTo(counts[k].Take(3)), $"{timers[0].Name} against {timers[k].Name}");
        Assert.That(counts[0], Has.Count.GreaterThanOrEqualTo(3));
    }

    [TestCase(false, 0x64, 0x20, "ldi r16, 0x01\n sts 0x43, r16", TestName = "Uno PSRSYNC while PRTIM0 stops Timer/Counter0")]
    [TestCase(false, 0x64, 0x08, "ldi r16, 0x81\n sts 0x43, r16", TestName = "Uno TSM and PSRSYNC while PRTIM1 stops Timer/Counter1")]
    [TestCase(true, 0x65, 0x10, "ldi r16, 0x01\n sts 0x43, r16", TestName = "Mega PSRSYNC while PRTIM4 stops Timer/Counter4")]
    [TestCase(true, 0x64, 0x20, "ldi r16, 0x81\n sts 0x43, r16", TestName = "Mega TSM and PSRSYNC while PRTIM0 stops Timer/Counter0")]
    public void APrescalerResetWhileOneTimerIsStoppedResetsItForBoth(bool mega, int prr, int bit, string during)
    {
        var timers = mega ? new[] { T0, T1, T3, T4, T5 } : new[] { T0, T1 };
        var counts = Counts(mega, timers, prr, bit, during);
        for (var k = 1; k < timers.Length; k++)
            Assert.That(counts[0].Take(3), Is.EqualTo(counts[k].Take(3)), $"{timers[0].Name} against {timers[k].Name}");
        Assert.That(counts[0], Has.Count.GreaterThanOrEqualTo(3));
    }
}
