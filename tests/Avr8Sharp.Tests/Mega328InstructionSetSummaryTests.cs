using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using Ref = Avr8Sharp.Tests.Mega328InstructionSetReference;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Every row of the ATmega328P's Instruction Set Summary (DS40002061B, chapter 37) on each of the three decoders,
/// against <see cref="Mega328InstructionSetReference"/>, which is written from the AVR Instruction Set Manual's
/// operations and flag equations. The arithmetic rows run every operand pair (or every operand and constant) under
/// carry and zero in and out and with the other flags set and clear; the branch and flag rows run every SREG value;
/// the jumps and calls every offset or target; the loads, stores and LPM every encoding over a spread of addresses.
/// After each instruction the register file, the I/O space, SREG, SP, every byte the instruction wrote, the program
/// counter and the clocks must match.
/// </summary>
[TestFixture(typeof(SwitchDecoder))]
[TestFixture(typeof(LutDecoder))]
[TestFixture(typeof(NativeLutDecoder))]
public class Mega328InstructionSetSummaryTests<TDecoder> where TDecoder : struct, IInstructionDecoder
{
    private const int C = Ref.C, Z = Ref.Z, T = Ref.T, I = Ref.I, H = Ref.H;
    private const uint Here = 0x0100;

    // In and out of every flag that matters: carry and zero in, the other flags all set or all clear
    private static readonly int[] FlagsIn = [0x00, 0xFF, C, Z, C | Z, 0xFF & ~C, 0xFF & ~Z, I | T | H];
    // What a skip can land on: one-word instructions, and LDS, STS, JMP and CALL, the two-word ones
    private static readonly ushort[] NextWords = [0x0000, 0x9001, 0xFFFF, 0x2F01, 0x9000, 0x91F0, 0x9200, 0x93FF, 0x940C, 0x95FD, 0x940E, 0x95FF];

    private AvrCpu _cpu = null!;
    private Ref _ref = null!;
    private TDecoder _decoder;
    private Random _rng = null!;
    private readonly List<string> _mismatches = [];
    private readonly byte[] _before = new byte[0x60];
    private bool _fullCompare;
    private bool _ignoreClocks;
    private string _row = "";
    private long _steps;

    [SetUp]
    public void SetUp()
    {
        _cpu = new AvrCpu(new ushort[Ref.FlashWords], 2048);
        _ref = new Ref { Flash = _cpu.ProgramMemory };
        _decoder = new TDecoder();
        _rng = new Random(328);
        _mismatches.Clear();
        _fullCompare = false;
        _ignoreClocks = false;
        _steps = 0;
        _ = _cpu.Sreg;
        Array.Copy(_cpu.Mmio.Data, _ref.Data, Ref.DataBytes);
    }

    private unsafe void Set(int address, int value)
    {
        _ref.Data[address] = (byte)value;
        _cpu.Mmio.Data[address] = (byte)value;
        if (address == Ref.Sreg) _cpu._sregArith = (byte)(value & 0x3F);
    }

    private void SetWord(int address, int value) { Set(address, value & 0xFF); Set(address + 1, (value >> 8) & 0xFF); }

    private void RandomState()
    {
        for (var r = 0; r < 26; r++) Set(r, _rng.Next(256));
        foreach (var p in new[] { 26, 28, 30 }) SetWord(p, _rng.Next(0x100, 0x8C0));
        Set(Ref.Sreg, _rng.Next(256));
        SetWord(Ref.Spl, _rng.Next(0x104, 0x8FD));
    }

    private unsafe void Resync()
    {
        Array.Copy(_ref.Data, _cpu.Mmio.Data, Ref.DataBytes);
        _cpu._sregArith = (byte)(_ref.Data[Ref.Sreg] & 0x3F);
    }

    private void Run(ushort op, int word2 = -1, uint pc = Here)
    {
        _steps++;
        _cpu.ProgramMemory[pc] = op;
        if (word2 >= 0) _cpu.ProgramMemory[(pc + 1) & (Ref.FlashWords - 1)] = (ushort)word2;
        Array.Copy(_ref.Data, _before, _before.Length);
        _ref.Pc = pc;
        var kind = _ref.Execute();
        if (kind is Ref.Kind.Undefined or Ref.Kind.NotModelledHere) return;
        _cpu.Pc = pc;
        _cpu.Cycles = 0;
        if (kind == Ref.Kind.Absent)
        {
            try { _decoder.Decode(_cpu); Report(op, word2, pc, "executed an instruction the ATmega328P does not have"); }
            catch (AvrUnsupportedInstructionException) { }
            Resync();
            return;
        }
        try { _decoder.Decode(_cpu); }
        catch (Exception e) { Report(op, word2, pc, $"threw {e.GetType().Name}"); Resync(); return; }
        _ = _cpu.Sreg;
        string? what = null;
        if (_cpu.Pc != _ref.Pc) what = $"PC {_cpu.Pc:X4}, want {_ref.Pc:X4}";
        else if (!_ignoreClocks && _cpu.Cycles != (ulong)_ref.Cycles) what = $"{_cpu.Cycles} clocks, want {_ref.Cycles}";
        else
        {
            var data = _cpu.Mmio.Data;
            var end = _fullCompare ? Ref.DataBytes : 0x60;
            for (var a = 0; a < end && what == null; a++)
                if (data[a] != _ref.Data[a]) what = $"[{a:X3}] = {data[a]:X2}, want {_ref.Data[a]:X2}";
            foreach (var a in _ref.Touched)
                if (what == null && data[a] != _ref.Data[a]) what = $"[{a:X3}] = {data[a]:X2}, want {_ref.Data[a]:X2}";
        }
        if (what != null) { Report(op, word2, pc, what); Resync(); }
    }

    private void Report(ushort op, int word2, uint pc, string what)
    {
        if (_mismatches.Count > 12) return;
        if (_mismatches.Count == 12) { _mismatches.Add("..."); return; }
        int d = (op >> 4) & 0x1F, r = (op & 0xF) | ((op >> 5) & 0x10);
        _mismatches.Add($"{_row}: {op:X4}{(word2 >= 0 ? $" {word2:X4}" : "")} at {pc:X4}, before r{d}={_before[d]:X2} r{r}={_before[r]:X2} " +
                        $"SREG={_before[0x5F]:X2} SP={_before[0x5E]:X2}{_before[0x5D]:X2} X={_before[27]:X2}{_before[26]:X2} " +
                        $"Y={_before[29]:X2}{_before[28]:X2} Z={_before[31]:X2}{_before[30]:X2}: {what}");
    }

    private void Finish()
    {
        _ = _cpu.Sreg;
        for (var a = 0; a < Ref.DataBytes; a++)
            if (_cpu.Mmio.Data[a] != _ref.Data[a]) { _mismatches.Add($"{_row}: data [{a:X3}] differs at the end ({_cpu.Mmio.Data[a]:X2}, want {_ref.Data[a]:X2})"); break; }
        Assert.That(_steps, Is.GreaterThan(0));
        Assert.That(_mismatches, Is.Empty, $"{_steps} instructions run");
    }

    // ---- encoders ----
    private static ushort RR(int b, int d, int r) => (ushort)(b | (r & 0x10) << 5 | d << 4 | (r & 0xF));
    private static ushort RK(int b, int d, int k) => (ushort)(b | (k & 0xF0) << 4 | (d - 16) << 4 | (k & 0xF));
    private static ushort R1(int b, int d) => (ushort)(b | d << 4);
    private static ushort Word(int b, int d, int k) => (ushort)(b | ((d - 24) / 2) << 4 | (k & 0x30) << 2 | (k & 0xF));

    // ---- sweeps ----
    private void TwoRegisters(Func<int, int, ushort> encode, int[] ds, int[] rs, int d = 16, int r = 17)
    {
        foreach (var f in FlagsIn)
        for (var a = 0; a < 256; a++)
        for (var b = 0; b < 256; b++)
        {
            Set(d, a); Set(r, b); Set(Ref.Sreg, f);
            Run(encode(d, r));
        }
        foreach (var dd in ds)
        foreach (var rr in rs)
        for (var i = 0; i < 6; i++) { RandomState(); Run(encode(dd, rr)); }
    }

    private void SameRegister(Func<int, ushort> encode, int[] ds)
    {
        foreach (var d in ds)
        for (var f = 0; f < 256; f++)
        for (var a = 0; a < 256; a++)
        {
            Set(d, a); Set(Ref.Sreg, f);
            Run(encode(d));
        }
    }

    private void Immediate(int b, Func<int, int> constant)
    {
        foreach (var f in FlagsIn)
        for (var a = 0; a < 256; a++)
        for (var k = 0; k < 256; k++)
        {
            Set(16, a); Set(Ref.Sreg, f);
            Run(RK(b, 16, constant(k)));
        }
        for (var d = 16; d < 32; d++)
        for (var k = 0; k < 256; k++) { RandomState(); Run(RK(b, d, constant(k))); }
    }

    private void WordImmediate(int b)
    {
        for (var a = 0; a < 0x10000; a++)
        for (var k = 0; k < 64; k++)
        {
            SetWord(24, a); Set(Ref.Sreg, (a * 7 + k * 13) & 0xFF);
            Run(Word(b, 24, k));
        }
        foreach (var d in new[] { 26, 28, 30 })
        for (var k = 0; k < 64; k++)
        for (var i = 0; i < 64; i++) { RandomState(); SetWord(d, i < 8 ? new[] { 0, 1, 0x3F, 0x7FFF, 0x8000, 0xFFC1, 0xFFFF, 0x7FC1 }[i] : _rng.Next(0x10000)); Run(Word(b, d, k)); }
    }

    private void Multiply(int b, int lo, int hi, Func<int, int, ushort> encode)
    {
        var regs = Enumerable.Range(lo, hi - lo + 1).ToArray();
        TwoRegisters(encode, regs, regs);
    }

    private void Branch(int s, bool set)
    {
        var b = set ? 0xF000 : 0xF400;
        foreach (var pc in new uint[] { Here, 0x0000, 0x3FFF })
        for (var k = 0; k < 128; k++)
        for (var f = 0; f < 256; f++)
        {
            Set(Ref.Sreg, f);
            Run((ushort)(b | k << 3 | s), -1, pc);
        }
    }

    private void FlagOperation(ushort op)
    {
        for (var f = 0; f < 256; f++) { Set(Ref.Sreg, f); Run(op); }
    }

    private void SkipOnRegister(int b)
    {
        foreach (var next in NextWords)
        for (var r = 0; r < 32; r++)
        for (var bit = 0; bit < 8; bit++)
        for (var v = 0; v < 256; v++)
        {
            if (v % 16 == 0) RandomState();
            Set(r, v);
            Run((ushort)(b | r << 4 | bit), next);
        }
    }

    private void IoBit(int b, bool skip)
    {
        foreach (var next in skip ? NextWords : [(ushort)0])
        for (var a = 0; a < 32; a++)
        for (var bit = 0; bit < 8; bit++)
        for (var v = 0; v < 256; v++)
        {
            Set(0x20 + a, v);
            Run((ushort)(b | a << 3 | bit), next);
        }
    }

    private void OneRegister(int b)
    {
        for (var d = 0; d < 32; d++)
        for (var f = 0; f < 256; f++)
        for (var a = 0; a < 256; a++)
        {
            Set(d, a); Set(Ref.Sreg, f);
            Run(R1(b, d));
        }
    }

    private static readonly int[] All = Enumerable.Range(0, 32).ToArray();
    private static readonly int[] Upper = Enumerable.Range(16, 16).ToArray();

    // Data addresses the pointer can hold: the register file, the I/O space with SP and SREG, the extended I/O,
    // and SRAM from its start to the top that a displacement of 63 can still reach
    private IEnumerable<int> Addresses()
    {
        for (var a = 1; a < 0x100; a++) yield return a;
        foreach (var a in new[] { 0x100, 0x101, 0x5FF, 0x600, 0x8BF, 0x8C0 }) yield return a;
        for (var i = 0; i < 32; i++) yield return _rng.Next(0x100, 0x8C1);
    }

    private void Pointer(int b, int pointer, bool store, bool displacement)
    {
        _fullCompare = true;
        for (var reg = 0; reg < 32; reg++)
        foreach (var q in displacement ? Enumerable.Range(0, 64) : [0])
        foreach (var address in displacement ? Addresses().Where((_, i) => i % 7 == q % 7) : Addresses())
        {
            if (address + q >= 0x900) continue;
            RandomState();
            SetWord(pointer, address);
            if (address + q < pointer || address + q > pointer + 1) Set(address + q, _rng.Next(256));
            var op = displacement
                ? (ushort)(b | (q & 0x20) << 8 | (q & 0x18) << 7 | (q & 7) | reg << 4)
                : (ushort)(b | reg << 4);
            Run(op);
        }
    }

    private void Direct(bool store)
    {
        _fullCompare = true;
        for (var reg = 0; reg < 32; reg++)
        for (var k = 0; k < 0x900; k += reg < 4 ? 1 : 17)
        {
            RandomState();
            Run((ushort)((store ? 0x9200 : 0x9000) | reg << 4), k);
        }
    }

    private void ProgramMemory(Func<int, ushort> encode, int[] regs)
    {
        for (var w = 0; w < Ref.FlashWords; w++) _cpu.ProgramMemory[w] = (ushort)_rng.Next(0x10000);
        foreach (var d in regs)
        for (var z = 0; z < 0x10000; z += d is 0 or 5 ? 1 : 251)
        {
            SetWord(30, z);
            Run(encode(d));
        }
    }

    private void Stack(Action<int, int> step)
    {
        _fullCompare = true;
        for (var r = 0; r < 32; r++)
        foreach (var sp in new[] { 0x104, 0x105, 0x1FF, 0x200, 0x8FB, 0x8FC }.Concat(Enumerable.Range(0, 8).Select(_ => _rng.Next(0x104, 0x8FD))))
        {
            RandomState();
            SetWord(Ref.Spl, sp);
            step(r, sp);
        }
    }

    private void ReturnFrom(ushort op)
    {
        _fullCompare = true;
        for (var ret = 0; ret < 0x10000; ret++)
        {
            var sp = _rng.Next(0x104, 0x8FD);
            SetWord(Ref.Spl, sp);
            Set(sp + 1, ret >> 8);
            Set(sp + 2, ret & 0xFF);
            Set(Ref.Sreg, ret & 0xFF);
            Run(op);
        }
    }

    private void Relative(int b)
    {
        _fullCompare = b == 0xD000;
        foreach (var pc in new uint[] { 0x0000, Here, 0x2000, 0x3FFF })
        for (var k = 0; k < 0x1000; k++)
        {
            if (b == 0xD000 && pc == 0x3FFF) continue; // the return address past the end: CallFromTheLastWord_PushesTheUnwrappedReturnAddress
            SetWord(Ref.Spl, _rng.Next(0x104, 0x8FD));
            Run((ushort)(b | k), -1, pc);
        }
    }

    private void Indirect(ushort op)
    {
        _fullCompare = op == 0x9509;
        for (var z = 0; z < 0x10000; z++)
        {
            SetWord(30, z);
            SetWord(Ref.Spl, _rng.Next(0x104, 0x8FD));
            Run(op);
        }
    }

    private void Absolute(bool call)
    {
        _fullCompare = call;
        IEnumerable<int> targets = Enumerable.Range(0, 0x4000).Concat(Enumerable.Range(0, 64).Select(_ => _rng.Next(0x400000)));
        foreach (var pc in call ? new uint[] { Here, 0x3FFD } : [Here, 0x3FFE])
        foreach (var k in targets)
        {
            SetWord(Ref.Spl, _rng.Next(0x104, 0x8FD));
            var op = (ushort)((call ? 0x940E : 0x940C) | (k >> 17 & 0x1F) << 4 | (k >> 16 & 1));
            Run(op, k & 0xFFFF, pc);
        }
    }

    private static readonly (string Name, int Bit, bool Set)[] BranchAliases =
    [
        ("BREQ", 1, true), ("BRNE", 1, false), ("BRCS", 0, true), ("BRCC", 0, false), ("BRSH", 0, false), ("BRLO", 0, true),
        ("BRMI", 2, true), ("BRPL", 2, false), ("BRGE", 4, false), ("BRLT", 4, true), ("BRHS", 5, true), ("BRHC", 5, false),
        ("BRTS", 6, true), ("BRTC", 6, false), ("BRVS", 3, true), ("BRVC", 3, false), ("BRIE", 7, true), ("BRID", 7, false),
    ];

    private static readonly (string Name, int Bit, bool Set)[] FlagAliases =
    [
        ("SEC", 0, true), ("CLC", 0, false), ("SEN", 2, true), ("CLN", 2, false), ("SEZ", 1, true), ("CLZ", 1, false),
        ("SEI", 7, true), ("CLI", 7, false), ("SES", 4, true), ("CLS", 4, false), ("SEV", 3, true), ("CLV", 3, false),
        ("SET", 6, true), ("CLT", 6, false), ("SEH", 5, true), ("CLH", 5, false),
    ];

    private static Dictionary<string, Action<Mega328InstructionSetSummaryTests<TDecoder>>> Rows()
    {
        var rows = new Dictionary<string, Action<Mega328InstructionSetSummaryTests<TDecoder>>>
        {
            ["ADD"] = t => t.TwoRegisters((d, r) => RR(0x0C00, d, r), All, All),
            ["ADC"] = t => t.TwoRegisters((d, r) => RR(0x1C00, d, r), All, All),
            ["ADIW"] = t => t.WordImmediate(0x9600),
            ["SUB"] = t => t.TwoRegisters((d, r) => RR(0x1800, d, r), All, All),
            ["SUBI"] = t => t.Immediate(0x5000, k => k),
            ["SBC"] = t => t.TwoRegisters((d, r) => RR(0x0800, d, r), All, All),
            ["SBCI"] = t => t.Immediate(0x4000, k => k),
            ["SBIW"] = t => t.WordImmediate(0x9700),
            ["AND"] = t => t.TwoRegisters((d, r) => RR(0x2000, d, r), All, All),
            ["ANDI"] = t => t.Immediate(0x7000, k => k),
            ["OR"] = t => t.TwoRegisters((d, r) => RR(0x2800, d, r), All, All),
            ["ORI"] = t => t.Immediate(0x6000, k => k),
            ["EOR"] = t => t.TwoRegisters((d, r) => RR(0x2400, d, r), All, All),
            ["COM"] = t => t.OneRegister(0x9400),
            ["NEG"] = t => t.OneRegister(0x9401),
            ["SBR"] = t => t.Immediate(0x6000, k => k), // SBR Rd,K is ORI Rd,K
            ["CBR"] = t => t.Immediate(0x7000, k => 0xFF - k), // CBR Rd,K is ANDI Rd,(0xFF - K)
            ["INC"] = t => t.OneRegister(0x9403),
            ["DEC"] = t => t.OneRegister(0x940A),
            ["TST"] = t => t.SameRegister(d => RR(0x2000, d, d), All), // AND Rd,Rd
            ["CLR"] = t => t.SameRegister(d => RR(0x2400, d, d), All), // EOR Rd,Rd
            ["SER"] = t => { for (var d = 16; d < 32; d++) for (var f = 0; f < 256; f++) { t.RandomState(); t.Set(Ref.Sreg, f); t.Run(RK(0xE000, d, 0xFF)); } },
            ["MUL"] = t => t.TwoRegisters((d, r) => RR(0x9C00, d, r), All, All),
            ["MULS"] = t => t.Multiply(0x0200, 16, 31, (d, r) => (ushort)(0x0200 | (d - 16) << 4 | (r - 16))),
            ["MULSU"] = t => t.Multiply(0x0300, 16, 23, (d, r) => (ushort)(0x0300 | (d - 16) << 4 | (r - 16))),
            ["FMUL"] = t => t.Multiply(0x0308, 16, 23, (d, r) => (ushort)(0x0308 | (d - 16) << 4 | (r - 16))),
            ["FMULS"] = t => t.Multiply(0x0380, 16, 23, (d, r) => (ushort)(0x0380 | (d - 16) << 4 | (r - 16))),
            ["FMULSU"] = t => t.Multiply(0x0388, 16, 23, (d, r) => (ushort)(0x0388 | (d - 16) << 4 | (r - 16))),
            ["RJMP"] = t => t.Relative(0xC000),
            ["IJMP"] = t => t.Indirect(0x9409),
            ["JMP"] = t => t.Absolute(false),
            ["RCALL"] = t => t.Relative(0xD000),
            ["ICALL"] = t => t.Indirect(0x9509),
            ["CALL"] = t => t.Absolute(true),
            ["RET"] = t => t.ReturnFrom(0x9508),
            ["RETI"] = t => t.ReturnFrom(0x9518),
            ["CPSE"] = t => { foreach (var next in NextWords) { t._cpu.ProgramMemory[Here + 1] = next; t.TwoRegisters((d, r) => RR(0x1000, d, r), [16, 31], All); } },
            ["CP"] = t => t.TwoRegisters((d, r) => RR(0x1400, d, r), All, All),
            ["CPC"] = t => t.TwoRegisters((d, r) => RR(0x0400, d, r), All, All),
            ["CPI"] = t => t.Immediate(0x3000, k => k),
            ["SBRC"] = t => t.SkipOnRegister(0xFC00),
            ["SBRS"] = t => t.SkipOnRegister(0xFE00),
            ["SBIC"] = t => t.IoBit(0x9900, true),
            ["SBIS"] = t => t.IoBit(0x9B00, true),
            ["BRBS"] = t => { for (var s = 0; s < 8; s++) t.Branch(s, true); },
            ["BRBC"] = t => { for (var s = 0; s < 8; s++) t.Branch(s, false); },
            ["SBI"] = t => t.IoBit(0x9A00, false),
            ["CBI"] = t => t.IoBit(0x9800, false),
            ["LSL"] = t => t.SameRegister(d => RR(0x0C00, d, d), All), // ADD Rd,Rd
            ["LSR"] = t => t.OneRegister(0x9406),
            ["ROL"] = t => t.SameRegister(d => RR(0x1C00, d, d), All), // ADC Rd,Rd
            ["ROR"] = t => t.OneRegister(0x9407),
            ["ASR"] = t => t.OneRegister(0x9405),
            ["SWAP"] = t => t.OneRegister(0x9402),
            ["BSET"] = t => { for (var s = 0; s < 8; s++) t.FlagOperation((ushort)(0x9408 | s << 4)); },
            ["BCLR"] = t => { for (var s = 0; s < 8; s++) t.FlagOperation((ushort)(0x9488 | s << 4)); },
            ["BST"] = t => { for (var r = 0; r < 32; r++) for (var b = 0; b < 8; b++) for (var v = 0; v < 512; v++) { t.Set(r, v & 0xFF); t.Set(Ref.Sreg, (v >> 1 & 0xBF) | (v >> 8) << 6); t.Run((ushort)(0xFA00 | r << 4 | b)); } },
            ["BLD"] = t => { for (var r = 0; r < 32; r++) for (var b = 0; b < 8; b++) for (var v = 0; v < 512; v++) { t.Set(r, v & 0xFF); t.Set(Ref.Sreg, (v >> 1 & 0xBF) | (v >> 8) << 6); t.Run((ushort)(0xF800 | r << 4 | b)); } },
            ["MOV"] = t => { foreach (var d in All) foreach (var r in All) for (var i = 0; i < 8; i++) { t.RandomState(); t.Run(RR(0x2C00, d, r)); } },
            ["MOVW"] = t => { for (var d = 0; d < 16; d++) for (var r = 0; r < 16; r++) for (var i = 0; i < 16; i++) { t.RandomState(); t.Run((ushort)(0x0100 | d << 4 | r)); } },
            ["LDI"] = t => { for (var d = 16; d < 32; d++) for (var k = 0; k < 256; k++) { t.RandomState(); t.Run(RK(0xE000, d, k)); } },
            ["LD X"] = t => t.Pointer(0x900C, 26, false, false),
            ["LD X+"] = t => t.Pointer(0x900D, 26, false, false),
            ["LD -X"] = t => t.Pointer(0x900E, 26, false, false),
            ["LD Y"] = t => t.Pointer(0x8008, 28, false, false),
            ["LD Y+"] = t => t.Pointer(0x9009, 28, false, false),
            ["LD -Y"] = t => t.Pointer(0x900A, 28, false, false),
            ["LDD Y+q"] = t => t.Pointer(0x8008, 28, false, true),
            ["LD Z"] = t => t.Pointer(0x8000, 30, false, false),
            ["LD Z+"] = t => t.Pointer(0x9001, 30, false, false),
            ["LD -Z"] = t => t.Pointer(0x9002, 30, false, false),
            ["LDD Z+q"] = t => t.Pointer(0x8000, 30, false, true),
            ["LDS"] = t => t.Direct(false),
            ["ST X"] = t => t.Pointer(0x920C, 26, true, false),
            ["ST X+"] = t => t.Pointer(0x920D, 26, true, false),
            ["ST -X"] = t => t.Pointer(0x920E, 26, true, false),
            ["ST Y"] = t => t.Pointer(0x8208, 28, true, false),
            ["ST Y+"] = t => t.Pointer(0x9209, 28, true, false),
            ["ST -Y"] = t => t.Pointer(0x920A, 28, true, false),
            ["STD Y+q"] = t => t.Pointer(0x8208, 28, true, true),
            ["ST Z"] = t => t.Pointer(0x8200, 30, true, false),
            ["ST Z+"] = t => t.Pointer(0x9201, 30, true, false),
            ["ST -Z"] = t => t.Pointer(0x9202, 30, true, false),
            ["STD Z+q"] = t => t.Pointer(0x8200, 30, true, true),
            ["STS"] = t => t.Direct(true),
            ["LPM"] = t => t.ProgramMemory(_ => 0x95C8, [0]),
            ["LPM Rd, Z"] = t => t.ProgramMemory(d => R1(0x9004, d), All),
            ["LPM Rd, Z+"] = t => t.ProgramMemory(d => R1(0x9005, d), All),
            ["IN"] = t => { t._fullCompare = true; for (var a = 0; a < 64; a++) foreach (var d in All) for (var i = 0; i < 4; i++) { t.RandomState(); if (a + 0x20 != 0x53) t.Set(a + 0x20, t._rng.Next(256)); t.Run((ushort)(0xB000 | (a & 0x30) << 5 | d << 4 | (a & 0xF))); } },
            ["OUT"] = t => { t._fullCompare = true; for (var a = 0; a < 64; a++) foreach (var r in All) for (var i = 0; i < 4; i++) { t.RandomState(); t.Run((ushort)(0xB800 | (a & 0x30) << 5 | r << 4 | (a & 0xF))); t.Set(0x53, 0); } },
            ["PUSH"] = t => t.Stack((r, _) => t.Run(R1(0x920F, r))),
            ["POP"] = t => t.Stack((r, _) => t.Run(R1(0x900F, r))),
            ["NOP"] = t => t.FlagOperation(0x0000),
            ["SLEEP"] = t => { t.Set(0x53, 0); t.FlagOperation(0x9588); }, // SE clear: the instruction alone, one clock
            ["WDR"] = t => t.FlagOperation(0x95A8),
            ["BREAK"] = t => { t._ignoreClocks = true; t.FlagOperation(0x9598); }, // clocks "N/A"
        };
        foreach (var (name, bit, set) in BranchAliases) rows[name] = t => t.Branch(bit, set);
        foreach (var (name, bit, set) in FlagAliases) rows[name] = t => t.FlagOperation((ushort)((set ? 0x9408 : 0x9488) | bit << 4));
        return rows;
    }

    private static readonly Dictionary<string, Action<Mega328InstructionSetSummaryTests<TDecoder>>> RowTable = Rows();

    public static IEnumerable<string> RowNames() => RowTable.Keys;

    [TestCaseSource(nameof(RowNames))]
    [Description("37, Instruction Set Summary: the row's operation, flags and #Clocks, by the AVR Instruction Set Manual's equations")]
    public void SummaryRow(string row)
    {
        _row = row;
        RowTable[row](this);
        Finish();
    }

    [Test(Description = "Choice: a call from the last words of the flash pushes PC + 1 (or + 2) without wrapping it to the 14 bits of the PC (8.2), so the stack holds 0x4000; the datasheet gives the stacked bits above the PC's width no value. RET drops them: the program counter wraps to 0x0000")]
    public void CallFromTheLastWord_PushesTheUnwrappedReturnAddress()
    {
        SetWord(Ref.Spl, 0x8FF);
        _cpu.ProgramMemory[0x3FFF] = 0xD000; // RCALL .+0
        _cpu.Pc = 0x3FFF;
        _decoder.Decode(_cpu);
        Assert.Multiple(() =>
        {
            Assert.That(_cpu.Pc, Is.EqualTo(0));
            Assert.That(_cpu.Mmio.Data[0x8FF], Is.EqualTo(0x00), "PCL");
            Assert.That(_cpu.Mmio.Data[0x8FE], Is.EqualTo(0x40), "PCH");
        });
        _cpu.ProgramMemory[0] = 0x9508; // RET
        _decoder.Decode(_cpu);
        Assert.That(_cpu.Pc, Is.EqualTo(0));
    }

    [Test(Description = "37 and 7.1: every one of the 65,536 opcodes, in random register, SREG, stack and memory states, does what the manual's encoding gives it; an encoding no instruction of the manual has does nothing (the emulator's rule for reserved opcodes); ELPM, EIJMP, EICALL and the XMEGA instructions are refused")]
    public void EveryOpcode()
    {
        _row = "every opcode";
        _fullCompare = true;
        for (var op = 0; op < 0x10000; op++)
        for (var i = 0; i < 4; i++)
        {
            RandomState();
            Set(0x53, 0);
            var word2 = Ref.IsTwoWord((ushort)op)
                ? (op & 0xFC0F) == 0x9000 ? _rng.Next(0x900) : _rng.Next(0x10000)
                : NextWords[_rng.Next(NextWords.Length)];
            Run((ushort)op, word2, (uint)_rng.Next(0x3FFE));
        }
        Finish();
    }
}
