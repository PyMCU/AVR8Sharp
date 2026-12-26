using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapters 18 (Self-Programming), 22 (Register Summary) and 23 (Instruction Set Summary), on the
/// ATtiny84 preset: the statements the earlier ledgers cited to tests on other chips.
/// </summary>
[TestFixture]
public class Audit4Attiny84SummaryTests
{
    static byte R(AvrTestSimulation sim, int reg) => sim.Cpu.Mmio.Data[reg];

    // The cycles of each of the instructions after the first `skip` ones
    static List<ulong> Cycles(ATtinyX4Simulation sim, int skip, int count)
    {
        sim.RunInstructions(skip);
        var steps = new List<ulong>();
        for (var i = 0; i < count; i++)
        {
            var c = sim.Cpu.Cycles;
            sim.RunInstructions(1);
            steps.Add(sim.Cpu.Cycles - c);
        }
        return steps;
    }

    [TestCase(false, (ushort)0x1234)]
    [TestCase(true, (ushort)0xFFFF)]
    [Description("18.2: \"If the EEPROM is written in the middle of an SPM Page Load operation, all data loaded will be lost\": a word loaded, then an " +
                 "EEPROM write, then the page erase and write: the page holds the erased value")]
    public void EepromWriteLosesTheLoadedPage(bool writeEeprom, ushort expected)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.ExtendedFuse = 0xFE;    // SELFPRGEN
        var eeprom = writeEeprom ? @"
            sbi 0x1C, 2         ; EEMPE
            sbi 0x1C, 1         ; EEPE
        wait:
            sbic 0x1C, 1
            rjmp wait" : "";
        sim.WithAsm(@"
            ldi r30, 0x00
            ldi r31, 0x10       ; byte 0x1000, word 0x800
            ldi r16, 0x34
            mov r0, r16
            ldi r16, 0x12
            mov r1, r16
            ldi r17, 0x01
            out 0x37, r17
            spm                 ; page load
" + eeprom + @"
            ldi r17, 0x03
            out 0x37, r17
            spm                 ; page erase
            ldi r17, 0x05
            out 0x37, r17
            spm                 ; page write
            break");
        for (var i = 0; i < 32; i++) sim.Cpu.ProgramMemory[0x800 + i] = 0;
        sim.RunToBreak(200_000);
        Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo(expected));
    }

    [Test(Description = "22: \"0x10 (0x30) USIBR USI Buffer Register\"; 14.5.2 USIBR bits 7:0 R, initial value 0: a firmware write leaves it unchanged, " +
                        "and it takes USIDR only at a completed transfer")]
    public void UsibrIsReadOnly()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            ldi r16, 0x5A
            out 0x10, r16
            in r17, 0x10
            break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 17), Is.Zero);
            Assert.That(sim.Cpu.ReadData(0x30), Is.Zero);
        });
    }

    // Each row: one instruction on r16 (and r17), SREG before, r16 and SREG after (I T H S V N Z C)
    [TestCase("add r16, r17", 0x7F, 0x01, 0x00, 0x80, 0x2C)]
    [TestCase("adc r16, r17", 0xFF, 0x00, 0x01, 0x00, 0x23)]
    [TestCase("sub r16, r17", 0x00, 0x01, 0x00, 0xFF, 0x35)]
    [TestCase("subi r16, 0x80", 0x00, 0x00, 0x00, 0x80, 0x0D)]
    [TestCase("sbc r16, r17", 0x01, 0x00, 0x03, 0x00, 0x02)]
    [TestCase("sbc r16, r17", 0x01, 0x00, 0x01, 0x00, 0x00)]
    [TestCase("sbci r16, 0x01", 0x02, 0x00, 0x03, 0x00, 0x02)]
    [TestCase("and r16, r17", 0xF0, 0x0F, 0x08, 0x00, 0x02)]
    [TestCase("andi r16, 0x80", 0x80, 0x00, 0x00, 0x80, 0x14)]
    [TestCase("or r16, r17", 0x80, 0x01, 0x00, 0x81, 0x14)]
    [TestCase("ori r16, 0x01", 0x00, 0x00, 0x00, 0x01, 0x00)]
    [TestCase("eor r16, r17", 0x55, 0x55, 0x00, 0x00, 0x02)]
    [TestCase("com r16", 0x00, 0x00, 0x00, 0xFF, 0x15)]
    [TestCase("neg r16", 0x80, 0x00, 0x00, 0x80, 0x0D)]
    [TestCase("neg r16", 0x01, 0x00, 0x00, 0xFF, 0x35)]
    [TestCase("sbr r16, 0x0F", 0xF0, 0x00, 0x00, 0xFF, 0x14)]
    [TestCase("andi r16, 0xF0 ; CBR r16, 0x0F (the assembler lacks the alias)", 0x0F, 0x00, 0x00, 0x00, 0x02)]
    [TestCase("inc r16", 0x7F, 0x00, 0x01, 0x80, 0x0D)]
    [TestCase("dec r16", 0x80, 0x00, 0x00, 0x7F, 0x18)]
    [TestCase("tst r16", 0x00, 0x00, 0x00, 0x00, 0x02)]
    [TestCase("clr r16", 0x55, 0x00, 0x1D, 0x00, 0x03)]
    [TestCase("ser r16", 0x00, 0x00, 0x01, 0xFF, 0x01)]
    [TestCase("cp r16, r17", 0x01, 0x02, 0x00, 0x01, 0x35)]
    [TestCase("cpc r16, r17", 0x02, 0x01, 0x01, 0x02, 0x00)]
    [TestCase("cpc r16, r17", 0x02, 0x01, 0x03, 0x02, 0x02)]
    [TestCase("cpi r16, 0x10", 0x10, 0x00, 0x00, 0x10, 0x02)]
    [TestCase("lsl r16", 0x88, 0x00, 0x00, 0x10, 0x39)]
    [TestCase("lsr r16", 0x01, 0x00, 0x00, 0x00, 0x1B)]
    [TestCase("rol r16", 0x80, 0x00, 0x01, 0x01, 0x19)]
    [TestCase("ror r16", 0x01, 0x00, 0x01, 0x80, 0x15)]
    [TestCase("asr r16", 0x81, 0x00, 0x00, 0xC0, 0x15)]
    [TestCase("swap r16", 0x12, 0x00, 0x00, 0x21, 0x00)]
    [TestCase("bset 6", 0x00, 0x00, 0x00, 0x00, 0x40)]
    [TestCase("bclr 0", 0x00, 0x00, 0x01, 0x00, 0x00)]
    [TestCase("bst r16, 3", 0x08, 0x00, 0x00, 0x08, 0x40)]
    [TestCase("bld r16, 0", 0x00, 0x00, 0x40, 0x01, 0x40)]
    [TestCase("sec", 0x00, 0x00, 0x00, 0x00, 0x01)]
    [TestCase("clz", 0x00, 0x00, 0x02, 0x00, 0x00)]
    [TestCase("mov r16, r17", 0x00, 0xA5, 0x00, 0xA5, 0x00)]
    [TestCase("ldi r16, 0x5A", 0x00, 0x00, 0x00, 0x5A, 0x00)]
    [Description("23 Instruction Set Summary, Arithmetic and Logic, Bit and Bit-test, Data Transfer: each of these takes 1 clock and sets the flags " +
                 "the summary lists (the Operation column's result in Rd)")]
    public void RegisterInstructionsTakeOneCycleAndSetTheirFlags(string instruction, int rd, int rr, int sregIn, int result, int sregOut)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm($"ldi r16, 0x{rd:X2}\nldi r17, 0x{rr:X2}\nldi r18, 0x{sregIn:X2}\nout 0x3F, r18\n{instruction}\nbreak");
        var steps = Cycles(sim, 4, 1);
        Assert.Multiple(() =>
        {
            Assert.That(steps[0], Is.EqualTo(1UL), "cycles");
            Assert.That(R(sim, 16), Is.EqualTo(result), "Rd");
            Assert.That(sim.Cpu.Sreg, Is.EqualTo(sregOut), "SREG");
        });
    }

    [Test(Description = "23: CPSE, SBRC, SBRS, SBIC, SBIS take \"1/2/3\" clocks: 1 with no skip, 2 skipping a one-word instruction, 3 skipping a " +
                        "two-word one; 22 note 2 \"I/O Registers within the address range 0x00 - 0x1F are directly bit-accessible using the SBI, CBI, " +
                        "SBIS, and SBIC instructions\"")]
    public void SkipsTakeOneTwoOrThreeCycles()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            ldi r16, 0x01
            ldi r17, 0x01
            ldi r18, 0x02
            ldi r19, 0x81
            out 0x13, r19       ; GPIOR0
            cpse r16, r18       ; no skip
            cpse r16, r17       ; skips the NOP
            nop
            cpse r16, r17       ; skips the LDS
            lds r20, 0x60
            sbrc r19, 1         ; skips the NOP
            nop
            sbrc r19, 0         ; no skip
            sbrs r19, 7         ; skips the LDS
            lds r20, 0x60
            sbrs r19, 1         ; no skip
            sbic 0x13, 1        ; skips the NOP
            nop
            sbic 0x13, 0        ; no skip
            sbis 0x13, 7        ; skips the LDS
            lds r20, 0x60
            sbis 0x13, 6        ; no skip
            break");
        var steps = Cycles(sim, 5, 12);
        Assert.That(steps, Is.EqualTo(new ulong[] { 1, 2, 3, 2, 1, 3, 1, 2, 1, 3, 1, 1 }));
        sim.RunToBreak();
        Assert.That(R(sim, 20), Is.Zero, "every LDS skipped");
    }

    [Test(Description = "23: BRBS, BRBC and the conditional branches take 1 clock when the condition is false and 2 when true; RJMP 2; RETI 4")]
    public void BranchesJumpsAndReti()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            rjmp main
            rjmp isr            ; INT0
        isr:
            reti
        main:
            sez
            breq a              ; taken
        a:
            brne b              ; not taken
        b:
            brbs 1, c           ; taken
        c:
            brbc 1, d           ; not taken
        d:
            sec
            brcs e              ; taken
        e:
            brcc f              ; not taken
        f:
            rjmp g
        g:
            break");
        var steps = Cycles(sim, 1, 9);
        Assert.That(steps, Is.EqualTo(new ulong[] { 1, 2, 1, 2, 1, 1, 2, 1, 2 }), "SEZ, BREQ, BRNE, BRBS, BRBC, SEC, BRCS, BRCC, RJMP");

        // RETI: an INT0 request, the handler is a lone RETI
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.WithAsm(@"
            rjmp main
            rjmp isr
        isr:
            reti
        main:
            ldi r16, 0x03
            out 0x35, r16
            ldi r16, 0x40
            out 0x3B, r16
            sei
        loop:
            rjmp loop");
        tiny.RunInstructions(6);
        var dispatched = false;
        tiny.Cpu.OnInterruptDispatch += (_, _) => dispatched = true;
        tiny.PortB.SetPinValue(2, true);
        tiny.RunUntil(_ => dispatched, 100);
        tiny.RunUntil(_ => tiny.Cpu.Pc == 2, 10);
        var c = tiny.Cpu.Cycles;
        tiny.RunInstructions(1);
        Assert.That(tiny.Cpu.Cycles - c, Is.EqualTo(4UL), "RETI");
    }

    [Test(Description = "23: LD, ST with X, X+, -X, Y, Y+, -Y, Z, Z+, -Z, LDD and STD with Y+q and Z+q, LDS and STS: 2 clocks each")]
    public void LoadsAndStoresTakeTwoCycles()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            ldi r26, 0x60
            ldi r27, 0x00
            ldi r28, 0x70
            ldi r29, 0x00
            ldi r30, 0x80
            ldi r31, 0x00
            ld r0, X
            ld r0, X+
            ld r0, -X
            st X, r0
            st X+, r0
            st -X, r0
            ld r0, Y
            ld r0, Y+
            ld r0, -Y
            ldd r0, Y+5
            st Y, r0
            st Y+, r0
            st -Y, r0
            std Y+5, r0
            ld r0, Z
            ld r0, Z+
            ld r0, -Z
            ldd r0, Z+5
            st Z, r0
            st Z+, r0
            st -Z, r0
            std Z+5, r0
            lds r0, 0x60
            sts 0x60, r0
            break");
        var steps = Cycles(sim, 6, 24);
        Assert.That(steps, Is.All.EqualTo(2UL));
    }
}
