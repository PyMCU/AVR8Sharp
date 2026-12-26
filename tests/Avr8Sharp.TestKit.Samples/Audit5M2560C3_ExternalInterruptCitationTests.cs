using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q-AVR-02/2014) chapters 14 and 15 on the Mega preset: statements the ledger cited with tests of
/// INT0 only, of the ATmega328P configuration, or with a test that did not reach the statement: the INT7:4 sense
/// modes, the INT7:4 enable, the flags cleared by writing one and by the routine, regular code at the vector
/// locations, the boot reset address per BOOTSZ, the R/W bits of the control registers, and the level that wakes
/// power-down.
/// </summary>
[TestFixture]
public class Audit5M2560C3_ExternalInterruptCitationTests
{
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

    [TestCase(4, 1, 1, 1, TestName = "INT4 ISC41:40 = 01: both edges set INTF4")]
    [TestCase(5, 1, 1, 1, TestName = "INT5 ISC51:50 = 01: both edges set INTF5")]
    [TestCase(6, 1, 1, 1, TestName = "INT6 ISC61:60 = 01: both edges set INTF6")]
    [TestCase(7, 1, 1, 1, TestName = "INT7 ISC71:70 = 01: both edges set INTF7")]
    [TestCase(4, 2, 0, 1, TestName = "INT4 ISC41:40 = 10: the falling edge sets INTF4, the rising does not")]
    [TestCase(5, 2, 0, 1, TestName = "INT5 ISC51:50 = 10: the falling edge sets INTF5, the rising does not")]
    [TestCase(6, 2, 0, 1, TestName = "INT6 ISC61:60 = 10: the falling edge sets INTF6, the rising does not")]
    [TestCase(7, 2, 0, 1, TestName = "INT7 ISC71:70 = 10: the falling edge sets INTF7, the rising does not")]
    [TestCase(4, 3, 1, 0, TestName = "INT4 ISC41:40 = 11: the rising edge sets INTF4, the falling does not")]
    [TestCase(5, 3, 1, 0, TestName = "INT5 ISC51:50 = 11: the rising edge sets INTF5, the falling does not")]
    [TestCase(6, 3, 1, 0, TestName = "INT6 ISC61:60 = 11: the rising edge sets INTF6, the falling does not")]
    [TestCase(7, 3, 1, 0, TestName = "INT7 ISC71:70 = 11: the rising edge sets INTF7, the falling does not")]
    [Description("15.2.2 Table 15-3: 01 \"Any logical change on INTn generates an interrupt request\", 10 \"The falling edge between two " +
                 "samples of INTn generates an interrupt request\", 11 \"The rising edge between two samples of INTn generates an interrupt " +
                 "request\"; 15.2.4: \"When an edge or logic change on the INT7:0 pin triggers an interrupt request, INTF7:0 becomes set\". " +
                 "EIMSK clear, so the flag stays")]
    public void Int7To4SenseModes(int n, int isc, int onRising, int onFalling)
    {
        var mega = new ArduinoMegaSimulation();
        mega.Cpu.WriteData(0x6A, (byte)(isc << (2 * (n - 4))));
        mega.RunCycles(3);
        mega.PortE.SetPinValue((byte)n, true);
        mega.RunCycles(3);
        var rising = (mega.Data[0x3C] >> n) & 1;
        mega.Cpu.WriteData(0x3C, (byte)(1 << n));
        Assert.That(mega.Data[0x3C], Is.Zero, "precondition: flag cleared");
        mega.PortE.SetPinValue((byte)n, false);
        mega.RunCycles(3);
        Assert.That((rising, (mega.Data[0x3C] >> n) & 1), Is.EqualTo((onRising, onFalling)));
    }

    [TestCase(4, TestName = "INTF4 set while INT4 is masked is served at $000A once EIMSK enables it")]
    [TestCase(7, TestName = "INTF7 set while INT7 is masked is served at $0010 once EIMSK enables it")]
    [Description("15.2.2: \"The External Interrupts 7 - 4 are activated by the external pins INT7:4 if the SREG I-flag and the corresponding " +
                 "interrupt mask in the EIMSK is set\"; 15.2.3: \"When an INT7:0 bit is written to one and the I-bit in the Status " +
                 "Register (SREG) is set (one), the corresponding external pin interrupt is enabled\"")]
    public void PendingInt7To4IsServedWhenEimskIsSet(int n)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program($@"
            ldi r16, {0x03 << (2 * (n - 4))}
            sts 0x6A, r16       ; rising edge
            sei
        w:  sbis 0x1C, {n}
            rjmp w
            ldi r20, 0x11       ; runs: INTn still masked
            ldi r16, {1 << n}
            out 0x1D, r16
        loop:
            rjmp loop
        ", 2 + 2 * n));
        mega.RunInstructions(20);
        mega.PortE.SetPinValue((byte)n, true);
        mega.RunToBreak();
        Assert.That((mega.Cpu.ReadData(20), mega.Cpu.ReadData(24), mega.Cpu.Pc), Is.EqualTo(((byte)0x11, (byte)0xA5, (uint)(2 + 2 * n + 1))));
    }

    [Test(Description = "15.2.4: INTF7:0 \"Alternatively, the flag can be cleared by writing a logical one to it\": OUT EIFR with INTF4 " +
                        "clears INTF4 and leaves INTF0; OUT EIFR with INTF0 then clears INTF0")]
    public void EifrFlagClearedByWritingOneByOut()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0x01
            sts 0x69, r16       ; INT0 any change
            sts 0x6A, r16       ; INT4 any change
        w:  in r20, 0x1C
            cpi r20, 0x11
            brne w
            ldi r16, 0x10
            out 0x1C, r16
            in r21, 0x1C
            ldi r16, 0x01
            out 0x1C, r16
            in r22, 0x1C
            break
        ");
        mega.RunInstructions(10);
        mega.PortD.SetPinValue(0, true);
        mega.PortE.SetPinValue(4, true);
        mega.RunToBreak();
        Assert.That((mega.Cpu.ReadData(21), mega.Cpu.ReadData(22)), Is.EqualTo(((byte)0x01, (byte)0x00)));
    }

    [TestCase('B', 0x6B, 0x01, 0x12, TestName = "PCIF0 is cleared when the PCI0 routine at $0012 runs")]
    [TestCase('E', 0x6C, 0x02, 0x14, TestName = "PCIF1 is cleared when the PCI1 routine at $0014 runs")]
    [TestCase('K', 0x6D, 0x04, 0x16, TestName = "PCIF2 is cleared when the PCI2 routine at $0016 runs")]
    [Description("15.2.6 PCIF2, PCIF1, PCIF0: \"The flag is cleared when the interrupt routine is executed\": the routine reads PCIFR as zero")]
    public void PcifClearedWhenTheRoutineRuns(char port, int pcmsk, int pcie, int vector)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program($@"
            ldi r16, 0x01
            sts {pcmsk}, r16
            ldi r16, {pcie}
            sts 0x68, r16
            sei
        loop:
            rjmp loop
        ", vector, "in r20, 0x1B\nldi r24, 0xA5\nbreak"));
        mega.RunInstructions(20);
        (port switch { 'B' => mega.PortB, 'E' => mega.PortE, _ => mega.PortK }).SetPinValue(0, true);
        mega.RunToBreak();
        Assert.That((mega.Cpu.Pc, mega.Cpu.ReadData(24), mega.Cpu.ReadData(20)), Is.EqualTo(((uint)vector + 2, (byte)0xA5, (byte)0)));
    }

    [Test(Description = "14.2: \"If the program never enables an interrupt source, the Interrupt Vectors are not used, and regular program " +
                        "code can be placed at these locations. This is also the case if the Reset Vector is in the Application section " +
                        "while the Interrupt Vectors are in the Boot section\": with BOOTRST unprogrammed and IVSEL set, straight-line code " +
                        "from $0000 runs through all 57 vector slots ($0002 to $0071) while INT0 is served at the boot section")]
    public void RegularCodeRunsThroughTheVectorSlots()
    {
        var incs = string.Concat(Enumerable.Repeat("inc r21\n", 100));
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm($@"
            ldi r16, 0x21
            out 0x3E, r16
            ldi r16, 0xFF
            out 0x3D, r16
            ldi r16, 0x03
            sts 0x69, r16       ; INT0 rising
            ldi r16, 0x01
            out 0x1D, r16
            sbi 0x0A, 0
            ldi r17, 0x01
            ldi r18, 0x02
            out 0x35, r17       ; IVCE
            out 0x35, r18       ; IVSEL
            clr r21
            sei
            sbi 0x0B, 0         ; PD0 rises: INT0
            {incs}
            break
        ");
        mega.Cpu.SetProgramWord(0x1F002, 0x9563);  // inc r22
        mega.Cpu.SetProgramWord(0x1F003, 0x9518);  // reti
        mega.SelfProgramming.HighFuse = 0xD9;
        mega.Cpu.Reset();
        Assert.That(mega.Cpu.Pc, Is.Zero, "precondition: reset at $0000");
        mega.RunToBreak();
        Assert.That((mega.Cpu.Pc > 0x72, mega.Cpu.ReadData(21), mega.Cpu.ReadData(22)), Is.EqualTo((true, (byte)100, (byte)1)));
    }

    [TestCase(0xD8, 0x1F000, TestName = "BOOTRST programmed, BOOTSZ = 00: reset at 0x1F000")]
    [TestCase(0xDA, 0x1F800, TestName = "BOOTRST programmed, BOOTSZ = 01: reset at 0x1F800")]
    [TestCase(0xDC, 0x1FC00, TestName = "BOOTRST programmed, BOOTSZ = 10: reset at 0x1FC00")]
    [TestCase(0xDE, 0x1FE00, TestName = "BOOTRST programmed, BOOTSZ = 11: reset at 0x1FE00")]
    [Description("14.2 Table 14-2 rows 3 and 4: reset at the Boot Reset Address, which the ATmega2560's Boot Size Configuration table " +
                 "gives per BOOTSZ1:0 as 0x1F000, 0x1F800, 0x1FC00, 0x1FE00")]
    public void BootResetAddressPerBootsz(int highFuse, int resetAddress)
    {
        var mega = new ArduinoMegaSimulation();
        mega.SelfProgramming.HighFuse = (byte)highFuse;
        mega.Cpu.Reset();
        Assert.That(mega.Cpu.Pc, Is.EqualTo((uint)resetAddress));
    }

    [Test(Description = "15.2.1, 15.2.2, 15.2.3, 15.2.5, 15.2.7 to 15.2.9: EICRA, EICRB, EIMSK and PCMSK2:0 have all eight bits R/W, PCICR " +
                        "bits 2:0 R/W and bits 7:3 read zero: STS 0xFF then LDS, STS 0x00 then LDS")]
    public void ControlRegistersAreReadWrite()
    {
        int[] addresses = [0x69, 0x6A, 0x3D, 0x68, 0x6B, 0x6C, 0x6D];
        var asm = string.Concat(addresses.Select((a, i) =>
            $"ldi r31, 0xFF\nsts {a}, r31\nlds r{i}, {a}\nldi r31, 0x00\nsts {a}, r31\nlds r{i + 8}, {a}\n"));
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(asm + "break");
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(Enumerable.Range(0, 7).Select(i => mega.Cpu.ReadData((ushort)i)), Is.EqualTo(new byte[] { 0xFF, 0xFF, 0xFF, 0x07, 0xFF, 0xFF, 0xFF }));
            Assert.That(Enumerable.Range(8, 7).Select(i => mega.Cpu.ReadData((ushort)i)), Is.All.Zero);
        });
    }

    [Test(Description = "14.4.1 MCUCR: JTD, PUD R/W (JTD by its timed sequence, two writes within four cycles), bits 6:5 and 3:2 read " +
                        "zero: OUT 0xFF leaves only PUD of the plain-writable bits; JTD written twice reads one")]
    public void McucrReadWriteBits()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0x6C
            out 0x35, r16
            in r20, 0x35
            ldi r16, 0x10
            out 0x35, r16
            in r21, 0x35
            ldi r16, 0x90
            out 0x35, r16
            out 0x35, r16
            in r22, 0x35
            break
        ");
        mega.RunToBreak();
        Assert.That((mega.Cpu.ReadData(20), mega.Cpu.ReadData(21), mega.Cpu.ReadData(22)), Is.EqualTo(((byte)0x00, (byte)0x10, (byte)0x90)));
    }

    [TestCase(16383UL, false, TestName = "INT0 low level released in the last cycle of the 16K CK start-up: woken, no interrupt")]
    [TestCase(16388UL, false, TestName = "INT0 low level released in the four-cycle halt after the start-up: woken, no interrupt")]
    [TestCase(16390UL, true, TestName = "INT0 low level held through the start-up, the four-cycle halt and the cycle that takes the level: served")]
    [Description("15: \"if a level triggered interrupt is used for wake-up from Power-down, the required level must be held long enough " +
                 "for the MCU to complete the wake-up to trigger the level interrupt. If the level disappears before the end of the " +
                 "Start-up Time, the MCU will still wake up, but no interrupt will be generated\"; the Mega preset's fuses give 16K CK " +
                 "(Table 10-4) and 11.1: \"The MCU is then halted for four cycles in addition to the start-up time, executes the interrupt " +
                 "routine\". The pin is low from cycle t and high from cycle t + d; the start-up counts from the cycle after t, when the request is taken")]
    public void LevelWakeFromPowerDownAtTheEndOfTheStartUp(ulong d, bool served)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(@"
            ldi r16, 0x01
            out 0x1D, r16       ; INT0, low level
            ldi r16, 0x05
            out 0x33, r16       ; power-down, SE
            sei
            sleep
            ldi r25, 0x5A
        loop:
            rjmp loop
        ", 0x02));
        mega.PortD.SetPinValue(0, true);
        mega.RunCycles(200);
        Assert.That(mega.Cpu.IsSleeping, Is.True, "precondition: asleep");
        var t = mega.Cpu.Cycles;
        mega.PortD.SetPinValue(0, false, t);
        mega.PortD.SetPinValue(0, true, t + d);
        mega.RunCycles(40_000);
        Assert.That((mega.Cpu.ReadData(25), mega.Cpu.ReadData(24)), Is.EqualTo(served ? ((byte)0, (byte)0xA5) : ((byte)0x5A, (byte)0)));
    }
}
