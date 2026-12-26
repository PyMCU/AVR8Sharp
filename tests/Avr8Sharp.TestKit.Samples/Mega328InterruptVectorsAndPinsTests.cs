using AVR8Sharp.Core.Peripherals;
using AVR8Sharp.Core.Utils;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) chapters 12 to 14: the statements of the reset and interrupt vectors, the external
/// interrupt registers and the ports that no other test pinned, and the edges of the PB3 value override (Table 14-5).
/// </summary>
[TestFixture]
public class Mega328InterruptVectorsAndPinsTests
{
    private const int PINB = 0x23, DDRB = 0x24, PORTB = 0x25, PINC = 0x26, DDRC = 0x27, PORTC = 0x28;
    private const int PIND = 0x29, DDRD = 0x2A, PORTD = 0x2B;
    private const int PCIFR = 0x3B, EIFR = 0x3C, EIMSK = 0x3D, SPCR = 0x4C, SPDR = 0x4E, MCUSR = 0x54, MCUCR = 0x55;
    private const int PRR = 0x64, PCICR = 0x68, EICRA = 0x69, PCMSK0 = 0x6B, PCMSK1 = 0x6C, PCMSK2 = 0x6D;
    private const int TCCR2A = 0xB0, TCCR2B = 0xB1;

    private static ArduinoUnoSimulation Uno(int highFuse = 0xDF)
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = 0xE2;
        uno.SelfProgramming.HighFuse = (byte)highFuse;
        uno.Reset();
        return uno;
    }

    private static void W(ArduinoUnoSimulation uno, int address, int value) => uno.Cpu.WriteData((ushort)address, (byte)value);

    [Test(Description = "Table 12-6 vector 1: RESET at 0x0000 for \"External Pin, Power-on Reset, Brown-out Reset and Watchdog System Reset\" (BOOTRST unprogrammed)")]
    public void EveryResetSourceStartsAtZero()
    {
        var uno = Uno();
        // At 0: a watchdog reset breaks; otherwise the watchdog is armed for a system reset in 16 ms
        uno.WithAsm(@"
            in r20, 0x34
            sbrc r20, 3
            break
            ldi r16, 0x18
            sts 0x60, r16
            ldi r16, 0x08
            sts 0x60, r16
        loop:
            rjmp loop");
        Assert.That(uno.Cpu.Pc, Is.Zero, "power-on (construction) and the reset of Uno()");
        uno.RunCycles(100);
        uno.Reset();
        Assert.That(uno.Cpu.Pc, Is.Zero, "external reset");
        uno.RunCycles(100);
        uno.Watchdog.BrownOutReset();
        uno.Cpu.SleepLimit = ulong.MaxValue; uno.Cpu.SleepLimit = 0;
        Assert.That(uno.Cpu.Pc, Is.Zero, "brown-out reset");
        uno.RunToBreak(2_000_000);
        Assert.That((uno.Cpu.Pc, uno.Data[20] & 0x08), Is.EqualTo((2u, 0x08)), "watchdog system reset: the code at 0 runs, WDRF set");
    }

    [Test(Description = "12.4: \"If the program never enables an interrupt source, the Interrupt Vectors are not used, and regular program code can be placed at these locations\"")]
    public void CodeRunsThroughTheVectorTable()
    {
        var uno = Uno();
        uno.WithAsm(string.Join("\n", Enumerable.Repeat("inc r20", 0x40)) + "\nbreak");
        uno.RunToBreak();
        Assert.That((uno.Cpu.Pc, uno.Data[20]), Is.EqualTo((0x40u, (byte)0x40)));
    }

    // Assembles a snippet (whose .org counts bytes) and places it at a word address of the flash
    private static void Load(ArduinoUnoSimulation uno, int wordAddress, string source)
    {
        var bytes = new AvrAssembler().Assemble(source);
        for (var i = 0; i + 1 < bytes.Length; i += 2)
            uno.Cpu.ProgramMemory[wordAddress + i / 2] = (ushort)(bytes[i] | bytes[i + 1] << 8);
    }

    [TestCase(false, 1, Description = "Table 12-7 row 3: BOOTRST 0, IVSEL 0: reset at the Boot Reset Address, vectors at 0x002")]
    [TestCase(true, 2, Description = "Table 12-7 row 4: BOOTRST 0, IVSEL 1: reset at the Boot Reset Address, vectors at Boot Reset Address + 0x0002")]
    public void BootResetWithEitherVectorPlacement(bool ivsel, int handler)
    {
        // High fuse 0xDE: BOOTSZ 11 (256 words, Boot Reset Address 0x3F00, Table 27-13), BOOTRST programmed
        var uno = Uno(0xDE);
        Load(uno, 0, ".org 0x0004\nldi r21, 1\nbreak");
        Load(uno, 0x3F00, @"
            rjmp main
        .org 0x0004
            ldi r21, 2
            break
        .org 0x0040
        main:
            " + (ivsel ? "ldi r16, 1\nout 0x35, r16\nldi r16, 2\nout 0x35, r16" : "nop") + @"
            ldi r16, 0x03
            sts 0x69, r16
            ldi r16, 0x01
            out 0x1D, r16
            sei
        wait:
            rjmp wait");
        uno.Reset();
        Assert.That(uno.Cpu.Pc, Is.EqualTo(0x3F00u), "reset address");
        uno.RunCycles(50);
        uno.PortD.SetPinValue(2, true);
        uno.RunToBreak();
        Assert.That(uno.Data[21], Is.EqualTo(handler), "INT0 vector served");
    }

    [Test(Description = "12.5.1: \"Within four cycles, write the desired value to IVSEL\": OUT IVCE, three NOPs, OUT IVSEL in the fourth cycle is taken (the project's reading of the timed sequences)")]
    public void IvselInTheFourthCycleIsTaken()
    {
        var uno = Uno();
        uno.WithAsm("ldi r16, 1\nldi r17, 2\nout 0x35, r16\nnop\nnop\nnop\nout 0x35, r17\nin r20, 0x35\nbreak");
        uno.RunToBreak();
        Assert.That(uno.Data[20], Is.EqualTo(0x02));
    }

    private static readonly (int Address, string Name, int Reserved)[] ReservedRows =
    [
        (EICRA, "EICRA bits 7:4 (13.2.1)", 0xF0),
        (EIMSK, "EIMSK bits 7:2 (13.2.2)", 0xFC),
        (EIFR, "EIFR bits 7:2 (13.2.3)", 0xFC),
        (PCICR, "PCICR bits 7:3 (13.2.4)", 0xF8),
        (PCIFR, "PCIFR bits 7:3 (13.2.5)", 0xF8),
        (PCMSK1, "PCMSK1 bit 7 (13.2.7)", 0x80),
        (MCUCR, "MCUCR bits 7, 3, 2 (12.5.1, 14.4.1)", 0x8C),
        (PORTC, "PORTC bit 7 (14.4.5)", 0x80),
        (DDRC, "DDRC bit 7 (14.4.6)", 0x80),
    ];

    [Test(Description = "12.5.1, 13.2.1 to 13.2.7, 14.4.5 to 14.4.7: the bits marked \"–\", R, \"will always read as zero\", by OUT/STS of 0xFF and IN/LDS back")]
    public void ReservedBitsReadZero()
    {
        var uno = Uno();
        var asm = string.Join("\n", ReservedRows.Select((r, i) => $"ldi r31, 0xFF\nsts 0x{r.Address:X2}, r31\nlds r{i}, 0x{r.Address:X2}"));
        uno.WithAsm(asm + "\nlds r20, 0x26\nbreak");
        uno.PortC.SetPinValue(7, true);
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            for (var i = 0; i < ReservedRows.Length; i++)
                Assert.That(uno.Data[i] & ReservedRows[i].Reserved, Is.Zero, ReservedRows[i].Name);
            Assert.That(uno.Data[20] & 0x80, Is.Zero, "PINC bit 7 (14.4.7) with a host level on it");
        });
    }

    [Test(Description = "13.2.1 to 13.2.8, 14.4.2 to 14.4.9: initial value 0 of EICRA, EIMSK, EIFR, PCICR, PCIFR, PCMSK2:0, PORTB/C/D and DDRB/C/D, after a reset that follows other values")]
    public void InitialValuesAfterReset()
    {
        var uno = Uno();
        int[] registers = [EICRA, EIMSK, PCICR, PCMSK0, PCMSK1, PCMSK2, PORTB, DDRB, PORTC, DDRC, PORTD, DDRD];
        foreach (var r in registers) W(uno, r, 0x55);
        uno.PortD.SetPinValue(2, true);   // INT0 rising edge sets INTF0 (EICRA 01: any change)
        uno.RunCycles(5);
        Assert.That(uno.Data[EIFR] | uno.Data[PCIFR], Is.Not.Zero, "flags set before the reset");
        uno.Reset();
        Assert.Multiple(() =>
        {
            foreach (var r in registers.Append(EIFR).Append(PCIFR))
                Assert.That(uno.Data[r], Is.Zero, $"0x{r:X2}");
        });
    }

    [TestCase(0, Description = "Table 13-1 ISC11:10 = 00: \"The low level of INT1 generates an interrupt request\"")]
    [TestCase(1, Description = "Table 13-1 ISC11:10 = 01: \"Any logical change on INT1 generates an interrupt request\"")]
    [TestCase(2, Description = "Table 13-1 ISC11:10 = 10: \"The falling edge of INT1 generates an interrupt request\"")]
    [TestCase(3, Description = "Table 13-1 ISC11:10 = 11: \"The rising edge of INT1 generates an interrupt request\"")]
    public void Int1SenseControl(int isc)
    {
        var uno = Uno();
        // INT1 vector 0x0004 counts in r21 and returns; main enables INT1 with the given sense and I
        uno.WithAsm(@"
            rjmp main
        .org 0x0008
            inc r21
            sbis 0x09, 3
            break
            reti
        .org 0x0080
        main:
            ldi r16, " + (isc << 2) + @"
            sts 0x69, r16
            ldi r16, 0x02
            out 0x1D, r16
            sei
        wait:
            rjmp wait");
        uno.PortD.SetPinValue(3, true);
        uno.RunCycles(40);
        var afterHigh = uno.Data[21];
        uno.PortD.SetPinValue(3, false);
        uno.RunCycles(40);
        var afterFall = uno.Data[21];
        if (isc != 0) uno.PortD.SetPinValue(3, true);
        uno.RunCycles(40);
        var afterRise = uno.Data[21];
        switch (isc)
        {
            case 0:
                // Served again and again while low: the handler breaks with the pin low
                Assert.That(afterHigh, Is.Zero, "high: no request");
                Assert.That(afterFall, Is.GreaterThan(1), "low: requested again after each RETI while it lasts");
                Assert.That(uno.Data[EIFR] & 2, Is.Zero, "INTF1 reads 0 in level mode");
                break;
            case 1:
                Assert.That((afterFall - afterHigh, afterRise - afterFall), Is.EqualTo((1, 1)), "both edges");
                break;
            case 2:
                Assert.That((afterFall - afterHigh, afterRise - afterFall), Is.EqualTo((1, 0)), "falling only");
                break;
            default:
                Assert.That((afterFall - afterHigh, afterRise - afterFall), Is.EqualTo((0, 1)), "rising only");
                break;
        }
    }

    [Test(Description = "13.2.2/13.2.3: INT1 set with I: \"The corresponding interrupt of External Interrupt Request 1 is executed from the INT1 Interrupt Vector\", and INTF1 \"is cleared when the interrupt routine is executed\"")]
    public void Int1RunsFromItsVectorAndClearsItsFlag()
    {
        var uno = Uno();
        uno.WithAsm(@"
            rjmp main
        .org 0x0008
            in r21, 0x1C
            break
        .org 0x0080
        main:
            ldi r16, 0x0C
            sts 0x69, r16
            ldi r16, 0x02
            out 0x1D, r16
            sei
        wait:
            rjmp wait");
        uno.RunCycles(30);
        uno.PortD.SetPinValue(3, true);
        uno.RunToBreak();
        Assert.That((uno.Cpu.Pc, uno.Data[21] & 2), Is.EqualTo((5u, 0)), "at the INT1 vector, INTF1 already cleared");
    }

    [Test(Description = "13.2.1: \"If low level interrupt is selected, the low level must be held until the completion of the currently executing instruction to generate an interrupt\"")]
    public void LowLevelMustLastToTheEndOfTheInstruction()
    {
        var uno = Uno();
        uno.WithAsm(@"
            rjmp main
        .org 0x0004
            ldi r21, 1
            break
        .org 0x0080
        main:
            ldi r16, 0x01
            out 0x1D, r16
            sei
        wait:
            rjmp wait");
        uno.PortD.SetPinValue(2, true);
        uno.RunCycles(30);
        uno.PortD.SetPinValue(2, false);
        uno.PortD.SetPinValue(2, true);   // gone before any instruction completes
        uno.RunCycles(30);
        Assert.That(uno.Data[21], Is.Zero, "a level that did not last: no interrupt");
        uno.PortD.SetPinValue(2, false);
        uno.RunToBreak();
        Assert.That(uno.Data[21], Is.EqualTo(1), "a level that lasts: INT0 served");
    }

    [Test(Description = "13.2.1: \"If edge or toggle interrupt is selected, pulses that last longer than one clock period will generate an interrupt\": a two-cycle low pulse on INT0, falling edge")]
    public void TwoCyclePulseGeneratesAnInterrupt()
    {
        var uno = Uno();
        W(uno, EICRA, 0x02);
        uno.PortD.SetPinValue(2, true);
        uno.RunCycles(10);
        var at = uno.Cpu.Cycles + 5;
        uno.PortD.SetPinValue(2, false, at);
        uno.PortD.SetPinValue(2, true, at + 2);
        uno.RunCycles(20);
        Assert.That(uno.Data[EIFR] & 1, Is.EqualTo(1));
    }

    [Test(Description = "14.1: \"the Pull-up Disable – PUD bit in MCUCR disables the pull-up function for all pins in all ports when set\"")]
    public void PudDisablesThePullUpsOfEveryPort()
    {
        var uno = Uno(0x5F);
        W(uno, PORTB, 0xFF); W(uno, PORTC, 0x7F); W(uno, PORTD, 0xFF);
        uno.RunCycles(3);
        Assert.That((uno.Data[PINB], uno.Data[PINC], uno.Data[PIND]), Is.EqualTo(((byte)0xFF, (byte)0x7F, (byte)0xFF)), "pull-ups on");
        W(uno, MCUCR, 0x10);
        uno.RunCycles(3);
        Assert.That((uno.Data[PINB], uno.Data[PINC], uno.Data[PIND]), Is.EqualTo(((byte)0, (byte)0, (byte)0)), "PUD: all off");
    }

    [Test(Description = "14.1: \"The Port Input Pins I/O location is read only\": a write of 0 changes neither PINx nor PORTx, and PINx reads the pins")]
    public void PinRegisterIsReadOnly()
    {
        var uno = Uno();
        uno.PortB.SetPinValue(0, true);
        uno.RunCycles(3);
        W(uno, PINB, 0x00);
        uno.RunCycles(3);
        Assert.That((uno.Data[PINB], uno.Data[PORTB]), Is.EqualTo(((byte)0x01, (byte)0)));
    }

    // Table 14-5 PB3, the finding of the previous audit fixed by 63fce5b: its edges

    private static ArduinoUnoSimulation Pb3MosiLowOc2aHigh()
    {
        var uno = Uno();
        uno.PortB.AddListener((_, _) => { });
        W(uno, DDRB, 0x2C);
        W(uno, SPCR, 0x50);
        W(uno, SPDR, 0x00);
        uno.RunCycles(40);
        W(uno, TCCR2A, 0xC0);
        W(uno, TCCR2B, 0x80);
        uno.RunCycles(3);
        Assert.That(uno.PortB.GetPinState(3), Is.EqualTo(PinState.High), "MOSI 0 + OC2A 1");
        return uno;
    }

    [Test(Description = "Table 14-5 PB3 \"PVOV = SPI MSTR OUTPUT + OC2A\" across a reset: both sources go, PB3 is the port's (DDB3, PORTB3)")]
    public void Pb3OverrideClearedByReset()
    {
        var uno = Pb3MosiLowOc2aHigh();
        uno.Reset();
        W(uno, DDRB, 0x08);
        uno.RunCycles(3);
        Assert.That(uno.PortB.GetPinState(3), Is.EqualTo(PinState.Low), "PORTB3 0 after the reset");
    }

    [Test(Description = "Table 14-5 PB3 with PRTIM2 (10.11.3, \"the module's state is frozen\"): OC2A keeps its level and its part of the OR")]
    public void Pb3KeepsTheFrozenOc2a()
    {
        var uno = Pb3MosiLowOc2aHigh();
        W(uno, PRR, 0x40);
        uno.RunCycles(3);
        Assert.That(uno.PortB.GetPinState(3), Is.EqualTo(PinState.High));
    }

    [Test(Description = "Table 14-5 PB3 with PRSPI: the SPI frozen, its MOSI level stays in the OR; OC2A then cleared leaves MOSI alone")]
    public void Pb3KeepsTheFrozenMosi()
    {
        var uno = Pb3MosiLowOc2aHigh();
        W(uno, PRR, 0x04);
        W(uno, TCCR2A, 0x80);
        W(uno, TCCR2B, 0x80);
        uno.RunCycles(3);
        Assert.That(uno.PortB.GetPinState(3), Is.EqualTo(PinState.Low), "MOSI 0 (frozen) + OC2A 0");
    }

    [Test(Description = "Table 14-5 PB3 in idle sleep: the OR holds while the CPU sleeps")]
    public void Pb3OrHoldsInIdle()
    {
        var uno = Pb3MosiLowOc2aHigh();
        uno.Cpu.Pc = 0;
        uno.WithAsm("ldi r16, 0x01\nout 0x33, r16\nloop: sleep\nrjmp loop");
        uno.RunCycles(20);
        Assert.That((uno.Cpu.IsSleeping, uno.PortB.GetPinState(3)), Is.EqualTo((true, PinState.High)));
    }

    // Choices where the tables of chapter 14 disagree with the text or with themselves

    private static int PowerDownPulse(ArduinoUnoSimulation uno, GpioPort port, int n)
    {
        port.SetPinValue((byte)n, false);
        uno.Cpu.Pc = 0;
        uno.WithAsm("ldi r16, 0x05\nout 0x33, r16\nloop: sleep\nrjmp loop");
        uno.RunCycles(20);
        Assert.That(uno.Cpu.IsSleeping, Is.True);
        W(uno, PCIFR, 7);
        port.SetPinValue((byte)n, true);
        uno.RunCycles(10);
        return uno.Data[PCIFR];
    }

    [Test(Description = "Table 14-11 PD2 prints DIEOE = INT0 ENABLE + PCINT18 • PCIE1; 13.2.4 and 13.2.6 give PCINT18 to PCIE2. The emulator follows 13.2: PCIE1 leaves PD2 clamped in power-down, PCIE2 keeps it")]
    public void Pd2InputFollowsPcie2NotPcie1()
    {
        var one = Uno(); W(one, PCMSK2, 0x04); W(one, PCICR, 0x02);
        Assert.That(PowerDownPulse(one, one.PortD, 2) & 4, Is.Zero, "PCIE1");
        var two = Uno(); W(two, PCMSK2, 0x04); W(two, PCICR, 0x04);
        Assert.That(PowerDownPulse(two, two.PortD, 2) & 4, Is.EqualTo(4), "PCIE2");
    }

    [Test(Description = "Table 14-7 PC6: DIEOE = RSTDISBL + PCINT14 • PCIE1, DIEOV = RSTDISBL read against 14.3.2 (\"the pin can not be used as an I/O pin\", \"PINC6 will all read 0\"): the emulator follows 14.3.2, the RESET pin feeds no PCINT14, and an I/O PC6 does")]
    public void Pc6FeedsPcint14OnlyAsAnIoPin()
    {
        foreach (var (fuse, flag) in new[] { (0xDF, 0), (0x5F, 2) })
        {
            var uno = Uno(fuse);
            W(uno, PCMSK1, 0x40);
            W(uno, PCICR, 0x02);
            uno.PortC.SetPinValue(6, true);
            uno.RunCycles(5);
            Assert.That((uno.Data[PCIFR] & 2, uno.Data[PINC] & 0x40), Is.EqualTo((flag, flag == 0 ? 0 : 0x40)), $"high fuse 0x{fuse:X2}");
        }
    }
}
