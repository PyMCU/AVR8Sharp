using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 13: "Timer/Counter0 and Timer/Counter1 share the same prescaler module", and 13.1: "The prescaler is free
/// running, i.e., operates independently of the Clock Select logic of the Timer/Counter, and it is shared by the
/// Timer/Counter Tn". PRTIM0 (7.5.2) "shuts down the Timer/Counter0 module"; the prescaler, which Timer/Counter1 goes on
/// using, keeps running, so once the bit is cleared both timers at the same clock select count on the same cycles again.
/// </summary>
[TestFixture]
public class Attiny84SharedPrescalerUnderPowerReductionTests
{
    // Both timers at clk/64, then PRTIMn (bit 0x04 or 0x08) set for 23 cycles, or not at all; the cycles on which each
    // counter moves are seen between the NOPs that follow
    private static (List<ulong> Tc0, List<ulong> Tc1) Counts(int bit)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm($@"
            ldi r16, 3
            out 0x33, r16       ; TCCR0B: clk/64
            out 0x2E, r16       ; TCCR1B: clk/64
            ldi r17, {bit}
            out 0x00, r17       ; PRR
            {string.Concat(Enumerable.Repeat("nop\n", 21))}
            clr r1
            out 0x00, r1
            {string.Concat(Enumerable.Repeat("nop\n", 400))}
            break");
        sim.RunToAddress(2 * (5 + 21 + 2));
        var tc0 = new List<ulong>();
        var tc1 = new List<ulong>();
        var t0 = sim.Cpu.ReadData(0x52);
        var t1 = sim.Cpu.ReadData(0x4C);
        for (var i = 0; i < 300; i++)
        {
            sim.RunInstructions(1);
            var n0 = sim.Cpu.ReadData(0x52);
            var n1 = sim.Cpu.ReadData(0x4C);
            if (n0 != t0) tc0.Add(sim.Cpu.Cycles);
            if (n1 != t1) tc1.Add(sim.Cpu.Cycles);
            t0 = n0;
            t1 = n1;
        }
        return (tc0, tc1);
    }

    [TestCase(0x00, TestName = "SharedPrescaler_Control")]
    [TestCase(0x04, TestName = "SharedPrescaler_Prtim0KeepsTimer0InPhaseWithTimer1")]
    [TestCase(0x08, TestName = "SharedPrescaler_Prtim1KeepsTimer1InPhaseWithTimer0")]
    [Description("ATtiny24/44/84 13 and 13.1: one free-running prescaler for both timers; after PRTIMn has been set and cleared, " +
                 "Timer/Counter0 and Timer/Counter1 at clk/64 count on the same cycles")]
    public void BothTimersAtClk64CountOnTheSameCycles(int bit)
    {
        var (tc0, tc1) = Counts(bit);
        Assert.That(tc0, Has.Count.GreaterThanOrEqualTo(3), "Timer/Counter0 counts");
        Assert.That(tc1, Has.Count.GreaterThanOrEqualTo(3), "Timer/Counter1 counts");
        Assert.That(tc0.Take(3), Is.EqualTo(tc1.Take(3)), "the same prescaler tap, the same cycles");
    }
}
