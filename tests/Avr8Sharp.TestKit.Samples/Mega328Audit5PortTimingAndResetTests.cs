using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) chapter 14 on the Arduino Uno preset, by firmware: the synchroniser in front of PINx
/// (14.2.4, Figures 14-3 and 14-4) with the write made by OUT and by STS and the read by IN and by LDS, at the cycle
/// before, the cycle of and the cycle after the one where the new level reads; the read-modify-write of SBI and CBI
/// (14.1, 14.2.2); the intermediate states of 14.2.3; the pins during the reset time-out (14.2.1, 14.2.6, 14.3.1 PB0);
/// and PB7 with AS2 and EXCLK (Table 14-4).
/// </summary>
[TestFixture]
public class Mega328Audit5PortTimingAndResetTests
{
    private const int PINB = 0x23, DDRB = 0x24, PORTB = 0x25, PIND = 0x29;

    private static ArduinoUnoSimulation Uno(string asm)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(asm);
        return uno;
    }

    // PB0 an output low, then the write, then three INs: r17, r18 and r19 read in the 1st, 2nd and 3rd cycle after the write
    [TestCase("out 0x05, r16", Description = "14.2.4, Figure 14-4: \"The out instruction sets the SYNC LATCH signal at the positive edge of the clock. In this case, the delay tpd through the synchronizer is 1 system clock period\"; \"a nop instruction must be inserted\"")]
    [TestCase("sts 0x25, r16", Description = "14.2.4, Figure 14-4, with STS, whose write is in its second cycle (Figure 8-4): the same delay from the write")]
    [TestCase("out 0x03, r16", Description = "14.2.2: a one written to PINB0 toggles PORTB0, behind the same synchroniser")]
    public void Mega328Audit5Port_SoftwareAssignedValueReadsByInTwoCyclesAfterTheWrite(string write)
    {
        var uno = Uno($@"
            ldi r16, 0x01
            out 0x04, r16
            nop
            nop
            {write}
            in r17, 0x03
            in r18, 0x03
            in r19, 0x03
            break");
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[17] & 1, Is.Zero, "IN in the cycle after the write (the cycle before)");
            Assert.That(uno.Data[18] & 1, Is.EqualTo(1), "IN two cycles after the write, the nop's place in Figure 14-4 (the cycle of)");
            Assert.That(uno.Data[19] & 1, Is.EqualTo(1), "IN three cycles after the write (the cycle after)");
        });
    }

    [TestCase("out 0x05, r16", Description = "14.2.4, Figure 14-4 with LDS, whose read is in its second cycle (Figure 8-4): OUT then LDS reads in the second cycle after the write, the new level")]
    [TestCase("sts 0x25, r16", Description = "14.2.4, Figure 14-4 with STS then LDS: the read is in the second cycle after the write")]
    public void Mega328Audit5Port_LdsRightAfterTheWriteReadsTheNewLevel(string write)
    {
        var uno = Uno($@"
            ldi r16, 0x01
            out 0x04, r16
            nop
            nop
            {write}
            lds r17, 0x23
            lds r18, 0x23
            break");
        uno.RunToBreak();
        Assert.That((uno.Data[17] & 1, uno.Data[18] & 1), Is.EqualTo((1, 1)));
    }

    // An override or PUD written at cycle C changes the pad at the landing; PINx shows it one synchroniser cycle later
    [TestCase("ldi r16, 0x08\nsts 0xC1, r16", 0, 1, 1, Description = "Table 14-11 PD1: DDOE = PVOE = TXEN, DDOV = 1, PVOV = TXD (idle high); 14.2.4, Figure 14-2: the pin reaches PINx through the synchroniser (TXEN written by STS)")]
    [TestCase("ldi r16, 0x10\nout 0x35, r16", 1, 0, 2, Description = "14.4.1 PUD: \"When this bit is written to one, the pull-ups in the I/O ports are disabled\"; Table 14-1 row 3: tri-state, read through the synchroniser (PUD written by OUT)")]
    public void Mega328Audit5Port_OverrideWrittenByAnInstructionReadsTwoCyclesLater(string write, int before, int after, int pin)
    {
        var uno = Uno($@"
            ldi r17, 0x04
            out 0x0B, r17    ; PD2 pulled up, PD1 a floating input
            nop
            nop
            {write}
            in r17, 0x09
            in r18, 0x09
            in r19, 0x09
            break");
        uno.RunToBreak();
        var bit = 1 << pin;
        Assert.Multiple(() =>
        {
            Assert.That((uno.Data[17] & bit) != 0 ? 1 : 0, Is.EqualTo(before), "IN in the cycle after the write");
            Assert.That((uno.Data[18] & bit) != 0 ? 1 : 0, Is.EqualTo(after), "IN two cycles after the write");
            Assert.That((uno.Data[19] & bit) != 0 ? 1 : 0, Is.EqualTo(after), "IN three cycles after the write");
        });
    }

    // 32 INs or 16 LDS of PIND: the k-th reads in cycle start + k, or start + 2k + 1
    private static ulong RunTrain(ArduinoUnoSimulation uno, bool lds, int datedAt)
    {
        var train = lds
            ? string.Concat(Enumerable.Range(0, 16).Select(k => $"lds r{k}, 0x29\n"))
            : string.Concat(Enumerable.Range(0, 32).Select(k => $"in r{k}, 0x09\n"));
        uno.WithAsm(train + "break");
        var start = uno.Cpu.Cycles;
        uno.PortD.SetPinValue(2, true, start + (ulong)datedAt);
        uno.RunToBreak();
        return start;
    }

    [TestCase(false, 10, 11, Description = "14.2.4, Figure 14-3, IN: a level reaching PD2 at the start of cycle t reads from cycle t + 1")]
    [TestCase(true, 11, 6, Description = "14.2.4, Figure 14-3, LDS: the LDS whose read is in cycle t still reads the old level; the next one reads the new")]
    [TestCase(true, 10, 5, Description = "14.2.4, Figure 14-3, LDS: the LDS whose read is in cycle t + 1 reads the new level, the one before it (t - 1) the old")]
    public void Mega328Audit5Port_ExternalLevelReadsOneCycleAfterItReachesThePin(bool lds, int datedAt, int firstReadingHigh)
    {
        var uno = new ArduinoUnoSimulation();
        RunTrain(uno, lds, datedAt);
        var count = lds ? 16 : 32;
        var first = Enumerable.Range(0, count).First(k => (uno.Data[k] & 0x04) != 0);
        Assert.That(first, Is.EqualTo(firstReadingHigh));
    }

    [Test(Description = "14.1: \"the direction of one port pin can be changed without unintentionally changing the direction of any other pin with the SBI and CBI instructions. The same applies when changing drive value\"; 14.2.2: \"the SBI instruction can be used to toggle one single bit in a port\"")]
    public void Mega328Audit5Port_SbiAndCbiChangeOneBitOfDdrPortAndPin()
    {
        var uno = Uno(@"
            ldi r16, 0x55
            out 0x0A, r16    ; DDRD
            sbi 0x0A, 1
            cbi 0x0A, 0
            in r17, 0x0A
            ldi r16, 0x0F
            out 0x0B, r16    ; PORTD
            sbi 0x0B, 7
            cbi 0x0B, 2
            in r18, 0x0B
            ldi r16, 0xFF
            out 0x0A, r16
            out 0x0B, r16
            nop
            sbi 0x09, 3      ; PIND: every bit reads 1, only PORTD3 toggles
            in r19, 0x0B
            break");
        uno.RunToBreak();
        Assert.That((uno.Data[17], uno.Data[18], uno.Data[19]), Is.EqualTo(((byte)0x56, (byte)0x8B, (byte)0xF7)));
    }

    [Test(Description = "14.2.3: \"When switching between tri-state ({DDxn, PORTxn} = 0b00) and output high ({DDxn, PORTxn} = 0b11), an intermediate state with either pull-up enabled {DDxn, PORTxn} = 0b01) or output low ({DDxn, PORTxn} = 0b10) must occur\"")]
    public void Mega328Audit5Port_TriStateToOutputHighPassesAnIntermediateState()
    {
        var uno = Uno(@"
            ldi r16, 0x01
            out 0x05, r16
            out 0x04, r16
            ldi r17, 0
            out 0x05, r17
            out 0x04, r17
            out 0x04, r16
            out 0x05, r16
            break");
        uno.RunInstructions(1);
        var states = new List<PinState>();
        for (var i = 0; i < 7; i++)
        {
            uno.RunInstructions(1);
            states.Add(uno.PortB.GetPinState(0));
        }
        Assert.That(states, Is.EqualTo(new[]
        {
            PinState.InputPullup, PinState.High,                         // 00 -> 01 -> 11
            PinState.High, PinState.Low, PinState.Input,                 // (ldi) 11 -> 10 -> 00
            PinState.Low, PinState.High,                                 // 00 -> 10 -> 11
        }));
    }

    // Watchdog in reset mode at 16 ms; the run ends inside the reset time-out of the Uno's fuses (16K CK + 14 CK + 65 ms)
    private static ArduinoUnoSimulation InTheResetTimeOut(int lowFuse)
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = (byte)lowFuse;
        uno.WithAsm(@"
            ldi r16, 0x30
            out 0x04, r16    ; PB5, PB4 outputs
            ldi r16, 0x2C
            out 0x05, r16    ; PB5 high, PB3 and PB2 pulled up
            ldi r16, 0x18
            ldi r17, 0x08
            sts 0x60, r16
            sts 0x60, r17
            loop: rjmp loop");
        uno.RunCycles(400_000);
        return uno;
    }

    [Test(Description = "14.2.1: \"The port pins are tri-stated when reset condition becomes active, even if no clocks are running\"; 14.2.6: \"the pull-up will be disabled during reset\"")]
    public void Mega328Audit5Port_PinsAreTriStatedWithoutPullUpsThroughTheResetTimeOut()
    {
        var uno = InTheResetTimeOut(0xFF);
        Assert.That(uno.Cpu.InReset, Is.True, "the run ends inside the reset time-out");
        Assert.Multiple(() =>
        {
            Assert.That(uno.PortB.GetPinState(5), Is.EqualTo(PinState.Input), "PB5, an output high before the reset");
            Assert.That(uno.PortB.GetPinState(4), Is.EqualTo(PinState.Input), "PB4, an output low before the reset");
            Assert.That(uno.PortB.GetPinState(3), Is.EqualTo(PinState.Input), "PB3, pulled up before the reset");
            Assert.That(uno.PortB.GetPinState(2), Is.EqualTo(PinState.Input), "PB2, pulled up before the reset");
        });
    }

    [Test(Description = "14.3.1 PB0: \"The divided system clock will be output if the CKOUT Fuse is programmed, regardless of the PORTB0 and DDB0 settings. It will also be output during reset\"")]
    public void Mega328Audit5Port_ClkoIsAnOutputThroughTheResetTimeOut()
    {
        var uno = InTheResetTimeOut(0xBF);
        Assert.That(uno.Cpu.InReset, Is.True, "the run ends inside the reset time-out");
        Assert.That(uno.PortB.GetPinState(0), Is.Not.EqualTo(PinState.Input).And.Not.EqualTo(PinState.InputPullup));
    }

    [TestCase(4, Description = "Table 14-7 PC4: DIEOE = PCINT12 • PCIE1 + ADC4D has no TWEN term: with the TWI enabled and PCIE1 clear, SLEEP clamps SDA's digital input in power-down and a pulse sets no PCIF1")]
    [TestCase(5, Description = "Table 14-7 PC5: DIEOE = PCINT13 • PCIE1 + ADC5D has no TWEN term: with the TWI enabled and PCIE1 clear, SLEEP clamps SCL's digital input in power-down and a pulse sets no PCIF1")]
    public void Mega328Audit5Port_TwenDoesNotKeepTheDigitalInputInPowerDown(int pin)
    {
        var uno = new ArduinoUnoSimulation();
        uno.Twi.EventHandler = new NoopTwiEventHandler(uno.Twi);
        uno.PortC.SetPinValue((byte)pin, true);
        uno.WithAsm($@"
            ldi r16, {1 << pin}
            sts 0x6C, r16    ; PCMSK1
            ldi r16, 0x04
            sts 0xBC, r16    ; TWCR: TWEN
            nop
            nop
            nop
            nop
            nop
            nop
            ldi r16, 0x05
            out 0x33, r16    ; SMCR: power-down, SE
            loop: sleep
            rjmp loop");
        uno.RunInstructions(4);
        // Awake, with TWEN, the pulse sets PCIF1
        uno.PortC.SetPinValue((byte)pin, false);
        uno.RunInstructions(6);
        Assert.That(uno.Data[0x3B] & 2, Is.EqualTo(2), "awake: PCIF1");
        uno.PortC.SetPinValue((byte)pin, true);
        uno.RunCycles(50);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep in power-down");
        uno.Cpu.WriteData(0x3B, 7);
        uno.PortC.SetPinValue((byte)pin, false);
        uno.RunCycles(10);
        uno.PortC.SetPinValue((byte)pin, true);
        uno.RunCycles(10);
        Assert.That(uno.Data[0x3B] & 2, Is.Zero);
    }

    [Test(Description = "Table 14-4 PB7: PUOE = DDOE = !INTRC • !EXTCK + AS2, PUOV = DDOV = 0, DIEOV = (INTRC + EXTCK) • !AS2: with AS2 and EXCLK set on the RC oscillator PB7 is not driven, not pulled up and its input is off")]
    public void Mega328Audit5Port_As2WithExclkTakesTheDriverPullUpAndInputOfPb7()
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = 0xE2;
        uno.WithAsm(@"
            ldi r16, 0x60
            sts 0xB6, r16    ; ASSR: AS2, EXCLK
            ldi r16, 0x80
            out 0x04, r16
            out 0x05, r16
            nop
            in r17, 0x04
            in r18, 0x05
            break");
        uno.RunToBreak();
        uno.PortB.SetPinValue(7, true);
        uno.RunCycles(3);
        Assert.Multiple(() =>
        {
            Assert.That(uno.PortB.GetPinState(7), Is.EqualTo(PinState.Input), "DDB7 and PORTB7 1: no driver, no pull-up");
            Assert.That(uno.Data[PINB] & 0x80, Is.Zero, "a level on PB7 is not seen");
            Assert.That((uno.Data[17] & 0x80, uno.Data[18] & 0x80), Is.EqualTo((0x80, 0x80)), "no clock pin: DDB7 and PORTB7 keep what is written");
        });
    }
}
