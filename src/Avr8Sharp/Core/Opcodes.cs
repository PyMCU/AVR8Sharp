using System.Runtime.CompilerServices;

namespace AVR8Sharp.Core;

public static unsafe class Opcodes
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ADC(Cpu cpu, ushort opcode)
    {
        var d = cpu._data[(opcode & 0x1f0) >> 4];
        var r = cpu._data[(opcode & 0xf) | (opcode & 0x200) >> 5];
        var sum = d + r + (cpu._sregArith & 1);
        var R = (byte)(sum & 255);
        cpu._data[(opcode & 0x1f0) >> 4] = R;
        cpu._sregArith = (byte)AddFlags(d, r, sum);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ADD(Cpu cpu, ushort opcode)
    {
        var d = cpu._data[(opcode & 0x1f0) >> 4];
        var r = cpu._data[(opcode & 0xf) | (opcode & 0x200) >> 5];
        var R = (byte)(d + r);
        cpu._data[(opcode & 0x1f0) >> 4] = R;
        cpu._sregArith = (byte)AddFlags(d, r, d + r);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ADIW(Cpu cpu, ushort opcode)
    {
        var addr = (ushort)(2 * ((opcode & 0x30) >> 4) + 24);
        var value = cpu.GetReg16(addr);
        var sum = value + ((opcode & 0xf) | ((opcode & 0xc0) >> 2));
        var R = (ushort)sum;
        cpu.SetReg16(addr, R);
        // The addend is below 64: only a positive value can overflow, and the carry is bit 16 of sum.
        var n = R & 0x8000;
        var v = ~value & R & 0x8000;
        cpu._sregArith = (byte)((cpu._sregArith & 0x20) | (R == 0 ? 1 : 0) << 1 | n >> 13 | v >> 12 | (n ^ v) >> 11 | sum >> 16);
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void AND(Cpu cpu, ushort opcode)
    {
        var R = (byte)(cpu._data[(opcode & 0x1f0) >> 4] & cpu._data[(opcode & 0xf) | (opcode & 0x200) >> 5]);
        cpu._data[(opcode & 0x1f0) >> 4] = R;
        cpu._sregArith = (byte)((cpu._sregArith & 0x21) | LogicFlags(R));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ANDI(Cpu cpu, ushort opcode)
    {
        var R = (byte)(cpu._data[((opcode & 0xf0) >> 4) + 16] & ((opcode & 0xf) | ((opcode & 0xf00) >> 4)));
        cpu._data[((opcode & 0xf0) >> 4) + 16] = R;
        cpu._sregArith = (byte)((cpu._sregArith & 0x21) | LogicFlags(R));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ASR(Cpu cpu, ushort opcode)
    {
        var value = cpu._data[(opcode & 0x1f0) >> 4];
        var R = (byte)((value >> 1) | (128 & value));
        cpu._data[(opcode & 0x1f0) >> 4] = R;
        cpu._sregArith = (byte)ShiftFlags(cpu._sregArith, R, value & 1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void BCLR(Cpu cpu, ushort opcode)
    {
        var bit = (opcode & 0x70) >> 4;
        if (bit < 6) cpu._sregArith &= (byte)~(1 << bit);
        else cpu._data[95] &= (byte)~(1 << bit);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void BLD(Cpu cpu, ushort opcode)
    {
        var b = opcode & 7;
        var d = (opcode & 0x1f0) >> 4;
        cpu._data[d] = (byte)((~(1 << b) & cpu._data[d]) | (((cpu._data[95] >> 6) & 1) << b));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void BRBC(Cpu cpu, ushort opcode)
    {
        if ((((cpu._data[95] & 0xc0) | cpu._sregArith) & (1 << (opcode & 7))) == 0)
        {
            cpu.Pc = (uint)(cpu.Pc + (((opcode & 0x1f8) >> 3) - ((opcode & 0x200) != 0 ? 0x40 : 0)));
            cpu.Cycles++;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void BRBS(Cpu cpu, ushort opcode)
    {
        if ((((cpu._data[95] & 0xc0) | cpu._sregArith) & (1 << (opcode & 7))) != 0)
        {
            cpu.Pc = (uint)(cpu.Pc + (((opcode & 0x1f8) >> 3) - ((opcode & 0x200) != 0 ? 0x40 : 0)));
            cpu.Cycles++;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void BSET(Cpu cpu, ushort opcode)
    {
        var bit = (opcode & 0x70) >> 4;
        if (bit < 6) cpu._sregArith |= (byte)(1 << bit);
        else
        {
            if (bit == 7 && (cpu._data[95] & 0x80) == 0) cpu.HoldInterrupts();
            cpu._data[95] |= (byte)(1 << bit);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void BST(Cpu cpu, ushort opcode)
    {
        var d = cpu._data[(opcode & 0x1f0) >> 4];
        var b = opcode & 7;
        cpu._data[95] = (byte)((cpu._data[95] & 0xbf) | (((d >> b) & 1) != 0 ? 0x40 : 0));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void CALL(Cpu cpu, ushort opcode)
    {
        var k = (uint)(cpu._flash[(cpu.Pc + 1) & (uint)((int)(cpu.Pc + 1 - cpu._flashWords) >> 31)] | ((opcode & 1) << 16) | ((opcode & 0x1f0) << 13));
        // The program counter is as wide as the flash is long ("the Program Counter (PC) is 14 bits wide, thus
        // addressing the 16K program memory locations"): the word after the last one is word 0, for the second word
        // of an instruction and for the return address a call stores
        var ret = cpu.Pc + 2;
        if (ret >= cpu._flashWords) ret -= cpu._flashWords;
        var sp = cpu.GetReg16(93);
        if (sp - (cpu.Pc22Bits ? 2 : 1) < cpu.StackLowLimit)
            throw new AvrStackOverflowException(cpu.Pc, sp - (cpu.Pc22Bits ? 2 : 1), cpu.StackLowLimit);
        if (sp < cpu._stackLimit)
        {
            cpu._data[sp] = (byte)(ret & 255);
            cpu._ram[sp - 1] = (byte)((ret >> 8) & 255);
            if (cpu.Pc22Bits)
            {
                cpu._ram[sp - 2] = (byte)((ret >> 16) & 255);
            }
        }
        else cpu.PushBeyondData(sp, ret, cpu.Pc22Bits ? 3 : 2);

        cpu.SetReg16(93, (ushort)(sp - (cpu.Pc22Bits ? 3 : 2)));
        cpu.Pc = k - 1;
        cpu.Cycles += cpu.Pc22Bits ? 4UL : 3UL;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void CBI(Cpu cpu, ushort opcode)
    {
        var A = opcode & 0xf8;
        var b = opcode & 7;
        var R = cpu.ReadData((ushort)((A >> 3) + 32));
        var mask = (byte)(1 << b);
        // 2 cycles on the classic AVR core (AVRe/AVRe+), like its sibling SBI: read in the first, written in the
        // second. The single-cycle timing belongs to the cores no preset has (AVRxm, AVRxt, AVRrc).
        cpu.Cycles++;
        cpu.WriteBit((ushort)((A >> 3) + 32), (byte)(R & ~mask), mask);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void COM(Cpu cpu, ushort opcode)
    {
        var d = (opcode & 0x1f0) >> 4;
        var R = (byte)(255 - cpu._data[d]);
        cpu._data[d] = R;
        cpu._sregArith = (byte)((cpu._sregArith & 0x20) | 1 | LogicFlags(R));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void CP(Cpu cpu, ushort opcode)
    {
        var val1 = cpu._data[(opcode & 0x1f0) >> 4];
        var val2 = cpu._data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
        var R = val1 - val2;
        cpu._sregArith = (byte)((R == 0 ? 1 : 0) << 1 | SubFlags(val1, val2, R));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void CPC(Cpu cpu, ushort opcode)
    {
        var arg1 = cpu._data[(opcode & 0x1f0) >> 4];
        var arg2 = cpu._data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
        int oldArith = cpu._sregArith;
        var r = arg1 - arg2 - (oldArith & 1);
        // Z is kept when the eight-bit result is zero, as in SBC: 0 - 0xff - 1 is zero
        cpu._sregArith = (byte)(((byte)r == 0 ? oldArith & 2 : 0) | SubFlags(arg1, arg2, r));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void CPI(Cpu cpu, ushort opcode)
    {
        var arg1 = cpu._data[((opcode & 0xf0) >> 4) + 16];
        var arg2 = (opcode & 0xf) | ((opcode & 0xf00) >> 4);
        var r = arg1 - arg2;
        cpu._sregArith = (byte)((r == 0 ? 1 : 0) << 1 | SubFlags(arg1, arg2, r));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void CPSE(Cpu cpu, ushort opcode)
    {
        if (cpu._data[(opcode & 0x1f0) >> 4] == cpu._data[(opcode & 0xf) | ((opcode & 0x200) >> 5)])
            SkipNextInstruction(cpu);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void DEC(Cpu cpu, ushort opcode)
    {
        var value = cpu._data[(opcode & 0x1f0) >> 4];
        var r = (byte)(value - 1);
        cpu._data[(opcode & 0x1f0) >> 4] = r;
        var v = 128 == value ? 1 : 0;
        cpu._sregArith = (byte)((cpu._sregArith & 0x21) | (r == 0 ? 1 : 0) << 1 | r >> 7 << 2 | v << 3 | (r >> 7 ^ v) << 4);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void EICALL(Cpu cpu, ushort opcode)
    {
        RequireEind(cpu, opcode, "EICALL");
        var retAddr = cpu.Pc + 1;
        if (retAddr == cpu._flashWords) retAddr = 0; // the word after the last one is word 0
        var sp = cpu.GetReg16(93);
        var eind = cpu._data[0x5c];
        if (sp - 2 < cpu.StackLowLimit)
            throw new AvrStackOverflowException(cpu.Pc, sp - 2, cpu.StackLowLimit);
        if (sp < cpu._stackLimit)
        {
            cpu._data[sp] = (byte)(retAddr & 255);
            cpu._ram[sp - 1] = (byte)((retAddr >> 8) & 255);
            cpu._ram[sp - 2] = (byte)((retAddr >> 16) & 255);
        }
        else cpu.PushBeyondData(sp, retAddr, 3);
        cpu.SetReg16(93, (ushort)(sp - 3));
        cpu.Pc = (uint)(((eind << 16) | cpu.GetReg16(30)) - 1);
        cpu.Cycles += 3;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void EIJMP(Cpu cpu, ushort opcode)
    {
        RequireEind(cpu, opcode, "EIJMP");
        var eind = cpu._data[0x5c];
        cpu.Pc = (uint)(((eind << 16) | cpu.GetReg16(30)) - 1);
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ELPM(Cpu cpu, ushort opcode)
    {
        RequireRampz(cpu, opcode);
        var rampz = cpu._data[0x5b];
        cpu._data[0] = cpu.LoadProgramByte((uint)(rampz << 16 | cpu.GetReg16(30)));
        cpu.Cycles += 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ELPM_REG(Cpu cpu, ushort opcode)
    {
        RequireRampz(cpu, opcode);
        var rampz = cpu._data[0x5b];
        cpu._data[(opcode & 0x1f0) >> 4] = cpu.LoadProgramByte((uint)(rampz << 16 | cpu.GetReg16(30)));
        cpu.Cycles += 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ELPM_INC(Cpu cpu, ushort opcode)
    {
        RequireRampz(cpu, opcode);
        var rampz = cpu._data[0x5b];
        var i = cpu.GetReg16(30);
        cpu._data[(opcode & 0x1f0) >> 4] = cpu.LoadProgramByte((uint)(rampz << 16 | i));
        cpu.SetReg16(30, (ushort)(i + 1));
        if (i == 0xffff)
        {
            cpu._data[0x5b] = (byte)((rampz + 1) % (cpu._flashWords >> 15));
        }

        cpu.Cycles += 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void EOR(Cpu cpu, ushort opcode)
    {
        var R = (byte)(cpu._data[(opcode & 0x1f0) >> 4] ^ cpu._data[(opcode & 0xf) | ((opcode & 0x200) >> 5)]);
        cpu._data[(opcode & 0x1f0) >> 4] = R;
        cpu._sregArith = (byte)((cpu._sregArith & 0x21) | LogicFlags(R));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void FMUL(Cpu cpu, ushort opcode)
    {
        if (!cpu.HasMultiplier) return;
        var v1 = cpu._data[((opcode & 0x70) >> 4) + 16];
        var v2 = cpu._data[(opcode & 7) + 16];
        var R = (v1 * v2) << 1;
        cpu.SetReg16(0, (ushort)R);
        cpu._sregArith = (byte)((cpu._sregArith & 0x3c) | ((0xffff & R) != 0 ? 0 : 2) | ((v1 * v2 & 0x8000) != 0 ? 1 : 0));
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void FMULS(Cpu cpu, ushort opcode)
    {
        if (!cpu.HasMultiplier) return;
        var v1 = (sbyte)cpu._data[((opcode & 0x70) >> 4) + 16];
        var v2 = (sbyte)cpu._data[(opcode & 7) + 16];
        var R = (v1 * v2) << 1;
        cpu.SetReg16(0, (ushort)R);
        cpu._sregArith = (byte)((cpu._sregArith & 0x3c) | ((0xffff & R) != 0 ? 0 : 2) | ((v1 * v2 & 0x8000) != 0 ? 1 : 0));
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void FMULSU(Cpu cpu, ushort opcode)
    {
        if (!cpu.HasMultiplier) return;
        var v1 = (sbyte)cpu._data[((opcode & 0x70) >> 4) + 16];
        var v2 = cpu._data[(opcode & 7) + 16];
        var R = (v1 * v2) << 1;
        cpu.SetReg16(0, (ushort)R);
        cpu._sregArith = (byte)((cpu._sregArith & 0x3c) | ((0xffff & R) != 0 ? 0 : 2) | ((v1 * v2 & 0x8000) != 0 ? 1 : 0));
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ICALL(Cpu cpu, ushort opcode)
    {
        var retAddr = cpu.Pc + 1;
        if (retAddr == cpu._flashWords) retAddr = 0; // the word after the last one is word 0
        var sp = cpu.GetReg16(93);
        if (sp - (cpu.Pc22Bits ? 2 : 1) < cpu.StackLowLimit)
            throw new AvrStackOverflowException(cpu.Pc, sp - (cpu.Pc22Bits ? 2 : 1), cpu.StackLowLimit);
        if (sp < cpu._stackLimit)
        {
            cpu._data[sp] = (byte)(retAddr & 255);
            cpu._ram[sp - 1] = (byte)((retAddr >> 8) & 255);
            if (cpu.Pc22Bits)
            {
                cpu._ram[sp - 2] = (byte)((retAddr >> 16) & 255);
            }
        }
        else cpu.PushBeyondData(sp, retAddr, cpu.Pc22Bits ? 3 : 2);

        cpu.SetReg16(93, (ushort)(sp - (cpu.Pc22Bits ? 3 : 2)));
        cpu.Pc = (uint)(cpu.GetReg16(30) - 1);
        cpu.Cycles += cpu.Pc22Bits ? 3UL : 2UL;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void IJMP(Cpu cpu, ushort opcode)
    {
        cpu.Pc = (uint)(cpu.GetReg16(30) - 1);
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void IN(Cpu cpu, ushort opcode)
    {
        var i = cpu.ReadData((ushort)(((opcode & 0xf) | ((opcode & 0x600) >> 5)) + 32));
        cpu._data[(opcode & 0x1f0) >> 4] = i;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void INC(Cpu cpu, ushort opcode)
    {
        var d = cpu._data[(opcode & 0x1f0) >> 4];
        var r = (d + 1) & 255;
        cpu._data[(opcode & 0x1f0) >> 4] = (byte)r;
        var v = 127 == d ? 1 : 0;
        cpu._sregArith = (byte)((cpu._sregArith & 0x21) | (r == 0 ? 1 : 0) << 1 | r >> 7 << 2 | v << 3 | (r >> 7 ^ v) << 4);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void JMP(Cpu cpu, ushort opcode)
    {
        cpu.Pc = (uint)(cpu._flash[(cpu.Pc + 1) & (uint)((int)(cpu.Pc + 1 - cpu._flashWords) >> 31)] | (opcode & 1) << 16 | (opcode & 0x1f0) << 13) - 1;
        cpu.Cycles += 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LAC(Cpu cpu, ushort opcode)
    {
        RequireXmega(cpu, opcode, "LAC");
        var r = (opcode & 0x1f0) >> 4;
        var clear = cpu._data[r];
        var value = cpu.ReadData(cpu.GetReg16(30));
        cpu.WriteData(cpu.GetReg16(30), (byte)(value & (255 - clear)));
        cpu._data[r] = value;
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LAS(Cpu cpu, ushort opcode)
    {
        RequireXmega(cpu, opcode, "LAS");
        var r = (opcode & 0x1f0) >> 4;
        var set = cpu._data[r];
        var value = cpu.ReadData(cpu.GetReg16(30));
        cpu.WriteData(cpu.GetReg16(30), (byte)(value | set));
        cpu._data[r] = value;
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LAT(Cpu cpu, ushort opcode)
    {
        RequireXmega(cpu, opcode, "LAT");
        var r = cpu._data[(opcode & 0x1f0) >> 4];
        var R = cpu.ReadData(cpu.GetReg16(30));
        cpu.WriteData(cpu.GetReg16(30), (byte)(r ^ R));
        cpu._data[(opcode & 0x1f0) >> 4] = R;
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LDI(Cpu cpu, ushort opcode)
    {
        cpu._data[((opcode & 0xf0) >> 4) + 16] = (byte)(opcode & 0xf | (opcode & 0xf00) >> 4);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LDS(Cpu cpu, ushort opcode)
    {
        cpu.Cycles++;
        var value = cpu.LoadData(cpu._flash[(cpu.Pc + 1) & (uint)((int)(cpu.Pc + 1 - cpu._flashWords) >> 31)]);
        cpu._data[(opcode & 0x1f0) >> 4] = value;
        cpu.Pc++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LDX(Cpu cpu, ushort opcode)
    {
        cpu.Cycles++;
        cpu._data[(opcode & 0x1f0) >> 4] = cpu.LoadData(cpu.GetReg16(26));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LDX_INC(Cpu cpu, ushort opcode)
    {
        var x = cpu.GetReg16(26);
        cpu.Cycles++;
        cpu._data[(opcode & 0x1f0) >> 4] = cpu.LoadData(x);
        cpu.SetReg16(26, (ushort)(x + 1));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LDX_DEC(Cpu cpu, ushort opcode)
    {
        var x = cpu.GetReg16(26) - 1;
        cpu.SetReg16(26, (ushort)x);
        cpu.Cycles++;
        cpu._data[(opcode & 0x1f0) >> 4] = cpu.LoadData((ushort)x);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LDY(Cpu cpu, ushort opcode)
    {
        cpu.Cycles++;
        cpu._data[(opcode & 0x1f0) >> 4] = cpu.LoadData(cpu.GetReg16(28));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LDY_INC(Cpu cpu, ushort opcode)
    {
        var y = cpu.GetReg16(28);
        cpu.Cycles++;
        cpu._data[(opcode & 0x1f0) >> 4] = cpu.LoadData(y);
        cpu.SetReg16(28, (ushort)(y + 1));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LDY_DEC(Cpu cpu, ushort opcode)
    {
        var y = cpu.GetReg16(28) - 1;
        cpu.SetReg16(28, (ushort)y);
        cpu.Cycles++;
        cpu._data[(opcode & 0x1f0) >> 4] = cpu.LoadData((ushort)y);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LDDY(Cpu cpu, ushort opcode)
    {
        cpu.Cycles++;
        cpu._data[(opcode & 0x1f0) >> 4] = cpu.LoadData(
            (ushort)(cpu.GetReg16(28) +
                     ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8)))
        );
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LDZ(Cpu cpu, ushort opcode)
    {
        cpu.Cycles++;
        cpu._data[(opcode & 0x1f0) >> 4] = cpu.LoadData(cpu.GetReg16(30));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LDZ_INC(Cpu cpu, ushort opcode)
    {
        var z = cpu.GetReg16(30);
        cpu.Cycles++;
        cpu._data[(opcode & 0x1f0) >> 4] = cpu.LoadData(z);
        cpu.SetReg16(30, (ushort)(z + 1));
    }

    public static void LDZ_DEC(Cpu cpu, ushort opcode)
    {
        var z = cpu.GetReg16(30) - 1;
        cpu.SetReg16(30, (ushort)z);
        cpu.Cycles++;
        cpu._data[(opcode & 0x1f0) >> 4] = cpu.LoadData((ushort)z);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LDDZ(Cpu cpu, ushort opcode)
    {
        cpu.Cycles++;
        cpu._data[(opcode & 0x1f0) >> 4] = cpu.LoadData(
            (ushort)(cpu.GetReg16(30) +
                     ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8)))
        );
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LPM(Cpu cpu, ushort opcode)
    {
        cpu._data[0] = cpu.LoadProgramByte(cpu.GetReg16(30));
        cpu.Cycles += 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LPM_REG(Cpu cpu, ushort opcode)
    {
        cpu._data[(opcode & 0x1f0) >> 4] = cpu.LoadProgramByte(cpu.GetReg16(30));
        cpu.Cycles += 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LPM_INC(Cpu cpu, ushort opcode)
    {
        var i = cpu.GetReg16(30);
        cpu._data[(opcode & 0x1f0) >> 4] = cpu.LoadProgramByte(i);
        cpu.SetReg16(30, (ushort)(i + 1));
        cpu.Cycles += 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LSR(Cpu cpu, ushort opcode)
    {
        var value = cpu._data[(opcode & 0x1f0) >> 4];
        var R = (byte)(value >> 1);
        cpu._data[(opcode & 0x1f0) >> 4] = R;
        cpu._sregArith = (byte)ShiftFlags(cpu._sregArith, R, value & 1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void MOV(Cpu cpu, ushort opcode)
    {
        cpu._data[(opcode & 0x1f0) >> 4] = cpu._data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void MOVW(Cpu cpu, ushort opcode)
    {
        var r2 = 2 * (opcode & 0xf);
        var d2 = 2 * ((opcode & 0xf0) >> 4);
        cpu._data[d2] = cpu._data[r2];
        cpu._data[d2 + 1] = cpu._data[r2 + 1];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void MUL(Cpu cpu, ushort opcode)
    {
        if (!cpu.HasMultiplier) return;
        var R = cpu._data[(opcode & 0x1f0) >> 4] * cpu._data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
        cpu.SetReg16(0, (ushort)R);
        cpu._sregArith = (byte)((cpu._sregArith & 0x3c) | ((0xffff & R) != 0 ? 0 : 2) | ((0x8000 & R) != 0 ? 1 : 0));
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void MULS(Cpu cpu, ushort opcode)
    {
        if (!cpu.HasMultiplier) return;
        var R = (sbyte)cpu._data[((opcode & 0xf0) >> 4) + 16] * (sbyte)cpu._data[(opcode & 0xf) + 16];
        cpu.SetReg16(0, (ushort)R);
        cpu._sregArith = (byte)((cpu._sregArith & 0x3c) | ((0xffff & R) != 0 ? 0 : 2) | ((0x8000 & R) != 0 ? 1 : 0));
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void MULSU(Cpu cpu, ushort opcode)
    {
        if (!cpu.HasMultiplier) return;
        var R = (sbyte)cpu._data[((opcode & 0x70) >> 4) + 16] * cpu._data[(opcode & 7) + 16];
        cpu.SetReg16(0, (ushort)R);
        cpu._sregArith = (byte)((cpu._sregArith & 0x3c) | ((0xffff & R) != 0 ? 0 : 2) | ((0x8000 & R) != 0 ? 1 : 0));
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void NEG(Cpu cpu, ushort opcode)
    {
        var d = (opcode & 0x1f0) >> 4;
        var value = cpu._data[d];
        var R = (byte)(0 - value);
        cpu._data[d] = R;
        cpu._sregArith = (byte)((R == 0 ? 1 : 0) << 1 | SubFlags(0, value, 0 - value));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void NOP(Cpu cpu, ushort opcode) { }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void BREAK(Cpu cpu, ushort opcode)
    {
        cpu.RaiseBreakpoint();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SLEEP(Cpu cpu, ushort opcode)
    {
        cpu.Sleep();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void OR(Cpu cpu, ushort opcode)
    {
        var R = cpu._data[(opcode & 0x1f0) >> 4] | cpu._data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
        cpu._data[(opcode & 0x1f0) >> 4] = (byte)R;
        cpu._sregArith = (byte)((cpu._sregArith & 0x21) | LogicFlags(R));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SBR(Cpu cpu, ushort opcode)
    {
        var R = cpu._data[((opcode & 0xf0) >> 4) + 16] | ((opcode & 0xf) | ((opcode & 0xf00) >> 4));
        cpu._data[((opcode & 0xf0) >> 4) + 16] = (byte)R;
        cpu._sregArith = (byte)((cpu._sregArith & 0x21) | LogicFlags(R));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void OUT(Cpu cpu, ushort opcode)
    {
        cpu.WriteDataSreg((ushort)(((opcode & 0xf) | ((opcode & 0x600) >> 5)) + 32), cpu._data[(opcode & 0x1f0) >> 4]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void POP(Cpu cpu, ushort opcode)
    {
        var value = cpu.GetReg16(93) + 1;
        // Beyond the data array: external memory if there is any, else the stack has underflowed
        var popped = value < cpu._stackLimit ? cpu._data[value] : (byte)cpu.PopBeyondData(value, 1, "POP");
        cpu.SetReg16(93, (ushort)value);
        cpu._data[(opcode & 0x1f0) >> 4] = popped;
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void PUSH(Cpu cpu, ushort opcode)
    {
        var value = cpu.GetReg16(93);
        if (value < cpu.StackLowLimit)
            throw new AvrStackOverflowException(cpu.Pc, value, cpu.StackLowLimit);
        if (value < cpu._stackLimit) cpu._data[value] = cpu._data[(opcode & 0x1f0) >> 4];
        else cpu.PushBeyondData(value, cpu._data[(opcode & 0x1f0) >> 4], 1);
        cpu.SetReg16(93, (ushort)(value - 1));
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void RCALL(Cpu cpu, ushort opcode)
    {
        var k = (opcode & 0x7ff) - ((opcode & 0x800) != 0 ? 0x800 : 0);
        var retAddr = cpu.Pc + 1;
        if (retAddr == cpu._flashWords) retAddr = 0; // the word after the last one is word 0
        var sp = cpu.GetReg16(93);
        if (sp - (cpu.Pc22Bits ? 2 : 1) < cpu.StackLowLimit)
            throw new AvrStackOverflowException(cpu.Pc, sp - (cpu.Pc22Bits ? 2 : 1), cpu.StackLowLimit);
        if (sp < cpu._stackLimit)
        {
            cpu._data[sp] = (byte)(retAddr & 255);
            cpu._ram[sp - 1] = (byte)((retAddr >> 8) & 255);
            if (cpu.Pc22Bits)
            {
                cpu._ram[sp - 2] = (byte)((retAddr >> 16) & 255);
            }
        }
        else cpu.PushBeyondData(sp, retAddr, cpu.Pc22Bits ? 3 : 2);

        cpu.SetReg16(93, (ushort)(sp - (cpu.Pc22Bits ? 3 : 2)));
        cpu.Pc = (uint)((int)cpu.Pc + k);
        cpu.Cycles += cpu.Pc22Bits ? 3UL : 2UL;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void RET(Cpu cpu, ushort opcode)
    {
        var i = cpu.GetReg16(93) + (cpu.Pc22Bits ? 3 : 2);
        int target;
        if (i < cpu._stackLimit)
        {
            target = (cpu._ram[i - 1] << 8) + cpu._data[i];
            if (cpu.Pc22Bits)
            {
                target |= cpu._ram[i - 2] << 16;
            }
        }
        // Beyond the data array: external memory if there is any, else the stack has underflowed
        else target = (int)cpu.PopBeyondData(i, cpu.Pc22Bits ? 3 : 2);
        cpu.SetReg16(93, (ushort)i);

        cpu.Pc = (uint)(target - 1);

        cpu.Cycles += cpu.Pc22Bits ? 4UL : 3UL;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void RETI(Cpu cpu, ushort opcode)
    {
        var i = cpu.GetReg16(93) + (cpu.Pc22Bits ? 3 : 2);
        int target;
        if (i < cpu._stackLimit)
        {
            target = (cpu._ram[i - 1] << 8) + cpu._data[i];
            if (cpu.Pc22Bits)
            {
                target |= cpu._ram[i - 2] << 16;
            }
        }
        // Beyond the data array: external memory if there is any, else the stack has underflowed
        else target = (int)cpu.PopBeyondData(i, cpu.Pc22Bits ? 3 : 2);
        cpu.SetReg16(93, (ushort)i);

        cpu.Pc = (uint)(target - 1);

        cpu.Cycles += cpu.Pc22Bits ? 4UL : 3UL;
        cpu._data[95] |= 0x80; // Enable interrupts
        cpu.HoldInterrupts();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void RJMP(Cpu cpu, ushort opcode)
    {
        cpu.Pc = (uint)(cpu.Pc + ((opcode & 0x7ff) - ((opcode & 0x800) != 0 ? 0x800 : 0)));
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ROR(Cpu cpu, ushort opcode)
    {
        var d = cpu._data[(opcode & 0x1f0) >> 4];
        var r = (byte)((d >> 1) | ((cpu._sregArith & 1) << 7));
        cpu._data[(opcode & 0x1f0) >> 4] = r;
        cpu._sregArith = (byte)ShiftFlags(cpu._sregArith, r, d & 1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SBC(Cpu cpu, ushort opcode)
    {
        var val1 = cpu._data[(opcode & 0x1f0) >> 4];
        var val2 = cpu._data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
        int oldArith = cpu._sregArith;
        var R = (byte)(val1 - val2 - (oldArith & 1));
        cpu._data[(opcode & 0x1f0) >> 4] = R;
        cpu._sregArith = (byte)((R == 0 ? oldArith & 2 : 0) | SubFlags(val1, val2, val1 - val2 - (oldArith & 1)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SBCI(Cpu cpu, ushort opcode)
    {
        var val1 = cpu._data[((opcode & 0xf0) >> 4) + 16];
        var val2 = (opcode & 0xf) | ((opcode & 0xf00) >> 4);
        int oldArith = cpu._sregArith;
        var R = (byte)(val1 - val2 - (oldArith & 1));
        cpu._data[((opcode & 0xf0) >> 4) + 16] = R;
        cpu._sregArith = (byte)((R == 0 ? oldArith & 2 : 0) | SubFlags(val1, val2, val1 - val2 - (oldArith & 1)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SBI(Cpu cpu, ushort opcode)
    {
        var target = ((opcode & 0xf8) >> 3) + 32;
        var mask = 1 << (opcode & 7);
        // Read in the first cycle, written in the second
        var value = cpu.ReadData((ushort)target);
        cpu.Cycles++;
        cpu.WriteBit((ushort)target, (byte)(value | mask), (byte)mask);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SBIC(Cpu cpu, ushort opcode)
    {
        var value = cpu.ReadData((ushort)(((opcode & 0xf8) >> 3) + 32));
        if ((value & (1 << (opcode & 7))) == 0) SkipNextInstruction(cpu);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SBIS(Cpu cpu, ushort opcode)
    {
        var value = cpu.ReadData((ushort)(((opcode & 0xf8) >> 3) + 32));
        if ((value & (1 << (opcode & 7))) != 0) SkipNextInstruction(cpu);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SBIW(Cpu cpu, ushort opcode)
    {
        var i = 2 * ((opcode & 0x30) >> 4) + 24;
        var a = cpu.GetReg16(i);
        var l = (opcode & 0xf) | ((opcode & 0xc0) >> 2);
        var R = a - l;
        cpu.SetReg16(i, (ushort)R);
        // SBIW does not affect the H flag (AVR Instruction Set Manual: S V N Z C only),
        // so preserve the existing H bit (0x20) rather than computing it.
        // R is untruncated: a borrow sets bit 16 and up.
        var n = R & 0x8000;
        var v = a & ~R & 0x8000;
        cpu._sregArith = (byte)((cpu._sregArith & 0x20) | (R == 0 ? 1 : 0) << 1 | n >> 13 | v >> 12 | (n ^ v) >> 11 | (R & 0x10000) >> 16);
        cpu.Cycles++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SBRC(Cpu cpu, ushort opcode)
    {
        if ((cpu._data[(opcode & 0x1f0) >> 4] & (1 << (opcode & 7))) == 0) SkipNextInstruction(cpu);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SBRS(Cpu cpu, ushort opcode)
    {
        if ((cpu._data[(opcode & 0x1f0) >> 4] & (1 << (opcode & 7))) != 0) SkipNextInstruction(cpu);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SkipNextInstruction(Cpu cpu)
    {
        var nextOpcode = cpu._flash[(cpu.Pc + 1) & (uint)((int)(cpu.Pc + 1 - cpu._flashWords) >> 31)];
        var skipSize = IsTwoWordInstruction(nextOpcode) ? 2 : 1;
        cpu.Pc += (ushort)skipSize;
        cpu.Cycles += (ulong)skipSize;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SPM(Cpu cpu, ushort opcode)
    {
        // SPM Z+ (0x95F8) exists only on AVRxm and AVRxt (DS40002198, Appendix A)
        var postIncrement = (opcode & 0x10) != 0;
        if (postIncrement) RequireXmega(cpu, opcode, "SPM Z+");
        cpu._selfProgramming?.Spm();
        // Not while the instruction is still executing, halted in its page operation
        if (postIncrement && cpu._haltedUntil == 0) cpu.SetReg16(30, (ushort)(cpu.GetReg16(30) + 2));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void STS(Cpu cpu, ushort opcode)
    {
        var value = cpu._data[(opcode & 0x1f0) >> 4];
        var addr = cpu._flash[(cpu.Pc + 1) & (uint)((int)(cpu.Pc + 1 - cpu._flashWords) >> 31)];
        cpu.Cycles++; // the store is done in the second cycle (Data Memory Access Times)
        cpu.StoreData(addr, value);
        cpu.Pc++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void STX(Cpu cpu, ushort opcode)
    {
        cpu.Cycles++; // the store is done in the second cycle (Data Memory Access Times)
        cpu.StoreData(cpu.GetReg16(26), cpu._data[(opcode & 0x1f0) >> 4]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void STX_INC(Cpu cpu, ushort opcode)
    {
        var x = cpu.GetReg16(26);
        cpu.Cycles++; // the store is done in the second cycle (Data Memory Access Times)
        cpu.StoreData(x, cpu._data[(opcode & 0x1f0) >> 4]);
        cpu.SetReg16(26, (ushort)(x + 1));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void STX_DEC(Cpu cpu, ushort opcode)
    {
        var i = cpu._data[(opcode & 0x1f0) >> 4];
        var x = cpu.GetReg16(26) - 1;
        cpu.SetReg16(26, (ushort)x);
        cpu.Cycles++; // the store is done in the second cycle (Data Memory Access Times)
        cpu.StoreData((ushort)x, i);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void STY(Cpu cpu, ushort opcode)
    {
        cpu.Cycles++; // the store is done in the second cycle (Data Memory Access Times)
        cpu.StoreData(cpu.GetReg16(28), cpu._data[(opcode & 0x1f0) >> 4]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void STY_INC(Cpu cpu, ushort opcode)
    {
        var i = cpu._data[(opcode & 0x1f0) >> 4];
        var y = cpu.GetReg16(28);
        cpu.Cycles++; // the store is done in the second cycle (Data Memory Access Times)
        cpu.StoreData(y, i);
        cpu.SetReg16(28, (ushort)(y + 1));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void STY_DEC(Cpu cpu, ushort opcode)
    {
        var i = cpu._data[(opcode & 0x1f0) >> 4];
        var y = cpu.GetReg16(28) - 1;
        cpu.SetReg16(28, (ushort)y);
        cpu.Cycles++; // the store is done in the second cycle (Data Memory Access Times)
        cpu.StoreData((ushort)y, i);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void STDY(Cpu cpu, ushort opcode)
    {
        cpu.Cycles++; // the store is done in the second cycle (Data Memory Access Times)
        cpu.StoreData(
            (ushort)(cpu.GetReg16(28) +
                     ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8))),
            cpu._data[(opcode & 0x1f0) >> 4]
        );
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void STZ(Cpu cpu, ushort opcode)
    {
        cpu.Cycles++; // the store is done in the second cycle (Data Memory Access Times)
        cpu.StoreData(cpu.GetReg16(30), cpu._data[(opcode & 0x1f0) >> 4]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void STZ_INC(Cpu cpu, ushort opcode)
    {
        var z = cpu.GetReg16(30);
        cpu.Cycles++; // the store is done in the second cycle (Data Memory Access Times)
        cpu.StoreData(z, cpu._data[(opcode & 0x1f0) >> 4]);
        cpu.SetReg16(30, (ushort)(z + 1));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void STZ_DEC(Cpu cpu, ushort opcode)
    {
        var i = cpu._data[(opcode & 0x1f0) >> 4];
        var z = cpu.GetReg16(30) - 1;
        cpu.SetReg16(30, (ushort)z);
        cpu.Cycles++; // the store is done in the second cycle (Data Memory Access Times)
        cpu.StoreData((ushort)z, i);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void STDZ(Cpu cpu, ushort opcode)
    {
        cpu.Cycles++; // the store is done in the second cycle (Data Memory Access Times)
        cpu.StoreData(
            (ushort)(cpu.GetReg16(30) +
                     ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8))),
            cpu._data[(opcode & 0x1f0) >> 4]
        );
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SUB(Cpu cpu, ushort opcode)
    {
        var val1 = cpu._data[(opcode & 0x1f0) >> 4];
        var val2 = cpu._data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
        var R = (byte)(val1 - val2);

        cpu._data[(opcode & 0x1f0) >> 4] = R;
        cpu._sregArith = (byte)((R == 0 ? 1 : 0) << 1 | SubFlags(val1, val2, val1 - val2));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SUBI(Cpu cpu, ushort opcode)
    {
        var val1 = cpu._data[((opcode & 0xf0) >> 4) + 16];
        var val2 = (opcode & 0xf) | ((opcode & 0xf00) >> 4);
        var R = (byte)(val1 - val2);
        cpu._data[((opcode & 0xf0) >> 4) + 16] = R;
        cpu._sregArith = (byte)((R == 0 ? 1 : 0) << 1 | SubFlags(val1, val2, val1 - val2));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SWAP(Cpu cpu, ushort opcode)
    {
        var d = (opcode & 0x1f0) >> 4;
        var i = cpu._data[d];
        cpu._data[d] = (byte)(((15 & i) << 4) | ((240 & i) >> 4));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WDR(Cpu cpu, ushort opcode)
    {
        cpu.WatchdogResetByInstruction();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void XCH(Cpu cpu, ushort opcode)
    {
        RequireXmega(cpu, opcode, "XCH");
        var r = (opcode & 0x1f0) >> 4;
        var val1 = cpu._data[r];
        var val2 = cpu._ram[cpu.GetReg16(30)];
        cpu._ram[cpu.GetReg16(30)] = val1;
        cpu._data[r] = val2;
        cpu.Cycles++;
    }

    /// <summary>
    /// XCH, LAC, LAS and LAT exist only on the XMEGA (AVRxm) core; on a classic core
    /// the opcode is undefined (DS40002198, Appendix A). Refuse it there rather than
    /// let firmware built for the wrong part appear to work.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void RequireXmega(Cpu cpu, ushort opcode, string mnemonic)
    {
        if (cpu.Core != AvrCore.Xmega)
            throw new AvrUnsupportedInstructionException(cpu.Pc, opcode, mnemonic, cpu.Core);
    }

    /// <summary>
    /// EIJMP and EICALL need EIND, which only parts with more than 128 KB of flash have
    /// (DS40002198, 2.3 and Appendix A). On a part with a 16-bit PC the opcode is undefined,
    /// and running it would push three bytes for a RET that pops two.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void RequireEind(Cpu cpu, ushort opcode, string mnemonic)
    {
        if (!cpu.Pc22Bits)
            throw new AvrUnsupportedInstructionException(cpu.Pc, opcode, mnemonic, cpu.Core,
                "it needs EIND, which only parts with more than 128 KB of flash have");
    }

    /// <summary>
    /// ELPM needs RAMPZ, which only parts with more than 64 KB of flash have (DS40002198, 2.1
    /// and Appendix A).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void RequireRampz(Cpu cpu, ushort opcode)
    {
        if (cpu._flashWords <= 0x8000)
            throw new AvrUnsupportedInstructionException(cpu.Pc, opcode, "ELPM", cpu.Core,
                "it needs RAMPZ, which only parts with more than 64 KB of flash have");
    }

    // SREG of the 8-bit addition d + r (+ carry in) = sum, untruncated.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int AddFlags(int d, int r, int sum)
    {
        var carries = d ^ r ^ sum; // bit n: the carry into bit n
        return sum >> 8 | ((byte)sum == 0 ? 1 : 0) << 1 | (sum & 0x80) >> 5 | ((carries ^ carries >> 1) & 0x80) >> 4 |
               ((d ^ r ^ sum >> 1) & 0x80) >> 3 | (carries & 0x10) << 1;
    }

    // SREG of the 8-bit subtraction d - r (- carry in) = diff, untruncated (a borrow sets bit 8 and up),
    // except Z: SUB, SBC and CPC each derive it their own way.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int SubFlags(int d, int r, int diff)
    {
        var borrows = d ^ r ^ diff; // bit n: the borrow into bit n
        return (diff & 0x100) >> 8 | (diff & 0x80) >> 5 | ((borrows ^ borrows >> 1) & 0x80) >> 4 |
               ((d ^ r ^ diff >> 1) & 0x80) >> 3 | (borrows & 0x10) << 1;
    }

    // Z, N and S (= N) of a logic result, V clear.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int LogicFlags(int R) => (R == 0 ? 1 : 0) << 1 | R >> 7 << 2 | R >> 7 << 4;

    // SREG of a right shift that moved c out of bit 0: H kept, C = c, V = N ^ C, S = N ^ V = C.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ShiftFlags(int old, int R, int c) =>
        (old & 0x20) | (R == 0 ? 1 : 0) << 1 | R >> 7 << 2 | (R >> 7 ^ c) << 3 | c << 4 | c;

    // In the handlers of LDS, STS, JMP and CALL the second word is read as
    // _flash[(Pc + 1) & (uint)((int)(Pc + 1 - _flashWords) >> 31)]: the word after the last one is word 0 ("the
    // Program Counter (PC) is 14 bits wide, thus addressing the 16K program memory locations"). The index is wrapped
    // without a branch on purpose: SwitchDecoder inlines every handler into one method, and a conditional at these
    // five places made it 17 % slower on every instruction.

    // Whether the opcode has a second word, for the skips (CPSE, SBRC, SBRS, SBIC, SBIS)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsTwoWordInstruction(ushort opcode)
    {
        return
            /* LDS */
            (opcode & 0xfe0f) == 0x9000 ||
            /* STS */
            (opcode & 0xfe0f) == 0x9200 ||
            /* CALL */
            (opcode & 0xfe0e) == 0x940e ||
            /* JMP */
            (opcode & 0xfe0e) == 0x940c;
    }
}