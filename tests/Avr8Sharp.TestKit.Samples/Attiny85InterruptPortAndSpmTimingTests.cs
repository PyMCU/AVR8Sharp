using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The ATtiny85 preset against the statements of chapters 9, 10 and 19 of its datasheet (Atmel-2586Q) that give a count
/// of clock cycles or a figure with clock edges, pinned with firmware at the cycle before, the cycle of and the cycle
/// after: the write by OUT, STS or SBI in its access cycle C (a store and SBI write in their second cycle), the read by IN
/// in its only cycle and by LDS in its second.
/// </summary>
[TestFixture]
public class Attiny85InterruptPortAndSpmTimingTests
{
    // Data-space addresses
    private const ushort PINB = 0x36, DDRB = 0x37, PCMSK = 0x35, GIFR = 0x5A, MCUCR = 0x55;

    private static ATtiny85Simulation Run(string asm, Action<ATtiny85Simulation>? before = null)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(asm + "\nbreak");
        before?.Invoke(sim);
        sim.RunToBreak(1_000_000);
        return sim;
    }

    private static int[] Bits(ATtiny85Simulation sim, int first, int count, int mask) =>
        Enumerable.Range(first, count).Select(r => (sim.Cpu.ReadData((ushort)r) & mask) != 0 ? 1 : 0).ToArray();

    // Three INs of an I/O address right after the writer: cycles C + 1, C + 2, C + 3
    private static string ThreeIns(int io) => $"in r20, 0x{io:X2}\nin r21, 0x{io:X2}\nin r22, 0x{io:X2}";

    // PB0 an output, PCMSK selects it, r16 = 1
    private static void Pb0Output(ATtiny85Simulation sim)
    {
        sim.Cpu.WriteData(DDRB, 0x01);
        sim.Cpu.WriteData(PCMSK, 0x01);
        sim.Cpu.WriteData(16, 0x01);
    }

    // ── 10.2.4 Figure 10-4 ───────────────────────────────────────────────────────

    [TestCase("out 0x18, r16", TestName = "OUT_PORTB")]
    [TestCase("sts 0x38, r16", TestName = "STS_PORTB")]
    [TestCase("sbi 0x18, 0", TestName = "SBI_PORTB")]
    [TestCase("out 0x16, r16", TestName = "OUT_PINB_toggling_PORTB0")]
    [Description("10.2.4 Figure 10-4 Synchronization when Reading a Software Assigned Pin Value: \"When reading back a software assigned " +
                 "pin value, a nop instruction must be inserted as indicated in Figure 10-4. The out instruction sets the \"SYNC LATCH\" " +
                 "signal at the positive edge of the clock. In this case, the delay tpd through the synchronizer is one system clock " +
                 "period\": written in cycle C, PINB0 reads the old level by IN in C + 1 and the new one in C + 2 and C + 3, and by LDS " +
                 "(its read in its second cycle) in C + 2 and C + 3")]
    public void Software_Assigned_Value_Reaches_Pinb_After_One_Nop(string writer)
    {
        var ins = Run($"{writer}\n{ThreeIns(0x16)}", Pb0Output);
        var lds = Run($"{writer}\nlds r20, 0x36", Pb0Output);
        var nopLds = Run($"{writer}\nnop\nlds r20, 0x36", Pb0Output);
        Assert.Multiple(() =>
        {
            Assert.That(Bits(ins, 20, 3, 1), Is.EqualTo(new[] { 0, 1, 1 }), "IN in C + 1, C + 2, C + 3");
            Assert.That((lds.Cpu.ReadData(20) & 1, nopLds.Cpu.ReadData(20) & 1), Is.EqualTo((1, 1)), "LDS reading in C + 2 and C + 3");
        });
    }

    // ── 10.2.4 Figure 10-3 ───────────────────────────────────────────────────────

    [Test]
    [Description("10.2.4 Figure 10-3: \"The signal value is latched when the system clock goes low. It is clocked into the PINxn Register " +
                 "at the succeeding positive clock edge ... a single signal transition on the pin will be delayed between 1/2 and 1 1/2 " +
                 "system clock period\": a level put on PB0 at the start of cycle T is read by neither IN nor LDS reading in T, and by " +
                 "both reading in T + 1")]
    public void External_Level_Reaches_Pinb_By_Lds_As_By_In()
    {
        ATtiny85Simulation Lds(int nops) => Run(string.Concat(Enumerable.Repeat("nop\n", nops)) + "lds r20, 0x36",
            sim => sim.PortB.SetPinValue(0, true, sim.Cpu.Cycles + 3));
        // LDS after `nops` NOPs reads in cycle start + nops + 1
        var before = Lds(1);
        var at = Lds(2);
        var after = Lds(3);
        var ins = Run("nop\nnop\n" + ThreeIns(0x16), sim => sim.PortB.SetPinValue(0, true, sim.Cpu.Cycles + 3));
        Assert.Multiple(() =>
        {
            Assert.That((before.Cpu.ReadData(20) & 1, at.Cpu.ReadData(20) & 1, after.Cpu.ReadData(20) & 1), Is.EqualTo((0, 0, 1)),
                "LDS reading in T - 1, T, T + 1");
            Assert.That(Bits(ins, 20, 3, 1), Is.EqualTo(new[] { 0, 0, 1 }), "IN in T - 1, T, T + 1");
        });
    }

    // ── 9.2.2 Figure 9-1 ─────────────────────────────────────────────────────────

    [TestCase("out 0x18, r16", TestName = "OUT_PORTB")]
    [TestCase("sts 0x38, r16", TestName = "STS_PORTB")]
    [Description("9.2.2 Figure 9-1 Timing of pin change interrupts: pin_lat takes the change, pin_sync (what PINB reads) one clock edge " +
                 "later, pcint_syn on that edge, pcint_setflag on the next and PCIF on the one after. With PB0 an output (9.2: \"the " +
                 "interrupts will trigger even if the INT0 or PCINT[5:0] pins are configured as outputs\") written in cycle C, the " +
                 "SYNC LATCH takes the level at the edge that ends C (Figure 10-4), pin_sync at the start of C + 2, PCIF at the start of " +
                 "C + 4: IN reads PCIF clear in C + 3 and set in C + 4 and C + 5; LDS likewise")]
    public void Pcif_Rises_At_The_Fourth_Edge_After_A_Port_Write(string writer)
    {
        var ins = Run($"{writer}\nnop\nnop\n{ThreeIns(0x3A)}", Pb0Output);
        var ldsBefore = Run($"{writer}\nnop\nlds r20, 0x5a", Pb0Output);
        var ldsAt = Run($"{writer}\nnop\nnop\nlds r20, 0x5a", Pb0Output);
        Assert.Multiple(() =>
        {
            Assert.That(Bits(ins, 20, 3, 0x20), Is.EqualTo(new[] { 0, 1, 1 }), "IN in C + 3, C + 4, C + 5");
            Assert.That((ldsBefore.Cpu.ReadData(20) & 0x20, ldsAt.Cpu.ReadData(20) & 0x20), Is.EqualTo((0, 0x20)), "LDS reading in C + 3 and C + 4");
        });
    }

    [Test]
    [Description("9.2.2 Figure 9-1 with 10.2.4 Figure 10-3: a level put on PB0 at the start of cycle T is in pin_sync from T + 1, and PCIF " +
                 "is set two edges later, from T + 3: IN and LDS reading in T + 2 find it clear, in T + 3 set")]
    public void Pcif_Rises_Three_Edges_After_An_External_Level()
    {
        void Level(ATtiny85Simulation sim)
        {
            sim.Cpu.WriteData(PCMSK, 0x01);
            sim.PortB.SetPinValue(0, true, sim.Cpu.Cycles + 3);
        }
        // T = start + 3: the INs read in T + 1, T + 2, T + 3
        var ins = Run("nop\nnop\nnop\nnop\n" + ThreeIns(0x3A), Level);
        var ldsBefore = Run("nop\nnop\nnop\nnop\nlds r20, 0x5a", Level);     // reads in start + 5 = T + 2
        var ldsAt = Run("nop\nnop\nnop\nnop\nnop\nlds r20, 0x5a", Level);   // reads in T + 3
        Assert.Multiple(() =>
        {
            Assert.That(Bits(ins, 20, 3, 0x20), Is.EqualTo(new[] { 0, 0, 1 }), "IN in T + 1, T + 2, T + 3");
            Assert.That((ldsBefore.Cpu.ReadData(20) & 0x20, ldsAt.Cpu.ReadData(20) & 0x20), Is.EqualTo((0, 0x20)), "LDS reading in T + 2 and T + 3");
        });
    }

    // ── 9.2 / 9.3.2: INT0 on an output ──────────────────────────────────────────

    [Test]
    [Description("9.2: \"Observe that, if enabled, the interrupts will trigger even if the INT0 or PCINT[5:0] pins are configured as " +
                 "outputs. This feature provides a way of generating a software interrupt\"; 9.3.2 INT0: \"Activity on the pin will cause " +
                 "an interrupt request even if INT0 is configured as an output\": SBI on PORTB2, with PB2 an output and ISC0 = 01, runs " +
                 "the INT0 vector")]
    public void Int0_On_An_Output_Is_A_Software_Interrupt()
    {
        var sim = Run(@"
            rjmp main
            rjmp isr
        .org 0x20
        main:
            sbi 0x17, 2
            ldi r16, 0x01
            out 0x35, r16       ; ISC0 any change
            ldi r16, 0x40
            out 0x3b, r16       ; INT0
            sei
            sbi 0x18, 2
            nop
            nop
            rjmp done
        isr:
            inc r20
            reti
        done:");
        Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(1));
    }

    // ── 9.3.1: pulses and levels ────────────────────────────────────────────────

    [TestCase(1, false), TestCase(1, true), TestCase(2, false), TestCase(2, true), TestCase(3, false), TestCase(3, true)]
    [Description("9.3.1: \"If edge or toggle interrupt is selected, pulses that last longer than one clock period will generate an " +
                 "interrupt\": a pulse of two cycles, low or high, sets INTF0 with ISC0 = 01, 10 and 11")]
    public void Pulse_Of_Two_Clocks_Sets_Intf0(int isc, bool high)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm("loop: rjmp loop");
        sim.PortB.SetPinValue(2, !high);
        sim.Cpu.WriteData(MCUCR, (byte)isc);
        sim.RunCycles(10);
        sim.Cpu.WriteData(GIFR, 0x40);
        Assert.That(sim.Cpu.ReadData(GIFR) & 0x40, Is.Zero, "precondition: INTF0 clear");
        var t = sim.Cpu.Cycles + 3;
        sim.PortB.SetPinValue(2, high, t);
        sim.PortB.SetPinValue(2, !high, t + 2);
        sim.RunCycles(20);
        Assert.That(sim.Cpu.ReadData(GIFR) & 0x40, Is.EqualTo(0x40));
    }

    [TestCase(3, false, TestName = "Released_in_the_last_cycle_of_the_LPM")]
    [TestCase(5, true, TestName = "Held_through_the_cycle_after_the_LPM")]
    [Description("9.3.1: \"If low level interrupt is selected, the low level must be held until the completion of the currently executing " +
                 "instruction to generate an interrupt\". SEI in cycle S (the next instruction runs first), LPM in S + 1 to S + 3, INT0 low " +
                 "from S + 1: released at the start of S + 3, before the LPM completes, no interrupt; held through S + 4, served")]
    public void Low_Level_Must_Be_Held_To_The_End_Of_The_Instruction(int release, bool served)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(@"
            rjmp main
            rjmp isr
        .org 0x20
        main:
            ldi r16, 0x40
            out 0x3b, r16
            sei
            lpm
            nop
            nop
            nop
            break
        isr:
            inc r20
            reti");
        sim.PortB.SetPinValue(2, true);
        sim.RunInstructions(3);
        var s = sim.Cpu.Cycles;
        Assert.That(sim.Cpu.ProgramMemory[sim.Cpu.Pc], Is.EqualTo(0x9478), "precondition: SEI is next, in cycle S");
        sim.PortB.SetPinValue(2, false, s + 1);
        sim.PortB.SetPinValue(2, true, s + (ulong)release);
        sim.RunToBreak();
        Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(served ? 1 : 0));
    }

    // ── 9.2.1: the low level and the start-up time ──────────────────────────────

    [TestCase(5, false, TestName = "Gone_before_the_end_of_the_6_CK_start_up")]
    [TestCase(11, true, TestName = "Held_through_the_start_up_and_the_four_halted_cycles")]
    [Description("9.2.1: \"If the level disappears before the end of the Start-up Time, the MCU will still wake up, but no interrupt will " +
                 "be generated ... If the low level on the interrupt pin is removed before the device has woken up then program execution " +
                 "will not be diverted to the interrupt service routine but continue from the instruction following the SLEEP command\"; " +
                 "7.1: \"The MCU is then halted for four cycles in addition to the start-up time\". Power-down, the preset's RC oscillator " +
                 "(6 CK, Table 6-7); INT0 low from T")]
    public void Low_Level_From_Power_Down_And_The_Start_Up_Time(int release, bool served)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(@"
            rjmp main
            rjmp isr
        .org 0x20
        main:
            ldi r16, 0x30
            out 0x35, r16       ; power-down, ISC0 low level
            ldi r16, 0x40
            out 0x3b, r16
            sei
            sleep
            inc r21
            break
        isr:
            inc r20
            out 0x3b, r1
            reti");
        sim.PortB.SetPinValue(2, true);
        sim.RunInstructions(6);
        sim.RunCycles(100);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "precondition: asleep");
        var t = sim.Cpu.Cycles + 3;
        sim.PortB.SetPinValue(2, false, t);
        sim.PortB.SetPinValue(2, true, t + (ulong)release);
        sim.RunToBreak();
        Assert.That((sim.Cpu.ReadData(20), sim.Cpu.ReadData(21)), Is.EqualTo(((byte)(served ? 1 : 0), (byte)1)), "ISR, then the instruction after SLEEP");
    }

    // ── 19: the SPM and LPM windows ─────────────────────────────────────────────

    [TestCase("out 0x37, r19", 4, true, TestName = "OUT_SPM_in_the_fourth_cycle_erases")]
    [TestCase("out 0x37, r19", 5, false, TestName = "OUT_SPM_in_the_fifth_cycle_does_nothing")]
    [TestCase("sts 0x57, r19", 4, true, TestName = "STS_SPM_in_the_fourth_cycle_erases")]
    [TestCase("sts 0x57, r19", 5, false, TestName = "STS_SPM_in_the_fifth_cycle_does_nothing")]
    [Description("19.1: \"To execute Page Erase, set up the address in the Z-pointer, write \"00000011\" to SPMCSR and execute SPM within " +
                 "four clock cycles after writing SPMCSR\"; 19.9.1 PGERS: \"the next SPM instruction within four clock cycles executes Page " +
                 "Erase\" (the timed sequences take the second access up to the fourth cycle after the write, docs/compat/index.md)")]
    public void Spm_Within_Four_Cycles_Of_The_Spmcsr_Write(string writer, int cycle, bool erases)
    {
        var sim = Run($"ldi r30, 0x40\nclr r31\n{writer}\n" + string.Concat(Enumerable.Repeat("nop\n", cycle - 1)) + "spm", s =>
        {
            s.SelfProgramming.ExtendedFuse = 0xFE;
            s.Cpu.WriteData(19, 0x03);
            s.Cpu.ProgramMemory[0x20] = 0x5555;
        });
        Assert.That(sim.Cpu.ProgramMemory[0x20], Is.EqualTo(erases ? 0xFFFF : 0x5555));
    }

    [TestCase("out 0x37, r19", TestName = "OUT")]
    [TestCase("sts 0x57, r19", TestName = "STS")]
    [Description("19.9.1 SPMEN: \"This bit enables the SPM instruction for the next four clock cycles ... The SPMEN bit will auto-clear ... " +
                 "if no SPM instruction is executed within four clock cycles\"; PGERS \"will auto-clear ... if no SPM instruction is executed " +
                 "within four clock cycles\": written in C, SPMCSR reads 0x03 through C + 4 and 0x00 from C + 5, by IN and by LDS")]
    public void Pgers_And_Spmen_Clear_After_Four_Cycles(string writer)
    {
        void Setup(ATtiny85Simulation s)
        {
            s.SelfProgramming.ExtendedFuse = 0xFE;
            s.Cpu.WriteData(19, 0x03);
        }
        var ins = Run($"{writer}\nnop\nnop\nnop\nin r20, 0x37\nin r21, 0x37", Setup);
        var ldsAt = Run($"{writer}\nnop\nnop\nlds r20, 0x57", Setup);
        var ldsAfter = Run($"{writer}\nnop\nnop\nnop\nlds r20, 0x57", Setup);
        Assert.Multiple(() =>
        {
            Assert.That((ins.Cpu.ReadData(20), ins.Cpu.ReadData(21)), Is.EqualTo(((byte)0x03, (byte)0x00)), "IN in C + 4, C + 5");
            Assert.That((ldsAt.Cpu.ReadData(20), ldsAfter.Cpu.ReadData(20)), Is.EqualTo(((byte)0x03, (byte)0x00)), "LDS reading in C + 4, C + 5");
        });
    }

    [TestCase("out 0x37, r17", 0x09, 3, 0xE2, TestName = "RFLB_OUT_LPM_in_the_third_cycle_reads_the_low_fuse")]
    [TestCase("out 0x37, r17", 0x09, 4, 0xEE, TestName = "RFLB_OUT_LPM_in_the_fourth_cycle_reads_the_flash")]
    [TestCase("sts 0x57, r17", 0x09, 3, 0xE2, TestName = "RFLB_STS_LPM_in_the_third_cycle_reads_the_low_fuse")]
    [TestCase("sts 0x57, r17", 0x09, 4, 0xEE, TestName = "RFLB_STS_LPM_in_the_fourth_cycle_reads_the_flash")]
    [TestCase("out 0x37, r17", 0x21, 3, 0x1E, TestName = "RSIG_OUT_LPM_in_the_third_cycle_reads_signature_byte_0")]
    [TestCase("out 0x37, r17", 0x21, 4, 0xEE, TestName = "RSIG_OUT_LPM_in_the_fourth_cycle_reads_the_flash")]
    [TestCase("sts 0x57, r17", 0x21, 3, 0x1E, TestName = "RSIG_STS_LPM_in_the_third_cycle_reads_signature_byte_0")]
    [TestCase("sts 0x57, r17", 0x21, 4, 0xEE, TestName = "RSIG_STS_LPM_in_the_fourth_cycle_reads_the_flash")]
    [Description("19.6.1: \"Issuing an LPM instruction within three CPU cycles after RFLB and SELFPRGEN bits have been set in SPMCSR will " +
                 "return lock bit values\"; 19.9.1 RSIG: \"Issuing an LPM instruction within three cycles after RSIG and SPMEN bits have been " +
                 "set in SPMCSR will return the selected data\". Z = 0: the low fuse 0xE2 of the preset, signature byte 0x1E; the flash " +
                 "byte there is 0xEE, the low byte of CLR R30")]
    public void Lpm_Within_Three_Cycles_Of_The_Spmcsr_Write(string writer, int command, int cycle, int expected)
    {
        var sim = Run($"clr r30\nclr r31\n{writer}\n" + string.Concat(Enumerable.Repeat("nop\n", cycle - 1)) + "lpm r20, Z",
            s => s.Cpu.WriteData(17, (byte)command));
        Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(expected));
    }

    // ── 19: the page buffer and the Z-pointer ───────────────────────────────────

    // SELFPRGEN programmed; `body` runs, then the subroutines load (R1:R0 at Z), erase and write (page at Z)
    private static ATtiny85Simulation Programmer(string body, Action<ATtiny85Simulation>? before = null) => Run(body + @"
            rjmp done
        load:
            ldi r16, 0x01
            out 0x37, r16
            spm
            ret
        erase:
            ldi r16, 0x03
            out 0x37, r16
            spm
            ret
        write:
            ldi r16, 0x05
            out 0x37, r16
            spm
            ret
        done:", sim =>
    {
        sim.SelfProgramming.ExtendedFuse = 0xFE;
        before?.Invoke(sim);
    });

    private static string Load(int z, int word) =>
        $"ldi r30, 0x{z & 0xFF:X2}\nldi r31, 0x{z >> 8:X2}\nldi r16, 0x{word & 0xFF:X2}\nmov r0, r16\nldi r16, 0x{word >> 8:X2}\nmov r1, r16\nrcall load\n";

    [Test]
    [Description("19: \"The temporary page buffer can be accessed in a random sequence\"; 19.9.1 SPMEN: \"The LSB of the Z-pointer is " +
                 "ignored\": words 3 and 1 of page 1 loaded in that order, word 1 at the odd Z = 0x0043, are both written")]
    public void Buffer_Is_Loaded_In_Any_Order_And_Z0_Is_Ignored()
    {
        var sim = Programmer(Load(0x0046, 0x3333) + Load(0x0043, 0x1111) + "ldi r30, 0x40\nclr r31\nrcall erase\nrcall write");
        Assert.That((sim.Cpu.ProgramMemory[0x21], sim.Cpu.ProgramMemory[0x23]), Is.EqualTo(((ushort)0x1111, (ushort)0x3333)));
    }

    [Test]
    [Description("19.1: \"The page address must be written to PCPAGE in the Z-register. Other bits in the Z-pointer will be ignored during " +
                 "this operation\": a page erase at Z = 0x007F (PCWORD 31 and Z0 set) erases words 0x20 to 0x3F of page 1 and nothing else")]
    public void Page_Erase_Ignores_The_Word_Bits_Of_Z()
    {
        var sim = Programmer("ldi r30, 0x7F\nclr r31\nrcall erase", s =>
        {
            for (var w = 0x1F; w <= 0x40; w++) s.Cpu.ProgramMemory[w] = 0x5555;
        });
        Assert.Multiple(() =>
        {
            Assert.That((sim.Cpu.ProgramMemory[0x1F], sim.Cpu.ProgramMemory[0x40]), Is.EqualTo(((ushort)0x5555, (ushort)0x5555)));
            for (var w = 0x20; w <= 0x3F; w++) Assert.That(sim.Cpu.ProgramMemory[w], Is.EqualTo(0xFFFF), $"word 0x{w:X2}");
        });
    }

    [TestCase(0x03, TestName = "Page_erase")]
    [TestCase(0x05, TestName = "Page_write")]
    [Description("19.9.1 PGWRT: \"The CPU is halted during the entire Page Write operation\"; PGERS the same; SPMEN: \"During Page Erase and " +
                 "Page Write, the SPMEN bit remains high until the operation is completed\"; Table 19-1: 3.7 to 4.5 ms. Halfway through, " +
                 "the program counter is still on the SPM and SPMCSR holds the command; the IN after the SPM runs 3.7 to 4.5 ms after it " +
                 "at 8 MHz and reads SPMCSR clear")]
    public void Page_Operation_Halts_The_Cpu_With_Spmen_High(int command)
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.ExtendedFuse = 0xFE;
        sim.WithAsm($"ldi r30, 0x40\nclr r31\nldi r16, 0x{command:X2}\nout 0x37, r16\nspm\nin r20, 0x37\nbreak");
        sim.RunInstructions(4);
        var spmAt = sim.Cpu.Cycles;
        var spmPc = sim.Cpu.Pc;
        sim.RunCycles(16_000);
        var halfway = (sim.Cpu.Pc, sim.Cpu.ReadData(0x57));
        sim.RunToBreak(1_000_000);
        var elapsed = sim.Cpu.Cycles - spmAt;
        Assert.Multiple(() =>
        {
            Assert.That(halfway, Is.EqualTo((spmPc, (byte)command)), "halted on the SPM, SPMEN high");
            Assert.That(sim.Cpu.ReadData(20), Is.Zero, "SPMCSR clear after");
            Assert.That(elapsed, Is.InRange(8_000_000UL * 37 / 10_000, 8_000_000UL * 45 / 10_000 + 10));
        });
    }

    // ── 10.3.1: the crystal pins ────────────────────────────────────────────────

    [Test]
    [Description("10.3.1 PB4 XTAL2: \"Used as clock pin for all chip clock sources except internal calibrateble RC Oscillator and external " +
                 "clock. When used as a clock pin, the pin can not be used as an I/O pin\"; PB3 XTAL1: \"Used for all chip clock sources " +
                 "except internal calibrateble RC oscillator. When used as a clock pin, the pin can not be used as an I/O pin\": with a " +
                 "crystal (low fuse 0xFF) DDRB = PORTB = 0x18 drives neither pin, while PB1 beside them is driven high")]
    public void Crystal_Pins_Are_Not_Driven_By_The_Port()
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.LowFuse = 0xFF;
        sim.Cpu.WriteData(DDRB, 0x1A);
        sim.Cpu.WriteData(0x38, 0x1A);
        sim.RunCycles(4);
        Assert.Multiple(() =>
        {
            Assert.That(sim.PortB.GetPinState(1), Is.EqualTo(AVR8Sharp.Core.Peripherals.PinState.High), "control: PB1 driven");
            Assert.That(sim.PortB.GetPinState(3), Is.Not.EqualTo(AVR8Sharp.Core.Peripherals.PinState.High), "PB3 not driven");
            Assert.That(sim.PortB.GetPinState(4), Is.Not.EqualTo(AVR8Sharp.Core.Peripherals.PinState.High), "PB4 not driven");
        });
    }

    // ── Table 10-4: DIEOE of PB4 and PB3 ────────────────────────────────────────

    [TestCase(false, 0x00, TestName = "ADC2D_and_ADC3D_disable_the_inputs")]
    [TestCase(true, 0x18, TestName = "PCINT4_and_PCINT3_enabled_keep_the_inputs")]
    [Description("Table 10-4, PB4: DIEOE = PCINT4 • PCIE + ADC2D, PB3: PCINT3 • PCIE + ADC3D (DIEOV read as the other datasheets print it, " +
                 "docs/compat/index.md); 17.13.5 DIDR0 ADC2D/ADC3D: \"the digital input buffer on the corresponding ADC pin is disabled\": " +
                 "with DIDR0 = 0x18 and PB4, PB3 driven high, PINB reads 0 there unless the pin change interrupt of the pin is enabled")]
    public void Didr_On_Pb4_And_Pb3_Yields_To_The_Pin_Change_Interrupt(bool pinChange, int expected)
    {
        var sim = new ATtiny85Simulation();
        if (pinChange)
        {
            sim.Cpu.WriteData(PCMSK, 0x18);
            sim.Cpu.WriteData(0x5B, 0x20);
        }
        sim.Cpu.WriteData(0x34, 0x18);
        sim.PortB.SetPinValue(4, true);
        sim.PortB.SetPinValue(3, true);
        sim.RunCycles(4);
        Assert.That(sim.Cpu.ReadData(PINB) & 0x18, Is.EqualTo(expected));
    }

    [Test]
    [Description("19.5: \"Reading the Fuses and Lock bits from software will also be prevented during the EEPROM write operation\": RFLB " +
                 "written while EEPE is set arms nothing, and the LPM reads the flash")]
    public void Fuse_Read_Is_Prevented_During_An_Eeprom_Write()
    {
        var sim = Run("clr r30\nclr r31\nsbi 0x1c, 2\nsbi 0x1c, 1\nldi r16, 0x09\nout 0x37, r16\nlpm r20, Z\nin r21, 0x37");
        Assert.That((sim.Cpu.ReadData(20), sim.Cpu.ReadData(21)), Is.EqualTo(((byte)0xEE, (byte)0x00)));
    }
}
