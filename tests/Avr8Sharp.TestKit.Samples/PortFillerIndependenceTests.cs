using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// What the port does is a function of the cycles its pins and registers change in, not of the instructions that run
/// meanwhile: the same pin levels dated on the same cycles, under different filler of the same length (NOPs, RJMP .+0,
/// LPM, LDS and STS that reach a register in their second cycle, RCALL and RET), give the same flags and the same PINx
/// at every cycle they are read, by IN and by LDS, and the same listener dates.
/// </summary>
[TestFixture]
public class PortFillerIndependenceTests
{
    // Twelve cycles each
    private static readonly string[] Fillers =
    [
        string.Concat(Enumerable.Repeat("nop\n", 12)),
        string.Concat(Enumerable.Repeat("rjmp .+0\n", 6)),
        string.Concat(Enumerable.Repeat("lpm\n", 4)),
        string.Concat(Enumerable.Repeat("lds r16, 0x005A\n", 6)),
        string.Concat(Enumerable.Repeat("sts 0x0033, r16\n", 6)),
        "rcall sub\nlpm\nrjmp .+0\n",
    ];

    // Reads at fixed cycles after each block: GIFR and PINB by IN, GIFR and PINB by LDS, PINA by IN
    private static string Program(string a, string b) => $@"
            {a}
            in r17, 0x3A
            in r18, 0x16
            lds r19, 0x005A
            {b}
            in r20, 0x3A
            lds r21, 0x0036
            in r22, 0x19
            lds r23, 0x005A
            break
        sub:
            ret
        ";

    private static (byte[] Regs, List<(int Pin, ulong Date)> Dates) Run(string a, string b)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.Cpu.WriteData(0x55, 0x03);    // INT0 on the rising edge
        tiny.Cpu.WriteData(0x32, 0x01);    // PCMSK0: PCINT0 (PA0), PCIE0 clear: the flag alone
        tiny.WithAsm(Program(a, b));
        tiny.Cpu.Pc = 0;
        var s = tiny.Cpu.Cycles;
        var dates = new List<(int, ulong)>();
        tiny.PortB.AddPinInputListener(2, _ => dates.Add((2, tiny.Cpu.EventCycle)));
        tiny.PortA.AddPinInputListener(0, _ => dates.Add((0, tiny.Cpu.EventCycle)));
        // INTF0 due on the cycle of the first read (s + 12), PCIF0 on cycles inside the blocks, a pulse of one cycle
        tiny.PortB.SetPinValue(2, true, s + 10);
        tiny.PortA.SetPinValue(0, true, s + 8);
        tiny.PortA.SetPinValue(0, false, s + 9);
        tiny.PortB.SetPinValue(2, false, s + 17);
        tiny.PortB.SetPinValue(2, true, s + 18);
        tiny.PortA.SetPinValue(0, true, s + 23);
        tiny.RunToBreak();
        return ([tiny.Data[17], tiny.Data[18], tiny.Data[19], tiny.Data[20], tiny.Data[21], tiny.Data[22], tiny.Data[23]], dates);
    }

    [Test]
    public void FlagsPinsAndDatesDoNotDependOnTheFiller()
    {
        var reference = Run(Fillers[0], Fillers[0]);
        Assert.That(reference.Regs[0] & 0x40, Is.EqualTo(0x40), "precondition: INTF0 at the first read");
        foreach (var a in Fillers)
        foreach (var b in Fillers)
        {
            var run = Run(a, b);
            Assert.That(run.Regs, Is.EqualTo(reference.Regs), $"filler {Array.IndexOf(Fillers, a)}, {Array.IndexOf(Fillers, b)}");
            Assert.That(run.Dates, Is.EqualTo(reference.Dates), $"listener dates, filler {Array.IndexOf(Fillers, a)}, {Array.IndexOf(Fillers, b)}");
        }
    }
}
