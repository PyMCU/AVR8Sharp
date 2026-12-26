using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using Ref = Avr8Sharp.Tests.Mega328InstructionSetReference;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P (DS40002061B) chapter 37, the Flags column, in programs: Mega328InstructionSetSummaryTests runs one
/// instruction at a time and reads SREG back after each, so it cannot see flags that go wrong only between two
/// instructions. Here long random programs of the flag-setting and flag-reading rows (arithmetic, logic, shifts,
/// multiplications, BSET/BCLR, BST/BLD, branches, skips, IN and OUT of SREG) run straight through on each decoder and
/// on <see cref="Mega328InstructionSetReference"/> in lockstep; the registers, the program counter and the clocks are
/// compared after every instruction, SREG only through the program's own IN and at the end.
/// </summary>
[TestFixture(typeof(SwitchDecoder))]
[TestFixture(typeof(LutDecoder))]
[TestFixture(typeof(NativeLutDecoder))]
public class Mega328Audit5InstructionSetFlagChainTests<TDecoder> where TDecoder : struct, IInstructionDecoder
{
    // Operands drawn from the edges and at random
    private static readonly int[] Edges = [0x00, 0x01, 0x0F, 0x10, 0x7F, 0x80, 0x81, 0xFE, 0xFF];

    private static ushort RandomOp(Random rng)
    {
        int d = 16 + rng.Next(8), r = 16 + rng.Next(8), k = rng.Next(2) == 0 ? Edges[rng.Next(Edges.Length)] : rng.Next(256);
        ushort RR(int b) => (ushort)(b | (r & 0x10) << 5 | d << 4 | (r & 0xF));
        ushort RK(int b) => (ushort)(b | (k & 0xF0) << 4 | (d - 16) << 4 | (k & 0xF));
        return rng.Next(30) switch
        {
            0 => RR(0x0C00), 1 => RR(0x1C00), 2 => RR(0x1800), 3 => RR(0x0800), 4 => RR(0x1400), 5 => RR(0x0400),
            6 => RR(0x2000), 7 => RR(0x2400), 8 => RR(0x2800), 9 => RK(0x5000), 10 => RK(0x4000), 11 => RK(0x3000),
            12 => RK(0x7000), 13 => RK(0x6000), 14 => RK(0xE000),
            15 => (ushort)(0x9400 | d << 4 | new[] { 0, 1, 2, 3, 5, 6, 7, 0xA }[rng.Next(8)]),
            16 => (ushort)(0x9600 | rng.Next(0x200)), // ADIW, SBIW
            17 => (ushort)(0x9C00 | (r & 0x10) << 5 | d << 4 | (r & 0xF)), // MUL
            18 => (ushort)(0x0200 | rng.Next(0x100)), // MULS
            19 => (ushort)(0x0300 | rng.Next(0x100)), // MULSU, FMUL, FMULS, FMULSU
            20 => (ushort)(0x9408 | rng.Next(16) << 4), // BSET, BCLR
            21 => (ushort)(0xF800 | rng.Next(2) << 9 | d << 4 | rng.Next(8)), // BLD, BST
            22 => (ushort)(0xF000 | rng.Next(2) << 10 | rng.Next(8)), // BRBS, BRBC with k = 0
            23 => (ushort)(0xFC00 | rng.Next(2) << 9 | d << 4 | rng.Next(8)), // SBRC, SBRS
            24 => RR(0x1000), // CPSE
            25 => (ushort)(0xB000 | 0x3 << 9 | d << 4 | 0xF), // IN Rd, SREG
            26 => (ushort)(0xB800 | 0x3 << 9 | d << 4 | 0xF), // OUT SREG, Rr
            27 => (ushort)(0x0C00 | (d & 0x10) << 5 | d << 4 | (d & 0xF)), // LSL
            28 => (ushort)(0x1C00 | (d & 0x10) << 5 | d << 4 | (d & 0xF)), // ROL
            _ => (ushort)(0x0100 | rng.Next(0x100)), // MOVW
        };
    }

    [Test(Description = "37 Instruction Set Summary, Flags: every flag-setting row followed by every flag-reading one (ADC, SBC, " +
                        "SBCI, CPC, ROL, ROR, the branches, BLD, IN of SREG) gives what the AVR Instruction Set Manual's equations " +
                        "give, instruction after instruction, with no read of SREG by the host in between")]
    public void RandomPrograms_MatchTheReference_InstructionByInstruction()
    {
        var mismatches = new List<string>();
        var rng = new Random(37);
        long steps = 0;
        for (var program = 0; program < 64 && mismatches.Count == 0; program++)
        {
            var cpu = new AvrCpu(new ushort[Ref.FlashWords], 2048);
            var reference = new Ref { Flash = cpu.ProgramMemory };
            var decoder = new TDecoder();
            for (var w = 0; w < 4096; w++) cpu.ProgramMemory[w] = RandomOp(rng);
            for (var a = 0; a < 32; a++) cpu.Mmio.Data[a] = (byte)rng.Next(256);
            var sreg = (byte)rng.Next(128); // I clear: no interrupt to take
            cpu.Mmio.Data[Ref.Sreg] = sreg;
            cpu._sregArith = (byte)(sreg & 0x3F);
            Array.Copy(cpu.Mmio.Data, reference.Data, Ref.DataBytes);
            cpu.Pc = 0;
            reference.Pc = 0;
            while (cpu.Pc < 4090 && mismatches.Count == 0)
            {
                var pc = cpu.Pc;
                var op = cpu.ProgramMemory[pc];
                cpu.Cycles = 0;
                reference.Execute();
                decoder.Decode(cpu);
                steps++;
                string? what = null;
                if (cpu.Pc != reference.Pc) what = $"PC {cpu.Pc:X4}, want {reference.Pc:X4}";
                else if (cpu.Cycles != (ulong)reference.Cycles) what = $"{cpu.Cycles} clocks, want {reference.Cycles}";
                else
                    for (var a = 0; a < 32 && what == null; a++)
                        if (cpu.Mmio.Data[a] != reference.Data[a]) what = $"r{a} = {cpu.Mmio.Data[a]:X2}, want {reference.Data[a]:X2}";
                if (what != null) mismatches.Add($"program {program}, {op:X4} at {pc:X4} (previous {cpu.ProgramMemory[Math.Max(0, (int)pc - 1)]:X4}): {what}");
            }
            if (mismatches.Count == 0 && cpu.Sreg != reference.Data[Ref.Sreg])
                mismatches.Add($"program {program}: SREG {cpu.Sreg:X2} at the end, want {reference.Data[Ref.Sreg]:X2}");
        }
        Assert.That(steps, Is.GreaterThan(100000));
        Assert.That(mismatches, Is.Empty, $"{steps} instructions run");
    }
}
