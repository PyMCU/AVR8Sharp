using AVR8Sharp.Core;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) chapters 4 (CPU Core), 5 (Memories) and 21 (Instruction Set Summary) on the ATtiny13 preset:
/// the 8-bit stack pointer, 64 bytes of RAM, 1K of flash and 64 bytes of EEPROM at their edges, the interrupt rules
/// of 4.7 and the cycle counts of the summary.
/// </summary>
[TestFixture]
public class Attiny13CpuAndMemoryTests
{
    // One word per vector (9.1): INT0 at byte 0x02, PCINT0 0x04, TIM0_OVF 0x06; main at 0x14
    private const string Vectors = @"
            rjmp main
            rjmp h1
            rjmp h2
            rjmp h3
            .org 0x14
        h1:
            ldi r16, 1
            rjmp record
        h2:
            ldi r16, 2
            rjmp record
        h3:
            ldi r16, 3
        record:
            st X+, r16
            reti
        main:
            ldi r26, 0x60
            ldi r27, 0
        ";

    [Test(Description = "4.1: \"This concept enables instructions to be executed in every clock cycle\"; 4.6 Figure 4-4: one single-cycle instruction per clock")]
    public void SingleCycleInstructionsRunOnePerClock()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm("nop\nnop\nnop\nnop\nnop\nnop\nnop\nnop\nnop\nnop\nbreak");
        var start = sim.Cpu.Cycles;
        sim.RunToBreak();
        Assert.That(sim.Cpu.Cycles - start, Is.EqualTo(10));
    }

    [Test(Description = "4.1: \"The lower the Interrupt Vector address, the higher the priority\"; 4.7: \"RESET has the highest priority, and next is INT0\"; " +
                        "flags remembered while I is cleared are \"executed by order of priority\"")]
    public void PendingInterruptsAreServedByVectorOrder()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(Vectors + @"
            ldi r17, 0x03
            out 0x35, r17      ; MCUCR: INT0 on a rising edge
            ldi r17, 0x02
            out 0x15, r17      ; PCMSK: PCINT1 (PB1)
            ldi r17, 0x60
            out 0x3B, r17      ; GIMSK: INT0, PCIE
            ldi r17, 0x02
            out 0x39, r17      ; TIMSK0: TOIE0
            ldi r17, 0x01
            out 0x33, r17      ; TCCR0B: clk/1
        wait:
            in r17, 0x38       ; TIFR0
            sbrs r17, 1
            rjmp wait
            sbi 0x17, 1        ; PB1 output
            sbi 0x18, 1        ; driven high: INTF0 and PCIF
            nop
            nop
            nop
            sei
            nop
            nop
            nop
            nop
            break
            ");
        sim.RunToBreak();
        Assert.That(sim.Data.AsSpan(0x60, 3).ToArray(), Is.EqualTo(new byte[] { 1, 2, 3 }));
    }

    [Test(Description = "4.7: \"All interrupts are assigned individual enable bits which must be written logic one together with the Global Interrupt Enable bit\"")]
    public void AnInterruptNeedsItsEnableBitAndI()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(Vectors + @"
            ldi r17, 0x03
            out 0x35, r17      ; MCUCR: INT0 rising
            ldi r17, 0x40
            out 0x3B, r17      ; GIMSK: INT0, I still clear
            sbi 0x17, 1        ; PB1 output
            sbi 0x18, 1        ; rising edge: INTF0
            nop
            nop
            mov r20, r26       ; nothing recorded yet
            in r21, 0x3A       ; GIFR
            sei
            nop
            break
            ");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo(0x60), "no vector with I clear");
            Assert.That(sim.Data[21] & 0x40, Is.EqualTo(0x40), "INTF0 remembered");
            Assert.That(sim.Data[0x60], Is.EqualTo(1), "served after SEI");
            Assert.That(sim.Data[0x5A] & 0x40, Is.Zero, "hardware cleared INTF0");
        });
    }

    [Test(Description = "4.7: \"The user software can write logic one to the I-bit to enable nested interrupts. All enabled interrupts can then interrupt the current interrupt routine\"")]
    public void SeiInAHandlerNestsInterrupts()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                rjmp main
                rjmp int0
                reti
                rjmp ovf
                .org 0x14
            int0:
                ldi r16, 1
                st X+, r16
                reti
            ovf:
                ldi r16, 3         ; TIM0_OVF: opens I, then raises INT0 from its own pin
                st X+, r16
                sei
                sbi 0x18, 1
                nop
                nop
                ldi r16, 4
                st X+, r16
                reti
            main:
                ldi r26, 0x60
                ldi r27, 0
                ldi r17, 0x03
                out 0x35, r17      ; INT0 rising
                ldi r17, 0x40
                out 0x3B, r17
                sbi 0x17, 1        ; PB1 output, low
                ldi r17, 0x02
                out 0x39, r17      ; TOIE0
                ldi r17, 0x01
                out 0x33, r17
                sei
            spin:
                cpi r26, 0x63
                brne spin
                cli
                break
            ");
        sim.RunToBreak();
        Assert.That(sim.Data.AsSpan(0x60, 3).ToArray(), Is.EqualTo(new byte[] { 3, 1, 4 }));
    }

    [Test(Description = "4.7: \"When using the CLI instruction to disable interrupts, the interrupts will be immediately disabled. No interrupt will be executed after " +
                        "the CLI instruction, even if it occurs simultaneously with the CLI instruction\" (TOV0 raised at every cycle around CLI)")]
    public void NoInterruptRunsAfterCli()
    {
        for (var preload = 0xF0; preload <= 0xFF; preload++)
        {
            var sim = new ATtiny13Simulation();
            sim.WithAsm($@"
                    rjmp main
                    .org 0x06
                    rjmp ovf
                    .org 0x14
                ovf:
                    mov r21, r20       ; r20 is 1 once CLI has run
                    ldi r22, 1
                    reti
                main:
                    clr r20
                    clr r21
                    clr r22
                    ldi r17, 0x02
                    out 0x39, r17      ; TOIE0
                    ldi r17, {preload}
                    out 0x32, r17      ; TCNT0
                    ldi r17, 0x01
                    sei
                    out 0x33, r17      ; clk/1
                    nop
                    nop
                    nop
                    nop
                    nop
                    nop
                    nop
                    nop
                    cli
                    ldi r20, 1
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
                    break
                ");
            sim.RunToBreak();
            Assert.That(sim.Data[21], Is.Zero, $"TCNT0 preload 0x{preload:X2}: a handler ran after CLI");
        }
    }

    [Test(Description = "4.3 / 4.7: \"The Status Register is not automatically stored when entering an interrupt routine, nor restored when returning from an interrupt routine\"")]
    public void SregIsNeitherSavedNorRestored()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                rjmp main
                .org 0x02
                sec
                sez
                reti
                .org 0x14
            main:
                ldi r17, 0x03
                out 0x35, r17
                ldi r17, 0x40
                out 0x3B, r17
                sbi 0x17, 1
                clc
                clz
                sei
                sbi 0x18, 1        ; INT0
                nop
                nop
                in r20, 0x3F
                break
            ");
        sim.RunToBreak();
        Assert.That(sim.Data[20] & 0x03, Is.EqualTo(0x03), "C and Z set by the handler survive RETI");
    }

    [Test(Description = "4.5: PUSH decrements SP by one, a call or an interrupt by two; POP increments it by one, RET and RETI by two; 4.5.1 SPL initial 0x9F")]
    public void StackPointerSteps()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                rjmp main
                .org 0x02
                in r21, 0x3D       ; inside the interrupt
                reti
                .org 0x14
            sub:
                in r18, 0x3D       ; inside the call
                ret
            main:
                in r16, 0x3D       ; 0x9F
                push r16
                in r17, 0x3D       ; 0x9E
                rcall sub
                in r19, 0x3D       ; 0x9E again
                pop r0
                in r20, 0x3D       ; 0x9F
                ldi r24, 0x03
                out 0x35, r24
                ldi r24, 0x40
                out 0x3B, r24
                sbi 0x17, 1
                sei
                sbi 0x18, 1
                nop
                in r22, 0x3D       ; 0x9F after RETI
                break
            ");
        sim.RunToBreak();
        Assert.That(new[] { sim.Data[16], sim.Data[17], sim.Data[18], sim.Data[19], sim.Data[20], sim.Data[21], sim.Data[22] },
            Is.EqualTo(new byte[] { 0x9F, 0x9E, 0x9C, 0x9E, 0x9F, 0x9D, 0x9F }));
    }

    [Test(Description = "4.5: \"The Stack Pointer must be set to point above 0x60\": a PUSH at 0x60 is the last that stays in the SRAM; the next stops the run (the compat rule for a stack that leaves the RAM)")]
    public void StackAtTheBottomOfTheRam()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                ldi r16, 0x60
                out 0x3D, r16
                ldi r17, 0xA5
                push r17
                in r18, 0x3D
                break
                push r17
            ");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[0x60], Is.EqualTo(0xA5), "pushed into the first SRAM byte");
            Assert.That(sim.Data[18], Is.EqualTo(0x5F));
        });
        sim.Cpu.Pc++;
        Assert.Throws<AvrStackOverflowException>(() => sim.RunInstructions(1));
    }

    [Test(Description = "4.5: \"the data space in some implementations of the AVR architecture is so small that only SPL is needed. In this case, the SPH Register will not be present\": 0x3E reads zero and moves nothing")]
    public void ThereIsNoSph()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                ldi r16, 0xFF
                out 0x3E, r16
                in r17, 0x3E
                ldi r16, 0x8F
                out 0x3D, r16
                rcall sub
                break
            sub:
                in r18, 0x3D
                ret
            ");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[17], Is.Zero, "0x3E");
            Assert.That(sim.Data[18], Is.EqualTo(0x8D), "the call pushed into 0x8F and 0x8E");
            Assert.That(sim.Data[0x8F] | sim.Data[0x8E] << 8, Is.EqualTo(6), "return address, word 6");
        });
    }

    [Test(Description = "4.1: \"The I/O memory can be accessed directly, or as the Data Space locations following those of the Register File, 0x20 - 0x5F\"; " +
                        "5.4: \"When addressing I/O Registers as data space using LD and ST instructions, 0x20 must be added to these addresses\"")]
    public void IoAddressesAreDataAddressesLess0x20()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                ldi r16, 0x15
                out 0x17, r16      ; DDRB by OUT
                lds r17, 0x37      ; read back by LDS
                ldi r16, 0x2A
                sts 0x35, r16      ; PCMSK by STS
                in r18, 0x15       ; read by IN
                ldi r26, 0x3D      ; EEDR through X
                ldi r27, 0
                ldi r16, 0x5A
                st X, r16
                in r19, 0x1D
                ldi r28, 0x34      ; DIDR0 through Y + 0
                ldi r29, 0
                ldi r16, 0x21
                std Y+0, r16
                in r20, 0x14
                break
            ");
        sim.RunToBreak();
        Assert.That(new[] { sim.Data[17], sim.Data[18], sim.Data[19], sim.Data[20] }, Is.EqualTo(new byte[] { 0x15, 0x2A, 0x5A, 0x21 }));
    }

    [Test(Description = "4.7.1: \"A return from an interrupt handling routine takes four clock cycles. During these four clock cycles, the Program Counter (two bytes) is " +
                        "popped back from the Stack, the Stack Pointer is incremented by two, and the I-bit in SREG is set\"")]
    public void RetiTakesFourCycles()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                rjmp main
                .org 0x02
                reti
                .org 0x14
            main:
                ldi r17, 0x03
                out 0x35, r17
                ldi r17, 0x40
                out 0x3B, r17
                sbi 0x17, 1
                sei
                sbi 0x18, 1
                nop
                nop
                break
            ");
        sim.RunUntil(s => s.Cpu.Pc == 1);
        var cycles = sim.Cpu.Cycles;
        var sp = sim.Data[0x5D];
        Assert.That(sim.Data[0x5F] & 0x80, Is.Zero, "I cleared in the handler");
        sim.RunInstructions(1);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Cycles - cycles, Is.EqualTo(4), "four cycles");
            Assert.That(sim.Data[0x5D], Is.EqualTo(sp + 2), "SP + 2");
            Assert.That(sim.Data[0x5F] & 0x80, Is.EqualTo(0x80), "I set");
            Assert.That(sim.Cpu.Pc, Is.GreaterThan(0x0A), "back in main");
        });
    }

    [TestCase("rcall sub", 3, TestName = "Cycles_Rcall_3")]
    [TestCase("icall", 3, TestName = "Cycles_Icall_3")]
    [TestCase("ret", 4, TestName = "Cycles_Ret_4")]
    [TestCase("ijmp", 2, TestName = "Cycles_Ijmp_2")]
    [Description("21 Instruction Set Summary: RCALL 3, ICALL 3, RET 4, IJMP 2 clocks on a part with a two-byte PC")]
    public void CallAndReturnCycles(string instruction, int cycles)
    {
        var sim = new ATtiny13Simulation();
        var setup = instruction == "ret" ? "ldi r16, 0\npush r16\npush r16\n" : "ldi r30, 8\nldi r31, 0\n";
        sim.WithAsm(setup + instruction + "\nbreak\n.org 0x10\nsub:\nbreak");
        sim.RunInstructions(instruction == "ret" ? 3 : 2);
        var start = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        Assert.That(sim.Cpu.Cycles - start, Is.EqualTo(cycles));
    }

    [Test(Description = "5.1: \"The ATtiny13A Program Counter (PC) is nine bits wide, thus addressing the 512 Program memory locations\": after word 0x1FF comes word 0")]
    public void ProgramCounterWrapsAfterTheLastWord()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                ldi r16, 1
                break
                .org 0x3FE
                ldi r17, 2
            ");
        sim.Cpu.Pc = 0x1FF;
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[17], Is.EqualTo(2));
            Assert.That(sim.Data[16], Is.EqualTo(1));
        });
    }

    [Test(Description = "5.1: \"Constant tables can be allocated within the entire Program memory address space\": LPM reads the last byte, 0x3FF, and LPM Z+ there " +
                        "leaves Z at 0x400; the flash address has nine word bits, so 0x400 reads byte 0 (the comment at Cpu.ReadProgramByte)")]
    public void LpmAtTheEndOfFlash()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                ldi r30, 0xFE
                ldi r31, 0x03
                lpm r16, Z+
                lpm r17, Z+
                lpm r18, Z
                break
                .org 0x3FE
                .db 0x12, 0x34
            ");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[16], Is.EqualTo(0x12));
            Assert.That(sim.Data[17], Is.EqualTo(0x34));
            Assert.That(sim.Data[30] | sim.Data[31] << 8, Is.EqualTo(0x400));
            Assert.That(sim.Data[18], Is.EqualTo(sim.Cpu.ProgramMemory[0] & 0xFF), "byte 0 of the flash");
        });
    }

    [Test(Description = "5.3: \"The ATtiny13A contains 64 bytes of data EEPROM memory\"; 5.5.1: \"The EEPROM data bytes are addressed linearly between 0 and 63\", " +
                        "EEARL bits 7:6 \"will always read as zero\"; the EEPROM registers at I/O 0x1C-0x1E; I/O 0x1F, reserved, does not move the address")]
    public void EepromHas64BytesAddressedByEear5To0()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                ldi r17, 0
                ldi r16, 0x11
                rcall write
                ldi r17, 63
                ldi r16, 0x22
                rcall write
            done:
                sbic 0x1C, 1
                rjmp done
                ldi r16, 0xFF
                out 0x1E, r16      ; EEARL: bits 7:6 do not exist
                in r20, 0x1E
                ldi r16, 0x01
                out 0x1F, r16      ; reserved address
                sbi 0x1C, 0        ; EERE: reads address 63
                in r21, 0x1D
                ldi r16, 0
                out 0x1E, r16
                sbi 0x1C, 0
                in r22, 0x1D
                break
            write:
                sbic 0x1C, 1
                rjmp write
                out 0x1E, r17
                out 0x1D, r16
                sbi 0x1C, 2
                sbi 0x1C, 1
                ret
            ");
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo(0x3F), "EEARL after 0xFF");
            Assert.That(sim.Data[21], Is.EqualTo(0x22), "address 63");
            Assert.That(sim.Data[22], Is.EqualTo(0x11), "address 0");
        });
    }

    [TestCase(3, true, TestName = "EepeInTheFourthCycleAfterEempeIsTaken")]
    [TestCase(4, false, TestName = "EepeInTheFifthCycleAfterEempeIsRefused")]
    [Description("5.5.3 EEMPE: \"When EEMPE is set, setting EEPE within four clock cycles will program the EEPROM ... hardware clears the bit to zero after four clock cycles\"")]
    public void EempeWindow(int nops, bool taken)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm($@"
                ldi r16, 0x55
                out 0x1D, r16
                ldi r17, 0x04
                ldi r18, 0x02
                out 0x1C, r17
                {string.Concat(Enumerable.Repeat("nop\n", nops))}
                out 0x1C, r18
                in r20, 0x1C
                break
            ");
        sim.RunToBreak();
        Assert.That(sim.Data[20] & 0x02, Is.EqualTo(taken ? 0x02 : 0));
    }

    [Test(Description = "5.5.3: \"During reset, the EEPMn bits will be reset to 0b00 unless the EEPROM is busy programming\"")]
    public void EepmResetsToZero()
    {
        var sim = new ATtiny13Simulation();
        sim.Cpu.WriteData(0x3C, 0x30);
        Assert.That(sim.Cpu.ReadData(0x3C) & 0x30, Is.EqualTo(0x30));
        sim.Reset();
        Assert.That(sim.Cpu.ReadData(0x3C) & 0x30, Is.Zero);
    }

    [TestCase(0x95D8, TestName = "Elpm_IsRejected")]
    [TestCase(0x9419, TestName = "Eijmp_IsRejected")]
    [TestCase(0x9519, TestName = "Eicall_IsRejected")]
    [Description("21: the summary has no ELPM, EIJMP or EICALL: the emulator rejects them on a part without RAMPZ and EIND (docs/compat/index.md)")]
    public void ExtendedInstructionsAreRejected(int opcode)
    {
        var sim = new ATtiny13Simulation();
        sim.WithProgram([(byte)opcode, (byte)(opcode >> 8)]);
        Assert.Throws<AvrUnsupportedInstructionException>(() => sim.RunInstructions(1));
    }
}
