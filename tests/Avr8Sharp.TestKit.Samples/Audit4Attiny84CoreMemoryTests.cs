using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapter 5 (Memories): the EEPROM and the bit-accessible I/O registers on the ATtiny84 preset, for the
/// ledger lines whose cited tests ran on the ATmega328P (fourth audit).
/// </summary>
[TestFixture]
public class Audit4Attiny84CoreMemoryTests
{
    const ushort EECR = 0x3C, EEDR = 0x3D, EEARL = 0x3E;
    const byte EEPE = 0x02;

    static byte R(AvrTestSimulation sim, int reg) => sim.Cpu.Mmio.Data[reg];

    [Test(Description = "4.7 code example: \"in r16, SREG ; cli ; disable interrupts during timed sequence ; sbi EECR, EEMPE ; sbi EECR, EEPE ; " +
                        "out SREG, r16\"; \"No interrupt will be executed after the CLI instruction\": with INT0 held low the write takes place, " +
                        "where the same two SBIs without the CLI lose the four-cycle window to the handler")]
    public void CliProtectsTheTimedSequence([Values] bool withCli)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.Eeprom.Backend.WriteMemory(7, 0x11);
        sim.WithAsm($@"
            rjmp main
            rjmp isr
        isr:
            nop
            nop
            reti
        main:
            ldi r16, 7
            out 0x1E, r16
            ldi r16, 0x5A
            out 0x1D, r16
            ldi r16, 0x40
            out 0x3B, r16       ; INT0, low level
            sei
            nop
            in r16, 0x3F
            {(withCli ? "cli" : "nop")}
            sbi 0x1C, 2
            sbi 0x1C, 1
            out 0x3F, r16
            ldi r16, 0
            out 0x3B, r16
        wait:
            sbic 0x1C, 1
            rjmp wait
            break");
        sim.PortB.SetPinValue(2, false);
        sim.RunToBreak(1_000_000);
        Assert.That(sim.Eeprom.Backend.ReadMemory(7), Is.EqualTo(withCli ? 0x5A : 0x11));
    }

    [Test(Description = "5.3.6 Program Examples: EEPROM_write (\"sbic EECR, EEPE ; rjmp EEPROM_write ; ldi r16, (0<<EEPM1)|(0<<EEPM0) ; out EECR, r16 ; " +
                        "out EEARH, r18 ; out EEARL, r17 ; out EEDR, r19 ; sbi EECR, EEMPE ; sbi EECR, EEPE ; ret\") and EEPROM_read (\"sbic EECR, EEPE ; " +
                        "rjmp EEPROM_read ; out EEARH, r18 ; out EEARL, r17 ; sbi EECR, EERE ; in r16, EEDR ; ret\"), run as printed from an EEPM of 01")]
    public void ProgramExamplesWriteAndReadBack()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.Eeprom.Backend.WriteMemory(0x123, 0x0F);
        sim.WithAsm(@"
            rjmp main
        EEPROM_write:
            sbic 0x1C, 1
            rjmp EEPROM_write
            ldi r16, 0
            out 0x1C, r16
            out 0x1F, r18
            out 0x1E, r17
            out 0x1D, r19
            sbi 0x1C, 2
            sbi 0x1C, 1
            ret
        EEPROM_read:
            sbic 0x1C, 1
            rjmp EEPROM_read
            out 0x1F, r18
            out 0x1E, r17
            sbi 0x1C, 0
            in r16, 0x1D
            ret
        main:
            ldi r16, 0x10
            out 0x1C, r16       ; EEPM = 01, erase only, left by earlier code
            ldi r18, 0x01
            ldi r17, 0x23
            ldi r19, 0x5A
            rcall EEPROM_write
            ldi r19, 0
            rcall EEPROM_read
            break");
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Eeprom.Backend.ReadMemory(0x123), Is.EqualTo(0x5A), "an atomic write: erased and written");
            Assert.That(R(sim, 16), Is.EqualTo(0x5A), "read back");
        });
    }

    [TestCase((byte)0x00, 3.4, 0x0F, 0x5A, TestName = "EEPM 00: erase and write in one operation, 3.4 ms")]
    [TestCase((byte)0x10, 1.8, 0x0F, 0xFF, TestName = "EEPM 01: erase only, 1.8 ms")]
    [TestCase((byte)0x20, 1.8, 0xFF, 0x5A, TestName = "EEPM 10: write only, 1.8 ms")]
    [Description("5.5.4 Table 5-1: EEPM 00 3.4 ms \"Erase and Write in one operation (Atomic Operation)\", 01 1.8 ms \"Erase Only\", 10 1.8 ms \"Write " +
                 "Only\"; 5.3.1 \"A self-timing function, however, lets the user software detect when the next byte can be written\"; 5.3.2-5.3.5 \"The " +
                 "EEPE bit remains set until the ... operation completes\"; EEPE \"When the write access time has elapsed, the EEPE bit is cleared by " +
                 "hardware\": firmware polls EEPE, at 8 MHz")]
    public void ProgrammingTimesFollowTable51(byte eepm, double ms, int before, int after)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.Eeprom.Backend.WriteMemory(3, (byte)before);
        sim.WithAsm($@"
            ldi r16, 3
            out 0x1E, r16
            ldi r16, 0x5A
            out 0x1D, r16
            ldi r16, 0x{eepm:X2}
            out 0x1C, r16
            sbi 0x1C, 2
            sbi 0x1C, 1
        wait:
            sbic 0x1C, 1
            rjmp wait
            break");
        sim.RunUntil(s => (s.Data[EECR] & EEPE) != 0, 100);
        var started = sim.Cpu.Cycles;
        var during = sim.Eeprom.Backend.ReadMemory(3);
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That((double)(sim.Cpu.Cycles - started), Is.EqualTo(ms * 8000).Within(20), "cycles until the poll sees EEPE cleared");
            Assert.That(sim.Eeprom.Backend.ReadMemory(3), Is.EqualTo(after));
        });
    }

    [TestCase(0, true)]
    [TestCase(1, true)]
    [TestCase(2, true)]
    [TestCase(3, false)]
    [Description("5.3.2 \"If the EEPMn bits are zero, writing EEPE (within four cycles after EEMPE is written) will trigger the erase/write operation\"; " +
                 "5.5.4 EEMPE: \"When EEMPE is set, setting EEPE within four clock cycles will program the EEPROM at the selected address. If EEMPE " +
                 "is zero, setting EEPE will have no effect\": SBI EEMPE, n NOPs, SBI EEPE, whose write lands n + 2 cycles after EEMPE's (the second " +
                 "write is taken up to the fourth cycle, docs/compat/index.md)")]
    public void EepeMustFollowEempeWithinFourCycles(int nops, bool written)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.Eeprom.Backend.WriteMemory(9, 0x11);
        sim.WithAsm($@"
            ldi r16, 9
            out 0x1E, r16
            ldi r16, 0x5A
            out 0x1D, r16
            sbi 0x1C, 2
            {string.Concat(Enumerable.Repeat("nop\n", nops))}
            sbi 0x1C, 1
        wait:
            sbic 0x1C, 1
            rjmp wait
            break");
        sim.RunToBreak(1_000_000);
        Assert.That(sim.Eeprom.Backend.ReadMemory(9), Is.EqualTo(written ? 0x5A : 0x11));
    }

    [Test(Description = "5.5.4 EEPE: \"The EEMPE bit must be written to one before a logical one is written to EEPE, otherwise no EEPROM write takes " +
                        "place\"; 5.3.1 \"In order to prevent unintentional EEPROM writes, a specific write procedure must be followed\"")]
    public void EepeWithoutEempeWritesNothing()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.Eeprom.Backend.WriteMemory(9, 0x11);
        sim.WithAsm("ldi r16, 9\nout 0x1E, r16\nldi r16, 0x5A\nout 0x1D, r16\nsbi 0x1C, 1\nin r20, 0x1C\nbreak");
        sim.RunToBreak();
        sim.RunCycles(40_000);
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 20) & EEPE, Is.Zero, "EEPE not set");
            Assert.That(sim.Eeprom.Backend.ReadMemory(9), Is.EqualTo(0x11));
        });
    }

    [TestCase(3, 0x04)]
    [TestCase(4, 0x00)]
    [Description("5.5.4 EEMPE: \"When EEMPE has been written to one by software, hardware clears the bit to zero after four clock cycles\": IN after n " +
                 "NOPs reads at the (n + 1)th cycle after the OUT's write (a write lands at the end of its cycle, a read samples at the end of its cycle)")]
    public void EempeClearsAfterFourCycles(int nops, int eempe)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm($"ldi r16, 0x04\nout 0x1C, r16\n{string.Concat(Enumerable.Repeat("nop\n", nops))}in r20, 0x1C\nbreak");
        sim.RunToBreak();
        Assert.That(R(sim, 20) & 0x04, Is.EqualTo(eempe));
    }

    [Test(Description = "5.3.1 \"When the EEPROM is read, the CPU is halted for four clock cycles before the next instruction is executed. When the " +
                        "EEPROM is written, the CPU is halted for two clock cycles\"; 5.5.4 EERE: \"The EEPROM read access takes one instruction, and the " +
                        "requested data is available immediately\": SBI EERE + IN take 2 + 4 + 1 cycles and IN has the byte; SBI EEPE + NOP 2 + 2 + 1")]
    public void ReadHaltsFourCyclesAndWriteTwo()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.Eeprom.Backend.WriteMemory(0x40, 0xC3);
        sim.WithAsm(@"
            ldi r16, 0x40
            out 0x1E, r16
            sbi 0x1C, 0
            in r20, 0x1D
            sbi 0x1C, 2
            sbi 0x1C, 1
            nop
            break");
        sim.RunInstructions(2);
        var c = sim.Cpu.Cycles;
        sim.RunInstructions(2);
        var read = sim.Cpu.Cycles - c;
        sim.RunInstructions(1);
        c = sim.Cpu.Cycles;
        sim.RunInstructions(2);
        var write = sim.Cpu.Cycles - c;
        Assert.Multiple(() =>
        {
            Assert.That(read, Is.EqualTo(2UL + 4 + 1), "SBI EERE, halt, IN");
            Assert.That(R(sim, 20), Is.EqualTo(0xC3), "the byte in EEDR for the next instruction");
            Assert.That(write, Is.EqualTo(2UL + 2 + 1), "SBI EEPE, halt, NOP");
        });
    }

    [Test(Description = "5.3.2 \"While the device is busy with programming, it is not possible to do any other EEPROM operations\"; 5.5.4 EERE \"If a " +
                        "write operation is in progress, it is neither possible to read the EEPROM, nor to change the EEAR Register\"; \"When EEPE is set " +
                        "any write to EEPMn will be ignored\": during an atomic write a read, an EEAR write, an EEPM write and a second write sequence " +
                        "change nothing")]
    public void NothingElseWhileProgramming()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.Eeprom.Backend.WriteMemory(0x10, 0x77);
        sim.Eeprom.Backend.WriteMemory(0x20, 0x88);
        sim.WithAsm(@"
            ldi r16, 0x10
            out 0x1E, r16
            ldi r16, 0x5A
            out 0x1D, r16
            sbi 0x1C, 2
            sbi 0x1C, 1         ; atomic write of 0x5A at 0x10
            ldi r16, 0x20
            out 0x1E, r16       ; EEAR write
            in r18, 0x1E
            sbi 0x1C, 0         ; read
            in r17, 0x1D
            ldi r16, 0x12
            out 0x1C, r16       ; EEPM = 01, EEPE kept one
            in r19, 0x1C
            ldi r16, 0x3C
            out 0x1D, r16
            sbi 0x1C, 2
            sbi 0x1C, 1         ; a second write
        wait:
            sbic 0x1C, 1
            rjmp wait
            in r21, 0x1C
            break");
        var start = sim.Cpu.Cycles;
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 18), Is.EqualTo(0x10), "EEARL unchanged");
            Assert.That(R(sim, 17), Is.EqualTo(0x5A), "no read: EEDR still holds the data written");
            Assert.That(R(sim, 19) & 0x30, Is.Zero, "EEPM unchanged");
            Assert.That(R(sim, 21) & 0x30, Is.Zero, "and still 00 after the write");
            Assert.That(sim.Eeprom.Backend.ReadMemory(0x10), Is.EqualTo(0x5A), "the first write");
            Assert.That(sim.Eeprom.Backend.ReadMemory(0x20), Is.EqualTo(0x88), "no write at 0x20");
            Assert.That((double)(sim.Cpu.Cycles - start), Is.LessThan(27_200 * 1.5), "no second write queued");
        });
    }

    [Test(Description = "5.5.4: \"During reset, the EEPMn bits will be reset to 0b00 unless the EEPROM is busy programming\"; 5.3.7: \"If a reset occurs " +
                        "while a write operation is in progress, the write operation will be completed\": an idle EEPROM loses EEPM = 01 at a reset, a busy " +
                        "one keeps it and EEPE, and the erase completes (SUT = 00: a 14 + 6 CK reset hold)")]
    public void ResetDuringProgramming()
    {
        var idle = ATtinyX4Simulation.ATtiny84();
        idle.SelfProgramming.LowFuse = 0xC2;
        idle.WithAsm("loop: rjmp loop");
        idle.Cpu.WriteData(EECR, 0x10);
        idle.Reset();

        var busy = ATtinyX4Simulation.ATtiny84();
        busy.SelfProgramming.LowFuse = 0xC2;
        busy.WithAsm("loop: rjmp loop");
        busy.Eeprom.Backend.WriteMemory(3, 0x12);
        busy.Cpu.WriteData(EEARL, 3);
        busy.Cpu.WriteData(EECR, 0x10);
        busy.Cpu.WriteData(EECR, 0x14);     // EEMPE
        busy.Cpu.WriteData(EECR, 0x16);     // EEPE: erase only
        busy.Reset();
        var afterReset = busy.Cpu.ReadData(EECR);
        busy.RunCycles(16_000);
        Assert.Multiple(() =>
        {
            Assert.That(idle.Cpu.ReadData(EECR) & 0x30, Is.Zero, "EEPM reset to 00");
            Assert.That(afterReset & 0x32, Is.EqualTo(0x12), "busy: EEPM 01 and EEPE kept");
            Assert.That(busy.Eeprom.Backend.ReadMemory(3), Is.EqualTo(0xFF), "the erase completed");
            Assert.That(busy.Cpu.ReadData(EECR) & EEPE, Is.Zero);
        });
    }

    [Test(Description = "5.5.4 EERIE: \"The EEPROM Ready Interrupt generates a constant interrupt when Non-volatile memory is ready for programming\": " +
                        "none while a write runs, then the handler is entered again and again")]
    public void EepromReadyInterruptIsConstant()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            rjmp main
            .org 0x1C
            rjmp isr            ; EE_RDY, vector 14 (word 0x0E)
        isr:
            inc r20
            reti
        main:
            ldi r16, 0x5A
            out 0x1D, r16
            ldi r16, 0x08
            out 0x1C, r16       ; EERIE
            sbi 0x1C, 2
            sbi 0x1C, 1
            sei
        loop:
            rjmp loop");
        var entries = new List<ulong>();
        sim.Cpu.OnInterruptDispatch += (_, _) => entries.Add(sim.Cpu.Cycles);
        sim.RunInstructions(7);
        var start = sim.Cpu.Cycles;
        sim.RunCycles(27_200 + 1_000);
        Assert.Multiple(() =>
        {
            Assert.That(entries, Is.Not.Empty);
            Assert.That((double)(entries[0] - start), Is.EqualTo(27_200).Within(30), "first entry when the write ends");
            Assert.That(entries.Count, Is.GreaterThan(50), "then constantly");
        });
    }

    [Test(Description = "5.4: \"I/O Registers within the address range 0x00 - 0x1F are directly bit-accessible using the SBI and CBI instructions. In " +
                        "these registers, the value of single bits can be checked by using the SBIS and SBIC instructions\"; 5.4.1 \"The ATtiny24/44/84 " +
                        "contains three General Purpose I/O Registers ... directly bit-accessible using the SBI, CBI, SBIS, and SBIC instructions\": " +
                        "GPIOR0 0x13, GPIOR1 0x14, GPIOR2 0x15")]
    public void GeneralPurposeRegistersAreBitAccessible()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            sbi 0x13, 0
            sbi 0x14, 3
            sbi 0x15, 7
            in r16, 0x13
            in r17, 0x14
            in r18, 0x15
            cbi 0x14, 3
            in r19, 0x14
            sbis 0x13, 0
            ldi r20, 1          ; skipped: bit set
            sbic 0x14, 3
            ldi r21, 1          ; skipped: bit clear
            sbic 0x13, 0
            ldi r22, 1          ; not skipped
            sbis 0x15, 6
            ldi r23, 1          ; not skipped
            break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(new[] { R(sim, 16), R(sim, 17), R(sim, 18), R(sim, 19) }, Is.EqualTo(new byte[] { 0x01, 0x08, 0x80, 0x00 }));
            Assert.That(new[] { R(sim, 20), R(sim, 21), R(sim, 22), R(sim, 23) }, Is.EqualTo(new byte[] { 0, 0, 1, 1 }));
        });
    }
}
