using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The pins of the ATtinies that several alternate functions drive: each keeps its own override, and the port combines
/// them as the chip's "Overriding Signals for Alternate Functions" table says.
/// </summary>
[TestFixture]
public class PortOverrideSourcesTests
{
    // From the second audit of the ATtiny core chapters, as written there
    [TestCase(true), TestCase(false), TestCase(null)]
    [Description("ATtiny85 10.3.1 Table 10-5, PB1: PVOE = OC0B Enable + OC1A Enable + USI_THREE_WIRE, PVOV = OC0B + OC1A + DO: " +
                 "with DO = 1 in three-wire mode PB1 is high even while OC0B, enabled and cleared on compare match, is 0")]
    public void Attiny85Pb1IsTheOrOfDoAndOc0b(bool? timerFirst)
    {
        var sim = new ATtiny85Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(0x37, 0x02);          // DDB1
        void Timer()
        {
            cpu.WriteData(0x48, 20);        // OCR0B
            cpu.WriteData(0x4A, 0x20);      // COM0B1:0 = 10, clear OC0B on compare match
            cpu.WriteData(0x53, 0x01);      // clk/1
        }
        void Usi()
        {
            cpu.WriteData(0x2F, 0x80);      // USIDR: DO = 1
            cpu.WriteData(0x2D, 0x10);      // three-wire
        }
        if (timerFirst == null) Usi(); else if (timerFirst.Value) { Timer(); Usi(); } else { Usi(); Timer(); }
        sim.RunCycles(100);
        Assert.That(cpu.ReadData(0x36) & 0x02, Is.EqualTo(0x02), "PB1 = OC0B + DO");
    }

    // From the second audit of the ATtiny core chapters, as written there
    [TestCase(true)]
    [TestCase(false)]
    [Description("10.2.1 Table 10-4, PA5: PVOE = (/USIWM1 • USIWM0) + OC1B enable, PVOV = /USIWM1 • USIWM0 • DO + " +
                 "(USIWM1 + /USIWM0) • OC1B: in three-wire mode DO drives PA5 even while OC1B is enabled; and 10.2.1, DO: " +
                 "\"Data output (DO) overrides PORTA5 value and it is driven to the port when the data direction bit DDA5 is set\"")]
    public void UsiDataOutputTakesPa5FromOc1b(bool timerFirst)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(0x3A, 0x20);          // DDA5
        void Timer()
        {
            cpu.WriteData(0x48, 20);        // OCR1BL
            cpu.WriteData(0x4F, 0x20);      // COM1B1:0 = 10, clear OC1B on compare match
            cpu.WriteData(0x4E, 0x01);      // clk/1
        }
        void Usi()
        {
            cpu.WriteData(0x2F, 0x80);      // USIDR: DO = 1
            cpu.WriteData(0x2D, 0x10);      // USIWM1:0 = 01, three-wire
        }
        if (timerFirst) { Timer(); Usi(); } else { Usi(); Timer(); }
        sim.RunCycles(100);                 // past the compare match
        Assert.That(cpu.ReadData(0x39) & 0x20, Is.EqualTo(0x20), "PA5 shows DO");
    }

    // From the second audit of the ATtiny core chapters, as written there
    [Test]
    [Description("10.2.1 Table 10-4, PA5: with the USI out of three-wire mode the OC1B enable alone selects PVOV = OC1B")]
    public void Oc1bKeepsPa5WhenTheUsiLeavesThreeWireMode()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(0x3A, 0x20);          // DDA5
        cpu.WriteData(0x48, 20);            // OCR1BL
        cpu.WriteData(0x4F, 0x30);          // COM1B1:0 = 11, set OC1B on compare match
        cpu.WriteData(0x4E, 0x01);          // clk/1
        sim.RunCycles(100);
        Assert.That(cpu.ReadData(0x39) & 0x20, Is.EqualTo(0x20), "OC1B set by the match");
        cpu.WriteData(0x2D, 0x10);          // three-wire: DO (USIDR = 0) takes the pin
        sim.RunCycles(4);
        cpu.WriteData(0x2D, 0x00);          // USI off again
        sim.RunCycles(4);
        Assert.That(cpu.ReadData(0x39) & 0x20, Is.EqualTo(0x20), "PA5 shows OC1B again, not PORTA5");
    }

    [Test(Description = "ATtiny84 Table 10-4, PA5: while three-wire mode is on DO wins, so DO = 0 holds PA5 low with OC1B high")]
    public void Attiny84DoLowWinsOverOc1bHigh()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(0x3A, 0x20);
        cpu.WriteData(0x4F, 0x30);          // COM1B = 11
        cpu.WriteData(0x42, 0x40);          // TCCR1C: FOC1B, OC1B = 1
        cpu.WriteData(0x2D, 0x10);          // three-wire, USIDR = 0
        sim.RunCycles(4);
        Assert.That(cpu.ReadData(0x39) & 0x20, Is.Zero);
    }

    // ATtiny85 Timer/Counter0: TCCR0A 0x4A, TCCR0B 0x53 (FOC0A bit 7); TC1: TCCR1 0x50, OCR1A 0x4E, OCR1C 0x4D
    private static void ForceOc0a(AVR8Sharp.Core.Cpu cpu, bool high)
    {
        cpu.WriteData(0x4A, (byte)(high ? 0xc0 : 0x80));   // COM0A = 11 (set) or 10 (clear) on compare match
        cpu.WriteData(0x53, 0x80);                         // FOC0A
    }

    [TestCase(true)]
    [TestCase(false)]
    [Description("ATtiny85 Table 10-5, PB0: PVOE = OC0A Enable + (inverted) OC1A Enable + ..., PVOV = OC0A + (inverted) OC1A: " +
                 "with OC0A high the pin stays high through the PWM period of the inverted OC1A; with OC0A low it follows it")]
    public void Attiny85Pb0IsTheOrOfOc0aAndTheInvertedOc1a(bool oc0aHigh)
    {
        var sim = new ATtiny85Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(0x37, 0x01);          // DDB0
        cpu.WriteData(0x4D, 99);            // OCR1C: TOP
        cpu.WriteData(0x4E, 50);            // OCR1A
        cpu.WriteData(0x50, 0x51);          // TCCR1: PWM1A, COM1A = 01 (OC1A and its inverse), clk/1
        ForceOc0a(cpu, oc0aHigh);
        int high = 0, low = 0;
        for (var i = 0; i < 200; i++)
        {
            sim.RunCycles(1);
            if ((cpu.ReadData(0x36) & 0x01) != 0) high++; else low++;
        }
        if (oc0aHigh) Assert.That(low, Is.Zero, "OC0A (1) OR the inverted OC1A");
        else Assert.That((high > 0, low > 0), Is.EqualTo((true, true)), "the inverted OC1A alone");
    }

    [Test(Description = "ATtiny85 Table 10-5, PB0 in two-wire mode: DDOV = (SDA low + PORTB0 low) • DDB0, so OC0A enabled and low " +
                        "does not pull the line while the USI and PORTB0 release it")]
    public void Attiny85TimerLowDoesNotPullSda()
    {
        var sim = new ATtiny85Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(0x38, 0x01);          // PORTB0
        cpu.WriteData(0x37, 0x01);          // DDB0
        cpu.WriteData(0x2F, 0x80);          // USIDR: SDA released
        cpu.WriteData(0x2D, 0x20);          // two-wire
        ForceOc0a(cpu, false);
        sim.RunCycles(2);
        Assert.Multiple(() =>
        {
            Assert.That(sim.PortB.GetPinState(0), Is.EqualTo(PinState.Input), "released");
            Assert.That(cpu.ReadData(0x36) & 0x01, Is.EqualTo(0x01), "the bus holds it high");
        });
        cpu.WriteData(0x2F, 0x00);          // the USI pulls SDA low
        sim.RunCycles(2);
        Assert.That(sim.PortB.GetPinState(0), Is.EqualTo(PinState.Low));
    }

    [Test(Description = "ATtiny85 Table 10-5, PB0 in two-wire mode: the driven level is PVOV = OC0A + OC1A, and the driver is open drain: " +
                        "with OC0A high the line is not pulled low even when PORTB0 asks for it")]
    public void Attiny85TimerHighReleasesSda()
    {
        var sim = new ATtiny85Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(0x37, 0x01);          // DDB0, PORTB0 = 0: drive
        cpu.WriteData(0x2D, 0x20);          // two-wire, USIDR = 0
        sim.RunCycles(2);
        Assert.That(sim.PortB.GetPinState(0), Is.EqualTo(PinState.Low));
        ForceOc0a(cpu, true);
        sim.RunCycles(2);
        Assert.That(sim.PortB.GetPinState(0), Is.EqualTo(PinState.Input));
    }

    [TestCase(false)]
    [TestCase(true)]
    [Description("ATtiny84 Table 10-4, PA6: PVOE = (USIWM1 • DDA6) + OC1A enable, PVOV = /(USIWM1 • DDA6) • OC1A, DDOV = (SDA low + PORTA6 low) " +
                 "• DDA6: in two-wire mode the USI pulling SDA low drives 0 whatever OC1A is, and releasing it releases the line")]
    public void Attiny84Pa6InTwoWireModeIgnoresOc1a(bool oc1aHigh)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(0x3B, 0x40);          // PORTA6
        cpu.WriteData(0x3A, 0x40);          // DDA6
        cpu.WriteData(0x2D, 0x20);          // two-wire, USIDR = 0: SDA low
        cpu.WriteData(0x4F, (byte)(oc1aHigh ? 0xc0 : 0x80));   // COM1A = 11 or 10
        cpu.WriteData(0x42, 0x80);          // TCCR1C: FOC1A
        sim.RunCycles(2);
        Assert.That(sim.PortA.GetPinState(6), Is.EqualTo(PinState.Low), "pulled low");
        cpu.WriteData(0x2F, 0x80);          // released
        sim.RunCycles(2);
        Assert.That(sim.PortA.GetPinState(6), Is.EqualTo(PinState.Input), "released, whatever OC1A is");
    }

    [Test(Description = "A reset, which runs the reset sequence twice for a held reset, clears every source: PB1 is the port's again")]
    public void ResetClearsEverySource()
    {
        var sim = new ATtiny85Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(0x37, 0x02);
        cpu.WriteData(0x2F, 0x80);
        cpu.WriteData(0x2D, 0x10);          // DO = 1
        cpu.WriteData(0x4A, 0x30);          // COM0B = 11
        cpu.WriteData(0x53, 0x40);          // FOC0B
        cpu.Reset();
        cpu.WriteData(0x37, 0x02);          // an output again, PORTB1 = 0
        Assert.That(cpu.ReadData(0x36) & 0x02, Is.Zero);
    }
}
