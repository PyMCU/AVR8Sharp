using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) chapters 4 (CPU Core), 5 (Memories) and 21 (Instruction Set Summary) on the ATtiny13 preset, for the
/// statements whose earlier tests ran on a default ATmega CPU: the summary's cycle counts row by row, the ALU flags, the
/// addressing modes on the 64-byte RAM, the interrupt response of 4.7, and the EEPROM of 5.3 and 5.5.
/// </summary>
[TestFixture]
public class Attiny13InstructionSetAndMemoryAuditTests
{
    const ushort GIMSK = 0x5B, GIFR = 0x5A, MCUCR = 0x55, ACSR = 0x28, EECR = 0x3C, EEDR = 0x3D, EEARL = 0x3E;

    // Executes one instruction at a time; returns (pc before, cycles taken) per step until BREAK, or until the PC reaches `until`
    static List<(uint Pc, ulong Cycles)> Trace(ATtiny13Simulation sim, uint until = uint.MaxValue, int max = 1000)
    {
        var steps = new List<(uint, ulong)>();
        while (steps.Count < max && sim.Cpu.ProgramMemory[sim.Cpu.Pc] != 0x9598 && sim.Cpu.Pc != until)
        {
            var pc = sim.Cpu.Pc;
            var c = sim.Cpu.Cycles;
            sim.RunInstructions(1);
            steps.Add((pc, sim.Cpu.Cycles - c));
        }
        return steps;
    }

    // ── 21 Instruction Set Summary ──────────────────────────────────────────

    // Each row: an instruction and its clocks from the summary; 0 marks an instruction the skip before it jumps over
    static readonly (string Asm, int Cycles)[] Rows =
    [
        ("ldi r16, 0x0F", 1), ("ldi r17, 0x01", 1),
        ("add r16, r17", 1), ("adc r16, r17", 1), ("sub r16, r17", 1), ("subi r16, 1", 1), ("sbc r16, r17", 1),
        ("sbci r16, 1", 1), ("and r16, r17", 1), ("andi r16, 0xFF", 1), ("or r16, r17", 1), ("ori r16, 0x10", 1),
        ("eor r16, r17", 1), ("com r16", 1), ("neg r16", 1), ("sbr r16, 0x01", 1),
        ("andi r16, 0xFE", 1),                                   // CBR r16, 0x01 is this ANDI
        ("inc r16", 1), ("dec r16", 1), ("tst r16", 1), ("clr r16", 1), ("ser r16", 1),
        ("ldi r24, 0", 1), ("ldi r25, 0", 1), ("adiw r24, 1", 2), ("sbiw r24, 1", 2),
        ("cp r16, r17", 1), ("cpc r16, r17", 1), ("cpi r16, 3", 1),
        ("rjmp l1", 2), ("l1:", -1),
        ("mov r0, r17", 1), ("mov r1, r17", 1), ("mov r2, r16", 1),
        ("cpse r0, r2", 1),                                      // not equal: no skip
        ("cpse r0, r1", 2), ("nop", 0),                          // skips a one-word instruction
        ("cpse r0, r1", 3), ("lds r3, 0x60", 0),                 // skips a two-word instruction
        ("sbrc r17, 1", 2), ("nop", 0), ("sbrc r17, 0", 1),
        ("sbrs r17, 0", 3), ("sts 0x60, r3", 0), ("sbrs r17, 1", 1),
        ("sbic 0x16, 0", 2), ("nop", 0), ("sbis 0x16, 0", 1),   // PINB0 reads 0
        ("out 0x1D, r17", 1),                                    // EEDR0 = 1
        ("sbis 0x1D, 0", 3), ("lds r3, 0x60", 0), ("sbic 0x1D, 0", 1),
        ("sez", 1), ("breq b1", 2), ("b1:", -1), ("brne b2", 1), ("b2:", -1),
        ("brbs 1, b3", 2), ("b3:", -1), ("brbc 1, b4", 1), ("b4:", -1),
        ("sbi 0x17, 0", 2), ("cbi 0x17, 0", 2),
        ("lsl r16", 1), ("lsr r16", 1), ("rol r16", 1), ("ror r16", 1), ("asr r16", 1), ("swap r16", 1),
        ("bset 0", 1), ("bclr 0", 1), ("bst r17, 0", 1), ("bld r18, 2", 1),
        ("sec", 1), ("clc", 1), ("sen", 1), ("cln", 1), ("sez", 1), ("clz", 1), ("ses", 1), ("cls", 1),
        ("sev", 1), ("clv", 1), ("set", 1), ("clt", 1), ("seh", 1), ("clh", 1), ("cli", 1),
        ("movw r18, r16", 1),
        ("ldi r26, 0x60", 1), ("ldi r27, 0", 1), ("ldi r28, 0x60", 1), ("ldi r29, 0", 1), ("ldi r30, 0x60", 1), ("ldi r31, 0", 1),
        ("ld r4, X", 2), ("ld r4, X+", 2), ("ld r4, -X", 2), ("ld r4, Y", 2), ("ld r4, Y+", 2), ("ld r4, -Y", 2),
        ("ld r4, Z", 2), ("ld r4, Z+", 2), ("ld r4, -Z", 2), ("ldd r4, Y+63", 2), ("ldd r4, Z+63", 2), ("lds r4, 0x9F", 2),
        ("st X, r4", 2), ("st X+, r4", 2), ("st -X, r4", 2), ("st Y, r4", 2), ("st Y+, r4", 2), ("st -Y, r4", 2),
        ("st Z, r4", 2), ("st Z+, r4", 2), ("st -Z, r4", 2), ("std Y+63, r4", 2), ("std Z+63, r4", 2), ("sts 0x9F, r4", 2),
        ("ldi r30, 0", 1), ("lpm", 3), ("lpm r5, Z", 3), ("lpm r5, Z+", 3),
        ("in r6, 0x3F", 1), ("out 0x1D, r6", 1), ("push r6", 2), ("pop r7", 2),
        ("nop", 1), ("sleep", 1), ("wdr", 1),
    ];

    [Test(Description = "21 Instruction Set Summary, row by row on the preset: the arithmetic and logic rows 1 clock but ADIW, SBIW 2; RJMP 2; " +
                        "CPSE, SBRC, SBRS, SBIC, SBIS 1/2/3 (no skip, skip of one word, skip of two); CP, CPC, CPI 1; BRBS, BRBC and their " +
                        "aliases 1/2; SBI, CBI 2; the shifts, SWAP, BSET, BCLR, BST, BLD and the flag instructions 1; MOV, MOVW, LDI 1; LD, " +
                        "LDD, LDS 2; ST, STD, STS 2; LPM 3; IN, OUT 1; PUSH, POP 2; NOP, SLEEP, WDR 1. 5.2.1: \"The internal data SRAM " +
                        "access is performed in two clkCPU cycles\"")]
    public void EveryRowTakesItsClocks()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(string.Join("\n", Rows.Select(r => r.Asm)) + "\nbreak");
        var steps = Trace(sim);
        var expected = Rows.Where(r => r.Cycles > 0).Select(r => (ulong)r.Cycles).ToList();
        Assert.That(steps.Select(s => s.Cycles).ToList(), Is.EqualTo(expected), "one step per executed row, each with its clocks");
    }

    [Test(Description = "4.1/4.3.1: \"After an arithmetic operation, the Status Register is updated to reflect information about the result\": " +
                        "H, S = N xor V, V, N, Z, C as the summary lists them, on the preset (ADD, SUB, CPC, ASR, NEG, COM, LSR, ROR, INC, ADIW)")]
    public void ArithmeticUpdatesTheFlags()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                ldi r17, 1
                ldi r16, 0x0F
                out 0x3F, r2
                add r16, r17        ; 0x10: H
                in r3, 0x3F
                ldi r16, 0x7F
                out 0x3F, r2
                add r16, r17        ; 0x80: H V N
                in r4, 0x3F
                ldi r16, 0
                out 0x3F, r2
                sub r16, r17        ; 0xFF: H S N C
                in r5, 0x3F
                ldi r16, 1
                ldi r18, 0
                out 0x3F, r2
                cp r16, r18
                ldi r16, 0
                cpc r16, r18        ; 0 with Z clear before: Z stays clear
                in r6, 0x3F
                ldi r16, 0x81
                out 0x3F, r2
                asr r16             ; 0xC0: S N C
                in r7, 0x3F
                ldi r16, 0x80
                out 0x3F, r2
                neg r16             ; 0x80: V N C
                in r8, 0x3F
                ldi r16, 0
                out 0x3F, r2
                com r16             ; 0xFF: S N C
                in r9, 0x3F
                ldi r16, 1
                out 0x3F, r2
                lsr r16             ; 0: S V Z C
                in r10, 0x3F
                out 0x3F, r2
                sec
                ldi r16, 0
                ror r16             ; 0x80: V N
                in r11, 0x3F
                ldi r16, 0x7F
                out 0x3F, r2
                inc r16             ; 0x80: V N
                in r12, 0x3F
                ldi r24, 0xFF
                ldi r25, 0xFF
                out 0x3F, r2
                adiw r24, 1         ; 0: Z C
                in r13, 0x3F
                break");
        sim.RunToBreak();
        var d = sim.Data;
        Assert.Multiple(() =>
        {
            Assert.That(d[3], Is.EqualTo(0x20), "ADD 0x0F + 1");
            Assert.That(d[4], Is.EqualTo(0x2C), "ADD 0x7F + 1");
            Assert.That(d[5], Is.EqualTo(0x35), "SUB 0 - 1");
            Assert.That(d[6], Is.EqualTo(0x00), "CPC keeps Z clear");
            Assert.That(d[7], Is.EqualTo(0x15), "ASR 0x81");
            Assert.That(d[8], Is.EqualTo(0x0D), "NEG 0x80");
            Assert.That(d[9], Is.EqualTo(0x15), "COM 0");
            Assert.That(d[10], Is.EqualTo(0x1B), "LSR 1");
            Assert.That(d[11], Is.EqualTo(0x0C), "ROR with carry");
            Assert.That(d[12], Is.EqualTo(0x0C), "INC 0x7F");
            Assert.That(d[13], Is.EqualTo(0x03), "ADIW 0xFFFF + 1");
        });
    }

    [Test(Description = "4.4: \"each register is also assigned a data memory address, mapping them directly into the first 32 locations of the " +
                        "user Data Space ... the X-, Y- and Z-pointer registers can be set to index any register in the file\"; 5.2: \"The direct " +
                        "addressing reaches the entire data space\", \"The Indirect with Displacement mode reaches 63 address locations from the base " +
                        "address given by the Y- or Z-register\"; pre-decrement and post-increment update the pointer; RAM 0x60-0x9F (Figure 5-2)")]
    public void PointersReachRegistersAndTheWholeRam()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                ldi r17, 0x5A
                ldi r26, 17
                ldi r27, 0
                ld r8, X            ; register r17 through X
                ldi r28, 0x60
                ldi r29, 0
                std Y+63, r17       ; 0x9F, the last byte of RAM
                lds r9, 0x9F
                ldi r30, 0x9F
                ldi r31, 0
                ld r10, Z+          ; Z becomes 0xA0
                mov r11, r30
                ld r12, -Z          ; back to 0x9F
                mov r13, r30
                ldi r16, 0x77
                sts 0x60, r16
                ldd r14, Y+0
                break");
        sim.RunToBreak();
        var d = sim.Data;
        Assert.Multiple(() =>
        {
            Assert.That(d[8], Is.EqualTo(0x5A), "LD X from address 17 reads r17");
            Assert.That(d[9], Is.EqualTo(0x5A), "STD Y+63 reaches 0x9F, LDS reads it");
            Assert.That(d[10], Is.EqualTo(0x5A));
            Assert.That(d[11], Is.EqualTo(0xA0), "post-increment");
            Assert.That(d[12], Is.EqualTo(0x5A));
            Assert.That(d[13], Is.EqualTo(0x9F), "pre-decrement");
            Assert.That(d[14], Is.EqualTo(0x77), "first byte of RAM, 0x60");
        });
    }

    // ── 4.7 Reset and Interrupt Handling ────────────────────────────────────

    // EE_RDY is vector 5, word 0x0004 (Table 9-1): with EERIE set and no write in progress it requests all the time (5.5.3)
    const string EeReadyVectors = @"
            rjmp main
            nop
            nop
            nop
            rjmp ee
        ";

    [Test(Description = "4.7.1: \"The interrupt execution response for all the enabled AVR interrupts is four clock cycles minimum. After four clock " +
                        "cycles the Program Vector address for the actual interrupt handling routine is executed. During this four clock cycle " +
                        "period, the Program Counter is pushed onto the Stack.\"")]
    public void InterruptResponseTakesFourCycles()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(EeReadyVectors + @"
            main:
                ldi r16, 0x08
                sei
                out 0x1C, r16       ; EERIE
            loop:
                nop
                rjmp loop
            ee:
                break");
        // The step that ends at the vector runs the OUT (one clock) and the response
        var last = Trace(sim, until: 4)[^1];
        var sp = sim.Data[0x5D];
        var returnAddress = (uint)(sim.Data[sp + 1] << 8 | sim.Data[sp + 2]);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Pc, Is.EqualTo(4u), "in the EE_RDY vector");
            Assert.That(last.Cycles, Is.EqualTo(1UL + 4), "the OUT, then four cycles to the vector");
            Assert.That(returnAddress, Is.EqualTo(last.Pc + 1), "the address of the next instruction pushed");
            Assert.That(sp, Is.EqualTo(0x9F - 2), "two bytes of PC");
        });
    }

    [TestCase(0xFC), TestCase(0xFD), TestCase(0xFE)]
    [Description("4.7.1: \"If an interrupt occurs during execution of a multi-cycle instruction, this instruction is completed before the interrupt " +
                 "is served\": a TIM0_OVF raised during an LPM (3 clocks) enters its vector four cycles after the end of the LPM")]
    public void MultiCycleInstructionCompletesFirst(int tcnt)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm($@"
                rjmp main
                nop
                nop
                rjmp ovf
            main:
                ldi r16, {tcnt}
                out 0x32, r16       ; TCNT0
                ldi r16, 0x02
                out 0x39, r16       ; TIMSK0: TOIE0
                sei
                ldi r16, 0x01
                out 0x33, r16       ; TCCR0B: clk/1
                {string.Concat(Enumerable.Repeat("lpm\n", 40))}
            ovf:
                break");
        // The step that ends at the vector runs an LPM to its end and the response
        var last = Trace(sim, until: 3)[^1];
        var sp = sim.Data[0x5D];
        var returnAddress = (uint)(sim.Data[sp + 1] << 8 | sim.Data[sp + 2]);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Pc, Is.EqualTo(3u), "in the TIM0_OVF vector");
            Assert.That(sim.Cpu.ProgramMemory[last.Pc], Is.EqualTo(0x95C8), "the interrupted instruction is an LPM");
            Assert.That(last.Cycles, Is.EqualTo(3UL + 4), "the LPM's three clocks, then four of response");
            Assert.That(returnAddress, Is.EqualTo(last.Pc + 1), "return to the instruction after the LPM");
        });
    }

    [Test(Description = "4.7: \"When the AVR exits from an interrupt, it will always return to the main program and execute one more instruction " +
                        "before any pending interrupt is served\" (EE_RDY, a constant interrupt, 5.5.3)")]
    public void OneMainInstructionAfterEachReti()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(EeReadyVectors + @"
            main:
                ldi r16, 0x08
                out 0x1C, r16       ; EERIE
                sei
                " + string.Concat(Enumerable.Repeat("inc r20\n", 30)) + @"
                break
            ee:
                inc r21
                reti");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo(30));
            Assert.That(sim.Data[21], Is.InRange(30, 31), "one interrupt between every two main instructions");
        });
    }

    [Test(Description = "4.7: \"When using the SEI instruction to enable interrupts, the instruction following SEI will be executed before any " +
                        "pending interrupts\", and the example \"sei ; set Global Interrupt Enable / sleep ; enter sleep, waiting for interrupt / " +
                        "; note: will enter sleep before any pending interrupt(s)\"")]
    public void TheInstructionAfterSeiRunsFirst()
    {
        var plain = new ATtiny13Simulation();
        plain.WithAsm(EeReadyVectors + @"
            main:
                ldi r16, 0x08
                out 0x1C, r16       ; EERIE: pending, I clear
                sei
                ldi r22, 1
                ldi r22, 2
                break
            ee:
                mov r23, r22
                out 0x1C, r1        ; EERIE off
                reti");
        plain.RunToBreak();

        var sleeping = new ATtiny13Simulation();
        var slept = 0;
        sleeping.Cpu.OnSleep += _ => slept++;
        sleeping.WithAsm(EeReadyVectors + @"
            main:
                ldi r16, 0x20
                out 0x35, r16       ; MCUCR: SE, idle
                ldi r16, 0x08
                out 0x1C, r16       ; EERIE: pending, I clear
                sei
                sleep
                ldi r24, 7
                break
            ee:
                inc r23
                out 0x1C, r1
                reti");
        sleeping.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(plain.Data[23], Is.EqualTo(1), "LDI after SEI ran before the interrupt");
            Assert.That(slept, Is.EqualTo(1), "the SLEEP after SEI is executed");
            Assert.That(sleeping.Data[23], Is.EqualTo(1), "the interrupt then wakes the CPU");
            Assert.That(sleeping.Data[24], Is.EqualTo(7));
        });
    }

    [Test(Description = "4.7: \"If one or more interrupt conditions occur while the corresponding interrupt enable bit is cleared, the " +
                        "corresponding Interrupt Flag(s) will be set and remembered until the interrupt enable bit is set\" (INTF0); \"the " +
                        "second type of interrupts will trigger as long as the interrupt condition is present. These interrupts do not " +
                        "necessarily have Interrupt Flags. If the interrupt condition disappears before the interrupt is enabled, the " +
                        "interrupt will not be triggered\" (INT0 low level)")]
    [TestCase(0x03, true, TestName = "Int0EdgeFlagIsRememberedUntilEnabled")]
    [TestCase(0x00, false, TestName = "Int0LowLevelGoneBeforeEnableTriggersNothing")]
    public void FlagRememberedLevelNot(int isc, bool served)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm($@"
                rjmp main
                rjmp int0
            main:
                ldi r16, {isc}
                out 0x35, r16       ; MCUCR: ISC01:00
                sei
            loop:
                rjmp loop
            int0:
                inc r20
                reti");
        sim.PortB.SetPinValue(1, isc == 0);       // low level mode: start high
        sim.RunCycles(20);
        sim.PortB.SetPinValue(1, isc != 0);       // a rising edge, or a low level
        sim.RunCycles(20);
        if (isc == 0) sim.PortB.SetPinValue(1, true);   // the level goes away
        sim.RunCycles(20);
        var whileMasked = sim.Data[20];
        sim.Cpu.WriteData(GIMSK, 0x40);
        sim.RunCycles(50);
        Assert.Multiple(() =>
        {
            Assert.That(whileMasked, Is.Zero, "nothing while INT0 is masked");
            Assert.That(sim.Data[20], Is.EqualTo(served ? 1 : 0));
        });
    }

    [Test(Description = "4.7.1: \"If an interrupt occurs when the MCU is in sleep mode, the interrupt execution response time is increased by four " +
                        "clock cycles. This increase comes in addition to the start-up time from the selected sleep mode\": INT0 low level " +
                        "wakes power-down; 6 CK of start-up (Table 6-5, the preset's fuses), four of halt, four of response")]
    public void WakeUpAddsFourCyclesToTheStartUp()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                rjmp main
                rjmp int0
            main:
                ldi r16, 0x40
                out 0x3B, r16       ; GIMSK: INT0, low level
                ldi r16, 0x30
                out 0x35, r16       ; MCUCR: SE, power-down
                sei
                sleep
                break
            int0:
                break");
        sim.PortB.SetPinValue(1, true);
        sim.RunCycles(100);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        var raisedAt = sim.Cpu.Cycles;
        sim.PortB.SetPinValue(1, false);
        sim.RunUntil(s => s.Cpu.Pc == 1, 1000);
        // one cycle in which the level is seen, as in T/SleepTests WakeUp_AddsTheStartUpTimeOfTheMode
        Assert.That(sim.Cpu.Cycles - raisedAt, Is.EqualTo(1UL + 6 + 4 + 4));
    }

    // ── 5.3 and 5.5 EEPROM ──────────────────────────────────────────────────

    [Test(Description = "5.3.1: \"When the EEPROM is read, the CPU is halted for four clock cycles before the next instruction is executed. When the " +
                        "EEPROM is written, the CPU is halted for two clock cycles before the next instruction is executed.\" (5.5.3 EERE and " +
                        "EEPE say the same): OUT of EERE takes 1 + 4, OUT of EEPE 1 + 2")]
    public void ReadHaltsFourAndWriteTwo()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                ldi r16, 0x01
                ldi r17, 0x04
                ldi r18, 0x02
                out 0x1E, r16
                out 0x1C, r16       ; EERE
                out 0x1C, r17       ; EEMPE
                out 0x1C, r18       ; EEPE
                nop
                break");
        var steps = Trace(sim);
        Assert.That(steps.Select(s => s.Cycles), Is.EqualTo(new ulong[] { 1, 1, 1, 1, 5, 1, 3, 1 }));
    }

    static long EepeTime(ATtiny13Simulation sim)
    {
        sim.RunUntil(s => (s.Data[EECR] & 0x02) != 0, 100);
        var started = sim.Cpu.Cycles;
        sim.RunUntil(s => (s.Data[EECR] & 0x02) == 0, 100_000);
        return (long)(sim.Cpu.Cycles - started);
    }

    static string Program(int eepm, int address, int data) => $@"
            ldi r16, {address}
            out 0x1E, r16
            ldi r16, {data}
            out 0x1D, r16
            ldi r16, {eepm << 4}
            out 0x1C, r16
            sbi 0x1C, 2
            sbi 0x1C, 1
        loop:
            rjmp loop";

    [TestCase(0, 0xF0, 0x3C, 0.0034, 0x3C, TestName = "Eepm00_EraseAndWrite_3_4ms")]
    [TestCase(1, 0xF0, 0x3C, 0.0018, 0xFF, TestName = "Eepm01_EraseOnly_1_8ms")]
    [TestCase(2, 0xF0, 0x3C, 0.0018, 0x30, TestName = "Eepm10_WriteOnly_1_8ms")]
    [Description("5.5.3 Table 5-1: EEPM 00 3.4 ms \"Erase and Write in one operation\", 01 1.8 ms \"Erase Only\", 10 1.8 ms \"Write Only\"; 5.3.2-5.3.5: " +
                 "\"The EEPE bit remains set until the ... operation completes\"; 5.3.5: \"If the location to be written has not been erased before write, " +
                 "the data that is stored must be considered as lost\" (the cell takes the AND of old and new). 9.6 MHz, the cell holding 0xF0")]
    public void Table5_1Modes(int eepm, int old, int data, double seconds, int stored)
    {
        var sim = new ATtiny13Simulation();
        sim.Eeprom.Backend.WriteMemory(9, (byte)old);
        sim.WithAsm(Program(eepm, 9, data));
        var cycles = EepeTime(sim);
        Assert.Multiple(() =>
        {
            Assert.That(cycles, Is.EqualTo(seconds * 9_600_000).Within(10), "EEPE set for the time of Table 5-1");
            Assert.That(sim.Eeprom.Backend.ReadMemory(9), Is.EqualTo(stored));
        });
    }

    [Test(Description = "5.3.1: \"In order to prevent unintentional EEPROM writes, a specific write procedure must be followed\"; 5.5.3 EEMPE: \"If " +
                        "EEMPE is zero, setting EEPE will have no effect\"")]
    public void EepeWithoutEempeWritesNothing()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                ldi r16, 5
                out 0x1E, r16
                ldi r16, 0x12
                out 0x1D, r16
                sbi 0x1C, 1         ; EEPE alone
                in r20, 0x1C
                break");
        sim.RunToBreak();
        sim.RunCycles(40_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20] & 0x02, Is.Zero, "EEPE not set");
            Assert.That(sim.Eeprom.Backend.ReadMemory(5), Is.EqualTo(0xFF), "nothing written");
        });
    }

    [Test(Description = "5.3.2: \"While the device is busy with programming, it is not possible to do any other EEPROM operations\"; 5.5.3 EERE: " +
                        "\"If a write operation is in progress, it is neither possible to read the EEPROM, nor to change the EEARL Register\"; EEPM: " +
                        "\"While EEPE is set, any write to EEPMn will be ignored\"")]
    public void NothingChangesDuringAWrite()
    {
        var sim = new ATtiny13Simulation();
        sim.Eeprom.Backend.WriteMemory(1, 0x11);
        sim.WithAsm(@"
                ldi r16, 0
                out 0x1E, r16
                ldi r16, 0x44
                out 0x1D, r16
                sbi 0x1C, 2
                sbi 0x1C, 1         ; atomic write of 0x44 at 0
                ldi r16, 1
                out 0x1E, r16       ; refused: EEARL stays 0
                in r20, 0x1E
                sbi 0x1C, 0         ; refused: EEDR keeps 0x44
                in r21, 0x1D
                ldi r16, 0x2A       ; EEPM 10 with EERIE
                out 0x1C, r16
                in r22, 0x1C
                break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.Zero, "EEARL unchanged");
            Assert.That(sim.Data[21], Is.EqualTo(0x44), "no read");
            Assert.That(sim.Data[22] & 0x30, Is.Zero, "EEPM unchanged");
            Assert.That(sim.Data[22] & 0x02, Is.EqualTo(0x02), "still writing");
        });
    }

    [Test(Description = "5.5.3 EERIE: \"The EEPROM Ready Interrupt generates a constant interrupt when Non-volatile memory is ready for " +
                        "programming\": none while EEPE is set, served again and again after")]
    public void EeReadyIsConstantOnceTheWriteEnds()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(EeReadyVectors + @"
            main:
                sbi 0x1C, 2
                sbi 0x1C, 1         ; a write of 0 at 0
                sbi 0x1C, 3         ; EERIE
                sei
            loop:
                rjmp loop
            ee:
                inc r20
                reti");
        sim.RunCycles(30_000);                    // inside the 32640 cycles of the write
        var during = sim.Data[20];
        sim.RunCycles(5_000);
        Assert.Multiple(() =>
        {
            Assert.That(during, Is.Zero, "no interrupt while writing");
            Assert.That(sim.Data[20], Is.GreaterThan(50), "constant interrupt once ready");
        });
    }

    [Test(Description = "5.3.6: \"If a reset occurs while a write operation is in progress, the write operation will be completed provided " +
                        "that the power supply voltage is sufficient\"")]
    public void AWriteInProgressAtResetCompletes()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(Program(0, 3, 0x5A));
        sim.RunUntil(s => (s.Data[EECR] & 0x02) != 0, 100);
        sim.RunCycles(1000);
        sim.WithAsm("loop: rjmp loop");           // after the reset nothing writes again
        sim.Reset();
        sim.RunCycles(40_000);
        Assert.That(sim.Eeprom.Backend.ReadMemory(3), Is.EqualTo(0x5A));
    }

    [Test(Description = "5.4: \"Some of the Status Flags are cleared by writing a logical one to them. Note that the CBI and SBI instructions will " +
                        "only operate on the specified bit, and can therefore be used on registers containing such Status Flags\": SBI of " +
                        "ACIE (ACSR, I/O 0x08) leaves ACI set; SBI of ACI clears it")]
    public void SbiActsOnItsBitOnly()
    {
        var sim = new ATtiny13Simulation();
        sim.Comparator.Ain0Volts = 1;
        sim.Comparator.Ain1Volts = 2;
        sim.RunCycles(10);
        sim.Comparator.Ain0Volts = 3;
        sim.Comparator.Update();
        sim.RunCycles(10);
        var before = sim.Cpu.ReadData(ACSR);
        sim.WithAsm("sbi 0x08, 3\nin r17, 0x08\nsbi 0x08, 4\nin r18, 0x08\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(before & 0x10, Is.EqualTo(0x10), "ACI set before");
            Assert.That(sim.Data[17] & 0x18, Is.EqualTo(0x18), "ACIE set, ACI kept");
            Assert.That(sim.Data[18] & 0x10, Is.Zero, "ACI cleared by its own SBI");
        });
    }
}
