using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// PSR10 (PSR0 on the ATtiny85) without TSM on the ATtinies' presets: Timer/Counter0 at clk/1 is clocked by the system
/// clock past the prescaler the bit resets ("The Timer/Counter can be clocked directly by the system clock (by setting
/// the CS0[2:0] = 1)"), and counts every cycle as without the write.
/// </summary>
[TestFixture]
public class ATtinyPsr10AtClk1Tests
{
    private static byte[] Run(string chip, int psr)
    {
        AvrTestSimulation sim = chip switch { "ATtiny84" => ATtinyX4Simulation.ATtiny84(), "ATtiny85" => new ATtiny85Simulation(), _ => new ATtiny13Simulation() };
        var gtccr = chip switch { "ATtiny84" => 0x23, "ATtiny85" => 0x2c, _ => 0x28 };
        sim.WithAsm($"        rjmp main\n.org 0x40\nmain:\n        ldi r16, 1\n        out 0x33, r16\n        ldi r17, {psr}\n        nop\n" +
                    $"        out 0x{gtccr:x2}, r17\n        in r20, 0x32\n        in r21, 0x32\n        in r22, 0x32\nhang:   rjmp hang\n");
        sim.RunCycles(200);
        return sim.Data[20..23];
    }

    [Test]
    public void Psr10LeavesTimer0AtClk1Counting([Values("ATtiny84", "ATtiny85", "ATtiny13A")] string chip)
    {
        Assert.That(Run(chip, 1), Is.EqualTo(Run(chip, 0)));
    }
}
