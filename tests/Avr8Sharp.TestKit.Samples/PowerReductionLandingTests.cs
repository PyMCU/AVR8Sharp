using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// A power reduction bit stops its peripheral's clock at the landing of the write, by the rule ("a write lands at the end of
/// its cycle", docs/compat/index.md): the clock runs through the cycle that writes PRR and stands still from the next. Timer/
/// Counter0 at clk/1 counts through the write's cycle, so a read of TCNT0 in the cycle after the write gives the count of a
/// timer that was not stopped, and the next read the same value.
/// </summary>
[TestFixture]
public class PowerReductionLandingTests
{
    // ATtiny85: TCCR0B (0x33) = clk/1, then PRR (0x20) written by OUT, or a NOP in its place; TCNT0 (0x32) read twice after
    private static (byte First, byte Second) Run(bool stop)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm($@"
            ldi r16, 0x01
            out 0x33, r16       ; clk/1
            ldi r16, 0x04       ; PRTIM0
            nop
            nop
            {(stop ? "out 0x20, r16" : "nop")}
            in r17, 0x32
            in r18, 0x32
            break");
        sim.RunToBreak();
        return (sim.Data[17], sim.Data[18]);
    }

    [Test(Description = "PRTIM0 set by OUT in cycle C: TCNT0 counts through C; an IN in C + 1 reads what it reads without the write, " +
                        "and an IN in C + 2 the same value again")]
    public void PrtimStopsTheTimerAtTheLanding()
    {
        var running = Run(false);
        var stopped = Run(true);
        Assert.Multiple(() =>
        {
            Assert.That(stopped.First, Is.EqualTo(running.First), "the cycle after the write: the count of a running timer");
            Assert.That(stopped.Second, Is.EqualTo(stopped.First), "stopped from the landing");
            Assert.That(running.Second, Is.EqualTo((byte)(running.First + 1)), "control: a running timer counts on");
        });
    }

    // ATmega328P: TCCR0B (I/O 0x25) = clk/1, then PRR (0x64, only by STS) written in the STS's second cycle, the cycle a NOP
    // takes in the control run; TCNT0 (I/O 0x26) read twice after
    private static (byte First, byte Second) RunMega(bool stop)
    {
        var sim = new ArduinoUnoSimulation();
        sim.WithAsm($@"
            ldi r16, 0x01
            out 0x25, r16       ; clk/1
            ldi r16, 0x20       ; PRTIM0
            nop
            {(stop ? "sts 0x64, r16" : "nop\nnop")}
            in r17, 0x26
            in r18, 0x26
            break");
        sim.RunToBreak();
        return (sim.Data[17], sim.Data[18]);
    }

    [Test(Description = "ATmega328P: PRTIM0 set by STS, whose write is in its second cycle C: TCNT0 counts through C and stands still from C + 1")]
    public void MegaPrtimByStsStopsTheTimerAtTheLanding()
    {
        var running = RunMega(false);
        var stopped = RunMega(true);
        Assert.Multiple(() =>
        {
            Assert.That(stopped.First, Is.EqualTo(running.First), "the cycle after the write: the count of a running timer");
            Assert.That(stopped.Second, Is.EqualTo(stopped.First), "stopped from the landing");
        });
    }
}
