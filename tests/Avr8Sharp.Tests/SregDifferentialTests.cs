using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Exhaustive differential test of the ALU handlers. <see cref="Reference"/> keeps verbatim copies of
/// the handlers as they were before their flag computation was rewritten with shifts and masks (each
/// flag used to be its own <c>cond ? bit : 0</c>). Every operand combination, under every value of the
/// six arithmetic flags, goes through the real handler and the copy; the register file and
/// <c>_sregArith</c> must come out identical.
/// </summary>
[TestFixture]
public class SregDifferentialTests
{
    private static readonly int[] AllFlags = Enumerable.Range(0, 64).ToArray();

    // Rd = r16, Rr = r17 (the 8-bit operands are written there), ADIW/SBIW on r24:r25.
    private static ushort RegReg(int baseOpcode) => (ushort)(baseOpcode | 0x301);
    private static ushort SameReg(int baseOpcode) => (ushort)(baseOpcode | 0x300);
    private static ushort RegImm(int baseOpcode, int k) => (ushort)(baseOpcode | ((k & 0xf0) << 4) | (k & 0xf));
    private static ushort Word(int baseOpcode, int k) => (ushort)(baseOpcode | ((k & 0x30) << 2) | (k & 0xf));

    public static IEnumerable<TestCaseData> RegisterPairs()
    {
        yield return Case("ADD", Opcodes.ADD, Reference.ADD, 0x0C00);
        yield return Case("ADC", Opcodes.ADC, Reference.ADC, 0x1C00);
        yield return Case("SUB", Opcodes.SUB, Reference.SUB, 0x1800);
        yield return Case("SBC", Opcodes.SBC, Reference.SBC, 0x0800);
        yield return Case("CP", Opcodes.CP, Reference.CP, 0x1400);
        yield return Case("CPC", Opcodes.CPC, Reference.CPC, 0x0400);
        yield return Case("AND", Opcodes.AND, Reference.AND, 0x2000);
        yield return Case("EOR", Opcodes.EOR, Reference.EOR, 0x2400);
        yield return Case("OR", Opcodes.OR, Reference.OR, 0x2800);
        static TestCaseData Case(string name, OpcodeAction handler, OpcodeAction reference, int opcode) =>
            new TestCaseData(handler, reference, opcode).SetName($"RegisterPair_{name}");
    }

    public static IEnumerable<TestCaseData> Immediates()
    {
        yield return Case("SUBI", Opcodes.SUBI, Reference.SUBI, 0x5000);
        yield return Case("SBCI", Opcodes.SBCI, Reference.SBCI, 0x4000);
        yield return Case("CPI", Opcodes.CPI, Reference.CPI, 0x3000);
        yield return Case("ANDI", Opcodes.ANDI, Reference.ANDI, 0x7000);
        yield return Case("ORI", Opcodes.SBR, Reference.SBR, 0x6000);
        static TestCaseData Case(string name, OpcodeAction handler, OpcodeAction reference, int opcode) =>
            new TestCaseData(handler, reference, opcode).SetName($"Immediate_{name}");
    }

    public static IEnumerable<TestCaseData> SingleRegisters()
    {
        yield return Case("COM", Opcodes.COM, Reference.COM, 0x9500);
        yield return Case("NEG", Opcodes.NEG, Reference.NEG, 0x9501);
        yield return Case("INC", Opcodes.INC, Reference.INC, 0x9503);
        yield return Case("DEC", Opcodes.DEC, Reference.DEC, 0x950A);
        yield return Case("ASR", Opcodes.ASR, Reference.ASR, 0x9505);
        yield return Case("LSR", Opcodes.LSR, Reference.LSR, 0x9506);
        yield return Case("ROR", Opcodes.ROR, Reference.ROR, 0x9507);
        static TestCaseData Case(string name, OpcodeAction handler, OpcodeAction reference, int opcode) =>
            new TestCaseData(handler, reference, opcode).SetName($"SingleRegister_{name}");
    }

    public static IEnumerable<TestCaseData> Words()
    {
        yield return new TestCaseData((OpcodeAction)Opcodes.ADIW, (OpcodeAction)Reference.ADIW, 0x9600).SetName("Word_ADIW");
        yield return new TestCaseData((OpcodeAction)Opcodes.SBIW, (OpcodeAction)Reference.SBIW, 0x9700).SetName("Word_SBIW");
    }

    [TestCaseSource(nameof(RegisterPairs))]
    public void Register_Pair_Matches_Reference(OpcodeAction handler, OpcodeAction reference, int baseOpcode)
    {
        var mismatch = new Mismatch();
        foreach (var flags in AllFlags)
        {
            for (var a = 0; a < 256; a++)
            for (var b = 0; b < 256; b++)
                mismatch.Check(handler, reference, RegReg(baseOpcode), flags, a, b, Load8x2);
            for (var a = 0; a < 256; a++)
                mismatch.Check(handler, reference, SameReg(baseOpcode), flags, a, a, Load8x2);
        }
        mismatch.AssertNone();
    }

    [TestCaseSource(nameof(Immediates))]
    public void Immediate_Matches_Reference(OpcodeAction handler, OpcodeAction reference, int baseOpcode)
    {
        var mismatch = new Mismatch();
        foreach (var flags in AllFlags)
            for (var k = 0; k < 256; k++)
            {
                var opcode = RegImm(baseOpcode, k);
                for (var a = 0; a < 256; a++)
                    mismatch.Check(handler, reference, opcode, flags, a, k, Load8x2);
            }
        mismatch.AssertNone();
    }

    [TestCaseSource(nameof(SingleRegisters))]
    public void Single_Register_Matches_Reference(OpcodeAction handler, OpcodeAction reference, int opcode)
    {
        var mismatch = new Mismatch();
        foreach (var flags in AllFlags)
            for (var a = 0; a < 256; a++)
                mismatch.Check(handler, reference, (ushort)opcode, flags, a, 0, Load8x2);
        mismatch.AssertNone();
    }

    [TestCaseSource(nameof(Words))]
    public void Word_Matches_Reference(OpcodeAction handler, OpcodeAction reference, int baseOpcode)
    {
        // Only H survives from the previous flags; all clear and all set cover it with every other bit.
        var mismatch = new Mismatch();
        foreach (var flags in new[] { 0x00, 0x3f })
            for (var k = 0; k < 64; k++)
            {
                var opcode = Word(baseOpcode, k);
                for (var a = 0; a < 0x10000; a++)
                    mismatch.Check(handler, reference, opcode, flags, a, k, Load16);
            }
        mismatch.AssertNone();
    }

    private static void Load8x2(AvrCpu cpu, int a, int b)
    {
        cpu.Mmio.Data[16] = (byte)a;
        cpu.Mmio.Data[17] = (byte)b;
    }

    private static void Load16(AvrCpu cpu, int a, int b) => cpu.SetReg16(24, (ushort)a);

    private sealed class Mismatch
    {
        private readonly AvrCpu _actual = new(new ushort[16]);
        private readonly AvrCpu _expected = new(new ushort[16]);
        private long _count;
        private string? _first;

        public void Check(OpcodeAction handler, OpcodeAction reference, ushort opcode, int flags, int a, int b,
            Action<AvrCpu, int, int> load)
        {
            load(_actual, a, b);
            load(_expected, a, b);
            _actual._sregArith = (byte)flags;
            _expected._sregArith = (byte)flags;
            handler(_actual, opcode);
            reference(_expected, opcode);
            if (_actual._sregArith == _expected._sregArith &&
                _actual.Mmio.Data.AsSpan(0, 32).SequenceEqual(_expected.Mmio.Data.AsSpan(0, 32)))
                return;
            if (_count++ == 0)
                _first = $"opcode 0x{opcode:X4}, a=0x{a:X2}, b=0x{b:X2}, flags in 0x{flags:X2}: " +
                         $"sreg 0x{_actual._sregArith:X2} (reference 0x{_expected._sregArith:X2}), " +
                         $"registers [{Convert.ToHexString(_actual.Mmio.Data, 0, 32)}] " +
                         $"(reference [{Convert.ToHexString(_expected.Mmio.Data, 0, 32)}])";
            // Keep comparing from identical state.
            _actual.Mmio.Data.AsSpan(0, 32).CopyTo(_expected.Mmio.Data);
        }

        public void AssertNone() => Assert.That(_count, Is.Zero, $"{_count} mismatches, first: {_first}");
    }

    /// <summary>
    /// The handlers as they were before the rewrite, copied verbatim from Opcodes.cs.
    /// </summary>
    private static unsafe class Reference
    {
        public static void ADC(AvrCpu cpu, ushort opcode)
        {
            var d = cpu._data[(opcode & 0x1f0) >> 4];
            var r = cpu._data[(opcode & 0xf) | (opcode & 0x200) >> 5];
            var sum = d + r + (cpu._sregArith & 1);
            var R = (byte)(sum & 255);
            cpu._data[(opcode & 0x1f0) >> 4] = R;
            var sreg = 0;
            sreg |= R == 0 ? 2 : 0;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((R ^ r) & (d ^ R) & 128) != 0 ? 8 : 0;
            sreg |= (sreg >> 2 & 1 ^ sreg >> 3 & 1) != 0 ? 0x10 : 0;
            sreg |= (sum & 256) != 0 ? 1 : 0;
            sreg |= (8 & (d & r | r & ~R | ~R & d)) != 0 ? 0x20 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void ADD(AvrCpu cpu, ushort opcode)
        {
            var d = cpu._data[(opcode & 0x1f0) >> 4];
            var r = cpu._data[(opcode & 0xf) | (opcode & 0x200) >> 5];
            var R = (byte)(d + r);
            cpu._data[(opcode & 0x1f0) >> 4] = R;
            var sreg = 0;
            sreg |= R == 0 ? 2 : 0;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((R ^ r) & (R ^ d) & 128) != 0 ? 8 : 0;
            sreg |= (sreg >> 2 & 1 ^ sreg >> 3 & 1) != 0 ? 0x10 : 0;
            sreg |= (d + r & 256) != 0 ? 1 : 0;
            sreg |= (8 & (d & r | r & ~R | ~R & d)) != 0 ? 0x20 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void ADIW(AvrCpu cpu, ushort opcode)
        {
            var addr = (ushort)(2 * ((opcode & 0x30) >> 4) + 24);
            var value = cpu.GetReg16(addr);
            var R = (ushort)(value + ((opcode & 0xf) | ((opcode & 0xc0) >> 2)) & 0xffff);
            cpu.SetReg16(addr, R);
            var sreg = cpu._sregArith & 0x20;
            sreg |= R == 0 ? 2 : 0;
            sreg |= (0x8000 & R) != 0 ? 4 : 0;
            sreg |= (~value & R & 0x8000) != 0 ? 8 : 0;
            sreg |= ((sreg >> 2 & 1) ^ (sreg >> 3 & 1)) != 0 ? 0x10 : 0;
            sreg |= (~R & value & 0x8000) != 0 ? 1 : 0;
            cpu._sregArith = (byte)sreg;
            cpu.Cycles++;
        }

        public static void AND(AvrCpu cpu, ushort opcode)
        {
            var R = (byte)(cpu._data[(opcode & 0x1f0) >> 4] & cpu._data[(opcode & 0xf) | (opcode & 0x200) >> 5]);
            cpu._data[(opcode & 0x1f0) >> 4] = R;
            var sreg = cpu._sregArith & 0x21;
            sreg |= R == 0 ? 2 : 0;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((sreg >> 2 & 1) ^ (sreg >> 3 & 1)) != 0 ? 0x10 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void ANDI(AvrCpu cpu, ushort opcode)
        {
            var R = (byte)(cpu._data[((opcode & 0xf0) >> 4) + 16] & ((opcode & 0xf) | ((opcode & 0xf00) >> 4)));
            cpu._data[((opcode & 0xf0) >> 4) + 16] = R;
            var sreg = cpu._sregArith & 0x21;
            sreg |= R == 0 ? 2 : 0;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((sreg >> 2 & 1) ^ (sreg >> 3 & 1)) != 0 ? 0x10 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void ASR(AvrCpu cpu, ushort opcode)
        {
            var value = cpu._data[(opcode & 0x1f0) >> 4];
            var R = (byte)((value >> 1) | (128 & value));
            cpu._data[(opcode & 0x1f0) >> 4] = R;
            var sreg = cpu._sregArith & 0x20;
            sreg |= R == 0 ? 2 : 0;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= value & 1;
            sreg |= (((sreg >> 2) & 1) ^ (sreg & 1)) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void COM(AvrCpu cpu, ushort opcode)
        {
            var d = (opcode & 0x1f0) >> 4;
            var R = (byte)(255 - cpu._data[d]);
            cpu._data[d] = R;
            var sreg = (cpu._sregArith & 0x20) | 1;
            sreg |= R == 0 ? 2 : 0;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((sreg >> 2) & 1 ^ (sreg >> 3) & 1) != 0 ? 0x10 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void CP(AvrCpu cpu, ushort opcode)
        {
            var val1 = cpu._data[(opcode & 0x1f0) >> 4];
            var val2 = cpu._data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
            var R = val1 - val2;
            var sreg = 0;
            sreg |= R == 0 ? 2 : 0;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((val1 ^ val2) & (val1 ^ R) & 128) != 0 ? 8 : 0;
            sreg |= ((sreg >> 2 & 1) ^ (sreg >> 3 & 1)) != 0 ? 0x10 : 0;
            sreg |= val2 > val1 ? 1 : 0;
            sreg |= (8 & (~val1 & val2 | val2 & R | R & ~val1)) != 0 ? 0x20 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void CPC(AvrCpu cpu, ushort opcode)
        {
            var arg1 = cpu._data[(opcode & 0x1f0) >> 4];
            var arg2 = cpu._data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
            int oldArith = cpu._sregArith;
            var r = arg1 - arg2 - (oldArith & 1);
            var sreg = (((byte)r == 0 && ((oldArith >> 1) & 1) != 0) ? 2 : 0) | (arg2 + (oldArith & 1) > arg1 ? 1 : 0);
            sreg |= ((128 & r) != 0 ? 4 : 0);
            sreg |= ((arg1 ^ arg2) & (arg1 ^ r) & 128) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= (8 & ((~arg1 & arg2) | (arg2 & r) | (r & ~arg1))) != 0 ? 0x20 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void CPI(AvrCpu cpu, ushort opcode)
        {
            var arg1 = cpu._data[((opcode & 0xf0) >> 4) + 16];
            var arg2 = (opcode & 0xf) | ((opcode & 0xf00) >> 4);
            var r = arg1 - arg2;
            var sreg = 0;
            sreg |= r == 0 ? 2 : 0;
            sreg |= (128 & r) != 0 ? 4 : 0;
            sreg |= ((arg1 ^ arg2) & (arg1 ^ r) & 128) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= arg2 > arg1 ? 1 : 0;
            sreg |= (8 & ((~arg1 & arg2) | (arg2 & r) | (r & ~arg1))) != 0 ? 0x20 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void DEC(AvrCpu cpu, ushort opcode)
        {
            var value = cpu._data[(opcode & 0x1f0) >> 4];
            var r = (byte)(value - 1);
            cpu._data[(opcode & 0x1f0) >> 4] = r;
            var sreg = cpu._sregArith & 0x21;
            sreg |= r == 0 ? 2 : 0;
            sreg |= (128 & r) != 0 ? 4 : 0;
            sreg |= 128 == value ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void EOR(AvrCpu cpu, ushort opcode)
        {
            var R = (byte)(cpu._data[(opcode & 0x1f0) >> 4] ^ cpu._data[(opcode & 0xf) | ((opcode & 0x200) >> 5)]);
            cpu._data[(opcode & 0x1f0) >> 4] = R;
            var sreg = cpu._sregArith & 0x21;
            sreg |= R == 0 ? 2 : 0;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((sreg >> 2 & 1) ^ (sreg >> 3 & 1)) != 0 ? 0x10 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void INC(AvrCpu cpu, ushort opcode)
        {
            var d = cpu._data[(opcode & 0x1f0) >> 4];
            var r = (d + 1) & 255;
            cpu._data[(opcode & 0x1f0) >> 4] = (byte)r;
            var sreg = cpu._sregArith & 0x21;
            sreg |= r == 0 ? 2 : 0;
            sreg |= (128 & r) != 0 ? 4 : 0;
            sreg |= 127 == d ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void LSR(AvrCpu cpu, ushort opcode)
        {
            var value = cpu._data[(opcode & 0x1f0) >> 4];
            var R = (byte)(value >> 1);
            cpu._data[(opcode & 0x1f0) >> 4] = R;
            var sreg = cpu._sregArith & 0x20;
            sreg |= R == 0 ? 2 : 0;
            sreg |= value & 1;
            sreg |= ((sreg >> 2) & 1 ^ (sreg & 1)) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void NEG(AvrCpu cpu, ushort opcode)
        {
            var d = (opcode & 0x1f0) >> 4;
            var value = cpu._data[d];
            var R = (byte)(0 - value);
            cpu._data[d] = R;
            var sreg = 0;
            sreg |= R == 0 ? 2 : 0;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= 128 == R ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= R == 0 ? 0 : 1;
            sreg |= (8 & (R | value)) != 0 ? 0x20 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void OR(AvrCpu cpu, ushort opcode)
        {
            var R = cpu._data[(opcode & 0x1f0) >> 4] | cpu._data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
            cpu._data[(opcode & 0x1f0) >> 4] = (byte)R;
            var sreg = cpu._sregArith & 0x21;
            sreg |= R == 0 ? 2 : 0;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((sreg >> 2 & 1) ^ (sreg >> 3 & 1)) != 0 ? 0x10 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void SBR(AvrCpu cpu, ushort opcode)
        {
            var R = cpu._data[((opcode & 0xf0) >> 4) + 16] | ((opcode & 0xf) | ((opcode & 0xf00) >> 4));
            cpu._data[((opcode & 0xf0) >> 4) + 16] = (byte)R;
            var sreg = cpu._sregArith & 0x21;
            sreg |= R == 0 ? 2 : 0;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((sreg >> 2 & 1) ^ (sreg >> 3 & 1)) != 0 ? 0x10 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void ROR(AvrCpu cpu, ushort opcode)
        {
            var d = cpu._data[(opcode & 0x1f0) >> 4];
            var r = (byte)((d >> 1) | ((cpu._sregArith & 1) << 7));
            cpu._data[(opcode & 0x1f0) >> 4] = r;
            var sreg = cpu._sregArith & 0x20;
            sreg |= r == 0 ? 2 : 0;
            sreg |= (128 & r) != 0 ? 4 : 0;
            sreg |= d & 1;
            sreg |= ((sreg >> 2) & 1 ^ (sreg & 1)) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void SBC(AvrCpu cpu, ushort opcode)
        {
            var val1 = cpu._data[(opcode & 0x1f0) >> 4];
            var val2 = cpu._data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
            int oldArith = cpu._sregArith;
            var R = (byte)(val1 - val2 - (oldArith & 1));
            cpu._data[(opcode & 0x1f0) >> 4] = R;
            var sreg = ((R == 0 && ((oldArith >> 1) & 1) != 0) ? 2 : 0) | (val2 + (oldArith & 1) > val1 ? 1 : 0);
            sreg |= ((128 & R) != 0 ? 4 : 0);
            sreg |= ((val1 ^ val2) & (val1 ^ R) & 128) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= (8 & ((~val1 & val2) | (val2 & R) | (R & ~val1))) != 0 ? 0x20 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void SBCI(AvrCpu cpu, ushort opcode)
        {
            var val1 = cpu._data[((opcode & 0xf0) >> 4) + 16];
            var val2 = (opcode & 0xf) | ((opcode & 0xf00) >> 4);
            int oldArith = cpu._sregArith;
            var R = (byte)(val1 - val2 - (oldArith & 1));
            cpu._data[((opcode & 0xf0) >> 4) + 16] = R;
            var sreg = ((R == 0 && ((oldArith >> 1) & 1) != 0) ? 2 : 0) | (val2 + (oldArith & 1) > val1 ? 1 : 0);
            sreg |= ((128 & R) != 0 ? 4 : 0);
            sreg |= ((val1 ^ val2) & (val1 ^ R) & 128) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= (8 & ((~val1 & val2) | (val2 & R) | (R & ~val1))) != 0 ? 0x20 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void SBIW(AvrCpu cpu, ushort opcode)
        {
            var i = 2 * ((opcode & 0x30) >> 4) + 24;
            var a = cpu.GetReg16(i);
            var l = (opcode & 0xf) | ((opcode & 0xc0) >> 2);
            var R = a - l;
            cpu.SetReg16(i, (ushort)R);
            // SBIW does not affect the H flag (AVR Instruction Set Manual: S V N Z C only),
            // so preserve the existing H bit (0x20) rather than computing it.
            var sreg = cpu._sregArith & 0x20;
            sreg |= R == 0 ? 2 : 0;
            sreg |= (0x8000 & R) != 0 ? 4 : 0;
            sreg |= (a & ~R & 0x8000) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= l > a ? 1 : 0;
            cpu._sregArith = (byte)sreg;
            cpu.Cycles++;
        }

        public static void SUB(AvrCpu cpu, ushort opcode)
        {
            var val1 = cpu._data[(opcode & 0x1f0) >> 4];
            var val2 = cpu._data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
            var R = (byte)(val1 - val2);

            cpu._data[(opcode & 0x1f0) >> 4] = R;
            var sreg = 0;
            sreg |= R == 0 ? 2 : 0;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((val1 ^ val2) & (val1 ^ R) & 128) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= val2 > val1 ? 1 : 0;
            sreg |= (8 & ((~val1 & val2) | (val2 & R) | (R & ~val1))) != 0 ? 0x20 : 0;
            cpu._sregArith = (byte)sreg;
        }

        public static void SUBI(AvrCpu cpu, ushort opcode)
        {
            var val1 = cpu._data[((opcode & 0xf0) >> 4) + 16];
            var val2 = (opcode & 0xf) | ((opcode & 0xf00) >> 4);
            var R = (byte)(val1 - val2);
            cpu._data[((opcode & 0xf0) >> 4) + 16] = R;
            var sreg = 0;
            sreg |= R == 0 ? 2 : 0;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((val1 ^ val2) & (val1 ^ R) & 128) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= val2 > val1 ? 1 : 0;
            sreg |= (8 & ((~val1 & val2) | (val2 & R) | (R & ~val1))) != 0 ? 0x20 : 0;
            cpu._sregArith = (byte)sreg;
        }
    }
}
