using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Compiled C that runs Timer/Counter0 in phase correct PWM with OCR0A = MAX, then writes a lower OCR0A. "OCRnx
/// changes its value from MAX ... To ensure symmetry around BOTTOM the OCnx value at MAX must correspond to the result
/// of an up-counting Compare Match" (ATmega328P datasheet 15.7.4, Figure 15-7): the output falls at the TOP where the
/// new value takes over, and every pulse after it is centred on BOTTOM, the first one included.
/// </summary>
[TestFixture]
public class PhaseCorrectSymmetryFirmwareTests
{
    // avr-gcc 8.5 -Os for the ATmega328P:
    //   DDRD = _BV(PD6); OCR0A = 0xFF; TCCR0A = _BV(COM0A1) | _BV(WGM00); TCCR0B = _BV(CS00);
    //   for (volatile uint16_t i = 0; i < 400; i++) {}  OCR0A = 0x40; for (;;) {}
    private const string FromMax = """
        :100000000C9434000C943E000C943E000C943E0082
        :100010000C943E000C943E000C943E000C943E0068
        :100020000C943E000C943E000C943E000C943E0058
        :100030000C943E000C943E000C943E000C943E0048
        :100040000C943E000C943E000C943E000C943E0038
        :100050000C943E000C943E000C943E000C943E0028
        :100060000C943E000C943E0011241FBECFEFD8E04C
        :10007000DEBFCDBF0E9440000C945B000C940000DA
        :1000800000D0CDB7DEB780E48AB98FEF87BD81E8B5
        :1000900084BD81E085BD1A82198289819A81803967
        :1000A000914018F080E487BDFFCF89819A81019645
        :0A00B0009A838983F2CFF894FFCF02
        :00000001FF
        """;

    [Test]
    public void OcrWrittenFromMax_EveryPulseCentredOnBottom()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(FromMax);
        var oc0a = new PinEdges(uno, uno.PortD, 6);

        uno.RunCycles(30_000);

        // High on the way in at MAX; then falling at TOP, rising at the down-counting match on 0x40 and falling at the
        // up-counting one: 2 x 64 clocks high, 510 - 128 low, from the first pulse on
        var edges = oc0a.Edges.SkipWhile(e => e.High).ToList();
        var high = new List<long>();
        var low = new List<long>();
        for (var i = 0; i + 1 < edges.Count; i++)
            (edges[i].High ? high : low).Add((long)(edges[i + 1].Cycle - edges[i].Cycle));
        Assert.Multiple(() =>
        {
            Assert.That(high, Has.Count.GreaterThan(20));
            Assert.That(high.Distinct(), Is.EqualTo(new long[] { 128 }), "every pulse, the first one included");
            // 255 - 64 clocks; PinEdges dates an edge after the RJMP in progress, which can take one off
            Assert.That(low.First(), Is.InRange(255 - 0x40 - 1, 255 - 0x40), "from TOP to the down-counting match");
            Assert.That(low.Skip(1).Distinct(), Is.EqualTo(new long[] { 510 - 128 }));
        });
    }
}
