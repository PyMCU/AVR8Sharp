using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 datasheet (2549Q), 8.3.1 and 9.2.1.3 (EECR), the counts of cycles, on the Mega preset, with EECR written
/// by OUT (I/O 0x1F), by STS (data 0x3F, written in its second cycle) and by SBI (written in its second cycle), and read
/// by IN and by LDS (read in its second cycle).
/// </summary>
[TestFixture]
public class Audit5M2560A_EepromCycleTests
{
    private const int EERE = 1, EEPE = 2, EEMPE = 4;

    // A writer of one EECR bit (r16 + bit holds the bit, see Mega): its text, the cycles from its start to the end of its
    // access, and its clocks
    private static (string Asm, int Offset, int Clocks) Writer(string kind, int bit) => kind switch
    {
        "out" => ($"out 0x1F, r{16 + bit}", 1, 1),
        "sts" => ($"sts 0x3F, r{16 + bit}", 2, 2),
        "sbi" => ($"sbi 0x1F, {bit}", 2, 2),
        _ => throw new ArgumentException(kind),
    };

    private static ArduinoMegaSimulation Mega(string asm)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(asm);
        for (var bit = 0; bit < 3; bit++) mega.Data[16 + bit] = (byte)(1 << bit);
        return mega;
    }

    private static string Nops(int n)
    {
        Assert.That(n, Is.GreaterThanOrEqualTo(0));
        return string.Concat(Enumerable.Repeat("nop\n", n));
    }

    [Test]
    [Description("8.3.1 / 9.2.1.3 EERE: \"When the EEPROM is read, the CPU is halted for four cycles before the next instruction is " +
                 "executed\", and \"the requested data is available immediately\": OUT takes 1 + 4 cycles, SBI and STS 2 + 4, " +
                 "and the IN of EEDR right after reads the byte")]
    public void ReadHaltsFourCycles([Values("out", "sts", "sbi")] string kind)
    {
        var (asm, _, clocks) = Writer(kind, 0);
        var mega = Mega("ldi r21, 0x12\n out 0x21, r21\n ldi r21, 0x03\n out 0x22, r21\n" + asm + "\n in r20, 0x20\n break");
        mega.Eeprom.Backend.WriteMemory(0x312, 0x5A);
        mega.RunInstructions(4);
        var before = mega.Cpu.Cycles;
        mega.RunInstructions(1);
        var taken = mega.Cpu.Cycles - before;
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(taken, Is.EqualTo((ulong)clocks + 4));
            Assert.That(mega.Data[20], Is.EqualTo(0x5A));
        });
    }

    [Test]
    [Description("8.3.1 / 9.2.1.3 EEPE: \"When EEPE has been set, the CPU is halted for two cycles before the next instruction is " +
                 "executed\": OUT takes 1 + 2 cycles, SBI and STS 2 + 2")]
    public void WriteHaltsTwoCycles([Values("out", "sts", "sbi")] string kind)
    {
        var (asm, _, clocks) = Writer(kind, 1);
        var mega = Mega("sbi 0x1F, 2\n" + asm + "\n break");
        mega.RunInstructions(1);
        var before = mega.Cpu.Cycles;
        mega.RunInstructions(1);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Cpu.Cycles - before, Is.EqualTo((ulong)clocks + 2));
            Assert.That(mega.Data[0x3F] & EEPE, Is.EqualTo(EEPE), "the write started");
        });
    }

    [Test]
    [Description("9.2.1.3 EEMPE: \"When EEMPE is set, setting EEPE within four clock cycles will write data to the EEPROM ... " +
                 "hardware clears the bit to zero after four clock cycles\" (docs/compat: the second write up to the fourth cycle " +
                 "after the first): EEMPE and EEPE each written by OUT, STS or SBI, EEPE's access 1 to 5 cycles after EEMPE's")]
    public void EepeWithinFourCyclesOfEempe(
        [Values("out", "sts", "sbi")] string first, [Values("out", "sts", "sbi")] string second, [Values(2, 3, 4, 5)] int gap)
    {
        var (a1, _, _) = Writer(first, 2);
        var (a2, o2, _) = Writer(second, 1);
        // After the first access: NOPs, then the second writer up to its access
        var mega = Mega(a1 + "\n" + Nops(gap - o2) + a2 + "\n break");
        mega.RunToBreak();
        // EEPE reads one while the write is in progress
        Assert.That(mega.Data[0x3F] & EEPE, Is.EqualTo(gap <= 4 ? EEPE : 0), $"{first} then {second}, {gap} cycles apart");
    }

    [Test]
    [Description("9.2.1.3 EEMPE: \"hardware clears the bit to zero after four clock cycles\": written in cycle C, it reads one by IN " +
                 "or LDS in C + 4 and zero in C + 5, also when the write that set it was an STS")]
    public void EempeReadsOneThroughTheFourthCycle(
        [Values("out", "sts")] string writer, [Values("in", "lds")] string reader, [Values(3, 4, 5, 6)] int after)
    {
        var (aw, _, _) = Writer(writer, 2);
        var (ar, ro) = reader == "in" ? ("in r20, 0x1F", 0) : ("lds r20, 0x3F", 1);
        var mega = Mega(aw + "\n" + Nops(after - 1 - ro) + ar + "\n break");
        mega.RunToBreak();
        Assert.That(mega.Data[20] & EEMPE, Is.EqualTo(after <= 4 ? EEMPE : 0));
    }

    [Test]
    [Description("9.2.1.3 EEPE: \"When the write access time has elapsed, the EEPE bit is cleared by hardware\", counted from the " +
                 "landing of the EEPE write (by the rule): with the 3.4 ms of Table 9-1 at 16 MHz (54,400 cycles) an EEPE written in " +
                 "cycle C reads one by IN or LDS in C + 54,400 and zero in C + 54,401")]
    public void EepeClearsWhenTheWriteTimeHasElapsed(
        [Values("out", "sts")] string writer, [Values("in", "lds")] string reader, [Values(-1, 0, 1)] int k)
    {
        var (aw, _, _) = Writer(writer, 1);
        var (ar, ro) = reader == "in" ? ("in r20, 0x1F", 0) : ("lds r20, 0x3F", 1);
        // After the access in cycle C: two halted cycles, the loop of 4N - 1 cycles, p NOPs, the reader
        const int n = 13599;
        var p = 54400 + k - 2 - 4 * n - ro;
        var mega = Mega($"ldi r24, {n & 0xFF}\n ldi r25, {n >> 8}\n sbi 0x1F, 2\n" + aw +
                        "\n loop: sbiw r24, 1\n brne loop\n" + Nops(p) + ar + "\n break");
        ulong accessCycle = 0;
        mega.RunUntil(s => (s.Data[0x3F] & EEPE) != 0 && (accessCycle = s.Cpu.Cycles) > 0, 100);
        mega.RunToBreak(200_000);
        // The writer's access was in its last cycle before the two halted ones
        var c = accessCycle - 3;
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20] & EEPE, Is.EqualTo(k <= 0 ? EEPE : 0));
            Assert.That(mega.Cpu.Cycles - c, Is.EqualTo((ulong)(54400 + k + 1)), "the reader's access cycle, relative to C, plus one");
        });
    }

    [Test]
    [Description("9.2.1.3 EECR \"Initial Value\" 0, 0, X, X, 0, 0, X, 0 and \"During reset, the EEPMn bits will be reset to 0b00 unless the " +
                 "EEPROM is busy programming\": the X bits (EEPM1:0, EEPE) start at zero (docs/compat: undefined reset values start at " +
                 "zero), and EECR reads zero again after a reset with no write in progress")]
    public void EecrStartsAtZero()
    {
        var mega = Mega("in r20, 0x1F\n ldi r21, 0x38\n out 0x1F, r21\n in r22, 0x1F\n break");
        mega.RunToBreak();
        var powerUp = mega.Data[20];
        var written = mega.Data[22];
        mega.Reset();
        mega.WithAsm("in r20, 0x1F\n break");
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(powerUp, Is.Zero);
            Assert.That(written, Is.EqualTo(0x38), "EEPM1:0 and EERIE were written");
            Assert.That(mega.Data[20], Is.Zero, "after the reset");
        });
    }
}
