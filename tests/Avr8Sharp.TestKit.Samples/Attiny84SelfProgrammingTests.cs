using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapter 18, Self-Programming the Flash, and the parts of chapter 19 (Memory Programming)
/// that software sees: the fuses, lock bits, signature and calibration byte read by LPM, and the page size. Run by firmware on
/// the preset.
/// </summary>
[TestFixture]
public class Attiny84SelfProgrammingTests
{
    const ushort SPMCSR = 0x57;

    // SPMCSR = r17 then SPM, with Z and R1:R0 as they stand
    static string Spm(int command) => $"ldi r17, 0x{command:X2}\nout 0x37, r17\nspm\n";
    static string Z(int byteAddress) => $"ldi r30, 0x{byteAddress & 0xFF:X2}\nldi r31, 0x{byteAddress >> 8:X2}\n";
    static string Data(int word) => $"ldi r16, 0x{word & 0xFF:X2}\nmov r0, r16\nldi r16, 0x{word >> 8:X2}\nmov r1, r16\n";
    static string Load(int byteAddress, int word) => Z(byteAddress) + Data(word) + Spm(0x01);
    static string EraseAndWrite(int byteAddress) => Z(byteAddress) + Spm(0x03) + Spm(0x05);

    static ATtinyX4Simulation Programmable(Func<ATtinyX4Simulation>? create = null)
    {
        var sim = (create ?? ATtinyX4Simulation.ATtiny84)();
        sim.SelfProgramming.ExtendedFuse = 0xFE;
        return sim;
    }

    static void Fill(AvrTestSimulation sim, int fromWord, int words, ushort value)
    {
        for (var i = 0; i < words; i++) sim.Cpu.ProgramMemory[fromWord + i] = value;
    }

    [TestCase((byte)0xFF, false)]
    [TestCase((byte)0xFE, true)]
    [Description("18: \"The SPM instruction is disabled by default but it can be enabled by programming the SELFPRGEN fuse (to \"0\")\"; " +
                 "19.2 Table 19-3: SELFPRGEN, bit 0 of the extended fuse, default 1")]
    public void SpmNeedsSelfprgen(byte extendedFuse, bool programs)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.ExtendedFuse = extendedFuse;
        sim.WithAsm(Load(0x1000, 0x1234) + EraseAndWrite(0x1000) + "break");
        Fill(sim, 0x800, 32, 0x0000);
        sim.RunToBreak();
        Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo(programs ? (ushort)0x1234 : (ushort)0x0000));
    }

    [Test(Description = "18.2: \"To write an instruction word, set up the address in the Z-pointer and data in R1:R0, write \"00000001\" to SPMCSR " +
                        "and execute SPM within four clock cycles\"; 18.9.1 SPMEN: \"The LSB of the Z-pointer is ignored\"; 18.1/18.3 page erase " +
                        "\"00000011\" and page write \"00000101\"; 18: the buffer can be filled before the page erase")]
    public void PageLoadEraseAndWrite()
    {
        var sim = Programmable();
        sim.WithAsm(Load(0x1000, 0x1234) + Load(0x1003, 0x5678) + EraseAndWrite(0x1000) + "break");
        Fill(sim, 0x7FF, 34, 0x0000);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo((ushort)0x1234));
            Assert.That(sim.Cpu.ProgramMemory[0x801], Is.EqualTo((ushort)0x5678), "Z = 0x1003 addresses word 1");
            Assert.That(sim.Cpu.ProgramMemory[0x802], Is.EqualTo((ushort)0xFFFF), "erased, not loaded");
            Assert.That(sim.Cpu.ProgramMemory[0x81F], Is.EqualTo((ushort)0xFFFF));
            Assert.That(sim.Cpu.ProgramMemory[0x7FF], Is.Zero, "the page before is untouched");
            Assert.That(sim.Cpu.ProgramMemory[0x820], Is.Zero, "the page after is untouched");
        });
    }

    [Test(Description = "18: \"Alternative 2, fill the buffer after Page Erase\"")]
    public void BufferFilledAfterTheErase()
    {
        var sim = Programmable();
        sim.WithAsm(Z(0x1000) + Spm(0x03) + Load(0x1000, 0xBEEF) + Z(0x1000) + Spm(0x05) + "break");
        Fill(sim, 0x800, 32, 0x0000);
        sim.RunToBreak();
        Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo((ushort)0xBEEF));
    }

    [Test(Description = "18.2: \"it is not possible to write more than one time to each address without erasing the temporary buffer\": the " +
                        "emulator keeps the first word (a choice, docs/peripherals/self-programming.md \"each address once until the buffer is erased\")")]
    public void SecondLoadOfAnAddressIsIgnored()
    {
        var sim = Programmable();
        sim.WithAsm(Load(0x1000, 0x1234) + Load(0x1000, 0x00AA) + EraseAndWrite(0x1000) + "break");
        sim.RunToBreak();
        Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo((ushort)0x1234));
    }

    [Test(Description = "18.2: \"The temporary buffer will auto-erase after a Page Write operation\"")]
    public void BufferErasedAfterAPageWrite()
    {
        var sim = Programmable();
        sim.WithAsm(Load(0x1000, 0x1234) + EraseAndWrite(0x1000) + EraseAndWrite(0x1040) + "break");
        Fill(sim, 0x820, 32, 0x0000);
        sim.RunToBreak();
        Assert.That(sim.Cpu.ProgramMemory[0x820], Is.EqualTo((ushort)0xFFFF));
    }

    [Test(Description = "18.2 / 18.9.1 CTPB: \"If the CTPB bit is written while filling the temporary page buffer, the temporary page buffer will " +
                        "be cleared and the data will be lost\"")]
    public void CtpbClearsTheBuffer()
    {
        var sim = Programmable();
        sim.WithAsm(Load(0x1000, 0x1234) + "ldi r17, 0x10\nout 0x37, r17\n" + Load(0x1000, 0x5678) + EraseAndWrite(0x1000) + "break");
        sim.RunToBreak();
        Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo((ushort)0x5678), "cleared: the address takes a new word");
    }

    [Test(Description = "18.2: the temporary buffer \"is also erased after a system reset\"")]
    public void BufferErasedByAReset()
    {
        var sim = Programmable();
        sim.WithAsm(Load(0x1000, 0x1234) + "break\n" + EraseAndWrite(0x1000) + "break");
        sim.RunToBreak();
        var resume = sim.Cpu.Pc + 1;
        sim.Reset();
        sim.Cpu.Pc = resume;
        sim.RunToBreak();
        Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo((ushort)0xFFFF));
    }

    [TestCase("ATtiny24", 16)]
    [TestCase("ATtiny44", 32)]
    [TestCase("ATtiny84", 32)]
    [Description("19.4 Table 19-8: 16, 32 and 32 words a page, PCWORD PC[3:0], PC[4:0], PC[4:0]; 18.1 \"The page address must be written to PCPAGE " +
                 "in the Z-register. Other bits in the Z-pointer will be ignored during this operation\"")]
    public void PageEraseTakesThePageOfZ(string chip, int pageWords)
    {
        Func<ATtinyX4Simulation> create = chip switch
        {
            "ATtiny24" => ATtinyX4Simulation.ATtiny24,
            "ATtiny44" => ATtinyX4Simulation.ATtiny44,
            _ => ATtinyX4Simulation.ATtiny84,
        };
        var sim = Programmable(create);
        var page = 8 * pageWords;
        // Z points at the third word of the page
        sim.WithAsm(Z((page + 3) * 2) + Spm(0x03) + "break");
        Fill(sim, page - 1, pageWords + 2, 0x0000);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ProgramMemory[page - 1], Is.Zero, "last word of the page before");
            Assert.That(sim.Cpu.ProgramMemory[page], Is.EqualTo((ushort)0xFFFF), "first word");
            Assert.That(sim.Cpu.ProgramMemory[page + pageWords - 1], Is.EqualTo((ushort)0xFFFF), "last word");
            Assert.That(sim.Cpu.ProgramMemory[page + pageWords], Is.Zero, "first word of the next page");
        });
    }

    [Test(Description = "18.3: \"Other bits in the Z-pointer must be written to zero during this operation\": with PCWORD bits set the emulator " +
                        "writes the page of PCPAGE (a choice; written nowhere)")]
    public void PageWriteIgnoresTheWordBits()
    {
        var sim = Programmable();
        sim.WithAsm(Load(0x1000, 0x1234) + Z(0x1000) + Spm(0x03) + Z(0x100A) + Spm(0x05) + "break");
        sim.RunToBreak();
        Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo((ushort)0x1234));
    }

    [Test(Description = "19.1: \"The device has no separate boot loader section. The SPM instruction is enabled for the whole Flash\": code in the " +
                        "first page programs the last one")]
    public void SpmReachesTheLastPage()
    {
        var sim = Programmable();
        sim.WithAsm(Load(0x1FC0, 0x4321) + EraseAndWrite(0x1FC0) + "break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ProgramMemory[0xFE0], Is.EqualTo((ushort)0x4321));
            Assert.That(sim.Cpu.ProgramMemory[0xFFF], Is.EqualTo((ushort)0xFFFF));
        });
    }

    [Test(Description = "18.1/18.3 \"The CPU is halted during the Page Erase operation\"; 18.9.1 \"During Page Erase and Page Write, the SPMEN bit " +
                        "remains high until the operation is completed\", PGERS \"will auto-clear upon completion\"; 18.8 Table 18-1: 3.7 to 4.5 ms")]
    public void PageEraseHaltsWithSpmenHigh()
    {
        var sim = Programmable();
        sim.WithAsm(Z(0x1000) + "ldi r17, 0x03\nout 0x37, r17\nspm\nbreak");
        sim.RunInstructions(4);
        var start = sim.Cpu.Cycles;
        sim.RunCycles(8000);
        var during = sim.Cpu.ReadData(SPMCSR);
        var pcDuring = sim.Cpu.Pc;
        sim.RunToBreak();
        var ms = (sim.Cpu.Cycles - start) / 8000.0;
        Assert.Multiple(() =>
        {
            Assert.That(during & 0x01, Is.EqualTo(0x01), "SPMEN high");
            Assert.That(pcDuring, Is.EqualTo(4u), "halted on the SPM");
            Assert.That(ms, Is.InRange(3.7, 4.5));
            Assert.That(sim.Cpu.ReadData(SPMCSR), Is.Zero, "cleared at the end");
        });
    }

    [Test(Description = "18.5: \"an EEPROM write operation will block all software programming to Flash. Reading the Fuses and Lock bits from " +
                        "software will also be prevented during the EEPROM write operation\"")]
    public void EepromWriteBlocksSpmcsr()
    {
        var sim = Programmable();
        sim.WithAsm(@"
            sbi 0x1C, 2         ; EEMPE
            sbi 0x1C, 1         ; EEPE: a write starts
            ldi r30, 0
            ldi r31, 0
            ldi r17, 0x09       ; RFLB | SPMEN
            out 0x37, r17
            in r18, 0x37
            lpm r19, Z          ; flash, not the low fuse
            " + Load(0x1000, 0x1234) + EraseAndWrite(0x1000) + "break");
        Fill(sim, 0x800, 32, 0x0000);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Mmio.Data[18], Is.Zero, "SPMCSR write refused");
            Assert.That(sim.Cpu.Mmio.Data[19], Is.EqualTo(sim.Cpu.ProgBytes[0]), "LPM reads the flash");
            Assert.That(sim.Cpu.ProgramMemory[0x800], Is.Zero, "no page operation");
        });
    }

    // LPM Rd, Z after SPMCSR = command, with `nops` NOPs between the OUT and the LPM
    static byte ReadSpecial(ATtinyX4Simulation sim, int z, int command, int nops = 0)
    {
        sim.WithAsm(Z(z) + $"ldi r17, 0x{command:X2}\nout 0x37, r17\n" + string.Concat(Enumerable.Repeat("nop\n", nops)) + "lpm r20, Z\nbreak");
        sim.RunToBreak();
        return sim.Cpu.Mmio.Data[20];
    }

    [TestCase(0x0000, (byte)0xE2, Description = "18.6.2 Z = 0x0000: the low fuse; preset 0xE2 (Table 19-5 0x62 with CKDIV8 unprogrammed, docs/peripherals/self-programming.md)")]
    [TestCase(0x0001, (byte)0xFF, Description = "18.6.1 Z = 0x0001: the lock bits, LB2 LB1 in bits 1:0; Table 19-1 every bit 1 by default")]
    [TestCase(0x0002, (byte)0xFF, Description = "18.6.2 Z = 0x0002: the extended fuse; Table 19-3 bits 7:1 and SELFPRGEN 1")]
    [TestCase(0x0003, (byte)0xDF, Description = "18.6.2 Z = 0x0003: the high fuse; Table 19-4 SPIEN programmed, the rest 1: 0xDF")]
    public void RflbReadsTheFusesAndLockBits(int z, byte expected)
    {
        Assert.That(ReadSpecial(ATtinyX4Simulation.ATtiny84(), z, 0x09), Is.EqualTo(expected));
    }

    [Test(Description = "18.6: \"Fuse and Lock bits that are programmed, will be read as zero. Fuse and Lock bits that are unprogrammed, will be read as one\"")]
    public void ProgrammedBitsReadZero()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.HighFuse = 0x4D;
        sim.SelfProgramming.LockBits = 0xFC;
        var high = ReadSpecial(sim, 3, 0x09);
        var lockSim = ATtinyX4Simulation.ATtiny84();
        lockSim.SelfProgramming.LockBits = 0xFC;
        Assert.Multiple(() =>
        {
            Assert.That(high, Is.EqualTo(0x4D));
            Assert.That(ReadSpecial(lockSim, 1, 0x09), Is.EqualTo(0xFC));
        });
    }

    [TestCase(2, true)]
    [TestCase(3, false)]
    [Description("18.6.1: \"Lock bit values are returned in the destination register after an LPM instruction has been issued within three CPU " +
                 "cycles after RFLB and SELFPRGEN bits have been set ... When RFLB and SELFPRGEN are cleared LPM functions normally\"")]
    public void RflbLpmWithinThreeCycles(int nops, bool special)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var value = ReadSpecial(sim, 0, 0x09, nops);
        Assert.That(value, Is.EqualTo(special ? (byte)0xE2 : sim.Cpu.ProgBytes[0]));
    }

    [Test(Description = "18.6.1: \"The RFLB and SELFPRGEN bits automatically clear upon completion of reading the lock bits\"")]
    public void RflbClearsAfterTheRead()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(Z(1) + "ldi r17, 0x09\nout 0x37, r17\nlpm r20, Z\nin r21, 0x37\nlpm r22, Z\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Mmio.Data[21], Is.Zero);
            Assert.That(sim.Cpu.Mmio.Data[22], Is.EqualTo(sim.Cpu.ProgBytes[1]), "the next LPM reads flash");
        });
    }

    [TestCase("ATtiny24", (byte)0x91, (byte)0x0B)]
    [TestCase("ATtiny44", (byte)0x92, (byte)0x07)]
    [TestCase("ATtiny84", (byte)0x93, (byte)0x0C)]
    [Description("18.6.3: Z = table index, RSIG and SPMEN, LPM within three cycles; 19.3 Table 19-6: 0x00 signature byte 0, 0x01 calibration data, " +
                 "0x02 signature byte 1, 0x04 signature byte 2; Table 19-7 signatures; 19.3.2 the calibration byte is written into OSCCAL during reset")]
    public void RsigReadsTheImprintTable(string chip, byte signature1, byte signature2)
    {
        Func<ATtinyX4Simulation> create = chip switch
        {
            "ATtiny24" => ATtinyX4Simulation.ATtiny24,
            "ATtiny44" => ATtinyX4Simulation.ATtiny44,
            _ => ATtinyX4Simulation.ATtiny84,
        };
        var read = new[] { 0, 1, 2, 4 }.Select(z => ReadSpecial(create(), z, 0x21)).ToArray();
        var osccal = create().Cpu.ReadData(0x51);
        Assert.Multiple(() =>
        {
            Assert.That(read[0], Is.EqualTo(0x1E));
            Assert.That(read[2], Is.EqualTo(signature1));
            Assert.That(read[3], Is.EqualTo(signature2));
            Assert.That(read[1], Is.EqualTo(osccal), "the calibration byte is OSCCAL's reset value");
        });
    }

    [TestCase(0x03)]
    [TestCase(0x05)]
    [TestCase(0x2A)]
    [Description("19.3 Table 19-6: 0x03 and 0x05 ... 0x2A \"Reserved for internal use\": the emulator reads 0xFF (a choice; the SignatureRow comment " +
                 "of SelfProgramming.cs names address 0x03 reserved, the 0xFF beyond the row is written nowhere)")]
    public void ReservedImprintAddressesReadFf(int z)
    {
        Assert.That(ReadSpecial(ATtinyX4Simulation.ATtiny84(), z, 0x21), Is.EqualTo(0xFF));
    }

    [Test(Description = "18.6.3: \"The RSIG and SPMEN bits will auto-clear after three CPU cycles. When RSIG and SPMEN are cleared, LPM will work as " +
                        "described in the AVR Instruction Set\"; 18.9.1 RSIG/SPMEN: an SPM after RSIG programs nothing")]
    public void RsigThenSpmDoesNothing()
    {
        var sim = Programmable();
        sim.WithAsm(Load(0x1000, 0x1234) + Z(0x1000) + Spm(0x21) + Spm(0x03) + Spm(0x05) + "break");
        Fill(sim, 0x800, 32, 0x0000);
        sim.RunToBreak();
        Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo((ushort)0x1234), "the RSIG SPM did nothing, the erase and write after it did");
    }

    [Test(Description = "18.9.1 PGWRT/PGERS: \"will auto-clear ... if no SPM instruction is executed within four clock cycles\": an SPM five cycles " +
                        "after the write does not erase")]
    public void PgersExpiresAfterFourCycles()
    {
        var sim = Programmable();
        sim.WithAsm(Z(0x1000) + "ldi r17, 0x03\nout 0x37, r17\nnop\nnop\nnop\nnop\nspm\nbreak");
        Fill(sim, 0x800, 32, 0x0000);
        sim.RunToBreak();
        Assert.That(sim.Cpu.ProgramMemory[0x800], Is.Zero);
    }
}
