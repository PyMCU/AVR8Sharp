using AVR8Sharp.Core;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapters 4 (AVR CPU Core) and 9 (Interrupts), on the ATtiny84 preset: the lines the
/// second audit had read in the code only.
/// </summary>
[TestFixture]
public class Attiny84CpuCoreAndInterruptTests
{
    static ATtinyX4Simulation Run(string asm, int max = 100_000)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(asm + "\nbreak");
        sim.RunToBreak(max);
        return sim;
    }

    static byte R(AvrTestSimulation sim, int reg) => sim.Cpu.Mmio.Data[reg];

    [Test(Description = "4.1: \"a single level pipelining ... enables instructions to be executed in every clock cycle\"; " +
                        "\"The fast-access Register File contains 32 x 8-bit general purpose working registers with a single clock cycle access time\"; " +
                        "4.6 Figure 4-5: \"In a single clock cycle an ALU operation using two register operands is executed\"")]
    public void RegisterOperationsTakeOneCycleEach()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("ldi r16, 3\nldi r17, 4\nadd r16, r17\nmov r18, r16\neor r19, r19\nand r18, r17\nbreak");
        var start = sim.Cpu.Cycles;
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Cycles - start, Is.EqualTo(6UL));
            Assert.That(R(sim, 16), Is.EqualTo(7));
            Assert.That(R(sim, 18), Is.EqualTo(4));
        });
    }

    [Test(Description = "4.1: \"the Z-pointer ... can also be used as an address pointer for look up tables in Flash program memory\"; " +
                        "5.1 \"LPM ... the whole Flash\"; 18.4 \"the LPM instruction ... uses Z0 as a byte select\"; Table 23: LPM 3 cycles")]
    public void ZAddressesFlashTables()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            ldi r30, 0x00
            ldi r31, 0x01
            lpm
            lpm r17, Z+
            lpm r18, Z
            ldi r30, 0xFE
            ldi r31, 0x1F       ; the last word of the 8 KB flash
            lpm r19, Z+
            lpm r20, Z
            break
            .org 0x100
            .byte 0x12, 0x34
        ");
        sim.Cpu.ProgBytes[0x1FFE] = 0xAB;
        sim.Cpu.ProgBytes[0x1FFF] = 0xCD;
        var start = sim.Cpu.Cycles;
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 0), Is.EqualTo(0x12), "LPM: R0 from Z");
            Assert.That(R(sim, 17), Is.EqualTo(0x12));
            Assert.That(R(sim, 18), Is.EqualTo(0x34), "Z0 selects the high byte");
            Assert.That(R(sim, 19), Is.EqualTo(0xAB));
            Assert.That(R(sim, 20), Is.EqualTo(0xCD), "the whole flash");
            Assert.That(sim.Cpu.Cycles - start, Is.EqualTo(4UL * 1 + 5UL * 3));
        });
    }

    [Test(Description = "4.1: \"The I/O memory space contains 64 addresses for CPU peripheral functions ... at the Data Space locations following " +
                        "those of the Register File, 0x20 - 0x5F\"; 5.4 \"When using the I/O specific commands IN and OUT, the I/O addresses 0x00 - " +
                        "0x3F must be used. When addressing I/O Registers as data space using LD and ST instructions, 0x20 must be added\"")]
    public void IoSpaceIsDataSpacePlus0x20()
    {
        var sim = Run(@"
            ldi r16, 0x5A
            out 0x13, r16       ; GPIOR0
            lds r17, 0x33
            ldi r16, 0xA5
            sts 0x35, r16       ; GPIOR2 at I/O 0x15
            in r18, 0x15
            ldi r26, 0x34
            ldi r27, 0
            ldi r16, 0x3C
            st X, r16           ; GPIOR1 (I/O 0x14)
            in r19, 0x14
            ldi r16, 0x77
            out 0x3F, r16       ; SREG
            lds r20, 0x5F
        ");
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 17), Is.EqualTo(0x5A));
            Assert.That(R(sim, 18), Is.EqualTo(0xA5));
            Assert.That(R(sim, 19), Is.EqualTo(0x3C));
            Assert.That(R(sim, 20), Is.EqualTo(0x77));
        });
    }

    [Test(Description = "4.4: \"each register is also assigned a data memory address, mapping them directly into the first 32 locations of the user " +
                        "Data Space ... the X-, Y- and Z-pointer registers can be set to index any register in the file\"")]
    public void PointersIndexTheRegisterFile()
    {
        var sim = Run(@"
            ldi r16, 0x42
            ldi r26, 16
            ldi r27, 0
            ld r17, X           ; r16 by its data address
            ldi r28, 5
            ldi r29, 0
            st Y, r17           ; into r5
            ldi r30, 2
            ldi r31, 0
            ldd r18, Z+3        ; r5
        ");
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 17), Is.EqualTo(0x42));
            Assert.That(R(sim, 5), Is.EqualTo(0x42));
            Assert.That(R(sim, 18), Is.EqualTo(0x42));
        });
    }

    [Test(Description = "4.5: \"The Stack Pointer is decremented by one when data is pushed onto the Stack with the PUSH instruction, and it is decremented " +
                        "by two when the return address is pushed onto the Stack with subroutine call or interrupt. The Stack Pointer is incremented by one " +
                        "when data is popped ... and it is incremented by two when data is popped from the Stack with return from subroutine RET or return " +
                        "from interrupt RETI\"; Table 23: RCALL 3, ICALL 3, RET 4, RETI 4, IJMP 2 cycles")]
    public void CallsAndInterruptsMoveTheStackPointerByTwo()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            rjmp main
            rjmp isr                ; INT0
        main:
            rcall sub               ; word 2
            ldi r30, 8
            ldi r31, 0
            icall                   ; word 5
            ldi r30, 12
            ijmp                    ; word 7
        sub2:
            in r20, 0x3D            ; word 8
            ret
        sub:
            in r18, 0x3D
            ret
            break
        isr:
            in r22, 0x3D
            reti
        ");
        var cpu = sim.Cpu;
        sim.RunInstructions(1);     // RJMP
        // RCALL: 3 cycles, SP - 2 inside, return address word 3
        var c = cpu.Cycles;
        sim.RunInstructions(1);
        Assert.That(cpu.Cycles - c, Is.EqualTo(3UL), "RCALL");
        Assert.That(cpu.Sp, Is.EqualTo(0x25F - 2), "RCALL pushes two bytes");
        Assert.That(cpu.Mmio.Data[0x25F] | cpu.Mmio.Data[0x25E] << 8, Is.EqualTo(3), "return address, low byte at the top");
        c = cpu.Cycles;
        sim.RunInstructions(2);     // IN, RET
        Assert.That(cpu.Cycles - c, Is.EqualTo(5UL), "IN 1 + RET 4");
        Assert.That(cpu.Sp, Is.EqualTo(0x25F));
        sim.RunInstructions(2);     // LDI x2
        c = cpu.Cycles;
        sim.RunInstructions(1);     // ICALL
        Assert.That(cpu.Cycles - c, Is.EqualTo(3UL), "ICALL");
        Assert.That(cpu.Sp, Is.EqualTo(0x25F - 2));
        Assert.That(cpu.Pc, Is.EqualTo(8u));
        sim.RunInstructions(2);     // IN, RET -> word 6
        sim.RunInstructions(1);     // LDI
        c = cpu.Cycles;
        sim.RunInstructions(1);     // IJMP
        Assert.That(cpu.Cycles - c, Is.EqualTo(2UL), "IJMP");
        Assert.That(cpu.Sp, Is.EqualTo(0x25F), "IJMP pushes nothing");
        Assert.That(cpu.Pc, Is.EqualTo(12u));

        // An interrupt pushes two bytes and RETI pops them
        cpu.WriteData(0x55, 0x03);        // INT0 rising
        cpu.WriteData(0x5B, 0x40);
        cpu.WriteData(0x5F, 0x80);
        sim.PortB.SetPinValue(2, true);
        sim.RunInstructions(4);
        Assert.That(R(sim, 22), Is.EqualTo((0x25F - 2) & 0xFF), "SP - 2 in the handler");
    }

    [Test(Description = "4.5: \"The Stack Pointer must be set to point above 0x60\": below the SRAM the emulator stops the run, " +
                        "as docs/compat/index.md says (\"a stack that leaves the RAM\")")]
    public void StackBelowTheSramStopsTheRun()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("ldi r16, 0x60\nout 0x3D, r16\nldi r16, 0\nout 0x3E, r16\npush r16\npush r16\nbreak");
        Assert.That(() => sim.RunToBreak(), Throws.InstanceOf<Exception>());
        Assert.That(sim.Cpu.Sp, Is.EqualTo(0x5F), "the first push at 0x60 is taken");
    }

    [Test(Description = "4.6: \"The AVR CPU is driven by the CPU clock clkCPU, directly generated from the selected clock source for the chip. No internal " +
                        "clock division is used\": with CLKPR at 0 an 8 MHz board runs 8000 cycles per millisecond")]
    public void CpuClockIsTheSourceUndivided()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("loop: rjmp loop");
        var start = sim.Cpu.Cycles;
        sim.RunMilliseconds(1);
        Assert.That(sim.Cpu.Cycles - start, Is.EqualTo(8000UL));
    }

    const string VectorTable = @"
            rjmp main
            rjmp int0_isr       ; 1
            rjmp pcint0_isr     ; 2
            rjmp pcint1_isr     ; 3
        int0_isr:
            inc r20
            mov r21, r20
            in r23, 0x3F
            in r25, 0x3A        ; GIFR in the handler
            reti
        pcint0_isr:
            inc r20
            mov r22, r20
            reti
        pcint1_isr:
            inc r20
            reti
        main:
";

    [Test(Description = "4.1/4.7: \"The interrupts have priority in accordance with their Interrupt Vector position. The lower the Interrupt Vector address, " +
                        "the higher the priority\"; \"RESET has the highest priority, and next is INT0\"; 4.3.1 \"The I-bit is cleared by hardware after an " +
                        "interrupt has occurred, and is set by the RETI instruction\"; 4.7 \"the Flag is cleared by hardware when the interrupt routine is executed\"")]
    public void SimultaneousRequestsAreServedByVectorOrder()
    {
        var sim = Run(VectorTable + @"
            ldi r16, 0x03
            out 0x35, r16       ; INT0 rising
            ldi r16, 0x01
            out 0x12, r16       ; PCMSK0: PCINT0
            ldi r16, 0x50
            out 0x3B, r16       ; GIMSK: INT0, PCIE0
            sbi 0x1A, 0
            sbi 0x17, 2
            sbi 0x1B, 0         ; PA0 high (pin change), as an output
            sbi 0x18, 2         ; PB2 high (INT0 edge), as an output
            nop
            nop
            nop
            nop
            in r26, 0x3A        ; both flags
            sei
            nop
            nop
            in r24, 0x3F
        ");
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 26) & 0x50, Is.EqualTo(0x50), "both pending");
            Assert.That(R(sim, 21), Is.EqualTo(1), "INT0 first");
            Assert.That(R(sim, 22), Is.EqualTo(2), "PCINT0 second");
            Assert.That(R(sim, 23) & 0x80, Is.Zero, "I clear in the handler");
            Assert.That(R(sim, 25) & 0x40, Is.Zero, "INTF0 cleared by the vector");
            Assert.That(R(sim, 24) & 0x80, Is.EqualTo(0x80), "RETI sets I");
        });
    }

    [Test(Description = "4.7: \"All interrupts are assigned individual enable bits which must be written logic one together with the Global Interrupt " +
                        "Enable bit in the Status Register in order to enable the interrupt\"; \"If the interrupt condition occurs while the corresponding " +
                        "interrupt enable bit is cleared, the Interrupt Flag will be set and remembered until the interrupt is enabled\"")]
    public void AnInterruptNeedsItsEnableBitAndI()
    {
        var sim = Run(VectorTable + @"
            ldi r16, 0x03
            out 0x35, r16       ; INT0 rising, GIMSK still 0
            sbi 0x17, 2
            sbi 0x18, 2
            sei
            nop
            nop
            nop
            nop
            mov r10, r20        ; nothing with INT0 masked
            cli
            ldi r16, 0x40
            out 0x3B, r16       ; INT0 enabled, I clear
            nop
            nop
            mov r11, r20        ; nothing with I clear
            sei
            nop
            nop
        ");
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 10), Is.Zero);
            Assert.That(R(sim, 11), Is.Zero);
            Assert.That(R(sim, 20), Is.EqualTo(1), "remembered, served once both are set");
        });
    }

    [Test(Description = "4.7: \"When using the CLI instruction to disable interrupts, the interrupts will be immediately disabled. No interrupt will be " +
                        "executed after the CLI instruction, even if it occurs simultaneously with the CLI instruction\"")]
    public void CliDisablesAtOnce()
    {
        var sim = Run(VectorTable + @"
            ldi r16, 0x03
            out 0x35, r16
            ldi r16, 0x40
            out 0x3B, r16
            sbi 0x17, 2
            sbi 0x18, 2
            nop
            nop
            nop
            sei
            cli                 ; runs after SEI, before the pending INT0
            nop
            nop
            in r27, 0x3A
        ");
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 20), Is.Zero, "no interrupt after CLI");
            Assert.That(R(sim, 27) & 0x40, Is.EqualTo(0x40), "INTF0 still set");
        });
    }

    [Test(Description = "4.7: \"The user software can write logic one to the I-bit to enable nested interrupts. All enabled interrupts can then interrupt " +
                        "the current interrupt routine\"")]
    public void SeiInAHandlerNestsInterrupts()
    {
        var sim = Run(@"
            rjmp main
            rjmp int0_isr       ; 1
            rjmp pcint0_isr     ; 2
        int0_isr:
            sei
            sbi 0x1B, 0         ; PA0 high: a PCINT0 request
            nop
            nop
            nop
            nop
            nop
            inc r20
            mov r21, r20        ; INT0 handler ends second
            reti
        pcint0_isr:
            inc r20
            mov r22, r20
            reti
        main:
            ldi r16, 0x03
            out 0x35, r16
            ldi r16, 0x01
            out 0x12, r16
            ldi r16, 0x50
            out 0x3B, r16
            sbi 0x1A, 0
            sbi 0x17, 2
            sei
            sbi 0x18, 2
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
        ");
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 22), Is.EqualTo(1), "PCINT0 served inside the INT0 handler");
            Assert.That(R(sim, 21), Is.EqualTo(2));
        });
    }

    [Test(Description = "4.7: \"The second type of interrupts will trigger as long as the interrupt condition is present. These interrupts do not " +
                        "necessarily have Interrupt Flags\"; 9.3.3 INTF0 \"always cleared when INT0 is configured as a level interrupt\"; " +
                        "9.3.1 \"the low level must be held until the completion of the currently executing instruction to generate an interrupt\"")]
    public void LowLevelInt0TriggersWhileThePinIsLow()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            rjmp main
            rjmp isr
        isr:
            inc r20
            in r21, 0x3A
            reti
        main:
            ldi r16, 0x40
            out 0x3B, r16       ; INT0, ISC 00 low level
            sei
        loop:
            inc r22
            rjmp loop
        ");
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(200);
        Assert.That(R(sim, 20), Is.Zero, "high: no request");
        sim.PortB.SetPinValue(2, false);
        sim.RunCycles(500);
        var entries = R(sim, 20);
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(20);
        var afterHigh = R(sim, 20);
        sim.RunCycles(500);
        Assert.Multiple(() =>
        {
            Assert.That(entries, Is.GreaterThan(10), "re-entered while low");
            Assert.That(R(sim, 21) & 0x40, Is.Zero, "no flag in level mode");
            Assert.That(R(sim, 20), Is.EqualTo(afterHigh), "stops once high");
        });
    }

    [Test(Description = "4.7.1: \"If an interrupt occurs during execution of a multi-cycle instruction, this instruction is completed before the interrupt " +
                        "is served\": a Timer0 compare request in the middle of a run of three-cycle LPMs returns to the LPM after the one it hit")]
    public void MultiCycleInstructionCompletesBeforeTheInterrupt()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            rjmp main
            .org 0x12
            rjmp isr            ; TIM0_COMPA, vector 9
        isr:
            pop r21
            pop r22
            break
        main:
            ldi r16, 0x02
            out 0x39, r16       ; OCIE0A
            ldi r16, 40
            out 0x36, r16       ; OCR0A
            ldi r30, 0
            ldi r31, 0
            sei
            ldi r16, 0x01
            out 0x33, r16       ; clk/1
            lpm
            lpm
            lpm
            lpm
            lpm
            lpm
            lpm
            lpm
            lpm
            lpm
            lpm
            lpm
            lpm
            lpm
            lpm
            lpm
            lpm
            lpm
            lpm
            lpm
            rjmp main
        ");
        sim.RunToBreak();
        var ret = R(sim, 21) << 8 | R(sim, 22);
        var firstLpm = Array.IndexOf(sim.Cpu.ProgramMemory, (ushort)0x95C8);
        Assert.Multiple(() =>
        {
            Assert.That(ret, Is.GreaterThan(firstLpm), "hit inside the LPM run");
            Assert.That(sim.Cpu.ProgramMemory[ret], Is.EqualTo((ushort)0x95C8), "the next LPM: the one it hit completed");
        });
    }

    private static IEnumerable<TestCaseData> Vectors()
    {
        TestCaseData V(int vector, string name, Action<ATtinyX4Simulation> setup) => new TestCaseData(vector, setup).SetName($"Vector{vector}_{name}");
        yield return V(1, "INT0", s => { s.Cpu.WriteData(0x55, 3); s.Cpu.WriteData(0x5B, 0x40); s.PortB.SetPinValue(2, true); });
        yield return V(2, "PCINT0", s => { s.Cpu.WriteData(0x32, 1); s.Cpu.WriteData(0x5B, 0x10); s.PortA.SetPinValue(0, true); });
        yield return V(3, "PCINT1", s => { s.Cpu.WriteData(0x40, 1); s.Cpu.WriteData(0x5B, 0x20); s.PortB.SetPinValue(0, true); });
        yield return V(4, "WDT", s => s.Cpu.WriteData(0x41, 0x40));
        yield return V(5, "TIM1_CAPT", s => { s.PortA.SetPinValue(7, true); s.Cpu.WriteData(0x2C, 0x20); s.Cpu.WriteData(0x4E, 0x41); s.RunCycles(20); s.PortA.SetPinValue(7, false); s.PortA.SetPinValue(7, true); });
        yield return V(6, "TIM1_COMPA", s => { s.Cpu.WriteData(0x4A, 20); s.Cpu.WriteData(0x2C, 0x02); s.Cpu.WriteData(0x4E, 0x01); });
        yield return V(7, "TIM1_COMPB", s => { s.Cpu.WriteData(0x48, 20); s.Cpu.WriteData(0x2C, 0x04); s.Cpu.WriteData(0x4E, 0x01); });
        yield return V(8, "TIM1_OVF", s => { s.Cpu.WriteData(0x4D, 0xFF); s.Cpu.WriteData(0x4C, 0xF0); s.Cpu.WriteData(0x2C, 0x01); s.Cpu.WriteData(0x4E, 0x01); });
        yield return V(9, "TIM0_COMPA", s => { s.Cpu.WriteData(0x56, 20); s.Cpu.WriteData(0x59, 0x02); s.Cpu.WriteData(0x53, 0x01); });
        yield return V(10, "TIM0_COMPB", s => { s.Cpu.WriteData(0x5C, 20); s.Cpu.WriteData(0x59, 0x04); s.Cpu.WriteData(0x53, 0x01); });
        yield return V(11, "TIM0_OVF", s => { s.Cpu.WriteData(0x52, 0xF0); s.Cpu.WriteData(0x59, 0x01); s.Cpu.WriteData(0x53, 0x01); });
        yield return V(12, "ANA_COMP", s => { s.Comparator.Ain0Volts = 1; s.Comparator.Ain1Volts = 2; s.Cpu.WriteData(0x28, 0x08); s.RunCycles(10); s.Comparator.Ain0Volts = 3; s.Comparator.Update(); });
        yield return V(13, "ADC", s => s.Cpu.WriteData(0x26, 0xC8 | 0x02));
        yield return V(14, "EE_RDY", s => s.Cpu.WriteData(0x3C, 0x08));
        yield return V(15, "USI_STR", s => { s.PortA.SetPinValue(6, true); s.PortA.SetPinValue(4, true); s.Cpu.WriteData(0x2D, 0xA0); s.RunCycles(5); s.PortA.SetPinValue(6, false); });
        yield return V(16, "USI_OVF", s => { s.Cpu.WriteData(0x2E, 0x0F); s.Cpu.WriteData(0x2D, 0x40); s.Cpu.WriteData(0x2D, 0x42); });
    }

    [TestCaseSource(nameof(Vectors))]
    [Description("9.1 Table 9-1: the program address of each interrupt vector (0x0001 INT0 ... 0x0010 USI_OVF), one word per vector")]
    public void EachSourceTakesItsVector(int vector, Action<ATtinyX4Simulation> setup)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("sei\nloop: rjmp loop");
        var dispatched = new List<int>();
        sim.Cpu.OnInterruptDispatch += (address, _) => dispatched.Add(address);
        sim.RunInstructions(1);
        setup(sim);
        sim.RunUntil(_ => dispatched.Count > 0, 400_000);
        Assert.That(dispatched[0], Is.EqualTo(vector));
    }

    [Test(Description = "9.1: \"If the program never enables an interrupt source, the Interrupt Vectors are not used, and regular program code can be " +
                        "placed at these locations\"; 8.1 \"the instruction placed at the Reset Vector must be a RJMP\"")]
    public void UnusedVectorsHoldCode()
    {
        var sim = Run("ldi r16, 1\nldi r17, 2\nldi r18, 3\nadd r16, r17\nadd r16, r18\nnop\nnop\nnop\nnop\nnop\nnop\nnop\nnop\nnop\nnop\nnop\nnop\nldi r19, 9");
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 16), Is.EqualTo(6));
            Assert.That(R(sim, 19), Is.EqualTo(9));
        });
    }

    [Test(Description = "9.3.1: \"If edge or toggle interrupt is selected, pulses that last longer than one clock period will generate an interrupt\": " +
                        "a two-cycle high pulse on INT0 sets INTF0 in each edge mode")]
    public void PulseLongerThanOneClockSetsIntf0([Values(1, 2, 3)] int isc)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(0x55, (byte)isc);
        cpu.Cycles += 4; cpu.Tick();
        var start = cpu.Cycles;
        sim.PortB.SetPinValue(2, true, start + 1);
        sim.PortB.SetPinValue(2, false, start + 3);
        for (var i = 0; i < 8; i++) { cpu.Cycles++; cpu.Tick(); }
        Assert.That(cpu.ReadData(0x5A) & 0x40, Is.EqualTo(0x40));
    }

    [Test(Description = "9.3.4/9.3.5: \"Each PCINT11:8 [PCINT7:0] bit selects whether pin change interrupt is enabled on the corresponding I/O pin ... " +
                        "If PCINTn is cleared, pin change interrupt on the corresponding I/O pin is disabled\"; 9.2 \"Pin change 0 interrupts PCI0 will trigger " +
                        "if any enabled PCINT7:0 pin toggles. Pin change 1 interrupts PCI1 will trigger if any enabled PCINT11:8 pin toggles\"")]
    public void EachPcmskBitEnablesItsOwnPin([Range(0, 11)] int pcint)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.HighFuse = 0x5F;    // RSTDISBL programmed: PB3 is PCINT11
        var cpu = sim.Cpu;
        var port = pcint < 8 ? sim.PortA : sim.PortB;
        var pin = (byte)(pcint & 7);
        var mask = (ushort)(pcint < 8 ? 0x32 : 0x40);
        var flag = pcint < 8 ? 0x10 : 0x20;
        cpu.WriteData(mask, (byte)~(1 << pin));     // every other pin of the group
        port.SetPinValue(pin, true);
        cpu.Cycles += 4; cpu.Tick();
        var masked = cpu.ReadData(0x5A);
        cpu.WriteData(mask, (byte)(1 << pin));
        port.SetPinValue(pin, false);
        cpu.Cycles += 4; cpu.Tick();
        Assert.Multiple(() =>
        {
            Assert.That(masked & 0x30, Is.Zero, "masked: no flag");
            Assert.That(cpu.ReadData(0x5A) & 0x30, Is.EqualTo(flag), "enabled: its group's flag only");
        });
    }

    [Test(Description = "22 note 3 / 5.4: \"unlike most other AVRs, the CBI and SBI instructions will only operation the specified bit, and can therefore be " +
                        "used on registers containing such Status Flags\": SBI of ACIE leaves ACI set, SBI of TOV1 clears TOV1 and leaves OCF1A")]
    public void SbiActsOnTheSpecifiedFlagOnly()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.Comparator.Ain0Volts = 1;
        sim.Comparator.Ain1Volts = 2;
        cpu.WriteData(0x4A, 10);                    // OCR1A
        cpu.WriteData(0x4E, 0x01);                  // Timer1 clk/1, normal mode
        sim.Comparator.Ain0Volts = 3;
        sim.Comparator.Update();
        sim.WithAsm("loop: rjmp loop");
        sim.RunCycles(0x10000 + 20);                // TOV1 and OCF1A both set
        sim.WithAsm("sbi 0x08, 3\nsbi 0x0B, 0\nin r17, 0x08\nin r18, 0x0B\nbreak");
        sim.Cpu.Pc = 0;
        var before = (cpu.ReadData(0x28), cpu.ReadData(0x2B));
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(before.Item1 & 0x10, Is.EqualTo(0x10), "ACI set before");
            Assert.That(before.Item2 & 0x03, Is.EqualTo(0x03), "TOV1 and OCF1A set before");
            Assert.That(R(sim, 17) & 0x18, Is.EqualTo(0x18), "ACIE set, ACI kept");
            Assert.That(R(sim, 18) & 0x03, Is.EqualTo(0x02), "TOV1 cleared, OCF1A kept");
        });
    }
}
