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

    // The write in cycle W, then reads that sample in cycle W + after; r20 holds what was read. reader: IN, LDS or LDD
    private static byte WriteThenRead(bool sts, bool lds, int io, int value, int readIo, int after, string? setup = null,
        bool ldd = false, Action<ATtiny85Simulation>? board = null)
    {
        var src = new StringBuilder();
        if (setup != null) src.AppendLine(setup);
        src.AppendLine($"ldi r28, {(readIo + 0x20) & 0xff}");
        src.AppendLine("ldi r29, 0");
        src.AppendLine($"ldi r16, {value}");
        // OUT in W, or STS in W - 1 and W: either way the next instruction starts in W + 1
        src.AppendLine(sts ? $"sts {io + 0x20}, r16" : $"out {io}, r16");
        // IN reads in the cycle it runs in; LDS in its second
        var nops = after - 1 - (lds || ldd ? 1 : 0);
        for (var i = 0; i < nops; i++) src.AppendLine("nop");
        src.AppendLine(ldd ? "ldd r20, Y+0" : lds ? $"lds r20, {readIo + 0x20}" : $"in r20, {readIo}");
        src.AppendLine("loop: rjmp loop");
        var sim = new ATtiny85Simulation();
        board?.Invoke(sim);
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

    public enum Reader { In, Lds, Ldd }

    // Figure 12-2, CK: "1/2 CK Delay", "1 CK Delay" through the input synchronisation, then the counter's clock, "1 CK
    // Delay", "1/2 CK Delay" back: a TCNT1 written in W is in the counter from W + 3 and reads back from W + 4 (12.2:
    // "The read back values are delayed for the Timer/Counter1 (TCNT1) register"). The timer is stopped
    [Test, Description("TCNT1 written in W reads back from W + 4 on CK, by IN, LDS and LDD alike, written by OUT or STS")]
    public void TcntReadsBackFromW4([Values(false, true)] bool sts, [Values] Reader reader, [Values(3, 4)] int after)
    {
        var tcnt = WriteThenRead(sts, reader == Reader.Lds, 0x2f, 0x55, 0x2f, after, ldd: reader == Reader.Ldd);
        Assert.That(tcnt, Is.EqualTo(after >= 4 ? 0x55 : 0));
    }

    // On PCK: "1..2 PCK Delay", "1 PCK Delay" in and "~1 CK Delay", "No Delay" out, rounded to whole cycles as the model
    // does: in the counter and read back from W + 2
    [Test, Description("TCNT1 written in W reads back from W + 2 on PCK: IN in W + 1 still reads the old count")]
    public void TcntReadsBackFromW2OnPck([Values(false, true)] bool sts, [Values(1, 2)] int after)
    {
        var tcnt = WriteThenRead(sts, false, 0x2f, 0x55, 0x2f, after, board: Pck);
        Assert.That(tcnt, Is.EqualTo(after >= 2 ? 0x55 : 0));
    }

    [Test, Description("TCNT1 written in W reads back from W + 2 on PCK by LDS and LDD too, whose second cycle reads in W + 2 at the earliest")]
    public void TcntReadsBackFromW2OnPckByLoads([Values(false, true)] bool sts, [Values(Reader.Lds, Reader.Ldd)] Reader reader)
    {
        var tcnt = WriteThenRead(sts, reader == Reader.Lds, 0x2f, 0x55, 0x2f, 2, ldd: reader == Reader.Ldd, board: Pck);
        Assert.That(tcnt, Is.EqualTo(0x55));
    }

    private static void Pck(ATtiny85Simulation sim)
    {
        sim.Cpu.WriteData(0x47, PLLE);
        sim.Cpu.WriteData(0x47, PLLE | 0x04);
    }

    // GTCCR passes the input synchronisation as TCNT1 does (GTCCR_SI, Figure 12-2): FOC1A acts on OC1A when it is through,
    // in W + 2 for a write landing at the start of W + 1, the model's rounding of 1/2 + 1 CK. The port dates the edge W + 2
    // and PINx reads it from W + 3 ("a level on the pin at cycle t reads in PINx from t + 1", Figure 14-4)
    [Test, Description("FOC1A written in W with COM1A = 11: PB1 reads high in PINB from W + 3, by IN, LDS and LDD alike, written by OUT or STS")]
    public void Foc1aMovesTheFirstPinReadFromW3([Values(false, true)] bool sts, [Values] Reader reader, [Values(2, 3)] int after)
    {
        // DDRB1 set, COM1A = 11 (set on match), the timer stopped; the set-up is long through the synchronisation
        const string setup = "ldi r17, 0x02\nout 0x17, r17\nldi r17, 0x30\nout 0x30, r17\nnop\nnop\nnop\nnop";
        var pinb = WriteThenRead(sts, reader == Reader.Lds, 0x2c, 0x04, 0x16, after, setup, ldd: reader == Reader.Ldd);
        Assert.That(pinb & 0x02, Is.EqualTo(after >= 3 ? 0x02 : 0));
    }

    // PSR1 passes GTCCR_SI as TCNT1 passes TCNT1_SI and resets the prescaler where a written TCNT1 is loaded into the
    // counter: from W + 3 on CK. As a written counter holds its value through that cycle ("A CPU write overrides (has
    // priority over) all counter clear or count operations"), the prescaler is zero through W + 3 and its tap for /N
    // goes over N clocks later: the first count at CK/8 is on W + 11, and TCNT1 reads it from W + 12. On PCK the
    // write reaches the prescaler at the end of W + 1 and the first PCK edge after it counts: at PCK/64, eight cycles
    // of an 8 MHz CPU, the first count is on W + 10 and reads at once
    [Test, Description("PSR1 written in W, CK/8: TCNT1 reads the first count of the restarted prescaler from W + 12")]
    public void Psr1RestartsThePrescalerOnCk([Values(false, true)] bool sts, [Values] Reader reader, [Values(10, 11, 12, 13)] int after)
    {
        const string setup = "ldi r17, 0x04\nout 0x30, r17\nnop\nnop\nnop\nnop";
        var baseline = WriteThenRead(sts, reader == Reader.Lds, 0x2c, 0x02, 0x2f, 5, setup, ldd: reader == Reader.Ldd);
        var tcnt = WriteThenRead(sts, reader == Reader.Lds, 0x2c, 0x02, 0x2f, after, setup, ldd: reader == Reader.Ldd);
        Assert.That(tcnt - baseline, Is.EqualTo(after >= 12 ? 1 : 0), $"read in W + {after}");
    }

    [Test, Description("PSR1 written in W, PCK/64: TCNT1 reads the first count of the restarted prescaler from W + 10")]
    public void Psr1RestartsThePrescalerOnPck([Values(false, true)] bool sts, [Values] Reader reader, [Values(8, 9, 10, 11)] int after)
    {
        const string setup = "ldi r17, 0x07\nout 0x30, r17\nnop\nnop\nnop\nnop";
        var baseline = WriteThenRead(sts, reader == Reader.Lds, 0x2c, 0x02, 0x2f, 3, setup, ldd: reader == Reader.Ldd, board: Pck);
        var tcnt = WriteThenRead(sts, reader == Reader.Lds, 0x2c, 0x02, 0x2f, after, setup, ldd: reader == Reader.Ldd, board: Pck);
        Assert.That(tcnt - baseline, Is.EqualTo(after >= 10 ? 1 : 0), $"read in W + {after}");
    }
}
