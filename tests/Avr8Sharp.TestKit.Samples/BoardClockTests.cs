using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>The system clock of the presets: there from construction, set by WithFrequency, followed by the EEPROM and the run methods.</summary>
[TestFixture]
public class BoardClockTests
{
    private static IEnumerable<TestCaseData> Boards()
    {
        yield return new TestCaseData((Func<AvrTestSimulation>)(() => new ArduinoUnoSimulation())).SetName("Uno");
        yield return new TestCaseData((Func<AvrTestSimulation>)(() => new ArduinoMegaSimulation())).SetName("Mega");
        yield return new TestCaseData((Func<AvrTestSimulation>)(() => new ATtiny85Simulation())).SetName("ATtiny85");
        yield return new TestCaseData((Func<AvrTestSimulation>)(() => new ATtiny13Simulation())).SetName("ATtiny13");
        yield return new TestCaseData((Func<AvrTestSimulation>)(() => ATtinyX4Simulation.ATtiny84())).SetName("ATtiny84");
    }

    [TestCaseSource(nameof(Boards))]
    public void WithFrequency_AfterConstruction_ReachesTheClock(Func<AvrTestSimulation> create)
    {
        var sim = create();

        sim.WithFrequency(4_000_000);
        var start = sim.Cpu.Cycles;
        sim.RunMilliseconds(10);

        Assert.Multiple(() =>
        {
            Assert.That(sim.Clock, Is.Not.Null);
            Assert.That(sim.Clock!.BaseFrequency, Is.EqualTo(4_000_000));
            Assert.That(sim.Clock.Frequency, Is.EqualTo(4_000_000));
            Assert.That(sim.Cpu.Cycles - start, Is.InRange(40_000UL, 40_004UL));
        });
    }

    [Test]
    public void Eeprom_FollowsTheClock()
    {
        var uno = new ArduinoUnoSimulation();
        var mega = new ArduinoMegaSimulation();
        var tiny85 = new ATtiny85Simulation();
        var tiny13 = new ATtiny13Simulation();
        var tiny84 = ATtinyX4Simulation.ATtiny84();

        Assert.Multiple(() =>
        {
            Assert.That(uno.Eeprom.Clock, Is.SameAs(uno.Clock).And.Not.Null);
            Assert.That(mega.Eeprom.Clock, Is.SameAs(mega.Clock).And.Not.Null);
            Assert.That(tiny85.Eeprom.Clock, Is.SameAs(tiny85.Clock).And.Not.Null);
            Assert.That(tiny13.Eeprom.Clock, Is.SameAs(tiny13.Clock).And.Not.Null);
            Assert.That(tiny84.Eeprom.Clock, Is.SameAs(tiny84.Clock).And.Not.Null);
        });
    }

    [Test]
    public void ATtiny85_Timer1_FollowsTheCpuClock()
    {
        var tiny = new ATtiny85Simulation();
        Assert.That(tiny.Timer1.ClockFrequency, Is.EqualTo(8_000_000));

        tiny.WithFrequency(16_000_000);
        Assert.That(tiny.Timer1.ClockFrequency, Is.EqualTo(16_000_000));

        // CLKPR = CLKPCE, then CLKPR = 2 (division factor 4)
        tiny.WithAsm(@"
            ldi r16, 0x80
            ldi r17, 0x02
            out 0x26, r16
            out 0x26, r17
            done: rjmp done
        ");
        tiny.RunInstructions(4);
        Assert.That(tiny.Timer1.ClockFrequency, Is.EqualTo(4_000_000));
    }
}
