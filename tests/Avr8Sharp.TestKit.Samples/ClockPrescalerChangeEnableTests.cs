using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// CLKPCE of every preset's CLKPR (ATmega2560 10.13.2 p. 48, ATtiny25/45/85 6.5.2 p. 32, ATtiny24/44/84 6.5.2 p. 31,
/// ATtiny13A 6.4.2 p. 34): "CLKPCE is cleared by hardware four cycles after it is written or when CLKPS bits are
/// written. Rewriting the CLKPCE bit within this time-out period does neither extend the time-out period, nor clear
/// the CLKPCE bit."
/// </summary>
[TestFixture]
public class ClockPrescalerChangeEnableTests
{
    private const byte CLKPCE = 0x80;

    public static IEnumerable<TestCaseData> Chips()
    {
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ArduinoMegaSimulation()), (ushort)0x61).SetName("ATmega2560");
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ATtiny85Simulation()), (ushort)0x46).SetName("ATtiny85");
        yield return new TestCaseData(new Func<AvrTestSimulation>(ATtinyX4Simulation.ATtiny84), (ushort)0x46).SetName("ATtiny84");
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ATtiny13Simulation()), (ushort)0x46).SetName("ATtiny13A");
    }

    [TestCaseSource(nameof(Chips))]
    [Description("\"CLKPCE is cleared by hardware four cycles after it is written\": it reads one while CLKPS can still be written, and no longer")]
    public void ClkpceReadsOneForItsFourCycles(Func<AvrTestSimulation> create, ushort clkpr)
    {
        var sim = create();
        var cpu = sim.Cpu;
        cpu.WriteData(clkpr, CLKPCE);
        cpu.Cycles += 4;
        cpu.Tick();
        var lastCycle = cpu.ReadData(clkpr);
        cpu.Cycles += 1;
        cpu.Tick();
        Assert.Multiple(() =>
        {
            Assert.That(lastCycle, Is.EqualTo(CLKPCE), "four cycles on, a CLKPS write is still taken");
            Assert.That(cpu.ReadData(clkpr), Is.Zero, "cleared by hardware");
        });
    }

    [TestCaseSource(nameof(Chips))]
    [Description("\"CLKPCE is cleared by hardware ... when CLKPS bits are written\"")]
    public void ClkpceIsClearedByTheClkpsWrite(Func<AvrTestSimulation> create, ushort clkpr)
    {
        var sim = create();
        sim.Cpu.WriteData(clkpr, CLKPCE);
        sim.Cpu.WriteData(clkpr, 3);
        Assert.That(sim.Cpu.ReadData(clkpr), Is.EqualTo(3));
    }

    [TestCaseSource(nameof(Chips))]
    [Description("\"Rewriting the CLKPCE bit within this time-out period does neither extend the time-out period, nor clear the " +
                 "CLKPCE bit\": the rewrite selects no division factor, the CLKPS write after it takes effect, and the window still " +
                 "ends four cycles after the first write")]
    public void RewritingClkpceChangesNothing(Func<AvrTestSimulation> create, ushort clkpr)
    {
        var sim = create();
        var cpu = sim.Cpu;
        var undivided = sim.Clock!.Frequency;
        cpu.WriteData(clkpr, CLKPCE);
        cpu.Cycles += 2;
        cpu.WriteData(clkpr, CLKPCE);
        Assert.That(cpu.ReadData(clkpr), Is.EqualTo(CLKPCE), "the rewrite does not clear CLKPCE");
        cpu.WriteData(clkpr, 3);
        cpu.Cycles += 2; cpu.Tick(); // the new division is active from the end of the cycle after the write
        Assert.That(sim.Clock.Frequency, Is.EqualTo(undivided / 8), "the CLKPS write after the rewrite takes effect");

        cpu.WriteData(clkpr, CLKPCE);
        cpu.Cycles += 3;
        cpu.WriteData(clkpr, CLKPCE);
        cpu.Cycles += 2;
        cpu.Tick();
        cpu.WriteData(clkpr, 0);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Clock.Frequency, Is.EqualTo(undivided / 8), "the rewrite did not extend the window");
            Assert.That(cpu.ReadData(clkpr), Is.EqualTo(3));
        });
    }

    [Test(Description = "ATtiny25/45/85 6.5.2: \"The prescaler is disabled in ATtiny15 compatibility mode and neither writing to " +
                        "CLKPR, nor programming the CKDIV8 fuse has any effect on the system clock\": CLKPR keeps its timed " +
                        "sequence and its CLKPCE bit, and the clock stays undivided")]
    public void Attiny15ModeKeepsTheTimedSequence()
    {
        var tiny = new ATtiny85Simulation();
        tiny.SelfProgramming.LowFuse = 0xe3;   // CKSEL = 0011, ATtiny15 compatibility mode
        tiny.Reset();
        var frequency = tiny.Clock!.Frequency;
        tiny.Cpu.WriteData(0x46, CLKPCE);
        var open = tiny.Cpu.ReadData(0x46);
        tiny.Cpu.WriteData(0x46, 3);
        Assert.Multiple(() =>
        {
            Assert.That(open, Is.EqualTo(CLKPCE));
            Assert.That(tiny.Cpu.ReadData(0x46), Is.EqualTo(3));
            Assert.That(tiny.Clock.Frequency, Is.EqualTo(frequency));
        });
    }
}
