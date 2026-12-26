using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// How long the command bits of SPMCSR stay set when no LPM or SPM takes them, by chip. SIGRD (RSIG on the ATtinies):
/// "The SIGRD and SPMEN bits will auto-clear upon completion of reading the Signature Row Lock bits or if no LPM
/// instruction is executed within three CPU cycles" (ATmega328P 27.8.10, ATmega2560 29.6.10), "The RSIG and SPMEN bits
/// will auto-clear after three CPU cycles" (ATtiny24/44/84 18.6.3). The ATtiny25/45/85 says only that the LPM comes
/// "within three clock cycles" (19.6.3), so its SPMEN rule holds: "The SPMEN bit will auto-clear upon completion of an
/// SPM instruction, or if no SPM instruction is executed within four clock cycles" (19.9.1), as it does for every
/// other command of every chip.
/// </summary>
[TestFixture]
public class SpmCommandBitsTests
{
    private const ushort SPMCSR = 0x57;
    private const byte SPMEN = 0x01;
    private const byte BLBSET = 0x08;   // RFLB on the ATtinies
    private const byte SIGRD = 0x20;    // RSIG on the ATtinies

    public static IEnumerable<TestCaseData> SignatureRead()
    {
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ArduinoUnoSimulation()), 3).SetName("ATmega328P");
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ArduinoMegaSimulation()), 3).SetName("ATmega2560");
        yield return new TestCaseData(new Func<AvrTestSimulation>(ATtinyX4Simulation.ATtiny84), 3).SetName("ATtiny84");
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ATtiny85Simulation()), 4).SetName("ATtiny85");
    }

    public static IEnumerable<TestCaseData> AllChips()
    {
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ArduinoUnoSimulation())).SetName("ATmega328P");
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ArduinoMegaSimulation())).SetName("ATmega2560");
        yield return new TestCaseData(new Func<AvrTestSimulation>(ATtinyX4Simulation.ATtiny84)).SetName("ATtiny84");
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ATtiny85Simulation())).SetName("ATtiny85");
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ATtiny13Simulation())).SetName("ATtiny13A");
    }

    // The value SPMCSR holds `cycles` after `command` was written, and one cycle later
    private static (byte, byte) Hold(AvrTestSimulation sim, byte command, int cycles)
    {
        var cpu = sim.Cpu;
        cpu.WriteData(SPMCSR, command);
        cpu.Cycles += (ulong)cycles;
        cpu.Tick();
        var last = cpu.ReadData(SPMCSR);
        cpu.Cycles += 1;
        cpu.Tick();
        return (last, cpu.ReadData(SPMCSR));
    }

    [TestCaseSource(nameof(SignatureRead))]
    public void SignatureReadBitsAutoClear(Func<AvrTestSimulation> create, int cycles)
    {
        var (last, after) = Hold(create(), SIGRD | SPMEN, cycles);
        Assert.Multiple(() =>
        {
            Assert.That(last, Is.EqualTo(SIGRD | SPMEN), $"set for {cycles} cycles");
            Assert.That(after, Is.Zero, "then cleared");
        });
    }

    [TestCaseSource(nameof(AllChips))]
    [Description("\"The SPMEN bit will auto-clear ... if no SPM instruction is executed within four clock cycles\"")]
    public void SpmenAutoClearsAfterFourCycles(Func<AvrTestSimulation> create)
    {
        var (last, after) = Hold(create(), SPMEN, 4);
        Assert.Multiple(() =>
        {
            Assert.That(last, Is.EqualTo(SPMEN));
            Assert.That(after, Is.Zero);
        });
    }

    [TestCaseSource(nameof(AllChips))]
    [Description("BLBSET/RFLB: \"auto-clear upon completion of reading the Lock bits or if no LPM instruction is executed within " +
                 "three CPU cycles or no SPM instruction is executed within four CPU cycles\": the bits stand for the SPM's four " +
                 "cycles; the LPM's three are pinned by SelfProgrammingTests.Lpm_Reads_The_Signature_Fuses_And_Lock_Bits")]
    public void LockBitBitsStandForTheSpmWindow(Func<AvrTestSimulation> create)
    {
        var (last, after) = Hold(create(), BLBSET | SPMEN, 4);
        Assert.Multiple(() =>
        {
            Assert.That(last, Is.EqualTo(BLBSET | SPMEN));
            Assert.That(after, Is.Zero);
        });
    }
}
