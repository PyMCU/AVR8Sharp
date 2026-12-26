using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>The watchdog reset holds one CK pulse, then the time-out: ATtiny24/44/84 8.2.4 (the Watchdog Reset paragraph of every chip).</summary>
[TestFixture]
public class WatchdogResetPulseTests
{
    [Test(Description = "8.2.4: \"When the Watchdog times out, it will generate a short reset pulse of one CK cycle duration. On the falling edge of " +
                        "this pulse, the delay timer starts counting the Time-out period tTOUT\" (Figure 8-6: the internal reset spans the 1 CK pulse and " +
                        "tTOUT). SUT = 01: tTOUT = 20 CK + 4 ms, measured as the hold of an external reset; the watchdog's reset is released 1 + tTOUT " +
                        "cycles after its time-out")]
    public void WatchdogResetHoldsOneCkMoreThanTheTimeOut()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.SelfProgramming.LowFuse = 0xD2;
        sim.WithAsm("loop: rjmp loop");
        var c = cpu.Cycles;
        sim.Reset();
        var tTout = cpu.Cycles - c;
        cpu.WriteData(0x54, 0);
        var passes = new List<ulong>();
        cpu.OnPeripheralReset += () => passes.Add(cpu.Cycles);
        cpu.WriteData(0x41, 0x08);          // WDE: 16 ms, reset mode
        var enabledAt = cpu.Cycles;
        while (passes.Count < 2) sim.RunCycles(363);
        Assert.Multiple(() =>
        {
            Assert.That(passes[0] - enabledAt, Is.EqualTo(128_000UL), "the time-out");
            Assert.That(passes[1] - passes[0], Is.EqualTo(1 + tTout), "the one-CK pulse, then tTOUT");
        });
    }
}
