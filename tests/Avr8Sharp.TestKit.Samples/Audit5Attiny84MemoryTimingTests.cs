using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapters 5 and 18: every statement with a count of clock cycles, written by firmware and
/// read by firmware at the cycle before, the cycle of and the cycle after, on the ATtiny84 preset (fifth audit). A write by
/// OUT lands at the end of its only cycle, by STS or ST at the end of its second; a read by IN samples in its only cycle,
/// by LDS or LD in its second (5.2.1, Figure 5-3; docs/compat/index.md "The model of time"). The write's cycle is C, and each
/// test checks as a precondition that the instruction under test runs at the cycle it names.
/// </summary>
[TestFixture]
public class Audit5Attiny84MemoryTimingTests
{
    const ushort EECR = 0x3C, EEDR = 0x3D, EEARL = 0x3E, SPMCSR = 0x57;

    // The second-cycle access of a two-cycle load or store
    static ulong Late(string op) => op is "out" or "in" ? 0UL : 1UL;

    // A write of `reg` to the data address `address` (an I/O register), by OUT, STS or ST Z (Z must hold `address`)
    static string Write(string op, ushort address, string reg) => op switch
    {
        "out" => $"out 0x{address - 0x20:X2}, {reg}",
        "sts" => $"sts 0x{address:X2}, {reg}",
        _ => $"st Z, {reg}",
    };

    // A read of `address` into `reg`, by IN, LDS or LD Z (Z must hold `address`)
    static string Read(string op, ushort address, string reg) => op switch
    {
        "in" => $"in {reg}, 0x{address - 0x20:X2}",
        "lds" => $"lds {reg}, 0x{address:X2}",
        _ => $"ld {reg}, Z",
    };

    static string Nops(int n) => string.Concat(Enumerable.Repeat("nop\n", n));

    static string Z(int value) => $"ldi r30, 0x{value & 0xFF:X2}\nldi r31, 0x{value >> 8:X2}\n";

    // Runs `count` instructions and returns the cycle at which the last of them started
    static ulong Step(AvrTestSimulation sim, int count)
    {
        sim.RunInstructions(count - 1);
        var start = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        return start;
    }

    // ---- EEPROM: the four-cycle EEMPE window ----

    // Address 9, data 0x5A, r16 = EEMPE, r18 = EEPE, Z = EECR: six instructions
    const string EepromPrologue = "ldi r16, 9\nout 0x1E, r16\nldi r16, 0x5A\nout 0x1D, r16\nldi r16, 0x04\nldi r18, 0x02\nldi r30, 0x3C\nldi r31, 0\n";
    const int PrologueLength = 8;

    [Test(Description = "5.3.2 \"writing EEPE (within four cycles after EEMPE is written) will trigger the erase/write operation\"; 5.5.4 EEMPE: " +
                        "\"When EEMPE is set, setting EEPE within four clock cycles will program the EEPROM at the selected address\": EEMPE lands " +
                        "at the end of cycle C, an EEPE landing at the end of C + 3 or C + 4 programs the byte, one at the end of C + 5 does not " +
                        "(the second write is taken up to the fourth cycle, docs/compat/index.md)")]
    public void EepeLandingUpToTheFourthCycleProgramsTheByte([Values("out", "sts", "st")] string first,
        [Values("out", "sts", "st")] string second, [Values(3, 4, 5)] int offset)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.Eeprom.Backend.WriteMemory(9, 0x11);
        var nops = offset - 1 - (int)Late(second);
        sim.WithAsm(EepromPrologue + Write(first, EECR, "r16") + "\n" + Nops(nops) + Write(second, EECR, "r18") +
                    "\nwait:\nsbic 0x1C, 1\nrjmp wait\nbreak");
        var c = Step(sim, PrologueLength + 1) + Late(first);
        var w = Step(sim, nops + 1) + Late(second);
        Assert.That(w, Is.EqualTo(c + (ulong)offset), "precondition: the EEPE write's cycle");
        sim.RunToBreak(1_000_000);
        Assert.That(sim.Eeprom.Backend.ReadMemory(9), Is.EqualTo(offset <= 4 ? 0x5A : 0x11));
    }

    [Test(Description = "5.5.4 EEMPE: \"When EEMPE has been written to one by software, hardware clears the bit to zero after four clock cycles\": " +
                        "written in cycle C, it reads one in C + 4 and zero in C + 5 and C + 6")]
    public void EempeReadsOneThroughTheFourthCycle([Values("out", "sts", "st")] string write, [Values("in", "lds", "ld")] string read,
        [Values(4, 5, 6)] int offset)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var nops = offset - 1 - (int)Late(read);
        sim.WithAsm(EepromPrologue + Write(write, EECR, "r16") + "\n" + Nops(nops) + Read(read, EECR, "r20") + "\nbreak");
        var c = Step(sim, PrologueLength + 1) + Late(write);
        var r = Step(sim, nops + 1) + Late(read);
        Assert.That(r, Is.EqualTo(c + (ulong)offset), "precondition: the read's cycle");
        Assert.That(sim.Cpu.Mmio.Data[20] & 0x04, Is.EqualTo(offset <= 4 ? 0x04 : 0));
    }

    // ---- EEPROM: the CPU halts ----

    [Test(Description = "5.3.1 \"When the EEPROM is read, the CPU is halted for four clock cycles before the next instruction is executed\"; 5.5.4 " +
                        "EERE: \"The EEPROM read access takes one instruction, and the requested data is available immediately\": EERE written in " +
                        "cycle C, the next instruction starts in C + 5 and reads the byte")]
    public void ReadHaltsFourCycles([Values("out", "sts", "st")] string write)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.Eeprom.Backend.WriteMemory(9, 0xC3);
        sim.WithAsm(EepromPrologue + "ldi r19, 0x01\n" + Write(write, EECR, "r19") + "\nin r20, 0x1D\nbreak");
        var c = Step(sim, PrologueLength + 2) + Late(write);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Cycles, Is.EqualTo(c + 5), "the next instruction's first cycle");
            sim.RunInstructions(1);
            Assert.That(sim.Cpu.Mmio.Data[20], Is.EqualTo(0xC3));
        });
    }

    [Test(Description = "5.3.1 \"When the EEPROM is written, the CPU is halted for two clock cycles before the next instruction is executed\"; 5.5.4 " +
                        "EEPE: \"When EEPE has been set, the CPU is halted for two cycles before the next instruction is executed\": EEPE written in " +
                        "cycle C, the next instruction starts in C + 3")]
    public void WriteHaltsTwoCycles([Values("out", "sts", "st")] string write)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(EepromPrologue + "out 0x1C, r16\n" + Write(write, EECR, "r18") + "\nnop\nbreak");
        var c = Step(sim, PrologueLength + 2) + Late(write);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Mmio.Data[EECR] & 0x02, Is.EqualTo(0x02), "precondition: a write started");
            Assert.That(sim.Cpu.Cycles, Is.EqualTo(c + 3), "the next instruction's first cycle");
        });
    }

    // ---- EEPROM: the end of a write, Table 5-1 ----

    // EEPM, the programming time at 8 MHz, and what address 9 (0xFF before) holds after it
    [TestCase(0x00, 27_200, 0x5A, TestName = "EEPM 00, 3.4 ms")]
    [TestCase(0x10, 14_400, 0xFF, TestName = "EEPM 01, 1.8 ms")]
    [TestCase(0x20, 14_400, 0x5A, TestName = "EEPM 10, 1.8 ms")]
    [Description("5.5.4 Table 5-1: 3.4 ms, 1.8 ms, 1.8 ms; 5.3.2-5.3.5 \"The EEPE bit remains set until the ... operation completes\"; EEPE \"When " +
                 "the write access time has elapsed, the EEPE bit is cleared by hardware\"; EERE \"If a write operation is in progress, it is " +
                 "neither possible to read the EEPROM, nor to change the EEAR Register\". The time counts from the landing (by the rule, " +
                 "commit b0d8bd4): EEPE written in cycle C, due = C + 1 + the time. In due - 1 EEPE reads one, a read and an EEAR write are " +
                 "refused; in due and due + 1 EEPE reads zero and both are taken. Each probe by IN, LDS, OUT and STS")]
    public void WriteEndsAtTheLandingPlusTable51(int eepm, int duration, int after)
    {
        var broken = new List<string>();
        foreach (var write in new[] { "out", "sts" })
        foreach (var probe in new[] { "in", "lds", "out-eear", "sts-eear", "out-eere", "sts-eere" })
        foreach (var offset in new[] { -1, 0, 1 })
        {
            var sim = ATtinyX4Simulation.ATtiny84();
            var probeOp = probe.Split('-')[0];
            var probeAsm = probe switch
            {
                "in" or "lds" => Read(probe, EECR, "r17"),
                "out-eear" or "sts-eear" => Write(probeOp, EEARL, "r19"),
                _ => Write(probeOp, EECR, "r20"),
            };
            sim.WithAsm($"ldi r16, 9\nout 0x1E, r16\nldi r16, 0x5A\nout 0x1D, r16\nldi r16, 0x{eepm:X2}\nout 0x1C, r16\n" +
                        $"ldi r16, 0x{eepm | 4:X2}\nldi r18, 0x{eepm | 2:X2}\nldi r19, 0x33\nldi r20, 0x01\nldi r21, 0\nout 0x1C, r16\n" +
                        Write(write, EECR, "r18") + "\nout 0x1D, r21\n" + probeAsm + "\nbreak");
            var c = Step(sim, 13) + Late(write);
            sim.RunInstructions(1);
            if ((sim.Cpu.Mmio.Data[EECR] & 0x02) == 0) { broken.Add($"{write}: no write started"); continue; }
            var due = c + 1 + (ulong)duration;
            var at = (ulong)((long)due + offset);
            sim.Cpu.Cycles = at - Late(probeOp);
            sim.Cpu.Tick();
            sim.RunInstructions(1);
            var busy = offset < 0;
            var data = sim.Cpu.Mmio.Data;
            var ok = probe switch
            {
                "in" or "lds" => (data[17] & 0x02) == (busy ? 0x02 : 0),
                "out-eear" or "sts-eear" => data[EEARL] == (busy ? 9 : 0x33),
                _ => data[EEDR] == (busy ? 0 : after),
            };
            if (!ok) broken.Add($"EEPE by {write}, {probe} at due{offset:+0;-0;+0}");
        }
        Assert.That(broken, Is.Empty);
    }

    // ---- Self-programming: the four-cycle SPM windows ----

    static ATtinyX4Simulation Programmable()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.ExtendedFuse = 0xFE;
        return sim;
    }

    [Test(Description = "18.1 \"write \"00000011\" to SPMCSR and execute SPM within four clock cycles after writing SPMCSR\"; 18.3 the same with " +
                        "\"00000101\"; 18.9.1 PGERS/PGWRT \"the next SPM instruction within four clock cycles executes Page Erase / Page Write\": SPMCSR " +
                        "written in cycle C, an SPM in C + 3 or C + 4 executes the command, one in C + 5 does not")]
    public void SpmUpToTheFourthCycleExecutesTheCommand([Values(0x03, 0x05)] int command, [Values("out", "sts", "st")] string write,
        [Values(3, 4, 5)] int offset)
    {
        var sim = Programmable();
        // The buffer gets word 0 = 0x1234 first (4 + 2 instructions), then Z = SPMCSR or the page for the command
        var load = "ldi r16, 0x34\nmov r0, r16\nldi r16, 0x12\nmov r1, r16\n" + Z(0x1000) + "ldi r17, 0x01\nout 0x37, r17\nspm\n";
        var setZ = write == "st" ? Z(SPMCSR) : "";
        var afterWrite = write == "st" ? Z(0x1000) : "";
        // ST needs Z = SPMCSR for the write and the page in Z for the SPM: two LDIs between, counted in the NOPs
        var nops = offset - 1 - (write == "st" ? 2 : 0);
        sim.WithAsm(load + setZ + $"ldi r17, 0x{command:X2}\n" + Write(write, SPMCSR, "r17") + "\n" + afterWrite + Nops(nops) + "spm\nbreak");
        for (var i = 0; i < 32; i++) sim.Cpu.ProgramMemory[0x800 + i] = command == 0x03 ? (ushort)0x0000 : (ushort)0xFFFF;
        var before = 4 + 2 + 2 + 1 + (write == "st" ? 2 : 0) + 1;
        var c = Step(sim, before + 1) + Late(write);
        var s = Step(sim, (write == "st" ? 2 : 0) + nops + 1);
        Assert.That(s, Is.EqualTo(c + (ulong)offset), "precondition: the SPM's cycle");
        sim.RunToBreak(1_000_000);
        var taken = offset <= 4;
        Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo(command == 0x03 ? (taken ? (ushort)0xFFFF : (ushort)0x0000)
                                                                             : (taken ? (ushort)0x1234 : (ushort)0xFFFF)));
    }

    [Test(Description = "18.9.1 SPMEN: \"This bit enables the SPM instruction for the next four clock cycles\", \"auto-clear ... if no SPM instruction " +
                        "is executed within four clock cycles\"; PGWRT and PGERS \"will auto-clear ... if no SPM instruction is executed within four " +
                        "clock cycles\"; 18.6.1 RFLB (a choice, see the ledger: the bits stand for the SPM's four cycles); 18.6.3 \"The RSIG and SPMEN " +
                        "bits will auto-clear after three CPU cycles\". Written in cycle C, read in C + 3 to C + 6")]
    public void CommandBitsClearAfterTheirWindow([Values(0x01, 0x03, 0x05, 0x09, 0x21)] int command, [Values("out", "sts")] string write,
        [Values("in", "lds")] string read)
    {
        var last = command == 0x21 ? 3 : 4;
        var broken = new List<string>();
        foreach (var offset in new[] { 3, 4, 5, 6 })
        {
            var sim = ATtinyX4Simulation.ATtiny84();
            var nops = offset - 1 - (int)Late(read);
            sim.WithAsm($"ldi r17, 0x{command:X2}\n" + Write(write, SPMCSR, "r17") + "\n" + Nops(nops) + Read(read, SPMCSR, "r20") + "\nbreak");
            var c = Step(sim, 2) + Late(write);
            var r = Step(sim, nops + 1) + Late(read);
            Assert.That(r, Is.EqualTo(c + (ulong)offset), "precondition: the read's cycle");
            var expected = offset <= last ? command : 0;
            if (sim.Cpu.Mmio.Data[20] != expected) broken.Add($"C + {offset}: 0x{sim.Cpu.Mmio.Data[20]:X2}, expected 0x{expected:X2}");
        }
        Assert.That(broken, Is.Empty);
    }

    [Test(Description = "18.6.1 \"Lock bit values are returned in the destination register after an LPM instruction has been issued within three CPU " +
                        "cycles after RFLB and SELFPRGEN bits have been set in SPMCSR\" (18.6.2 the fuses alike, Z = 0 the low fuse); 18.9.1 RSIG " +
                        "\"Issuing an LPM instruction within three cycles after RSIG and SPMEN bits have been set in SPMCSR will return the selected " +
                        "data\" (Z = 0 signature byte 0): SPMCSR written in cycle C, an LPM issued in C + 2 or C + 3 reads the special byte, one in " +
                        "C + 4 the flash")]
    public void LpmUpToTheThirdCycleReadsTheSpecialByte([Values(0x09, 0x21)] int command, [Values("out", "sts")] string write,
        [Values(2, 3, 4)] int offset)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var nops = offset - 1;
        sim.WithAsm(Z(0) + $"ldi r17, 0x{command:X2}\n" + Write(write, SPMCSR, "r17") + "\n" + Nops(nops) + "lpm r20, Z\nbreak");
        var c = Step(sim, 4) + Late(write);
        var l = Step(sim, nops + 1);
        Assert.That(l, Is.EqualTo(c + (ulong)offset), "precondition: the LPM's first cycle");
        var special = command == 0x09 ? (byte)0xE2 : (byte)0x1E;
        Assert.That(sim.Cpu.Mmio.Data[20], Is.EqualTo(offset <= 3 ? special : sim.Cpu.ProgBytes[0]));
    }

    [Test(Description = "18.8 Table 18-1: Page Erase and Page Write 3.7 ms to 4.5 ms; 18.1/18.3 \"The CPU is halted during the Page Erase / Page " +
                        "Write operation\"; 18.9.1 \"During Page Erase and Page Write, the SPMEN bit remains high until the operation is completed\", " +
                        "and PGERS/PGWRT \"will auto-clear upon completion\": the instruction after the SPM starts 3.7 to 4.5 ms (29,600 to 36,000 " +
                        "cycles at 8 MHz) after it and reads SPMCSR clear")]
    public void PageOperationHaltsForTable181([Values(0x03, 0x05)] int command)
    {
        var sim = Programmable();
        sim.WithAsm(Z(0x1000) + $"ldi r17, 0x{command:X2}\nout 0x37, r17\nspm\nin r20, 0x37\nbreak");
        var s = Step(sim, 4);
        sim.RunInstructions(1);
        sim.RunUntil(x => x.Cpu.Pc == 4, 1_000_000);
        var next = sim.Cpu.Cycles;
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That((double)(next - s), Is.InRange(29_600, 36_000));
            Assert.That(sim.Cpu.Mmio.Data[20], Is.Zero);
        });
    }

    // ---- 5.2.1 Data Memory Access Times ----

    [Test(Description = "5.2.1 \"The internal data SRAM access is performed in two clkCPU cycles as illustrated in Figure 5-3\" (the read in T2): with " +
                        "Timer/Counter0 at clkI/O/1, LDS and LD started where an IN starts read TCNT0 one count later, and take two cycles")]
    public void LoadsReadInTheirSecondCycle()
    {
        var reads = new Dictionary<string, (int Value, ulong Cycles)>();
        foreach (var op in new[] { "in", "lds", "ld" })
        {
            var sim = ATtinyX4Simulation.ATtiny84();
            sim.WithAsm("ldi r30, 0x52\nldi r31, 0\nldi r16, 0x01\nout 0x33, r16\nnop\nnop\n" + Read(op, 0x52, "r20") + "\nbreak");
            var start = Step(sim, 7);
            reads[op] = (sim.Cpu.Mmio.Data[20], sim.Cpu.Cycles - start);
        }
        Assert.Multiple(() =>
        {
            Assert.That(reads["lds"].Value, Is.EqualTo(reads["in"].Value + 1), "LDS");
            Assert.That(reads["ld"].Value, Is.EqualTo(reads["in"].Value + 1), "LD");
            Assert.That(reads["in"].Cycles, Is.EqualTo(1));
            Assert.That(reads["lds"].Cycles, Is.EqualTo(2));
            Assert.That(reads["ld"].Cycles, Is.EqualTo(2));
        });
    }

    [Test(Description = "5.2.1 / Figure 5-3: a store takes two cycles and writes in T2: ST Z and STS take two cycles (an EEMPE written by them " +
                        "opens its window from their second cycle, EepeLandingUpToTheFourthCycleProgramsTheByte)")]
    public void StoresTakeTwoCycles([Values("sts", "st")] string op)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("ldi r30, 0x60\nldi r31, 0\nldi r16, 0xA5\n" + (op == "sts" ? "sts 0x60, r16" : "st Z, r16") + "\nbreak");
        var start = Step(sim, 4);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Cycles - start, Is.EqualTo(2));
            Assert.That(sim.Cpu.Mmio.Data[0x60], Is.EqualTo(0xA5));
        });
    }
}
