using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (Atmel-2549Q) chapters 14 and 15 on the Mega preset: the statements the earlier ledger pinned only with
/// tests of the ATmega328P configuration, and IVCE rewritten inside its window.
/// </summary>
[TestFixture]
public class Audit4M2560D_InterruptsTests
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

    [Test(Description = "14.4.1 IVCE: \"IVCE is cleared by hardware four cycles after it is written\": a second IVCE write in the third " +
                        "cycle restarts the count, and an IVSEL write in the fourth cycle after it (the seventh after the first) is taken")]
    public void IvceRewrittenInsideTheWindowRestartsIt()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r17, 0x01
            ldi r18, 0x02
            out 0x35, r17
            nop
            nop
            out 0x35, r17
            nop
            nop
            nop
            out 0x35, r18
            in r20, 0x35
            break
        ");
        mega.RunToBreak();
        Assert.That(mega.Cpu.ReadData(20), Is.EqualTo(0x02));
    }

    [Test(Description = "14.4.1 IVSEL: \"a special write procedure must be followed to change the IVSEL bit\": IVSEL written alone, or " +
                        "together with IVCE, leaves it clear")]
    public void IvselWrittenAloneOrWithIvceIsIgnored()
    {
        var mega = new ArduinoMegaSimulation();
        mega.Cpu.WriteData(0x55, 0x02);
        var alone = mega.Data[0x55];
        mega.Cpu.WriteData(0x55, 0x03);
        Assert.That((alone, mega.Data[0x55] & 0x02), Is.EqualTo(((byte)0, 0)));
    }

    [Test(Description = "14.4.1 IVSEL: \"When the IVSEL bit is cleared (zero), the Interrupt Vectors are placed at the start of the " +
                        "Flash memory\"; MCUCR initial value 0: after a reset the INT0 request vectors to $0002 again")]
    public void ResetMovesTheVectorsBackToTheApplication()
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
        ", 0x02));
        mega.Cpu.WriteData(0x55, 0x01);
        mega.Cpu.WriteData(0x55, 0x02);
        Assert.That(mega.Data[0x55], Is.EqualTo(0x02), "IVSEL set");
        mega.Cpu.Reset();
        mega.RunInstructions(20);
        mega.PortD.SetPinValue(0, true);
        mega.RunCycles(200);
        Assert.That(mega.Cpu.ReadData(24), Is.EqualTo(0xA5));
    }

    [TestCase(0xDF, false, TestName = "Vectors in the application and BLB12 programmed: boot section code takes no interrupt")]
    [TestCase(0xFF, true, TestName = "Vectors in the application and BLB12 unprogrammed: boot section code takes interrupts")]
    public void Blb12DisablesInterruptsInTheBootSection(int lockBits, bool served)
    {
        // 14.4.1 note: "If Interrupt Vectors are placed in the Application section and Boot Lock bit BLB12 is programed, interrupts are
        // disabled while executing from the Boot Loader section". BOOTRST programmed: the code below runs at 0x1F000.
        var mega = new ArduinoMegaSimulation();
        ushort[] boot =
        [
            0xE001,         // ldi r16, 0x01
            0x9300, 0x0069, // sts EICRA, r16: INT0 any edge
            0xBB0D,         // out EIMSK, r16
            0x9A50,         // sbi DDRD, 0
            0x9478,         // sei
            0x9A48,         // sbi PIND, 0: toggles PD0
            0xCFFE,         // rjmp back to the SBI
        ];
        for (var i = 0; i < boot.Length; i++) mega.Cpu.SetProgramWord(0x1F000 + i, boot[i]);
        mega.Cpu.SetProgramWord(0x0002, 0x9553);    // inc r21
        mega.Cpu.SetProgramWord(0x0003, 0x9518);    // reti
        mega.SelfProgramming.HighFuse = 0xD8;
        mega.SelfProgramming.LockBits = (byte)lockBits;
        mega.Cpu.Reset();
        mega.RunCycles(2000);

        Assert.That(mega.Data[21], served ? Is.GreaterThan(5) : Is.Zero);
    }

    [Test(Description = "15.2.1 Table 15-1, 00: \"The low level of INTn generates an interrupt request\"; \"a level triggered interrupt will " +
                        "generate an interrupt request as long as the pin is held low\": INT0 on PD0 is entered again after each RETI")]
    public void Int0LowLevelRequestsWhileLow()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(@"
            ldi r16, 0x01
            out 0x1D, r16
            sei
        loop:
            rjmp loop
        ", 0x02, "inc r21\nreti"));
        mega.PortD.SetPinValue(0, true);
        mega.RunCycles(100);
        mega.PortD.SetPinValue(0, false);
        mega.RunCycles(200);
        var whileLow = mega.Cpu.ReadData(21);
        mega.PortD.SetPinValue(0, true);
        mega.RunCycles(20);
        var atHigh = mega.Cpu.ReadData(21);
        mega.RunCycles(200);
        Assert.Multiple(() =>
        {
            Assert.That(whileLow, Is.GreaterThan(3));
            Assert.That(mega.Cpu.ReadData(21), Is.EqualTo(atHigh));
        });
    }

    [TestCase(0x01, 0x01, 0x01, TestName = "ISC01:00 = 01: any edge of INT0 sets INTF0, rising and falling")]
    [TestCase(0x02, 0x00, 0x01, TestName = "ISC01:00 = 10: the falling edge of INT0 sets INTF0, the rising does not")]
    [TestCase(0x03, 0x01, 0x00, TestName = "ISC01:00 = 11: the rising edge of INT0 sets INTF0, the falling does not")]
    public void Int0EdgeModes(int eicra, int onRising, int onFalling)
    {
        // 15.2.1 Table 15-1 rows 01, 10, 11, on the Mega's INT0 (PD0), masked so the flag stays
        var mega = new ArduinoMegaSimulation();
        mega.Cpu.WriteData(0x69, (byte)eicra);
        mega.RunCycles(3);
        mega.PortD.SetPinValue(0, true);
        mega.RunCycles(3);
        var rising = mega.Data[0x3C] & 1;
        mega.Cpu.WriteData(0x3C, 0x01);
        mega.PortD.SetPinValue(0, false);
        mega.RunCycles(3);
        Assert.That((rising, mega.Data[0x3C] & 1), Is.EqualTo((onRising, onFalling)));
    }

    [Test(Description = "15.2.1: \"The External Interrupts 3 - 0 are activated by the external pins INT3:0 if the SREG I-flag and the " +
                        "corresponding interrupt mask in the EIMSK is set\": INTF0 set while INT0 is masked is served once EIMSK enables it")]
    public void PendingInt0IsServedWhenEimskIsSet()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(@"
            ldi r16, 0x03
            sts 0x69, r16
            sei
        w:  sbis 0x1C, 0
            rjmp w
            ldi r20, 0x11       ; runs: INT0 still masked
            ldi r16, 0x01
            out 0x1D, r16
        loop:
            rjmp loop
        ", 0x02));
        mega.RunInstructions(20);
        mega.PortD.SetPinValue(0, true);
        mega.RunCycles(200);
        Assert.That((mega.Cpu.ReadData(20), mega.Cpu.ReadData(24)), Is.EqualTo(((byte)0x11, (byte)0xA5)));
    }

    [TestCase('B', 0x6B, 0x01, TestName = "PCIF0 (PB0, PCINT0) is cleared by writing a logical one to it")]
    [TestCase('E', 0x6C, 0x02, TestName = "PCIF1 (PE0, PCINT8) is cleared by writing a logical one to it")]
    public void PcifClearedByWritingOne(char port, int pcmsk, int pcif)
    {
        // 15.2.6 PCIF1, PCIF0: "Alternatively, the flag can be cleared by writing a logical one to it"
        var mega = new ArduinoMegaSimulation();
        mega.Cpu.WriteData((ushort)pcmsk, 0x01);
        (port == 'B' ? mega.PortB : mega.PortE).SetPinValue(0, true);
        mega.RunCycles(5);
        var set = mega.Data[0x3B];
        mega.Cpu.WriteData(0x3B, (byte)pcif);
        Assert.That((set, mega.Data[0x3B]), Is.EqualTo(((byte)pcif, (byte)0)));
    }

    [Test(Description = "15.1 Figure 15-1: a change on PCINT(n) is latched, synchronised (pin_sync), passed through pcint_syn and " +
                        "pcint_setflag, and PCIF rises on the third clock edge after it: clear two cycles after the change, set after three")]
    public void PinChangeFlagOnTheThirdClock()
    {
        var mega = new ArduinoMegaSimulation();
        mega.Cpu.WriteData(0x6D, 0x01);
        mega.RunCycles(2);
        mega.PortK.SetPinValue(0, true);
        mega.RunCycles(2);
        var afterTwo = mega.Data[0x3B];
        mega.RunCycles(1);
        Assert.That((afterTwo, mega.Data[0x3B]), Is.EqualTo(((byte)0, (byte)0x04)));
    }

    [TestCase(true, TestName = "15: a low level on INT0 held through the start-up time wakes power-down and is served")]
    [TestCase(false, TestName = "15: a low level on INT0 that ends during the start-up time wakes the MCU without an interrupt")]
    public void LevelWakeFromPowerDownNeedsTheStartUpTime(bool held)
    {
        // 15: "If the level disappears before the end of the Start-up Time, the MCU will still wake up, but no interrupt will be generated"
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(@"
            ldi r16, 0x01
            out 0x1D, r16       ; INT0, low level
            ldi r16, 0x05
            out 0x33, r16       ; SMCR: power-down, SE
            sei
            sleep
            ldi r25, 0x5A
        loop:
            rjmp loop
        ", 0x02));
        mega.PortD.SetPinValue(0, true);
        mega.RunCycles(200);
        Assert.That(mega.Cpu.IsSleeping, Is.True);
        mega.PortD.SetPinValue(0, false);
        mega.RunCycles(100);
        if (!held) mega.PortD.SetPinValue(0, true);
        mega.RunCycles(40_000);
        // Served: the handler breaks before the LDI after SLEEP; not served: the LDI runs and the handler never does
        Assert.That((mega.Cpu.ReadData(25), mega.Cpu.ReadData(24)), Is.EqualTo(held ? ((byte)0, (byte)0xA5) : ((byte)0x5A, (byte)0)));
    }

    [TestCase(0x05, 1, TestName = "15.2.4: power-down with INT0 disabled clamps PD0: a high PD0 (rising, masked) sets INTF0 by the wake-up")]
    [TestCase(0x01, 0, TestName = "15.2.4: idle does not clamp PD0: a high PD0 (rising, masked) sets no flag")]
    public void SleepWithInt0DisabledClampsItsInput(int smcr, int intf0)
    {
        // 15.2.4: "when entering sleep mode with the INT3:0 interrupts disabled, the input buffers on these pins will be disabled. This
        // may cause a logic change in internal signals which will set the INTF3:0 flags". INT1 (low level) wakes the part.
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program($@"
            ldi r16, 0x03
            sts 0x69, r16       ; INT0 rising, INT1 low level
            ldi r16, 0x02
            out 0x1D, r16       ; INT1 only
            ldi r16, 0x01
            out 0x1C, r16       ; INTF0 clear
            ldi r16, {smcr}
            out 0x33, r16
            sei
            sleep
        loop:
            rjmp loop
        ", 0x04, "in r20, 0x1C\nldi r24, 0xA5\nbreak"));
        mega.PortD.SetPinValue(0, true);
        mega.PortD.SetPinValue(1, true);
        mega.RunCycles(300);
        Assert.That(mega.Cpu.IsSleeping, Is.True);
        mega.PortD.SetPinValue(1, false);
        mega.RunToBreak();
        Assert.That(mega.Cpu.ReadData(20) & 1, Is.EqualTo(intf0));
    }

    [Test(Description = "15.2.4: the clamp is for INT3:0 \"disabled\": with INT0 enabled (falling) and PD0 high, power-down sees no " +
                        "logic change on INT0 and the part stays asleep")]
    public void SleepWithInt0EnabledLeavesItsInput()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(Program(@"
            ldi r16, 0x02
            sts 0x69, r16       ; INT0 falling
            ldi r16, 0x01
            out 0x1D, r16
            ldi r16, 0x05
            out 0x33, r16
            sei
            sleep
        loop:
            rjmp loop
        ", 0x02));
        mega.PortD.SetPinValue(0, true);
        mega.RunCycles(40_000);
        Assert.That((mega.Cpu.IsSleeping, mega.Cpu.ReadData(24)), Is.EqualTo((true, (byte)0)));
    }

    [Test(Description = "15.2.2: \"pulses that last longer than one clock period will generate an interrupt ... Observe that CPU clock " +
                        "frequency can be lower than the XTAL frequency if the XTAL divider is enabled\": with CLKPR dividing by 8, a pulse of " +
                        "two CPU clocks on INT4 (rising) sets INTF4")]
    public void Int4PulseOfTwoDividedClocksSetsTheFlag()
    {
        var mega = new ArduinoMegaSimulation();
        mega.Cpu.WriteData(0x61, 0x80);
        mega.Cpu.WriteData(0x61, 0x03);
        Assert.That(mega.Data[0x61], Is.EqualTo(0x03), "CLKPS = /8");
        mega.Cpu.WriteData(0x6A, 0x03);
        mega.RunCycles(2);
        mega.PortE.SetPinValue(4, true);
        mega.RunCycles(2);
        mega.PortE.SetPinValue(4, false);
        mega.RunCycles(3);
        Assert.That(mega.Data[0x3C], Is.EqualTo(0x10));
    }
}
