using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q-AVR-02/2014) chapters 14 and 15 under the model of time: the IVCE window and its hold of the
/// interrupts with the writes made by OUT and by STS (MCUCR is I/O 0x35, data 0x55) and the reads by IN and by LDS,
/// the pin change flag of Figure 15-1 after a port write, and the low level that must last to the end of the
/// instruction. A write by OUT is in its cycle C, one by STS in its second cycle; a read by IN is in its cycle, one by
/// LDS in its second.
/// </summary>
[TestFixture]
public class Audit5M2560C_InterruptTimingTests
{
    // main at byte 0x200, past the 57 two-word vectors; the handler sits at the vector under test
    private static string Program(string main, int vectorWord, string handler) => $@"
            jmp main
            .org {vectorWord * 2}
            {handler}
            .org 0x200
        main:
            ldi r16, 0x21
            out 0x3E, r16
            ldi r16, 0xFF
            out 0x3D, r16
            {main}
        ";

    private static string Nops(int n) => string.Concat(Enumerable.Repeat("nop\n", n));

    private static string WriteMcucr(bool sts, string register) => sts ? $"sts 0x55, {register}" : $"out 0x35, {register}";

    [TestCase(false, false, 2, 0x02, TestName = "IVSEL by OUT in the third cycle after an IVCE by OUT: taken")]
    [TestCase(false, false, 3, 0x02, TestName = "IVSEL by OUT in the fourth cycle after an IVCE by OUT: taken")]
    [TestCase(false, false, 4, 0x00, TestName = "IVSEL by OUT in the fifth cycle after an IVCE by OUT: ignored")]
    [TestCase(true, true, 1, 0x02, TestName = "IVSEL by STS in the third cycle after an IVCE by STS: taken")]
    [TestCase(true, true, 2, 0x02, TestName = "IVSEL by STS in the fourth cycle after an IVCE by STS: taken")]
    [TestCase(true, true, 3, 0x00, TestName = "IVSEL by STS in the fifth cycle after an IVCE by STS: ignored")]
    [TestCase(false, true, 2, 0x02, TestName = "IVSEL by STS in the fourth cycle after an IVCE by OUT: taken")]
    [TestCase(true, false, 3, 0x02, TestName = "IVSEL by OUT in the fourth cycle after an IVCE by STS: taken")]
    [TestCase(true, false, 4, 0x00, TestName = "IVSEL by OUT in the fifth cycle after an IVCE by STS: ignored")]
    [Description("14.4.1 IVSEL: \"1. Write the Interrupt Vector Change Enable (IVCE) bit to one. 2. Within four cycles, write the desired " +
                 "value to IVSEL while writing a zero to IVCE\"; IVCE: \"IVCE is cleared by hardware four cycles after it is written or when " +
                 "IVSEL is written\"")]
    public void IvselWindow(bool firstSts, bool secondSts, int nops, int expected)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm($@"
            ldi r17, 0x01
            ldi r18, 0x02
            {WriteMcucr(firstSts, "r17")}
            {Nops(nops)}
            {WriteMcucr(secondSts, "r18")}
            in r20, 0x35
            break
        ");
        mega.RunToBreak();
        Assert.That(mega.Cpu.ReadData(20), Is.EqualTo(expected));
    }

    [TestCase(false, false, 2, 0x01, TestName = "IVCE by OUT, read by IN in the third cycle after: one")]
    [TestCase(false, true, 1, 0x01, TestName = "IVCE by OUT, read by LDS in the third cycle after: one")]
    [TestCase(false, true, 2, 0x01, TestName = "IVCE by OUT, read by LDS in the fourth cycle after: one")]
    [TestCase(false, true, 3, 0x00, TestName = "IVCE by OUT, read by LDS in the fifth cycle after: cleared")]
    [TestCase(true, false, 3, 0x01, TestName = "IVCE by STS, read by IN in the fourth cycle after: one")]
    [TestCase(true, false, 4, 0x00, TestName = "IVCE by STS, read by IN in the fifth cycle after: cleared")]
    [TestCase(true, true, 2, 0x01, TestName = "IVCE by STS, read by LDS in the fourth cycle after: one")]
    [TestCase(true, true, 3, 0x00, TestName = "IVCE by STS, read by LDS in the fifth cycle after: cleared")]
    [Description("14.4.1 IVCE: \"IVCE is cleared by hardware four cycles after it is written\"")]
    public void IvceReadBack(bool sts, bool lds, int nops, int expected)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm($@"
            ldi r17, 0x01
            {WriteMcucr(sts, "r17")}
            {Nops(nops)}
            {(lds ? "lds r20, 0x55" : "in r20, 0x35")}
            break
        ");
        mega.RunToBreak();
        Assert.That(mega.Cpu.ReadData(20), Is.EqualTo(expected));
    }

    // INTF0 pending (any edge on PD0, driven as an output) with INT0 enabled, while I is clear
    private const string PendingInt0 = @"
            ldi r16, 0x01
            sts 0x69, r16
            out 0x1D, r16
            sbi 0x0A, 0
            sbi 0x0B, 0
            ldi r17, 0x01
            ldi r18, 0x02
            clr r21
            sei";

    [Test(Description = "14.4.1 IVSEL: \"Interrupts are disabled in the cycle IVCE is set ... If IVSEL is not written, interrupts remain " +
                        "disabled for four cycles\", with IVCE written by STS: the four one-cycle instructions after the STS run before the " +
                        "pending INT0, as after an OUT (S:Audit3M2560D_InterruptsTests.IvceWithoutIvselHoldsInterruptsAndLeavesI)")]
    public void IvceByStsHoldsInterruptsForFourCycles()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(PendingInt0 + @"
            sts 0x55, r17       ; IVCE, in the second cycle of the STS
            inc r21
            inc r21
            inc r21
            inc r21
            inc r21
            inc r21
            break
        ", 0x02, "mov r23, r21\nldi r24, 0xA5\nbreak"));
        mega.RunToBreak();
        Assert.That((mega.Cpu.ReadData(24), mega.Cpu.ReadData(23)), Is.EqualTo(((byte)0xA5, (byte)4)));
    }

    [Test(Description = "14.4.1 IVSEL: \"they remain disabled until after the instruction following the write to IVSEL\", both writes by " +
                        "STS: one INC runs after the IVSEL write, then INT0 is served from the boot section")]
    public void IvselByStsRunsTheNextInstruction()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(PendingInt0 + @"
            sts 0x55, r17
            sts 0x55, r18
            inc r21
            inc r21
            inc r21
            break
        ", 0x02, "break"));
        mega.Cpu.SetProgramWord(0x1F002, 0xEA85);  // ldi r24, 0xA5
        mega.Cpu.SetProgramWord(0x1F003, 0x9598);  // break
        mega.RunToBreak();
        Assert.That((mega.Cpu.Pc, mega.Cpu.ReadData(21), mega.Cpu.ReadData(24)), Is.EqualTo((0x1F003u, (byte)1, (byte)0xA5)));
    }

    [TestCase("nop\nnop\nnop\nnop", TestName = "IVCE hold: four NOPs, then INT0 before the INC")]
    [TestCase("lds r22, 0x0200\nlds r22, 0x0200", TestName = "IVCE hold: two LDS filling cycles 1 to 4, then INT0 before the INC")]
    [TestCase("nop\nnop\nlds r22, 0x0200", TestName = "IVCE hold: two NOPs and an LDS filling cycles 1 to 4, then INT0 before the INC")]
    [TestCase("sts 0x0200, r22\nnop\nnop", TestName = "IVCE hold: an STS and two NOPs filling cycles 1 to 4, then INT0 before the INC")]
    [Description("14.4.1 IVSEL: \"If IVSEL is not written, interrupts remain disabled for four cycles\": whatever instructions fill the " +
                 "four cycles after the IVCE write, the pending INT0 is served at the instruction that starts in the fifth (the project " +
                 "reads the four cycles as those after the write's own, docs/compat/index.md)")]
    public void IvceHoldEndsAfterFourCyclesWhateverFillsThem(string filler)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(PendingInt0 + $@"
            out 0x35, r17       ; IVCE
            {filler}
            inc r21
            inc r21
            break
        ", 0x02, "mov r23, r21\nldi r24, 0xA5\nbreak"));
        mega.RunToBreak();
        Assert.That((mega.Cpu.ReadData(24), mega.Cpu.ReadData(23)), Is.EqualTo(((byte)0xA5, (byte)0)));
    }

    [TestCase("lds r22, 0x0200", TestName = "IVSEL write followed by an LDS: the LDS runs, then INT0")]
    [TestCase("sts 0x0200, r22", TestName = "IVSEL write followed by an STS: the STS runs, then INT0")]
    [Description("14.4.1 IVSEL: \"they remain disabled until after the instruction following the write to IVSEL\", with a two-cycle " +
                 "instruction after the write")]
    public void IvselHoldCoversTheNextInstructionOnly(string next)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(PendingInt0 + $@"
            out 0x35, r17
            out 0x35, r18
            {next}
            inc r21
            break
        ", 0x02, "break"));
        mega.Cpu.SetProgramWord(0x1F002, 0x2F35);  // mov r19, r21
        mega.Cpu.SetProgramWord(0x1F003, 0xEA85);  // ldi r24, 0xA5
        mega.Cpu.SetProgramWord(0x1F004, 0x9598);  // break
        mega.RunToBreak();
        Assert.That((mega.Cpu.ReadData(24), mega.Cpu.ReadData(19)), Is.EqualTo(((byte)0xA5, (byte)0)));
    }

    [TestCase(false, false, 2, 0x00, TestName = "PB0 set by OUT, PCIFR read by IN in the third cycle after: clear")]
    [TestCase(false, false, 3, 0x01, TestName = "PB0 set by OUT, PCIFR read by IN in the fourth cycle after: PCIF0")]
    [TestCase(false, false, 4, 0x01, TestName = "PB0 set by OUT, PCIFR read by IN in the fifth cycle after: PCIF0")]
    [TestCase(true, false, 2, 0x00, TestName = "PB0 set by STS, PCIFR read by IN in the third cycle after: clear")]
    [TestCase(true, false, 3, 0x01, TestName = "PB0 set by STS, PCIFR read by IN in the fourth cycle after: PCIF0")]
    [TestCase(false, true, 1, 0x00, TestName = "PB0 set by OUT, PCIFR read by LDS in the third cycle after: clear")]
    [TestCase(false, true, 2, 0x01, TestName = "PB0 set by OUT, PCIFR read by LDS in the fourth cycle after: PCIF0")]
    [TestCase(true, true, 1, 0x00, TestName = "PB0 set by STS, PCIFR read by LDS in the third cycle after: clear")]
    [TestCase(true, true, 2, 0x01, TestName = "PB0 set by STS, PCIFR read by LDS in the fourth cycle after: PCIF0")]
    [TestCase(true, true, 3, 0x01, TestName = "PB0 set by STS, PCIFR read by LDS in the fifth cycle after: PCIF0")]
    [Description("15.1 Figure 15-1: the pin changes after a rising clock edge (the landing of the port write, the start of cycle C + 1); " +
                 "pin_sync takes it on the next edge, pcint_syn on the same, pcint_setflag on the one after and PCIF rises on the third " +
                 "edge after the change, the start of cycle C + 4. 15: \"the interrupts will trigger even if the INT7:0 or PCINT23:0 pins " +
                 "are configured as outputs\"")]
    public void PinChangeFlagAfterAPortWrite(bool sts, bool lds, int nops, int expected)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm($@"
            ldi r16, 0x01
            sts 0x6B, r16       ; PCMSK0: PCINT0 = PB0
            sbi 0x04, 0         ; PB0 an output
            ldi r17, 0x01
            {(sts ? "sts 0x25, r17" : "out 0x05, r17")}
            {Nops(nops)}
            {(lds ? "lds r20, 0x3B" : "in r20, 0x1B")}
            break
        ");
        mega.RunToBreak();
        Assert.That(mega.Cpu.ReadData(20), Is.EqualTo(expected));
    }

    [TestCase(true, 0x01, TestName = "PCMSK0 cleared after the change was synchronised: PCIF0 still set")]
    [TestCase(false, 0x00, TestName = "PCMSK0 cleared before the change: no flag")]
    [Description("15.1 Figure 15-1: the mask bit (\"PCINT(0) in PCMSK(x)\") gates pcint_in before the pcint_syn flip-flop, so a change " +
                 "already taken into pcint_syn (the second edge after the port write, the start of C + 2) goes on to set PCIF even when " +
                 "the mask bit is cleared after it (an STS landing at the start of C + 3); 15.2.9: \"If PCINT7:0 is cleared, pin change " +
                 "interrupt on the corresponding I/O pin is disabled\"")]
    public void PinChangeMaskIsTakenBeforePcintSyn(bool clearAfter, int expected)
    {
        var before = clearAfter ? "" : "sts 0x6B, r18";
        // after the OUT: the STS lands at the start of C + 3, or two NOPs of the same length
        var after = clearAfter ? "sts 0x6B, r18" : "nop\nnop";
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm($@"
            ldi r16, 0x01
            sts 0x6B, r16       ; PCMSK0: PCINT0 = PB0
            sbi 0x04, 0
            ldi r17, 0x01
            ldi r18, 0x00
            {before}
            out 0x05, r17       ; PB0 high, cycle C
            {after}
            nop
            nop
            in r20, 0x1B
            break
        ");
        mega.RunToBreak();
        Assert.That(mega.Cpu.ReadData(20), Is.EqualTo(expected));
    }

    [TestCase(0, 0, false, TestName = "INT0 low level released in the second cycle of an LDS: no interrupt")]
    [TestCase(0, 1, false, TestName = "INT0 low level released at the end of the last cycle of an LDS: no interrupt")]
    [TestCase(0, 2, true, TestName = "INT0 low level held one cycle past the end of an LDS: served")]
    [TestCase(4, 0, false, TestName = "INT4 low level released in the second cycle of an LDS: no interrupt")]
    [TestCase(4, 2, true, TestName = "INT4 low level held one cycle past the end of an LDS: served")]
    [Description("15.2.1 and 15.2.2: \"If low level interrupt is selected, the low level must be held until the completion of the currently " +
                 "executing instruction to generate an interrupt\". The pin goes low at the start of the LDS's first cycle T and high at " +
                 "the start of cycle T + 1 + k; the LDS completes at the end of T + 1. k = 1, the instant of completion itself, is what " +
                 "the emulator does (a level is in effect from the start of its cycle, docs/compat/index.md), not a statement of the text")]
    public void LowLevelHeldToTheEndOfTheInstruction(int n, int k, bool served)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program($@"
            ldi r16, {1 << n}
            out 0x1D, r16       ; INTn, ISCn1:0 = 00
            sei
            nop
            lds r22, 0x0200
            ldi r23, 0x5A
            break
        ", 2 + 2 * n, "ldi r24, 0xA5\nbreak"));
        var port = n < 4 ? mega.PortD : mega.PortE;
        port.SetPinValue((byte)n, true);
        // to the LDS: JMP, LDI, OUT, LDI, OUT, LDI, OUT, SEI, NOP
        mega.RunInstructions(9);
        var t = mega.Cpu.Cycles;
        Assert.That(mega.Cpu.ProgramMemory[mega.Cpu.Pc], Is.EqualTo(0x9160), "precondition: at the LDS r22");
        port.SetPinValue((byte)n, false, t);
        port.SetPinValue((byte)n, true, t + 1 + (ulong)k);
        mega.RunToBreak();
        Assert.That(mega.Cpu.ReadData(24), Is.EqualTo(served ? 0xA5 : 0x00));
    }
}
