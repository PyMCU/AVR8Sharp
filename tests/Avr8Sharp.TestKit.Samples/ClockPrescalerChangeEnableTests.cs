using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// CLKPCE of every preset's CLKPR (ATmega2560 10.13.2 p. 48, ATtiny25/45/85 6.5.2 p. 32, ATtiny24/44/84 6.5.2 p. 31,
/// ATtiny13A 6.4.2 p. 34): "CLKPCE is cleared by hardware four cycles after it is written or when CLKPS bits are
/// written."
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
}
