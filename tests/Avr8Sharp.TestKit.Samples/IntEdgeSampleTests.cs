using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// When an INTn edge sets its flag, chip by chip. Sampled: "The value on the INT0 pin is sampled before detecting edges"
/// (ATtiny25/45/85, ATtiny24/44/84, ATtiny13A, MCUCR) and "The value on the INT7:4 pins are sampled before detecting
/// edges" (ATmega2560, EICRB), with "recognition of falling or rising edge interrupts ... requires the presence of an
/// I/O clock": the edge reaches the synchronised pin on the cycle PINx shows the level, C + 2 for a write in cycle C,
/// and the edge detector's register one clock later, as the Tn pins' "The synchronized (sampled) signal is then passed
/// through the edge detector" and the pin change logic's Figure 9-1 (ATtiny24/44/84) have it: the flag is set on C + 3.
/// Asynchronous: "Edges on
/// INT3:0 are registered asynchronously" (ATmega2560, EICRA), and the ATmega328P's INT1:0, whose edges are detected
/// without the I/O clock: the flag is there at the landing, C + 1.
/// </summary>
[TestFixture]
public class IntEdgeSampleTests
{
    public sealed record Pin(string Name, Func<AvrTestSimulation> Board, Action<AvrTestSimulation> Setup, ushort Port, byte Value,
        byte FlagIo, byte FlagBit, bool Sampled)
    {
        public override string ToString() => Name;
    }

    public static IEnumerable<Pin> Pins()
    {
        // ISC = 11 (rising) and the pin an output, low
        yield return new("ATtiny84 INT0 (PB2)", () => ATtinyX4Simulation.ATtiny84(),
            s => { s.Cpu.WriteData(0x55, 0x03); s.Cpu.WriteData(0x37, 0x04); }, 0x38, 0x04, 0x3A, 0x40, true);
        yield return new("ATtiny85 INT0 (PB2)", () => new ATtiny85Simulation(),
            s => { s.Cpu.WriteData(0x55, 0x03); s.Cpu.WriteData(0x37, 0x04); }, 0x38, 0x04, 0x3A, 0x40, true);
        yield return new("ATtiny13A INT0 (PB1)", () => new ATtiny13Simulation(),
            s => { s.Cpu.WriteData(0x55, 0x03); s.Cpu.WriteData(0x37, 0x02); }, 0x38, 0x02, 0x3A, 0x40, true);
        yield return new("ATmega2560 INT4 (PE4)", () => new ArduinoMegaSimulation(),
            s => { s.Cpu.WriteData(0x6A, 0x03); s.Cpu.WriteData(0x2D, 0x10); }, 0x2E, 0x10, 0x1C, 0x10, true);
        yield return new("ATmega2560 INT0 (PD0)", () => new ArduinoMegaSimulation(),
            s => { s.Cpu.WriteData(0x69, 0x03); s.Cpu.WriteData(0x2A, 0x01); }, 0x2B, 0x01, 0x1C, 0x01, false);
        yield return new("ATmega328P INT0 (PD2)", () => new ArduinoUnoSimulation(),
            s => { s.Cpu.WriteData(0x69, 0x03); s.Cpu.WriteData(0x2A, 0x04); }, 0x2B, 0x04, 0x1C, 0x01, false);
    }

    private static byte[] Run(Pin p, bool byOut, string after, string before = "")
    {
        var sim = p.Board();
        p.Setup(sim);
        sim.RunCycles(4);
        sim.Cpu.WriteData((ushort)(p.FlagIo + 0x20), p.FlagBit);
        var write = byOut ? $"out 0x{p.Port - 0x20:X2}, r16" : $"sts 0x{p.Port:X4}, r16";
        sim.WithAsm($"{before}\nldi r16, 0x{p.Value:X2}\n{write}\n{after}\nbreak");
        sim.Cpu.Pc = 0;
        sim.RunToBreak();
        return [sim.Data[17], sim.Data[18], sim.Data[19]];
    }

    [TestCaseSource(nameof(Pins))]
    public void FlagCycle(Pin p)
    {
        foreach (var byOut in new[] { true, false })
        {
            var how = byOut ? "OUT" : "STS";
            var flag = $"0x{p.FlagIo:X2}";
            // IN in C + 1, C + 2 and C + 3 after the write in cycle C
            var r = Run(p, byOut, $"in r17, {flag}\nin r18, {flag}\nin r19, {flag}");
            Assert.Multiple(() =>
            {
                Assert.That(r[0] & p.FlagBit, Is.EqualTo(p.Sampled ? 0 : p.FlagBit), $"{how}: the flag in C + 1");
                Assert.That(r[1] & p.FlagBit, Is.EqualTo(p.Sampled ? 0 : p.FlagBit), $"{how}: the flag in C + 2");
                Assert.That(r[2] & p.FlagBit, Is.EqualTo(p.FlagBit), $"{how}: the flag in C + 3");
            });
        }
    }

    [TestCaseSource(nameof(Pins))]
    public void FlagClearedByWritingOneAgainstAnEdgeOnItsWay(Pin p)
    {
        // The flag written one in C + 1: a sampled edge, due in C + 3, comes after the clear; an asynchronous one was
        // there before it and goes
        var flag = $"0x{p.FlagIo:X2}";
        var r = Run(p, true, $"out {flag}, r17\nnop\nin r18, {flag}", $"ldi r17, 0x{p.FlagBit:X2}");
        Assert.That(r[1] & p.FlagBit, Is.EqualTo(p.Sampled ? p.FlagBit : 0));
    }

    // "If edge or toggle interrupt is selected, pulses that last longer than one clock period will generate an
    // interrupt. Shorter pulses are not guaranteed to generate an interrupt": a sampled pin that is back before the
    // sample shows nothing; an asynchronous one registers it
    [TestCase(true, TestName = "ATtiny84 INT0: a pulse within one cycle is not sampled")]
    [TestCase(false, TestName = "ATtiny84 INT0: a pulse held over a cycle sets INTF0")]
    public void Attiny84ShortPulse(bool withinOneCycle)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.WithAsm("loop: rjmp loop");
        tiny.Cpu.WriteData(0x55, 0x03);
        tiny.RunCycles(4);
        tiny.Cpu.WriteData(0x5A, 0x40);
        tiny.PortB.SetPinValue(2, true);
        if (!withinOneCycle) tiny.RunCycles(2);
        tiny.PortB.SetPinValue(2, false);
        tiny.RunCycles(4);
        Assert.That(tiny.Data[0x5A] & 0x40, Is.EqualTo(withinOneCycle ? 0 : 0x40));
    }

    [Test(Description = "ATmega2560 INT0: \"Edges on INT3:0 are registered asynchronously\": a pulse within one cycle sets INTF0")]
    public void Mega2560Int0ShortPulse()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm("loop: rjmp loop");
        mega.Cpu.WriteData(0x69, 0x03);
        mega.RunCycles(4);
        mega.Cpu.WriteData(0x3C, 0x01);
        mega.PortD.SetPinValue(0, true);
        mega.PortD.SetPinValue(0, false);
        mega.RunCycles(4);
        Assert.That(mega.Data[0x3C] & 0x01, Is.EqualTo(0x01));
    }
}
