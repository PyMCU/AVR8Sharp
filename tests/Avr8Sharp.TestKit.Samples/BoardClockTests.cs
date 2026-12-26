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
        tiny.RunInstructions(5);   // the new division is active from the end of the cycle after the write
        Assert.That(tiny.Timer1.ClockFrequency, Is.EqualTo(4_000_000));
    }

    [Test(Description = "On the ATtiny85, which runs from its RC oscillator, a firmware that raises OSCCAL runs faster; with a crystal selected by the low fuse it does not")]
    public void ATtiny85_Osccal_MovesTheClock()
    {
        // OSCCAL += 0x20
        const string Firmware = @"
            in  r16, 0x31
            subi r16, 0xE0
            out 0x31, r16
            done: rjmp done
        ";
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(Firmware);
        var speeds = new List<uint>();
        tiny.Clock!.FrequencyChanged += speeds.Add;

        tiny.RunInstructions(3);

        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[0x51], Is.EqualTo(0xA0));
            // 8.6 MHz against 7.5 MHz on the datasheet's curve
            Assert.That(tiny.Clock.Frequency, Is.EqualTo(8_000_000 * 8.6 / 7.5).Within(0.01).Percent);
            Assert.That(speeds, Has.Count.EqualTo(1));
        });

        var crystal = new ATtiny85Simulation();
        crystal.SelfProgramming.LowFuse = 0xFF;   // CKSEL = 1111: a crystal
        crystal.WithAsm(Firmware);
        crystal.RunInstructions(3);
        Assert.That(crystal.Clock!.Frequency, Is.EqualTo(8_000_000));
    }

    [Test(Description = "The rates the serial peripherals report follow CLKPR: at clk/4 a UBRR of 103 is 2400 baud, not 9600")]
    public void Uno_BaudRateAndSpiFrequency_FollowTheCpuClock()
    {
        var uno = new ArduinoUnoSimulation();
        // UBRR0 = 103; CLKPR = CLKPCE, then CLKPR = 2 (division factor 4)
        uno.WithAsm(@"
            ldi r16, 103
            sts 0xC4, r16
            ldi r16, 0x80
            ldi r17, 0x02
            sts 0x61, r16
            sts 0x61, r17
            done: rjmp done
        ");
        uno.RunInstructions(2);
        Assert.Multiple(() =>
        {
            Assert.That(uno.Serial.Usart.BaudRate, Is.EqualTo(9615));
            Assert.That(uno.Spi.SpiFrequency, Is.EqualTo(4_000_000));
        });

        // The new division is active a cycle after the write, which the STS makes in its second cycle
        uno.RunInstructions(5);
        Assert.Multiple(() =>
        {
            Assert.That(uno.Serial.Usart.BaudRate, Is.EqualTo(2403));
            Assert.That(uno.Spi.SpiFrequency, Is.EqualTo(1_000_000));
            Assert.That(uno.Twi.SclFrequency, Is.EqualTo(250_000), "TWBR = 0: a sixteenth of 4 MHz");
        });
    }
}
