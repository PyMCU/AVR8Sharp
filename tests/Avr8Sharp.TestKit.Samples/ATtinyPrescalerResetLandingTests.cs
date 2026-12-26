using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// PSR10 (PSR0 on the ATtiny85) written in cycle C on the ATtinies' presets: the prescaler is a counter on the system
/// clock, and the write wins over its count at the clock edge that lands it, as "A CPU write overrides (has priority over)
/// all counter clear or count operations" has it for TCNT0. It holds zero through C + 1, and Timer/Counter0 at clk/N
/// counts next on the clock of C + 1 + N: an IN in C + N does not read the count, one in C + 1 + N does. The write is made
/// by OUT in cycle C and by STS ending in cycle C ("The internal data SRAM access is performed in two clkCPU cycles").
/// </summary>
[TestFixture]
public class ATtinyPrescalerResetLandingTests
{
    private static AvrTestSimulation Create(string chip) => chip switch {
        "ATtiny84" => ATtinyX4Simulation.ATtiny84(), "ATtiny85" => new ATtiny85Simulation(), _ => new ATtiny13Simulation(),
    };

    private static int Gtccr(string chip) => chip switch { "ATtiny84" => 0x23, "ATtiny85" => 0x2c, _ => 0x28 };

    private static string Write(bool sts, int io) => sts ? $"        sts 0x{io + 0x20:x2}, r16\n" : $"        nop\n        out 0x{io:x2}, r16\n";

    private static byte[] Run(AvrTestSimulation sim, string body)
    {
        sim.WithAsm("        rjmp main\n.org 0x40\nmain:\n" + body + "hang:   rjmp hang\n");
        sim.RunCycles(400);
        return sim.Data[20..24];
    }

    [Test]
    public void Psr10RestartsThePrescalerAtTheLanding([Values("ATtiny84", "ATtiny85", "ATtiny13A")] string chip, [Values] bool sts,
        [Values(2, 3)] int cs)
    {
        var n = cs == 2 ? 8 : 64;
        var body = $"        ldi r16, {cs}\n        out 0x33, r16\n        ldi r16, 0\n        out 0x32, r16\n        ldi r16, 1\n" +
                   Write(sts, Gtccr(chip)) + string.Concat(Enumerable.Repeat("        nop\n", n - 1)) +
                   "        in r20, 0x32\n        in r21, 0x32\n        in r22, 0x32\n";
        var r = Run(Create(chip), body);
        Assert.Multiple(() =>
        {
            Assert.That(r[1], Is.EqualTo(r[0] + 1), "the count on C + 1 + N");
            Assert.That(r[2], Is.EqualTo(r[1]), "none on C + 2 + N");
        });
    }

    [Test(Description = "ATtiny84 13.3.1 TSM: Timer/Counter0 and Timer/Counter1 held under TSM and PSR10 and released by a GTCCR " +
                        "write in cycle C count first together, on the clock of C + 1 + N")]
    public void Attiny84TimersReleasedFromTsmCountFirstTogether([Values] bool sts, [Values(2, 3)] int cs)
    {
        var n = cs == 2 ? 8 : 64;
        // IN TCNT0 in C + N, IN TCNT1L in C + 1 + N, IN TCNT0 in C + 2 + N, IN TCNT1L in C + 3 + N
        var body = "        ldi r16, 0x81\n        out 0x23, r16\n" +
                   $"        ldi r16, {cs}\n        out 0x33, r16\n        out 0x2e, r16\n        ldi r16, 0\n" + Write(sts, 0x23) +
                   string.Concat(Enumerable.Repeat("        nop\n", n - 1)) +
                   "        in r20, 0x32\n        in r21, 0x2c\n        in r22, 0x32\n        in r23, 0x2c\n";
        var r = Run(ATtinyX4Simulation.ATtiny84(), body);
        Assert.That(r, Is.EqualTo(new byte[] { 0, 1, 1, 1 }));
    }
}
