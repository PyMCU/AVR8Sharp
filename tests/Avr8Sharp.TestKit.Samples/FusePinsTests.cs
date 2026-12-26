using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The port pins the fuses give to the chip's reset and clock: on the ATmega328P "If PB7 is used as a clock pin, DDB7,
/// PORTB7 and PINB7 will all read 0", the same for PB6, and "If PC6 is used as a reset pin, DDC6, PORTC6 and PINC6 will
/// all read 0"; on the ATtinies "output driver and digital input are deactivated when the pin is used as the RESET pin"
/// and a clock pin "can not be used as an I/O pin".
/// </summary>
[TestFixture]
public class FusePinsTests
{
    // Writes 0xFF to DDRx and PORTx by instruction and reads DDRx, PORTx and PINx back into r17, r18 and r19
    private static (int Ddr, int Port, int Pin) WriteAndRead(AvrTestSimulation sim, int pinIo)
    {
        sim.Cpu.Pc = 0;
        sim.WithAsm($@"
            LDI r16, 0xFF
            OUT {pinIo + 1}, r16
            OUT {pinIo + 2}, r16
            NOP
            IN r17, {pinIo + 1}
            IN r18, {pinIo + 2}
            IN r19, {pinIo}
            BREAK
        ");
        sim.RunToBreak();
        return (sim.Data[17], sim.Data[18], sim.Data[19]);
    }

    private const int UnoPinB = 0x03, UnoPinC = 0x06, MegaPinE = 0x0C, TinyPinB = 0x16;

    [TestCase(0xFF, 0xDE, 0x3F, 0x3F, TestName = "Uno fuses (crystal, RSTDISBL unprogrammed): PB7, PB6 and PC6 read 0")]
    [TestCase(0xE2, 0xDE, 0xFF, 0x3F, TestName = "Calibrated RC oscillator: PB6 and PB7 back, PC6 still the reset pin")]
    [TestCase(0xE0, 0xDE, 0xBF, 0x3F, TestName = "External clock: PB6 is XTAL1, PB7 an I/O pin")]
    [TestCase(0xE3, 0x5E, 0xFF, 0x7F, TestName = "128 kHz oscillator, RSTDISBL programmed: every pin back")]
    public void Uno_RegistersOfTakenPinsReadZero(int lowFuse, int highFuse, int portB, int portC)
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = (byte)lowFuse;
        uno.SelfProgramming.HighFuse = (byte)highFuse;
        Assert.That(WriteAndRead(uno, UnoPinB), Is.EqualTo((portB, portB, portB)), "DDRB, PORTB, PINB");
        Assert.That(WriteAndRead(uno, UnoPinC), Is.EqualTo((portC, portC, portC)), "DDRC, PORTC, PINC");
    }

    [Test(Description = "Uno: a level a host puts on PB6 (XTAL1) or PC7 (no such pin) is not seen in PINx and raises no pin change interrupt")]
    public void Uno_HostLevelOnATakenOrMissingPinIsNotSeen()
    {
        var uno = new ArduinoUnoSimulation();
        uno.Cpu.WriteData(0x6B, 0x40);   // PCMSK0: PCINT6
        uno.Cpu.WriteData(0x68, 0x01);   // PCICR: PCIE0
        uno.PortB.SetPinValue(6, true);
        uno.PortC.SetPinValue(7, true);
        uno.RunCycles(10);
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[0x23] & 0x40, Is.Zero, "PINB6");
            Assert.That(uno.Data[0x26] & 0x80, Is.Zero, "PINC7");
            Assert.That(uno.Data[0x3B], Is.Zero, "PCIFR");
        });

        // Freed by the fuse, the pin is an ordinary one again
        uno.SelfProgramming.LowFuse = 0xE2;
        uno.PortB.SetPinValue(6, false);
        uno.PortB.SetPinValue(6, true);
        uno.RunCycles(10);
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[0x23] & 0x40, Is.EqualTo(0x40), "PINB6 once the RC oscillator is selected");
            Assert.That(uno.Data[0x3B], Is.EqualTo(1), "PCIF0");
        });
    }

    [TestCase(0xE2, 0xDF, 0x1F, TestName = "ATtiny85 default fuses: PB5 is RESET")]
    [TestCase(0xE2, 0x5F, 0x3F, TestName = "ATtiny85 with RSTDISBL programmed: every pin")]
    // Table 10-4 has no override for XTAL1, CLKI or XTAL2: the text takes the driver, the input and the pull-up (PORTBn) stay
    [TestCase(0xE0, 0xDF, 0x1F, TestName = "ATtiny85 external clock: PB3 is CLKI")]
    [TestCase(0xFF, 0xDF, 0x1F, TestName = "ATtiny85 crystal: PB3 and PB4 are XTAL1 and XTAL2")]
    [TestCase(0xE1, 0xDF, 0x1F, TestName = "ATtiny85 PLL clock, from the RC oscillator: PB3 and PB4 are I/O pins")]
    public void Attiny85_TakenPinsAreNotDrivenAndReadZero(int lowFuse, int highFuse, int pin)
    {
        var tiny = new ATtiny85Simulation();
        tiny.SelfProgramming.LowFuse = (byte)lowFuse;
        tiny.SelfProgramming.HighFuse = (byte)highFuse;
        // The ATtinies' texts do not say DDBn and PORTBn read 0: they keep what is written
        Assert.That(WriteAndRead(tiny, TinyPinB), Is.EqualTo((0x3F, 0x3F, pin)));
        Assert.That(tiny.PortB.GetPinState(5), (highFuse & 0x80) != 0 ? Is.Not.EqualTo(PinState.High) : Is.EqualTo(PinState.High), "PB5 driven");
    }

    [Test(Description = "ATtiny84: PB3 is RESET, PB0 and PB1 are free with the RC oscillator and taken by a crystal")]
    public void Attiny84_TakenPins()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        Assert.That(WriteAndRead(tiny, TinyPinB), Is.EqualTo((0x0F, 0x0F, 0x07)), "default fuses");
        var crystal = ATtinyX4Simulation.ATtiny84();
        crystal.SelfProgramming.LowFuse = 0xFF;
        Assert.That(WriteAndRead(crystal, TinyPinB), Is.EqualTo((0x0F, 0x0F, 0x04)), "crystal");
    }

    [Test(Description = "ATtiny13A: PB5 is RESET; an external clock on PB3 (CLKI) leaves the port alone, as its override table says")]
    public void Attiny13_TakenPins()
    {
        var tiny = new ATtiny13Simulation();
        Assert.That(WriteAndRead(tiny, TinyPinB), Is.EqualTo((0x3F, 0x3F, 0x1F)), "default fuses");
        var external = new ATtiny13Simulation();
        external.SelfProgramming.LowFuse = 0x78;
        external.SelfProgramming.HighFuse = 0xFE;
        Assert.That(WriteAndRead(external, TinyPinB), Is.EqualTo((0x3F, 0x3F, 0x3F)), "external clock, RSTDISBL programmed");
    }

    // "The divided system clock will be output if the CKOUT Fuse is programmed, regardless of the PORTB0 and DDB0 settings"
    [TestCase(0xFF, TestName = "Uno CKOUT, DDRB and PORTB written 0xFF")]
    [TestCase(0x00, TestName = "Uno CKOUT, DDRB and PORTB written 0x00")]
    public void Uno_CkoutTakesPb0(int written)
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = 0xBF;
        uno.WithAsm($@"
            LDI r16, {written}
            OUT 0x04, r16
            OUT 0x05, r16
            NOP
            IN r17, 0x04
            IN r18, 0x05
            IN r19, 0x03
            BREAK
        ");
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[17] & 1, Is.EqualTo(written & 1), "DDB0 keeps what is written");
            Assert.That(uno.Data[18] & 1, Is.EqualTo(written & 1), "PORTB0 keeps what is written");
            Assert.That(uno.Data[19] & 1, Is.Zero, "PINB0");
            Assert.That(uno.PortB.GetPinState(0), Is.EqualTo(PinState.Low), "PB0 is an output the port does not drive");
        });
    }

    [Test(Description = "ATtiny85 CKOUT on PB4 with the RC oscillator; a crystal holds PB4 as XTAL2 and gives no clock output")]
    public void Attiny85_Ckout()
    {
        var tiny = new ATtiny85Simulation();
        tiny.SelfProgramming.LowFuse = 0xA2;
        Assert.That(WriteAndRead(tiny, TinyPinB), Is.EqualTo((0x3F, 0x3F, 0x0F)));
        Assert.That(tiny.PortB.GetPinState(4), Is.EqualTo(PinState.Low), "PB4 is CLKO");
        var crystal = new ATtiny85Simulation();
        crystal.SelfProgramming.LowFuse = 0xBF;
        Assert.That(WriteAndRead(crystal, TinyPinB), Is.EqualTo((0x3F, 0x3F, 0x1F)));
        Assert.That(crystal.PortB.GetPinState(4), Is.Not.EqualTo(PinState.Low).And.Not.EqualTo(PinState.High), "PB4 is XTAL2");
    }

    [Test(Description = "Mega CKOUT on PE7")]
    public void Mega_CkoutTakesPe7()
    {
        var mega = new ArduinoMegaSimulation();
        Assert.That(WriteAndRead(mega, MegaPinE).Pin, Is.EqualTo(0xFF), "CKOUT unprogrammed");
        var clockOut = new ArduinoMegaSimulation();
        clockOut.SelfProgramming.LowFuse = 0xBF;
        Assert.That(WriteAndRead(clockOut, MegaPinE), Is.EqualTo((0xFF, 0xFF, 0x7F)));
    }

    // avr-gcc 8.5 -Os for the ATmega328P:
    //   DDRB = 0xFF; PORTB = 0xFF; DDRC = 0xFF; PORTC = 0xFF; nop;
    //   GPIOR0 = DDRB; GPIOR1 = PORTB; GPIOR2 = PINB; and DDRC, PORTC, PINC to 0x100, 0x101, 0x102; for (;;);
    private const string PortsReadBack = """
        :100000000C9434000C943E000C943E000C943E0082
        :100010000C943E000C943E000C943E000C943E0068
        :100020000C943E000C943E000C943E000C943E0058
        :100030000C943E000C943E000C943E000C943E0048
        :100040000C943E000C943E000C943E000C943E0038
        :100050000C943E000C943E000C943E000C943E0028
        :100060000C943E000C943E0011241FBECFEFD8E04C
        :10007000DEBFCDBF0E9440000C9456000C940000DF
        :100080008FEF84B985B987B988B9000084B18EBB78
        :1000900085B18ABD83B18BBD87B18093000188B1E2
        :1000A0008093010186B180930201FFCFF894FFCFC6
        :00000001FF
        """;

    [Test(Description = "Uno firmware: with the Uno's fuses PB6, PB7 (the crystal) and PC6 (RESET) read 0 in all three registers")]
    public void Uno_FirmwareReadsTheTakenPinsAsZero()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithHex(PortsReadBack);
        uno.RunMilliseconds(1);
        Assert.Multiple(() =>
        {
            Assert.That(new[] { uno.Data[0x3E], uno.Data[0x4A], uno.Data[0x4B] }, Is.EqualTo(new byte[] { 0x3F, 0x3F, 0x3F }), "DDRB, PORTB, PINB");
            Assert.That(new[] { uno.Data[0x100], uno.Data[0x101], uno.Data[0x102] }, Is.EqualTo(new byte[] { 0x3F, 0x3F, 0x3F }), "DDRC, PORTC, PINC");
        });
    }
}
