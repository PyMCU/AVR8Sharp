using System.Text;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) chapter 36, the addresses the register summary marks Reserved (pp. 621 to 624), 0x51 (I/O
/// 0x31) among them, where other AVRs have DWDR; 25.6.1 gives DWDR no address and says it "is only accessible by the
/// debugWIRE". The summary gives a reserved address no value ("Reserved I/O memory addresses should never be written",
/// note 1 and 8.5), so what one reads is the emulator's choice: plain memory, zero at power-on and after every reset
/// (docs/compat/index.md, "The addresses the summaries mark as reserved are left as plain memory"). What the datasheet
/// does decide is that no register lives there: a write to one changes no register the summary names.
/// Firmware reads by IN (data addresses 0x20 to 0x5F), LDS, and LD through X for a few; writes by OUT, STS and ST.
/// </summary>
[TestFixture]
public class Mega328Audit5RegisterSummaryReservedAddressTests
{
    private const ushort Mode = 0x0300;    // 0: dump and stop; 1: write, run the watchdog out; 2: write and stop
    private const ushort PtrRead = 0x0310; // LD X of Pointers[i] after the reset
    private const ushort PtrBack = 0x0320; // LD X of Pointers[i] after ST X of 0x3C
    private const ushort Dump = 0x0400;    // reserved address a, read after the reset, at Dump + a
    private const ushort Snap = 0x0500;    // named register a before the writes
    private const ushort Back = 0x0600;    // reserved address a read by LDS after OUT/STS of 0xFF
    private const ushort Snap2 = 0x0700;   // named register a after the writes
    private const ushort Back2 = 0x0800;   // reserved address a < 0x60 read by IN after STS of 0x5A

    private static IEnumerable<ushort> Range(int hi, int lo) => Enumerable.Range(lo, hi - lo + 1).Select(i => (ushort)i).Reverse();

    // Every address pp. 621 to 624 mark Reserved, from (0xFF) down to 0x0 (0x20)
    private static readonly ushort[] Reserved =
    [
        .. Range(0xFF, 0xC7), 0xC3, 0xBF, 0xBE, 0xB7, 0xB5, .. Range(0xAF, 0x8C), 0x83, 0x7D, .. Range(0x77, 0x71),
        0x6A, 0x67, 0x65, 0x63, 0x62, .. Range(0x5C, 0x58), 0x56, 0x52, 0x51, 0x4F, 0x49, .. Range(0x3A, 0x38),
        .. Range(0x34, 0x2C), .. Range(0x22, 0x20),
    ];

    // Every address the summary names a register at
    private static readonly ushort[] Registers =
    [
        0xC6, 0xC5, 0xC4, 0xC2, 0xC1, 0xC0, 0xBD, 0xBC, 0xBB, 0xBA, 0xB9, 0xB8, 0xB6, 0xB4, 0xB3, 0xB2, 0xB1, 0xB0,
        0x8B, 0x8A, 0x89, 0x88, 0x87, 0x86, 0x85, 0x84, 0x82, 0x81, 0x80, 0x7F, 0x7E, 0x7C, 0x7B, 0x7A, 0x79, 0x78,
        0x70, 0x6F, 0x6E, 0x6D, 0x6C, 0x6B, 0x69, 0x68, 0x66, 0x64, 0x61, 0x60, 0x5F, 0x5E, 0x5D, 0x57, 0x55, 0x54,
        0x53, 0x50, 0x4E, 0x4D, 0x4C, 0x4B, 0x4A, 0x48, 0x47, 0x46, 0x45, 0x44, 0x43, 0x42, 0x41, 0x40, 0x3F, 0x3E,
        0x3D, 0x3C, 0x3B, 0x37, 0x36, 0x35, 0x2B, 0x2A, 0x29, 0x28, 0x27, 0x26, 0x25, 0x24, 0x23,
    ];

    private static readonly ushort[] Pointers = [0x20, 0x51, 0x7D, 0xC3, 0xFF];

    private static string Read(ushort a) => a < 0x60 ? $"in r16, 0x{a - 0x20:X2}" : $"lds r16, 0x{a:X4}";
    private static string Write(ushort a) => a < 0x60 ? $"out 0x{a - 0x20:X2}, r16" : $"sts 0x{a:X4}, r16";
    private static string X(ushort a) => $"ldi r26, 0x{a & 0xFF:X2}\nldi r27, 0x{a >> 8:X2}";

    private static string Firmware()
    {
        var s = new StringBuilder();
        foreach (var a in Reserved) s.AppendLine(Read(a)).AppendLine($"sts 0x{Dump + a:X4}, r16");
        for (var i = 0; i < Pointers.Length; i++) s.AppendLine(X(Pointers[i])).AppendLine("ld r16, X").AppendLine($"sts 0x{PtrRead + i:X4}, r16");
        s.AppendLine($"lds r20, 0x{Mode:X4}").AppendLine("clr r16").AppendLine($"sts 0x{Mode:X4}, r16");
        s.AppendLine("tst r20").AppendLine("brne dirty").AppendLine("break").AppendLine("dirty:");
        foreach (var a in Registers) s.AppendLine(Read(a)).AppendLine($"sts 0x{Snap + a:X4}, r16");
        s.AppendLine("ldi r16, 0xFF");
        foreach (var a in Reserved) s.AppendLine(Write(a));
        foreach (var a in Reserved) s.AppendLine($"lds r16, 0x{a:X4}").AppendLine($"sts 0x{Back + a:X4}, r16");
        foreach (var a in Registers) s.AppendLine(Read(a)).AppendLine($"sts 0x{Snap2 + a:X4}, r16");
        foreach (var a in Reserved.Where(a => a < 0x60))
            s.AppendLine("ldi r16, 0x5A").AppendLine($"sts 0x{a:X4}, r16").AppendLine(Read(a)).AppendLine($"sts 0x{Back2 + a:X4}, r16");
        for (var i = 0; i < Pointers.Length; i++)
            s.AppendLine(X(Pointers[i])).AppendLine("ldi r16, 0x3C").AppendLine("st X, r16").AppendLine("ld r17, X").AppendLine($"sts 0x{PtrBack + i:X4}, r17");
        s.AppendLine(@"
            ldi r16, 0x18       ; WDTCSR: WDCE | WDE opens the change
            ldi r17, 0x08       ; system reset mode, 16 ms
            cpi r20, 1
            brne stop
            sts 0x60, r16
            sts 0x60, r17
        wait:
            rjmp wait
        stop:
            break");
        return s.ToString();
    }

    private static ArduinoUnoSimulation Uno(byte mode)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(Firmware());
        uno.Data[Mode] = mode;
        return uno;
    }

    private static List<string> NonZeroAfterReset(ArduinoUnoSimulation uno)
    {
        var failures = Reserved.Where(a => uno.Data[Dump + a] != 0).Select(a => $"0x{a:X2}: read 0x{uno.Data[Dump + a]:X2}").ToList();
        failures.AddRange(Pointers.Select((a, i) => (a, v: uno.Data[PtrRead + i])).Where(p => p.v != 0).Select(p => $"LD X 0x{p.a:X2}: read 0x{p.v:X2}"));
        return failures;
    }

    [Test(Description = "36, pp. 621 to 624: the addresses marked Reserved, 0x31 (0x51) among them (25.6.1 gives DWDR no address), carry " +
                        "no value in the summary; by the emulator's choice (docs/compat/index.md, reserved addresses are plain memory) " +
                        "firmware reads each as zero at power-on by IN, LDS and LD")]
    public void At_Power_On_Every_Reserved_Address_Reads_Zero()
    {
        var uno = Uno(0);
        uno.RunToBreak();
        Assert.That(Reserved, Has.Length.EqualTo(137),
            "precondition: every Reserved row of pp. 621 to 624");
        var failures = NonZeroAfterReset(uno);
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }

    [Test(Description = "36 note 1 and 8.5: \"Reserved I/O memory addresses should never be written\"; no register description names " +
                        "a reserved address, so firmware's write of 0xFF to every one (OUT for 0x20 to 0x5F, STS above) leaves every " +
                        "register the summary names as it was; the value read back is the emulator's choice (plain memory: 0xFF by " +
                        "LDS, 0x5A by IN after STS of 0x5A, 0x3C by LD X after ST X)")]
    public void A_Write_To_A_Reserved_Address_Changes_No_Register_And_Reads_Back()
    {
        var uno = Uno(2);
        uno.RunToBreak();
        Assert.That(uno.Data[Mode], Is.Zero, "precondition: the writes ran");
        var disturbed = Registers.Where(a => uno.Data[Snap + a] != uno.Data[Snap2 + a])
            .Select(a => $"register 0x{a:X2}: 0x{uno.Data[Snap + a]:X2} became 0x{uno.Data[Snap2 + a]:X2}").ToList();
        Assert.That(disturbed, Is.Empty, string.Join("\n", disturbed));
        var notStored = Reserved.Where(a => uno.Data[Back + a] != 0xFF).Select(a => $"0x{a:X2}: LDS after 0xFF read 0x{uno.Data[Back + a]:X2}").ToList();
        notStored.AddRange(Reserved.Where(a => a < 0x60 && uno.Data[Back2 + a] != 0x5A).Select(a => $"0x{a:X2}: IN after STS 0x5A read 0x{uno.Data[Back2 + a]:X2}"));
        notStored.AddRange(Pointers.Select((a, i) => (a, v: uno.Data[PtrBack + i])).Where(p => p.v != 0x3C).Select(p => $"LD X 0x{p.a:X2}: read 0x{p.v:X2}"));
        Assert.That(notStored, Is.Empty, string.Join("\n", notStored));
    }

    public enum ResetKind { External, Watchdog, BrownOut }

    [TestCase(ResetKind.External)]
    [TestCase(ResetKind.Watchdog)]
    [TestCase(ResetKind.BrownOut)]
    [Description("36, pp. 621 to 624: a reserved address carries no value in the summary; by the emulator's choice (the I/O space " +
                 "returns to zero at a reset, Cpu.Reset) firmware reads each one as zero by IN, LDS and LD after an external reset, a " +
                 "watchdog system reset (firmware lets the watchdog run out) and a brown-out reset, having written every one first")]
    public void After_Each_Reset_Every_Reserved_Address_Reads_Zero(ResetKind kind)
    {
        var uno = Uno(kind == ResetKind.Watchdog ? (byte)1 : (byte)2);
        if (kind == ResetKind.Watchdog)
        {
            uno.RunToBreak(2_000_000);
            Assert.That(uno.Data[0x54] & 0x08, Is.Not.Zero, "precondition: WDRF, the watchdog reset ran");
        }
        else
        {
            uno.RunToBreak();
            Assert.That(Reserved.Where(a => uno.Data[a] == 0), Is.Empty, "precondition: firmware left every reserved address non-zero");
            if (kind == ResetKind.External) uno.Reset();
            else uno.Watchdog.BrownOutReset();
            uno.RunToBreak();
        }
        Assert.That(uno.Data[Mode], Is.Zero, "precondition: the dump ran after the reset");
        Assert.That(uno.Data[Back + 0xFF], Is.EqualTo(0xFF), "precondition: the writes ran before the reset");
        var failures = NonZeroAfterReset(uno);
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }
}
