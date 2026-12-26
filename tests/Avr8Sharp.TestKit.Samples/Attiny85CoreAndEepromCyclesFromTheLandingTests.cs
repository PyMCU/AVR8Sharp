using System.Text;
using AVR8Sharp.Core;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The cycle counts of the ATtiny85's CPU core and memory chapters (Atmel-2586Q, sections 4, 5 and 24) under the model of
/// time of docs/compat/index.md: a load or store makes its access in its second cycle (Figure 5-3), and what a write starts
/// counts from its landing at the end of its cycle. Each write is made by OUT, by STS or by SBI, whose write is in their
/// second cycle, and each read by IN or by LDS, whose read is in its second cycle.
/// </summary>
[TestFixture]
public class Attiny85CoreAndEepromCyclesFromTheLandingTests
{
    public enum Writer { Out, Sts, Sbi }
    public enum Reader { In, Lds }

    private static int Length(Writer w) => w == Writer.Out ? 1 : 2;

    private static string Write(Writer w, int io, int bit, string reg) => w switch
    {
        Writer.Out => $"out {io}, {reg}",
        Writer.Sts => $"sts {io + 0x20}, {reg}",
        _ => $"sbi {io}, {bit}",
    };

    private static string Nops(int n) => string.Concat(Enumerable.Repeat("nop\n", Math.Max(0, n)));

    private static ATtiny85Simulation Run(string asm)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(asm);
        return sim;
    }

    // ── 5.2.1 Data Memory Access Times ───────────────────────────────────────

    [TestCase("lds r20, 0x52", "", TestName = "LDS")]
    [TestCase("ld r20, X", "ldi r26, 0x52\nclr r27", TestName = "LD_X")]
    [TestCase("ldd r20, Y+2", "ldi r28, 0x50\nclr r29", TestName = "LDD_Y")]
    [TestCase("ld r20, -Z", "ldi r30, 0x53\nclr r31", TestName = "LD_minus_Z")]
    [Description("5.2.1: \"The internal data SRAM access is performed in two clkCPU cycles as described in Figure 5-3\" (the read at the " +
                 "end of T2): a load that starts in the cycle an IN would run in reads TCNT0 at clk/1 one count later, as an IN one cycle " +
                 "later does")]
    public void Load_Reads_In_Its_Second_Cycle(string load, string setup)
    {
        byte Read(string reader)
        {
            var sim = Run($"{setup}\nldi r16, 1\nout 0x33, r16\n{reader}\nbreak");
            sim.RunToBreak();
            return sim.Cpu.ReadData(20);
        }
        var byIn = Read("in r20, 0x32");
        var byLater = Read("nop\nin r20, 0x32");
        var byLoad = Read(load);
        Assert.Multiple(() =>
        {
            Assert.That(byLoad, Is.EqualTo(byLater), "the load reads in the cycle of an IN one cycle later");
            Assert.That(byLoad, Is.EqualTo((byte)(byIn + 1)), "one count after an IN in its first cycle");
        });
    }

    [TestCase("sts 0x52, r17", "", TestName = "STS")]
    [TestCase("st X, r17", "ldi r26, 0x52\nclr r27", TestName = "ST_X")]
    [TestCase("std Y+2, r17", "ldi r28, 0x50\nclr r29", TestName = "STD_Y")]
    [TestCase("st Z+, r17", "ldi r30, 0x52\nclr r31", TestName = "ST_Z_plus")]
    [Description("5.2.1, Figure 5-3: the write of a store is at the end of its second cycle: TCNT0 at clk/1 written by a store reads, " +
                 "ten cycles on, what an OUT one cycle later leaves, one count behind an OUT in the store's first cycle")]
    public void Store_Writes_In_Its_Second_Cycle(string store, string setup)
    {
        byte Read(string writer, int after)
        {
            var sim = Run($"{setup}\nldi r17, 0x40\nldi r16, 1\nout 0x33, r16\n{writer}\n{Nops(after)}in r20, 0x32\nbreak");
            sim.RunToBreak();
            return sim.Cpu.ReadData(20);
        }
        // The IN runs in the same cycle in all three: the store takes two cycles, OUT one
        var byOut = Read("out 0x32, r17", 9);
        var byLaterOut = Read("nop\nout 0x32, r17", 8);
        var byStore = Read(store, 8);
        Assert.Multiple(() =>
        {
            Assert.That(byStore, Is.EqualTo(byLaterOut));
            Assert.That(byStore, Is.EqualTo((byte)(byOut - 1)));
        });
    }

    // ── 5.5.4 EEMPE, within four clock cycles ────────────────────────────────

    // EEMPE written in cycle W, EEPE written in cycle W + k; returns the byte at 0x10 once the write would be done
    private static byte EepeAfterEempe(Writer first, Writer second, int k)
    {
        var sim = Run($@"
            ldi r16, 0x10
            out 0x1e, r16
            ldi r16, 0x5A
            out 0x1d, r16
            ldi r17, 0x04
            ldi r18, 0x02
            {Write(first, 0x1c, 2, "r17")}
            {Nops(k - Length(second))}
            {Write(second, 0x1c, 1, "r18")}
        done:
            rjmp done");
        sim.RunMilliseconds(5);
        return sim.Eeprom.Backend.ReadMemory(0x10);
    }

    [Test]
    [Description("5.5.4 EEMPE: \"When EEMPE is set, setting EEPE within four clock cycles will program the EEPROM at the selected address. " +
                 "If EEMPE is zero, setting EEPE will have no effect\"; 5.3.2 \"writing EEPE (within four cycles after EEMPE is written)\": " +
                 "the EEPE write in the fourth cycle after the EEMPE write programs, in the fifth it does not, whichever of OUT, STS or SBI " +
                 "makes each write")]
    public void Eepe_Written_Up_To_The_Fourth_Cycle_After_Eempe([Values] Writer first, [Values] Writer second, [Values(4, 5)] int k)
    {
        Assert.That(EepeAfterEempe(first, second, k), Is.EqualTo(k <= 4 ? 0x5A : 0xFF), $"EEPE in W + {k}");
    }

    [Test]
    [Description("5.5.4 EEMPE: \"When EEMPE has been written to one by software, hardware clears the bit to zero after four clock cycles\" " +
                 "(docs/compat/index.md: the enable bit reads one through the fourth cycle): written in W, it reads one in W + 4 and zero in " +
                 "W + 5, by IN and by LDS")]
    public void Eempe_Reads_One_Through_The_Fourth_Cycle([Values(Writer.Out, Writer.Sts)] Writer writer, [Values] Reader reader,
        [Values(3, 4, 5)] int k)
    {
        // The next instruction starts in W + 1; IN reads in its cycle, LDS in its second
        var nops = k - 1 - (reader == Reader.Lds ? 1 : 0);
        var sim = Run($@"
            ldi r17, 0x04
            {Write(writer, 0x1c, 2, "r17")}
            {Nops(nops)}
            {(reader == Reader.In ? "in r20, 0x1c" : "lds r20, 0x3c")}
            break");
        sim.RunToBreak();
        Assert.That(sim.Cpu.ReadData(20) & 0x04, Is.EqualTo(k <= 4 ? 0x04 : 0), $"read in W + {k}");
    }

    [TestCase(6, true, TestName = "EEPE_in_the_fourth_cycle_after_the_second_EEMPE_programs")]
    [TestCase(7, false, TestName = "EEPE_in_the_fifth_cycle_after_the_second_EEMPE_does_not")]
    [Description("5.5.4 EEMPE: \"When EEMPE is set, setting EEPE within four clock cycles will program the EEPROM\": EEMPE written by OUT " +
                 "in W and again in W + 2, EEPE by OUT in W + 6 programs and in W + 7 does not")]
    public void Eempe_Written_Again_Opens_The_Window_Again(int k, bool writes)
    {
        var sim = Run($@"
            ldi r16, 0x10
            out 0x1e, r16
            ldi r16, 0x5A
            out 0x1d, r16
            ldi r17, 0x04
            ldi r18, 0x02
            out 0x1c, r17
            nop
            out 0x1c, r17
            {Nops(k - 3)}
            out 0x1c, r18
        done:
            rjmp done");
        sim.RunMilliseconds(5);
        Assert.That(sim.Eeprom.Backend.ReadMemory(0x10), Is.EqualTo(writes ? 0x5A : 0xFF));
    }

    // ── 5.3.1 / 5.5.4 the halts ──────────────────────────────────────────────

    [Test]
    [Description("5.3.1: \"When the EEPROM is read, the CPU is halted for four clock cycles before the next instruction is executed\"; " +
                 "5.5.4 EERE: \"The EEPROM read access takes one instruction, and the requested data is available immediately\": the " +
                 "instruction that writes EERE takes its own cycles and four more, and the next instruction reads the byte in EEDR")]
    public void Eeprom_Read_Halts_Four_Cycles([Values] Writer writer)
    {
        var sim = Run($"ldi r16, 0x21\nout 0x1e, r16\nldi r16, 0x01\n{Write(writer, 0x1c, 0, "r16")}\nin r20, 0x1d\nbreak");
        sim.Eeprom.Backend.WriteMemory(0x21, 0x3C);
        sim.RunInstructions(3);
        var before = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        var cycles = sim.Cpu.Cycles - before;
        sim.RunInstructions(1);
        Assert.Multiple(() =>
        {
            Assert.That(cycles, Is.EqualTo((ulong)(Length(writer) + 4)));
            Assert.That(sim.Cpu.ReadData(20), Is.EqualTo(0x3C));
        });
    }

    [Test]
    [Description("5.3.1: \"When the EEPROM is written, the CPU is halted for two clock cycles before the next instruction is executed\"; " +
                 "5.5.4 EEPE: \"When EEPE has been set, the CPU is halted for two cycles before the next instruction is executed\"")]
    public void Eeprom_Write_Halts_Two_Cycles([Values] Writer writer)
    {
        var sim = Run($"ldi r16, 0x02\nsbi 0x1c, 2\n{Write(writer, 0x1c, 1, "r16")}\nbreak");
        sim.RunInstructions(2);
        var before = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Cycles - before, Is.EqualTo((ulong)(Length(writer) + 2)));
            Assert.That(sim.Cpu.ReadData(0x3C) & 0x02, Is.EqualTo(0x02), "the write runs");
        });
    }

    [Test]
    [Description("5.5.4 EEMPE: \"If EEMPE is zero, setting EEPE will have no effect\"; EEPE: \"The EEMPE bit must be written to one before a " +
                 "logical one is written to EEPE, otherwise no EEPROM write takes place\": no halt, EEPE reads zero, the byte is kept; the " +
                 "same with EERE in the write, which reads the byte")]
    public void Eepe_Without_Eempe_Has_No_Effect([Values(0x02, 0x03)] int eecr)
    {
        var sim = Run($"ldi r16, 0x10\nout 0x1e, r16\nldi r16, 0x5A\nout 0x1d, r16\nldi r16, {eecr}\nout 0x1c, r16\nin r20, 0x1c\nin r21, 0x1d\nbreak");
        sim.Eeprom.Backend.WriteMemory(0x10, 0x77);
        sim.RunInstructions(5);
        var before = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        var cycles = sim.Cpu.Cycles - before;
        sim.RunToBreak();
        sim.RunMilliseconds(5);
        Assert.Multiple(() =>
        {
            Assert.That(cycles, Is.EqualTo(eecr == 0x03 ? 5UL : 1UL), "no write halt; the read's four");
            Assert.That(sim.Cpu.ReadData(20) & 0x02, Is.Zero, "EEPE");
            Assert.That(sim.Cpu.ReadData(21), Is.EqualTo(eecr == 0x03 ? 0x77 : 0x5A), "EEDR");
            Assert.That(sim.Eeprom.Backend.ReadMemory(0x10), Is.EqualTo(0x77), "nothing written");
        });
    }

    [Test]
    [Description("Table 5-1: EEPM1:0 = 11 \"Reserved for future use\", no programming time: the emulator programs nothing, EEPE reads " +
                 "zero and the CPU is not halted (Eeprom.cs; the datasheet names no operation)")]
    public void Reserved_Eepm_11_Programs_Nothing()
    {
        var sim = Run("ldi r16, 0x30\nout 0x1c, r16\nldi r16, 0x10\nout 0x1e, r16\nldi r16, 0x00\nout 0x1d, r16\nsbi 0x1c, 2\nsbi 0x1c, 1\nin r20, 0x1c\nbreak");
        sim.Eeprom.Backend.WriteMemory(0x10, 0x77);
        sim.RunInstructions(7);
        var before = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        var cycles = sim.Cpu.Cycles - before;
        sim.RunToBreak();
        sim.RunMilliseconds(5);
        Assert.Multiple(() =>
        {
            Assert.That(cycles, Is.EqualTo(2UL));
            Assert.That(sim.Cpu.ReadData(20) & 0x32, Is.EqualTo(0x30), "EEPM kept, EEPE zero");
            Assert.That(sim.Eeprom.Backend.ReadMemory(0x10), Is.EqualTo(0x77));
        });
    }

    [Test]
    [Description("4.6: \"The Stack Pointer must be set to point above 0x60\", a rule for the program: a push to 0x60 is SRAM, the next one " +
                 "would write SREG at 0x5F and stops the run (docs/compat/index.md, Known limitations: a stack that leaves the RAM)")]
    public void Stack_Below_The_Sram_Stops_The_Run()
    {
        var sim = Run("ldi r16, 0x60\nout 0x3d, r16\nclr r16\nout 0x3e, r16\nldi r17, 0xA5\npush r17\npush r17\nbreak");
        sim.RunInstructions(6);
        Assert.That(sim.Cpu.ReadData(0x60), Is.EqualTo(0xA5));
        Assert.Throws<AvrStackOverflowException>(() => sim.RunInstructions(1));
    }

    // ── Table 5-1, the programming times, from the landing ───────────────────

    // EEPE written in cycle C by `writer`; EECR read by `reader` in cycle C + 1 + duration - 1 + at (at = 0: the cycle before
    // the end, 1: the cycle of it). Also tries an EEARL write by OUT in the same cycle and returns what EEARL holds after
    private static (int Eepe, int Eearl) AroundTheEnd(Writer writer, Reader reader, int eepm, int at, bool eearWrite)
    {
        var read = reader == Reader.In ? "in r20, 0x1c" : "lds r20, 0x3c";
        var sim = Run($"ldi r16, {eepm << 4}\nout 0x1c, r16\nldi r16, 0x10\nout 0x1e, r16\nldi r18, {0x02 | eepm << 4}\nldi r19, 0x33\n" +
                      $"sbi 0x1c, 2\n{Write(writer, 0x1c, 1, "r18")}\n{(eearWrite ? "out 0x1e, r19" : read)}\nbreak");
        sim.RunInstructions(7);
        var c = sim.Cpu.Cycles + (ulong)Length(writer) - 1;
        sim.RunInstructions(1);
        var duration = eepm == 0 ? 27_200UL : 14_400UL;
        var end = c + 1 + duration;
        var accessOffset = !eearWrite && reader == Reader.Lds ? 1UL : 0UL;
        sim.Cpu.Cycles = end - 1 + (ulong)at - accessOffset;
        sim.Cpu.Tick();
        sim.RunInstructions(1);
        return (sim.Cpu.ReadData(20) & 0x02, sim.Cpu.ReadData(0x3E));
    }

    [Test]
    [Description("Table 5-1: 3.4 ms atomic, 1.8 ms erase only, 1.8 ms write only (27,200 and 14,400 cycles at 8 MHz); 5.3.2 \"The EEPE bit " +
                 "remains set until the erase and write operations are completed\": counted from the landing of the EEPE write (by the rule), " +
                 "EEPE reads one in the last cycle of the time and zero in the cycle after, by IN and LDS, after OUT, STS or SBI")]
    public void Programming_Time_Counts_From_The_Landing([Values] Writer writer, [Values] Reader reader, [Values(0, 1, 2)] int eepm,
        [Values(0, 1)] int at)
    {
        var (eepe, _) = AroundTheEnd(writer, reader, eepm, at, false);
        Assert.That(eepe, Is.EqualTo(at == 0 ? 0x02 : 0));
    }

    [Test]
    [Description("5.5.4 EERE: \"If a write operation is in progress, it is neither possible to read the EEPROM, nor to change the EEAR " +
                 "Register\": an EEARL write by OUT in the last cycle of the programming time is refused, one in the cycle after is taken")]
    public void Eear_Unlocks_With_Eepe([Values] Writer writer, [Values(0, 1)] int at)
    {
        var (_, eearl) = AroundTheEnd(writer, Reader.In, 0, at, true);
        Assert.That(eearl, Is.EqualTo(at == 0 ? 0x10 : 0x33));
    }

    [Test]
    [Description("4.8 code example: \"in r16, SREG / cli / sbi EECR, EEMPE / sbi EECR, EEPE / out SREG, r16\" starts the write, and no " +
                 "interrupt runs between the two SBIs although INT0 is pending")]
    public void Timed_Sequence_Of_The_Cli_Example_Writes()
    {
        var sim = Run(@"
            rjmp main
            rjmp isr
        .org 0x20
        main:
            ldi r16, 0x10
            out 0x1e, r16
            ldi r16, 0x5A
            out 0x1d, r16
            ldi r17, 0x40
            sei
            in r16, 0x3f
            cli
            out 0x3b, r17       ; INT0 low level, pending from here
            sbi 0x1c, 2
            sbi 0x1c, 1
            out 0x3f, r16
        done:
            rjmp done
        isr:
            out 0x3b, r1
            in r20, 0x1c
            inc r21
            reti");
        sim.PortB.SetPinValue(2, false);
        sim.RunMilliseconds(5);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Eeprom.Backend.ReadMemory(0x10), Is.EqualTo(0x5A));
            Assert.That(sim.Cpu.ReadData(21), Is.EqualTo(1), "INT0 served once");
            Assert.That(sim.Cpu.ReadData(20) & 0x02, Is.EqualTo(0x02), "the interrupt ran after the sequence, EEPE set");
        });
    }

    // ── 4.8.1 Interrupt Response Time ────────────────────────────────────────

    // Timer0 at clk/1 from the same cycle as in the reference; returns (cycle of the IN at word 1, TIFR & OCF0A it read)
    private static (ulong Cycle, int Ocf0a) TifrReadAtTheVector(int nops)
    {
        var sim = Run($@"
            rjmp main
            in r20, 0x38        ; INT0 vector: the first instruction of the routine
            break
        main:
            ldi r16, 20
            out 0x29, r16       ; OCR0A
            ldi r16, 1
            out 0x33, r16       ; clk/1
            ldi r17, 0x40
            out 0x3b, r17       ; INT0, low level
            {Nops(nops)}
            sei
        loop:
            rjmp loop");
        sim.PortB.SetPinValue(2, false);
        sim.RunUntil(s => s.Cpu.Pc == 1, 500);
        var cycle = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        return (cycle, sim.Cpu.ReadData(20) & 0x10);
    }

    [Test]
    [Description("4.8.1: \"After four clock cycles the Program Vector address for the actual interrupt handling routine is executed. During " +
                 "this four clock cycle period, the Program Counter is pushed onto the Stack\": a compare match that falls in the four " +
                 "cycles of the entry is seen by the routine's first instruction as an IN in the main program in the same cycle sees it")]
    public void Clock_Events_Of_The_Entry_Come_Before_The_Routine()
    {
        var reference = new Dictionary<ulong, int>();
        for (var n = 0; n < 40; n++)
        {
            var sim = Run($@"
                rjmp main
                nop
                break
            main:
                ldi r16, 20
                out 0x29, r16
                ldi r16, 1
                out 0x33, r16
                {Nops(n)}
                in r20, 0x38
                break");
            sim.RunInstructions(5 + n);
            var at = sim.Cpu.Cycles;
            sim.RunInstructions(1);
            reference[at] = sim.Cpu.ReadData(20) & 0x10;
        }
        Assert.That(reference.Values, Does.Contain(0).And.Contain(0x10), "the sweep crosses the match");
        for (var n = 0; n < 25; n++)
        {
            var (cycle, ocf) = TifrReadAtTheVector(n);
            Assert.That(reference.ContainsKey(cycle), Is.True, $"cycle {cycle} in the reference");
            Assert.That(ocf, Is.EqualTo(reference[cycle]), $"{n} NOPs: the routine's IN in cycle {cycle}");
        }
    }

    // ── 5.2 the data space ───────────────────────────────────────────────────

    [TestCase("sts 0x260, r16", TestName = "STS_0x260")]
    [TestCase("lds r16, 0x260", TestName = "LDS_0x260")]
    [TestCase("ldi r26, 0x60\nldi r27, 0x02\nst X, r16", TestName = "ST_X_0x260")]
    [Description("5.2 Figure 5-2: the data memory ends at 0x025F (ATtiny85); docs/compat/index.md: \"a data address beyond the internal " +
                 "RAM ... stops the run with an exception\" and \"The data space ends at RAMEND on every preset\"")]
    public void Address_After_Ramend_Stops_The_Run(string asm)
    {
        var sim = Run($"ldi r16, 1\nsts 0x25F, r16\n{asm}\nbreak");
        sim.RunInstructions(2);
        Assert.That(sim.Cpu.ReadData(0x25F), Is.EqualTo(1), "0x25F is SRAM");
        Assert.Catch(() => sim.RunToBreak());
    }

    // ── 24 Instruction Set Summary: the rows the older test leaves out ───────

    private static IEnumerable<TestCaseData> MoreRows()
    {
        TestCaseData C(string name, int setup, string asm, int cycles)
            => new TestCaseData(setup, asm, cycles).SetName($"{name}_{cycles}_clocks").SetDescription($"24 Instruction Set Summary: {name}, #Clocks {cycles}");
        yield return C("LD_Y", 2, "ldi r28, 0x60\nldi r29, 0\nld r16, Y", 2);
        yield return C("LD_minus_Y", 2, "ldi r28, 0x61\nldi r29, 0\nld r16, -Y", 2);
        yield return C("LD_Z", 2, "ldi r30, 0x60\nldi r31, 0\nld r16, Z", 2);
        yield return C("LD_Z_plus", 2, "ldi r30, 0x60\nldi r31, 0\nld r16, Z+", 2);
        yield return C("ST_X_plus", 2, "ldi r26, 0x60\nldi r27, 0\nst X+, r16", 2);
        yield return C("ST_minus_X", 2, "ldi r26, 0x61\nldi r27, 0\nst -X, r16", 2);
        yield return C("ST_Y", 2, "ldi r28, 0x60\nldi r29, 0\nst Y, r16", 2);
        yield return C("ST_Y_plus", 2, "ldi r28, 0x60\nldi r29, 0\nst Y+, r16", 2);
        yield return C("ST_Z", 2, "ldi r30, 0x60\nldi r31, 0\nst Z, r16", 2);
        yield return C("ST_minus_Z", 2, "ldi r30, 0x61\nldi r31, 0\nst -Z, r16", 2);
        yield return C("SBRC_no_skip", 1, "ldi r16, 1\nsbrc r16, 0\nnop", 1);
        yield return C("SBRC_skip_two_words", 0, "sbrc r16, 0\nlds r0, 0x60\nnop", 3);
        yield return C("SBRS_skip", 1, "ldi r16, 1\nsbrs r16, 0\nnop\nnop", 2);
        yield return C("SBRS_skip_two_words", 1, "ldi r16, 1\nsbrs r16, 0\nsts 0x60, r0\nnop", 3);
        yield return C("SBIC_no_skip", 1, "sbi 0x11, 0\nsbic 0x11, 0\nnop", 1);
        yield return C("SBIC_skip", 0, "sbic 0x11, 0\nnop\nnop", 2);
        yield return C("SBIS_skip", 1, "sbi 0x11, 0\nsbis 0x11, 0\nnop\nnop", 2);
        yield return C("SBIS_skip_two_words", 1, "sbi 0x11, 0\nsbis 0x11, 0\nlds r0, 0x60\nnop", 3);
        yield return C("BRNE_taken", 0, "brne next\nnext: nop", 2);
        yield return C("BREQ_not_taken", 0, "breq next\nnext: nop", 1);
        yield return C("BRBS_taken", 1, "sec\nbrbs 0, next\nnext: nop", 2);
        yield return C("BRBC_not_taken", 1, "sec\nbrbc 0, next\nnext: nop", 1);
        yield return C("BRIE_taken", 1, "sei\nbrie next\nnext: nop", 2);
        yield return C("BRID_not_taken", 1, "sei\nbrid next\nnext: nop", 1);
        yield return C("SBR", 0, "sbr r16, 1", 1);
        yield return C("CBR_as_ANDI", 0, "andi r16, 0xFE", 1);
        yield return C("TST", 0, "tst r16", 1);
        yield return C("CLR", 0, "clr r16", 1);
        yield return C("SEC", 0, "sec", 1);
        yield return C("CLH", 0, "clh", 1);
        yield return C("SET", 0, "set", 1);
    }

    [TestCaseSource(nameof(MoreRows))]
    public void Instruction_Takes_The_Clocks_Of_The_Summary(int setup, string asm, int cycles)
    {
        var sim = Run(asm + "\nbreak");
        sim.RunInstructions(setup);
        var before = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        Assert.That(sim.Cpu.Cycles - before, Is.EqualTo((ulong)cycles));
    }
}
