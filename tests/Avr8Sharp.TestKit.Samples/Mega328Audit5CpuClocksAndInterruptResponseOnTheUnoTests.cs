using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) chapter 37, the #Clocks column, and 7.7 / 7.7.1, the interrupt response, measured by
/// firmware on the Uno preset: the clocks by Timer/Counter1 at clk/1 read with LDS before and after the instruction,
/// the response by a Timer/Counter0 overflow that lands before, in each cycle of, and after the instruction.
/// </summary>
[TestFixture]
public class Mega328Audit5CpuClocksAndInterruptResponseOnTheUnoTests
{
    // setup (before the first read), the instruction, its #Clocks in the summary
    public static IEnumerable<TestCaseData> Rows()
    {
        TestCaseData Row(string name, string setup, string instruction, int clocks) =>
            new TestCaseData(setup, instruction, clocks).SetName($"Clocks_{name}");
        yield return Row("ADD", "", "add r0, r1", 1);
        yield return Row("ADIW", "", "adiw r24, 1", 2);
        yield return Row("SBIW", "", "sbiw r24, 1", 2);
        yield return Row("SER", "", "ser r18", 1);
        yield return Row("MUL", "", "mul r2, r3", 2);
        yield return Row("MULS", "", "muls r16, r17", 2);
        yield return Row("MULSU", "", "mulsu r16, r17", 2);
        yield return Row("FMUL", "", "fmul r16, r17", 2);
        yield return Row("FMULS", "", "fmuls r16, r17", 2);
        yield return Row("FMULSU", "", "fmulsu r16, r17", 2);
        yield return Row("RJMP", "", "rjmp target", 2);
        yield return Row("IJMP", "ldi r30, lo8(pm(target))\n ldi r31, hi8(pm(target))", "ijmp", 2);
        yield return Row("JMP", "", "jmp target", 3);
        yield return Row("RCALL", "", "rcall target", 3);
        yield return Row("ICALL", "ldi r30, lo8(pm(target))\n ldi r31, hi8(pm(target))", "icall", 3);
        yield return Row("CALL", "", "call target", 4);
        yield return Row("RET", "ldi r16, lo8(pm(target))\n ldi r17, hi8(pm(target))\n push r16\n push r17", "ret", 4);
        yield return Row("RETI", "ldi r16, lo8(pm(target))\n ldi r17, hi8(pm(target))\n push r16\n push r17", "reti", 4);
        yield return Row("CPSE_NoSkip", "ldi r16, 1\n ldi r17, 2", "cpse r16, r17", 1);
        yield return Row("CPSE_SkipOneWord", "", "cpse r16, r16\n nop", 2);
        yield return Row("CPSE_SkipTwoWords", "", "cpse r16, r16\n jmp 0", 3);
        yield return Row("CP", "", "cp r16, r17", 1);
        yield return Row("CPC", "", "cpc r16, r17", 1);
        yield return Row("CPI", "", "cpi r16, 5", 1);
        yield return Row("SBRC_NoSkip", "ldi r16, 1", "sbrc r16, 0", 1);
        yield return Row("SBRC_SkipOneWord", "ldi r16, 0", "sbrc r16, 0\n nop", 2);
        yield return Row("SBRS_SkipTwoWords", "ldi r16, 1", "sbrs r16, 0\n sts 0x0200, r0", 3);
        yield return Row("SBIC_NoSkip", "sbi 0x1e, 0", "sbic 0x1e, 0", 1);
        yield return Row("SBIC_SkipOneWord", "cbi 0x1e, 0", "sbic 0x1e, 0\n nop", 2);
        yield return Row("SBIS_SkipTwoWords", "sbi 0x1e, 0", "sbis 0x1e, 0\n lds r0, 0x0200", 3);
        yield return Row("BREQ_NotTaken", "clz", "breq target", 1);
        yield return Row("BREQ_Taken", "sez", "breq target", 2);
        yield return Row("BRBC_Taken", "clc", "brbc 0, target", 2);
        yield return Row("BRBS_NotTaken", "clc", "brbs 0, target", 1);
        yield return Row("SBI", "", "sbi 0x1e, 3", 2);
        yield return Row("CBI", "", "cbi 0x1e, 3", 2);
        yield return Row("LSR", "", "lsr r16", 1);
        yield return Row("SWAP", "", "swap r16", 1);
        yield return Row("BST", "", "bst r16, 2", 1);
        yield return Row("BLD", "", "bld r16, 2", 1);
        yield return Row("SEI", "", "sei", 1);
        yield return Row("CLI", "", "cli", 1);
        yield return Row("MOV", "", "mov r2, r3", 1);
        yield return Row("MOVW", "", "movw r2, r4", 1);
        yield return Row("LDI", "", "ldi r16, 0x5a", 1);
        yield return Row("LD_X", "ldi r26, 0\n ldi r27, 2", "ld r0, X", 2);
        yield return Row("LD_XPlus", "ldi r26, 0\n ldi r27, 2", "ld r0, X+", 2);
        yield return Row("LD_MinusX", "ldi r26, 1\n ldi r27, 2", "ld r0, -X", 2);
        yield return Row("LDD_Y", "ldi r28, 0\n ldi r29, 2", "ldd r0, Y+5", 2);
        yield return Row("LDD_Z", "ldi r30, 0\n ldi r31, 2", "ldd r0, Z+63", 2);
        yield return Row("LDS", "", "lds r0, 0x0200", 2);
        yield return Row("ST_X", "ldi r26, 0\n ldi r27, 2", "st X, r0", 2);
        yield return Row("ST_MinusY", "ldi r28, 1\n ldi r29, 2", "st -Y, r0", 2);
        yield return Row("STD_Z", "ldi r30, 0\n ldi r31, 2", "std Z+9, r0", 2);
        yield return Row("STS", "", "sts 0x0200, r0", 2);
        yield return Row("LPM", "", "lpm", 3);
        yield return Row("LPM_Rd_Z", "", "lpm r2, Z", 3);
        yield return Row("LPM_Rd_ZPlus", "", "lpm r2, Z+", 3);
        yield return Row("IN", "", "in r2, 0x1e", 1);
        yield return Row("OUT", "", "out 0x1e, r2", 1);
        yield return Row("PUSH", "", "push r2", 2);
        yield return Row("POP", "push r2", "pop r3", 2);
        yield return Row("NOP", "", "nop", 1);
        yield return Row("SLEEP_SeClear", "", "sleep", 1);
        yield return Row("WDR", "", "wdr", 1);
    }

    [TestCaseSource(nameof(Rows))]
    [Description("37 Instruction Set Summary, #Clocks: each row's count, read by firmware from TCNT1 at clk/1 with an LDS before and " +
                 "one after the instruction (both read in their second cycle, so the difference is the instruction's clocks plus two)")]
    public void InstructionTakesItsClocks(string setup, string instruction, int clocks)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($@"
        ldi r16, 1
        sts 0x81, r16       ; TCCR1B: clk/1
        {setup}
        lds r20, 0x84       ; TCNT1L
        {instruction}
target: lds r21, 0x84
done:   rjmp done");
        uno.RunCycles(3000);
        Assert.That((byte)(uno.Data[21] - uno.Data[20]), Is.EqualTo((byte)(clocks + 2)));
    }

    private const uint Vector = 0x20; // TIMER0 OVF, vector 17 (Table 12-6)

    // name, the instruction, its clocks, whether the address after it is the label 'after' (the return address of an
    // interrupt served when it completes)
    public static IEnumerable<TestCaseData> Instructions()
    {
        TestCaseData Case(string name, string asm, int clocks) => new TestCaseData(asm, clocks).SetName($"Response_{name}");
        yield return Case("NOP", "nop", 1);
        yield return Case("ADIW", "adiw r24, 1", 2);
        yield return Case("PUSH", "push r0", 2);
        yield return Case("LDS", "lds r0, 0x0200", 2);
        yield return Case("STS", "sts 0x0200, r0", 2);
        yield return Case("LD", "ld r0, X", 2);
        yield return Case("ST", "st X, r0", 2);
        yield return Case("SBI", "sbi 0x1e, 0", 2);
        yield return Case("RJMP", "rjmp after", 2);
        yield return Case("JMP", "jmp after", 3);
        yield return Case("LPM", "lpm", 3);
        yield return Case("CPSE over a JMP", "cpse r0, r0\n jmp 0", 3);
        yield return Case("RCALL", "rcall after", 3);
        yield return Case("CALL", "call after", 4);
        yield return Case("RET", "ret", 4);
    }

    private static ArduinoUnoSimulation Firmware(string instruction, int pad)
    {
        var uno = new ArduinoUnoSimulation();
        var nops = string.Concat(Enumerable.Repeat("        nop\n", pad));
        uno.WithAsm($@"
        rjmp main
.org 0x40
vector: nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        rjmp vector
main:   ldi r16, 1
        sts 0x6e, r16       ; TOIE0
        ldi r26, 0
        ldi r27, 2          ; X = 0x0200
        ldi r16, lo8(pm(after))
        ldi r17, hi8(pm(after))
        push r16
        push r17            ; a return address for RET
        ldi r16, 0xf0
        out 0x26, r16       ; TCNT0
        sei
        ldi r16, 1
        out 0x25, r16       ; TCCR0B: clk/1
pad:
{nops}under:  {instruction}
after:  nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        rjmp after");
        return uno;
    }

    private sealed record Run(ulong Under, uint UnderWord, ulong AtVector, uint ReturnAddress, ulong PadStart, uint PadWord);

    // Steps instruction by instruction and notes when the instruction under test starts and when the vector is reached
    private static Run Trace(ArduinoUnoSimulation uno, uint underWord, uint padWord)
    {
        ulong under = 0, padStart = 0;
        for (var i = 0; i < 400; i++)
        {
            var pc = uno.Cpu.Pc;
            if (pc == padWord && padStart == 0) padStart = uno.Cpu.Cycles;
            if (pc == underWord && under == 0) under = uno.Cpu.Cycles;
            if (pc == Vector)
            {
                var sp = uno.Cpu.Sp;
                var ret = (uint)(uno.Data[sp + 1] << 8 | uno.Data[sp + 2]);
                return new Run(under, underWord, uno.Cpu.Cycles, ret, padStart, padWord);
            }
            uno.RunInstructions(1);
        }
        Assert.Fail("the vector was never reached");
        return null!;
    }

    private static (uint Pad, uint Under, uint After) Words(ArduinoUnoSimulation uno, string instruction, int pad)
    {
        // The pad starts after OUT TCCR0B, r16 (0xBD05), the last instruction of the set-up
        var padWord = 0x29u;
        while (uno.Cpu.ProgramMemory[(int)padWord] != 0xBD05) padWord++;
        padWord++;
        var under = padWord + (uint)pad;
        var words = instruction.StartsWith("jmp") || instruction.StartsWith("call") ||
                    instruction.StartsWith("lds") || instruction.StartsWith("sts") ? 2u : 1u;
        if (instruction.StartsWith("cpse")) words = 3;
        return (padWord, under, under + words);
    }

    [TestCaseSource(nameof(Instructions))]
    [Description("7.7.1: \"The interrupt execution response for all the enabled AVR interrupts is four clock cycles minimum. After four " +
                 "clock cycles the program vector address for the actual interrupt handling routine is executed. During this four clock " +
                 "cycle period, the Program Counter is pushed onto the Stack\"; \"If an interrupt occurs during execution of a multi-cycle " +
                 "instruction, this instruction is completed before the interrupt is served\". A TOV0 request lands in the cycle before, " +
                 "in each cycle of, and in the cycle after the instruction, as the NOPs in front of it slide it past the overflow")]
    public void TimerRequest_ServedWhenTheInstructionCompletes_VectorFourCyclesLater(string instruction, int clocks)
    {
        // Where the request lands: in a run of NOPs it is served at the first instruction boundary after it
        const int far = 40;
        var calibration = Firmware(instruction, far);
        var (padWord, _, _) = Words(calibration, instruction, far);
        var cal = Trace(calibration, padWord + far, padWord);
        var boundary = cal.PadStart + (cal.ReturnAddress - padWord);
        Assert.Multiple(() =>
        {
            Assert.That(cal.ReturnAddress, Is.InRange(padWord + 1, padWord + far - 1), "served inside the NOPs");
            Assert.That(cal.AtVector - boundary, Is.EqualTo(4UL), "four cycles from the boundary to the vector");
        });

        var seen = new HashSet<string>();
        for (var pad = 0; pad < far; pad++)
        {
            var uno = Firmware(instruction, pad);
            var (_, under, after) = Words(uno, instruction, pad);
            var run = Trace(uno, under, padWord);
            var start = run.Under == 0 ? (ulong?)null : run.Under;
            Assert.That(run.PadStart, Is.EqualTo(cal.PadStart), "the same start for every pad");
            ulong expectedBoundary;
            uint expectedReturn;
            string where;
            var instrStart = cal.PadStart + (ulong)pad;
            if (boundary <= instrStart)
            {
                expectedBoundary = boundary; // in the NOPs, before the instruction (or at its start)
                expectedReturn = padWord + (uint)(boundary - cal.PadStart);
                where = boundary == instrStart ? "at its start" : "before";
            }
            else if (boundary <= instrStart + (ulong)clocks)
            {
                expectedBoundary = instrStart + (ulong)clocks;
                expectedReturn = after;
                where = "in cycle " + (boundary - instrStart);
            }
            else
            {
                expectedBoundary = boundary;
                expectedReturn = after + (uint)(boundary - instrStart - (ulong)clocks);
                where = "after";
            }
            seen.Add(where);
            Assert.That((run.AtVector, run.ReturnAddress), Is.EqualTo((expectedBoundary + 4, expectedReturn)),
                $"pad {pad}, request {where} the instruction (start {start})");
        }
        Assert.That(seen, Has.Member("before").And.Member("after").And.Member("at its start"));
        for (var c = 1; c <= clocks; c++) Assert.That(seen, Has.Member("in cycle " + c));
    }

    [Test(Description = "7.7: \"When using the CLI instruction to disable interrupts, the interrupts will be immediately disabled. No " +
                        "interrupt will be executed after the CLI instruction, even if it occurs simultaneously with the CLI instruction\": " +
                        "a TOV0 request in the cycle of CLI is not served; one in the cycle before it is served before the CLI")]
    public void Cli_RequestInItsCycle_IsNotServed()
    {
        const int far = 40;
        var calibration = Firmware("nop", far);
        var (padWord, _, _) = Words(calibration, "nop", far);
        var cal = Trace(calibration, padWord + far, padWord);
        var boundary = cal.PadStart + (cal.ReturnAddress - padWord);
        var pad = (int)(boundary - 1 - cal.PadStart); // CLI runs in the cycle that ends where the request lands
        var uno = Firmware("cli", pad);
        uno.RunCycles(200);
        Assert.That((uno.Cpu.Pc < Vector || uno.Cpu.Pc > Vector + 8, uno.Data[0x35] & 1, uno.Data[0x5F] & 0x80),
            Is.EqualTo((true, 1, 0)), "never served, TOV0 still set, I clear");

        var earlier = Firmware("cli", pad + 1); // the request lands where the CLI starts
        var (_, under, _) = Words(earlier, "cli", pad + 1);
        var run = Trace(earlier, under, padWord);
        Assert.That((run.AtVector, run.ReturnAddress), Is.EqualTo((boundary + 4, under)), "served before the CLI");
    }

    [Test(Description = "7.7: \"When using the SEI instruction to enable interrupts, the instruction following SEI will be executed before " +
                        "any pending interrupts\"; 7.7.1: the vector four cycles after that instruction. INT0 held low (a level request) " +
                        "before SEI")]
    public void Sei_TheNextInstructionRunsFirst_ThenTheVectorInFour()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
        rjmp main
.org 0x04
        nop
        nop
main:   ldi r16, 1
        out 0x1d, r16       ; EIMSK: INT0, low level (EICRA 0)
        nop
        nop
        sei
        inc r20
        inc r20
        inc r20
done:   rjmp done");
        uno.PortD.SetPinValue(2, false);
        uno.RunUntil(s => s.Cpu.ProgramMemory[(int)s.Cpu.Pc] == 0x9478); // SEI
        var sei = uno.Cpu.Cycles;
        uno.RunUntil(s => s.Cpu.Pc == 2);
        var sp = uno.Cpu.Sp;
        Assert.That((uno.Cpu.Cycles - sei, uno.Data[20], uno.Data[sp + 2]), Is.EqualTo((1UL + 1 + 4, (byte)1, (byte)0x0A)),
            "SEI, one INC, four cycles; the return address is the second INC");
    }

    [Test(Description = "7.7: \"When the AVR exits from an interrupt, it will always return to the main program and execute one more " +
                        "instruction before any pending interrupt is served\"; 7.7.1: entry four cycles, RETI four. INT0 held low, the " +
                        "vector a RETI: each pass runs one INC of the main program, nine cycles apart")]
    public void Reti_OneMainInstructionBetweenEntries_NineCyclesApart()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
        rjmp main
.org 0x04
        reti
main:   ldi r16, 1
        out 0x1d, r16
        sei
loop:   inc r20
        inc r20
        inc r20
        inc r20
        inc r20
        inc r20
        inc r20
        inc r20
        inc r20
        inc r20
        rjmp loop");
        uno.PortD.SetPinValue(2, false);
        uno.RunUntil(s => s.Cpu.Pc == 2);
        var entries = new List<(ulong Cycles, byte Count)>();
        for (var i = 0; i < 6; i++)
        {
            entries.Add((uno.Cpu.Cycles, uno.Data[20]));
            uno.RunInstructions(1);
            uno.RunUntil(s => s.Cpu.Pc == 2);
        }
        for (var i = 1; i < entries.Count; i++)
            Assert.That((entries[i].Cycles - entries[i - 1].Cycles, (byte)(entries[i].Count - entries[i - 1].Count)),
                Is.EqualTo((9UL, (byte)1)), $"pass {i}");
    }

    [Test(Description = "7.7.1: \"After four clock cycles the program vector address for the actual interrupt handling routine is " +
                        "executed\": the routine's first IN of TCNT0 (clk/1) reads seven counts after an IN in the main program that is " +
                        "followed by SEI and the one instruction SEI lets through; the timer runs through the four cycles of the entry")]
    public void TimerCountsThroughTheEntry_FirstInstructionOfTheVectorSeesIt()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
        rjmp main
.org 0x04
        in r4, 0x26         ; TCNT0
        rjmp .-2
main:   ldi r16, 1
        out 0x25, r16       ; TCCR0B: clk/1
        out 0x1d, r16       ; EIMSK: INT0, low level
        nop
        nop
        in r3, 0x26
        sei
        nop
done:   rjmp done");
        uno.PortD.SetPinValue(2, false);
        uno.RunCycles(100);
        Assert.That((byte)(uno.Data[4] - uno.Data[3]), Is.EqualTo((byte)7), "IN, SEI, NOP, four cycles of the entry, IN");
    }

    [TestCase("cli", true, TestName = "CliExample_TheTimedEepromSequenceIsTaken")]
    [TestCase("nop", false, TestName = "CliExample_WithoutTheCli_AnInterruptBreaksTheSequence")]
    [Description("7.7: \"The following example shows how this can be used to avoid interrupts during the timed EEPROM write " +
                 "sequence\": the example word for word, with INT0 held low so that a request is pending after every instruction")]
    public void CliExample_KeepsInterruptsOutOfTheTimedSequence(string second, bool written)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($@"
        rjmp main
.org 0x04
        reti
main:   ldi r16, 5
        out 0x21, r16       ; EEARL
        ldi r16, 0x5a
        out 0x20, r16       ; EEDR
        ldi r16, 1
        out 0x1d, r16       ; EIMSK: INT0, low level
        sei
        in r16, 0x3f        ; store SREG value
        {second}            ; disable interrupts during timed sequence
        sbi 0x1f, 2         ; start EEPROM write (EEMPE)
        sbi 0x1f, 1         ; EEPE
        out 0x3f, r16       ; restore SREG value (I-bit)
done:   rjmp done");
        uno.Eeprom.Backend.WriteMemory(5, 0xFF);
        uno.PortD.SetPinValue(2, false);
        uno.RunMilliseconds(5);
        Assert.That(uno.Eeprom.Backend.ReadMemory(5), Is.EqualTo(written ? 0x5A : 0xFF));
    }

    [TestCase("out 0x15, r16", true, TestName = "Flag_ClearedByOneWrittenWithOut_IsNotServed")]
    [TestCase("sts 0x35, r16", true, TestName = "Flag_ClearedByOneWrittenWithSts_IsNotServed")]
    [TestCase("nop", false, TestName = "Flag_SetWhileItsEnableIsClear_IsServedWhenEnabled")]
    [Description("7.7: \"Interrupt Flags can also be cleared by writing a logic one to the flag bit position(s) to be cleared. If an " +
                 "interrupt condition occurs while the corresponding interrupt enable bit is cleared, the Interrupt Flag will be set and " +
                 "remembered until the interrupt is enabled, or the flag is cleared by software\"")]
    public void FlagRememberedUntilEnabled_OrClearedByAOne(string clear, bool cleared)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($@"
        rjmp main
.org 0x40
        ldi r22, 0xaa
        reti
main:   sei
        ldi r16, 1
        out 0x25, r16       ; TCCR0B: clk/1, TOIE0 still clear
        ldi r17, 0
wait:   dec r17
        brne wait           ; 768 cycles: TOV0 is set
        in r21, 0x15
        ldi r16, 1
        {clear}
        sts 0x6e, r16       ; TOIE0
        nop
        nop
done:   rjmp done");
        uno.RunCycles(1000);
        Assert.That((uno.Data[21] & 1, uno.Data[22]), Is.EqualTo((1, cleared ? (byte)0 : (byte)0xAA)));
    }
}
