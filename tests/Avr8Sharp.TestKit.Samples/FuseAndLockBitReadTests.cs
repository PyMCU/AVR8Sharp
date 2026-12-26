using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The fuse and lock bits that do not exist read as one, whatever a host stores: each chip's fuse and lock bit tables
/// give them as "–" with the default value "1 (unprogrammed)". ATmega328P Tables 28-1 and 28-6, ATmega2560 Tables 30-1
/// and 30-3 (lock bits 7:6, extended fuse 7:3); ATtiny25/45/85 Tables 20-1 and 20-3, ATtiny24/44/84 Tables 19-1 and
/// 19-3 (lock bits 7:2, extended fuse 7:1); ATtiny13A Tables 17-1 and 17-3 (lock bits 7:2, high fuse 7:5). The other
/// bytes have all eight bits.
/// </summary>
[TestFixture]
public class FuseAndLockBitReadTests
{
    // Z for LPM after BLBSET (RFLB on the ATtinies): 0 low fuse, 1 lock bits, 2 extended fuse, 3 high fuse
    public static IEnumerable<TestCaseData> Cases()
    {
        var chips = new (string Name, Func<AvrTestSimulation> Create, byte Low, byte Lock, byte Ext, byte High)[]
        {
            ("ATmega328P", () => new ArduinoUnoSimulation(), 0x00, 0xC0, 0xF8, 0x00),
            ("ATmega2560", () => new ArduinoMegaSimulation(), 0x00, 0xC0, 0xF8, 0x00),
            ("ATtiny85", () => new ATtiny85Simulation(), 0x00, 0xFC, 0xFE, 0x00),
            ("ATtiny84", ATtinyX4Simulation.ATtiny84, 0x00, 0xFC, 0xFE, 0x00),
            ("ATtiny13A", () => new ATtiny13Simulation(), 0x00, 0xFC, 0xFF, 0xE0),
        };
        foreach (var (name, create, low, @lock, ext, high) in chips)
        {
            yield return new TestCaseData(create, 0, low).SetName($"{name} low fuse");
            yield return new TestCaseData(create, 1, @lock).SetName($"{name} lock bits");
            if (name != "ATtiny13A") yield return new TestCaseData(create, 2, ext).SetName($"{name} extended fuse");
            yield return new TestCaseData(create, 3, high).SetName($"{name} high fuse");
        }
    }

    private static SelfProgrammingPeripheral Spm(AvrTestSimulation sim) => sim switch
    {
        ArduinoUnoSimulation s => s.SelfProgramming,
        ArduinoMegaSimulation s => s.SelfProgramming,
        ATtiny85Simulation s => s.SelfProgramming,
        ATtinyX4Simulation s => s.SelfProgramming,
        ATtiny13Simulation s => s.SelfProgramming,
        _ => throw new ArgumentException(),
    };

    [TestCaseSource(nameof(Cases))]
    [Description("All bits stored as zero (programmed): the bits the byte has read zero, the others one, through the property and through LPM")]
    public void UnusedBitsReadOne(Func<AvrTestSimulation> create, int z, byte expected)
    {
        var sim = create();
        var spm = Spm(sim);
        // The ATtiny13A's WDTON, the ATtinies' RSTDISBL and the CKSEL bits change how the chip runs; the read is all that matters
        switch (z)
        {
            case 0: spm.LowFuse = 0; break;
            case 1: spm.LockBits = 0; break;
            case 2: spm.ExtendedFuse = 0; break;
            default: spm.HighFuse = 0; break;
        }
        var property = z switch { 0 => spm.LowFuse, 1 => spm.LockBits, 2 => spm.ExtendedFuse, _ => spm.HighFuse };
        // ldi r30, z; ldi r31, 0; ldi r16, BLBSET | SPMEN; out SPMCSR, r16; lpm r22, Z; rjmp .-2
        ushort[] read = [(ushort)(0xE0E0 | z), 0xE0F0, 0xE009, 0xBF07, 0x9164, 0xCFFF];
        var start = spm.BootStart;
        for (var i = 0; i < read.Length; i++) sim.Cpu.ProgramMemory[start + i] = read[i];
        sim.Cpu.Pc = start;
        sim.Cpu.Mmio.Data[22] = 0x5A;
        for (var i = 0; i < 5; i++) sim.RunInstructions(1);
        Assert.Multiple(() =>
        {
            Assert.That(property, Is.EqualTo(expected), "the property");
            Assert.That(sim.Cpu.Mmio.Data[22], Is.EqualTo(expected), "LPM");
        });
    }
}
