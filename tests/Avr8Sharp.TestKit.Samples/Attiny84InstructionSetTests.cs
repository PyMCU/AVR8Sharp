using AVR8Sharp.Core;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapter 23, Instruction Set Summary, against what the ATtiny84 preset runs: the classic core
/// without the multiplier, a ten-bit stack pointer, and the instructions the summary does not list.
/// </summary>
[TestFixture]
public class Attiny84InstructionSetTests
{
    static ATtinyX4Simulation Load(string asm)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(asm);
        return sim;
    }

    [Test(Description = "4.2: \"Some implementations of the architecture also provide a powerful multiplier\" and chapter 23 lists no MUL, MULS, MULSU, " +
                        "FMUL, FMULS, FMULSU: on the preset they do nothing in one cycle (docs/compat/index.md, measured on ATtinies)")]
    public void MultiplicationOpcodesDoNothing()
    {
        var sim = Load(@"
            ldi r16, 0x12
            ldi r17, 0x34
            ldi r18, 0xAA
            mov r0, r18
            mov r1, r18
            sec
            mul r16, r17
            muls r16, r17
            mulsu r16, r17
            fmul r16, r17
            fmuls r16, r17
            fmulsu r16, r17
            break");
        Assert.That(sim.Cpu.HasMultiplier, Is.False);
        sim.RunInstructions(6);
        var c = sim.Cpu.Cycles;
        var sreg = sim.Cpu.Sreg;
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Cycles - c, Is.EqualTo(6UL), "one cycle each");
            Assert.That(sim.Cpu.Mmio.Data[0], Is.EqualTo(0xAA));
            Assert.That(sim.Cpu.Mmio.Data[1], Is.EqualTo(0xAA));
            Assert.That(sim.Cpu.Sreg, Is.EqualTo(sreg), "flags untouched");
        });
    }

    [Test(Description = "Chapter 23 lists no JMP and CALL: on the preset they work, JMP in 3 cycles and CALL in 4 with a two-byte return address " +
                        "(docs/compat/index.md, measured on ATtinies)")]
    public void JmpAndCallWork()
    {
        var sim = Load(@"
            call sub        ; words 0-1
            jmp done        ; words 2-3
        sub:
            in r20, 0x3D
            ret
        done:
            break");
        var c = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        Assert.That(sim.Cpu.Cycles - c, Is.EqualTo(4UL), "CALL");
        Assert.That(sim.Cpu.Sp, Is.EqualTo(0x25F - 2), "two bytes pushed");
        sim.RunInstructions(2);
        c = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        Assert.That(sim.Cpu.Cycles - c, Is.EqualTo(3UL), "JMP");
        Assert.That(sim.Cpu.Pc, Is.EqualTo(6u));
    }

    [Test(Description = "22: SPH \"– – – – – – SP9 SP8\"; 4.5 \"SPH Register will not be present\" where unneeded: SPH keeps two bits, the rest read zero, " +
                        "and RAMEND 0x25F needs them")]
    public void StackPointerHasTenBits()
    {
        var sim = Load("ldi r16, 0xFF\nout 0x3E, r16\nin r17, 0x3E\nout 0x3D, r16\nin r18, 0x3D\nldi r16, 0\nout 0x3E, r16\nin r19, 0x3E\nbreak");
        Assert.That(sim.Cpu.Mmio.Data[0x5E], Is.EqualTo(0x02), "RAMEND 0x25F at reset");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.StackPointerBits, Is.EqualTo(10));
            Assert.That(sim.Cpu.Mmio.Data[17], Is.EqualTo(0x03));
            Assert.That(sim.Cpu.Mmio.Data[18], Is.EqualTo(0xFF));
            Assert.That(sim.Cpu.Mmio.Data[19], Is.EqualTo(0x00));
        });
    }

    [Test(Description = "Chapter 23: NOP, SLEEP and WDR take 1 clock; IN, OUT 1; PUSH, POP 2; MOVW 1; ADIW, SBIW 2; LDS, STS 2")]
    public void McuControlAndTransferCycles()
    {
        var sim = Load(@"
            nop
            sleep           ; SE clear: no sleep
            wdr
            in r16, 0x3F
            out 0x13, r16
            push r16
            pop r17
            movw r18, r16
            adiw r24, 1
            sbiw r24, 1
            lds r20, 0x60
            sts 0x60, r20
            break");
        var c = sim.Cpu.Cycles;
        var steps = new List<ulong>();
        for (var i = 0; i < 12; i++)
        {
            sim.RunInstructions(1);
            steps.Add(sim.Cpu.Cycles - c);
            c = sim.Cpu.Cycles;
        }
        Assert.That(steps, Is.EqualTo(new ulong[] { 1, 1, 1, 1, 1, 2, 2, 1, 2, 2, 2, 2 }));
    }

    [Test(Description = "Chapter 23: BREAK \"For On-chip Debug Only\", cycles N/A: with no debugger the preset reports it to Cpu.OnBreakpoint and goes on " +
                        "to the next instruction in one cycle (a choice; the Cpu.OnBreakpoint comment says what it raises)")]
    public void BreakWithoutADebuggerGoesOn()
    {
        var sim = Load("break\nldi r16, 5\nloop: rjmp loop");
        var hits = new List<uint>();
        sim.Cpu.OnBreakpoint += pc => hits.Add(pc);
        var c = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        Assert.That(sim.Cpu.Cycles - c, Is.EqualTo(1UL));
        sim.RunInstructions(1);
        Assert.Multiple(() =>
        {
            Assert.That(hits, Is.EqualTo(new uint[] { 0 }));
            Assert.That(sim.Cpu.Mmio.Data[16], Is.EqualTo(5));
        });
    }

    [TestCase((ushort)0x95D8, "ELPM")]
    [TestCase((ushort)0x9006, "ELPM Rd, Z")]
    [TestCase((ushort)0x9007, "ELPM Rd, Z+")]
    [TestCase((ushort)0x9419, "EIJMP")]
    [TestCase((ushort)0x9519, "EICALL")]
    [TestCase((ushort)0x95F8, "SPM Z+")]
    [TestCase((ushort)0x9204, "XCH")]
    [Description("Chapter 23 lists no ELPM, EIJMP, EICALL, SPM Z+ or the XMEGA instructions, and the chip has no RAMPZ or EIND: the preset refuses them " +
                 "(docs/compat/index.md)")]
    public void InstructionsTheSummaryLacksAreRefused(ushort opcode, string name)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithProgram([(byte)opcode, (byte)(opcode >> 8), 0x98, 0x95]);
        Assert.That(() => sim.RunToBreak(), Throws.InstanceOf<AvrUnsupportedInstructionException>().Or.InnerException.InstanceOf<AvrUnsupportedInstructionException>(), name);
    }

    [Test(Description = "Chapter 23 lists no DES: on the preset it does nothing in one cycle (docs/compat/index.md, \"a reserved opcode and DES do nothing\")")]
    public void DesDoesNothing()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithProgram([0x0B, 0x94, 0x98, 0x95]);  // DES 0
        var c = sim.Cpu.Cycles;
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Cycles - c, Is.EqualTo(1UL));
            Assert.That(sim.Cpu.Pc, Is.EqualTo(1u));
        });
    }

    [Test(Description = "Chapter 23: SPM \"Store Program Memory\" with no clock count; the emulator charges one cycle for a page buffer load, and 18.1/18.3 " +
                        "\"the CPU is halted during the Page Erase\" adds the erase time (a choice for the load: the AVR instruction set manual is not this " +
                        "chip's datasheet; written nowhere)")]
    public void SpmPageLoadTakesOneCycle()
    {
        var sim = Load("ldi r16, 1\nout 0x37, r16\nspm\nbreak");
        sim.SelfProgramming.ExtendedFuse = 0xFE;    // SELFPRGEN programmed
        sim.RunInstructions(2);
        var c = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        Assert.That(sim.Cpu.Cycles - c, Is.EqualTo(1UL));
    }
}
