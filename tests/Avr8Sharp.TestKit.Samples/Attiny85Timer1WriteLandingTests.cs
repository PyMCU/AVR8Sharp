using System.Text;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// What a write to the ATtiny85's Timer/Counter1 registers starts, counted from its landing: a write made in cycle W lands
/// at the end of W, the start of W + 1 (docs/compat/index.md, "Half clock cycles"). Each program writes by OUT in cycle W,
/// or by STS one cycle earlier so that its second cycle writes in W, and reads by IN in cycle R or by LDS one cycle
/// earlier so that its second cycle reads in R.
/// </summary>
[TestFixture]
public class Attiny85Timer1WriteLandingTests
{
    const int PLLCSR = 0x27; // I/O address
    const int PLLE = 0x02;
    const int PLOCK = 0x01;

    // The write in cycle W, then reads that sample in cycle W + after; r20 holds what was read
    private static byte WriteThenRead(bool sts, bool lds, int io, int value, int readIo, int after)
    {
        var src = new StringBuilder();
        src.AppendLine($"ldi r16, {value}");
        // OUT in W, or STS in W - 1 and W: either way the next instruction starts in W + 1
        src.AppendLine(sts ? $"sts {io + 0x20}, r16" : $"out {io}, r16");
        // IN reads in the cycle it runs in; LDS in its second
        var nops = after - 1 - (lds ? 1 : 0);
        for (var i = 0; i < nops; i++) src.AppendLine("nop");
        src.AppendLine(lds ? $"lds r20, {readIo + 0x20}" : $"in r20, {readIo}");
        src.AppendLine("loop: rjmp loop");
        var sim = new ATtiny85Simulation();
        sim.WithAsm(src.ToString());
        sim.RunCycles(after + 50);
        return sim.Cpu.Mmio.Data[20];
    }

    [Test, Description("PLLCSR, PLOCK: \"The steady state is obtained within 100 us\" (12.3.9); the text gives no count in cycles, so by the rule the 100 us count from the landing of the write that sets PLLE: at 8 MHz PLOCK reads one from W + 1 + 800")]
    public void PlockCountsFromTheLanding(
        [Values(false, true)] bool sts, [Values(false, true)] bool lds, [Values(799, 800, 801, 802)] int after)
    {
        var plock = WriteThenRead(sts, lds, PLLCSR, PLLE, PLLCSR, after) & PLOCK;
        Assert.That(plock, Is.EqualTo(after >= 801 ? PLOCK : 0), $"read in W + {after}");
    }
}
