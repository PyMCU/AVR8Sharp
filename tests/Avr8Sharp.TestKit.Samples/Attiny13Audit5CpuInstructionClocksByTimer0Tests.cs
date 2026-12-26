using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) chapter 21, Instruction Set Summary, the #Clocks column row by row, measured by the firmware
/// itself: Timer/Counter0 runs at clk/1 and the program reads TCNT0 before and after the instruction, by IN (which samples
/// in its only cycle) and by LDS (which samples in its second, 5.2.1 Figure 5-3). The difference is the instruction's
/// clocks plus the one cycle of the first IN, or plus the two of the first LDS.
/// </summary>
[TestFixture]
public class Attiny13Audit5CpuInstructionClocksByTimer0Tests
{
    // (name, set-up before the first read, the block between the reads, code after the BREAK, clocks of the block)
    static IEnumerable<(string Name, string Setup, string Block, string Tail, int Clocks)> Rows()
    {
        const string regs = "ldi r16, 0x0F\nldi r17, 0x01\nldi r24, 0x10\nldi r25, 0\nmov r0, r17\nmov r1, r17\nmov r2, r16\n" +
                            "ldi r26, 0x70\nldi r27, 0\nldi r28, 0x62\nldi r29, 0\nldi r30, 0x64\nldi r31, 0\n";
        foreach (var op in new[] { "add r16, r17", "adc r16, r17", "sub r16, r17", "subi r16, 1", "sbc r16, r17", "sbci r16, 1",
                     "and r16, r17", "andi r16, 0x3F", "or r16, r17", "ori r16, 0x10", "eor r16, r17", "com r16", "neg r16",
                     "sbr r16, 0x01", "andi r16, 0xFE" /* CBR r16, 0x01 */, "inc r16", "dec r16", "tst r16", "clr r16", "ser r16",
                     "cp r16, r17", "cpc r16, r17", "cpi r16, 3",
                     "lsl r16", "lsr r16", "rol r16", "ror r16", "asr r16", "swap r16",
                     "bset 0", "bclr 0", "bst r17, 0", "bld r18, 2",
                     "sec", "clc", "sen", "cln", "sez", "clz", "sei", "cli", "ses", "cls", "sev", "clv", "set", "clt", "seh", "clh",
                     "mov r3, r17", "movw r18, r16", "ldi r19, 7", "in r3, 0x3F", "out 0x1D, r17", "nop", "sleep", "wdr" })
            yield return (op, regs, op, "", 1);
        yield return ("adiw r24, 1", regs, "adiw r24, 1", "", 2);
        yield return ("sbiw r24, 1", regs, "sbiw r24, 1", "", 2);
        foreach (var op in new[] { "ld r4, X", "ld r4, X+", "ld r4, -X", "ld r4, Y", "ld r4, Y+", "ld r4, -Y", "ld r4, Z", "ld r4, Z+",
                     "ld r4, -Z", "ldd r4, Y+30", "ldd r4, Z+27", "lds r4, 0x9F",
                     "st X, r16", "st X+, r16", "st -X, r16", "st Y, r16", "st Y+, r16", "st -Y, r16", "st Z, r16", "st Z+, r16",
                     "st -Z, r16", "std Y+30, r16", "std Z+27, r16", "sts 0x9F, r16",
                     "push r16", "sbi 0x17, 0", "cbi 0x17, 0" })
            yield return (op, regs, op, "", 2);
        yield return ("pop r5", regs + "push r16\n", "pop r5", "", 2);
        foreach (var op in new[] { "lpm", "lpm r5, Z", "lpm r5, Z+" })
            yield return (op, regs, op, "", 3);
        yield return ("rjmp", regs, "rjmp t\nt:", "", 2);
        // Word 0x80 is byte 0x100; the code after BREAK is placed there
        yield return ("ijmp", "ldi r30, 0x80\nldi r31, 0\n", "ijmp", ".org 0x100\nin r21, 0x32\nbreak", 2);
        yield return ("rcall", regs, "rcall s", "s:\nin r21, 0x32\nbreak", 3);
        yield return ("icall", "ldi r30, 0x80\nldi r31, 0\n", "icall", ".org 0x100\nin r21, 0x32\nbreak", 3);
        // RET and RETI: the first read is in the subroutine, the second after the return (see Program)
        yield return ("ret", regs, "ret", "", 4);
        yield return ("reti", regs, "reti", "", 4);
        foreach (var (op, skips) in new[] { ("cpse r0, r2", false), ("cpse r0, r1", true), ("sbrc r17, 0", false), ("sbrc r17, 1", true),
                     ("sbrs r17, 1", false), ("sbrs r17, 0", true), ("sbic 0x1D, 0", false), ("sbic 0x1D, 1", true),
                     ("sbis 0x1D, 1", false), ("sbis 0x1D, 0", true) })
        {
            // EEDR holds 1 for SBIC and SBIS
            var setup = regs + "out 0x1D, r17\n";
            if (!skips) yield return (op + " (no skip)", setup, op, "", 1);
            else
            {
                yield return (op + " (skips one word)", setup, op + "\nnop", "", 2);
                yield return (op + " (skips two words)", setup, op + "\nlds r3, 0x60", "", 3);
            }
        }
        // Each branch with SREG set so that it is taken, then so that it is not: (mnemonic, SREG when taken, SREG when not)
        foreach (var (op, taken, notTaken) in new[] {
                     ("brcs", 0x01, 0x00), ("brcc", 0x00, 0x01), ("brsh", 0x00, 0x01), ("brlo", 0x01, 0x00),
                     ("breq", 0x02, 0x00), ("brne", 0x00, 0x02), ("brmi", 0x04, 0x00), ("brpl", 0x00, 0x04),
                     ("brvs", 0x08, 0x00), ("brvc", 0x00, 0x08), ("brge", 0x00, 0x14), ("brlt", 0x14, 0x00),
                     ("brhs", 0x20, 0x00), ("brhc", 0x00, 0x20), ("brts", 0x40, 0x00), ("brtc", 0x00, 0x40),
                     ("brie", 0x80, 0x00), ("brid", 0x00, 0x80), ("brbs 3,", 0x08, 0x00), ("brbc 3,", 0x00, 0x08) })
        {
            yield return (op + " taken", $"ldi r18, 0x{taken:X2}\nout 0x3F, r18\n", op + " t\nt:", "", 2);
            yield return (op + " not taken", $"ldi r18, 0x{notTaken:X2}\nout 0x3F, r18\n", op + " t\nt:", "", 1);
        }
    }

    static string Program((string Name, string Setup, string Block, string Tail, int Clocks) row, bool lds)
    {
        var read0 = lds ? "lds r20, 0x52" : "in r20, 0x32";
        var read1 = lds ? "lds r21, 0x52" : "in r21, 0x32";
        var tail = row.Tail.Replace("in r21, 0x32", read1);
        var start = "ldi r22, 0x01\nout 0x33, r22\n";      // TCCR0B: clk/1
        if (row.Block is "ret" or "reti")
            return start + row.Setup + $"rcall s\n{read1}\nbreak\ns:\n{read0}\n{row.Block}\n";
        return start + row.Setup + $"{read0}\n{row.Block}\n{(row.Tail.Length == 0 ? read1 + "\nbreak\n" : "")}{tail}\n";
    }

    static IEnumerable<TestCaseData> Cases() =>
        Rows().SelectMany(r => new[] { false, true }.Select(lds =>
            new TestCaseData(Program(r, lds), r.Clocks + (lds ? 2 : 1)).SetName($"{r.Name}: {r.Clocks} clocks, read by {(lds ? "LDS" : "IN")}")));

    [TestCaseSource(nameof(Cases))]
    [Description("21 Instruction Set Summary, #Clocks: the arithmetic, logic, shift, bit, flag and MCU control rows 1 (SEI and CLI " +
                 "included), ADIW and SBIW 2, RJMP and IJMP 2, RCALL and ICALL 3, RET and RETI 4, CPSE, SBRC, SBRS, SBIC and SBIS 1/2/3, " +
                 "every branch 1/2, SBI and CBI 2, LD, LDD, LDS, ST, STD, STS, PUSH and POP 2, LPM 3, IN and OUT 1; 4.1: \"This " +
                 "concept enables instructions to be executed in every clock cycle\". Measured by the firmware through TCNT0 at clk/1")]
    public void ClocksOfTheRow(string asm, int expected)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(asm + "\nbreak");
        sim.RunToBreak();
        Assert.That((byte)(sim.Data[21] - sim.Data[20]), Is.EqualTo(expected), "TCNT0 between the two reads");
    }

    [TestCase("jmp t\nt:", 3, TestName = "Jmp_Works_3Clocks")]
    [TestCase("call t\nt:", 4, TestName = "Call_Works_4Clocks")]
    [TestCase("mul r16, r17", 1, TestName = "Mul_DoesNothing_1Clock")]
    [TestCase("fmulsu r16, r17", 1, TestName = "Fmulsu_DoesNothing_1Clock")]
    [Description("21: the summary of the ATtiny13A lists neither JMP and CALL nor the multiplications, and 4.2 has a multiplier in " +
                 "\"some implementations\". The emulator's choice (docs/compat/index.md, \"What was measured on a chip stands\"): JMP " +
                 "and CALL work, with the classic core's 3 and 4 clocks, and MUL, MULS, MULSU, FMUL, FMULS and FMULSU do nothing in one")]
    public void InstructionsTheSummaryLeavesOut(string block, int clocks)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("ldi r22, 0x01\nout 0x33, r22\nldi r16, 3\nldi r17, 5\nclr r0\nclr r1\nin r20, 0x32\n" + block + "\nin r21, 0x32\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That((byte)(sim.Data[21] - sim.Data[20]), Is.EqualTo(clocks + 1));
            Assert.That(sim.Data[0] | sim.Data[1], Is.Zero, "r1:r0 untouched");
        });
    }

    [Test(Description = "4.1: \"Program flow is provided by conditional and unconditional jump and call instructions, able to directly address " +
                        "the whole address space\": RJMP and RCALL from word 0 reach word 0x1FF, the last of the 512")]
    public void RelativeJumpAndCallReachTheWholeFlash()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("rcall last\nbreak\n.org 0x3FC\nlast:\nrjmp end\nend:\nret");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Pc, Is.EqualTo(1u), "back from word 0x1FF");
            Assert.That(sim.Data[0x5D], Is.EqualTo(0x9F));
        });
    }
}
