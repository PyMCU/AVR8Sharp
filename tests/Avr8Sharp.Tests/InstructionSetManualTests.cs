using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P datasheet (DS40002061B), chapters 7 and 37, checked against an independent reference: the
/// Boolean flag equations of the AVR Instruction Set Manual, exhaustively, and the clocks of the
/// instruction set summary for the rows no other test pins.
/// </summary>
[TestFixture]
public unsafe class InstructionSetManualTests
{
    private const int C = 1, Z = 2, N = 4, V = 8, S = 16, H = 32;
    private static int B(int x, int n) => (x >> n) & 1;

    private static int Nzs(int r, int v, int c, int h, int z)
    {
        var n = B(r, 7);
        return c | z << 1 | n << 2 | v << 3 | (n ^ v) << 4 | h << 5;
    }

    private static int AddRef(int d, int r, int cin)
    {
        var R = (d + r + cin) & 0xff;
        var h = B(d, 3) & B(r, 3) | B(r, 3) & (1 - B(R, 3)) | (1 - B(R, 3)) & B(d, 3);
        var v = B(d, 7) & B(r, 7) & (1 - B(R, 7)) | (1 - B(d, 7)) & (1 - B(r, 7)) & B(R, 7);
        var c = B(d, 7) & B(r, 7) | B(r, 7) & (1 - B(R, 7)) | (1 - B(R, 7)) & B(d, 7);
        return Nzs(R, v, c, h, R == 0 ? 1 : 0);
    }

    // zIn < 0: SUB/CP (Z from the result alone); else SBC/CPC (Z = result zero AND previous Z)
    private static int SubRef(int d, int r, int cin, int zIn)
    {
        var R = (d - r - cin) & 0xff;
        var h = (1 - B(d, 3)) & B(r, 3) | B(r, 3) & B(R, 3) | B(R, 3) & (1 - B(d, 3));
        var v = B(d, 7) & (1 - B(r, 7)) & (1 - B(R, 7)) | (1 - B(d, 7)) & B(r, 7) & B(R, 7);
        var c = (1 - B(d, 7)) & B(r, 7) | B(r, 7) & B(R, 7) | B(R, 7) & (1 - B(d, 7));
        var z = R == 0 ? 1 : 0;
        if (zIn >= 0) z &= zIn;
        return Nzs(R, v, c, h, z);
    }

    private static AvrCpu NewCpu() => new(new ushort[0x4000], 2048);

    [Test(Description = "CPC (37, Instruction Set Summary; Instruction Set Manual): Z = !R7..!R0 AND Z, 'previous value remains unchanged when the result is zero'. The result R is the 8-bit difference, so 0x00 - 0xFF - C keeps Z")]
    public void Cpc_KeepsZ_WhenTheEightBitResultIsZero()
    {
        var cpu = NewCpu();
        var mismatches = new List<string>();
        for (var flags = 0; flags < 4; flags++)
        for (var a = 0; a < 256; a++)
        for (var b = 0; b < 256; b++)
        {
            cpu._data[16] = (byte)a;
            cpu._data[17] = (byte)b;
            cpu._sregArith = (byte)flags;
            Opcodes.CPC(cpu, 0x0701); // cpc r16, r17
            var expected = SubRef(a, b, flags & 1, (flags >> 1) & 1);
            if (cpu._sregArith != expected && mismatches.Count < 5)
                mismatches.Add($"a={a:X2} b={b:X2} C={flags & 1} Z={flags >> 1}: got {cpu._sregArith:X2}, want {expected:X2}");
        }
        Assert.That(mismatches, Is.Empty);
    }

    [Test(Description = "ADD, ADC, SUB, SBC, CP, SUBI, SBCI, CPI, NEG, COM, INC, DEC, ASR, LSR, ROR, AND, OR, EOR, ANDI, ORI: every flag of the Instruction Set Manual's equations, every operand, C and Z in")]
    public void EightBitArithmetic_MatchesTheManualEquations()
    {
        var cpu = NewCpu();
        var mismatches = new List<string>();
        void Check(string name, OpcodeAction op, ushort opcode, int a, int b, int flagsIn, int expectedR, int expectedFlags)
        {
            cpu._data[16] = (byte)a;
            cpu._data[17] = (byte)b;
            cpu._sregArith = (byte)flagsIn;
            op(cpu, opcode);
            if ((cpu._data[16] != expectedR || cpu._sregArith != expectedFlags) && mismatches.Count < 10)
                mismatches.Add($"{name} a={a:X2} b={b:X2} in={flagsIn:X2}: got {cpu._data[16]:X2}/{cpu._sregArith:X2}, want {expectedR:X2}/{expectedFlags:X2}");
        }
        foreach (var fin in new[] { 0x00, 0x3f, C, Z, C | Z, H })
        for (var a = 0; a < 256; a++)
        {
            int c = fin & 1, zi = (fin >> 1) & 1, hi = (fin >> 5) & 1;
            for (var b = 0; b < 256; b++)
            {
                var imm = (ushort)(((b & 0xf0) << 4) | (b & 0xf));
                Check("ADD", Opcodes.ADD, 0x0F01, a, b, fin, (a + b) & 0xff, AddRef(a, b, 0));
                Check("ADC", Opcodes.ADC, 0x1F01, a, b, fin, (a + b + c) & 0xff, AddRef(a, b, c));
                Check("SUB", Opcodes.SUB, 0x1B01, a, b, fin, (a - b) & 0xff, SubRef(a, b, 0, -1));
                Check("SBC", Opcodes.SBC, 0x0B01, a, b, fin, (a - b - c) & 0xff, SubRef(a, b, c, zi));
                Check("CP", Opcodes.CP, 0x1701, a, b, fin, a, SubRef(a, b, 0, -1));
                Check("SUBI", Opcodes.SUBI, (ushort)(0x5000 | imm), a, 0, fin, (a - b) & 0xff, SubRef(a, b, 0, -1));
                Check("SBCI", Opcodes.SBCI, (ushort)(0x4000 | imm), a, 0, fin, (a - b - c) & 0xff, SubRef(a, b, c, zi));
                Check("CPI", Opcodes.CPI, (ushort)(0x3000 | imm), a, 0, fin, a, SubRef(a, b, 0, -1));
                int and = a & b, or = a | b, eor = a ^ b;
                var keep = fin & (C | H);
                Check("AND", Opcodes.AND, 0x2301, a, b, fin, and, keep | Nzs(and, 0, 0, 0, and == 0 ? 1 : 0));
                Check("OR", Opcodes.OR, 0x2B01, a, b, fin, or, keep | Nzs(or, 0, 0, 0, or == 0 ? 1 : 0));
                Check("EOR", Opcodes.EOR, 0x2701, a, b, fin, eor, keep | Nzs(eor, 0, 0, 0, eor == 0 ? 1 : 0));
                Check("ANDI", Opcodes.ANDI, (ushort)(0x7000 | imm), a, 0, fin, and, keep | Nzs(and, 0, 0, 0, and == 0 ? 1 : 0));
                Check("ORI", Opcodes.SBR, (ushort)(0x6000 | imm), a, 0, fin, or, keep | Nzs(or, 0, 0, 0, or == 0 ? 1 : 0));
            }
            var neg = (-a) & 0xff;
            Check("NEG", Opcodes.NEG, 0x9501, a, 0, fin, neg,
                Nzs(neg, neg == 0x80 ? 1 : 0, neg != 0 ? 1 : 0, B(neg, 3) | B(a, 3), neg == 0 ? 1 : 0));
            var com = 0xff - a;
            Check("COM", Opcodes.COM, 0x9500, a, 0, fin, com, Nzs(com, 0, 1, hi, com == 0 ? 1 : 0));
            var inc = (a + 1) & 0xff;
            Check("INC", Opcodes.INC, 0x9503, a, 0, fin, inc, Nzs(inc, inc == 0x80 ? 1 : 0, c, hi, inc == 0 ? 1 : 0));
            var dec = (a - 1) & 0xff;
            Check("DEC", Opcodes.DEC, 0x950A, a, 0, fin, dec, Nzs(dec, dec == 0x7f ? 1 : 0, c, hi, dec == 0 ? 1 : 0));
            foreach (var (name, op, opc, R) in new (string, OpcodeAction, ushort, int)[] {
                         ("ASR", Opcodes.ASR, 0x9505, (a >> 1) | (a & 0x80)),
                         ("LSR", Opcodes.LSR, 0x9506, a >> 1),
                         ("ROR", Opcodes.ROR, 0x9507, (a >> 1) | (c << 7)) })
            {
                var cout = a & 1;
                Check(name, op, opc, a, 0, fin, R, Nzs(R, B(R, 7) ^ cout, cout, hi, R == 0 ? 1 : 0));
            }
        }
        Assert.That(mismatches, Is.Empty);
    }

    [Test(Description = "ADIW and SBIW: Z,C,N,V,S of the manual's equations over every word and constant; H unchanged")]
    public void WordArithmetic_MatchesTheManualEquations()
    {
        var cpu = NewCpu();
        var mismatches = new List<string>();
        foreach (var fin in new[] { 0, 0x3f })
        for (var k = 0; k < 64; k++)
        for (var a = 0; a < 0x10000; a++)
        {
            var kbits = (ushort)(((k & 0x30) << 2) | (k & 0xf));
            foreach (var sub in new[] { false, true })
            {
                cpu.SetReg16(24, (ushort)a);
                cpu._sregArith = (byte)fin;
                if (sub) Opcodes.SBIW(cpu, (ushort)(0x9700 | kbits)); else Opcodes.ADIW(cpu, (ushort)(0x9600 | kbits));
                var R = (sub ? a - k : a + k) & 0xffff;
                int rh7 = B(a, 15), r15 = B(R, 15);
                var v = sub ? rh7 & (1 - r15) : (1 - rh7) & r15;
                var c = sub ? r15 & (1 - rh7) : (1 - r15) & rh7;
                var expected = c | (R == 0 ? 2 : 0) | r15 << 2 | v << 3 | (r15 ^ v) << 4 | (fin & H);
                if ((cpu.GetReg16(24) != R || cpu._sregArith != expected) && mismatches.Count < 5)
                    mismatches.Add($"{(sub ? "SBIW" : "ADIW")} a={a:X4} k={k}");
            }
        }
        Assert.That(mismatches, Is.Empty);
    }

    [Test(Description = "MUL, MULS, MULSU, FMUL, FMULS, FMULSU: R1:R0 and Z, C of the manual (C = bit 15 of the product before the shift), other flags kept")]
    public void Multiplies_MatchTheManual()
    {
        var cpu = NewCpu();
        var mismatches = new List<string>();
        for (var a = 0; a < 256; a++)
        for (var b = 0; b < 256; b++)
        {
            var cases = new (string, OpcodeAction, ushort, int)[] {
                ("MUL", Opcodes.MUL, 0x9F01, a * b),
                ("MULS", Opcodes.MULS, 0x0201, (sbyte)a * (sbyte)b),
                ("MULSU", Opcodes.MULSU, 0x0301, (sbyte)a * b),
                ("FMUL", Opcodes.FMUL, 0x0309, a * b),
                ("FMULS", Opcodes.FMULS, 0x0381, (sbyte)a * (sbyte)b),
                ("FMULSU", Opcodes.FMULSU, 0x0389, (sbyte)a * b) };
            foreach (var (name, op, opc, p) in cases)
            {
                cpu._data[16] = (byte)a;
                cpu._data[17] = (byte)b;
                cpu._sregArith = 0x3c;
                op(cpu, opc);
                var fractional = name.StartsWith('F');
                var R = (fractional ? p << 1 : p) & 0xffff;
                var expected = 0x3c | (R == 0 ? Z : 0) | B(p, 15);
                if ((cpu.GetReg16(0) != R || cpu._sregArith != expected) && mismatches.Count < 5)
                    mismatches.Add($"{name} a={a:X2} b={b:X2}: got {cpu.GetReg16(0):X4}/{cpu._sregArith:X2}, want {R:X4}/{expected:X2}");
            }
        }
        Assert.That(mismatches, Is.Empty);
    }

    private static ulong Clocks(ushort[] program, Action<AvrCpu>? setup = null)
    {
        var flash = new ushort[0x4000];
        program.CopyTo(flash, 0);
        var cpu = new AvrCpu(flash, 2048);
        setup?.Invoke(cpu);
        new SwitchDecoder().Decode(cpu);
        return cpu.Cycles;
    }

    // 0x940C 0x0000 = JMP 0, a two-word instruction; 0x0000 = NOP
    [TestCase(new ushort[] { 0xFF00, 0x0000 }, 0, 1UL, Description = "SBRS r16,0 not skipping: 1")]
    [TestCase(new ushort[] { 0xFF00, 0x0000 }, 1, 2UL, Description = "SBRS skipping one word: 2")]
    [TestCase(new ushort[] { 0xFF00, 0x940C, 0x0000 }, 1, 3UL, Description = "SBRS skipping a two-word JMP: 3")]
    [TestCase(new ushort[] { 0xFD00, 0x0000 }, 1, 1UL, Description = "SBRC r16,0 not skipping: 1")]
    [TestCase(new ushort[] { 0xFD00, 0x940C, 0x0000 }, 0, 3UL, Description = "SBRC skipping a two-word JMP: 3")]
    [TestCase(new ushort[] { 0x9B00, 0x9000, 0x0100 }, 0, 1UL, Description = "SBIS 0x00 (PINB, reads 0),0 not skipping: 1")]
    [TestCase(new ushort[] { 0x9900, 0x9000, 0x0100 }, 0, 3UL, Description = "SBIC skipping a two-word LDS: 3")]
    [TestCase(new ushort[] { 0x9900, 0x9200, 0x0100 }, 0, 3UL, Description = "SBIC skipping a two-word STS: 3")]
    [TestCase(new ushort[] { 0x9900, 0x940E, 0x0000 }, 0, 3UL, Description = "SBIC skipping a two-word CALL: 3")]
    [TestCase(new ushort[] { 0x9600 }, 0, 2UL, Description = "ADIW: 2")]
    [TestCase(new ushort[] { 0x9700 }, 0, 2UL, Description = "SBIW: 2")]
    [TestCase(new ushort[] { 0x0309 }, 0, 2UL, Description = "FMUL: 2")]
    [TestCase(new ushort[] { 0x0381 }, 0, 2UL, Description = "FMULS: 2")]
    [TestCase(new ushort[] { 0x0389 }, 0, 2UL, Description = "FMULSU: 2")]
    [TestCase(new ushort[] { 0x2301 }, 0, 1UL, Description = "AND: 1")]
    [TestCase(new ushort[] { 0x9500 }, 0, 1UL, Description = "COM: 1")]
    [TestCase(new ushort[] { 0x9505 }, 0, 1UL, Description = "ASR: 1")]
    [TestCase(new ushort[] { 0x9408 }, 0, 1UL, Description = "SEC (BSET): 1")]
    [TestCase(new ushort[] { 0xFB00 }, 0, 1UL, Description = "BST: 1")]
    [TestCase(new ushort[] { 0x95A8 }, 0, 1UL, Description = "WDR: 1")]
    [TestCase(new ushort[] { 0x9588 }, 0, 1UL, Description = "SLEEP (SE clear): 1")]
    public void Clocks_MatchTheSummary(ushort[] program, int r16, ulong clocks)
    {
        Assert.That(Clocks(program, cpu => cpu._data[16] = (byte)r16), Is.EqualTo(clocks));
    }

    private static (AvrCpu, InterruptConfig, InterruptConfig) TwoRequests()
    {
        var flash = new ushort[0x4000];
        flash[0] = 0x9478; // SEI
        flash[2] = 0x94F8; // CLI
        var cpu = new AvrCpu(flash, 2048);
        cpu._data[0x101] = 0x03;
        return (cpu, new InterruptConfig(6, 0x101, 1, 0x100, 1), new InterruptConfig(4, 0x101, 2, 0x100, 2));
    }

    [Test(Description = "7.1/7.7: 'The lower the Interrupt Vector address, the higher the priority'; the flag of the vector served is cleared by hardware, the other stays remembered")]
    public void LowerVector_IsServedFirst()
    {
        var (cpu, high, low) = TwoRequests();
        cpu.SetInterruptFlag(high);
        cpu.SetInterruptFlag(low);
        var d = new SwitchDecoder();
        d.Decode(cpu); cpu.Tick(); // SEI, held
        d.Decode(cpu); cpu.Tick(); // NOP, then the dispatch
        Assert.Multiple(() =>
        {
            Assert.That(cpu.Pc, Is.EqualTo(4));
            Assert.That(cpu._data[0x100], Is.EqualTo(1));
        });
    }

    [Test(Description = "7.7: 'No interrupt will be executed after the CLI instruction, even if it occurs simultaneously with the CLI instruction'")]
    public void Cli_DisablesAtOnce()
    {
        var (cpu, high, _) = TwoRequests();
        var d = new SwitchDecoder();
        d.Decode(cpu); cpu.Tick();
        d.Decode(cpu); cpu.Tick();
        d.Decode(cpu); // CLI
        cpu.SetInterruptFlag(high);
        cpu.Tick();
        Assert.That(cpu.Pc, Is.EqualTo(3));
    }
}
