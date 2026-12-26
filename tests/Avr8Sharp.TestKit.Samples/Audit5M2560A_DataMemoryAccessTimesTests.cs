using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 datasheet (2549Q), 8.2.1 Data Memory Access Times: "The internal data SRAM access is performed in two
/// clkCPU cycles as described in Figure 8-3." The figure computes the address in T1 and has the address valid, the
/// write strobe and the read data in T2: a store writes and a load reads in its second cycle, the cycle an OUT or
/// an IN would make its access in. On the Mega preset, through registers whose effect the firmware or the pins can
/// see: a port bit written (the pin edge is dated) and a pin level read back (by IN and by a load in the same cycle).
/// </summary>
[TestFixture]
public class Audit5M2560A_DataMemoryAccessTimesTests
{
    // The writers of PORTB (I/O 0x05, data 0x25) bit 7, and the cycle of the instruction their access is made in
    private static readonly (string Asm, int AccessOffset)[] PortBWriters =
    [
        ("out 0x05, r16", 0),
        ("sts 0x25, r16", 1),
        ("st X, r16", 1),
        ("std Y+5, r16", 1),
        ("sbi 0x05, 7", 1),
    ];

    private static ArduinoMegaSimulation Mega(string writer, int accessCycle, int offset)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(string.Concat(Enumerable.Repeat("nop\n", accessCycle - offset)) + writer + "\nbreak");
        mega.Cpu.WriteData(0x24, 0x80); // DDRB7 output
        mega.Cpu.WriteData(0x107, 0x01); // DDRK0 output
        mega.Data[16] = 0x80;
        mega.Data[17] = 0x01;
        mega.Data[26] = 0x25; mega.Data[27] = 0; // X on PORTB
        mega.Data[28] = 0x20; mega.Data[29] = 0; // Y + 5 on PORTB
        Assert.That(mega.Cpu.Cycles, Is.Zero);
        return mega;
    }

    [Test]
    [Description("8.2.1 / Figure 8-3: \"The internal data SRAM access is performed in two clkCPU cycles\", WR active in T2: a store, " +
                 "STD and SBI write PORTB in their second cycle, so the pin edge has the date an OUT in that cycle gives it")]
    public void AStoreWritesInItsSecondCycle([Values(4, 5, 6)] int accessCycle)
    {
        var dates = new List<ulong>();
        foreach (var (asm, offset) in PortBWriters)
        {
            var mega = Mega(asm, accessCycle, offset);
            ulong? edge = null;
            mega.PortB.AddListener((value, old) => { if (((value ^ old) & 0x80) != 0) edge ??= mega.Cpu.EventCycle; });
            mega.RunToBreak();
            Assert.That(edge, Is.Not.Null, asm);
            dates.Add(edge!.Value);
        }
        Assert.That(dates, Is.All.EqualTo((ulong)accessCycle + 1), "a write in cycle C lands at the end of C");
    }

    [Test]
    [Description("8.2.1 / Figure 8-3 on the extended I/O, which only the loads and stores reach (8.2): STS PORTK (0x108) in its " +
                 "second cycle dates the PK0 edge as OUT PORTB in that cycle dates the PB7 edge")]
    public void AStoreToTheExtendedIoWritesInItsSecondCycle([Values(4, 5, 6)] int accessCycle)
    {
        var mega = Mega("sts 0x108, r17", accessCycle, 1);
        ulong? edge = null;
        mega.PortK.AddListener((value, old) => { if (((value ^ old) & 0x01) != 0) edge ??= mega.Cpu.EventCycle; });
        mega.RunToBreak();
        Assert.That(edge, Is.EqualTo((ulong)accessCycle + 1));
    }

    // The readers of PINB (I/O 0x03, data 0x23) and PINK (data 0x106), with the cycle of their access
    private static readonly (string Asm, int AccessOffset)[] Readers =
    [
        ("in r20, 0x03", 0),
        ("lds r20, 0x23", 1),
        ("ld r20, X", 1),
        ("ldd r20, Y+3", 1),
        ("lds r20, 0x106", 1),
    ];

    [Test]
    [Description("8.2.1 / Figure 8-3: the read data is taken in T2: a load sees a pin level the host dates on cycle T exactly as an IN " +
                 "in the load's second cycle does, before, on and after T, also for PINK in the extended I/O")]
    public void ALoadReadsInItsSecondCycle()
    {
        const ulong T = 10;
        var seen = new Dictionary<string, List<int>>();
        foreach (var (asm, offset) in Readers)
        {
            var values = new List<int>();
            for (var access = 7; access <= 13; access++)
            {
                var mega = new ArduinoMegaSimulation();
                mega.WithAsm(string.Concat(Enumerable.Repeat("nop\n", access - offset)) + asm + "\nbreak");
                mega.Data[26] = 0x23; mega.Data[27] = 0;
                mega.Data[28] = 0x20; mega.Data[29] = 0;
                mega.PortB.SetPinValue(0, false);
                mega.PortK.SetPinValue(0, false);
                mega.PortB.SetPinValue(0, true, T);
                mega.PortK.SetPinValue(0, true, T);
                mega.RunToBreak();
                values.Add(mega.Data[20] & 1);
            }
            seen[asm] = values;
        }
        var reference = seen["in r20, 0x03"];
        Assert.Multiple(() =>
        {
            Assert.That(reference.First(), Is.Zero);
            Assert.That(reference.Last(), Is.EqualTo(1));
            foreach (var (asm, values) in seen) Assert.That(values, Is.EqualTo(reference), asm);
        });
    }
}
