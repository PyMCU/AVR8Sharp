using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) 12.4.1 and ATtiny25/45/85 (2586Q) 11.9.1, GTCCR, TSM: "In this mode, the
/// value that is written to the PSR10 [PSR0] bit is kept, hence keeping the Prescaler Reset signal asserted. This
/// ensures that the Timer/Counter is halted and can be configured without the risk of advancing during configuration."
/// Figure 12-2 / 11-3 draws T0 (and the undivided clkI/O) round the prescaler's Clear; by the project's rule the
/// register's own description wins over the figure, as it does for CS0 = 1: T0 edges do not count while TSM holds the
/// reset.
/// </summary>
public abstract class ATtinyTsmHaltsTheExternalClockFinding
{
    const ushort DDRB = 0x37, PORTB = 0x38, TCCR0B = 0x53, TCNT0 = 0x52;
    protected abstract AvrTestSimulation New();
    protected abstract ushort GTCCR { get; }

    [TestCase(7)]
    [TestCase(6)]
    [Description("12.4.1 / 11.9.1 TSM: \"This ensures that the Timer/Counter is halted and can be configured without the risk " +
                 "of advancing during configuration\": with TSM and PSR10 [PSR0] set, T0 edges do not advance TCNT0")]
    public void TsmHaltsATimerClockedByT0(int cs)
    {
        var s = New();
        s.Cpu.WriteData(DDRB, 4);
        s.Cpu.WriteData(PORTB, (byte)(cs == 7 ? 0 : 4));
        s.Cpu.WriteData(GTCCR, 0x81);
        s.Cpu.WriteData(TCCR0B, (byte)cs);
        s.RunCycles(5);
        for (var i = 0; i < 3; i++)
        {
            s.Cpu.WriteData(PORTB, (byte)(cs == 7 ? 4 : 0)); s.RunCycles(5);
            s.Cpu.WriteData(PORTB, (byte)(cs == 7 ? 0 : 4)); s.RunCycles(5);
        }
        Assert.That(s.Cpu.ReadData(TCNT0), Is.Zero, "halted");
    }
}

[TestFixture]
public class ATtiny13TsmHaltsTheExternalClockFindingTests : ATtinyTsmHaltsTheExternalClockFinding
{
    protected override AvrTestSimulation New() => new ATtiny13Simulation();
    protected override ushort GTCCR => 0x48;
}

[TestFixture]
public class ATtiny85TsmHaltsTheExternalClockFindingTests : ATtinyTsmHaltsTheExternalClockFinding
{
    protected override AvrTestSimulation New() => new ATtiny85Simulation();
    protected override ushort GTCCR => 0x4C;
}
