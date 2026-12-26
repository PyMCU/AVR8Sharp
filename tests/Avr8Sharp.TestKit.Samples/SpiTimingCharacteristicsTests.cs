using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// "SPI Timing Parameters", ATmega328P 29.6 Table 29-13 with Figures 29-3 and 29-4, ATmega2560 31.7 Table 31-8 with
/// Figures 31-7 and 31-8, the rows that come to whole CPU cycles, on the Uno and Mega presets with firmware. Every edge
/// is dated with Cpu.EventCycle. Characteristics audit of the fifth pass.
/// </summary>
[TestFixture(false)]
[TestFixture(true)]
public class SpiTimingCharacteristicsTests(bool mega)
{
    // Port B: the Uno has SS, MOSI, MISO, SCK on PB2, PB3, PB4, PB5, the Mega on PB0, PB2, PB3, PB1
    private int Ss => mega ? 0 : 2;
    private int Mosi => mega ? 2 : 3;
    private int Miso => mega ? 3 : 4;
    private int Sck => mega ? 1 : 5;

    private (AvrTestSimulation Sim, GpioPort PortB, Func<ulong> Cycle) Board()
    {
        if (mega)
        {
            var m = new ArduinoMegaSimulation();
            return (m, m.PortB, () => m.Cpu.EventCycle);
        }
        var u = new ArduinoUnoSimulation();
        return (u, u.PortB, () => u.Cpu.EventCycle);
    }

    // Straight-line code: the host acts between any two cycles
    private static string Sled(int n) => "\n" + string.Concat(Enumerable.Repeat("nop\n", n)) + "end: rjmp end\n";

    [TestCase(0x00, 0, 4)]
    [TestCase(0x01, 0, 16)]
    [TestCase(0x02, 0, 64)]
    [TestCase(0x03, 0, 128)]
    [TestCase(0x00, 1, 2)]
    [TestCase(0x01, 1, 8)]
    [Description("Rows 1, 2 and 6 (Master): SCK period \"See Table 19-5\" (21-5 on the ATmega2560), SCK high/low \"50% duty cycle\", Out to SCK " +
                 "\"0.5 * tsck\": in mode 0, after OUT SPDR, MOSI carries the MSB half an SCK period before the first SCK edge, and SCK is high " +
                 "and low for half a period each, eight periods")]
    public void MasterSckPeriodDutyAndOutToSck(int spr, int spi2x, int divider)
    {
        var (sim, portB, cycle) = Board();
        var sck = new List<(ulong, bool)>();
        var mosi = new List<(ulong, bool)>();
        portB.AddListener((value, previous) =>
        {
            if (((value ^ previous) & (1 << Sck)) != 0) sck.Add((cycle(), (value & (1 << Sck)) != 0));
            if (((value ^ previous) & (1 << Mosi)) != 0) mosi.Add((cycle(), (value & (1 << Mosi)) != 0));
        });
        sim.WithAsm($"""
            ldi r16, {(1 << Ss) | (1 << Sck) | (1 << Mosi)}
            out 0x04, r16
            ldi r16, {spi2x}
            out 0x2d, r16
            ldi r16, {0x50 | spr}
            out 0x2c, r16
            ldi r16, 0xA5
            out 0x2e, r16
            """ + Sled(1200));
        sim.RunCycles(1400);
        Assert.That(sim.Memory[0x4d] & 0x80, Is.EqualTo(0x80), "SPIF");
        Assert.That(sck, Has.Count.EqualTo(16));
        var half = (ulong)divider / 2;
        Assert.Multiple(() =>
        {
            Assert.That(mosi[0].Item2, Is.True, "the MSB of 0xA5 on MOSI");
            Assert.That(sck[0].Item1 - mosi[0].Item1, Is.EqualTo(half), "row 6: Out to SCK, 0.5 tsck");
            for (var i = 1; i < sck.Count; i++)
                Assert.That(sck[i].Item1 - sck[i - 1].Item1, Is.EqualTo(half), $"rows 1 and 2: SCK edge {i}");
        });
    }

    [TestCase(0)]
    [TestCase(3)]
    [Description("Rows 10, 11, 13 and 14 (Slave): SCK period min 4 * tck, SCK high/low min 2 * tck, MOSI setup min 10 ns, hold min tck. An " +
                 "external master at exactly those limits, MOSI moved one CPU cycle after each sampling edge: the slave shifts in every bit " +
                 "and drives MISO with the byte its firmware wrote to SPDR")]
    public void SlaveAtTheMinimumPeriodAndHold(int mode)
    {
        var (sim, portB, _) = Board();
        var cpol = (mode & 2) != 0;
        var cpha = (mode & 1) != 0;
        portB.SetPinValue((byte)Ss, true);
        portB.SetPinValue((byte)Sck, cpol);
        portB.SetPinValue((byte)Mosi, false);
        sim.WithAsm($"""
            ldi r16, {1 << Miso}
            out 0x04, r16
            ldi r16, {0x40 | (mode << 2)}
            out 0x2c, r16
            ldi r16, 0xC3
            out 0x2e, r16
            """ + Sled(600));
        sim.RunCycles(20);
        portB.SetPinValue((byte)Ss, false);
        sim.RunCycles(4);
        const int sent = 0x5A;
        var received = 0;
        // Bit b: leading SCK edge at 4b + 4, trailing at 4b + 6 (2 tck each, a period of 4 tck). Modes 0 and 2 sample on the
        // leading edge, 1 and 3 on the trailing one; MOSI takes bit b one cycle after the sampling edge of bit b - 1
        var actions = new Dictionary<int, Action>();
        void At(int c, Action a) => actions[c] = actions.TryGetValue(c, out var before) ? before + a : a;
        for (var bit = 0; bit < 8; bit++)
        {
            var b = bit;
            var level = (sent & (0x80 >> b)) != 0;
            var leading = 4 * b + 4;
            var sample = cpha ? leading + 2 : leading;
            At(b == 0 ? 0 : sample - 3, () => portB.SetPinValue((byte)Mosi, level));
            At(leading, () => portB.SetPinValue((byte)Sck, !cpol));
            At(leading + 2, () => portB.SetPinValue((byte)Sck, cpol));
            // The master samples MISO at its sampling edge, before the edge itself
            At(sample, () => { });
            actions[sample] = (() => { if (portB.GetPinState((byte)Miso) == PinState.High) received |= 0x80 >> b; }) + actions[sample];
        }
        for (var c = 0; c <= 40; c++)
        {
            if (actions.TryGetValue(c, out var a)) a();
            sim.RunCycles(1);
        }
        sim.RunCycles(4);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Memory[0x4d] & 0x80, Is.EqualTo(0x80), "SPIF");
            Assert.That(sim.Memory[0x4e], Is.EqualTo(sent), "MOSI shifted in at 4 tck per bit, held one tck");
            Assert.That(received, Is.EqualTo(0xC3), "MISO carried SPDR");
        });
    }
}
