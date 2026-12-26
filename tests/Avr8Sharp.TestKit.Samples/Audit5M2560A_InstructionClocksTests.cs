using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 datasheet (2549Q), Ch 34 Instruction Set Summary: the "#Clocks" column of every row, on the Mega
/// preset (22-bit program counter, 3-byte return addresses). Each program is stepped one instruction at a time and
/// the cycles of each step must be exactly those of its row; the program counter after the last step shows the
/// path taken (branch taken or not, skip of one or two words).
/// </summary>
[TestFixture]
public class Audit5M2560A_InstructionClocksTests
{
    // Each case: the program, the clocks of its first steps, and a host set-up of registers and flags
    private static IEnumerable<TestCaseData> Rows()
    {
        TestCaseData Row(string name, string asm, int[] clocks, uint pcAfter, Action<ArduinoMegaSimulation>? setup = null) =>
            new TestCaseData(asm, clocks, pcAfter, setup).SetName($"Clocks_{name}");

        // One clock each: the arithmetic and logic rows but ADIW, SBIW and the multiplications, the shifts, the
        // flag rows, MOV, MOVW, LDI, IN, OUT, NOP, SLEEP (SE clear) and WDR
        string[] single =
        [
            "add r16, r17", "adc r16, r17", "sub r16, r17", "subi r16, 1", "sbc r16, r17", "sbci r16, 1",
            "and r16, r17", "andi r16, 1", "or r16, r17", "ori r16, 1", "eor r16, r17", "com r16", "neg r16",
            "sbr r16, 3", "andi r16, 0xFC" /* CBR r16, 3: the assembler takes only the ANDI form */, "inc r16", "dec r16", "tst r16", "clr r16", "ser r16",
            "cp r16, r17", "cpc r16, r17", "cpi r16, 1",
            "lsl r16", "lsr r16", "rol r16", "ror r16", "asr r16", "swap r16", "bset 6", "bclr 6", "bst r16, 3", "bld r16, 3",
            "sec", "clc", "sen", "cln", "sez", "clz", "sei", "cli", "ses", "cls", "sev", "clv", "set", "clt", "seh", "clh",
            "mov r16, r17", "movw r16, r18", "ldi r16, 0x55", "in r16, 0x3F", "out 0x1E, r16", "nop", "sleep", "wdr",
        ];
        foreach (var s in single) yield return Row(s.Split(' ')[0] + "_" + Array.IndexOf(single, s), s, [1], 1);

        foreach (var s in new[] { "adiw r24, 1", "sbiw r24, 1", "mul r16, r17", "muls r16, r17", "mulsu r16, r17", "fmul r16, r17", "fmuls r16, r17", "fmulsu r16, r17" })
            yield return Row(s.Split(' ')[0], s, [2], 1);

        // The jumps
        yield return Row("rjmp", "rjmp t\n nop\n t: nop", [2], 2);
        yield return Row("ijmp", "ldi r30, 4\n clr r31\n ijmp\n nop\n nop", [1, 1, 2], 4);
        yield return Row("eijmp", "ldi r30, 5\n clr r31\n ldi r16, 1\n out 0x3C, r16\n eijmp", [1, 1, 1, 1, 2], 0x10005);
        yield return Row("jmp", "jmp 0x3E000" /* byte address of word 0x1F000 */, [3], 0x1F000);

        // The calls and returns with the 3-byte program counter
        yield return Row("rcall_ret", "rcall s\n nop\n s: ret", [4, 5], 1);
        yield return Row("icall_ret", "ldi r30, 4\n clr r31\n icall\n nop\n ret", [1, 1, 4, 5], 3);
        yield return Row("eicall_ret", "clr r30\n clr r31\n ldi r16, 1\n out 0x3C, r16\n eicall", [1, 1, 1, 1, 4], 0x10000,
            m => { m.Cpu.SetProgramByte(0x20000, 0x08); m.Cpu.SetProgramByte(0x20001, 0x95); });
        yield return Row("call_ret", "call s\n nop\n s: ret", [5, 5], 2);
        yield return Row("call_reti", "call s\n nop\n s: reti", [5, 5], 2);

        // The skips: no skip, a one-word instruction skipped, a two-word one skipped
        foreach (var (skip, setFalse, setTrue) in new (string, Action<ArduinoMegaSimulation>, Action<ArduinoMegaSimulation>)[]
                 {
                     ("cpse r16, r17", m => { m.Data[16] = 1; m.Data[17] = 2; }, m => { m.Data[16] = 2; m.Data[17] = 2; }),
                     ("sbrc r16, 0", m => m.Data[16] = 1, m => m.Data[16] = 0),
                     ("sbrs r16, 0", m => m.Data[16] = 0, m => m.Data[16] = 1),
                     ("sbic 0x1E, 0", m => m.Data[0x3E] = 1, m => m.Data[0x3E] = 0),
                     ("sbis 0x1E, 0", m => m.Data[0x3E] = 0, m => m.Data[0x3E] = 1),
                 })
        {
            var op = skip.Split(' ')[0];
            yield return Row(op + "_NoSkip", skip + "\n nop", [1], 1, setFalse);
            yield return Row(op + "_SkipOneWord", skip + "\n nop\n nop", [2], 2, setTrue);
            yield return Row(op + "_SkipTwoWords", skip + "\n lds r0, 0x300\n nop", [3], 3, setTrue);
        }

        // The branches: one clock not taken, two taken
        foreach (var (br, flagTaken, flagNot) in new (string, int, int)[]
                 {
                     ("brbs 1", 0x02, 0), ("brbc 1", 0, 0x02), ("breq", 0x02, 0), ("brne", 0, 0x02), ("brcs", 0x01, 0), ("brcc", 0, 0x01),
                     ("brsh", 0, 0x01), ("brlo", 0x01, 0), ("brmi", 0x04, 0), ("brpl", 0, 0x04), ("brge", 0, 0x10), ("brlt", 0x10, 0),
                     ("brhs", 0x20, 0), ("brhc", 0, 0x20), ("brts", 0x40, 0), ("brtc", 0, 0x40), ("brvs", 0x08, 0), ("brvc", 0, 0x08),
                     ("brie", 0x80, 0), ("brid", 0, 0x80),
                 })
        {
            var asm = (br.Contains(' ') ? br + ", t" : br + " t") + "\n nop\n t: nop";
            var name = br.Replace(" ", "");
            yield return Row(name + "_Taken", asm, [2], 2, m => m.Cpu.WriteData(0x5F, (byte)flagTaken));
            yield return Row(name + "_NotTaken", asm, [1], 1, m => m.Cpu.WriteData(0x5F, (byte)flagNot));
        }

        // BREAK: "For On-chip Debug Only", #Clocks N/A; without a debugger the emulator runs it as one cycle (a choice)
        yield return Row("break", "break\n nop", [1], 1);

        // SBI and CBI
        yield return Row("sbi", "sbi 0x1E, 1", [2], 1);
        yield return Row("cbi", "cbi 0x1E, 1", [2], 1);

        // The loads and stores to the internal SRAM, every addressing mode, PUSH and POP
        Action<ArduinoMegaSimulation> pointers = m =>
        {
            m.Data[26] = 0x10; m.Data[27] = 0x03;
            m.Data[28] = 0x20; m.Data[29] = 0x03;
            m.Data[30] = 0x30; m.Data[31] = 0x03;
        };
        foreach (var s in new[]
                 {
                     "ld r16, X", "ld r16, X+", "ld r16, -X", "ld r16, Y", "ld r16, Y+", "ld r16, -Y", "ldd r16, Y+5",
                     "ld r16, Z", "ld r16, Z+", "ld r16, -Z", "ldd r16, Z+5",
                     "st X, r16", "st X+, r16", "st -X, r16", "st Y, r16", "st Y+, r16", "st -Y, r16", "std Y+5, r16",
                     "st Z, r16", "st Z+, r16", "st -Z, r16", "std Z+5, r16",
                 })
            yield return Row(s.Replace(" ", "").Replace(",", "_").Replace("+", "Inc").Replace("-", "Dec"), s, [2], 1, pointers);
        yield return Row("lds", "lds r16, 0x400", [2], 2);
        yield return Row("sts", "sts 0x400, r16", [2], 2);
        yield return Row("push_pop", "push r16\n pop r17", [2, 2], 2);

        // LPM and ELPM, three clocks each
        foreach (var s in new[] { "lpm", "lpm r16, Z", "lpm r16, Z+", "elpm", "elpm r16, Z", "elpm r16, Z+" })
            yield return Row(s.Replace(" ", "").Replace(",", "_").Replace("+", "Inc"), s, [3], 1, pointers);
    }

    [TestCaseSource(nameof(Rows))]
    [Description("Ch 34 Instruction Set Summary, column #Clocks, on the ATmega2560: e.g. \"RCALL k Relative Subroutine Call ... 4\", " +
                 "\"CALL k ... 5\", \"RET ... 5\", \"EIJMP ... 2\", \"ELPM Rd, Z+ ... 3\", \"CPSE ... 1/2/3\", \"BRBS ... 1/2\", " +
                 "\"LD Rd, X ... 2\", \"PUSH Rr ... 2\", \"SBI P,b ... 2\"")]
    public void EveryRowTakesItsClocks(string asm, int[] clocks, uint pcAfter, Action<ArduinoMegaSimulation>? setup)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(asm);
        setup?.Invoke(mega);
        var taken = new List<int>();
        foreach (var _ in clocks)
        {
            var before = mega.Cpu.Cycles;
            mega.RunInstructions(1);
            taken.Add((int)(mega.Cpu.Cycles - before));
        }
        Assert.Multiple(() =>
        {
            Assert.That(taken, Is.EqualTo(clocks), asm);
            Assert.That(mega.Cpu.Pc, Is.EqualTo(pcAfter), "the path taken");
        });
    }

    // Instruction, internal clocks, bytes moved on the external bus
    private static readonly (string Asm, int Clocks, int Bytes)[] ExternalAccesses =
    [
        ("ld r16, X", 2, 1), ("ld r16, Y+", 2, 1), ("ldd r16, Z+3", 2, 1), ("lds r16, 0x3000", 2, 1),
        ("st X, r16", 2, 1), ("st -Y, r16", 2, 1), ("std Z+3, r16", 2, 1), ("sts 0x3000, r16", 2, 1),
        ("push r16", 2, 1), ("pop r16", 2, 1),
    ];

    [Test]
    [Description("8.2: \"Accessing external SRAM takes one additional clock cycle per byte compared to access of the internal SRAM. This " +
                 "means that the commands LD, ST, LDS, STS, LDD, STD, PUSH, and POP take one additional clock cycle ... one-byte external " +
                 "access takes two, three, or four additional clock cycles for one, two, and three wait-states respectively\"; with " +
                 "SRL2:0 = 0 the whole external space is one sector with the wait states of SRW11:10 (9.4.1)")]
    public void ExternalAccessesTakeTheirExtraCycles([Values(0, 1, 2, 3)] int wait)
    {
        foreach (var (asm, clocks, bytes) in ExternalAccesses)
        {
            var mega = new ArduinoMegaSimulation();
            mega.WithAsm(asm);
            mega.Cpu.WriteData(0x74, (byte)(0x80 | wait << 2));
            foreach (var p in new[] { 26, 28, 30 }) { mega.Data[p] = 0x00; mega.Data[p + 1] = 0x30; }
            mega.Cpu.WriteData(0x5D, 0x00);
            mega.Cpu.WriteData(0x5E, 0x80);
            var before = mega.Cpu.Cycles;
            mega.RunInstructions(1);
            Assert.That(mega.Cpu.Cycles - before, Is.EqualTo((ulong)(clocks + bytes * (1 + wait))), asm);
        }
    }

    [Test]
    [Description("8.2: \"If the Stack is placed in external SRAM, interrupts, subroutine calls and returns take three clock cycles extra " +
                 "because the three-byte program counter is pushed and popped\": RCALL 4 + 3, ICALL 4 + 3, EICALL 4 + 3, CALL 5 + 3, " +
                 "RET 5 + 3, RETI 5 + 3 with the stack at 0x8000 and no wait states")]
    public void CallsAndReturnsWithTheStackOutsideTakeThreeMore()
    {
        foreach (var (asm, clocks) in new (string, int[])[]
                 {
                     ("rcall s\n nop\n s: ret", [7, 8]),
                     ("ldi r30, 4\n clr r31\n icall\n nop\n reti", [1, 1, 7, 8]),
                     ("ldi r30, 4\n clr r31\n eicall\n nop\n ret", [1, 1, 7, 8]),
                     ("call s\n nop\n s: ret", [8, 8]),
                 })
        {
            var mega = new ArduinoMegaSimulation();
            mega.WithAsm(asm);
            mega.Cpu.WriteData(0x74, 0x80);
            mega.Cpu.WriteData(0x5D, 0x00);
            mega.Cpu.WriteData(0x5E, 0x80);
            var taken = new List<int>();
            foreach (var _ in clocks)
            {
                var before = mega.Cpu.Cycles;
                mega.RunInstructions(1);
                taken.Add((int)(mega.Cpu.Cycles - before));
            }
            Assert.That(taken, Is.EqualTo(clocks), asm);
        }
    }
}
