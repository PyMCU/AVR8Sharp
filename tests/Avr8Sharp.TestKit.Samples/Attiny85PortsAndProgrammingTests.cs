using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The ATtiny85 preset against the I/O Ports, Self-Programming the Flash and Memory Programming chapters of its
/// datasheet (Atmel-2586Q, sections 10, 19 and 20): the alternate functions of Table 10-3 that nothing else pins, the
/// temporary page buffer, the page size, and what software reads of the fuses, lock bits and signature.
/// </summary>
[TestFixture]
public class Attiny85PortsAndProgrammingTests
{
    const ushort PINB = 0x36, DDRB = 0x37, PORTB = 0x38, PCMSK = 0x35, GIMSK = 0x5B, GIFR = 0x5A, DIDR0 = 0x34;

    [TestCase(true, TestName = "RSTDISBL_programmed_PCINT5_sees_PB5")]
    [TestCase(false, TestName = "RESET_pin_has_no_digital_input")]
    [Description("10.3.1 PB5: \"PCINT5: Pin Change Interrupt source 5\"; RESET: \"Pullup is activated and output driver and digital input " +
                 "are deactivated when the pin is used as the RESET pin\" (Table 10-4 DIEOE /RSTDISBL + ..., DIEOV 0 there)")]
    public void Pcint5_On_Pb5(bool rstdisbl)
    {
        var sim = new ATtiny85Simulation();
        if (rstdisbl) sim.SelfProgramming.HighFuse = 0x5F;
        sim.Cpu.WriteData(PCMSK, 0x20);
        sim.Cpu.WriteData(GIMSK, 0x20);
        sim.PortB.SetPinValue(5, false);
        sim.RunCycles(10);
        sim.Cpu.WriteData(GIFR, 0x20);
        sim.PortB.SetPinValue(5, true);
        sim.RunCycles(10);
        Assert.That(sim.Cpu.ReadData(GIFR) & 0x20, Is.EqualTo(rstdisbl ? 0x20 : 0));
    }

    [Test]
    [Description("10.3.1 PB3 XTAL1/CLKI: \"Used for all chip clock sources except internal calibrateble RC oscillator\"; PB4 XTAL2: \"When " +
                 "using internal calibratable RC Oscillator or External clock as a Chip clock sources, PB4 serves as an ordinary I/O pin\": " +
                 "with CKSEL = 0000 PB3 is taken and PB4 is a port pin. Table 10-4 gives PB3 no override for CLKI: its driver is " +
                 "taken by the text, its digital input and its pull-up (PORTB3) stay, so PINB3 reads the pulled-up pin")]
    public void External_Clock_Takes_Pb3_Only()
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.LowFuse = 0xE0;
        sim.Cpu.WriteData(DDRB, 0x18);
        sim.Cpu.WriteData(PORTB, 0x18);
        sim.RunCycles(4);
        Assert.That(sim.Cpu.ReadData(PINB) & 0x18, Is.EqualTo(0x18));
        Assert.That(sim.PortB.GetPinState(3), Is.EqualTo(AVR8Sharp.Core.Peripherals.PinState.InputPullup), "PB3 is not driven");
    }

    [Test]
    [Description("10.3.1 PB2: \"T0: Timer/Counter0 counter source\" (TCCR0B CS0 = 111, rising edge on T0)")]
    public void T0_On_Pb2_Clocks_Timer0()
    {
        var sim = new ATtiny85Simulation();
        sim.PortB.SetPinValue(2, false);
        sim.RunCycles(10);
        sim.Cpu.WriteData(0x53, 0x07);
        sim.RunCycles(10);
        for (var i = 0; i < 5; i++)
        {
            sim.PortB.SetPinValue(2, true);
            sim.RunCycles(10);
            sim.PortB.SetPinValue(2, false);
            sim.RunCycles(10);
        }
        Assert.That(sim.Cpu.ReadData(0x52), Is.EqualTo(5));
    }

    [Test]
    [Description("10.3.1 PB0: \"DI: Data Input in USI Three-wire mode. USI Three-wire mode does not override normal port functions\": " +
                 "PB0 as an output follows PORTB0 in three-wire mode")]
    public void Three_Wire_Mode_Leaves_Pb0_To_The_Port()
    {
        var sim = new ATtiny85Simulation();
        sim.Cpu.WriteData(0x2D, 0x10);      // USIWM1:0 = 01
        sim.Cpu.WriteData(DDRB, 0x01);
        sim.Cpu.WriteData(PORTB, 0x01);
        sim.RunCycles(4);
        var high = sim.Cpu.ReadData(PINB) & 1;
        sim.Cpu.WriteData(PORTB, 0x00);
        sim.RunCycles(4);
        Assert.That((high, sim.Cpu.ReadData(PINB) & 1), Is.EqualTo((1, 0)));
    }

    [TestCase(false, 0, TestName = "AIN1D_disables_the_input")]
    [TestCase(true, 2, TestName = "PCINT1_enabled_keeps_the_input")]
    [Description("17.13.5 DIDR0 AIN1D: \"the digital input buffer on the AIN1 pin is disabled. The corresponding PIN Register bit will always " +
                 "read zero when this bit is set\"; Table 10-5 PB1 DIEOE = PCINT1 • PCIE + AIN1D: the pin change interrupt keeps the " +
                 "input (docs/peripherals/index.md, Open-drain lines, PUD and DIDR)")]
    public void Ain1d_On_Pb1(bool pinChange, int expected)
    {
        var sim = new ATtiny85Simulation();
        if (pinChange)
        {
            sim.Cpu.WriteData(PCMSK, 0x02);
            sim.Cpu.WriteData(GIMSK, 0x20);
        }
        sim.Cpu.WriteData(DIDR0, 0x02);
        sim.PortB.SetPinValue(1, true);
        sim.RunCycles(4);
        Assert.That(sim.Cpu.ReadData(PINB) & 2, Is.EqualTo(expected));
    }

    [Test]
    [Description("10.1: \"Using the I/O port as General Digital I/O\" for the other pins while one has an alternate function: OC0A " +
                 "toggles PB0 while PB3 follows PORTB3")]
    public void Alternate_Function_Leaves_The_Other_Pins_As_Io()
    {
        var sim = new ATtiny85Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(DDRB, 0x09);
        cpu.WriteData(0x49, 9);             // OCR0A
        cpu.WriteData(0x4A, 0x42);          // COM0A = 01 toggle, CTC
        cpu.WriteData(0x53, 0x01);
        var pb0 = new HashSet<int>();
        for (var i = 0; i < 10; i++)
        {
            cpu.WriteData(PORTB, (byte)((i & 1) << 3));
            sim.RunCycles(7);
            pb0.Add(cpu.ReadData(PINB) & 1);
            Assert.That(cpu.ReadData(PINB) & 8, Is.EqualTo((i & 1) << 3), $"PB3 step {i}");
        }
        Assert.That(pb0, Is.EquivalentTo(new[] { 0, 1 }), "PB0 toggles");
    }

    // SELFPRGEN programmed; the program erases and writes page 1 (words 0x20 to 0x3F, Z = 0x0040)
    private static ATtiny85Simulation Programmer(string body)
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.ExtendedFuse = 0xFE;
        sim.WithAsm(body + @"
            break
        load:               ; R1:R0 to the buffer at Z
            ldi r16, 0x01
            out 0x37, r16
            spm
            ret
        erase:
            ldi r30, 0x40
            ldi r31, 0x00
            ldi r16, 0x03
            out 0x37, r16
            spm
            ret
        write:
            ldi r30, 0x40
            ldi r31, 0x00
            ldi r16, 0x05
            out 0x37, r16
            spm
            ret
        ctpb:
            ldi r16, 0x11
            out 0x37, r16
            spm
            ret");
        return sim;
    }

    private const string LoadWord = @"
            ldi r30, 0x42
            ldi r31, 0x00
            ldi r16, 0x34
            mov r0, r16
            ldi r16, 0x12
            mov r1, r16
            rcall load";

    [Test]
    [Description("19.2: the buffer loaded by SPM is written by a page write (control for the cases that follow)")]
    public void Loaded_Word_Is_Written()
    {
        var sim = Programmer(LoadWord + "\nrcall erase\nrcall write");
        sim.RunToBreak(1_000_000);
        Assert.That(sim.Cpu.ProgramMemory[0x21], Is.EqualTo(0x1234));
    }

    [Test]
    [Description("19.2: \"The temporary buffer will auto-erase after a Page Write operation\"")]
    public void Buffer_Is_Erased_By_A_Page_Write()
    {
        var sim = Programmer(LoadWord + "\nrcall erase\nrcall write\nrcall erase\nrcall write");
        sim.RunToBreak(1_000_000);
        Assert.That(sim.Cpu.ProgramMemory[0x21], Is.EqualTo(0xFFFF));
    }

    [Test]
    [Description("19.2: \"The temporary buffer will auto-erase ... by writing the CTPB bit in SPMCSR\"")]
    public void Buffer_Is_Erased_By_Ctpb()
    {
        var sim = Programmer(LoadWord + "\nrcall ctpb\nrcall erase\nrcall write");
        sim.RunToBreak(1_000_000);
        Assert.That(sim.Cpu.ProgramMemory[0x21], Is.EqualTo(0xFFFF));
    }

    [Test]
    [Description("19.2: the buffer \"is also erased after a system reset\": loaded before an external reset, written after it")]
    public void Buffer_Is_Erased_By_A_Reset()
    {
        var sim = Programmer(@"
            lds r17, 0x100
            cpi r17, 0xA5
            breq second
            ldi r17, 0xA5
            sts 0x100, r17" + LoadWord + @"
            break
        second:
            rcall erase
            rcall write");
        sim.RunToBreak(1_000_000);
        sim.Reset();
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(0x100), Is.EqualTo(0xA5), "SRAM kept through the reset");
            Assert.That(sim.Cpu.ProgramMemory[0x21], Is.EqualTo(0xFFFF));
        });
    }

    [Test]
    [Description("Table 20-8: ATtiny85 page size 32 words, PCWORD PC[4:0], PCPAGE PC[11:5]: a page erase at Z = 0x0040 erases words " +
                 "0x20 to 0x3F only")]
    public void Page_Is_Thirty_Two_Words()
    {
        var sim = Programmer("rcall erase");
        for (var w = 0x1F; w <= 0x40; w++) sim.Cpu.ProgramMemory[w] = 0x5555;
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ProgramMemory[0x1F], Is.EqualTo(0x5555));
            for (var w = 0x20; w <= 0x3F; w++) Assert.That(sim.Cpu.ProgramMemory[w], Is.EqualTo(0xFFFF), $"word 0x{w:X2}");
            Assert.That(sim.Cpu.ProgramMemory[0x40], Is.EqualTo(0x5555));
        });
    }

    [Test]
    [Description("19.5: \"an EEPROM write operation will block all software programming to Flash\": a page erase issued while EEPE is " +
                 "set leaves the page")]
    public void Eeprom_Write_Blocks_Spm()
    {
        var sim = Programmer(@"
            sbi 0x1c, 2
            sbi 0x1c, 1
            rcall erase
            in r20, 0x37");
        sim.Cpu.ProgramMemory[0x20] = 0x5555;
        sim.RunToBreak(1_000_000);
        Assert.That((sim.Cpu.ProgramMemory[0x20], sim.Cpu.ReadData(20)), Is.EqualTo(((ushort)0x5555, (byte)0)));
    }

    [Test]
    [Description("19.6.1-19.6.3, Tables 20-1, 20-3 to 20-7: LPM after RFLB|SELFPRGEN reads the low fuse at Z = 0, the lock bits at 1, the " +
                 "extended fuse at 2 and the high fuse at 3; after RSIG|SELFPRGEN the signature 1E 93 0B at Z = 0, 2, 4 and the calibration " +
                 "bytes at 1 and 3. Defaults: lock 0xFF, extended 0xFF, high 0xDF; low 0xE2 on the preset (CKDIV8 unprogrammed)")]
    public void Software_Reads_Fuses_Lock_Bits_And_Signature()
    {
        var reads = string.Join("\n", Enumerable.Range(0, 4).Select(z => $"ldi r30, {z}\nldi r16, 0x09\nout 0x37, r16\nlpm r{20 + z}, Z"))
                    + "\n" + string.Join("\n", Enumerable.Range(0, 5).Select(z => $"ldi r30, {z}\nldi r16, 0x21\nout 0x37, r16\nlpm r{2 + z}, Z"));
        var sim = new ATtiny85Simulation();
        sim.WithAsm("clr r31\n" + reads + "\nbreak");
        sim.RunToBreak();
        var fuses = Enumerable.Range(20, 4).Select(r => sim.Cpu.ReadData((ushort)r)).ToArray();
        var signature = Enumerable.Range(2, 5).Select(r => sim.Cpu.ReadData((ushort)r)).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(fuses, Is.EqualTo(new byte[] { 0xE2, 0xFF, 0xFF, 0xDF }));
            Assert.That(new[] { signature[0], signature[2], signature[4] }, Is.EqualTo(new byte[] { 0x1E, 0x93, 0x0B }));
            Assert.That(signature[1], Is.EqualTo(sim.Cpu.ReadData(0x51)), "8 MHz calibration byte, loaded into OSCCAL");
        });
    }

    [Test]
    [Description("19.1 \"The CPU is halted during the Page Erase operation\"; 19.9.1 SPMEN \"will remain high until the operation is completed\" " +
                 "and Table 19-1 3.7 to 4.5 ms: the instruction after SPM runs some 4 ms later and reads SPMEN clear")]
    public void Page_Erase_Halts_The_Cpu_Until_Spmen_Clears()
    {
        var sim = Programmer("rcall erase\nin r20, 0x37");
        sim.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(20), Is.Zero);
            Assert.That(sim.Cpu.Cycles, Is.InRange(8_000_000UL * 37 / 10_000, 8_000_000UL * 45 / 10_000 + 100));
        });
    }

    [Test]
    [Description("5.3.1 the EEPROM registers in the I/O space (EEARH 0x1F, EEARL 0x1E, EEDR 0x1D, EECR 0x1C); 5.5.4 EEPE: \"When EEPE has " +
                 "been set, the CPU is halted for two cycles before the next instruction is executed\"; EERE: \"the CPU is halted for four " +
                 "cycles\"; 5.1/5.3 512 bytes: address 0x1FF holds what was written")]
    public void Eeprom_Write_And_Read_Through_The_Io_Registers()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(@"
            ldi r16, 0x01
            out 0x1f, r16
            ldi r16, 0xFF
            out 0x1e, r16
            ldi r16, 0x5A
            out 0x1d, r16
            sbi 0x1c, 2
            sbi 0x1c, 1
            nop
        wait:
            sbic 0x1c, 1
            rjmp wait
            out 0x1d, r1
            sbi 0x1c, 0
            nop
            in r20, 0x1d
            break");
        sim.RunInstructions(7);
        var before = sim.Cpu.Cycles;
        sim.RunInstructions(1);             // sbi EEPE
        var write = sim.Cpu.Cycles - before;
        sim.RunUntil(s => s.Cpu.ProgramMemory[s.Cpu.Pc] == 0x9AE0, 1_000_000);   // sbi 0x1c, 0
        before = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        var read = sim.Cpu.Cycles - before;
        sim.RunToBreak();
        Assert.That((write, read, sim.Cpu.ReadData(20)), Is.EqualTo((2UL + 2, 2UL + 4, (byte)0x5A)));
    }
}
