using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The EEPROM's programming time counts from the landing of the EEPE write, by the rule ("a write lands at the end of its
/// cycle", docs/compat/index.md): EEPE written by OUT, or by an STS whose write is in its second cycle, in cycle C clears at
/// the start of C + 1 + the programming time (3.4 ms, Table 5-1 / 8-1). An IN or LDS in the cycle before reads EEPE set, in
/// that cycle clear.
/// </summary>
[TestFixture]
public class EepromWriteLandingTests
{
    private static (int Before, int At) ReadAroundTheEnd(AvrTestSimulation sim, string eecrWrite, string read, ulong duration, bool sts)
    {
        sim.WithAsm("ldi r16, 0x04\nldi r18, 0x02\n" + eecrWrite.Replace("RV", "r16") + "\n" + eecrWrite.Replace("RV", "r18") +
                    "\n" + read + "\n" + read + "\nbreak");
        sim.RunInstructions(3);                                   // up to the EEPE write
        var c = sim.Cpu.Cycles + (sts ? 1UL : 0UL);                // the cycle of the write
        sim.RunInstructions(1);
        var due = c + 1 + duration;
        var readOffset = read.StartsWith("lds") ? 1UL : 0UL;
        sim.Cpu.Cycles = due - 1 - readOffset;
        sim.Cpu.Tick();
        sim.RunInstructions(1);
        var before = sim.Cpu.Mmio.Data[17] & 0x02;
        sim.Cpu.Cycles = due - readOffset;
        sim.Cpu.Tick();
        sim.RunInstructions(1);
        return (before, sim.Cpu.Mmio.Data[17] & 0x02);
    }

    [Test(Description = "ATtiny85: EECR written by OUT: EEPE clears 27,200 cycles (3.4 ms at 8 MHz) after the landing, read by IN")]
    public void Attiny85WriteEndsAtTheLandingPlusTheProgrammingTime()
    {
        var (before, at) = ReadAroundTheEnd(new ATtiny85Simulation(), "out 0x1c, RV", "in r17, 0x1c", 27_200, false);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo(0x02), "the cycle before");
            Assert.That(at, Is.Zero, "the cycle of the end");
        });
    }

    [Test(Description = "ATmega328P: EECR written by STS: EEPE clears 54,400 cycles (3.4 ms at 16 MHz) after the landing, read by LDS")]
    public void MegaWriteByStsEndsAtTheLandingPlusTheProgrammingTime()
    {
        var (before, at) = ReadAroundTheEnd(new ArduinoUnoSimulation(), "sts 0x3f, RV", "lds r17, 0x3f", 54_400, true);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo(0x02), "the cycle before");
            Assert.That(at, Is.Zero, "the cycle of the end");
        });
    }
}
