using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 31.9 "External Data Memory Timing", Tables 31-11 to 31-18, row by row against the edges the Mega preset
/// puts on ALE, RD, WR, A15:8 and AD7:0 for an STS and an LDS of the firmware at 0x8155, with SRW11:10 = 00, 01, 10
/// and 11 (SRL2:0 = 000 makes the whole external space the upper sector). Each row is a formula in tCLCL; the emulator
/// puts every edge on a cycle boundary (Figures 9-3 to 9-6, an edge in the middle of a cycle at the later boundary,
/// docs/compat/index.md "Half clock cycles"), so a row is checked as the distance in cycles times tCLCL against the
/// formula, at 16 MHz for the 4.5 to 5.5 V tables (31-11 to 31-14) and at 8 MHz for the 2.7 to 5.5 V tables
/// (31-15 to 31-18). Characteristics audit of the fifth pass.
/// </summary>
[TestFixture]
public class ExternalMemoryTimingTablesTests
{
    private sealed class Edges
    {
        public ulong AleRise, AleFall, AddressLow, AddressHigh, StrobeFall, StrobeRise, Data, Release;
        public readonly List<string> Order = new();
    }

    private static (Edges Edges, byte Read, byte Stored) Access(int wait, bool write)
    {
        var m = new ArduinoMegaSimulation();
        var e = new Edges();
        var cpu = m.Cpu;
        var lastG = (byte)0x03;
        var adDriven = false;
        var armed = false;
        m.PortA.AddListener((value, _) =>
        {
            if (!armed) return;
            var driven = m.PortA.GetPinState(0) is PinState.High or PinState.Low;
            if (driven && value == 0x55 && e.AddressLow == 0) { e.AddressLow = cpu.EventCycle; e.Order.Add("AD=address"); }
            else if (driven && value == 0x3C && e.Data == 0) { e.Data = cpu.EventCycle; e.Order.Add("AD=data"); }
            else if (!driven && adDriven && write && e.Data != 0) { e.Release = cpu.EventCycle; e.Order.Add("AD=Z"); }
            adDriven = driven;
        });
        m.PortC.AddListener((value, _) =>
        {
            if (armed && value == 0x81 && e.AddressHigh == 0) e.AddressHigh = cpu.EventCycle;
        });
        m.PortG.AddListener((value, _) =>
        {
            if (!armed) { lastG = value; return; }
            var changed = value ^ lastG;
            lastG = value;
            if ((changed & 4) != 0)
            {
                if ((value & 4) != 0) e.AleRise = cpu.EventCycle;
                else { e.AleFall = cpu.EventCycle; e.Order.Add("ALE=0"); }
            }
            if ((changed & 3) != 0)
            {
                if ((value & 3) != 3)
                {
                    e.StrobeFall = cpu.EventCycle;
                    e.Order.Add("strobe=0");
                    // The device answers a read during the strobe (ExternalMemoryFirmwareTests.SramModelledFromThePins)
                    if (!write) m.PortA.SetPinValue(0, false);
                }
                else e.StrobeRise = cpu.EventCycle;
            }
        });
        m.ExternalMemory.ReadExternal = _ => 0xE7;
        m.WithAsm($"""
            ldi r16, {0x80 | (wait << 2)}
            sts 0x74, r16
            ldi r16, 0x3C
            nop
            {(write ? "sts 0x8155, r16" : "lds r17, 0x8155")}
            nop
            nop
            nop
            nop
            nop
            nop
            end: rjmp end
            """);
        m.RunInstructions(4);
        armed = true;
        m.RunInstructions(8);
        return (e, m.Memory[17], m.ExternalMemory.Memory[0x8155]);
    }

    // The strobe of SRWn1:0 = wait lasts k cycles: 1, 2, 3 and 3 (Table 9-3; the fourth cycle of 11 holds the address)
    private static int K(int wait) => wait == 3 ? 3 : wait + 1;

    private static void AtLeast(ulong cycles, double tclcl, double factor, double offsetNs, string row) =>
        Assert.That(cycles * tclcl, Is.GreaterThanOrEqualTo(factor * tclcl + offsetNs), row);

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [Description("Tables 31-11 to 31-14 (4.5 to 5.5 V, tCLCL = 62.5 ns at 16 MHz) and 31-15 to 31-18 (2.7 to 5.5 V, 125 ns at 8 MHz), write " +
                 "rows: 1 tLHLL, 2 tAVLL, 4 tAVLLC, 6 tAVWL, 3a tLLAX_ST, 13 tDVWL, 14 tWHDX (1.0 tCLCL - 10 or - 15; 2.0 tCLCL with SRWn1:0 = 11), " +
                 "15 tDVWH (k tCLCL), 16 tWLWH (k tCLCL - 10 or - 15), k = 1, 2, 3, 3; rows 7 tLLWL and 13 tDVWL, half a cycle on the chip, fall on " +
                 "one boundary, in the figure's order (ALE low, then the data, then WR low)")]
    public void WriteRows(int wait)
    {
        var (e, _, stored) = Access(wait, true);
        var k = K(wait);
        Assert.That(stored, Is.EqualTo(0x3C), "the byte stored");
        Assert.Multiple(() =>
        {
            foreach (var (tclcl, off) in new[] { (62.5, -10.0), (125.0, -15.0) })
            {
                AtLeast(e.AleFall - e.AleRise, tclcl, 1.0, off, "1 tLHLL");
                AtLeast(e.AleFall - e.AddressLow, tclcl, 0.5, off == -10 ? -5 : -10, "2 tAVLL");
                AtLeast(e.AleFall - e.AddressHigh, tclcl, 0.5, off == -10 ? -5 : -10, "4 tAVLLC");
                AtLeast(e.StrobeFall - e.AddressLow, tclcl, 1.0, off, "6 tAVWL");
                AtLeast(e.Release - e.StrobeRise, tclcl, wait == 3 ? 2.0 : 1.0, off, "14 tWHDX");
                AtLeast(e.StrobeRise - e.Data, tclcl, k, 0, "15 tDVWH");
                AtLeast(e.StrobeRise - e.StrobeFall, tclcl, k, off, "16 tWLWH");
            }
            Assert.That(e.StrobeFall - e.AleFall, Is.Zero, "7 tLLWL: ALE's fall in the middle of T2 placed at the start of T3, with WR's");
            Assert.That(e.StrobeFall - e.Data, Is.Zero, "13 tDVWL: the data from the middle of T2 placed at the start of T3");
            Assert.That(e.Order, Is.EqualTo(new[] { "AD=address", "ALE=0", "AD=data", "strobe=0", "AD=Z" }),
                "3a tLLAX_ST: the address outlasts ALE's fall; 13: the data comes before WR falls");
        });
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [Description("Tables 31-11 to 31-18, read rows: 1 tLHLL, 2 tAVLL, 4 tAVLLC, 5 tAVRL, 3b tLLAX_LD, 12 tRLRH (k tCLCL - 10 or - 15, k = 1, 2, 3, 3), " +
                 "10 tRLDV (a device that drives AD7:0 from RD's fall, within k tCLCL - 50 or - 60, is read: the byte is taken at RD's rise); " +
                 "row 8 tLLRL, half a cycle on the chip, falls on one boundary, ALE low before RD low")]
    public void ReadRows(int wait)
    {
        var (e, read, _) = Access(wait, false);
        var k = K(wait);
        Assert.Multiple(() =>
        {
            foreach (var (tclcl, off) in new[] { (62.5, -10.0), (125.0, -15.0) })
            {
                AtLeast(e.AleFall - e.AleRise, tclcl, 1.0, off, "1 tLHLL");
                AtLeast(e.AleFall - e.AddressLow, tclcl, 0.5, off == -10 ? -5 : -10, "2 tAVLL");
                AtLeast(e.AleFall - e.AddressHigh, tclcl, 0.5, off == -10 ? -5 : -10, "4 tAVLLC");
                AtLeast(e.StrobeFall - e.AddressLow, tclcl, 1.0, off, "5 tAVRL");
                AtLeast(e.StrobeRise - e.StrobeFall, tclcl, k, off, "12 tRLRH");
            }
            Assert.That(e.StrobeFall - e.AleFall, Is.Zero, "8 tLLRL: ALE's fall placed at the start of T3, with RD's");
            Assert.That(e.Order, Is.EqualTo(new[] { "AD=address", "ALE=0", "strobe=0" }), "3b tLLAX_LD: the address outlasts ALE's fall");
            Assert.That(read & 1, Is.Zero, "10 tRLDV: the level the device drove from RD's fall");
        });
    }
}
