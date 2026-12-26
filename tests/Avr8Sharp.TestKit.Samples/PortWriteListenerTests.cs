using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>A listener of a port's outputs that feeds back into the port from inside its call.</summary>
[TestFixture]
public class PortWriteListenerTests
{
    [Test(Description = "A PORTB write whose listener selects the SPI slave: PINB4 (MISO, now an output) reads the slave's output")]
    public void ListenerChangingDirection_PinRegisterUsesTheDirectionAsItIsNow()
    {
        var uno = new ArduinoUnoSimulation();
        var cpu = uno.Cpu;
        uno.PortB.SetPinValue(2, true);   // SS high: not selected
        cpu.WriteData(0x24, 0x11);        // DDRB: PB0 and PB4 (MISO) outputs
        cpu.WriteData(0x25, 0x11);        // PORTB0, PORTB4
        cpu.WriteData(0x4C, 0x40);        // SPCR: SPE, slave
        // MISO is forced to an input while not selected: PORTB4 pulls it up
        Assert.That(uno.Data[0x23] & 0x10, Is.EqualTo(0x10));
        // A host chip-select: PB0 low selects the slave
        uno.PortB.AddListener((value, _) => { if ((value & 0x01) == 0) uno.PortB.SetPinValue(2, false); });
        cpu.WriteData(0x25, 0x10);        // PB0 low
        var miso = uno.PortB.GetPinState(4);
        Assert.That(miso, Is.EqualTo(PinState.Low), "MISO drives the slave's first bit, 0");
        Assert.That(uno.Data[0x23] & 0x10, Is.Zero, "PINB4 reads the level MISO drives");
    }
}
