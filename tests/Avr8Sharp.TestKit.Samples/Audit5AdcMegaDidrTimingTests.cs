using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth datasheet audit: the cycle from which a DIDR bit written by STS shows in PINx (ATmega328P DIDR0 and PORTC,
/// ATmega2560 DIDR0 and PORTF, DIDR2 and PORTK). The DIDR descriptions have the PIN bit "always read as zero when this
/// bit is set"; 14.2.5 (13.2.5 on the ATmega2560) puts the input's clamp "at the input of the Schmitt Trigger", before
/// the synchroniser of PINx (Figures 14-2 and 14-4), and DIDR acts on the same gate through DIEOE (Figure 14-5). The
/// emulator follows the pad: the change reads back through the synchroniser, one cycle after the write lands.
/// </summary>
[TestFixture]
public class Audit5AdcMegaDidrTimingTests
{
    // STS DIDR in cycles 4 and 5 (access in 5, landing at the start of 6), then nops and the read
    private static int Run(string chip, int didr, int pinAddress, int pin, bool set, int readAt, bool lds)
    {
        AvrTestSimulation board;
        if (chip == "m328") { var uno = new ArduinoUnoSimulation(); uno.PortC.SetPinValue((byte)pin, true); board = uno; }
        else
        {
            var mega = new ArduinoMegaSimulation();
            (pinAddress == 0x2f ? mega.PortF : mega.PortK).SetPinValue((byte)pin, true);
            board = mega;
        }
        var bit = 1 << pin;
        // Cycles 0 to 3: the value to write and, to clear, the bit set by an STS in 2 and 3; the STS under test in 4 and 5
        var src = set
            ? $"ldi r18, 0x{bit:X2}\nnop\nnop\nnop\n"
            : $"ldi r18, 0x00\nldi r16, 0x{bit:X2}\nsts 0x{didr:X2}, r16\n";
        src += $"sts 0x{didr:X2}, r18\n";
        var readStart = readAt - (lds ? 1 : 0);
        src += string.Concat(Enumerable.Repeat("nop\n", readStart - 6));
        src += lds ? $"lds r24, 0x{pinAddress:X2}\n" : $"in r24, 0x{pinAddress - 0x20:X2}\n";
        board.WithAsm(src + "break\n");
        board.RunCycles(readAt + 6);
        return board.Data[24] & bit;
    }

    private static IEnumerable<TestCaseData> Cases()
    {
        var pins = new (string Chip, int Didr, int PinAddress, int Bit, string Name)[]
        {
            ("m328", 0x7e, 0x26, 0, "ATmega328P DIDR0 ADC0D, PC0"),
            ("m328", 0x7e, 0x26, 5, "ATmega328P DIDR0 ADC5D, PC5"),
            ("m2560", 0x7e, 0x2f, 3, "ATmega2560 DIDR0 ADC3D, PF3"),
            ("m2560", 0x7d, 0x106, 6, "ATmega2560 DIDR2 ADC14D, PK6"),
        };
        foreach (var p in pins)
        foreach (var set in new[] { true, false })
        foreach (var readAt in new[] { 6, 7, 8 })
        foreach (var lds in new[] { false, true })
        {
            if (lds && readAt < 7) continue;        // an LDS after the STS makes its access in 7 at the earliest
            if (!lds && p.PinAddress > 0x5f) continue;     // PINK is out of IN's reach
            // landing at 6: the read in 6 still has the old level, from 7 on the new one
            var expected = (readAt >= 7) == set ? 0 : 1 << p.Bit;
            yield return new TestCaseData(p.Chip, p.Didr, p.PinAddress, p.Bit, set, readAt, lds, expected)
                .SetName($"{p.Name}: {(set ? "set" : "cleared")}, {(lds ? "LDS" : "IN")} in cycle {readAt} (landing + {readAt - 6})");
        }
    }

    [TestCaseSource(nameof(Cases))]
    [Description("ATmega328P 24.9.5 / ATmega2560 26.8.6, 26.8.7: \"When this bit is written logic one, the digital input buffer on the corresponding ADC pin is disabled. The corresponding PIN Register bit will always read as zero when this bit is set\"; 14.2.5 / 13.2.5: \"the digital input signal can be clamped to ground at the input of the Schmitt Trigger\", before the PINx synchroniser")]
    public void Didr_Reads_Back_Through_The_Synchroniser(string chip, int didr, int pinAddress, int pin, bool set, int readAt, bool lds, int expected)
    {
        Assert.That(Run(chip, didr, pinAddress, pin, set, readAt, lds), Is.EqualTo(expected));
    }
}
