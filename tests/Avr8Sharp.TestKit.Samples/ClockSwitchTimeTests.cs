using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The switching time of the clock prescaler. ATtiny13A 6.3.1, and the same paragraph in the clock chapter of every chip
/// (ATmega328P 9.11, ATmega2560 10.12, ATtiny25/45/85 and ATtiny24/44/84 6.5.2): "From the time the CLKPS values are
/// written, it takes between T1 + T2 and T1 + 2*T2 before the new clock frequency is active. In this interval, 2 active
/// clock edges are produced. Here, T1 is the previous clock period, and T2 is the period corresponding to the new
/// prescaler setting." The emulator takes the lower bound: the cycle after the write keeps the old period T1, and the new
/// division is active from its end.
/// </summary>
[TestFixture]
public class ClockSwitchTimeTests
{
    [Test(Description = "6.3.1: \"From the time the CLKPS values are written, it takes between T1 + T2 and T1 + 2*T2 before the new clock " +
                        "frequency is active. In this interval, 2 active clock edges are produced. Here, T1 is the previous clock period, and " +
                        "T2 is the period corresponding to the new prescaler setting.\" From divide by 256 to divide by 1 at 9.6 MHz, the " +
                        "third clock after the write cannot end before T1 + T2 = 26.77 us")]
    public void ClockSwitchTakesAtLeastT1PlusT2()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("""
                ldi r16, 0x80
                ldi r17, 0x08
                ldi r18, 0x00
                out 0x26, r16
                out 0x26, r17       ; divide by 256
                out 0x26, r16
                out 0x26, r18       ; divide by 1
                nop
                nop
                nop
                break
            """);
        sim.RunInstructions(7);
        Assert.That(sim.Clock!.Prescaler, Is.EqualTo(1));
        var written = sim.Clock.TimeNanos;
        sim.RunInstructions(3);
        var elapsed = sim.Clock.TimeNanos - written;
        Assert.That(elapsed, Is.GreaterThanOrEqualTo(26_770u), $"three clocks after the write took {elapsed} ns");
    }

    // The CLKPS write (an STS: its write in its second cycle, Data Memory Access Times) and three NOPs after it: their
    // time, and the cycle the new frequency counts from against the first cycle of the STS
    private static (double Nanos, ulong ChangedAt, ulong WrittenAt) WriteAndThreeNops(AvrTestSimulation sim, byte first, byte second)
    {
        var cpu = sim.Cpu;
        cpu.WriteData(0x61, 0x80);
        cpu.WriteData(0x61, first);
        cpu.Cycles += 2; cpu.Tick();
        sim.WithAsm($"ldi r16, 0x80\nldi r17, {second}\nsts 0x61, r16\nsts 0x61, r17\nnop\nnop\nnop\nbreak");
        cpu.Pc = 0;
        sim.RunInstructions(3);
        var writtenAt = cpu.Cycles;
        double before = sim.Clock!.TimeNanos;
        sim.RunInstructions(4);
        return (sim.Clock.TimeNanos - before, sim.Clock.FrequencyChangedAt, writtenAt);
    }

    [Test(Description = "ATmega328P 9.11, from division by 256 to 1 at 16 MHz: the two cycles of the STS, which writes in its second, and the " +
                        "cycle after it last T1 = 16 µs, then T2 = 62.5 ns; the new frequency counts from two cycles after the write")]
    public void MegaFasterSwitch()
    {
        var (nanos, changedAt, writtenAt) = WriteAndThreeNops(new ArduinoUnoSimulation(), 0x08, 0x00);
        Assert.Multiple(() =>
        {
            Assert.That(nanos, Is.EqualTo(3 * 16_000 + 2 * 62.5).Within(2), "three cycles at T1, then T2");
            Assert.That(changedAt, Is.EqualTo(writtenAt + 3), "the write is in the cycle after the STS begins");
        });
    }

    [Test(Description = "ATmega2560 10.12, from division by 1 to 256 at 16 MHz: the two cycles of the STS, which writes in its second, and the " +
                        "cycle after it last T1 = 62.5 ns, then T2 = 16 µs")]
    public void MegaSlowerSwitch()
    {
        var (nanos, _, _) = WriteAndThreeNops(new ArduinoMegaSimulation(), 0x00, 0x08);
        Assert.That(nanos, Is.EqualTo(3 * 62.5 + 2 * 16_000).Within(2));
    }

    [Test(Description = "ATtiny25/45/85 6.5.2, from division by 1 to 8 at 8 MHz: the cycle after the write lasts T1 = 125 ns, the next two T2 = 1 µs")]
    public void AttinySlowerSwitch()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm("ldi r16, 0x80\nldi r17, 3\nout 0x26, r16\nout 0x26, r17\nnop\nnop\nnop\nbreak");
        sim.RunInstructions(4);
        double before = sim.Clock!.TimeNanos;
        var selected = sim.Clock.Prescaler;
        var frequency = sim.Clock.Frequency;
        sim.RunInstructions(3);
        Assert.Multiple(() =>
        {
            Assert.That(selected, Is.EqualTo(8), "CLKPS selects division by 8 at once");
            Assert.That(frequency, Is.EqualTo(8_000_000), "the CPU clock still has the old period");
            Assert.That(sim.Clock.TimeNanos - before, Is.EqualTo(125 + 2 * 1000).Within(2));
            Assert.That(sim.Clock.Frequency, Is.EqualTo(1_000_000));
        });
    }

    [Test(Description = "The timed runs follow the switch: 2.56 ms after a switch to division by 32 on the ATtiny85 are one cycle at 8 MHz and then 4 MHz / 8")]
    public void TimedRunFollowsTheSwitch()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm("ldi r16, 0x80\nldi r17, 5\nout 0x26, r16\nout 0x26, r17\nloop: rjmp loop");
        sim.RunInstructions(4);
        var before = sim.Cpu.Cycles;
        sim.RunMilliseconds(2.56);
        // 125 ns at the old period, then 4 µs a cycle
        Assert.That((double)(sim.Cpu.Cycles - before), Is.EqualTo(1 + (2_560_000 - 125) / 4_000.0).Within(1));
    }

    [Test(Description = "A reset in the interval drops the switch: the value loaded at reset (CKDIV8 programmed: division by 8) is active from the release")]
    public void ResetDropsTheSwitch()
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.LowFuse = 0x62;     // CKDIV8 programmed
        sim.Reset();
        sim.Cpu.WriteData(0x46, 0x80);
        sim.Cpu.WriteData(0x46, 0x00);          // division by 1, not active yet
        sim.Reset();
        sim.RunCycles(10);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Clock!.Frequency, Is.EqualTo(1_000_000));
            Assert.That(sim.Clock.Prescaler, Is.EqualTo(8));
        });
    }

    [Test(Description = "A second CLKPS write before the first is active: the first takes effect where it was due, the second two cycles after its own write")]
    public void SecondWriteInTheInterval()
    {
        var sim = new ATtiny85Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(0x46, 0x80);
        cpu.WriteData(0x46, 0x01);              // division by 2
        cpu.Cycles += 1;
        cpu.WriteData(0x46, 0x80);
        cpu.WriteData(0x46, 0x03);              // division by 8, one cycle later
        var afterSecond = sim.Clock!.Frequency;
        cpu.Cycles += 2; cpu.Tick();
        Assert.Multiple(() =>
        {
            Assert.That(afterSecond, Is.EqualTo(4_000_000), "the first is active by the time of the second write");
            Assert.That(sim.Clock.Frequency, Is.EqualTo(1_000_000));
        });
    }

    [Test(Description = "OSCCAL written by OUT in cycle C moves the RC oscillator from the landing, by the rule: on the ATtiny85, from 0x80 " +
                        "(8 MHz) to 0x00 (4.6 / 7.5 of it), the OUT's cycle keeps the old period and the two NOPs after it take the new one")]
    public void OsccalMovesTheClockFromTheLanding()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm("ldi r16, 0\nout 0x31, r16\nnop\nnop\nbreak");
        sim.RunInstructions(1);
        double before = sim.Clock!.TimeNanos;
        sim.RunInstructions(3);
        var slow = 1e9 / sim.Clock.Frequency;
        Assert.That(sim.Clock.TimeNanos - before, Is.EqualTo(125 + 2 * slow).Within(2));
    }
}
