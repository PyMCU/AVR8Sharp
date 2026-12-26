using AVR8Sharp.Core;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The ATtiny85 preset against the AVR CPU Core, AVR Memories and Instruction Set Summary chapters of its datasheet
/// (Atmel-2586Q, sections 4, 5 and 24): the clock cycles of each instruction the summary lists, the stack, the program
/// counter and the memory map.
/// </summary>
[TestFixture]
public class Attiny85CpuCoreAndInstructionSetTests
{
    private static ATtiny85Simulation Run(string asm)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(asm);
        return sim;
    }

    // The measured instruction comes after `setup` instructions of set-up
    private static IEnumerable<TestCaseData> Instructions()
    {
        TestCaseData C(string name, int setup, string asm, int cycles)
            => new TestCaseData(setup, asm, cycles).SetName($"{name}_{cycles}_clocks").SetDescription($"24 Instruction Set Summary: {name}, #Clocks {cycles}");
        yield return C("ADD", 0, "add r16, r17", 1);
        yield return C("ADC", 0, "adc r16, r17", 1);
        yield return C("ADIW", 0, "adiw r24, 1", 2);
        yield return C("SUB", 0, "sub r16, r17", 1);
        yield return C("SUBI", 0, "subi r16, 1", 1);
        yield return C("SBC", 0, "sbc r16, r17", 1);
        yield return C("SBCI", 0, "sbci r16, 1", 1);
        yield return C("SBIW", 0, "sbiw r24, 1", 2);
        yield return C("AND", 0, "and r16, r17", 1);
        yield return C("ANDI", 0, "andi r16, 1", 1);
        yield return C("OR", 0, "or r16, r17", 1);
        yield return C("ORI", 0, "ori r16, 1", 1);
        yield return C("EOR", 0, "eor r16, r17", 1);
        yield return C("COM", 0, "com r16", 1);
        yield return C("NEG", 0, "neg r16", 1);
        yield return C("INC", 0, "inc r16", 1);
        yield return C("DEC", 0, "dec r16", 1);
        yield return C("SER", 0, "ser r16", 1);
        yield return C("RJMP", 0, "rjmp next\nnext: nop", 2);
        yield return C("IJMP", 2, "ldi r30, 3\nldi r31, 0\nijmp\nnop", 2);
        yield return C("RCALL", 0, "rcall next\nnext: nop", 3);
        yield return C("ICALL", 2, "ldi r30, 3\nldi r31, 0\nicall\nnop", 3);
        yield return C("RET", 1, "rcall sub\nnop\nsub: ret", 4);
        yield return C("RETI", 1, "rcall sub\nnop\nsub: reti", 4);
        yield return C("CPSE_no_skip", 1, "ldi r17, 1\ncpse r16, r17\nnop", 1);
        yield return C("CPSE_skip_one_word", 0, "cpse r16, r17\nnop\nnop", 2);
        yield return C("CPSE_skip_two_words", 0, "cpse r16, r17\nlds r0, 0x60\nnop", 3);
        yield return C("CP", 0, "cp r16, r17", 1);
        yield return C("CPC", 0, "cpc r16, r17", 1);
        yield return C("CPI", 0, "cpi r16, 1", 1);
        yield return C("SBRC_skip", 0, "sbrc r16, 0\nnop\nnop", 2);
        yield return C("SBRS_no_skip", 0, "sbrs r16, 0\nnop", 1);
        yield return C("SBIC_skip_two_words", 0, "sbic 0x11, 0\nlds r0, 0x60\nnop", 3);
        yield return C("SBIS_no_skip", 0, "sbis 0x11, 0\nnop", 1);
        yield return C("BREQ_taken_2", 1, "sez\nbreq next\nnext: nop", 2);
        yield return C("BRNE_not_taken", 1, "sez\nbrne next\nnext: nop", 1);
        yield return C("SBI", 0, "sbi 0x11, 0", 2);
        yield return C("CBI", 0, "cbi 0x11, 0", 2);
        yield return C("LSL", 0, "lsl r16", 1);
        yield return C("LSR", 0, "lsr r16", 1);
        yield return C("ROL", 0, "rol r16", 1);
        yield return C("ROR", 0, "ror r16", 1);
        yield return C("ASR", 0, "asr r16", 1);
        yield return C("SWAP", 0, "swap r16", 1);
        yield return C("BSET", 0, "bset 1", 1);
        yield return C("BCLR", 0, "bclr 1", 1);
        yield return C("BST", 0, "bst r16, 1", 1);
        yield return C("BLD", 0, "bld r16, 1", 1);
        yield return C("SEI", 0, "sei", 1);
        yield return C("CLI", 0, "cli", 1);
        yield return C("MOV", 0, "mov r16, r17", 1);
        yield return C("MOVW", 0, "movw r16, r18", 1);
        yield return C("LDI", 0, "ldi r16, 1", 1);
        yield return C("LD_X", 2, "ldi r26, 0x60\nldi r27, 0\nld r16, X", 2);
        yield return C("LD_X_plus", 2, "ldi r26, 0x60\nldi r27, 0\nld r16, X+", 2);
        yield return C("LD_minus_X", 2, "ldi r26, 0x61\nldi r27, 0\nld r16, -X", 2);
        yield return C("LD_Y_plus", 2, "ldi r28, 0x60\nldi r29, 0\nld r16, Y+", 2);
        yield return C("LDD_Y", 2, "ldi r28, 0x60\nldi r29, 0\nldd r16, Y+63", 2);
        yield return C("LD_minus_Z", 2, "ldi r30, 0x61\nldi r31, 0\nld r16, -Z", 2);
        yield return C("LDD_Z", 2, "ldi r30, 0x60\nldi r31, 0\nldd r16, Z+63", 2);
        yield return C("LDS", 0, "lds r16, 0x60", 2);
        yield return C("ST_X", 2, "ldi r26, 0x60\nldi r27, 0\nst X, r16", 2);
        yield return C("ST_minus_Y", 2, "ldi r28, 0x61\nldi r29, 0\nst -Y, r16", 2);
        yield return C("STD_Y", 2, "ldi r28, 0x60\nldi r29, 0\nstd Y+63, r16", 2);
        yield return C("ST_Z_plus", 2, "ldi r30, 0x60\nldi r31, 0\nst Z+, r16", 2);
        yield return C("STD_Z", 2, "ldi r30, 0x60\nldi r31, 0\nstd Z+63, r16", 2);
        yield return C("STS", 0, "sts 0x60, r16", 2);
        yield return C("LPM", 0, "lpm", 3);
        yield return C("LPM_Z", 0, "lpm r16, Z", 3);
        yield return C("LPM_Z_plus", 0, "lpm r16, Z+", 3);
        yield return C("IN", 0, "in r16, 0x11", 1);
        yield return C("OUT", 0, "out 0x11, r16", 1);
        yield return C("PUSH", 0, "push r16", 2);
        yield return C("POP", 1, "push r16\npop r16", 2);
        yield return C("NOP", 0, "nop", 1);
        yield return C("SLEEP", 0, "sleep", 1);
        yield return C("WDR", 0, "wdr", 1);
    }

    [TestCaseSource(nameof(Instructions))]
    public void Instruction_Takes_The_Clocks_Of_The_Summary(int setup, string asm, int cycles)
    {
        var sim = Run(asm + "\nbreak");
        sim.RunInstructions(setup);
        var before = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        Assert.That(sim.Cpu.Cycles - before, Is.EqualTo((ulong)cycles));
    }

    [Test]
    [Description("4.2: \"Some implementations of the architecture also provide a multiplier\"; 24 lists no MUL. On the preset the " +
                 "six multiplication opcodes do nothing (docs/compat/index.md, measured on ATtinies)")]
    public void The_Preset_Has_No_Multiplier()
    {
        var sim = Run("ldi r16, 3\nldi r17, 5\nclr r0\nclr r1\nmul r16, r17\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.HasMultiplier, Is.False);
            Assert.That((sim.Cpu.ReadData(0), sim.Cpu.ReadData(1)), Is.EqualTo(((byte)0, (byte)0)));
        });
    }

    [Test]
    [Description("24 lists no JMP and CALL; the preset runs them as the larger cores do (docs/compat/index.md, measured on ATtinies)")]
    public void Jmp_And_Call_Run_On_The_Preset()
    {
        var sim = Run("call sub\nldi r17, 2\nbreak\nsub: ldi r16, 1\nret");
        sim.RunToBreak();
        Assert.That((sim.Cpu.ReadData(16), sim.Cpu.ReadData(17)), Is.EqualTo(((byte)1, (byte)2)));
    }

    [TestCase("elpm r16, Z")]
    [TestCase("eijmp")]
    [TestCase("eicall")]
    [Description("24 lists no ELPM, EIJMP, EICALL and the chip has no RAMPZ or EIND: the preset refuses them (docs/compat/index.md)")]
    public void Extended_Instructions_Are_Refused(string asm)
    {
        var sim = Run(asm);
        Assert.Throws<AvrUnsupportedInstructionException>(() => sim.RunInstructions(1));
    }

    [Test]
    [Description("4.2 \"most AVR instructions have a single 16-bit format\", some 32-bit: LDS and STS take two words of flash")]
    public void Lds_And_Sts_Are_Two_Words()
    {
        var sim = Run("lds r16, 0x60\nsts 0x61, r16\nnop");
        sim.RunInstructions(1);
        Assert.That(sim.Cpu.Pc, Is.EqualTo(2u));
        sim.RunInstructions(1);
        Assert.That(sim.Cpu.Pc, Is.EqualTo(4u));
    }

    [Test]
    [Description("4.2/Fig. 4-4: \"single clock cycle execution\", one instruction per clock for register operations")]
    public void Eight_Alu_Instructions_Take_Eight_Clocks()
    {
        var sim = Run("add r16, r17\nsub r16, r17\nand r16, r17\nor r16, r17\neor r16, r17\ninc r16\ndec r16\nmov r16, r17\nbreak");
        sim.RunToBreak();
        Assert.That(sim.Cpu.Cycles, Is.EqualTo(8UL));
    }

    [Test]
    [Description("4.6: \"The Stack Pointer is decremented by one when data is pushed onto the Stack with the PUSH instruction, " +
                 "and it is decremented by two when the return address is pushed onto the Stack with subroutine call or interrupt. " +
                 "The Stack Pointer is incremented by one when data is popped from the Stack with the POP instruction, and it is " +
                 "incremented by two when data is popped from the Stack with return from subroutine RET or return from interrupt RETI\"; " +
                 "4.6.1 SP initial value RAMEND (0x25F)")]
    public void Stack_Pointer_Moves_As_Section_4_6_Says()
    {
        var sim = Run(@"
            in r2, 0x3d
            in r3, 0x3e
            push r16
            in r4, 0x3d
            rcall sub
            in r6, 0x3d
            pop r16
            in r7, 0x3d
            break
        sub: in r5, 0x3d
            ret");
        sim.RunToBreak();
        var r = Enumerable.Range(2, 6).Select(i => sim.Cpu.ReadData((ushort)i)).ToArray();
        Assert.That(r, Is.EqualTo(new byte[] { 0x5F, 0x02, 0x5E, 0x5C, 0x5E, 0x5F }));
    }

    [Test]
    [Description("4.8.1: \"The vector is normally a jump to the interrupt routine ... During these four clock cycle period, the Program " +
                 "Counter is pushed onto the Stack\" (two bytes, SP - 2); RETI: \"the Program Counter (two bytes) is popped back from the Stack, " +
                 "the Stack Pointer is incremented by two, and the I-bit in SREG is set\"")]
    public void Interrupt_Pushes_Two_Bytes_And_Reti_Pops_Them()
    {
        var sim = Run(@"
            rjmp main
            in r20, 0x3d    ; INT0
            in r21, 0x3f
            reti
        main:
            ldi r16, 0x40
            out 0x3b, r16   ; GIMSK INT0, low level
            sei
            nop
            in r22, 0x3d
            in r23, 0x3f
            break");
        sim.PortB.SetPinValue(2, false);
        sim.RunToBreak();
        Assert.That(new[] { sim.Cpu.ReadData(20), sim.Cpu.ReadData(21), sim.Cpu.ReadData(22), (byte)(sim.Cpu.ReadData(23) & 0x80) },
            Is.EqualTo(new byte[] { 0x5D, 0x00, 0x5F, 0x80 }));
    }

    [Test]
    [Description("4.8: \"When using the CLI instruction to disable interrupts, the interrupts will be immediately disabled. No interrupt " +
                 "will be executed after the CLI instruction, even if it occurs simultaneously with the CLI instruction\"")]
    public void No_Interrupt_After_Cli()
    {
        // Timer0 overflow at clk/1 lands on every cycle around the CLI as TCNT0 starts higher
        for (var start = 0xF0; start <= 0xFF; start++)
        {
            var sim = Run(@"
                rjmp main
            .org 0x0A
                rjmp isr
            .org 0x20
            main:
                ldi r16, 0x02
                out 0x39, r16   ; TOIE0
                ldi r16, 0x01
                sei
                out 0x33, r16   ; clk/1
                nop
                nop
                nop
                nop
            cli_here:
                cli
                nop
                nop
                break
            isr: reti");
            var cliWord = 0x10 + 9;
            sim.Cpu.WriteData(0x52, (byte)start);
            var after = new List<uint>();
            sim.Cpu.OnInterruptDispatch += (_, pc) => { if (pc > cliWord) after.Add(pc); };
            sim.RunToBreak();
            Assert.That(after, Is.Empty, $"TCNT0 from 0x{start:X2}");
        }
    }

    [Test]
    [Description("4.8.1: \"If an interrupt occurs during execution of a multi-cycle instruction, this instruction is completed before " +
                 "the interrupt is served\": each LPM before the pushed address has run, none after")]
    public void Multi_Cycle_Instruction_Completes_Before_The_Interrupt()
    {
        for (var start = 0xF0; start <= 0xFF; start++)
        {
            var sim = Run(@"
                rjmp main
            .org 0x0A
                rjmp isr
            .org 0x20
            main:
                ldi r16, 0x02
                out 0x39, r16
                ldi r16, 0x01
                clr r30
                clr r31
                sei
                out 0x33, r16
            first:
                lpm r0, Z+
                lpm r0, Z+
                lpm r0, Z+
                lpm r0, Z+
                lpm r0, Z+
                lpm r0, Z+
                lpm r0, Z+
                lpm r0, Z+
                break
            isr: break");
            sim.Cpu.WriteData(0x52, (byte)start);
            uint pushed = 0;
            byte z = 0;
            sim.Cpu.OnInterruptDispatch += (_, pc) => { pushed = pc; z = sim.Cpu.ReadData(30); };
            sim.RunToBreak();
            if (pushed == 0) continue;
            Assert.That(z, Is.EqualTo(pushed - (0x10 + 7)), $"TCNT0 from 0x{start:X2}");
        }
    }

    [Test]
    [Description("5.1: \"The ATtiny85 Program Counter (PC) is 12 bits wide, thus addressing the 4096 Program memory locations\": " +
                 "RJMP back from 0 lands on the last word, and IJMP takes 12 bits of Z")]
    public void Program_Counter_Is_Twelve_Bits()
    {
        var sim = new ATtiny85Simulation();
        Assert.That(sim.Cpu.ProgramMemory.Length, Is.EqualTo(4096));
        sim.WithAsm(".dw 0xCFFE");      // rjmp .-4 at address 0: PC = 0 - 2 + 1
        sim.RunInstructions(1);
        Assert.That(sim.Cpu.Pc, Is.EqualTo(0xFFFu));

        sim = Run("ldi r30, 0x05\nldi r31, 0x10\nijmp");
        sim.RunInstructions(3);
        Assert.That(sim.Cpu.Pc, Is.EqualTo(0x005u));
    }

    [Test]
    [Description("5.1 8K bytes of flash; 4.2/5.2 the I/O space at data 0x20-0x5F, then 512 bytes of SRAM at 0x60-0x25F")]
    public void Memory_Map()
    {
        var sim = Run(@"
            ldi r16, 0x80
            sts 0x5F, r16       ; SREG at data 0x5F
            ldi r16, 0xA5
            sts 0x60, r16
            sts 0x25F, r16
            lds r17, 0x60
            lds r18, 0x25F
            ldi r30, 0xFF
            ldi r31, 0x1F
            lpm r19, Z          ; the last byte of flash
            break");
        sim.Cpu.ProgBytes[0x1FFF] = 0x5A;
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Sreg & 0x80, Is.EqualTo(0x80));
            Assert.That((sim.Cpu.ReadData(17), sim.Cpu.ReadData(18), sim.Cpu.ReadData(19)), Is.EqualTo(((byte)0xA5, (byte)0xA5, (byte)0x5A)));
            Assert.That(sim.Cpu.RamEnd, Is.EqualTo(0x25F));
        });
    }

    [Test]
    [Description("5.2 the data space ends at 0x25F; docs/compat/index.md: an address beyond the internal RAM stops the run. On the preset the data array runs to 0x2FF (512 bytes of SRAM plus a 0x100 register space), so the exception comes from 0x300")]
    public void Address_Beyond_The_Sram_Stops_The_Run()
    {
        var sim = Run("ldi r16, 1\nsts 0x300, r16\nbreak");
        Assert.Catch(() => sim.RunToBreak());
    }
}
