using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// "When the AS2 bit in ASSR is set (one) to enable asynchronous clocking of Timer/Counter2, pin PB6 is disconnected from
/// the port, and becomes the input of the inverting Oscillator amplifier. In this mode, a crystal Oscillator is connected
/// to this pin, and the pin can not be used as an I/O pin", and for PB7 "When the AS2 bit in ASSR is set (one) and the
/// EXCLK bit is cleared (zero)" (ATmega328P, Alternate Functions of Port B); PG4 and PG3 on the ATmega2560.
/// </summary>
[TestFixture]
public class TimerOscillatorPinsTests
{
    // Writes ASSR, then 0xFF to DDRx and PORTx, and reads DDRx, PORTx and PINx back
    private static (int Ddr, int Port, int Pin) Run(AvrTestSimulation sim, int assr, int pinIo)
    {
        sim.Cpu.Pc = 0;
        sim.WithAsm($@"
            LDI r16, {assr}
            STS 0xB6, r16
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

    [Test(Description = "ATmega328P on its RC oscillator: AS2 takes PB6 and PB7, EXCLK gives PB7 back, AS2 cleared gives both back")]
    public void Uno_As2TakesTheOscillatorPins()
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = 0xE2;
        // "If PB7 is used as a clock pin, DDB7, PORTB7 and PINB7 will all read 0", and the same for PB6
        Assert.That(Run(uno, 0x20, 0x03), Is.EqualTo((0x3F, 0x3F, 0x3F)), "AS2");
        uno.PortB.SetPinValue(6, true);
        uno.RunCycles(4);
        Assert.That(uno.Data[0x23] & 0x40, Is.Zero, "a level on TOSC1 is not seen");
        // Table 14-4 overrides PB7 with AS2 alone (DIEOV "(INTRC + EXTCK) • AS2", AS2 barred): with EXCLK it is no clock pin
        // and keeps its registers, but its driver, pull-up and input are off
        Assert.That(Run(uno, 0x60, 0x03), Is.EqualTo((0xBF, 0xBF, 0x3F)), "AS2 and EXCLK");
        Assert.That(Run(uno, 0x00, 0x03), Is.EqualTo((0xFF, 0xFF, 0xFF)), "AS2 cleared");
    }

    [Test(Description = "ATmega328P: a reset clears AS2 and gives the pins back")]
    public void Uno_ResetGivesThePinsBack()
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = 0xE2;
        Run(uno, 0x20, 0x03);
        uno.Reset();
        Assert.That(Run(uno, 0x00, 0x03), Is.EqualTo((0xFF, 0xFF, 0xFF)));
    }

    [Test(Description = "ATmega2560: AS2 disconnects PG4 and PG3 (PG3 only without EXCLK); DDRG and PORTG keep what is written")]
    public void Mega_As2TakesPg3AndPg4()
    {
        var mega = new ArduinoMegaSimulation();
        Assert.That(Run(mega, 0x20, 0x12), Is.EqualTo((0x3F, 0x3F, 0x27)), "AS2");
        mega.PortG.SetPinValue(4, true);
        mega.RunCycles(4);
        Assert.That(mega.Data[0x32] & 0x10, Is.Zero, "a level on TOSC1 is not seen");
        // Table 13-22: with EXCLK, DIEOV = EXCLK keeps PG4's input on: it reads the level the host holds on it (the external
        // clock), and PG3 is a port pin again
        Assert.That(Run(mega, 0x60, 0x12), Is.EqualTo((0x3F, 0x3F, 0x3F)), "AS2 and EXCLK");
        Assert.That(Run(mega, 0x00, 0x12), Is.EqualTo((0x3F, 0x3F, 0x3F)), "AS2 cleared");
    }
}
