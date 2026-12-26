namespace Avr8Sharp.Tests;

/// <summary>
/// An ATmega328P executing one instruction, written from the AVR Instruction Set Manual (DS40002198) and the
/// Instruction Set Summary of the ATmega328P datasheet (DS40002061B, chapter 37), not from the emulator. The data
/// space is one array of the datasheet's map (Figure 8-3): r0-r31 at 0x00-0x1F, the I/O registers at 0x20-0x5F with
/// SPL, SPH and SREG at 0x5D, 0x5E and 0x5F, the extended I/O and the 2048 bytes of SRAM up to 0x08FF. The program
/// counter has 14 bits (8.2: "the Program Counter (PC) is 14 bits wide, thus addressing the 16K program memory
/// locations").
/// </summary>
internal sealed class Mega328InstructionSetReference
{
    public const int FlashWords = 0x4000;
    public const int DataBytes = 0x900;
    public const int Sreg = 0x5F, Spl = 0x5D, Sph = 0x5E;
    public const int C = 1, Z = 2, N = 4, V = 8, S = 16, H = 32, T = 64, I = 128;

    /// <summary>What <see cref="Execute"/> found at the program counter.</summary>
    public enum Kind { Executed, Reserved, Undefined, Absent, NotModelledHere }

    public readonly byte[] Data = new byte[DataBytes];
    public ushort[] Flash = new ushort[FlashWords];
    public uint Pc;
    public int Cycles;
    public readonly List<int> Touched = [];

    private static int B(int x, int n) => (x >> n) & 1;
    private static int Signed(int value, int bits) => (value << (32 - bits)) >> (32 - bits);

    public static bool IsTwoWord(ushort op) =>
        (op & 0xFE0F) == 0x9000 || (op & 0xFE0F) == 0x9200 || (op & 0xFE0C) == 0x940C; // LDS, STS, JMP and CALL

    private int Sp { get => Data[Spl] | Data[Sph] << 8; set { W(Spl, (byte)value); W(Sph, (byte)(value >> 8)); } }
    private int Flags => Data[Sreg];

    private void W(int address, byte value) { Data[address] = value; Touched.Add(address); }

    private void SetFlags(int mask, int c, int z, int n, int v, int h)
    {
        var s = n ^ v;
        var value = c | z << 1 | n << 2 | v << 3 | s << 4 | h << 5;
        W(Sreg, (byte)((Flags & ~mask) | (value & mask)));
    }

    private int Pointer(int low) => Data[low] | Data[low + 1] << 8;
    private void SetPointer(int low, int value) { W(low, (byte)value); W(low + 1, (byte)(value >> 8)); }

    private void Push(int b) { var sp = Sp; W(sp, (byte)b); Sp = (sp - 1) & 0xFFFF; }
    private int Pop() { var sp = (Sp + 1) & 0xFFFF; Sp = sp; return Data[sp]; }

    // CALL, RCALL, ICALL: "STACK <- PC + 1 (or + 2); SP <- SP - 2 (2 bytes, 16 bits)". The low byte goes first, to the
    // higher address, as on the silicon (RET pops the high byte first)
    private void PushPc(uint pc) { Push((int)(pc & 0xFF)); Push((int)(pc >> 8)); }
    private uint PopPc() { var high = Pop(); var low = Pop(); return (uint)((high << 8 | low) & (FlashWords - 1)); }

    private static uint Wrap(long pc) => (uint)(pc & (FlashWords - 1));

    private int Add(int d, int r, int cin, int mask)
    {
        var R = (d + r + cin) & 0xFF;
        var h = B(d, 3) & B(r, 3) | B(r, 3) & (1 - B(R, 3)) | (1 - B(R, 3)) & B(d, 3);
        var v = B(d, 7) & B(r, 7) & (1 - B(R, 7)) | (1 - B(d, 7)) & (1 - B(r, 7)) & B(R, 7);
        var c = B(d, 7) & B(r, 7) | B(r, 7) & (1 - B(R, 7)) | (1 - B(R, 7)) & B(d, 7);
        SetFlags(mask, c, R == 0 ? 1 : 0, B(R, 7), v, h);
        return R;
    }

    // SUB, SUBI, CP, CPI: Z = !R7..!R0. SBC, SBCI, CPC: Z = !R7..!R0 AND Z ("Previous value remains unchanged when
    // the result is zero; cleared otherwise")
    private int Sub(int d, int r, int cin, bool withCarry)
    {
        var R = (d - r - cin) & 0xFF;
        var h = (1 - B(d, 3)) & B(r, 3) | B(r, 3) & B(R, 3) | B(R, 3) & (1 - B(d, 3));
        var v = B(d, 7) & (1 - B(r, 7)) & (1 - B(R, 7)) | (1 - B(d, 7)) & B(r, 7) & B(R, 7);
        var c = (1 - B(d, 7)) & B(r, 7) | B(r, 7) & B(R, 7) | B(R, 7) & (1 - B(d, 7));
        var z = R == 0 ? 1 : 0;
        if (withCarry) z &= B(Flags, 1);
        SetFlags(C | Z | N | V | S | H, c, z, B(R, 7), v, h);
        return R;
    }

    // AND, ANDI, OR, ORI, EOR, and their aliases: V = 0, N = R7, S = N xor V, Z; C and H unchanged
    private int Logic(int R) { SetFlags(Z | N | V | S, 0, R == 0 ? 1 : 0, B(R, 7), 0, 0); return R; }

    private void Multiply(int product, bool fractional)
    {
        var R = (fractional ? product << 1 : product) & 0xFFFF;
        // MUL, MULS, MULSU: "C: R15". FMUL, FMULS, FMULSU: "C: R16, set if bit 15 of the result before left shift is set"
        SetFlags(C | Z, B(product, 15), R == 0 ? 1 : 0, 0, 0, 0);
        W(0, (byte)R);
        W(1, (byte)(R >> 8));
    }

    // Pc is already the address after the skip instruction
    private void Skip(bool condition)
    {
        Cycles = 1;
        if (!condition) return;
        var two = IsTwoWord(Flash[Pc]);
        Pc = Wrap(Pc + (two ? 2 : 1));
        Cycles = two ? 3 : 2;
    }

    /// <summary>
    /// Runs the instruction at <see cref="Pc"/>. <see cref="Kind.Reserved"/>: no instruction of the manual has the
    /// encoding; <see cref="Kind.Undefined"/>: the manual calls the combination's result undefined;
    /// <see cref="Kind.Absent"/>: an instruction the ATmega328P does not have (ELPM, EIJMP, EICALL, the XMEGA
    /// ones); <see cref="Kind.NotModelledHere"/>: SPM, which chapter 27 describes.
    /// </summary>
    public Kind Execute()
    {
        Touched.Clear();
        var op = Flash[Pc];
        var next = Wrap(Pc + 1);
        int d5 = (op >> 4) & 0x1F, r5 = (op & 0xF) | ((op >> 5) & 0x10), d4 = 16 + ((op >> 4) & 0xF);
        int k8 = (op & 0xF) | ((op >> 4) & 0xF0);
        var c = Flags & 1;
        Cycles = 1;
        Pc = next;

        switch (op >> 12)
        {
            case 0x0:
                switch ((op >> 10) & 3)
                {
                    case 0:
                        switch ((op >> 8) & 3)
                        {
                            case 0: return op == 0 ? Kind.Executed : Kind.Reserved; // NOP
                            case 1: // MOVW
                            {
                                int d = ((op >> 4) & 0xF) * 2, r = (op & 0xF) * 2;
                                byte lo = Data[r], hi = Data[r + 1];
                                W(d, lo); W(d + 1, hi);
                                return Kind.Executed;
                            }
                            case 2: // MULS
                                Cycles = 2;
                                Multiply((sbyte)Data[d4] * (sbyte)Data[16 + (op & 0xF)], false);
                                return Kind.Executed;
                            default:
                            {
                                int d = 16 + ((op >> 4) & 7), r = 16 + (op & 7);
                                Cycles = 2;
                                switch (op & 0x88)
                                {
                                    case 0x00: Multiply((sbyte)Data[d] * Data[r], false); break; // MULSU
                                    case 0x08: Multiply(Data[d] * Data[r], true); break; // FMUL
                                    case 0x80: Multiply((sbyte)Data[d] * (sbyte)Data[r], true); break; // FMULS
                                    default: Multiply((sbyte)Data[d] * Data[r], true); break; // FMULSU
                                }
                                return Kind.Executed;
                            }
                        }
                    case 1: Sub(Data[d5], Data[r5], c, true); return Kind.Executed; // CPC
                    case 2: W(d5, (byte)Sub(Data[d5], Data[r5], c, true)); return Kind.Executed; // SBC
                    default: W(d5, (byte)Add(Data[d5], Data[r5], 0, C | Z | N | V | S | H)); return Kind.Executed; // ADD, LSL
                }
            case 0x1:
                switch ((op >> 10) & 3)
                {
                    case 0: Skip(Data[d5] == Data[r5]); return Kind.Executed; // CPSE
                    case 1: Sub(Data[d5], Data[r5], 0, false); return Kind.Executed; // CP
                    case 2: W(d5, (byte)Sub(Data[d5], Data[r5], 0, false)); return Kind.Executed; // SUB
                    default: W(d5, (byte)Add(Data[d5], Data[r5], c, C | Z | N | V | S | H)); return Kind.Executed; // ADC, ROL
                }
            case 0x2:
                switch ((op >> 10) & 3)
                {
                    case 0: W(d5, (byte)Logic(Data[d5] & Data[r5])); return Kind.Executed; // AND, TST
                    case 1: W(d5, (byte)Logic(Data[d5] ^ Data[r5])); return Kind.Executed; // EOR, CLR
                    case 2: W(d5, (byte)Logic(Data[d5] | Data[r5])); return Kind.Executed; // OR
                    default: W(d5, Data[r5]); return Kind.Executed; // MOV
                }
            case 0x3: Sub(Data[d4], k8, 0, false); return Kind.Executed; // CPI
            case 0x4: W(d4, (byte)Sub(Data[d4], k8, c, true)); return Kind.Executed; // SBCI
            case 0x5: W(d4, (byte)Sub(Data[d4], k8, 0, false)); return Kind.Executed; // SUBI
            case 0x6: W(d4, (byte)Logic(Data[d4] | k8)); return Kind.Executed; // ORI, SBR
            case 0x7: W(d4, (byte)Logic(Data[d4] & k8)); return Kind.Executed; // ANDI, CBR
            case 0x8:
            case 0xA: // LDD and STD (LD and ST through Y or Z with q = 0)
            {
                var q = (op & 7) | ((op >> 7) & 0x18) | ((op >> 8) & 0x20);
                var pointer = (op & 8) != 0 ? 28 : 30;
                var address = (Pointer(pointer) + q) & 0xFFFF;
                Cycles = 2;
                if ((op & 0x200) != 0) W(address, Data[d5]); else W(d5, Data[address]);
                return Kind.Executed;
            }
            case 0x9:
                return Execute9(op, d5, r5, c);
            case 0xB: // IN, OUT
            {
                var a = (op & 0xF) | ((op >> 5) & 0x30);
                if ((op & 0x800) != 0) W(a + 0x20, Data[d5]); else W(d5, Data[a + 0x20]);
                return Kind.Executed;
            }
            case 0xC: Pc = Wrap(next + Signed(op & 0xFFF, 12)); Cycles = 2; return Kind.Executed; // RJMP
            case 0xD: PushPc(next); Pc = Wrap(next + Signed(op & 0xFFF, 12)); Cycles = 3; return Kind.Executed; // RCALL
            case 0xE: W(d4, (byte)k8); return Kind.Executed; // LDI, SER
            default:
            {
                var b = op & 7;
                switch ((op >> 9) & 7)
                {
                    case 0: case 1: // BRBS
                    case 2: case 3: // BRBC
                    {
                        var set = (op & 0x400) == 0;
                        if ((B(Flags, b) == 1) == set) { Pc = Wrap(next + Signed((op >> 3) & 0x7F, 7)); Cycles = 2; }
                        return Kind.Executed;
                    }
                    case 4: // BLD
                        if ((op & 8) != 0) return Kind.Reserved;
                        W(d5, (byte)((Data[d5] & ~(1 << b)) | (B(Flags, 6) << b)));
                        return Kind.Executed;
                    case 5: // BST
                        if ((op & 8) != 0) return Kind.Reserved;
                        W(Sreg, (byte)((Flags & ~T) | (B(Data[d5], b) << 6)));
                        return Kind.Executed;
                    case 6: // SBRC
                        if ((op & 8) != 0) return Kind.Reserved;
                        Skip(B(Data[d5], b) == 0);
                        return Kind.Executed;
                    default: // SBRS
                        if ((op & 8) != 0) return Kind.Reserved;
                        Skip(B(Data[d5], b) == 1);
                        return Kind.Executed;
                }
            }
        }
    }

    private Kind Execute9(ushort op, int d5, int r5, int c)
    {
        var next = Pc;
        switch ((op >> 8) & 0xF)
        {
            case 0x0: case 0x1: // loads
            case 0x2: case 0x3: // stores
            {
                var store = (op & 0x200) != 0;
                var mode = op & 0xF;
                int pointer;
                int step; // 0 plain, 1 post-increment, -1 pre-decrement
                switch (mode)
                {
                    case 0x0: // LDS, STS
                    {
                        var k = Flash[next];
                        Pc = Wrap(next + 1);
                        Cycles = 2;
                        if (store) W(k, Data[d5]); else W(d5, Data[k]);
                        return Kind.Executed;
                    }
                    case 0x1: pointer = 30; step = 1; break;
                    case 0x2: pointer = 30; step = -1; break;
                    case 0x4: case 0x5:
                        if (store) return Kind.Absent; // XCH, LAS
                        if (mode == 5 && (d5 == 30 || d5 == 31)) return Kind.Undefined; // "LPM r30, Z+; LPM r31, Z+"
                        Cycles = 3;
                        LoadProgramMemory(d5, mode == 5);
                        return Kind.Executed;
                    case 0x6: case 0x7: return Kind.Absent; // ELPM Rd, LAC, LAT
                    case 0x9: pointer = 28; step = 1; break;
                    case 0xA: pointer = 28; step = -1; break;
                    case 0xC: pointer = 26; step = 0; break;
                    case 0xD: pointer = 26; step = 1; break;
                    case 0xE: pointer = 26; step = -1; break;
                    case 0xF: // PUSH, POP
                        Cycles = 2;
                        if (store) Push(Data[d5]); else W(d5, (byte)Pop());
                        return Kind.Executed;
                    default: return Kind.Reserved;
                }
                // LD and ST: "The result of these combinations is undefined: LD r26, X+ ... ST -X, r27" and the same
                // for Y with r28, r29 and Z with r30, r31
                if (step != 0 && (d5 == pointer || d5 == pointer + 1)) return Kind.Undefined;
                Cycles = 2;
                // In the order of the manual's operation column: "X <- X - 1, Rd <- (X)" and "Rd <- (X), X <- X + 1",
                // which matters only when the pointer points at its own registers
                var p = Pointer(pointer);
                if (step < 0) { p = (p - 1) & 0xFFFF; SetPointer(pointer, p); }
                if (store) W(p, Data[d5]); else W(d5, Data[p]);
                if (step > 0) SetPointer(pointer, (p + 1) & 0xFFFF);
                return Kind.Executed;
            }
            case 0x4: case 0x5:
            {
                switch (op & 0xF)
                {
                    case 0x0: W(d5, (byte)Logic(0xFF - Data[d5]) ); SetFlags(C, 1, 0, 0, 0, 0); return Kind.Executed; // COM
                    case 0x1: // NEG
                    {
                        var rd = Data[d5];
                        var R = (0 - rd) & 0xFF;
                        SetFlags(C | Z | N | V | S | H, R != 0 ? 1 : 0, R == 0 ? 1 : 0, B(R, 7), R == 0x80 ? 1 : 0, B(R, 3) | B(rd, 3));
                        W(d5, (byte)R);
                        return Kind.Executed;
                    }
                    case 0x2: W(d5, (byte)((Data[d5] << 4 | Data[d5] >> 4) & 0xFF)); return Kind.Executed; // SWAP
                    case 0x3: // INC
                    {
                        var R = (Data[d5] + 1) & 0xFF;
                        SetFlags(Z | N | V | S, 0, R == 0 ? 1 : 0, B(R, 7), R == 0x80 ? 1 : 0, 0);
                        W(d5, (byte)R);
                        return Kind.Executed;
                    }
                    case 0x5: case 0x6: case 0x7: // ASR, LSR, ROR
                    {
                        var rd = Data[d5];
                        var R = (op & 0xF) switch { 5 => (rd >> 1) | (rd & 0x80), 6 => rd >> 1, _ => (rd >> 1) | (c << 7) };
                        int cout = rd & 1, n = B(R, 7);
                        SetFlags(C | Z | N | V | S, cout, R == 0 ? 1 : 0, n, n ^ cout, 0);
                        W(d5, (byte)R);
                        return Kind.Executed;
                    }
                    case 0xA: // DEC
                    {
                        var R = (Data[d5] - 1) & 0xFF;
                        SetFlags(Z | N | V | S, 0, R == 0 ? 1 : 0, B(R, 7), R == 0x7F ? 1 : 0, 0);
                        W(d5, (byte)R);
                        return Kind.Executed;
                    }
                    case 0xC: case 0xD: // JMP
                    case 0xE: case 0xF: // CALL
                    {
                        var k = ((op >> 3) & 0x3E | (op & 1)) << 16 | Flash[next];
                        var call = (op & 2) != 0;
                        if (call) PushPc(Wrap(next + 1));
                        Pc = Wrap(k);
                        Cycles = call ? 4 : 3;
                        return Kind.Executed;
                    }
                    case 0x8:
                        if ((op & 0x100) == 0) // BSET, BCLR
                        {
                            var s = (op >> 4) & 7;
                            var set = (op & 0x80) == 0;
                            W(Sreg, (byte)(set ? Flags | 1 << s : Flags & ~(1 << s)));
                            return Kind.Executed;
                        }
                        switch ((op >> 4) & 0xF)
                        {
                            case 0x0: Cycles = 4; Pc = PopPc(); return Kind.Executed; // RET
                            case 0x1: Cycles = 4; Pc = PopPc(); W(Sreg, (byte)(Flags | I)); return Kind.Executed; // RETI
                            case 0x8: return Kind.Executed; // SLEEP (SE clear in these tests)
                            case 0x9: return Kind.Executed; // BREAK: "For On-chip Debug Only", clocks N/A
                            case 0xA: return Kind.Executed; // WDR
                            case 0xC: Cycles = 3; LoadProgramMemory(0, false); return Kind.Executed; // LPM
                            case 0xD: return Kind.Absent; // ELPM
                            case 0xE: return Kind.NotModelledHere; // SPM
                            case 0xF: return Kind.Absent; // SPM Z+
                            default: return Kind.Reserved;
                        }
                    case 0x9:
                        switch (op & 0x1F0)
                        {
                            case 0x000: Pc = Wrap(Pointer(30)); Cycles = 2; return Kind.Executed; // IJMP
                            case 0x100: PushPc(next); Pc = Wrap(Pointer(30)); Cycles = 3; return Kind.Executed; // ICALL
                            case 0x010: case 0x110: return Kind.Absent; // EIJMP, EICALL
                            default: return Kind.Reserved;
                        }
                    default: return Kind.Reserved; // 0x4 and 0xB (DES is an XMEGA instruction)
                }
            }
            case 0x6: case 0x7: // ADIW, SBIW
            {
                var d = 24 + ((op >> 3) & 6);
                var k = (op & 0xF) | ((op >> 2) & 0x30);
                var rd = Pointer(d);
                var sub = (op & 0x100) != 0;
                var R = (sub ? rd - k : rd + k) & 0xFFFF;
                int rdh7 = B(rd, 15), r15 = B(R, 15);
                var v = sub ? rdh7 & (1 - r15) : (1 - rdh7) & r15;
                var cout = sub ? r15 & (1 - rdh7) : (1 - r15) & rdh7;
                SetFlags(C | Z | N | V | S, cout, R == 0 ? 1 : 0, r15, v, 0);
                SetPointer(d, R);
                Cycles = 2;
                return Kind.Executed;
            }
            case 0x8: case 0x9: case 0xA: case 0xB: // CBI, SBIC, SBI, SBIS
            {
                var a = 0x20 + ((op >> 3) & 0x1F);
                var b = op & 7;
                switch ((op >> 8) & 3)
                {
                    case 0: W(a, (byte)(Data[a] & ~(1 << b))); Cycles = 2; break;
                    case 1: Skip(B(Data[a], b) == 0); break;
                    case 2: W(a, (byte)(Data[a] | 1 << b)); Cycles = 2; break;
                    default: Skip(B(Data[a], b) == 1); break;
                }
                return Kind.Executed;
            }
            default: // MUL
                Cycles = 2;
                Multiply(Data[d5] * Data[r5], false);
                return Kind.Executed;
        }
    }

    // LPM: "R0 (or Rd) <- (Z)"; Z addresses bytes, the low byte of a word at an even address. Z15 is ignored: the
    // 16K words need 15 address bits (Table 27-15, "Z15: always ignored")
    private void LoadProgramMemory(int d, bool postIncrement)
    {
        var z = Pointer(30);
        var word = Flash[(z >> 1) & (FlashWords - 1)];
        W(d, (byte)((z & 1) != 0 ? word >> 8 : word));
        if (postIncrement) SetPointer(30, (z + 1) & 0xFFFF);
    }
}
