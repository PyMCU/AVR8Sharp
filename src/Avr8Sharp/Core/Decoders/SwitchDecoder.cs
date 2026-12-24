using System.Runtime.CompilerServices;

namespace AVR8Sharp.Core.Decoders;

public struct SwitchDecoder : IInstructionDecoder
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Decode(Cpu cpu)
    {
        var opcode = cpu.FetchOpcode();

        switch (opcode & 0xF000)
        {
            case 0x0000:
                if (opcode == 0x0000)
                {
                    /* NOP */
                    break;
                }

                switch (opcode & 0x0F00)
                {
                    case 0x0100: Opcodes.MOVW(cpu, opcode); break;
                    case 0x0200: Opcodes.MULS(cpu, opcode); break;

                    case 0x0300:
                        switch (opcode & 0x0088)
                        {
                            case 0x0000: Opcodes.MULSU(cpu, opcode); break;
                            case 0x0008: Opcodes.FMUL(cpu, opcode); break;
                            case 0x0080: Opcodes.FMULS(cpu, opcode); break;
                            case 0x0088: Opcodes.FMULSU(cpu, opcode); break;
                        }

                        break;

                    case 0x0400:
                    case 0x0500:
                    case 0x0600:
                    case 0x0700:
                        Opcodes.CPC(cpu, opcode); break;

                    case 0x0800:
                    case 0x0900:
                    case 0x0A00:
                    case 0x0B00:
                        Opcodes.SBC(cpu, opcode); break;

                    case 0x0C00:
                    case 0x0D00:
                    case 0x0E00:
                    case 0x0F00:
                        Opcodes.ADD(cpu, opcode); break;
                }

                break;

            case 0x1000:
                switch (opcode & 0x0C00)
                {
                    case 0x0000: Opcodes.CPSE(cpu, opcode); break;
                    case 0x0400: Opcodes.CP(cpu, opcode); break;
                    case 0x0800: Opcodes.SUB(cpu, opcode); break;
                    case 0x0C00: Opcodes.ADC(cpu, opcode); break;
                }

                break;

            case 0x2000:
                switch (opcode & 0x0C00)
                {
                    case 0x0000: Opcodes.AND(cpu, opcode); break;
                    case 0x0400: Opcodes.EOR(cpu, opcode); break;
                    case 0x0800: Opcodes.OR(cpu, opcode); break;
                    case 0x0C00: Opcodes.MOV(cpu, opcode); break;
                }

                break;

            case 0x3000: Opcodes.CPI(cpu, opcode); break;
            case 0x4000: Opcodes.SBCI(cpu, opcode); break;
            case 0x5000: Opcodes.SUBI(cpu, opcode); break;
            case 0x6000: Opcodes.SBR(cpu, opcode); break;
            case 0x7000: Opcodes.ANDI(cpu, opcode); break;

            case 0x8000:
                if ((opcode & 0xFE0F) == 0x8008)
                {
                    Opcodes.LDY(cpu, opcode);
                    break;
                }

                if ((opcode & 0xFE0F) == 0x8000)
                {
                    Opcodes.LDZ(cpu, opcode);
                    break;
                }

                if ((opcode & 0xFE0F) == 0x8208)
                {
                    Opcodes.STY(cpu, opcode);
                    break;
                }

                if ((opcode & 0xFE0F) == 0x8200)
                {
                    Opcodes.STZ(cpu, opcode);
                    break;
                }

                goto case 0xA000;

            case 0xA000:
                if ((opcode & 0xD208) == 0x8008 &&
                    ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8)) != 0)
                {
                    Opcodes.LDDY(cpu, opcode);
                    break;
                }

                if ((opcode & 0xD208) == 0x8000 &&
                    ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8)) != 0)
                {
                    Opcodes.LDDZ(cpu, opcode);
                    break;
                }

                if ((opcode & 0xD208) == 0x8208 &&
                    ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8)) != 0)
                {
                    Opcodes.STDY(cpu, opcode);
                    break;
                }

                if ((opcode & 0xD208) == 0x8200 &&
                    ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8)) != 0)
                {
                    Opcodes.STDZ(cpu, opcode);
                    break;
                }

                break;

            case 0x9000:
                switch (opcode & 0x0F00)
                {
                    case 0x0C00:
                    case 0x0D00:
                    case 0x0E00:
                    case 0x0F00:
                        Opcodes.MUL(cpu, opcode); break;

                    case 0x0000:
                    case 0x0100:
                        switch (opcode & 0x000F)
                        {
                            case 0x0000: Opcodes.LDS(cpu, opcode); break;
                            case 0x0001: Opcodes.LDZ_INC(cpu, opcode); break;
                            case 0x0002: Opcodes.LDZ_DEC(cpu, opcode); break;
                            case 0x0004: Opcodes.LPM_REG(cpu, opcode); break;
                            case 0x0005: Opcodes.LPM_INC(cpu, opcode); break;
                            case 0x0006: Opcodes.ELPM_REG(cpu, opcode); break;
                            case 0x0007: Opcodes.ELPM_INC(cpu, opcode); break;
                            case 0x0009: Opcodes.LDY_INC(cpu, opcode); break;
                            case 0x000A: Opcodes.LDY_DEC(cpu, opcode); break;
                            case 0x000C: Opcodes.LDX(cpu, opcode); break;
                            case 0x000D: Opcodes.LDX_INC(cpu, opcode); break;
                            case 0x000E: Opcodes.LDX_DEC(cpu, opcode); break;
                            case 0x000F: Opcodes.POP(cpu, opcode); break;
                        }

                        break;

                    case 0x0200:
                    case 0x0300:
                        switch (opcode & 0x000F)
                        {
                            case 0x0000: Opcodes.STS(cpu, opcode); break;
                            case 0x0001: Opcodes.STZ_INC(cpu, opcode); break;
                            case 0x0002: Opcodes.STZ_DEC(cpu, opcode); break;
                            case 0x0004: Opcodes.XCH(cpu, opcode); break;
                            case 0x0005: Opcodes.LAS(cpu, opcode); break;
                            case 0x0006: Opcodes.LAC(cpu, opcode); break;
                            case 0x0007: Opcodes.LAT(cpu, opcode); break;
                            case 0x0009: Opcodes.STY_INC(cpu, opcode); break;
                            case 0x000A: Opcodes.STY_DEC(cpu, opcode); break;
                            case 0x000C: Opcodes.STX(cpu, opcode); break;
                            case 0x000D: Opcodes.STX_INC(cpu, opcode); break;
                            case 0x000E: Opcodes.STX_DEC(cpu, opcode); break;
                            case 0x000F: Opcodes.PUSH(cpu, opcode); break;
                        }

                        break;

                    case 0x0400:
                    case 0x0500:
                        if ((opcode & 0xFE0E) == 0x940E)
                        {
                            Opcodes.CALL(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFE0E) == 0x940C)
                        {
                            Opcodes.JMP(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFE0F) == 0x9400)
                        {
                            Opcodes.COM(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFE0F) == 0x9401)
                        {
                            Opcodes.NEG(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFE0F) == 0x9402)
                        {
                            Opcodes.SWAP(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFE0F) == 0x9403)
                        {
                            Opcodes.INC(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFE0F) == 0x9405)
                        {
                            Opcodes.ASR(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFE0F) == 0x9406)
                        {
                            Opcodes.LSR(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFE0F) == 0x9407)
                        {
                            Opcodes.ROR(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFE0F) == 0x940A)
                        {
                            Opcodes.DEC(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFF8F) == 0x9488)
                        {
                            Opcodes.BCLR(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFF8F) == 0x9408)
                        {
                            Opcodes.BSET(cpu, opcode);
                            break;
                        }

                        if (opcode == 0x9519)
                        {
                            Opcodes.EICALL(cpu, opcode);
                            break;
                        }

                        if (opcode == 0x9419)
                        {
                            Opcodes.EIJMP(cpu, opcode);
                            break;
                        }

                        if (opcode == 0x95D8)
                        {
                            Opcodes.ELPM(cpu, opcode);
                            break;
                        }

                        if (opcode == 0x9509)
                        {
                            Opcodes.ICALL(cpu, opcode);
                            break;
                        }

                        if (opcode == 0x9409)
                        {
                            Opcodes.IJMP(cpu, opcode);
                            break;
                        }

                        if (opcode == 0x95C8)
                        {
                            Opcodes.LPM(cpu, opcode);
                            break;
                        }

                        if (opcode == 0x9508)
                        {
                            Opcodes.RET(cpu, opcode);
                            break;
                        }

                        if (opcode == 0x9518)
                        {
                            Opcodes.RETI(cpu, opcode);
                            break;
                        }

                        if (opcode == 0x9588)
                        {
                            /* SLEEP — invoke OnSleep callback with SM2:SM1:SM0 bits from SMCR */
                            AvrInterrupt.OnSleep?.Invoke((byte)((cpu.Mmio.Data[0x53] >> 1) & 0x07));
                            break;
                        }

                        if (opcode == 0x9598)
                        {
                            /* BREAK - hardware breakpoint */
                            AvrInterrupt.OnBreakpoint?.Invoke(cpu.Pc);
                            break;
                        }

                        if (opcode == 0x95E8)
                        {
                            /* SPM not implemented */
                            break;
                        }

                        if (opcode == 0x95F8)
                        {
                            /* SPM_INC not implemented */
                            break;
                        }

                        if (opcode == 0x95A8)
                        {
                            Opcodes.WDR(cpu, opcode);
                            break;
                        }

                        break;

                    case 0x0600:
                    case 0x0700:
                        if ((opcode & 0xFF00) == 0x9600)
                        {
                            Opcodes.ADIW(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFF00) == 0x9700)
                        {
                            Opcodes.SBIW(cpu, opcode);
                            break;
                        }
                        break;
                    case 0x0800:
                    case 0x0900:
                        if ((opcode & 0xFF00) == 0x9800)
                        {
                            Opcodes.CBI(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFF00) == 0x9900)
                        {
                            Opcodes.SBIC(cpu, opcode);
                            break;
                        }

                        break;

                    case 0x0A00:
                    case 0x0B00:
                        if ((opcode & 0xFF00) == 0x9A00)
                        {
                            Opcodes.SBI(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFF00) == 0x9B00)
                        {
                            Opcodes.SBIS(cpu, opcode);
                            break;
                        }

                        break;
                }

                break;

            case 0xB000:
                switch (opcode & 0x0800)
                {
                    case 0x0000: Opcodes.IN(cpu, opcode); break;
                    case 0x0800: Opcodes.OUT(cpu, opcode); break;
                }

                break;

            case 0xC000: Opcodes.RJMP(cpu, opcode); break;
            case 0xD000: Opcodes.RCALL(cpu, opcode); break;
            case 0xE000: Opcodes.LDI(cpu, opcode); break;

            case 0xF000:
                switch (opcode & 0x0C00)
                {
                    case 0x0000: Opcodes.BRBS(cpu, opcode); break;
                    case 0x0400: Opcodes.BRBC(cpu, opcode); break;
                    case 0x0800:
                    case 0x0C00:
                        if ((opcode & 0xFE08) == 0xF800)
                        {
                            Opcodes.BLD(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFE08) == 0xFA00)
                        {
                            Opcodes.BST(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFE08) == 0xFC00)
                        {
                            Opcodes.SBRC(cpu, opcode);
                            break;
                        }

                        if ((opcode & 0xFE08) == 0xFE00)
                        {
                            Opcodes.SBRS(cpu, opcode);
                            break;
                        }

                        break;
                }

                break;
        }

        // Equivalent to (Pc + 1) % Length, but the division only runs on the rare
        // wrap path (end of flash, or a jump/branch that left Pc out of range via
        // uint under/overflow). See NativeLutDecoder for the full rationale.
        var len = cpu._flashWords;
        var pc = cpu.Pc + 1u;
        if (pc >= len) pc %= len;
        cpu.Pc = pc;
        cpu.Cycles++;
    }
}