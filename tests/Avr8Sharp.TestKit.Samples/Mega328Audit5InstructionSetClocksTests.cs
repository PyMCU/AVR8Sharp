using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) chapter 37, the #Clocks column, for every form that
/// Mega328Audit5CpuClocksAndInterruptResponseOnTheUnoTests leaves out: each arithmetic, logic, shift and flag row, each
/// conditional branch taken and not taken, each skip not skipping, skipping a one-word and skipping each of the four
/// two-word instructions, and LD and ST in every addressing mode. Measured by firmware on the Uno preset: TCNT1 at clk/1
/// read with an LDS before and one after the instruction (both read in their second cycle, so the difference is the
/// instruction's clocks plus two).
/// </summary>
[TestFixture]
public class Mega328Audit5InstructionSetClocksTests
{
    private static TestCaseData Row(string name, string setup, string instruction, int clocks) =>
        new TestCaseData(setup, instruction, clocks).SetName($"Clocks_{name}");

    public static IEnumerable<TestCaseData> Rows()
    {
        // Arithmetic, logic, shifts: 1 clock
        foreach (var (name, asm) in new[]
                 {
                     ("ADC", "adc r16, r17"), ("SUB", "sub r16, r17"), ("SUBI", "subi r16, 5"), ("SBC", "sbc r16, r17"),
                     ("SBCI", "sbci r16, 5"), ("AND", "and r16, r17"), ("ANDI", "andi r16, 0x0f"), ("OR", "or r16, r17"),
                     ("ORI", "ori r16, 0xf0"), ("EOR", "eor r16, r17"), ("COM", "com r16"), ("NEG", "neg r16"),
                     ("SBR", "sbr r16, 3"), ("CBR", "andi r16, 0xfc"), ("INC", "inc r16"), ("DEC", "dec r16"),
                     ("TST", "tst r16"), ("CLR", "clr r16"), ("LSL", "lsl r16"), ("ROL", "rol r16"), ("ROR", "ror r16"),
                     ("ASR", "asr r16"), ("BSET", "bset 6"), ("BCLR", "bclr 6"),
                     ("SEC", "sec"), ("CLC", "clc"), ("SEN", "sen"), ("CLN", "cln"), ("SEZ", "sez"), ("CLZ", "clz"),
                     ("SES", "ses"), ("CLS", "cls"), ("SEV", "sev"), ("CLV", "clv"), ("SET", "set"), ("CLT", "clt"),
                     ("SEH", "seh"), ("CLH", "clh"),
                 })
            yield return Row(name, "ldi r16, 0x81\n ldi r17, 0x7f", asm, 1); // CBR r16,3 written as its opcode, ANDI r16,0xFC: the kit's assembler has no CBR

        // Conditional branches, 1/2: the flag set up so that the branch is not taken, then so that it is
        foreach (var (name, taken, notTaken) in new[]
                 {
                     ("BREQ", "sez", "clz"), ("BRNE", "clz", "sez"), ("BRCS", "sec", "clc"), ("BRCC", "clc", "sec"),
                     ("BRSH", "clc", "sec"), ("BRLO", "sec", "clc"), ("BRMI", "sen", "cln"), ("BRPL", "cln", "sen"),
                     ("BRGE", "cls", "ses"), ("BRLT", "ses", "cls"), ("BRHS", "seh", "clh"),
                     ("BRHC", "clh", "seh"), ("BRTS", "set", "clt"), ("BRTC", "clt", "set"), ("BRVS", "sev", "clv"),
                     ("BRVC", "clv", "sev"), ("BRIE", "sei", "cli"), ("BRID", "cli", "sei"),
                 })
        {
            yield return Row(name + "_Taken", taken, name.ToLowerInvariant() + " target", 2);
            yield return Row(name + "_NotTaken", notTaken, name.ToLowerInvariant() + " target", 1);
        }
        for (var s = 0; s < 8; s++)
        {
            yield return Row($"BRBS{s}_Taken", $"bset {s}", $"brbs {s}, target", 2);
            yield return Row($"BRBS{s}_NotTaken", $"bclr {s}", $"brbs {s}, target", 1);
            yield return Row($"BRBC{s}_Taken", $"bclr {s}", $"brbc {s}, target", 2);
            yield return Row($"BRBC{s}_NotTaken", $"bset {s}", $"brbc {s}, target", 1);
        }

        // Skips, 1/2/3: the setup that makes it skip, the one that does not, and the instruction
        var skips = new[]
        {
            ("CPSE", "ldi r16, 7\n ldi r17, 7", "ldi r16, 7\n ldi r17, 8", "cpse r16, r17"),
            ("SBRC", "ldi r16, 0xfe", "ldi r16, 0x01", "sbrc r16, 0"),
            ("SBRS", "ldi r16, 0x80", "ldi r16, 0x7f", "sbrs r16, 7"),
            ("SBIC", "cbi 0x1e, 5", "sbi 0x1e, 5", "sbic 0x1e, 5"),
            ("SBIS", "sbi 0x1e, 5", "cbi 0x1e, 5", "sbis 0x1e, 5"),
        };
        var skipped = new[]
        {
            ("Nop", "nop", 2), ("LdX", "ld r0, X", 2), ("Push", "push r0", 2), ("LpmRdZ", "lpm r0, Z", 2), ("Adiw", "adiw r24, 1", 2),
            ("Jmp", "jmp 0", 3), ("Call", "call 0", 3), ("Lds", "lds r0, 0x0200", 3), ("Sts", "sts 0x0200, r0", 3),
        };
        foreach (var (name, skip, noSkip, asm) in skips)
        {
            yield return Row(name + "_NoSkip", noSkip, asm, 1);
            yield return Row(name + "_NoSkip_ThenJmp", noSkip, asm + "\n jmp target", 1 + 3);
            foreach (var (what, over, clocks) in skipped)
                yield return Row($"{name}_Skip{what}", "ldi r26, 0\n ldi r27, 2\n" + skip, asm + "\n " + over, clocks);
        }

        // LD and ST in every addressing mode, 2 clocks; also into the register file and the I/O space
        var pointers = "ldi r26, 0x10\n ldi r27, 2\n ldi r28, 0x20\n ldi r29, 2\n ldi r30, 0x30\n ldi r31, 2";
        foreach (var (name, asm) in new[]
                 {
                     ("LD_X", "ld r0, X"), ("LD_XPlus", "ld r0, X+"), ("LD_MinusX", "ld r0, -X"),
                     ("LD_Y", "ld r0, Y"), ("LD_YPlus", "ld r0, Y+"), ("LD_MinusY", "ld r0, -Y"), ("LDD_Y0", "ldd r0, Y+0"), ("LDD_Y63", "ldd r0, Y+63"),
                     ("LD_Z", "ld r0, Z"), ("LD_ZPlus", "ld r0, Z+"), ("LD_MinusZ", "ld r0, -Z"), ("LDD_Z1", "ldd r0, Z+1"),
                     ("ST_X", "st X, r0"), ("ST_XPlus", "st X+, r0"), ("ST_MinusX", "st -X, r0"),
                     ("ST_Y", "st Y, r0"), ("ST_YPlus", "st Y+, r0"), ("ST_MinusY", "st -Y, r0"), ("STD_Y63", "std Y+63, r0"),
                     ("ST_Z", "st Z, r0"), ("ST_ZPlus", "st Z+, r0"), ("ST_MinusZ", "st -Z, r0"), ("STD_Z1", "std Z+1, r0"),
                 })
            yield return Row(name, pointers, asm, 2);
        yield return Row("LD_X_RegisterFile", "ldi r26, 5\n ldi r27, 0", "ld r0, X", 2);
        yield return Row("LD_X_Io", "ldi r26, 0x3e\n ldi r27, 0", "ld r0, X", 2);
        yield return Row("ST_X_RegisterFile", "ldi r26, 5\n ldi r27, 0", "st X, r0", 2);
        yield return Row("ST_X_Io", "ldi r26, 0x3e\n ldi r27, 0", "st X, r0", 2);
        yield return Row("LDS_RegisterFile", "", "lds r0, 0x0005", 2);
        yield return Row("LDS_Io", "", "lds r0, 0x003e", 2);
        yield return Row("STS_RegisterFile", "", "sts 0x0005, r0", 2);
        yield return Row("STS_Io", "", "sts 0x003e, r0", 2);
        yield return Row("STS_ExtendedIo", "", "sts 0x0100, r0", 2);
        yield return Row("BLD_SetT", "set", "bld r16, 0", 1);
        // RJMP backwards then forwards: two RJMPs, four clocks, between the two reads
        yield return Row("RJMP_BackwardThenForward", "rjmp start\nback: rjmp target", "start: lds r20, 0x84\n rjmp back", 4);
    }

    [TestCaseSource(nameof(Rows))]
    [Description("37 Instruction Set Summary, #Clocks: each row's count (1/2 for a branch not taken and taken; 1/2/3 for a skip " +
                 "that does not skip, skips one word, skips two), read by firmware from TCNT1 at clk/1 with an LDS before and one after")]
    public void InstructionTakesItsClocks(string setup, string instruction, int clocks)
    {
        var uno = new ArduinoUnoSimulation();
        var first = instruction.StartsWith("start:") ? "" : "lds r20, 0x84       ; TCNT1L";
        uno.WithAsm($@"
        ldi r16, 1
        sts 0x81, r16       ; TCCR1B: clk/1
        {setup}
        {first}
        {instruction}
target: lds r21, 0x84
done:   rjmp done");
        uno.RunCycles(3000);
        Assert.That((byte)(uno.Data[21] - uno.Data[20]), Is.EqualTo((byte)(clocks + 2)));
    }
}
