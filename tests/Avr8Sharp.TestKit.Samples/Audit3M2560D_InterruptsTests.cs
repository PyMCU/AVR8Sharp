using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (Atmel-2549Q) chapters 14 (Interrupts) and 15 (External Interrupts) on the Mega preset: the vector
/// table, IVSEL and IVCE, INT7:0 and PCINT23:0. <c>.org</c> takes byte addresses, so a vector at word W sits at
/// byte 2*W.
/// </summary>
[TestFixture]
public class Audit3M2560D_InterruptsTests
{
    // main at byte 0x200, past the 57 two-word vectors; the handler sits at the vector under test
    private static string Program(string main, int vectorWord, string handler = "ldi r24, 0xA5\nbreak") => $@"
            jmp main
            .org {vectorWord * 2}
            {handler}
            .org 0x200
        main:
            ldi r16, 0x21
            out 0x3E, r16
            ldi r16, 0xFF
            out 0x3D, r16
            {main}
        ";

    // The assembler takes no .org this high: code in the boot section is written word by word
    private static void Poke(ArduinoMegaSimulation mega, int word, params ushort[] code)
    {
        for (var i = 0; i < code.Length; i++) mega.Cpu.SetProgramWord(word + i, code[i]);
    }

    private const ushort JmpMain0 = 0x940C, JmpMain1 = 0x0100, LdiR24A5 = 0xEA85, Break = 0x9598, IncR21 = 0x9553, Reti = 0x9518;

    private static GpioPort IntPort(ArduinoMegaSimulation mega, int n) => n < 4 ? mega.PortD : mega.PortE;

    [Test(Description = "14.1 Table 14-1: vectors 13 to 57 (WDT to USART3 TX) at the program addresses $0018 to $0070 of the table, " +
                        "two words apart")]
    public void VectorTableFromWdtToUsart3()
    {
        Assert.Multiple(() =>
        {
            Assert.That(WatchdogPeripheral.Mega2560WatchdogConfig.WatchdogInterrupt, Is.EqualTo(0x18), "WDT");
            var t2 = TimerPeripheral.Mega2560Timer2Config;
            Assert.That((t2.ComparatorAInterrupt, t2.ComparatorBInterrupt, t2.OverflowInterrupt), Is.EqualTo((0x1A, 0x1C, 0x1E)), "TIMER2");
            var t1 = TimerPeripheral.Mega2560Timer1Config;
            Assert.That((t1.CaptureInterrupt, t1.ComparatorAInterrupt, t1.ComparatorBInterrupt, t1.ComparatorCInterrupt, t1.OverflowInterrupt),
                Is.EqualTo((0x20, 0x22, 0x24, 0x26, 0x28)), "TIMER1");
            var t0 = TimerPeripheral.Mega2560Timer0Config;
            Assert.That((t0.ComparatorAInterrupt, t0.ComparatorBInterrupt, t0.OverflowInterrupt), Is.EqualTo((0x2A, 0x2C, 0x2E)), "TIMER0");
            Assert.That(SpiPeripheral.Mega2560SpiConfig.SpiInterrupt, Is.EqualTo(0x30), "SPI STC");
            var u0 = UsartPeripheral.Mega2560Usart0Config;
            Assert.That((u0.RxCompleteInterrupt, u0.DataRegisterEmptyInterrupt, u0.TxCompleteInterrupt), Is.EqualTo((0x32, 0x34, 0x36)), "USART0");
            Assert.That(AnalogComparatorPeripheral.Mega2560Config.Interrupt, Is.EqualTo(0x38), "ANALOG COMP");
            Assert.That(AdcPeripheral.Mega2560AdcConfig.AdcInterrupt, Is.EqualTo(0x3A), "ADC");
            Assert.That(EepromPeripheral.Mega2560EepromConfig.EepromReadyInterrupt, Is.EqualTo(0x3C), "EE READY");
            var t3 = TimerPeripheral.Mega2560Timer3Config;
            Assert.That((t3.CaptureInterrupt, t3.ComparatorAInterrupt, t3.ComparatorBInterrupt, t3.ComparatorCInterrupt, t3.OverflowInterrupt),
                Is.EqualTo((0x3E, 0x40, 0x42, 0x44, 0x46)), "TIMER3");
            var u1 = UsartPeripheral.Mega2560Usart1Config;
            Assert.That((u1.RxCompleteInterrupt, u1.DataRegisterEmptyInterrupt, u1.TxCompleteInterrupt), Is.EqualTo((0x48, 0x4A, 0x4C)), "USART1");
            Assert.That(TwiPeripheral.Mega2560TwiConfig.TwiInterrupt, Is.EqualTo(0x4E), "TWI");
            Assert.That(SelfProgrammingPeripheral.Atmega2560Config.SpmReadyInterrupt, Is.EqualTo(0x50), "SPM READY");
            var t4 = TimerPeripheral.Mega2560Timer4Config;
            Assert.That((t4.CaptureInterrupt, t4.ComparatorAInterrupt, t4.ComparatorBInterrupt, t4.ComparatorCInterrupt, t4.OverflowInterrupt),
                Is.EqualTo((0x52, 0x54, 0x56, 0x58, 0x5A)), "TIMER4");
            var t5 = TimerPeripheral.Mega2560Timer5Config;
            Assert.That((t5.CaptureInterrupt, t5.ComparatorAInterrupt, t5.ComparatorBInterrupt, t5.ComparatorCInterrupt, t5.OverflowInterrupt),
                Is.EqualTo((0x5C, 0x5E, 0x60, 0x62, 0x64)), "TIMER5");
            var u2 = UsartPeripheral.Mega2560Usart2Config;
            Assert.That((u2.RxCompleteInterrupt, u2.DataRegisterEmptyInterrupt, u2.TxCompleteInterrupt), Is.EqualTo((0x66, 0x68, 0x6A)), "USART2");
            var u3 = UsartPeripheral.Mega2560Usart3Config;
            Assert.That((u3.RxCompleteInterrupt, u3.DataRegisterEmptyInterrupt, u3.TxCompleteInterrupt), Is.EqualTo((0x6C, 0x6E, 0x70)), "USART3");
        });
    }

    [TestCase(1, TestName = "INT1 rising edge on PD1 vectors to $0004")]
    [TestCase(2, TestName = "INT2 rising edge on PD2 vectors to $0006")]
    [TestCase(3, TestName = "INT3 rising edge on PD3 vectors to $0008")]
    [TestCase(5, TestName = "INT5 rising edge on PE5 vectors to $000C")]
    [TestCase(6, TestName = "INT6 rising edge on PE6 vectors to $000E")]
    public void ExternalInterruptVector(int n)
    {
        // Table 14-1: INTn at $0002 + 2n; Table 15-1/15-3: ISCn1:0 = 11 is the rising edge
        var mega = new ArduinoMegaSimulation();
        var eicr = n < 4 ? 0x69 : 0x6A;
        mega.WithAsm(Program($@"
            ldi r16, {0x03 << (2 * (n % 4))}
            sts {eicr}, r16
            ldi r16, {1 << n}
            out 0x1D, r16
            sei
        loop:
            rjmp loop
        ", 2 + 2 * n));
        IntPort(mega, n).SetPinValue((byte)n, false);
        mega.RunInstructions(50);
        IntPort(mega, n).SetPinValue((byte)n, true);
        mega.RunToBreak();

        Assert.That((mega.Cpu.ReadData(24), mega.Cpu.Pc), Is.EqualTo(((byte)0xA5, (uint)(2 + 2 * n + 1))), "BREAK after the LDI at the vector");
    }

    [Test(Description = "14.1: PCINT1 at $0014; 15: \"Pin change interrupts on PCINT23:0 are detected asynchronously. This implies that " +
                        "these interrupts can be used for waking the part also from sleep modes other than Idle mode\": PE0 wakes power-down")]
    public void Pcint1OnPE0WakesPowerDownToVector0x14()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(@"
            ldi r16, 0x01
            sts 0x6C, r16       ; PCMSK1 = PCINT8 (PE0)
            ldi r16, 0x02
            sts 0x68, r16       ; PCIE1
            ldi r16, 0x05
            out 0x33, r16       ; SMCR: power-down, SE
            sei
            sleep
            ldi r25, 0x5A       ; not reached before the vector
        loop:
            rjmp loop
        ", 0x14));
        mega.RunCycles(200);
        Assert.That(mega.Cpu.IsSleeping, Is.True, "asleep in power-down");
        mega.PortE.SetPinValue(0, true);
        mega.RunCycles(40_000);

        Assert.That(mega.Cpu.ReadData(24), Is.EqualTo(0xA5));
    }

    [Test(Description = "15: \"Low level interrupts and the edge interrupt on INT3:0 are detected asynchronously. This implies that these " +
                        "interrupts can be used for waking the part also from sleep modes other than Idle mode\"; 15.2.1 \"Edges on INT3:0 are " +
                        "registered asynchronously\": an INT1 rising edge wakes power-down and vectors to $0004")]
    public void Int1RisingEdgeWakesPowerDown()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(@"
            ldi r16, 0x0C
            sts 0x69, r16       ; ISC11:10 = rising
            ldi r16, 0x02
            out 0x1D, r16
            ldi r16, 0x05
            out 0x33, r16
            sei
            sleep
        loop:
            rjmp loop
        ", 0x04));
        mega.RunCycles(200);
        Assert.That(mega.Cpu.IsSleeping, Is.True);
        mega.PortD.SetPinValue(1, true);
        mega.RunCycles(40_000);

        Assert.That(mega.Cpu.ReadData(24), Is.EqualTo(0xA5));
    }

    [TestCase(0x08, false, TestName = "INT5 falling edge does not wake power-down: the I/O clock is halted")]
    [TestCase(0x00, true, TestName = "INT5 low level wakes power-down and vectors to $000C")]
    public void Int5FromPowerDown(int eicrb, bool wakes)
    {
        // 15: "The I/O clock is halted in all sleep modes except Idle mode"; 15.2.2: INT7:4 "are sampled before detecting
        // edges"; low level is among the requests that wake from sleep modes other than Idle
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program($@"
            ldi r16, {eicrb}
            sts 0x6A, r16
            ldi r16, 0x20
            out 0x1D, r16
            ldi r16, 0x05
            out 0x33, r16
            sei
            sleep
        loop:
            rjmp loop
        ", 0x0C));
        mega.PortE.SetPinValue(5, true);
        mega.RunCycles(200);
        Assert.That(mega.Cpu.IsSleeping, Is.True);
        mega.PortE.SetPinValue(5, false);
        mega.RunCycles(40_000);

        Assert.That(mega.Cpu.ReadData(24), wakes ? Is.EqualTo(0xA5) : Is.Zero);
    }

    [Test(Description = "14.1: the lower vector address has the higher priority, and each vector is two words (a JMP): INT0 ($0002) is " +
                        "served before PCINT0 ($0012) when both are pending")]
    public void LowerVectorServedFirst()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            jmp main
            .org 0x04
            jmp int0h
            .org 0x24
            jmp pc0h
            .org 0x200
        main:
            ldi r16, 0x21
            out 0x3E, r16
            ldi r16, 0xFF
            out 0x3D, r16
            ldi r16, 0x03
            sts 0x69, r16       ; INT0 rising
            ldi r16, 0x01
            out 0x1D, r16       ; EIMSK INT0
            sts 0x6B, r16       ; PCMSK0 PCINT0 (PB0)
            sts 0x68, r16       ; PCIE0
            clr r20
        w1: sbis 0x1C, 0        ; INTF0
            rjmp w1
        w2: sbis 0x1B, 0        ; PCIF0
            rjmp w2
            sei
        loop:
            rjmp loop
        int0h:
            inc r20
            sts 0x300, r20
            reti
        pc0h:
            inc r20
            sts 0x301, r20
            reti
        ");
        mega.RunInstructions(30);
        mega.PortB.SetPinValue(0, true);
        mega.PortD.SetPinValue(0, true);
        mega.RunCycles(500);

        Assert.That((mega.Data[0x300], mega.Data[0x301]), Is.EqualTo(((byte)1, (byte)2)));
    }

    // Boot section start for BOOTSZ1:0 (high fuse bits 2:1): 4096, 2048, 1024, 512 words of 128K words (Table 29-7..15)
    [TestCase(0xD9, 0x1F000, TestName = "BOOTRST=1 IVSEL=1 BOOTSZ=00: reset at 0, INT0 at 0x1F002")]
    [TestCase(0xDB, 0x1F800, TestName = "BOOTRST=1 IVSEL=1 BOOTSZ=01: INT0 at 0x1F802")]
    [TestCase(0xDD, 0x1FC00, TestName = "BOOTRST=1 IVSEL=1 BOOTSZ=10: INT0 at 0x1FC02")]
    [TestCase(0xDF, 0x1FE00, TestName = "BOOTRST=1 IVSEL=1 BOOTSZ=11: INT0 at 0x1FE02")]
    [TestCase(0xD8, 0x1F000, TestName = "BOOTRST=0 IVSEL=1 BOOTSZ=00: reset at 0x1F000, INT0 at 0x1F002")]
    public void IvselMovesTheVectorsToTheBootSection(int highFuse, int bootStart)
    {
        // Table 14-2; 14.1 note 2: "the address of each Interrupt Vector will then be the address in this table added to the start
        // address of the Boot Flash Section"; 14.4.1 IVSEL: "The actual address of the start of the Boot Flash Section is determined
        // by the BOOTSZ Fuses"
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm($@"
            jmp main
            .org 0x200
        main:
            ldi r16, 0x21
            out 0x3E, r16
            ldi r16, 0xFF
            out 0x3D, r16
            ldi r17, 0x01
            ldi r18, 0x02
            out 0x35, r17       ; IVCE
            out 0x35, r18       ; IVSEL
            ldi r16, 0x03
            sts 0x69, r16       ; INT0 rising
            ldi r16, 0x01
            out 0x1D, r16
            sbi 0x0A, 0         ; PD0 output
            sei
            sbi 0x0B, 0         ; the output pin rises: a software interrupt
        loop:
            rjmp loop
        ");
        Poke(mega, bootStart, JmpMain0, JmpMain1, LdiR24A5, Break);    // boot reset address, then INT0 at boot + 2
        mega.SelfProgramming.HighFuse = (byte)highFuse;
        mega.Cpu.Reset();
        var resetAt = mega.Cpu.Pc;
        mega.RunToBreak();

        Assert.Multiple(() =>
        {
            Assert.That(resetAt, Is.EqualTo((highFuse & 1) == 0 ? (uint)bootStart : 0u), "reset address");
            Assert.That(mega.Cpu.ReadData(24), Is.EqualTo(0xA5));
            Assert.That(mega.Cpu.Pc, Is.EqualTo((uint)bootStart + 3), "BREAK after the LDI at boot + 2");
        });
    }

    [Test(Description = "14.4.1 IVSEL: \"Interrupts are disabled in the cycle IVCE is set, and they remain disabled until after the " +
                        "instruction following the write to IVSEL\": with INT0 pending, the instruction after the IVSEL write runs, then the " +
                        "vector in the boot section")]
    public void IvselWriteRunsTheNextInstruction()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(@"
            ldi r16, 0x03
            sts 0x69, r16
            ldi r16, 0x01
            out 0x1D, r16
            sbi 0x0A, 0
            sbi 0x0B, 0         ; INTF0 set while I is clear
            ldi r17, 0x01
            ldi r18, 0x02
            clr r21
            sei
            out 0x35, r17       ; runs after SEI
            out 0x35, r18
            inc r21
            inc r21
            inc r21
            break
        ", 0x02, "break"));
        Poke(mega, 0x1F002, LdiR24A5, Break);
        mega.RunToBreak();

        Assert.That((mega.Cpu.Pc, mega.Cpu.ReadData(21), mega.Cpu.ReadData(24)), Is.EqualTo((0x1F003u, (byte)1, (byte)0xA5)));
    }

    [Test(Description = "14.4.1 IVSEL: \"If IVSEL is not written, interrupts remain disabled for four cycles. The I-bit in the Status " +
                        "Register is unaffected by the automatic disabling\"; IVCE: \"Setting the IVCE bit will disable interrupts\". Held " +
                        "through the fourth cycle after the IVCE write, as the enable bit reads one there (docs/compat)")]
    public void IvceWithoutIvselHoldsInterruptsAndLeavesI()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(@"
            ldi r16, 0x03
            sts 0x69, r16
            ldi r16, 0x01
            out 0x1D, r16
            sbi 0x0A, 0
            sbi 0x0B, 0         ; INTF0 pending
            ldi r17, 0x01
            clr r21
            sei
            out 0x35, r17       ; IVCE
            in r22, 0x3F        ; SREG in the first cycle of the hold
            inc r21
            inc r21
            inc r21
            inc r21
            inc r21
            inc r21
            break
        ", 0x02, "mov r23, r21\nldi r24, 0xA5\nbreak"));
        mega.RunToBreak();

        Assert.Multiple(() =>
        {
            Assert.That(mega.Cpu.ReadData(24), Is.EqualTo(0xA5), "served after the hold");
            Assert.That(mega.Cpu.ReadData(22) & 0x80, Is.EqualTo(0x80), "I still set during the hold");
            Assert.That(mega.Cpu.ReadData(23), Is.EqualTo(3), "IN and three INCs fill cycles 1 to 4 after the write");
        });
    }

    [Test(Description = "14.4.1 IVSEL step 2, edge of the fixed window: \"Within four cycles, write the desired value to IVSEL\": an IVSEL " +
                        "write in the fifth cycle after IVCE is ignored on the Mega too")]
    public void IvselInTheFifthCycleIsIgnored()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r17, 0x01
            ldi r18, 0x02
            out 0x35, r17
            nop
            nop
            nop
            nop
            out 0x35, r18
            in r20, 0x35
            break
        ");
        mega.RunToBreak();

        Assert.That(mega.Cpu.ReadData(20), Is.Zero);
    }

    [Test(Description = "14.4.1 IVCE, edge: a reset inside the window clears IVCE (MCUCR initial value 0) and ends the window: a later IVSEL " +
                        "write alone is ignored")]
    public void ResetInsideTheIvceWindowEndsIt()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r17, 0x01
            ldi r18, 0x02
            out 0x35, r17
            out 0x35, r18
            in r20, 0x35
            break
        ");
        mega.RunInstructions(3);  // two LDIs and the IVCE write
        Assert.That(mega.Data[0x55], Is.EqualTo(0x01), "IVCE set");
        mega.Cpu.Reset();
        Assert.That(mega.Data[0x55], Is.Zero, "MCUCR after reset");
        mega.Cpu.WriteData(0x55, 0x02);
        Assert.That(mega.Data[0x55], Is.Zero, "IVSEL without IVCE after the reset");
    }

    [TestCase(0xF7, false, TestName = "Vectors in boot and BLB02 programmed: application code takes no interrupt")]
    [TestCase(0xFF, true, TestName = "Vectors in boot and BLB02 unprogrammed: application code takes interrupts")]
    public void Blb02DisablesInterruptsInTheApplication(int lockBits, bool served)
    {
        // 14.4.1 note: "If Interrupt Vectors are placed in the Boot Loader section and Boot Lock bit BLB02 is programmed, interrupts are
        // disabled while executing from the Application section"
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            jmp main
            .org 0x200
        main:
            ldi r16, 0x21
            out 0x3E, r16
            ldi r16, 0xFF
            out 0x3D, r16
            ldi r17, 0x01
            ldi r18, 0x02
            out 0x35, r17
            out 0x35, r18
            ldi r16, 0x01       ; INT0 any edge
            sts 0x69, r16
            out 0x1D, r16
            sbi 0x0A, 0
            sei
        loop:
            sbi 0x09, 0         ; PIND write toggles PD0: an edge each pass
            rjmp loop
        ");
        Poke(mega, 0x1F002, IncR21, Reti);  // INT0 in the boot section
        mega.SelfProgramming.LockBits = (byte)lockBits;
        mega.RunCycles(2000);

        Assert.That(mega.Data[21], served ? Is.GreaterThan(5) : Is.Zero);
    }

    [Test(Description = "14 refers to \"Reset and Interrupt Handling\" (7.8): entering pushes the Program Counter, three bytes on the " +
                        "ATmega2560, and clears I; RETI pops three bytes, sets I and resumes after the interrupted instruction")]
    public void EntryPushesThreeBytesAndRetiResumes()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(@"
            ldi r16, 0x03
            sts 0x69, r16
            ldi r16, 0x01
            out 0x1D, r16
            sbi 0x0A, 0
            sbi 0x0B, 0         ; INTF0 pending
            sei
            ldi r22, 0x11       ; runs after SEI, then the vector
            ldi r23, 0x22
            in r25, 0x3D
            in r26, 0x3F
            break
        ", 0x02, "in r20, 0x3D\nin r21, 0x3F\nreti"));
        mega.RunToBreak();

        Assert.Multiple(() =>
        {
            Assert.That(mega.Cpu.ReadData(20), Is.EqualTo(0xFC), "SP after the push: 0x21FF - 3");
            Assert.That(mega.Cpu.ReadData(21) & 0x80, Is.Zero, "I cleared in the handler");
            Assert.That(mega.Cpu.ReadData(25), Is.EqualTo(0xFF), "SP restored");
            Assert.That(mega.Cpu.ReadData(26) & 0x80, Is.EqualTo(0x80), "I set by RETI");
            Assert.That((mega.Cpu.ReadData(22), mega.Cpu.ReadData(23)), Is.EqualTo(((byte)0x11, (byte)0x22)));
        });
    }

    // ── Chapter 15 ─────────────────────────────────────────────────────────

    [Test(Description = "15: \"if enabled, the interrupts will trigger even if the INT7:0 or PCINT23:0 pins are configured as outputs\"; " +
                        "15.2.3: \"Activity on any of these pins will trigger an interrupt request even if the pin is enabled as an output\"")]
    public void OutputPinsTriggerIntAndPcint()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0x03
            sts 0x69, r16       ; INT0 rising
            ldi r16, 0x80
            sts 0x6D, r16       ; PCMSK2 PCINT23 (PK7)
            sts 0x107, r16      ; DDRK7
            sbi 0x0A, 0         ; DDRD0
            sbi 0x0B, 0         ; PD0 high
            sts 0x108, r16      ; PK7 high
            nop
            nop
            nop
            in r20, 0x1C
            in r21, 0x1B
            break
        ");
        mega.RunToBreak();

        Assert.That((mega.Cpu.ReadData(20) & 0x01, mega.Cpu.ReadData(21) & 0x04), Is.EqualTo((1, 4)));
    }

    [TestCase('B', 7, 0x6B, 7, 0, TestName = "PB7 is PCINT7: PCMSK0 bit 7, PCIF0")]
    [TestCase('E', 0, 0x6C, 0, 1, TestName = "PE0 is PCINT8: PCMSK1 bit 0, PCIF1")]
    [TestCase('J', 6, 0x6C, 7, 1, TestName = "PJ6 is PCINT15: PCMSK1 bit 7, PCIF1")]
    [TestCase('K', 0, 0x6D, 0, 2, TestName = "PK0 is PCINT16: PCMSK2 bit 0, PCIF2")]
    [TestCase('K', 7, 0x6D, 7, 2, TestName = "PK7 is PCINT23: PCMSK2 bit 7, PCIF2")]
    public void PinChangeGroups(char port, int bit, int pcmsk, int maskBit, int pcif)
    {
        // 15: "PCI2 will trigger if any enabled PCINT23:16 pin toggles, PCI1 if any enabled PCINT15:8 toggles and PCI0 if any enabled
        // PCINT7:0 pin toggles"; 15.2.7-15.2.9 PCMSKn: "If PCINTn is cleared, pin change interrupt on the corresponding I/O pin is disabled"
        var mega = new ArduinoMegaSimulation();
        var gpio = port switch { 'B' => mega.PortB, 'E' => mega.PortE, 'J' => mega.PortJ, _ => mega.PortK };
        mega.Cpu.WriteData((ushort)pcmsk, (byte)~(1 << maskBit));
        gpio.SetPinValue((byte)bit, true);
        mega.RunCycles(5);
        Assert.That(mega.Data[0x3B], Is.Zero, "masked out");
        mega.Cpu.WriteData((ushort)pcmsk, (byte)(1 << maskBit));
        gpio.SetPinValue((byte)bit, false);
        mega.RunCycles(5);
        Assert.That(mega.Data[0x3B], Is.EqualTo(1 << pcif));
    }

    [Test(Description = "15.2.8: PCMSK1 holds PCINT15:8 = PJ6:0 and PE0; PJ7 has no pin change interrupt")]
    public void Pj7HasNoPinChange()
    {
        var mega = new ArduinoMegaSimulation();
        mega.Cpu.WriteData(0x6C, 0xFF);
        mega.PortJ.SetPinValue(7, true);
        mega.RunCycles(5);
        Assert.That(mega.Data[0x3B], Is.Zero);
    }

    [TestCase(0, TestName = "INT0 level withdrawn before the instruction ends requests nothing")]
    [TestCase(4, TestName = "INT4 level withdrawn before the instruction ends requests nothing")]
    public void LowLevelMustLastToTheInstructionEnd(int n)
    {
        // 15.2.1/15.2.2: "If low level interrupt is selected, the low level must be held until the completion of the currently executing
        // instruction to generate an interrupt"
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program($@"
            ldi r16, {1 << n}
            out 0x1D, r16       ; ISC = 00, low level
            sei
        loop:
            rjmp loop
        ", 2 + 2 * n));
        IntPort(mega, n).SetPinValue((byte)n, true);
        mega.RunInstructions(20);
        IntPort(mega, n).SetPinValue((byte)n, false);
        IntPort(mega, n).SetPinValue((byte)n, true);
        mega.RunInstructions(20);

        Assert.That(mega.Cpu.ReadData(24), Is.Zero);
    }

    [Test(Description = "15.2.2: \"If enabled, a level triggered interrupt will generate an interrupt request as long as the pin is held " +
                        "low\" (Table 15-3, 00): INT5 is entered again after each RETI while PE5 is low, and no more once it is high")]
    public void Int5LevelRequestsWhileLow()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(@"
            ldi r16, 0x20
            out 0x1D, r16
            sei
        loop:
            rjmp loop
        ", 0x0C, "inc r21\nreti"));
        mega.PortE.SetPinValue(5, true);
        mega.RunCycles(100);
        mega.PortE.SetPinValue(5, false);
        mega.RunCycles(200);
        var whileLow = mega.Cpu.ReadData(21);
        mega.PortE.SetPinValue(5, true);
        mega.RunCycles(20);
        var atHigh = mega.Cpu.ReadData(21);
        mega.RunCycles(200);

        Assert.Multiple(() =>
        {
            Assert.That(whileLow, Is.GreaterThan(3));
            Assert.That(mega.Cpu.ReadData(21), Is.EqualTo(atHigh), "no request once high");
        });
    }

    [Test(Description = "15.2.2 Table 15-3, 01: \"Any logical change on INTn generates an interrupt request\": both edges of PE6 set INTF6")]
    public void Int6AnyChangeSetsTheFlagOnBothEdges()
    {
        var mega = new ArduinoMegaSimulation();
        mega.Cpu.WriteData(0x6A, 0x10);     // ISC61:60 = 01
        mega.PortE.SetPinValue(6, true);
        mega.RunCycles(3);
        var rising = mega.Data[0x3C];
        mega.Cpu.WriteData(0x3C, 0x40);
        mega.PortE.SetPinValue(6, false);
        mega.RunCycles(3);

        Assert.That((rising, mega.Data[0x3C]), Is.EqualTo(((byte)0x40, (byte)0x40)));
    }

    [Test(Description = "15.2.2: \"If edge or toggle interrupt is selected, pulses that last longer than one clock period will generate an " +
                        "interrupt\": a two-cycle high pulse on INT4 with the rising edge selected sets INTF4")]
    public void Int4PulseLongerThanOneClockSetsTheFlag()
    {
        var mega = new ArduinoMegaSimulation();
        mega.Cpu.WriteData(0x6A, 0x03);
        mega.RunCycles(2);
        mega.PortE.SetPinValue(4, true);
        mega.RunCycles(2);
        mega.PortE.SetPinValue(4, false);
        mega.RunCycles(3);
        Assert.That(mega.Data[0x3C], Is.EqualTo(0x10));
    }

    [Test(Description = "15.2.4: INTF0 \"is cleared when the interrupt routine is executed\": the handler reads EIFR as zero")]
    public void Intf0ClearedWhenTheRoutineRuns()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(@"
            ldi r16, 0x03
            sts 0x69, r16
            ldi r16, 0x01
            out 0x1D, r16
            sei
        loop:
            rjmp loop
        ", 0x02, "in r20, 0x1C\nldi r24, 0xA5\nbreak"));
        mega.RunInstructions(20);
        mega.PortD.SetPinValue(0, true);
        mega.RunToBreak();
        Assert.That((mega.Cpu.ReadData(24), mega.Cpu.ReadData(20)), Is.EqualTo(((byte)0xA5, (byte)0)));
    }

    [Test(Description = "15.2.6 PCIF1: \"The flag is cleared when the interrupt routine is executed\"; PE0 (PCINT8) and PJ0 (PCINT9) share " +
                        "PCI1, and one routine clears the flag set by both")]
    public void Pcif1ClearedByTheRoutine()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(@"
            ldi r16, 0x03
            sts 0x6C, r16       ; PCINT8, PCINT9
            ldi r16, 0x02
            sts 0x68, r16
        w:  sbis 0x1B, 1
            rjmp w
            nop
            nop
            nop
            nop
            sei
        loop:
            rjmp loop
        ", 0x14, "in r20, 0x1B\ninc r21\nreti"));
        mega.RunInstructions(20);
        mega.PortE.SetPinValue(0, true);
        mega.PortJ.SetPinValue(0, true);
        mega.RunCycles(200);
        Assert.That((mega.Cpu.ReadData(21), mega.Cpu.ReadData(20), mega.Data[0x3B]), Is.EqualTo(((byte)1, (byte)0, (byte)0)));
    }

    [Test(Description = "15.2.6 PCIF2: \"The flag is cleared when the interrupt routine is executed. Alternatively, the flag can be cleared " +
                        "by writing a logical one to it\"")]
    public void Pcif2ClearedByTheRoutineAndByWritingOne()
    {
        var mega = new ArduinoMegaSimulation();
        mega.Cpu.WriteData(0x6D, 0x01);
        mega.PortK.SetPinValue(0, true);
        mega.RunCycles(5);
        Assert.That(mega.Data[0x3B], Is.EqualTo(0x04));
        mega.Cpu.WriteData(0x3B, 0x04);
        Assert.That(mega.Data[0x3B], Is.Zero, "cleared by writing one");

        mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(@"
            ldi r16, 0x01
            sts 0x6D, r16
            ldi r16, 0x04
            sts 0x68, r16
            sei
        loop:
            rjmp loop
        ", 0x16, "in r20, 0x1B\nldi r24, 0xA5\nbreak"));
        mega.RunInstructions(20);
        mega.PortK.SetPinValue(0, true);
        mega.RunToBreak();
        Assert.That((mega.Cpu.ReadData(24), mega.Cpu.ReadData(20)), Is.EqualTo(((byte)0xA5, (byte)0)));
    }

    [Test(Description = "15.2.4: \"These flags are always cleared when INT7:0 are configured as level interrupt\": INTF6 set by an edge " +
                        "reads zero once EICRB selects the low level")]
    public void Intf6ClearedInLevelMode()
    {
        var mega = new ArduinoMegaSimulation();
        mega.Cpu.WriteData(0x6A, 0x30);
        mega.PortE.SetPinValue(6, true);
        mega.RunCycles(3);
        Assert.That(mega.Data[0x3C], Is.EqualTo(0x40));
        mega.Cpu.WriteData(0x6A, 0x00);
        Assert.That(mega.Data[0x3C], Is.Zero);
    }
}
