using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) 12.5.1, cycle by cycle: IVCE "is cleared by hardware four cycles after it is written",
/// IVSEL is taken "within four cycles", "Interrupts are disabled in the cycle IVCE is set ... If IVSEL is not written,
/// interrupts remain disabled for four cycles". With the project's reading of the timed sequences (the second write up to
/// the fourth cycle after the first), the three must agree: IVCE reads one, an IVSEL write is taken and an interrupt is
/// held in the same four cycles.
/// </summary>
[TestFixture]
public class Mega328IvceWindowCycleTests
{
    private static string Nops(int n) => string.Concat(Enumerable.Repeat("nop\n", n));

    [TestCase(0, 1)]
    [TestCase(1, 1)]
    [TestCase(2, 1)]
    [TestCase(3, 1)]
    [TestCase(4, 0)]
    public void IvceReadsOneThroughTheFourthCycle(int nops, int ivce)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($"ldi r16, 1\nout 0x35, r16\n{Nops(nops)}in r20, 0x35\nbreak");
        uno.RunToBreak();
        Assert.That(uno.Data[20], Is.EqualTo(ivce), $"IN in cycle {nops + 1} after the OUT");
    }

    [TestCase(3, 2)]
    [TestCase(4, 0)]
    public void IvselWriteTakenThroughTheFourthCycle(int nops, int mcucr)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($"ldi r16, 1\nldi r17, 2\nout 0x35, r16\n{Nops(nops)}out 0x35, r17\nin r20, 0x35\nbreak");
        uno.RunToBreak();
        Assert.That(uno.Data[20], Is.EqualTo(mcucr), $"OUT IVSEL in cycle {nops + 1} after the OUT IVCE");
    }

    [Test(Description = "12.5.1: \"If IVSEL is not written, interrupts remain disabled for four cycles\": the SPM ready request, pending from the cycle after IVCE is set, is taken once the instruction in the fourth cycle has completed (three INCs run)")]
    public void InterruptsHeldForTheFourCyclesOfTheWindow()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            jmp main
            .org 0x64
            break
            .org 0x100
        main:
            sei
            ldi r16, 1
            ldi r17, 0x80
            clr r21
            out 0x35, r16
            out 0x37, r17
            inc r21
            inc r21
            inc r21
            inc r21
            inc r21
            break");
        uno.RunToBreak();
        Assert.That((uno.Cpu.Pc, uno.Data[21]), Is.EqualTo((0x32u, (byte)3)));
    }
}
