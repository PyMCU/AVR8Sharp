using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The sleep chapters of the three ATtinies say, for Idle and for ADC Noise Reduction,
/// "If the ADC is enabled, a conversion starts automatically when this mode is entered", with no condition on ADATE.
/// A conversion starts with ADATE set as well.
/// </summary>
[TestFixture]
public class AdcTinySleepStartWithAutoTriggerTests
{
    static AvrTestSimulation New(string chip) => chip switch
    {
        "t85" => new ATtiny85Simulation(),
        "t84" => ATtinyX4Simulation.ATtiny84(),
        _ => new ATtiny13Simulation(),
    };

    [TestCase("t85", 0x20, Description = "ATtiny25/45/85 7.1.1 Idle Mode (p. 34): \"If the ADC is enabled, a conversion starts automatically when this mode is entered.\"")]
    [TestCase("t85", 0x28, Description = "ATtiny25/45/85 7.1.2 ADC Noise Reduction Mode (p. 35): \"If the ADC is enabled, a conversion starts automatically when this mode is entered.\"")]
    [TestCase("t84", 0x20, Description = "ATtiny24/44/84 7.1.1 Idle Mode (p. 34): \"If the ADC is enabled, a conversion starts automatically when this mode is entered.\"")]
    [TestCase("t84", 0x28, Description = "ATtiny24/44/84 7.1.2 ADC Noise Reduction Mode (p. 34): \"If the ADC is enabled, a conversion starts automatically when this mode is entered.\"")]
    [TestCase("t13", 0x20, Description = "ATtiny13A 7.1.1 Idle Mode (p. 37): \"If the ADC is enabled, a conversion starts automatically when this mode is entered.\"")]
    [TestCase("t13", 0x28, Description = "ATtiny13A 7.1.2 ADC Noise Reduction Mode (p. 37): \"If the ADC is enabled, a conversion starts automatically when this mode is entered.\"")]
    public void Entering_The_Mode_With_Adate_Set_Starts_A_Conversion(string chip, int mcucr)
    {
        var sim = New(chip);
        // ADTS = 100 (Timer/Counter0 overflow, the timer stopped), ADEN | ADATE, clk/128, no conversion running; then SLEEP
        sim.WithAsm($@"
            ldi  r16, 0x04
            out  0x03, r16
            ldi  r16, 0xA7
            out  0x06, r16
            ldi  r16, {mcucr}
            out  0x35, r16
            sleep
            break
        ");
        sim.RunCycles(100);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        Assert.That(sim.Cpu.ReadData(0x26) & 0x40, Is.EqualTo(0x40), "ADSC: a conversion runs while the CPU sleeps");
    }
}
