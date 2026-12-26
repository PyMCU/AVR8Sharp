using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// WDCE of every preset's watchdog control register (ATmega2560 12.5.2 p. 65, ATtiny25/45/85 8.5.2 p. 46,
/// ATtiny24/44/84 8.5.2 p. 46, ATtiny13A 8.5.2 p. 49): "Once written to one, hardware will clear this bit after
/// four clock cycles."
/// </summary>
[TestFixture]
public class WatchdogChangeEnableTests
{
    private const byte WDCE = 0x10;
    private const byte WDE = 0x08;

    public static IEnumerable<TestCaseData> Chips()
    {
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ArduinoMegaSimulation()), (ushort)0x60).SetName("ATmega2560");
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ATtiny85Simulation()), (ushort)0x41).SetName("ATtiny85");
        yield return new TestCaseData(new Func<AvrTestSimulation>(ATtinyX4Simulation.ATtiny84), (ushort)0x41).SetName("ATtiny84");
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ATtiny13Simulation()), (ushort)0x41).SetName("ATtiny13A");
    }

    [TestCaseSource(nameof(Chips))]
    [Description("WDCE reads one for the four cycles the timed sequence lasts, then hardware clears it and WDE can no longer be cleared")]
    public void WdceReadsOneForItsFourCycles(Func<AvrTestSimulation> create, ushort wdtcr)
    {
        var cpu = create().Cpu;
        cpu.WriteData(wdtcr, WDCE | WDE);
        cpu.Cycles += 3;
        cpu.Tick();
        var lastCycle = cpu.ReadData(wdtcr);
        cpu.Cycles += 1;
        cpu.Tick();
        var cleared = cpu.ReadData(wdtcr);
        cpu.WriteData(wdtcr, 0);
        Assert.Multiple(() =>
        {
            Assert.That(lastCycle, Is.EqualTo(WDCE | WDE));
            Assert.That(cleared, Is.EqualTo(WDE), "cleared by hardware");
            Assert.That(cpu.ReadData(wdtcr), Is.EqualTo(WDE), "the window has closed");
        });
    }
}
