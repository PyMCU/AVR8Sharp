using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 13.3.1, TSM: "In this mode, the value that is written to the PSR10 bit is kept, hence keeping the
/// Prescaler Reset signal asserted. This ensures that the Timer/Counter is halted and can be configured without the risk
/// of advancing during configuration." The bit's description names no exception for the clock select. Figure 13-2 draws
/// both clkI/O (CSn = 1) and the T0 synchroniser around the prescaler's Clear; by the rule that a register's description wins over a
/// figure, a timer on Tn is halted as one at CSn = 1 is.
/// </summary>
[TestFixture]
public class ATtiny84TsmExternalClockFindingTests
{
    [TestCase(0, 0x53, 0x52, 3, Description = "13.3.1 TSM with Timer/Counter0 on T0 (PA3), CS0 = 7: \"the Timer/Counter is halted\"")]
    [TestCase(1, 0x4E, 0x4C, 4, Description = "13.3.1 TSM with Timer/Counter1 on T1 (PA4), CS1 = 7: \"the Timer/Counter is halted\"")]
    public void TsmHaltsATimerOnItsExternalClock(int timer, int tccrb, int tcnt, int pin)
    {
        var t = ATtinyX4Simulation.ATtiny84();
        t.Cpu.WriteData((ushort)tccrb, 7);
        t.Cpu.WriteData(0x43, 0x81);                 // GTCCR: TSM, PSR10
        t.RunCycles(5);
        for (var i = 0; i < 3; i++)
        {
            t.PortA.SetPinValue((byte)pin, true); t.RunCycles(4);
            t.PortA.SetPinValue((byte)pin, false); t.RunCycles(4);
        }
        Assert.That(t.Cpu.ReadData((ushort)tcnt), Is.Zero, "halted while TSM holds the prescaler reset");
    }
}
