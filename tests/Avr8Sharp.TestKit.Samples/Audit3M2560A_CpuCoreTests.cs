using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 datasheet (2549Q), Ch 7 AVR CPU Core and the 22-bit PC rows of Ch 34, on the Mega preset.
/// Timer0 serves as the interrupt source: TCCR0B 0x25, TCNT0 0x26, OCR0A 0x27, TIFR0 0x15 (I/O), TIMSK0 0x6E;
/// TIMER0_COMPA at word 0x2A, TIMER0_OVF at word 0x2E.
/// </summary>
[TestFixture]
public class Audit3M2560A_CpuCoreTests
{
    private const string StackInit = @"
            ldi r16, 0x21
            out 0x3E, r16
            ldi r16, 0xFF
            out 0x3D, r16";

    private static ArduinoMegaSimulation Run(string source)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(source);
        mega.RunToBreak();
        return mega;
    }

    [TestCase("jmp 0x100", TestName = "TwoWordInstructionIsSkippedWhole(JMP)")]
    [TestCase("lds r5, 0x0200", TestName = "TwoWordInstructionIsSkippedWhole(LDS)")]
    [Description("7.2: \"Every program memory address contains a 16-bit or 32-bit instruction\"; Ch 34 SBRS: \"PC <- PC + 2 or 3\", " +
                 "1/2/3 clocks: skipping a 32-bit instruction takes three cycles and lands after both words")]
    public void TwoWordInstructionIsSkippedWhole(string twoWord)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm($@"
            ldi r16, 1
            sbrs r16, 0
            {twoWord}
            ldi r17, 0xAA
            break");
        mega.RunInstructions(1);
        var before = mega.Cpu.Cycles;
        mega.RunInstructions(1);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Cpu.Cycles - before, Is.EqualTo(3));
            Assert.That(mega.Cpu.Pc, Is.EqualTo(4u));
        });
    }

    [Test(Description = "7.2: \"The interrupts have priority in accordance with their Interrupt Vector position. The lower the Interrupt " +
                        "Vector address, the higher the priority\"; 7.8: flags set while I is clear \"will then be executed by order of " +
                        "priority\": TIMER0_COMPA (0x2A) is served before TIMER0_OVF (0x2E)")]
    public void LowerVectorIsServedFirst()
    {
        var mega = Run($@"
            jmp main
            .org 0x54
            inc r25
            mov r21, r25
            reti
            .org 0x5C
            inc r25
            mov r22, r25
            reti
            .org 0x200
        main:
            {StackInit}
            clr r25
            ldi r16, 0x80
            out 0x27, r16       ; OCR0A
            ldi r16, 1
            out 0x25, r16       ; TCCR0B: clk/1
            ldi r18, 150
        wait:
            dec r18
            brne wait           ; both OCF0A and TOV0 set while I is clear
            ldi r16, 3
            sts 0x6E, r16       ; TIMSK0: OCIE0A, TOIE0
            sei
            nop
            nop
            nop
            break");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[21], Is.EqualTo(1), "COMPA first");
            Assert.That(mega.Data[22], Is.EqualTo(2), "OVF second");
        });
    }

    [Test(Description = "7.4 / 7.8: \"The Status Register is not automatically stored when entering an interrupt routine and restored " +
                        "when returning from an interrupt\": the ISR sees the main program's flags (I cleared) and its changes survive RETI")]
    public void SregIsNeitherSavedNorRestored()
    {
        var mega = Run($@"
            jmp main
            .org 0x5C
            in r20, 0x3F
            clt
            clc
            sez
            ldi r24, 1
            ldi r16, 0
            sts 0x6E, r16
            reti
            .org 0x200
        main:
            {StackInit}
            clr r24
            ldi r16, 1
            sts 0x6E, r16       ; TOIE0
            out 0x25, r16       ; TCCR0B
            set
            sec
            clz
            sei
        wait:
            sbrs r24, 0
            rjmp wait
            in r21, 0x3F
            break");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x41), "T and C as main left them, I cleared by the entry");
            Assert.That(mega.Data[21], Is.EqualTo(0x82), "the ISR's Z stays, its T and C clears stay; RETI sets I");
        });
    }

    [Test(Description = "7.8: \"All interrupts are assigned individual enable bits which must be written logic one together with the Global " +
                        "Interrupt Enable bit\"; \"the Interrupt Flag will be set and remembered until the interrupt is enabled\"; \"hardware " +
                        "clears the corresponding Interrupt Flag\" when vectoring")]
    public void InterruptNeedsItsEnableAndI_FlagIsRememberedAndClearedOnEntry()
    {
        var mega = Run($@"
            jmp main
            .org 0x5C
            ldi r24, 1
            in r23, 0x15        ; TIFR0 in the ISR
            ldi r16, 0
            sts 0x6E, r16
            reti
            .org 0x200
        main:
            {StackInit}
            clr r24
            ldi r16, 1
            out 0x25, r16       ; TCCR0B: TOV0 every 256 cycles
            sei
            ldi r18, 150
        w1: dec r18
            brne w1             ; I set, TOIE0 clear
            in r20, 0x15
            mov r19, r24
            cli
            sts 0x6E, r16       ; TOIE0 set, I clear
            ldi r18, 150
        w2: dec r18
            brne w2
            mov r21, r24
            sei
            nop
            mov r22, r24
            break");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20] & 1, Is.EqualTo(1), "TOV0 set");
            Assert.That(mega.Data[19], Is.Zero, "not served without TOIE0");
            Assert.That(mega.Data[21], Is.Zero, "not served without I");
            Assert.That(mega.Data[22], Is.EqualTo(1), "served once both are set");
            Assert.That(mega.Data[23] & 1, Is.Zero, "TOV0 cleared by the vectoring");
        });
    }

    [Test(Description = "7.8: \"The Interrupt Vectors can be moved to the start of the Boot Flash section by setting the IVSEL bit\": " +
                        "TIMER0_OVF is served at the boot start plus 0x2E")]
    public void IvselMovesTheVectorsToTheBootSection()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm($@"
            {StackInit}
            ldi r16, 1
            ldi r17, 2
            out 0x35, r16       ; IVCE
            out 0x35, r17       ; IVSEL
            sts 0x6E, r16
            out 0x25, r16
            sei
        loop:
            rjmp loop");
        var vector = (int)mega.SelfProgramming.BootStart + 0x2E;
        mega.Cpu.SetProgramByte(vector * 2, 0x85);       // ldi r24, 0xA5 (0xEA85)
        mega.Cpu.SetProgramByte(vector * 2 + 1, 0xEA);
        mega.Cpu.SetProgramByte(vector * 2 + 2, 0x98);   // break
        mega.Cpu.SetProgramByte(vector * 2 + 3, 0x95);
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Cpu.Pc, Is.EqualTo((uint)vector + 1));
            Assert.That(mega.Data[24], Is.EqualTo(0xA5));
        });
    }

    [Test(Description = "7.8: \"No interrupt will be executed after the CLI instruction, even if it occurs simultaneously with the CLI " +
                        "instruction\": whatever cycle TOV0 rises in around CLI, a served interrupt returns to the CLI or before it")]
    public void NoInterruptAfterCli()
    {
        var servedBefore = 0;
        var pendingAfter = 0;
        for (var start = 0xE0; start <= 0xFF; start++)
        {
            var mega = Run($@"
                jmp main
                .org 0x5C
                in r28, 0x3D
                in r29, 0x3E
                ldd r23, Y+3        ; low byte of the return address
                ldi r24, 1
                reti
                .org 0x200
            main:
                {StackInit}
                clr r24
                ldi r16, 1
                sts 0x6E, r16
                ldi r16, {start}
                out 0x26, r16       ; TCNT0
                ldi r16, 1
                out 0x25, r16
                sei
                nop
                nop
                nop
                nop
                nop
                nop
                nop
                nop
            cli_at:
                cli
                in r20, 0x15
                nop
                nop
                break");
            // main starts at word 0x100: stack 4 words, then 8 words of set-up, SEI at 0x10C, 8 NOPs, CLI at 0x115
            const int cliWord = 0x115;
            if (mega.Data[24] == 1)
            {
                Assert.That(mega.Data[23], Is.LessThanOrEqualTo(cliWord & 0xFF), $"TCNT0 start 0x{start:X2}");
                servedBefore++;
            }
            else if ((mega.Data[20] & 1) != 0) pendingAfter++;
        }
        Assert.Multiple(() =>
        {
            Assert.That(servedBefore, Is.Positive, "the sweep has cases served before CLI");
            Assert.That(pendingAfter, Is.Positive, "and cases where TOV0 waits after CLI");
        });
    }

    [Test(Description = "7.8.1: \"If an interrupt occurs during execution of a multi-cycle instruction, this instruction is completed before " +
                        "the interrupt is served\": on the 22-bit PC, an overflow rising in any cycle of a run of CALLs returns to an " +
                        "instruction boundary")]
    public void MultiCycleInstructionCompletesFirst()
    {
        var served = 0;
        for (var start = 0xE0; start <= 0xFF; start++)
        {
            var mega = Run($@"
                jmp main
                .org 0x5C
                in r28, 0x3D
                in r29, 0x3E
                ldd r23, Y+3
                ldd r22, Y+2
                ldi r24, 1
                ldi r16, 0
                sts 0x6E, r16
                reti
                .org 0x200
            main:
                {StackInit}
                clr r24
                ldi r16, 1
                sts 0x6E, r16
                ldi r16, {start}
                out 0x26, r16
                ldi r16, 1
                out 0x25, r16
                sei
                call s1
            s1: call s2
            s2: call s3
            s3: call s4
            s4: call s5
            s5: call s6
            s6: call s7
            s7: call s8
            s8: break");
            if (mega.Data[24] != 1) continue;
            served++;
            var ret = mega.Data[22] << 8 | mega.Data[23];
            // main at 0x100, SEI at 0x10C, the CALLs at 0x10D, 0x10F, ..., 0x11B, the break at 0x11D
            Assert.That(ret >= 0x10D && ret <= 0x11D && (ret - 0x10D) % 2 == 0, $"returns to 0x{ret:X} (TCNT0 start 0x{start:X2})");
        }
        Assert.That(served, Is.GreaterThan(4), "the sweep reaches the CALLs");
    }

    [Test(Description = "7.6.2: \"Note that ICALL and IJMP are not affected by the EIND setting\": with EIND = 1, IJMP goes to Z")]
    public void IjmpIgnoresEind()
    {
        var mega = Run(@"
            ldi r16, 1
            out 0x3C, r16       ; EIND
            ldi r30, 0x40
            clr r31
            ijmp
            .org 0x80
            ldi r20, 0xAA
            break");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Cpu.Pc, Is.EqualTo(0x41u));
            Assert.That(mega.Data[20], Is.EqualTo(0xAA));
        });
    }

    [Test(Description = "7.6.2: \"Note that ICALL and IJMP are not affected by the EIND setting\": with EIND = 1, ICALL goes to Z")]
    public void IcallIgnoresEind()
    {
        var mega = Run($@"
            {StackInit}
            ldi r16, 1
            out 0x3C, r16
            ldi r30, 0x40
            clr r31
            icall
            .org 0x80
            break");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Cpu.Pc, Is.EqualTo(0x40u));
            Assert.That(mega.Cpu.Sp, Is.EqualTo(0x21FF - 3), "three bytes pushed");
        });
    }

    [Test(Description = "7.6.1: \"Note that LPM is not affected by the RAMPZ setting\": with RAMPZ = 1, LPM reads byte Z and ELPM byte 0x10000 + Z")]
    public void LpmIgnoresRampz()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 1
            out 0x3B, r16       ; RAMPZ
            clr r30
            ldi r31, 0x01
            lpm r20, Z
            elpm r21, Z
            break");
        mega.Cpu.SetProgramByte(0x100, 0x11);
        mega.Cpu.SetProgramByte(0x10100, 0x22);
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x11));
            Assert.That(mega.Data[21], Is.EqualTo(0x22));
        });
    }

    [TestCase(0x5B, TestName = "RegisterIsZeroAfterReset(RAMPZ)")]
    [TestCase(0x5C, TestName = "RegisterIsZeroAfterReset(EIND)")]
    [TestCase(0x3E, TestName = "RegisterIsZeroAfterReset(GPIOR0)")]
    [TestCase(0x4A, TestName = "RegisterIsZeroAfterReset(GPIOR1)")]
    [TestCase(0x4B, TestName = "RegisterIsZeroAfterReset(GPIOR2)")]
    [Description("7.6.1 RAMPZ, 7.6.2 EIND, 9.3 GPIOR2:0: \"Initial Value 0\": written by the firmware, zero again after a reset")]
    public void RegisterIsZeroAfterReset(int address)
    {
        var mega = Run($@"
            ldi r16, 1
            sts 0x{address:X2}, r16
            lds r20, 0x{address:X2}
            break");
        Assert.That(mega.Data[20], Is.EqualTo(1), "the write took");
        mega.Reset();
        Assert.That(mega.Data[address], Is.Zero);
    }

    [Test(Description = "8.1: \"Program Counter (PC) is ... 17 bits wide [on the 2560], thus addressing the ... 128K program memory " +
                        "locations\": a NOP at word 0x1FFFF is followed by word 0")]
    public void PcWrapsAfterTheLastFlashWord()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r20, 0xAA
            break");
        mega.Cpu.SetProgramByte(0x3FFFE, 0);
        mega.Cpu.SetProgramByte(0x3FFFF, 0);
        mega.Cpu.Pc = 0x1FFFF;
        mega.RunInstructions(1);
        Assert.That(mega.Cpu.Pc, Is.Zero);
    }

    [Test(Description = "8.1: \"256K bytes ... the Flash is organized as ... 128K x 16\": ELPM reaches the last byte, RAMPZ:Z = 0x3FFFF")]
    public void FlashIs128KWords()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 3
            out 0x3B, r16
            ldi r30, 0xFF
            ldi r31, 0xFF
            elpm r20, Z
            break");
        mega.Cpu.SetProgramByte(0x3FFFF, 0x5C);
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Cpu.ProgramMemory.Length, Is.EqualTo(0x20000));
            Assert.That(mega.Data[20], Is.EqualTo(0x5C));
        });
    }
}
