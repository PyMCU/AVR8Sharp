using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// DIDR and the other terms of a pin's digital input enable. ATmega328P Table 14-8, PC0: "DIEOE = PCINT8 • PCIE1 + ADC0D",
/// "DIEOV = PCINT8 • PCIE1", against DIDR0: "The corresponding PIN Register bit will always read as zero when this bit is
/// set". The row gives the pad's logic and wins: an enabled pin change interrupt keeps the input.
/// </summary>
[TestFixture]
public class DigitalInputDisableTests
{
    [Test(Description = "Uno: DIDR0 bit 0 set: PINC0 reads 0; with PCINT8 and PCIE1 set as well it reads the pin")]
    public void Uno_DidrAndPinChange()
    {
        var uno = new ArduinoUnoSimulation();
        uno.PortC.SetPinValue(0, true);
        uno.Cpu.WriteData(0x7E, 0x01);   // DIDR0: ADC0D
        uno.RunCycles(2);
        Assert.That(uno.Data[0x26] & 0x01, Is.Zero, "DIDR0 alone");
        uno.Cpu.WriteData(0x6C, 0x01);   // PCMSK1: PCINT8
        uno.Cpu.WriteData(0x68, 0x02);   // PCICR: PCIE1
        uno.RunCycles(2);
        Assert.That(uno.Data[0x26] & 0x01, Is.EqualTo(0x01), "with the pin change interrupt enabled");
    }

    // ATtiny25/45/85 Table 10-5, PB2: "DIEOE = PCINT2 • PCIE + ADC1D + USISIE", DIEOV printed "ADC1D" without the bar it
    // needs (as printed, setting ADC1D would turn the input on): read as the ATtiny24/44/84's and the megas' form of the
    // same row, DIEOV = PCINT2 • PCIE + USISIE, so USISIE keeps the input as the pin change term does
    [Test(Description = "ATtiny85: DIDR0 ADC1D set on the USI's clock pin PB2: PINB2 reads 0, and reads the pin with USISIE set")]
    public void Attiny85_UsisieKeepsTheUsiClockPin()
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(2, true);
        tiny.Cpu.WriteData(0x34, 0x04);   // DIDR0: ADC1D
        tiny.RunCycles(2);
        Assert.That(tiny.Data[0x36] & 0x04, Is.Zero, "ADC1D alone");
        tiny.Cpu.WriteData(0x2D, 0x80);   // USICR: USISIE
        tiny.RunCycles(2);
        Assert.That(tiny.Data[0x36] & 0x04, Is.EqualTo(0x04), "with USISIE");
        tiny.Cpu.WriteData(0x2D, 0x00);
        tiny.RunCycles(2);
        Assert.That(tiny.Data[0x36] & 0x04, Is.Zero, "USISIE cleared");
    }

    [Test(Description = "ATtiny85: an enabled INT0 keeps PB2's input with ADC1D set, as the ATtiny84's row \"PCINT10 • PCIE1 + INT0\" gives it")]
    public void Attiny85_Int0KeepsPb2()
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(2, true);
        tiny.Cpu.WriteData(0x34, 0x04);   // DIDR0: ADC1D
        tiny.Cpu.WriteData(0x5B, 0x40);   // GIMSK: INT0
        tiny.RunCycles(2);
        Assert.That(tiny.Data[0x36] & 0x04, Is.EqualTo(0x04));
    }
}
