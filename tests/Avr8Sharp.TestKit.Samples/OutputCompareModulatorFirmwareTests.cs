using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Compiled C on the Mega preset with both outputs of PB7 enabled: "When both OC1C and OC0A are enabled at the same
/// time, the modulator is automatically enabled", and "the type of modulation (logical AND or OR) can be selected
/// by the PORTB7 Register" (ATmega2560 datasheet, 19.2 and Figure 19-3).
/// </summary>
[TestFixture]
public class OutputCompareModulatorFirmwareTests
{
    // avr-gcc 8.5 -Os for the ATmega2560:
    //   DDRB = _BV(PB7);
    //   OCR0A = 3; TCCR0A = _BV(COM0A0) | _BV(WGM01);                 // carrier: CTC, toggle every 4 cycles
    //   OCR1C = 50; TCCR1A = _BV(COM1C1) | _BV(WGM10);                // 8-bit fast PWM, high 51 cycles in 256
    //   TCCR1B = _BV(WGM12) | _BV(CS10); TCCR0B = _BV(CS00); for (;;) {}
    private const string Modulator = """
        :100000000C9472000C947E000C947E000C947E0084
        :100010000C947E000C947E000C947E000C947E0068
        :100020000C947E000C947E000C947E000C947E0058
        :100030000C947E000C947E000C947E000C947E0048
        :100040000C947E000C947E000C947E000C947E0038
        :100050000C947E000C947E000C947E000C947E0028
        :100060000C947E000C947E000C947E000C947E0018
        :100070000C947E000C947E000C947E000C947E0008
        :100080000C947E000C947E000C947E000C947E00F8
        :100090000C947E000C947E000C947E000C947E00E8
        :1000A0000C947E000C947E000C947E000C947E00D8
        :1000B0000C947E000C947E000C947E000C947E00C8
        :1000C0000C947E000C947E000C947E000C947E00B8
        :1000D0000C947E000C947E000C947E000C947E00A8
        :1000E0000C947E0011241FBECFEFD1E2DEBFCDBF46
        :1000F00000E00CBF0E9480000C9494000C9400005F
        :1001000080E884B983E087BD82E484BD82E390E027
        :1001100090938D0080938C0089E080938000809381
        :0C012000810081E085BDFFCFF894FFCF87
        :00000001FF
        """;

    private const ushort PORTB = 0x25;

    /// <summary>The lengths of the high runs and of the low runs between the edges recorded from <paramref name="from"/>.</summary>
    private static (List<long> High, List<long> Low) Runs(PinEdges pb7, ulong from)
    {
        var edges = pb7.Edges.Where(e => e.Cycle >= from).ToList();
        var high = new List<long>();
        var low = new List<long>();
        for (var i = 0; i + 1 < edges.Count; i++)
            (edges[i].High ? high : low).Add((long)(edges[i + 1].Cycle - edges[i].Cycle));
        return (high, low);
    }

    [Test]
    public void BothOutputsOnPb7_AndWithPortb7Low_OrWithPortb7High()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithHex(Modulator);
        var pb7 = new PinEdges(mega, mega.PortB, 7);

        mega.RunCycles(1000);
        var andFrom = mega.Cpu.Cycles;
        mega.RunCycles(256 * 8);
        var and = Runs(pb7, andFrom);

        // The firmware spins; switch the modulation from outside
        mega.Cpu.WriteData(PORTB, 0x80);
        mega.RunCycles(300);
        var orFrom = mega.Cpu.Cycles;
        mega.RunCycles(256 * 8);
        var or = Runs(pb7, orFrom);

        Assert.Multiple(() =>
        {
            // AND: bursts of the 4-cycle carrier while OC1C is high (its 51 cycles cut the first pulse to 2), low
            // for the other 206 cycles of each 256-cycle period
            Assert.That(and.High.Distinct().Order().ToArray(), Is.EqualTo(new long[] { 2, 4 }), "AND: high runs");
            Assert.That(and.Low.Distinct().Order().ToArray(), Is.EqualTo(new long[] { 4, 206 }), "AND: low runs");
            Assert.That(and.High.Sum() / and.High.Count(h => h == 2), Is.EqualTo(26), "AND: high cycles per period");
            Assert.That(Periodic(pb7, andFrom, orFrom - 300), Is.True, "AND: the same edges every 256 cycles");
            // OR: high through OC1C's high time and the carrier pulse it starts in, the carrier for the rest, whose
            // first low half-period OC1C's fall cuts to 2
            Assert.That(or.Low.Distinct().Order().ToArray(), Is.EqualTo(new long[] { 2, 4 }), "OR: low runs");
            Assert.That(or.High.Distinct().Order().ToArray(), Is.EqualTo(new long[] { 4, 54 }), "OR: high runs");
            Assert.That(Periodic(pb7, orFrom, mega.Cpu.Cycles), Is.True, "OR: the same edges every 256 cycles");
        });
    }

    // Every edge between from and until comes back with the same direction 256 cycles later, the period of OC1C
    private static bool Periodic(PinEdges pb7, ulong from, ulong until)
    {
        var edges = pb7.Edges.Where(e => e.Cycle >= from && e.Cycle < until).ToList();
        return edges.Count > 20 && edges.Where(e => e.Cycle + 256 < until).All(e => edges.Contains((e.Cycle + 256, e.High)));
    }
}
