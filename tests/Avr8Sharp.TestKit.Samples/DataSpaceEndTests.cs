using AVR8Sharp.Core;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The data space ends at RAMEND: "a data address beyond the internal RAM, without external memory, stops the run with
/// an exception, as a stack that leaves the RAM does" (docs/compat/index.md). The ATtinies' SRAM starts at 0x60
/// (ATtiny13A Figure 5-2: 0x0060 - 0x009F; ATtiny25/45/85 and ATtiny24/44/84: 0x0060 - 0x025F on the 8K parts), so
/// the data space ends there, below the 0x100 the megas' SRAM starts at.
/// </summary>
[TestFixture]
public class DataSpaceEndTests
{
    // Each mode stores r16 at A and loads it back into r17; {0} is A, {1} and {2} its low and high bytes, {3} and {4}
    // those of A + 1, {5} and {6} those of A - 10
    private static readonly (string Mode, string Asm)[] Modes =
    [
        ("LDS/STS", "sts {0}, r16\n lds r17, {0}"),
        ("X", "ldi r26, {1}\n ldi r27, {2}\n st X, r16\n ld r17, X"),
        ("Y", "ldi r28, {1}\n ldi r29, {2}\n st Y, r16\n ld r17, Y"),
        ("Z", "ldi r30, {1}\n ldi r31, {2}\n st Z, r16\n ld r17, Z"),
        ("X+ and -X", "ldi r26, {1}\n ldi r27, {2}\n st X+, r16\n ld r17, -X"),
        ("-Y and Y+", "ldi r28, {3}\n ldi r29, {4}\n st -Y, r16\n ld r17, Y+"),
        ("Z+ and -Z", "ldi r30, {1}\n ldi r31, {2}\n st Z+, r16\n ld r17, -Z"),
        ("Y+q", "ldi r28, {5}\n ldi r29, {6}\n std Y+10, r16\n ldd r17, Y+10"),
        ("Z+q", "ldi r30, {5}\n ldi r31, {6}\n std Z+10, r16\n ldd r17, Z+10"),
        // The stack: SP at A, PUSH stores there; SP at A - 1, POP loads from A
        ("PUSH/POP", "ldi r18, {1}\n out 0x3d, r18\n ldi r18, {2}\n out 0x3e, r18\n push r16\n pop r17"),
        // RCALL pushes its return address at A and A - 1; RET takes it back
        ("RCALL/RET", "ldi r18, {1}\n out 0x3d, r18\n ldi r18, {2}\n out 0x3e, r18\n rcall sub\n mov r17, r16\n rjmp done\n sub:\n ret\n done:"),
    ];

    public static IEnumerable<TestCaseData> Cases()
    {
        var chips = new (string Name, Func<AvrTestSimulation> Create, int RamEnd)[]
        {
            ("ATtiny13A", () => new ATtiny13Simulation(), 0x9F),
            ("ATtiny85", () => new ATtiny85Simulation(), 0x25F),
            ("ATtiny84", ATtinyX4Simulation.ATtiny84, 0x25F),
            ("ATtiny24", ATtinyX4Simulation.ATtiny24, 0xDF),
        };
        foreach (var (name, create, ramEnd) in chips)
            foreach (var (mode, asm) in Modes)
                yield return new TestCaseData(create, ramEnd, asm).SetName($"{name} {mode}");
    }

    private static string Program(string asm, int a) => "ldi r16, 0x77\n" + string.Format(asm,
        $"0x{a:X}", $"0x{a & 0xff:X}", $"0x{a >> 8:X}", $"0x{(a + 1) & 0xff:X}", $"0x{(a + 1) >> 8:X}",
        $"0x{(a - 10) & 0xff:X}", $"0x{(a - 10) >> 8:X}") + "\nbreak";

    [TestCaseSource(nameof(Cases))]
    [Description("The last SRAM byte takes a store and a load; the byte after it stops the run")]
    public void LastByteWorksAndTheNextStopsTheRun(Func<AvrTestSimulation> create, int ramEnd, string asm)
    {
        var sim = create();
        sim.WithAsm(Program(asm, ramEnd));
        sim.RunToBreak();
        Assert.That(sim.Data[17], Is.EqualTo(0x77), "at RAMEND");

        var beyond = create();
        beyond.WithAsm(Program(asm, ramEnd + 1));
        Assert.That(() => beyond.RunToBreak(), Throws.Exception, "at RAMEND + 1");
    }

    private static void SetSp(Cpu cpu, int sp)
    {
        cpu.WriteData(0x5d, (byte)sp);
        cpu.WriteData(0x5e, (byte)(sp >> 8));
    }

    [TestCase("ATtiny13A", 0x9F)]
    [TestCase("ATtiny85", 0x25F)]
    [TestCase("ATtiny84", 0x25F)]
    [TestCase("ATmega328P", 0x8FF)]
    [TestCase("ATmega2560", 0x21FF)]
    [Description("A host's ReadData and WriteData and the interrupt entry follow the same end; the megas' edge is where it was")]
    public void HostAccessAndInterruptEntryStopAtRamEnd(string chip, int ramEnd)
    {
        Func<AvrTestSimulation> create = chip switch
        {
            "ATtiny13A" => () => new ATtiny13Simulation(),
            "ATtiny85" => () => new ATtiny85Simulation(),
            "ATtiny84" => ATtinyX4Simulation.ATtiny84,
            "ATmega328P" => () => new ArduinoUnoSimulation(),
            _ => () => new ArduinoMegaSimulation(),
        };
        var cpu = create().Cpu;
        cpu.WriteData((ushort)ramEnd, 0x5a);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.RamEnd, Is.EqualTo(ramEnd));
            Assert.That(cpu.ReadData((ushort)ramEnd), Is.EqualTo(0x5a));
            Assert.That(() => cpu.ReadData((ushort)(ramEnd + 1)), Throws.InstanceOf<IndexOutOfRangeException>());
            Assert.That(() => cpu.WriteData((ushort)(ramEnd + 1), 1), Throws.InstanceOf<IndexOutOfRangeException>());
        });

        var vectors = create().Cpu;
        SetSp(vectors, ramEnd);
        Interrupt.DoInterrupt(vectors, 2);
        var beyond = create().Cpu;
        SetSp(beyond, ramEnd + 1);
        Assert.That(() => Interrupt.DoInterrupt(beyond, 2), Throws.InstanceOf<IndexOutOfRangeException>(), "the interrupt entry past RAMEND");
    }
}
