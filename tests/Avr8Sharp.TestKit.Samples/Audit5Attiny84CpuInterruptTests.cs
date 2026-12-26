using AVR8Sharp.Core;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapters 4 (CPU Core), 9 (Interrupts) and 23 (Instruction Set Summary), on the ATtiny84 preset:
/// every cycle count of those chapters measured by the firmware itself, with Timer/Counter0 running at clk/1 as its clock
/// (TCNT0 at I/O 0x32, data 0x52), and the writes made by OUT and by STS, the reads by IN and by LDS (fifth audit).
/// </summary>
[TestFixture]
public class Audit5Attiny84CpuInterruptTests
{
    static byte R(AvrTestSimulation sim, int reg) => sim.Cpu.Mmio.Data[reg];

    // Timer/Counter0 at clk/1: TCNT0 moves by one every CPU cycle, so the difference of two reads is the cycles between them
    const string Timer0 = "ldi r16, 0x01\nout 0x33, r16\n";

    static int Elapsed(ATtinyX4Simulation sim, int first, int second) => (byte)(R(sim, second) - R(sim, first));

    // ---- Chapter 23: the clocks of each instruction, read by the firmware -------------------------------------------

    // pre: set-up (4 words of it at most where a case jumps to a fixed word); body: between "in r20, TCNT0" and "in r21, TCNT0"
    static IEnumerable<TestCaseData> Instructions()
    {
        TestCaseData C(string body, int clocks, string pre = "") => new TestCaseData(pre, body, clocks).SetName($"{body.Split('\n')[0].Trim()} ({clocks}) {pre.Replace('\n', ' ').Trim()}".Trim());
        foreach (var op in new[] { "add r16, r17", "adc r16, r17", "sub r16, r17", "subi r16, 1", "sbc r16, r17", "sbci r16, 1", "and r16, r17",
                     "andi r16, 1", "or r16, r17", "ori r16, 1", "eor r16, r17", "com r16", "neg r16", "sbr r16, 1", "andi r16, 0xFE ; CBR",
                     "inc r16", "dec r16", "tst r16", "clr r16", "ser r16", "cp r16, r17", "cpc r16, r17", "cpi r16, 1", "lsl r16", "lsr r16",
                     "rol r16", "ror r16", "asr r16", "swap r16", "bset 6", "bclr 6", "bst r16, 1", "bld r16, 1", "sec", "clc", "sen", "cln",
                     "sez", "clz", "sei", "cli", "ses", "cls", "sev", "clv", "set", "clt", "seh", "clh", "mov r16, r17", "movw r18, r16",
                     "ldi r16, 5", "in r16, 0x3F", "out 0x13, r16", "nop", "sleep ; SE clear", "wdr" })
            yield return C(op, 1);
        foreach (var op in new[] { "adiw r24, 1", "sbiw r24, 1", "push r16", "sbi 0x13, 0", "cbi 0x13, 0", "lds r16, 0x100", "sts 0x100, r16",
                     "ld r16, X", "ld r16, X+", "ld r16, -X", "ld r16, Y", "ld r16, Y+", "ld r16, -Y", "ldd r16, Y+5", "ld r16, Z",
                     "ld r16, Z+", "ld r16, -Z", "ldd r16, Z+5", "st X, r16", "st X+, r16", "st -X, r16", "st Y, r16", "st Y+, r16",
                     "st -Y, r16", "std Y+5, r16", "st Z, r16", "st Z+, r16", "st -Z, r16", "std Z+5, r16" })
            yield return C(op, 2, "ldi r26, 0x00\nldi r27, 0x01\nldi r28, 0x10\nldi r29, 0x01\nldi r30, 0x20\nldi r31, 0x01\n");
        yield return C("pop r16", 2, "push r16\n");
        yield return C("rjmp t\nnop\nt:", 2);
        yield return C("rcall t\nt:", 3);
        // Words: ldi, out (Timer0), ldi, ldi, in r20 (4), ijmp/icall (5), in r21 (6)
        yield return C("ijmp", 2, "ldi r30, 6\nldi r31, 0\n");
        yield return C("icall", 3, "ldi r30, 6\nldi r31, 0\n");
        yield return C("lpm", 3, "ldi r30, 0\nldi r31, 0\n");
        yield return C("lpm r16, Z", 3, "ldi r30, 0\nldi r31, 0\n");
        yield return C("lpm r16, Z+", 3, "ldi r30, 0\nldi r31, 0\n");
        // Skips: r16 = r17 = 1 (bit 0 set, bit 1 clear), GPIOR0 = 0x01
        const string skipPre = "ldi r16, 1\nldi r17, 1\nldi r18, 2\nout 0x13, r16\n";
        foreach (var (skip, noSkip) in new[] { ("cpse r16, r17", "cpse r16, r18"), ("sbrc r16, 1", "sbrc r16, 0"), ("sbrs r16, 0", "sbrs r16, 1"),
                     ("sbic 0x13, 1", "sbic 0x13, 0"), ("sbis 0x13, 0", "sbis 0x13, 1") })
        {
            yield return C(noSkip, 1, skipPre);
            yield return C(skip + "\nnop", 2, skipPre);
            yield return C(skip + "\nlds r0, 0x100", 3, skipPre);
        }
        yield return C("breq t\nt:", 2, "sez\n");
        yield return C("breq t\nt:", 1, "clz\n");
        yield return C("brbs 0, t\nt:", 2, "sec\n");
        yield return C("brbc 0, t\nt:", 1, "sec\n");
        yield return C("brcc t\nt:", 2, "clc\n");
        yield return C("brne t\nt:", 1, "sez\n");
        // Not in the summary; measured on ATtinies (docs/compat/index.md): JMP 3, CALL 4, the multiplications no-ops of one clock
        yield return C("jmp t\nt:", 3);
        yield return C("call t\nt:", 4);
        foreach (var op in new[] { "mul r16, r17", "muls r16, r17", "mulsu r16, r17", "fmul r16, r17", "fmuls r16, r17", "fmulsu r16, r17" })
            yield return C(op, 1);
        // DES (0x940B), not in the summary: does nothing in one clock (docs/compat/index.md)
        yield return C(".word 0x940B ; DES", 1);
    }

    [TestCaseSource(nameof(Instructions))]
    [Description("23 Instruction Set Summary, the #Clocks column: ADD ... SER, CP, CPC, CPI, the shifts, BSET, BCLR, BST, BLD, the SEx and CLx, MOV, " +
                 "MOVW, LDI, IN, OUT, NOP, SLEEP, WDR 1; ADIW, SBIW, RJMP, IJMP, every LD, LDD, ST, STD form, LDS, STS, PUSH, POP, SBI, CBI 2; " +
                 "RCALL, ICALL, the three LPM 3; CPSE, SBRC, SBRS, SBIC, SBIS 1/2/3; BRBS, BRBC and the branches 1/2. Measured by the firmware: " +
                 "two reads of TCNT0 at clk/1 around the instruction differ by its clocks and one")]
    public void EachInstructionTakesTheClocksOfTheSummary(string pre, string body, int clocks)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(Timer0 + pre + "in r20, 0x32\n" + body + "\nin r21, 0x32\nbreak");
        sim.RunToBreak();
        Assert.That(Elapsed(sim, 20, 21), Is.EqualTo(clocks + 1));
    }

    [TestCase("ret", TestName = "RET 4")]
    [TestCase("reti", TestName = "RETI 4")]
    [Description("23: RET 4, RETI 4; 4.7.1 \"A return from an interrupt handling routine takes four clock cycles\": TCNT0 read before the return " +
                 "and by the instruction it returns to")]
    public void ReturnsTakeFourClocks(string op)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(Timer0 + $"rcall sub\nin r21, 0x32\nbreak\nsub:\nin r20, 0x32\n{op}");
        sim.RunToBreak();
        Assert.That(Elapsed(sim, 20, 21), Is.EqualTo(4 + 1));
    }

    // ---- 4.7 and 4.7.1: the interrupt response, the return, the instruction after SEI and after RETI ----------------

    // INT0 held low by the host, level mode: requested from the moment GIMSK enables it
    static ATtinyX4Simulation Int0Held(string asm)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(asm);
        sim.PortB.SetPinValue(2, false);
        return sim;
    }

    [TestCase("rjmp isr", "in r21, 0x32", 1 + 1 + 4 + 2 + 1, TestName = "RJMP at the vector, IN: SEI 1, NOP 1, response 4, RJMP 2")]
    [TestCase("rjmp isr", "lds r21, 0x52", 1 + 1 + 4 + 2 + 2, TestName = "RJMP at the vector, LDS reads in its second cycle")]
    [TestCase("jmp isr", "in r21, 0x32", 1 + 1 + 4 + 3 + 1, TestName = "JMP at the vector: \"this jump takes three clock cycles\"")]
    [Description("4.7.1: \"The interrupt execution response for all the enabled AVR interrupts is four clock cycles minimum. After four clock cycles " +
                 "the Program Vector address for the actual interrupt handling routine is executed ... The vector is normally a jump to the interrupt " +
                 "routine, and this jump takes three clock cycles\"; 9.1 the vectors are RJMPs, which Table 23 gives 2 clocks; 4.7 \"the instruction " +
                 "following SEI will be executed before any pending interrupts\". TCNT0 read before SEI and by the routine's first instruction")]
    public void InterruptResponseIsFourClocks(string vector, string first, int elapsed)
    {
        var sim = Int0Held($"rjmp main\n{vector}\n.org 0x10\nisr:\n{first}\nbreak\nmain:\n" + Timer0 +
                           "ldi r16, 0x40\nout 0x3B, r16\nin r20, 0x32\nsei\nnop\nnop\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Pc, Is.LessThan(0x14u), "stopped in the routine");
            Assert.That(Elapsed(sim, 20, 21), Is.EqualTo(elapsed));
        });
    }

    [Test(Description = "4.7: \"the instruction following SEI will be executed before any pending interrupts\": a two-cycle LDS after SEI runs whole " +
                        "before the response (SEI 1, LDS 2, response 4, RJMP 2)")]
    public void TheInstructionAfterSeiRunsWhole()
    {
        var sim = Int0Held("rjmp main\nrjmp isr\nisr:\nin r21, 0x32\nbreak\nmain:\n" + Timer0 +
                           "ldi r16, 0x40\nout 0x3B, r16\nin r20, 0x32\nsei\nlds r22, 0x100\nnop\nbreak");
        sim.RunToBreak();
        Assert.That(Elapsed(sim, 20, 21), Is.EqualTo(1 + 2 + 4 + 2 + 1));
    }

    [TestCase("in r24, 0x32", 4 + 1, TestName = "IN after RETI")]
    [TestCase("lds r24, 0x52", 4 + 2, TestName = "LDS after RETI")]
    [Description("4.7.1: \"A return from an interrupt handling routine takes four clock cycles. During these four clock cycles, the Program Counter " +
                 "(two bytes) is popped back from the Stack, the Stack Pointer is incremented by two, and the I-bit in SREG is set\": TCNT0 read in " +
                 "the routine before RETI and by the instruction it returns to; SP and I read by the firmware after it")]
    public void RetiTakesFourClocks(string after, int elapsed)
    {
        var sim = Int0Held("rjmp main\nrjmp isr\nisr:\nout 0x3B, r1\nin r22, 0x3D\nin r23, 0x32\nreti\nmain:\n" + Timer0 +
                           $"ldi r16, 0x40\nout 0x3B, r16\nsei\nnop\n{after}\nin r25, 0x3D\nin r26, 0x3F\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(Elapsed(sim, 23, 24), Is.EqualTo(elapsed));
            Assert.That(R(sim, 22), Is.EqualTo((0x25F - 2) & 0xFF), "SP in the routine");
            Assert.That(R(sim, 25), Is.EqualTo(0x25F & 0xFF), "SP + 2");
            Assert.That(R(sim, 26) & 0x80, Is.EqualTo(0x80), "I set");
        });
    }

    [Test(Description = "4.7: \"When the AVR exits from an interrupt, it will always return to the main program and execute one more instruction before " +
                        "any pending interrupt is served\": with INT0 held low, the routine (IN 1, ST 2, RETI 4) is entered again after one main " +
                        "instruction, a NOP (1) or an RJMP (2), and the response (4) and the vector's RJMP (2): 14 and 15 cycles between two entries")]
    public void OneInstructionAfterEachReti()
    {
        var sim = Int0Held("rjmp main\nrjmp isr\nisr:\nin r21, 0x32\nst X+, r21\nreti\nmain:\nldi r26, 0x00\nldi r27, 0x01\n" + Timer0 +
                           "ldi r16, 0x40\nout 0x3B, r16\nsei\nloop:\nnop\nrjmp loop");
        sim.RunCycles(300);
        var gaps = Enumerable.Range(0, 8).Select(i => (byte)(sim.Data[0x101 + i] - sim.Data[0x100 + i])).ToArray();
        Assert.That(gaps, Is.EqualTo(new byte[] { 15, 14, 15, 14, 15, 14, 15, 14 }).Or.EqualTo(new byte[] { 14, 15, 14, 15, 14, 15, 14, 15 }));
    }

    // PA0 (PCINT0) an output with PCIE0 and PCMSK0 set; PORTA written in cycle C sets PCIF0 at the start of C + 4 (Figure 9-1)
    static string PinChangeSetUp(string handler) => "rjmp main\nrjmp main\nrjmp isr\nisr:\n" + handler + "\nmain:\nldi r16, 0x01\nout 0x12, r16\n" +
                                                    "out 0x1A, r16\nldi r17, 0x10\nout 0x3B, r17\nsei\n";

    [TestCase(3, false, TestName = "CLI in C + 3, PCIF0 lands with CLI's own clear: no interrupt")]
    [TestCase(4, true, TestName = "CLI in C + 4, PCIF0 in place from the start of its cycle: served before the CLI")]
    [Description("4.7: \"When using the CLI instruction to disable interrupts, the interrupts will be immediately disabled. No interrupt will be " +
                 "executed after the CLI instruction, even if it occurs simultaneously with the CLI instruction\". OUT PORTA in cycle C, PCIF0 at the " +
                 "start of C + 4 (Figure 9-1). The second case is the emulator's reading: a request in place before the CLI's cycle is served " +
                 "before the CLI runs, which the sentence does not forbid")]
    public void CliStopsARequestThatComesWithIt(int cliAt, bool served)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(PinChangeSetUp("inc r20\nreti") + "out 0x1B, r16\n" + string.Concat(Enumerable.Repeat("nop\n", cliAt - 1)) +
                    "cli\nnop\nnop\nnop\nin r21, 0x3A\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 20), Is.EqualTo(served ? 1 : 0), "PCINT0 routine entries");
            Assert.That(R(sim, 21) & 0x10, Is.EqualTo(served ? 0 : 0x10), "PCIF0 after the CLI");
        });
    }

    [Test(Description = "4.7.1: \"If an interrupt occurs during execution of a multi-cycle instruction, this instruction is completed before the interrupt " +
                        "is served\": PCIF0 falls due in the first cycle of a three-cycle LPM (OUT PORTA in C, LPM in C + 3 to C + 5): the routine's " +
                        "TCNT0 shows the LPM completed, then the response (4) and the RJMP (2)")]
    public void AMultiCycleInstructionCompletesFirst()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(PinChangeSetUp("in r21, 0x32\nbreak") + Timer0 + "ldi r30, 0\nldi r31, 0\nin r20, 0x32\nout 0x1B, r16\nnop\nnop\nlpm\nlpm\nbreak");
        sim.RunToBreak();
        // IN at X, OUT X + 1, NOPs X + 2 and X + 3, LPM X + 4 to X + 6 (PCIF0 at X + 5), response X + 7 to X + 10, RJMP, IN at X + 13
        Assert.That(Elapsed(sim, 20, 21), Is.EqualTo(13));
    }

    [Test(Description = "4.7.1: \"After four clock cycles the Program Vector address for the actual interrupt handling routine is executed\"; the clock " +
                        "events due during those four cycles are served before the routine's first instruction: OUT PORTB in cycle C drives PB2 low, " +
                        "INT0 in level mode is requested at once (9.2.1, detected asynchronously) and entered after the OUT, and the first instruction, " +
                        "at the vector itself in C + 5, reads PCIF1 (PB2 is PCINT10), which Figure 9-1 sets at the start of C + 4")]
    public void AFlagDueDuringTheEntryIsSeenByTheFirstInstruction()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("rjmp main\nin r20, 0x3A\nbreak\nmain:\nldi r16, 0x04\nout 0x20, r16\nout 0x17, r16\nout 0x18, r16\nldi r16, 0x40\nout 0x3B, r16\n" +
                    "sei\nnop\nnop\nnop\nnop\nnop\nldi r16, 0\nout 0x18, r16\nnop\nnop\nnop\nnop\nnop\nnop\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Pc, Is.EqualTo(2u), "stopped at the vector's BREAK");
            Assert.That(R(sim, 20) & 0x20, Is.EqualTo(0x20), "PCIF1 seen by the vector's first instruction");
        });
    }

    // ---- 4.7.1 and 7.1: the response from a sleep, exact ----------------------------------------------------------------

    // The cycles from a low level on INT0, set by the host between two instructions, to the routine's first instruction
    static ulong ResponseFrom(byte mcucr, byte lowFuse)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = lowFuse;
        sim.WithAsm("rjmp main\nrjmp isr\nisr:\nnop\nbreak\nmain:\nldi r16, 0x40\nout 0x3B, r16\n" + $"ldi r16, 0x{mcucr:X2}\nout 0x35, r16\nsei\n" +
                    (mcucr != 0 ? "sleep\n" : "") + string.Concat(Enumerable.Repeat("nop\n", 200)) + "break");
        sim.PortB.SetPinValue(2, true);
        sim.RunInstructions(6 + (mcucr != 0 ? 1 : 0) + 20);
        Assert.That(sim.Cpu.IsSleeping, Is.EqualTo(mcucr != 0), "asleep, or running NOPs");
        Assert.That(sim.Cpu.Pc, Is.Not.EqualTo(2u));
        var request = sim.Cpu.Cycles;
        sim.PortB.SetPinValue(2, false);
        sim.RunUntil(s => s.Cpu.Pc == 2, 100_000);
        return sim.Cpu.Cycles - request;
    }

    [TestCase((byte)0x20, (byte)0xE2, 0UL, TestName = "Idle: four more")]
    [TestCase((byte)0x38, (byte)0xE2, 6UL, TestName = "Standby: six CK and four more")]
    [TestCase((byte)0x30, (byte)0xE2, 6UL, TestName = "Power-down, calibrated RC oscillator: six CK and four more")]
    [TestCase((byte)0x30, (byte)0xF9, 16384UL, TestName = "Power-down, crystal with CKSEL0 = 1 and SUT = 11: 16K CK and four more")]
    [Description("4.7.1: \"If an interrupt occurs when the MCU is in sleep mode, the interrupt execution response time is increased by four clock " +
                 "cycles. This increase comes in addition to the start-up time from the selected sleep mode\": the same request (INT0 low) costs " +
                 "exactly the start-up time and four cycles more asleep than during a run of NOPs. The start-up times are those of the clock " +
                 "source, chapter 6, and are only the offset here")]
    public void SleepAddsFourCyclesAndTheStartUpTimeExactly(byte mcucr, byte lowFuse, ulong startUp)
    {
        var awake = ResponseFrom(0, lowFuse);
        var asleep = ResponseFrom(mcucr, lowFuse);
        Assert.Multiple(() =>
        {
            Assert.That(awake, Is.EqualTo(1UL + 4 + 2), "awake: the NOP, the response, the RJMP");
            Assert.That(asleep - awake, Is.EqualTo(startUp + 4));
        });
    }

    [Test(Description = "4.7.1: the four extra cycles from idle, read by the firmware: Timer/Counter0 runs in idle, its compare match A requests the " +
                        "same interrupt at the same count whether the CPU runs NOPs or sleeps, and the routine's TCNT0 is four higher asleep")]
    public void IdleWakeUpReadByTheFirmwareIsFourCyclesLonger()
    {
        byte Run(bool sleep)
        {
            var sim = ATtinyX4Simulation.ATtiny84();
            sim.WithAsm("rjmp main\n.org 0x12\nrjmp isr\nisr:\nin r21, 0x32\nbreak\nmain:\nldi r16, 100\nout 0x36, r16\nldi r16, 0x02\nout 0x39, r16\n" +
                        "ldi r16, 0x20\nout 0x35, r16\nsei\n" + Timer0 + (sleep ? "sleep\n" : "") + string.Concat(Enumerable.Repeat("nop\n", 200)) + "break");
            sim.RunToBreak();
            Assert.That(sim.Cpu.Pc, Is.LessThan(0x0Du), "in the routine");
            return R(sim, 21);
        }
        Assert.That(Run(true) - Run(false), Is.EqualTo(4));
    }

    // ---- 9.2.2 Figure 9-1: PCIF two clocks after pin_sync, with OUT and STS, IN and LDS ---------------------------------

    // The write of PORTA lands in cycle C whichever instruction makes it; the read samples in cycle C + k
    static int ReadAfterWrite(bool sts, bool lds, int k, int io)
    {
        var write = sts ? "sts 0x3B, r16" : "out 0x1B, r16";
        var read = lds ? $"lds r20, 0x{io + 0x20:X2}" : $"in r20, 0x{io:X2}";
        var nops = k - 1 - (lds ? 1 : 0);
        Assert.That(nops, Is.GreaterThanOrEqualTo(0));
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("ldi r16, 0x01\nout 0x12, r16\nout 0x1A, r16\n" + write + "\n" + string.Concat(Enumerable.Repeat("nop\n", nops)) + read + "\nbreak");
        sim.RunToBreak();
        return R(sim, 20);
    }

    [TestCase(false, false), TestCase(false, true), TestCase(true, false), TestCase(true, true)]
    [Description("9.2.2 Figure 9-1: pin_sync (what PINx reads) rises one clock after the pin, pcint_setflag one after that, PCIF one after that: " +
                 "PORTA0 written in cycle C (OUT, or the second cycle of STS), PCMSK0 bit 0 set, PCIE0 clear. PINA0 reads 0 in C + 1 and 1 from " +
                 "C + 2 (Figure 10-4); PCIF0 reads 0 in C + 3 and 1 in C + 4 and C + 5, by IN or by LDS, whose read is in its second cycle")]
    public void PinChangeFlagTwoClocksAfterPinSync(bool sts, bool lds)
    {
        Assert.Multiple(() =>
        {
            if (!lds) Assert.That(ReadAfterWrite(sts, lds, 1, 0x19) & 1, Is.Zero, "PINA0 in C + 1");
            Assert.That(ReadAfterWrite(sts, lds, 2, 0x19) & 1, Is.EqualTo(1), "PINA0 in C + 2");
            Assert.That(ReadAfterWrite(sts, lds, 3, 0x19) & 1, Is.EqualTo(1), "PINA0 in C + 3");
            Assert.That(ReadAfterWrite(sts, lds, 3, 0x3A) & 0x10, Is.Zero, "PCIF0 in C + 3");
            Assert.That(ReadAfterWrite(sts, lds, 4, 0x3A) & 0x10, Is.EqualTo(0x10), "PCIF0 in C + 4");
            Assert.That(ReadAfterWrite(sts, lds, 5, 0x3A) & 0x10, Is.EqualTo(0x10), "PCIF0 in C + 5");
        });
    }

    [Test(Description = "9.2.2 Figure 9-1, an external pin: a level the outside world gives the pin at the start of cycle T reads in PINx from " +
                        "T + 1 (10.2.4, \"delayed between ½ and 1½ system clock period\", one here) and PCIF two clocks after pin_sync, from T + 3. " +
                        "The firmware reads PINA in T and T + 1 and GIFR in T + 2, T + 3 and T + 4")]
    public void PinChangeFlagFromAnExternalLevel()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("ldi r16, 0x01\nout 0x12, r16\nnop\nnop\nin r17, 0x19\nin r18, 0x19\nin r19, 0x3A\nin r20, 0x3A\nin r21, 0x3A\nbreak");
        sim.RunInstructions(4);
        sim.PortA.SetPinValue(0, true, sim.Cpu.Cycles);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 17) & 1, Is.Zero, "PINA0 in T");
            Assert.That(R(sim, 18) & 1, Is.EqualTo(1), "PINA0 in T + 1");
            Assert.That(R(sim, 19) & 0x10, Is.Zero, "PCIF0 in T + 2");
            Assert.That(R(sim, 20) & 0x10, Is.EqualTo(0x10), "PCIF0 in T + 3");
            Assert.That(R(sim, 21) & 0x10, Is.EqualTo(0x10), "PCIF0 in T + 4");
        });
    }

    // ---- 9.3.1: INT0 pulses and levels made by the firmware --------------------------------------------------------------

    [TestCase(1, false), TestCase(2, false), TestCase(3, false), TestCase(1, true), TestCase(2, true), TestCase(3, true)]
    [Description("9.3.1: \"If edge or toggle interrupt is selected, pulses that last longer than one clock period will generate an interrupt\": " +
                 "PB2 an output, a high pulse of two cycles made by OUT (or STS) then OUT, in any change, falling and rising mode, sets INTF0")]
    public void FirmwarePulseOfTwoClocksSetsIntf0(int isc, bool sts)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm($"ldi r16, {isc}\nout 0x35, r16\nldi r16, 0x04\nout 0x17, r16\nldi r17, 0\nnop\nnop\nnop\n" +
                    (sts ? "sts 0x38, r16\n" : "out 0x18, r16\n") + "nop\nout 0x18, r17\nnop\nnop\nnop\nnop\nin r20, 0x3A\nbreak");
        sim.RunToBreak();
        Assert.That(R(sim, 20) & 0x40, Is.EqualTo(0x40));
    }

    [TestCase(false), TestCase(true)]
    [Description("9.3.1: \"If low level interrupt is selected, the low level must be held until the completion of the currently executing " +
                 "instruction to generate an interrupt\"; 9.2: the interrupt triggers even when INT0 is an output. PB2 low for the whole of a NOP, " +
                 "driven by OUT (or STS) and released by OUT: the routine runs, once")]
    public void LowLevelHeldThroughAnInstructionInterrupts(bool sts)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("rjmp main\nrjmp isr\nisr:\ninc r20\nreti\nmain:\nldi r16, 0x04\nout 0x17, r16\nout 0x18, r16\nldi r17, 0\nldi r18, 0x40\n" +
                    "out 0x3B, r18\nsei\nnop\n" + (sts ? "sts 0x38, r17\n" : "out 0x18, r17\n") + "nop\nout 0x18, r16\nnop\nnop\nnop\nnop\nbreak");
        sim.RunToBreak();
        Assert.That(R(sim, 20), Is.GreaterThanOrEqualTo(1));
    }

    // ---- Lines the earlier ledgers had none for ------------------------------------------------------------------------

    [Test(Description = "4.7: \"The second type of interrupts will trigger as long as the interrupt condition is present ... If the interrupt condition " +
                        "disappears before the interrupt is enabled, the interrupt will not be triggered\": INT0 in level mode, GIMSK set and I clear, " +
                        "PB2 (an output) low for two cycles then high again before SEI: the routine never runs")]
    public void ALevelGoneBeforeTheEnableTriggersNothing()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("rjmp main\nrjmp isr\nisr:\ninc r20\nreti\nmain:\nldi r16, 0x04\nout 0x17, r16\nout 0x18, r16\nldi r17, 0\nldi r18, 0x40\n" +
                    "out 0x3B, r18\nout 0x18, r17\nnop\nout 0x18, r16\nnop\nnop\nsei\nnop\nnop\nnop\nnop\nbreak");
        sim.RunToBreak();
        Assert.That(R(sim, 20), Is.Zero);
    }

    [Test(Description = "4.4: \"Two 8-bit output operands and one 16-bit result input ... One 16-bit output operand and one 16-bit result input\"; 23: " +
                        "ADIW \"Rdh:Rdl <- Rdh:Rdl + K\" and SBIW, flags Z,C,N,V,S; MOVW \"Rd+1:Rd <- Rr+1:Rr\". The firmware reads the words and SREG")]
    public void WordInstructionsWriteSixteenBitResults()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("ldi r24, 0xFF\nldi r25, 0x7F\nadiw r24, 1\nin r2, 0x3F\nmovw r16, r24\nldi r26, 0\nldi r27, 0\nsbiw r26, 1\nin r3, 0x3F\n" +
                    "ldi r28, 0xFF\nldi r29, 0xFF\nadiw r28, 1\nin r4, 0x3F\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 24) | R(sim, 25) << 8, Is.EqualTo(0x8000), "ADIW 0x7FFF + 1");
            Assert.That(R(sim, 2), Is.EqualTo(0x0C), "V and N, S = N xor V = 0");
            Assert.That(R(sim, 16) | R(sim, 17) << 8, Is.EqualTo(0x8000), "MOVW copied the word");
            Assert.That(R(sim, 26) | R(sim, 27) << 8, Is.EqualTo(0xFFFF), "SBIW 0 - 1");
            Assert.That(R(sim, 3), Is.EqualTo(0x15), "S, N and C");
            Assert.That(R(sim, 28) | R(sim, 29) << 8, Is.Zero, "ADIW 0xFFFF + 1");
            Assert.That(R(sim, 4), Is.EqualTo(0x03), "Z and C");
        });
    }
}
