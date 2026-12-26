using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The ATtiny85 preset against statements of its datasheet (Atmel-2586Q, sections 4, 5, 8, 9 and 19) that the third audit's
/// ledger had taken on trust from older tests, most of which run on an ATmega328P configuration: each test here pins the
/// statement on the ATtiny85 itself.
/// </summary>
[TestFixture]
public class Attiny85OnTrustCoreMemoryResetTests
{
    // Data-space addresses (I/O + 0x20)
    private const ushort SREG = 0x5F, GIMSK = 0x5B, GIFR = 0x5A, MCUCR = 0x55, MCUSR = 0x54, PCMSK = 0x35;
    private const ushort EECR = 0x3C, EEDR = 0x3D, EEARL = 0x3E, WDTCR = 0x41;

    private static ATtiny85Simulation Run(string asm)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(asm);
        return sim;
    }

    // ── 4 AVR CPU Core ───────────────────────────────────────────────────────

    [Test]
    [Description("4.2: \"32 general purpose working registers with a single clock cycle access time\"; 4.5: \"each register is also " +
                 "assigned a Data memory address, mapping them directly into the first 32 locations of the user Data Space\"; " +
                 "\"the X-, Y- and Z-pointer registers can be set to index any register in the file\"")]
    public void Register_File_Is_Data_0x00_To_0x1F()
    {
        var sim = Run(@"
            ldi r16, 0xA1
            ldi r23, 0xB2
            clr r27
            ldi r26, 0x10
            ld r0, X            ; r16 through its data address
            ldi r28, 0x05
            clr r29
            st Y, r23           ; r5 through its data address
            lds r6, 0x17        ; r23
            sts 0x07, r16       ; r7
            add r16, r23        ; one clock, result in r16
            break");
        sim.RunInstructions(10);
        var before = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        var addCycles = sim.Cpu.Cycles - before;
        Assert.Multiple(() =>
        {
            Assert.That(new[] { sim.Cpu.ReadData(0), sim.Cpu.ReadData(5), sim.Cpu.ReadData(6), sim.Cpu.ReadData(7) },
                Is.EqualTo(new byte[] { 0xA1, 0xB2, 0xB2, 0xA1 }));
            Assert.That((addCycles, sim.Cpu.ReadData(16)), Is.EqualTo((1UL, (byte)0x53)));
        });
    }

    [Test]
    [Description("4.2: \"Six of the 32 registers can be used as three 16-bit indirect address register pointers for Data Space " +
                 "addressing ... One of the these address pointers can also be used as an address pointer for look up tables in Flash\"; " +
                 "4.5.1: \"these address registers have functions as fixed displacement, automatic increment, and automatic decrement\"; " +
                 "5.2: \"The direct addressing reaches the entire data space. The Indirect with Displacement mode reaches 63 address " +
                 "locations from the base address given by the Y- or Z-register\"")]
    public void Pointers_Address_Data_And_Flash()
    {
        var sim = Run(@"
            ldi r16, 0x11
            ldi r17, 0x22
            ldi r18, 0x33
            ldi r26, 0x60
            clr r27
            st X+, r16          ; 0x60, X = 0x61
            st X+, r17          ; 0x61, X = 0x62
            ld r20, -X          ; 0x61, X = 0x61
            ldi r28, 0x60
            clr r29
            std Y+63, r18       ; 0x9F
            ldi r30, 0x60
            clr r31
            ldd r21, Z+63       ; 0x9F
            ld r22, Z+          ; 0x60, Z = 0x61
            mov r2, r26
            mov r3, r30
            ldi r30, lo8(table)
            ldi r31, hi8(table)
            lpm r23, Z+
            lpm r24, Z
            break
        table: .db 0x5A, 0xC3");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(new[] { sim.Cpu.ReadData(0x60), sim.Cpu.ReadData(0x61), sim.Cpu.ReadData(0x9F) }, Is.EqualTo(new byte[] { 0x11, 0x22, 0x33 }));
            Assert.That(new[] { sim.Cpu.ReadData(20), sim.Cpu.ReadData(21), sim.Cpu.ReadData(22) }, Is.EqualTo(new byte[] { 0x22, 0x33, 0x11 }));
            Assert.That((sim.Cpu.ReadData(2), sim.Cpu.ReadData(3)), Is.EqualTo(((byte)0x61, (byte)0x61)), "X after X+, X+, -X; Z after Z+");
            Assert.That((sim.Cpu.ReadData(23), sim.Cpu.ReadData(24)), Is.EqualTo(((byte)0x5A, (byte)0xC3)), "LPM through Z");
        });
    }

    private static IEnumerable<TestCaseData> SregCases()
    {
        // SREG bits: I T H S V N Z C
        yield return new TestCaseData("ldi r16, 0x7F\nldi r17, 0x01\nadd r16, r17", (byte)0x2C).SetName("ADD_0x7F_0x01_sets_H_V_N");
        yield return new TestCaseData("ldi r16, 0xFF\nldi r17, 0x01\nadd r16, r17", (byte)0x23).SetName("ADD_0xFF_0x01_sets_H_Z_C");
        yield return new TestCaseData("ldi r16, 0x00\nsubi r16, 0x01", (byte)0x35).SetName("SUBI_0x00_0x01_sets_H_S_N_C");
        yield return new TestCaseData("ldi r16, 0x80\nsubi r16, 0x01", (byte)0x38).SetName("SUBI_0x80_0x01_sets_H_S_V");
        yield return new TestCaseData("ldi r16, 0x80\ndec r16", (byte)0x18).SetName("DEC_0x80_sets_S_V");
    }

    [TestCaseSource(nameof(SregCases))]
    [Description("4.2: \"After an arithmetic operation, the Status Register is updated to reflect information about the result of the " +
                 "operation\"; 4.4.1: H half carry, \"S = N xor V\", V two's complement overflow, N negative, Z zero, C carry")]
    public void Status_Register_Follows_The_Result(string asm, byte sreg)
    {
        var sim = Run(asm + "\nin r20, 0x3f\nbreak");
        sim.RunToBreak();
        Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(sreg));
    }

    [Test]
    [Description("4.4.1 T: \"A bit from a register in the Register File can be copied into T by the BST instruction, and a bit in T can be " +
                 "copied into a bit in a register in the Register File by the BLD instruction\"")]
    public void Bst_And_Bld_Go_Through_T()
    {
        var sim = Run(@"
            ldi r16, 0x04
            bst r16, 2
            in r20, 0x3f
            clr r17
            bld r17, 6
            bst r17, 0
            in r21, 0x3f
            ser r18
            bld r18, 3
            break");
        sim.RunToBreak();
        Assert.That(new[] { sim.Cpu.ReadData(20), sim.Cpu.ReadData(17), sim.Cpu.ReadData(21), sim.Cpu.ReadData(18) },
            Is.EqualTo(new byte[] { 0x40, 0x40, 0x02, 0xF7 }), "T set, BLD into bit 6, T cleared (Z from CLR), BLD into bit 3");
    }

    [Test]
    [Description("4.2: \"During interrupts and subroutine calls, the return address Program Counter (PC) is stored on the Stack\"")]
    public void Return_Address_Is_Stored_On_The_Stack()
    {
        var sim = Run(@"
            rjmp main
            rjmp isr            ; INT0
        .org 0x20
        main:
            rcall sub           ; word 0x10, returns to 0x11
            ldi r16, 0x40
            out 0x3b, r16       ; INT0, low level
            sei
        loop:
            rjmp loop
        sub:
            lds r20, 0x25F
            lds r21, 0x25E
            ret
        isr:
            lds r22, 0x25F
            lds r23, 0x25E
            break");
        uint pushed = 0;
        sim.Cpu.OnInterruptDispatch += (_, pc) => pushed = pc;
        sim.PortB.SetPinValue(2, false);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(21) << 8 | sim.Cpu.ReadData(20), Is.EqualTo(0x11), "RCALL: high byte below the low byte");
            Assert.That(sim.Cpu.ReadData(23) << 8 | sim.Cpu.ReadData(22), Is.EqualTo((int)pushed), "interrupt");
            Assert.That(pushed, Is.EqualTo(0x14u), "the loop");
        });
    }

    [Test]
    [Description("4.4 and 4.8: \"The Status Register is not automatically stored when entering an interrupt routine and restored when " +
                 "returning from an interrupt. This must be handled by software\": what the handler leaves in SREG is what the main " +
                 "program sees after RETI, I set")]
    public void Sreg_Is_Neither_Saved_Nor_Restored()
    {
        var sim = Run(@"
            rjmp main
            rjmp isr
        .org 0x20
        main:
            clc
            clt
            ldi r16, 0x40
            out 0x3b, r16       ; INT0, low level
            sei
            nop
            in r20, 0x3f
            break
        isr:
            sec
            set
            out 0x3b, r1        ; INT0 off
            reti");
        sim.PortB.SetPinValue(2, false);
        sim.RunToBreak();
        Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(0xC1), "I, T and C");
    }

    [Test]
    [Description("4.8: \"All interrupts are assigned individual enable bits which must be written logic one together with the Global " +
                 "Interrupt Enable bit in the Status Register in order to enable the interrupt\"")]
    public void Interrupt_Needs_Its_Enable_Bit_And_I()
    {
        var sim = Run(@"
            rjmp main
            rjmp isr
        .org 0x20
        main:
            sei
            nop
            nop
            cli
            ldi r16, 0x40
            out 0x3b, r16       ; INT0 enabled, I clear
            nop
            nop
            sei
            nop
            break
        isr:
            in r20, 0x3a
            break");
        sim.Cpu.WriteData(MCUCR, 0x03);   // rising edge
        sim.PortB.SetPinValue(2, false);
        sim.RunInstructions(1);
        sim.PortB.SetPinValue(2, true);   // INTF0, INT0 masked, I set
        var dispatched = new List<ulong>();
        sim.Cpu.OnInterruptDispatch += (_, _) => dispatched.Add(sim.Cpu.Cycles);
        sim.RunInstructions(8);           // to the second SEI: I alone, then INT0 alone
        var beforeSei = dispatched.Count;
        var flagBeforeSei = sim.Cpu.ReadData(GIFR);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(beforeSei, Is.Zero, "nothing with I alone or INT0 alone");
            Assert.That(flagBeforeSei, Is.EqualTo(0x40), "INTF0 waits");
            Assert.That(dispatched, Has.Count.EqualTo(1), "served once both are set");
            Assert.That(sim.Cpu.ReadData(20), Is.Zero, "INTF0 cleared on vectoring");
        });
    }

    [Test]
    [Description("4.8: \"When an interrupt occurs, the Global Interrupt Enable I-bit is cleared and all interrupts are disabled. The user " +
                 "software can write logic one to the I-bit to enable nested interrupts. All enabled interrupts can then interrupt the " +
                 "current interrupt routine\": a pending PCINT0 waits through the INT0 handler until it sets I")]
    public void Handler_That_Sets_I_Is_Interrupted()
    {
        var sim = Run(@"
            rjmp main
            rjmp int0
            rjmp pcint0
        .org 0x20
        main:
            ldi r16, 0x01
            out 0x15, r16       ; PCMSK: PCINT0
            ldi r16, 0x60
            out 0x3b, r16       ; INT0 (low level) and PCIE
            sei
        loop:
            rjmp loop
        int0:
            out 0x3b, r1        ; INT0 off, PCIE off
            ldi r16, 0x20
            out 0x3b, r16       ; PCIE on again, PCIF pending, I clear
            nop
            nop
            inc r20
            sei
            inc r21
            inc r22
            break
        pcint0:
            mov r23, r20
            mov r24, r21
            mov r25, r22
            in r2, 0x3d
            break");
        sim.PortB.SetPinValue(0, false);
        sim.RunInstructions(4);             // PCMSK written
        sim.PortB.SetPinValue(0, true);     // PCIF
        sim.RunCycles(4);
        sim.PortB.SetPinValue(2, false);    // INT0 low level
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(new[] { sim.Cpu.ReadData(23), sim.Cpu.ReadData(24), sim.Cpu.ReadData(25) }, Is.EqualTo(new byte[] { 1, 1, 0 }),
                "PCINT0 served inside the INT0 handler, after SEI and one more instruction");
            Assert.That(sim.Cpu.ReadData(2), Is.EqualTo(0x5B), "two return addresses on the stack");
        });
    }

    [Test]
    [Description("4.8: \"There are basically two types of interrupts. The first type is triggered by an event that sets the Interrupt Flag. " +
                 "For these interrupts, the Program Counter is vectored to the actual Interrupt Vector in order to execute the interrupt " +
                 "handling routine, and hardware clears the corresponding Interrupt Flag. Interrupt Flags can also be cleared by writing a " +
                 "logic one to the flag bit position(s) to be cleared\"; 9.3.3 INTF0 and PCIF: \"The flag is cleared when the interrupt routine " +
                 "is executed. Alternatively, the flag can be cleared by writing a logical one to it\"")]
    public void Intf0_And_Pcif_Clear_On_Vectoring_Or_By_Writing_One()
    {
        var sim = Run(@"
            rjmp main
            rjmp isr
            rjmp isr
        .org 0x20
        main:
            sei
        loop:
            rjmp loop
        isr:
            in r20, 0x3a
            break");
        sim.Cpu.WriteData(MCUCR, 0x03);     // INT0 rising edge
        sim.Cpu.WriteData(PCMSK, 0x01);
        sim.PortB.SetPinValue(2, false);
        sim.PortB.SetPinValue(0, false);
        sim.RunCycles(10);
        sim.PortB.SetPinValue(2, true);
        sim.PortB.SetPinValue(0, true);
        sim.RunCycles(10);
        var both = sim.Cpu.ReadData(GIFR);
        sim.Cpu.WriteData(GIFR, 0x00);
        var afterZero = sim.Cpu.ReadData(GIFR);
        sim.Cpu.WriteData(GIFR, 0x40);
        var afterIntf0 = sim.Cpu.ReadData(GIFR);
        sim.Cpu.WriteData(GIFR, 0x20);
        var afterPcif = sim.Cpu.ReadData(GIFR);

        sim.PortB.SetPinValue(0, false);    // PCIF again, then served
        sim.RunCycles(10);
        var pending = sim.Cpu.ReadData(GIFR);
        sim.Cpu.WriteData(GIMSK, 0x20);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That((both, afterZero, afterIntf0, afterPcif), Is.EqualTo(((byte)0x60, (byte)0x60, (byte)0x20, (byte)0x00)));
            Assert.That((pending, sim.Cpu.ReadData(20)), Is.EqualTo(((byte)0x20, (byte)0x00)), "PCIF cleared by the vector");
        });
    }

    [Test]
    [Description("4.8: \"The second type of interrupts will trigger as long as the interrupt condition is present. These interrupts do not " +
                 "necessarily have Interrupt Flags. If the interrupt condition disappears before the interrupt is enabled, the interrupt will " +
                 "not be triggered\"; 9.2: \"When the INT0 interrupt is enabled and is configured as level triggered, the interrupt will " +
                 "trigger as long as the pin is held low\"")]
    public void Low_Level_Interrupt_Lasts_While_The_Level_Does()
    {
        var sim = Run(@"
            rjmp main
            rjmp isr
        .org 0x20
        main:
            sei
        loop:
            rjmp loop
        isr:
            inc r20
            reti");
        sim.PortB.SetPinValue(2, true);
        sim.RunInstructions(1);
        // The condition comes and goes while INT0 is disabled
        sim.PortB.SetPinValue(2, false);
        sim.RunCycles(20);
        sim.PortB.SetPinValue(2, true);
        sim.Cpu.WriteData(GIMSK, 0x40);
        sim.RunCycles(200);
        var afterGone = sim.Cpu.ReadData(20);
        // Held low: served again and again
        sim.PortB.SetPinValue(2, false);
        sim.RunCycles(200);
        var whileLow = sim.Cpu.ReadData(20);
        var flag = sim.Cpu.ReadData(GIFR);
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(20);
        var released = sim.Cpu.ReadData(20);
        sim.RunCycles(200);
        Assert.Multiple(() =>
        {
            Assert.That(afterGone, Is.Zero, "gone before enabled: not triggered");
            Assert.That(whileLow, Is.GreaterThan(5), "triggers as long as the pin is held low");
            Assert.That(flag & 0x40, Is.Zero, "no flag");
            Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(released), "stops with the level");
        });
    }

    [Test]
    [Description("4.8: \"When the AVR exits from an interrupt, it will always return to the main program and execute one more instruction " +
                 "before any pending interrupt is served\": with INT0 held low, each RETI lets exactly one INC run")]
    public void One_Main_Instruction_Runs_After_Each_Reti()
    {
        var incs = string.Concat(Enumerable.Repeat("inc r20\n", 40));
        var sim = Run($@"
            rjmp main
            reti
        .org 0x20
        main:
            ldi r16, 0x40
            out 0x3b, r16
            sei
            {incs}
            break");
        sim.PortB.SetPinValue(2, false);
        var atDispatch = new List<byte>();
        sim.Cpu.OnInterruptDispatch += (_, _) => atDispatch.Add(sim.Cpu.ReadData(20));
        sim.RunToBreak();
        // The first INC is the instruction after SEI
        Assert.That(atDispatch.Take(10), Is.EqualTo(Enumerable.Range(1, 10).Select(i => (byte)i)));
    }

    [Test]
    [Description("4.8: \"When using the SEI instruction to enable interrupts, the instruction following SEI will be executed before any " +
                 "pending interrupts\"")]
    public void Instruction_After_Sei_Runs_First()
    {
        var sim = Run(@"
            rjmp main
            rjmp isr
        .org 0x20
        main:
            ldi r16, 0x40
            out 0x3b, r16       ; INT0, low level: pending
            nop
            sei
            inc r20
            inc r21
            break
        isr:
            mov r22, r20
            mov r23, r21
            break");
        sim.PortB.SetPinValue(2, false);
        sim.RunToBreak();
        Assert.That((sim.Cpu.ReadData(22), sim.Cpu.ReadData(23)), Is.EqualTo(((byte)1, (byte)0)));
    }

    [Test]
    [Description("4.8.1: \"The interrupt execution response for all the enabled AVR interrupts is four clock cycles minimum. After four " +
                 "clock cycles the Program Vector address for the actual interrupt handling routine is executed. During this four clock " +
                 "cycle period, the Program Counter is pushed onto the Stack\"")]
    public void Interrupt_Response_Is_Four_Cycles()
    {
        var sim = Run(@"
            rjmp main
            rjmp isr
        .org 0x20
        main:
            ldi r16, 0x40
            out 0x3b, r16
            sei
            nop
            nop
            break
        isr:
            break");
        sim.PortB.SetPinValue(2, false);
        sim.RunInstructions(4);             // RJMP, LDI, OUT, SEI
        var before = sim.Cpu.Cycles;
        sim.RunUntil(s => s.Cpu.Pc == 1, 10);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Cycles - before, Is.EqualTo(1UL + 4), "the NOP after SEI, then four cycles to the vector");
            Assert.That(sim.Cpu.Sp, Is.EqualTo(0x25D), "PC pushed");
        });
    }

    // Cycle at which the Timer0 compare match A vector is dispatched, the CPU asleep in idle or running NOPs
    private static ulong CompareDispatch(bool asleep)
    {
        var nops = string.Concat(Enumerable.Repeat("nop\n", 200));
        var sim = Run($@"
            rjmp main
        .org 0x14               ; word 0x0A, TIMER0_COMPA
            reti
        .org 0x20
        main:
            ldi r16, 100
            out 0x29, r16       ; OCR0A
            ldi r16, 0x10
            out 0x39, r16       ; OCIE0A
            ldi r16, {(asleep ? 0x20 : 0x00)}
            out 0x35, r16       ; SE, idle
            sei
            ldi r16, 0x01
            out 0x33, r16       ; clk/1
            {(asleep ? "sleep" : "")}
            {nops}
            break");
        ulong at = 0;
        sim.Cpu.OnInterruptDispatch += (_, _) => { if (at == 0) at = sim.Cpu.Cycles; };
        sim.RunUntil(_ => at != 0, 1000);
        return at;
    }

    [Test]
    [Description("4.8.1: \"If an interrupt occurs when the MCU is in sleep mode, the interrupt execution response time is increased by four " +
                 "clock cycles. This increase comes in addition to the start-up time from the selected sleep mode\": idle has no start-up " +
                 "time, so the same compare match is served four cycles later than in a run of NOPs")]
    public void Sleep_Adds_Four_Cycles_To_The_Response()
    {
        // The timer starts at the same cycle in both
        Assert.That(CompareDispatch(true) - CompareDispatch(false), Is.EqualTo(4UL));
    }
    // ── 5 AVR Memories ───────────────────────────────────────────────────────

    // At 8 MHz (the preset: RC oscillator, CKDIV8 unprogrammed) 3.4 ms and 1.8 ms are 27,200 and 14,400 cycles
    private const int Atomic = 27_200, Split = 14_400;

    // Writes EECR mode `eepm`, EEARL `address`, EEDR `data`, then EEMPE and EEPE; spins after
    private static string EepromWrite(int eepm, int address, int data, string after = "") => $@"
            ldi r16, {eepm << 4}
            out 0x1c, r16
            ldi r16, {address}
            out 0x1e, r16
            ldi r16, {data}
            out 0x1d, r16
            sbi 0x1c, 2
        start:
            sbi 0x1c, 1
            {after}
        spin:
            rjmp spin";

    // Cycles from the end of the SBI EEPE (its two cycles and the two of halt) to EEPE reading zero, and the byte at `address`
    private static (long Cycles, byte Value) TimeWrite(int eepm, int address, int data, byte old)
    {
        var sim = Run(EepromWrite(eepm, address, data));
        sim.Eeprom.Backend.WriteMemory((uint)address, old);
        sim.RunInstructions(8);
        var start = (long)sim.Cpu.Cycles;
        sim.RunUntil(s => (s.Cpu.ReadData(EECR) & 0x02) == 0, 100_000);
        return ((long)sim.Cpu.Cycles - start, sim.Eeprom.Backend.ReadMemory((uint)address));
    }

    [TestCase(0, 0x0F, 0xF0, 0xF0, Atomic, TestName = "EEPM_00_erases_and_writes_in_3_4_ms")]
    [TestCase(1, 0x12, 0x00, 0xFF, Split, TestName = "EEPM_01_erases_only_in_1_8_ms")]
    [TestCase(2, 0xFF, 0xA5, 0xA5, Split, TestName = "EEPM_10_writes_an_erased_byte_in_1_8_ms")]
    [Description("5.3.2: \"If the EEPMn bits are zero, writing EEPE (within four cycles after EEMPE is written) will trigger the erase/write " +
                 "operation. Both the erase and write cycle are done in one operation ... The EEPE bit remains set until the erase and write " +
                 "operations are completed\"; 5.3.4: \"If the EEPMn bits are 0b01, writing the EEPE ... will trigger the erase operation only\"; " +
                 "5.3.5: \"If the EEPMn bits are 0b10, writing the EEPE ... will trigger the write operation only\"; Table 5-1: 3.4 ms, 1.8 ms, " +
                 "1.8 ms; 5.3.1: \"A self-timing function, however, lets the user software detect when the next byte can be written\"")]
    public void Eeprom_Modes_And_Their_Times(int eepm, int old, int data, int expected, int cycles)
    {
        var (elapsed, value) = TimeWrite(eepm, 0x10, data, (byte)old);
        Assert.Multiple(() =>
        {
            Assert.That(value, Is.EqualTo(expected));
            // The emulator counts the time from the start of the SBI, four cycles before `start`; the poll adds up to two
            Assert.That(elapsed, Is.InRange(cycles - 4, cycles - 2), "EEPE set for the programming time");
        });
    }

    [TestCase(3, true, TestName = "EEPE_three_NOPs_after_EEMPE_writes")]
    [TestCase(4, false, TestName = "EEPE_four_NOPs_after_EEMPE_has_no_effect")]
    [Description("5.5.4 EEMPE: \"When EEMPE is set, setting EEPE within four clock cycles will program the EEPROM at the selected address. " +
                 "If EEMPE is zero, setting EEPE will have no effect\": OUT EEMPE, NOPs, OUT EEPE")]
    public void Eepe_Within_Four_Cycles_Of_Eempe(int nops, bool writes)
    {
        var sim = Run($@"
            ldi r16, 0x10
            out 0x1e, r16
            ldi r16, 0x5A
            out 0x1d, r16
            ldi r17, 0x04
            ldi r18, 0x02
            out 0x1c, r17
            {string.Concat(Enumerable.Repeat("nop\n", nops))}
            out 0x1c, r18
            in r20, 0x1c
        done:
            rjmp done");
        sim.RunMilliseconds(5);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(20) & 0x02, Is.EqualTo(writes ? 0x02 : 0));
            Assert.That(sim.Eeprom.Backend.ReadMemory(0x10), Is.EqualTo(writes ? 0x5A : 0xFF));
        });
    }

    [Test]
    [Description("5.3.2: \"While the device is busy with programming, it is not possible to do any other EEPROM operations\"; 5.5.4 EERE: " +
                 "\"If a write operation is in progress, it is neither possible to read the EEPROM, nor to change the EEAR Register\"; " +
                 "EEPM: \"While EEPE is set, any write to EEPMn will be ignored\"")]
    public void Nothing_Else_While_A_Write_Runs()
    {
        var sim = Run(EepromWrite(0, 0x10, 0x11, @"
            ldi r16, 0x20
            out 0x1e, r16       ; EEARL during the write
            sbi 0x1c, 0         ; EERE during the write
            in r20, 0x1d
            in r21, 0x1e
            ldi r16, 0x10
            out 0x1c, r16       ; EEPM = 01 during the write
            in r22, 0x1c
            ldi r16, 0x22
            out 0x1d, r16
            sbi 0x1c, 2
            sbi 0x1c, 1         ; a second write during the first"));
        sim.Eeprom.Backend.WriteMemory(0x20, 0x77);
        sim.RunUntil(s => s.Cpu.ReadData(EECR) == 0, 100_000);
        sim.RunMilliseconds(5);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(0x11), "EEDR: no read");
            Assert.That(sim.Cpu.ReadData(21), Is.EqualTo(0x10), "EEARL unchanged");
            Assert.That(sim.Cpu.ReadData(22) & 0x30, Is.Zero, "EEPM unchanged");
            Assert.That((sim.Eeprom.Backend.ReadMemory(0x10), sim.Eeprom.Backend.ReadMemory(0x20)), Is.EqualTo(((byte)0x11, (byte)0x77)),
                "one write, at the address it started with");
        });
    }

    [Test]
    [Description("5.5.4 EEPM: \"During reset, the EEPMn bits will be reset to 0b00 unless the EEPROM is busy programming\"")]
    public void Reset_Clears_Eepm_When_Idle()
    {
        var sim = Run("ldi r16, 0x20\nout 0x1c, r16\nbreak");
        sim.RunToBreak();
        var written = sim.Cpu.ReadData(EECR);
        sim.Reset();
        Assert.That((written, sim.Cpu.ReadData(EECR)), Is.EqualTo(((byte)0x20, (byte)0x00)));
    }

    [Test]
    [Description("5.5.4 EEPM: \"During reset, the EEPMn bits will be reset to 0b00 unless the EEPROM is busy programming\": with a reset " +
                 "time-out of 14 CK (BOD enabled, low fuse 0xC2, high fuse 0xDB) the erase still runs at the release")]
    public void Reset_Keeps_Eepm_While_Busy()
    {
        var sim = Run(EepromWrite(1, 0x10, 0x00));
        sim.SelfProgramming.LowFuse = 0xC2;
        sim.SelfProgramming.HighFuse = 0xDB;
        sim.Eeprom.Backend.WriteMemory(0x10, 0x12);
        sim.RunInstructions(8);
        sim.Reset();
        var during = sim.Cpu.ReadData(EECR);
        sim.RunMilliseconds(3);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Cycles, Is.LessThan(1000UL + 24_000), "the short time-out");
            Assert.That(during & 0x32, Is.EqualTo(0x12), "EEPM 01 and EEPE after the reset");
            Assert.That(sim.Eeprom.Backend.ReadMemory(0x10), Is.EqualTo(0xFF), "erased");
        });
    }

    [Test]
    [Description("5.3.6: \"If a reset occurs while a write operation is in progress, the write operation will be completed provided that " +
                 "the power supply voltage is sufficient\"")]
    public void Write_Completes_Across_A_Reset()
    {
        var sim = Run(EepromWrite(0, 0x10, 0x5A));
        sim.RunInstructions(8);
        sim.Reset();
        sim.RunMilliseconds(5);
        Assert.That(sim.Eeprom.Backend.ReadMemory(0x10), Is.EqualTo(0x5A));
    }

    [Test]
    [Description("5.5.4 EERIE: \"The EEPROM Ready Interrupt generates a constant interrupt when Non-volatile memory is ready for " +
                 "programming\": none during a write, then again and again")]
    public void Eeprom_Ready_Interrupt_Is_Constant()
    {
        var sim = Run(@"
            rjmp main
        .org 0x0C               ; word 0x06, EE_RDY
            rjmp isr
        .org 0x20
        main:
            ldi r16, 0x5A
            out 0x1d, r16
            sbi 0x1c, 2
            sbi 0x1c, 1
            sbi 0x1c, 3         ; EERIE
            sei
        loop:
            rjmp loop
        isr:
            inc r20
            reti");
        sim.RunInstructions(7);
        sim.RunCycles(Atomic - 100);
        var duringWrite = sim.Cpu.ReadData(20);
        sim.RunCycles(400);
        Assert.Multiple(() =>
        {
            Assert.That(duringWrite, Is.Zero);
            Assert.That(sim.Cpu.ReadData(20), Is.GreaterThan(5));
        });
    }

    [Test]
    [Description("5.5.2 EEAR: \"The EEPROM data bytes are addressed linearly in the range 0...(128/256/512-1)\"; 5.5.1 EEAR8 \"is the most " +
                 "significant EEPROM address bit of ATtiny85\": EEAR 0x0FF, 0x100 and 0x1FF are three bytes")]
    public void Eeprom_Is_Addressed_Linearly()
    {
        var sim = Run(@"
            clr r17
            ldi r18, 0xFF
            ldi r19, 0x11
            rcall write
            ldi r17, 1
            ldi r18, 0x00
            ldi r19, 0x22
            rcall write
            ldi r18, 0xFF
            ldi r19, 0x33
            rcall write
            break
        done:
            rjmp done
        write:
            sbic 0x1c, 1
            rjmp write
            out 0x1f, r17
            out 0x1e, r18
            out 0x1d, r19
            sbi 0x1c, 2
            sbi 0x1c, 1
            ret");
        sim.RunToBreak(1_000_000);
        sim.RunMilliseconds(4);
        var b = sim.Eeprom.Backend;
        Assert.That(new[] { b.ReadMemory(0xFF), b.ReadMemory(0x100), b.ReadMemory(0x1FF), b.ReadMemory(0x00) },
            Is.EqualTo(new byte[] { 0x11, 0x22, 0x33, 0xFF }));
    }

    [Test]
    [Description("5.4: \"All I/O locations may be accessed by the LD/LDS/LDD and ST/STS/STD instructions ... I/O Registers within the " +
                 "address range 0x00 - 0x1F are directly bit-accessible using the SBI and CBI instructions. In these registers, the value " +
                 "of single bits can be checked by using the SBIS and SBIC instructions ... When using the I/O specific commands IN and OUT, " +
                 "the I/O addresses 0x00 - 0x3F must be used. When addressing I/O Registers as data space using LD and ST instructions, 0x20 " +
                 "must be added to these addresses\"")]
    public void Io_Space_Through_Every_Access()
    {
        var sim = Run(@"
            ldi r16, 0x05
            sts 0x37, r16       ; DDRB as data 0x37
            in r20, 0x17
            sbi 0x17, 1
            cbi 0x17, 0
            lds r21, 0x37
            ldi r26, 0x37
            clr r27
            ld r22, X
            ldi r16, 0x10
            st X, r16
            in r23, 0x17
            clr r24
            sbis 0x17, 4
            inc r24
            sbic 0x17, 3
            inc r24
            break");
        sim.RunToBreak();
        Assert.That(new[] { sim.Cpu.ReadData(20), sim.Cpu.ReadData(21), sim.Cpu.ReadData(22), sim.Cpu.ReadData(23), sim.Cpu.ReadData(24) },
            Is.EqualTo(new byte[] { 0x05, 0x06, 0x06, 0x10, 0x00 }));
    }

    [Test]
    [Description("5.4: \"Some of the Status Flags are cleared by writing a logical one to them. Note that the CBI and SBI instructions will " +
                 "only operate on the specified bit, and can therefore be used on registers containing such Status Flags\": ACI in ACSR " +
                 "(I/O 0x08) survives SBI and CBI of ACIE and is cleared by SBI of its own bit. (ADCSRA is not used: 17.13.2 ADIF says a " +
                 "pending interrupt can be lost \"if the SBI and CBI instructions are used\")")]
    public void Sbi_And_Cbi_Touch_Only_Their_Bit()
    {
        var sim = Run(@"
            nop
        wait:
            sbis 0x08, 4
            rjmp wait
            sbi 0x08, 3         ; ACIE, I clear
            in r20, 0x08
            cbi 0x08, 3
            in r21, 0x08
            sbi 0x08, 4         ; ACI
            in r22, 0x08
            break");
        sim.Comparator.Ain0Volts = 1;
        sim.Comparator.Ain1Volts = 2;
        sim.RunInstructions(4);
        sim.Comparator.Ain0Volts = 3;       // output toggles: ACI (ACIS 00)
        sim.RunToBreak();
        Assert.That(new[] { sim.Cpu.ReadData(20) & 0x18, sim.Cpu.ReadData(21) & 0x18, sim.Cpu.ReadData(22) & 0x18 },
            Is.EqualTo(new[] { 0x18, 0x10, 0x00 }));
    }

    // ── 19 Self-Programming the Flash ────────────────────────────────────────

    [Test]
    [Description("19.4: \"The LPM instruction uses the Z-pointer to store the address. Since this instruction addresses the Flash " +
                 "byte-by-byte, also the LSB (bit Z0) of the Z-pointer is used\"")]
    public void Lpm_Uses_Z0()
    {
        var sim = Run(@"
            ldi r30, 0x00
            ldi r31, 0x02
            lpm r20, Z
            ldi r30, 0x01
            lpm r21, Z
            break");
        sim.Cpu.ProgramMemory[0x100] = 0xC35A;
        sim.RunToBreak();
        Assert.That((sim.Cpu.ReadData(20), sim.Cpu.ReadData(21)), Is.EqualTo(((byte)0x5A, (byte)0xC3)));
    }

    [TestCase(false, 0x1234, TestName = "Loaded_word_is_written_without_an_EEPROM_write")]
    [TestCase(true, 0xFFFF, TestName = "EEPROM_write_during_the_page_load_loses_the_loaded_word")]
    [Description("19.2: \"If the EEPROM is written in the middle of an SPM Page Load operation, all data loaded will be lost\"")]
    public void Eeprom_Write_Loses_The_Loaded_Page(bool eeprom, int expected)
    {
        var sim = Run($@"
            ldi r30, 0x42
            clr r31
            ldi r16, 0x34
            mov r0, r16
            ldi r16, 0x12
            mov r1, r16
            ldi r16, 0x01
            out 0x37, r16
            spm                 ; load word 1 of page 1
            {(eeprom ? "sbi 0x1c, 2\nsbi 0x1c, 1" : "")}
        ee: sbic 0x1c, 1
            rjmp ee
            ldi r30, 0x40
            ldi r16, 0x03
            out 0x37, r16
            spm                 ; erase page 1
            ldi r16, 0x05
            out 0x37, r16
            spm                 ; write page 1
            break");
        sim.SelfProgramming.ExtendedFuse = 0xFE;
        sim.RunToBreak(1_000_000);
        Assert.That(sim.Cpu.ProgramMemory[0x21], Is.EqualTo(expected));
    }
    // ── 8 System Control and Reset, Watchdog ─────────────────────────────────

    // 6 CK of start-up and 14 CK + 64 ms of time-out (Table 6-7, SUT 10, the preset's low fuse 0xE2) at 8 MHz
    private const ulong TimeOut = 6 + 14 + 512_000;

    // 128 kHz watchdog cycles at 8 MHz: 62.5 CPU cycles each, so 2K cycles are 128,000
    private const ulong Wdt2K = 128_000, Wdt1 = 63;

    // Writes `wdtcr` to WDTCR through the timed sequence, then idles in sleep
    private static string Watchdog(int wdtcr, string before = "") => $@"
            {before}
            ldi r16, 0x18
            out 0x21, r16
            ldi r16, {wdtcr}
            out 0x21, r16
        enabled:
            ldi r16, 0x20
            out 0x35, r16       ; SE, idle
        idle:
            sleep
            rjmp idle";

    // The cycles of the reset sequence's passes (at the reset and at the release)
    private static List<ulong> ResetPasses(ATtiny85Simulation sim)
    {
        var passes = new List<ulong>();
        sim.Cpu.OnPeripheralReset += () => passes.Add(sim.Cpu.Cycles);
        return passes;
    }

    [Test]
    [Description("8.1: \"The I/O ports of the AVR are immediately reset to their initial state when a reset source goes active. This does " +
                 "not require any clock source to be running\": PB0, an output driven high, is an input as the reset begins, before any " +
                 "cycle of the time-out has passed")]
    public void Ports_Reset_As_The_Reset_Begins()
    {
        var sim = Run("sbi 0x17, 0\nsbi 0x18, 0\nbreak");
        sim.RunToBreak();
        var driven = sim.PortB.GetPinState(0);
        var at = sim.Cpu.Cycles;
        var asserted = new List<(ulong Cycles, AVR8Sharp.Core.Peripherals.PinState Pb0)>();
        sim.Cpu.OnPeripheralReset += () => asserted.Add((sim.Cpu.Cycles, sim.PortB.GetPinState(0)));
        sim.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(driven, Is.EqualTo(AVR8Sharp.Core.Peripherals.PinState.High));
            Assert.That(asserted[0], Is.EqualTo((at, AVR8Sharp.Core.Peripherals.PinState.Input)), "as the reset is asserted");
        });
    }

    [Test]
    [Description("8.2.2: \"When the applied signal reaches the Reset Threshold Voltage - VRST - on its positive edge, the delay counter starts " +
                 "the MCU after the Time-out period - tTOUT - has expired\"; Table 6-7 SUT 10: 6 CK, 14CK + 64 ms; 8.5.1 EXTRF: \"This bit is " +
                 "set if an External Reset occurs\": the host's reset is the pulse, the first instruction runs tTOUT after it")]
    public void External_Reset_Starts_After_The_Time_Out()
    {
        var sim = Run("nop\nnop\nbreak");
        sim.RunToBreak();
        sim.Cpu.WriteData(MCUSR, 0);
        var at = sim.Cpu.Cycles;
        sim.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Cycles - at, Is.EqualTo(TimeOut));
            Assert.That(sim.Cpu.ReadData(MCUSR), Is.EqualTo(0x02));
        });
    }

    [Test]
    [Description("8.2: \"Watchdog Reset. The MCU is reset when the Watchdog Timer period expires and the Watchdog is enabled\"; 8.2.4: \"When " +
                 "the Watchdog times out, it will generate a short reset pulse of one CK cycle duration. On the falling edge of this pulse, " +
                 "the delay timer starts counting the Time-out period tTOUT\"; 8.4: \"If the reset period expires without another Watchdog " +
                 "Reset, the ATtiny25/45/85 resets and executes from the Reset Vector\"; 8.5.1 WDRF: \"This bit is set if a Watchdog Reset occurs\"")]
    public void Watchdog_Reset_Holds_For_The_Time_Out()
    {
        var sim = Run(Watchdog(0x08, "nop"));
        sim.Cpu.WriteData(MCUSR, 0);
        var passes = ResetPasses(sim);
        sim.RunUntil(s => s.Cpu.Pc == 5, 100);      // WDE written, 16 ms
        var enabledAt = sim.Cpu.Cycles;
        sim.RunCycles((long)(Wdt2K + TimeOut + 100));
        Assert.Multiple(() =>
        {
            Assert.That(passes, Has.Count.EqualTo(2));
            Assert.That(passes[0] - enabledAt, Is.InRange(Wdt2K - Wdt1, Wdt2K + Wdt1), "time-out after 2K cycles of the 128 kHz oscillator");
            Assert.That(passes[1] - passes[0], Is.InRange(TimeOut, TimeOut + 1), "tTOUT, from the end of a one-CK pulse");
            Assert.That(sim.Cpu.ReadData(MCUSR) & 0x08, Is.EqualTo(0x08), "WDRF");
            Assert.That(sim.Cpu.Pc, Is.LessThan(0x10u), "running from the reset vector");
        });
    }

    [Test]
    [Description("8.2: \"Brown-out Reset. The MCU is reset when the supply voltage VCC is below the Brown-out Reset threshold (VBOT) and the " +
                 "Brown-out Detector is enabled\"; 8.5.1: BORF \"is set if a Brown-out Reset occurs\"; WDRF, BORF and EXTRF are each \"reset " +
                 "by a Power-on Reset, or by writing a logic zero to the flag\". The host says when the supply fell (BrownOutReset)")]
    public void Reset_Flags_Name_Their_Source()
    {
        var sim = Run("nop\nbreak");
        sim.SelfProgramming.HighFuse = 0xDC;    // BODLEVEL 100, 4.3 V
        sim.Cpu.WriteData(MCUSR, 0);
        sim.Watchdog.BrownOutReset();
        var brownOut = sim.Cpu.ReadData(MCUSR);
        sim.Cpu.WriteData(MCUSR, 0x0B);         // zero to BORF only
        var borfCleared = sim.Cpu.ReadData(MCUSR);
        sim.Reset();
        var external = sim.Cpu.ReadData(MCUSR);
        sim.Cpu.WriteData(MCUSR, 0x00);
        var allCleared = sim.Cpu.ReadData(MCUSR);
        sim.Reset();
        sim.Watchdog.BrownOutReset();
        sim.Watchdog.PowerOnReset();
        Assert.Multiple(() =>
        {
            Assert.That(brownOut, Is.EqualTo(0x04), "BORF");
            Assert.That(borfCleared, Is.Zero);
            Assert.That(external, Is.EqualTo(0x02), "EXTRF");
            Assert.That(allCleared, Is.Zero);
            Assert.That(sim.Cpu.ReadData(MCUSR), Is.EqualTo(0x01), "a power-on reset clears EXTRF and BORF");
        });
    }

    [Test]
    [Description("8.4: \"The WDR - Watchdog Reset - instruction resets the Watchdog Timer\": a WDR every 10 ms keeps a 16 ms watchdog from " +
                 "resetting; after the last one the reset comes 16 ms later")]
    public void Wdr_Restarts_The_Count()
    {
        var sim = Run(@"
            out 0x34, r1
            ldi r16, 0x18
            out 0x21, r16
            ldi r16, 0x08
            out 0x21, r16       ; WDE, 16 ms
            ldi r20, 10
        again:
            wdr
            ldi r25, 104        ; 104 x 256 x 3 cycles: about 10 ms
        outer:
            clr r24
        inner:
            dec r24
            brne inner
            dec r25
            brne outer
            dec r20
            brne again
            wdr
        last:
            rjmp last");
        var passes = ResetPasses(sim);
        ulong lastWdr = 0;
        sim.RunUntil(s => { if (s.Cpu.ProgramMemory[s.Cpu.Pc] == 0x95A8) lastWdr = s.Cpu.Cycles; return s.Cpu.Pc == 16; }, 2_000_000);
        var beforeLast = passes.Count;
        sim.RunCycles((long)Wdt2K + 100);
        Assert.Multiple(() =>
        {
            Assert.That(beforeLast, Is.Zero, "no reset in about 100 ms of WDRs every 10 ms");
            Assert.That(passes, Has.Count.GreaterThanOrEqualTo(1));
            Assert.That(passes[0] - lastWdr, Is.InRange(Wdt2K - Wdt1, Wdt2K + Wdt1), "16 ms after the last WDR");
        });
    }

    private static IEnumerable<TestCaseData> Prescalers()
    {
        for (var wdp = 0; wdp <= 9; wdp++)
        {
            var wdtcr = 0x08 | (wdp & 7) | (wdp & 8) << 2;
            yield return new TestCaseData(wdtcr, Wdt2K << wdp).SetName($"WDP_{wdp}_is_{2 << wdp}K_cycles");
        }
    }

    [TestCaseSource(nameof(Prescalers))]
    [Description("8.4: \"Ten different clock cycle periods can be selected to determine the reset period\"; Table 8-3: WDP3:0 0000 to 1001 give " +
                 "2K (2048) to 1024K (1048576) cycles of the 128 kHz oscillator (8.4: \"clocked from an On-chip Oscillator which runs at " +
                 "128 kHz\"), 16 ms to 8.0 s")]
    public void Watchdog_Periods_Of_Table_8_3(int wdtcr, ulong cycles)
    {
        var sim = Run(Watchdog(wdtcr, "out 0x34, r1"));
        var passes = ResetPasses(sim);
        sim.RunUntil(s => s.Cpu.Pc == 5, 100);
        var enabledAt = sim.Cpu.Cycles;
        sim.RunCycles((long)cycles - 1000);
        var early = passes.Count;
        sim.RunCycles(2000);
        Assert.Multiple(() =>
        {
            Assert.That(early, Is.Zero);
            Assert.That(passes, Is.Not.Empty);
            Assert.That(passes[0] - enabledAt, Is.InRange(cycles - Wdt1, cycles + Wdt1), "to one cycle of the 128 kHz oscillator, whose phase is free");
        });
    }

    [TestCase(0x00, false, false, TestName = "WDE_0_WDIE_0_stopped")]
    [TestCase(0x40, true, false, TestName = "WDE_0_WDIE_1_interrupt")]
    [TestCase(0x08, false, true, TestName = "WDE_1_WDIE_0_reset")]
    [TestCase(0x48, true, false, TestName = "WDE_1_WDIE_1_interrupt")]
    [Description("Table 8-2 Watchdog Timer Configuration: WDE 0 WDIE 0 stopped, none; 0 1 running, interrupt; 1 0 running, reset; 1 1 " +
                 "running, interrupt; 8.5.2 WDIE: \"the corresponding interrupt is executed instead of a reset if a timeout in the Watchdog " +
                 "Timer occurs\": the first 16 ms time-out (the WDT vector re-enables nothing)")]
    public void Watchdog_Modes_Of_Table_8_2(int wdtcr, bool interrupt, bool reset)
    {
        var sim = Run(@"
            rjmp main
        .org 0x18               ; word 0x0C, WDT
            reti
        .org 0x20
        main:
            out 0x34, r1
            sei" + Watchdog(wdtcr));
        var passes = ResetPasses(sim);
        var vectors = new List<int>();
        sim.Cpu.OnInterruptDispatch += (v, _) => vectors.Add(v);
        sim.RunCycles((long)Wdt2K + 1000);
        Assert.Multiple(() =>
        {
            Assert.That(vectors.Contains(0x0C), Is.EqualTo(interrupt), "WDT interrupt");
            Assert.That(passes.Count > 0, Is.EqualTo(reset), "reset");
        });
    }

    [Test]
    [Description("8.5.2 WDIE: \"If WDE is set, WDIE is automatically cleared by hardware when a time-out occurs. This is useful for keeping " +
                 "the Watchdog Reset security while using the interrupt. After the WDIE bit is cleared, the next time-out will generate a " +
                 "reset\": safety level 1, WDE and WDIE, a handler that does not set WDIE again")]
    public void Wdie_Cleared_At_The_Time_Out_Then_Reset()
    {
        var sim = Run(@"
            rjmp main
        .org 0x18
            reti
        .org 0x20
        main:
            out 0x34, r1
            sei" + Watchdog(0x48));
        var passes = ResetPasses(sim);
        var vectors = new List<ulong>();
        sim.Cpu.OnInterruptDispatch += (v, _) => { if (v == 0x0C) vectors.Add(sim.Cpu.Cycles); };
        sim.RunCycles((long)Wdt2K + 1000);
        var wdtcr = sim.Cpu.ReadData(WDTCR);
        sim.RunCycles((long)Wdt2K);
        Assert.Multiple(() =>
        {
            Assert.That(vectors, Has.Count.EqualTo(1), "the first time-out interrupts");
            Assert.That(wdtcr & 0x48, Is.EqualTo(0x08), "WDIE cleared, WDE kept");
            Assert.That(passes, Is.Not.Empty, "the next one resets");
            Assert.That(passes[0] - vectors[0], Is.InRange(Wdt2K - Wdt1, Wdt2K + Wdt1));
        });
    }

    [Test]
    [Description("8.5.2 WDIF: \"This bit is set when a time-out occurs in the Watchdog Timer and the Watchdog Timer is configured for " +
                 "interrupt. WDIF is cleared by hardware when executing the corresponding interrupt handling vector. Alternatively, WDIF is " +
                 "cleared by writing a logic one to the flag\"")]
    public void Wdif_Set_At_The_Time_Out_And_Cleared_By_The_Vector_Or_A_One()
    {
        var sim = Run(@"
            rjmp main
        .org 0x18
            rjmp isr
        .org 0x20
        main:
            ldi r16, 0x40
            out 0x21, r16       ; WDIE, I clear
        loop:
            rjmp loop
        isr:
            in r20, 0x21
            break");
        sim.RunInstructions(3);
        sim.RunCycles((long)Wdt2K + 100);
        var set = sim.Cpu.ReadData(WDTCR);
        sim.Cpu.WriteData(WDTCR, 0x40);
        var afterZero = sim.Cpu.ReadData(WDTCR);
        sim.Cpu.WriteData(WDTCR, 0xC0);
        var afterOne = sim.Cpu.ReadData(WDTCR);
        sim.RunCycles((long)Wdt2K + 100);
        var again = sim.Cpu.ReadData(WDTCR);
        sim.Cpu.WriteData(SREG, 0x80);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(set & 0xC0, Is.EqualTo(0xC0), "WDIF at the time-out");
            Assert.That(afterZero & 0x80, Is.EqualTo(0x80), "writing zero leaves it");
            Assert.That(afterOne & 0x80, Is.Zero, "writing one clears it");
            Assert.That(again & 0x80, Is.EqualTo(0x80));
            Assert.That(sim.Cpu.ReadData(20) & 0x80, Is.Zero, "cleared by the vector");
        });
    }

    [Test]
    [Description("Table 8-1: WDTON unprogrammed, safety level 1, WDT initial state disabled, disabled by a timed sequence; 8.4.1.1: \"the " +
                 "Watchdog Timer is initially disabled, but can be enabled by writing the WDE bit to one without any restriction. A timed " +
                 "sequence is needed when disabling an enabled Watchdog Timer\"; 8.5.2 WDE: \"WDE can only be cleared if the WDCE bit has " +
                 "logic level one\"")]
    public void Safety_Level_1()
    {
        var sim = Run(@"
            in r20, 0x21
            ldi r16, 0x08
            out 0x21, r16       ; WDE, no sequence
            in r21, 0x21
            out 0x21, r1        ; WDE = 0, no sequence: ignored
            in r22, 0x21
            ldi r16, 0x18
            out 0x21, r16
            out 0x21, r1        ; within four cycles of WDCE
            in r23, 0x21
        done:
            rjmp done");
        sim.Cpu.WriteData(MCUSR, 0);
        var passes = ResetPasses(sim);
        sim.RunUntil(s => s.Cpu.Pc == 10, 100);
        sim.RunCycles(4 * (long)Wdt2K);
        Assert.Multiple(() =>
        {
            Assert.That(new[] { sim.Cpu.ReadData(20), sim.Cpu.ReadData(21) & 0x08, sim.Cpu.ReadData(22) & 0x08, sim.Cpu.ReadData(23) & 0x08 },
                Is.EqualTo(new[] { 0x00, 0x08, 0x08, 0x00 }));
            Assert.That(passes, Is.Empty, "disabled: no reset");
        });
    }

    [Test]
    [Description("8.5.2 WDE: \"In safety level 1, WDE is overridden by WDRF in MCUSR ... This means that WDE is always set when WDRF is set. " +
                 "To clear WDE, WDRF must be cleared before disabling the Watchdog with the procedure described above\"; 8.4.2 the WDT_off " +
                 "example (WDR, MCUSR = 0, WDTCR |= WDCE | WDE, WDTCR = 0) turns it off after a watchdog reset")]
    public void Wdrf_Holds_Wde_Until_Cleared()
    {
        var sim = Run(@"
            in r20, 0x34
            sbrs r20, 3
            rjmp arm            ; power-on: let the watchdog reset the chip
            in r21, 0x21
            ldi r16, 0x18
            out 0x21, r16
            out 0x21, r1        ; the sequence, WDRF still set
            in r22, 0x21
            wdr                 ; WDT_off
            out 0x34, r1
            in r16, 0x21
            ori r16, 0x18
            out 0x21, r16
            ldi r16, 0x00
            out 0x21, r16
            in r23, 0x21
        done:
            rjmp done
        arm:
            ldi r16, 0x18
            out 0x21, r16
            ldi r16, 0x08
            out 0x21, r16
        wait:
            rjmp wait");
        var passes = ResetPasses(sim);
        sim.RunUntil(s => s.Cpu.Pc == 16, 1_000_000);
        sim.RunCycles(4 * (long)Wdt2K);
        Assert.Multiple(() =>
        {
            Assert.That(passes, Has.Count.EqualTo(2), "one watchdog reset, then none");
            Assert.That((sim.Cpu.ReadData(20) & 0x08, sim.Cpu.ReadData(21) & 0x08), Is.EqualTo((0x08, 0x08)), "WDRF, and WDE with it");
            Assert.That(sim.Cpu.ReadData(22) & 0x08, Is.EqualTo(0x08), "WDE stays while WDRF is set");
            Assert.That(sim.Cpu.ReadData(23) & 0x08, Is.Zero, "WDT_off");
        });
    }

    [Test]
    [Description("Table 8-1: WDTON programmed, safety level 2, WDT initial state enabled, always enabled, time-out changed by a timed " +
                 "sequence; 8.4.1.2: \"the Watchdog Timer is always enabled, and the WDE bit will always read as one. A timed sequence is " +
                 "needed when changing the Watchdog Time-out period\"")]
    public void Safety_Level_2()
    {
        var sim = Run(@"
            in r20, 0x21
            ldi r16, 0x01
            out 0x21, r16       ; WDP0 without the sequence: ignored
            in r21, 0x21
            ldi r16, 0x18
            out 0x21, r16
            ldi r16, 0x01
            out 0x21, r16       ; WDP0 (32 ms) through it, WDE written zero
            in r22, 0x21
            wdr
        loop:
            rjmp loop");
        sim.SelfProgramming.HighFuse = 0xCF;
        sim.Reset();
        sim.Cpu.WriteData(MCUSR, 0);
        var passes = ResetPasses(sim);
        sim.RunUntil(s => s.Cpu.Pc == 10, 100);
        var wdrAt = sim.Cpu.Cycles;
        sim.RunCycles(2 * (long)Wdt2K + 100);
        Assert.Multiple(() =>
        {
            Assert.That(new[] { sim.Cpu.ReadData(20) & 0x2F, sim.Cpu.ReadData(21) & 0x2F, sim.Cpu.ReadData(22) & 0x2F },
                Is.EqualTo(new[] { 0x08, 0x08, 0x09 }), "enabled from reset; WDP only through the sequence; WDE reads one");
            Assert.That(passes, Is.Not.Empty, "still enabled");
            Assert.That(passes[0] - wdrAt, Is.InRange(2 * Wdt2K - Wdt1, 2 * Wdt2K + Wdt1), "32 ms");
        });
    }

    // ── 9 Interrupts and External Interrupts ─────────────────────────────────

    [TestCase(0), TestCase(1), TestCase(2), TestCase(3), TestCase(4)]
    [Description("9.2: \"Pin change interrupts PCI will trigger if any enabled PCINT[5:0] pin toggles. The PCMSK Register control which pins " +
                 "contribute to the pin change interrupts\"; 9.3.4: \"If PCINT[5:0] is cleared, pin change interrupt on the corresponding " +
                 "I/O pin is disabled\" (PB5 is RESET under the preset's fuses: PP.Pcint5_On_Pb5)")]
    public void Pcmsk_Selects_The_Pins(int pin)
    {
        byte Toggle(int mask)
        {
            var sim = Run("loop: rjmp loop");
            sim.Cpu.WriteData(PCMSK, (byte)mask);
            sim.PortB.SetPinValue((byte)pin, false);
            sim.RunCycles(10);
            sim.Cpu.WriteData(GIFR, 0x20);
            sim.PortB.SetPinValue((byte)pin, true);
            sim.RunCycles(10);
            return sim.Cpu.ReadData(GIFR);
        }
        Assert.That((Toggle(1 << pin), Toggle(0x3F & ~(1 << pin))), Is.EqualTo(((byte)0x20, (byte)0x00)));
    }

    [TestCase(0x20, TestName = "Idle")]
    [TestCase(0x28, TestName = "ADC_noise_reduction")]
    [TestCase(0x30, TestName = "Power_down")]
    [Description("9.2: \"Pin change interrupts on PCINT[5:0] are detected asynchronously. This implies that these interrupts can be used for " +
                 "waking the part also from sleep modes other than Idle mode\"")]
    public void Pin_Change_Wakes_From_Every_Sleep_Mode(int mcucr)
    {
        var sim = Run($@"
            rjmp main
            reti
            rjmp pcint
        .org 0x20
        main:
            ldi r16, 0x01
            out 0x15, r16
            ldi r16, 0x20
            out 0x3b, r16
            ldi r16, {mcucr}
            out 0x35, r16
            sei
            sleep
            break
        pcint:
            inc r20
            reti");
        sim.PortB.SetPinValue(0, false);
        sim.RunInstructions(8);
        sim.RunCycles(1000);
        var slept = sim.Cpu.IsSleeping;
        sim.PortB.SetPinValue(0, true);
        sim.RunToBreak();
        Assert.That((slept, sim.Cpu.ReadData(20)), Is.EqualTo((true, (byte)1)));
    }

    [TestCase(0x20, true, TestName = "Rising_edge_wakes_from_idle")]
    [TestCase(0x30, false, TestName = "Rising_edge_does_not_wake_from_power_down")]
    [Description("9.2: \"Note that recognition of falling or rising edge interrupts on INT0 requires the presence of an I/O clock\"; 9.2.1: " +
                 "\"The I/O clock is halted in all sleep modes except Idle mode\"")]
    public void Int0_Edge_Needs_The_Io_Clock(int mcucr, bool wakes)
    {
        var sim = Run($@"
            rjmp main
            rjmp isr
        .org 0x20
        main:
            ldi r16, {mcucr | 0x03}
            out 0x35, r16       ; sleep mode, ISC0 rising edge
            ldi r16, 0x40
            out 0x3b, r16
            sei
            sleep
        here:
            rjmp here
        isr:
            inc r20
            reti");
        sim.PortB.SetPinValue(2, false);
        sim.RunInstructions(6);
        sim.RunCycles(1000);
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(100_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(wakes ? 1 : 0));
            Assert.That(sim.Cpu.IsSleeping, Is.EqualTo(!wakes));
            Assert.That(sim.Cpu.ReadData(GIFR) & 0x40, Is.Zero, wakes ? "served" : "the edge was not seen");
        });
    }

    [TestCase(true, TestName = "Level_held_through_the_start_up_is_served")]
    [TestCase(false, TestName = "Level_gone_before_the_end_of_the_start_up_wakes_without_an_interrupt")]
    [Description("9.2.1: \"If the level disappears before the end of the Start-up Time, the MCU will still wake up, but no interrupt will be " +
                 "generated\"; \"If the low level on the interrupt pin is removed before the device has woken up then program execution " +
                 "will not be diverted to the interrupt service routine but continue from the instruction following the SLEEP command\". " +
                 "Low fuse 0xDF: crystal oscillator, 16K CK from power-down (Table 6-13)")]
    public void Low_Level_During_The_Start_Up(bool held)
    {
        var sim = Run(@"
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
            out 0x3b, r1        ; INT0 off
            reti");
        sim.SelfProgramming.LowFuse = 0xDF;
        sim.PortB.SetPinValue(2, true);
        sim.RunInstructions(6);
        sim.RunCycles(1000);
        sim.PortB.SetPinValue(2, false);
        sim.RunCycles(8000);
        var asleep = sim.Cpu.IsSleeping;
        if (!held) sim.PortB.SetPinValue(2, true);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(asleep, Is.True, "still in the 16K CK start-up");
            Assert.That((sim.Cpu.ReadData(20), sim.Cpu.ReadData(21)), Is.EqualTo(((byte)(held ? 1 : 0), (byte)1)));
        });
    }

    [Test]
    [Description("9.2.2 Figure 9-1 Timing of pin change interrupts: the pin is latched and synchronised (pin_sync, what PINB reads), then " +
                 "pcint_syn and pcint_setflag take one clock each, so PCIF rises two clocks after PINB shows the change (here PB0 driven " +
                 "by an OUT: 9.2, \"the interrupts will trigger even if the INT0 or PCINT[5:0] pins are configured as outputs\")")]
    public void Pcif_Rises_Two_Clocks_After_Pinb()
    {
        int[] Reads(int ioAddress, int bit)
        {
            var reads = string.Concat(Enumerable.Range(17, 8).Select(k => $"in r{k}, 0x{ioAddress:X2}\n"));
            var sim = Run($@"
                ldi r16, 0x01
                out 0x15, r16
                out 0x17, r16
                out 0x18, r16
                {reads}
                break");
            sim.RunToBreak();
            return Enumerable.Range(17, 8).Select(k => sim.Cpu.ReadData((ushort)k) >> bit & 1).ToArray();
        }
        var pinb = Reads(0x16, 0);
        var pcif = Reads(0x3A, 5);
        Assert.That(Array.IndexOf(pcif, 1) - Array.IndexOf(pinb, 1), Is.EqualTo(2), $"PINB {string.Join("", pinb)}, PCIF {string.Join("", pcif)}");
    }
}
