using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>A TWSTA set on the cycle of another master's repeated START, with the bus busy since its first START.</summary>
[TestFixture]
public class TwiRepeatedStartBusy
{
    const byte SDA = 4;
    const byte SCL = 5;
    const int TWSR = 0xb9;
    const int TWCR = 0xbc;
    const int TWEN = 0x04;
    const int TWSTA = 0x20;
    const int TWINT = 0x80;

    private AvrCpu _cpu = null!;
    private GpioPort _portC = null!;

    [SetUp]
    public void SetUp ()
    {
        _cpu = new AvrCpu (new ushort[0x100], 2048);
        _portC = new GpioPort (_cpu, GpioPort.PortCConfig);
        _ = new TwiPeripheral (_cpu, TwiPeripheral.TwiConfig, 16_000_000);
        _cpu.WriteData (TWCR, TWEN);
        // The other master and the pull-ups, from outside
        _portC.SetPinValue (SDA, true);
        _portC.SetPinValue (SCL, true);
        Run (10);
    }

    private void Run (int cycles)
    {
        for (var i = 0; i < cycles; i++) {
            _cpu.Cycles++;
            _cpu.Tick ();
        }
    }

    private bool StartTaken => (_cpu.Mmio.Data[TWCR] & TWINT) != 0 && (_cpu.Mmio.Data[TWSR] & 0xf8) == 0x08;

    [Test (Description = "\"if the bus is not free, the TWI waits until a STOP condition is detected\" (TWSTA): another master's repeated START does not free the bus, even on the cycle TWSTA is written")]
    public void TwstaOnTheCycleOfAnotherMastersRepeatedStartWaits ()
    {
        // The other master: START, one SCL period, then a repeated START
        _portC.SetPinValue (SDA, false);
        Run (10);
        _portC.SetPinValue (SCL, false);
        Run (10);
        _portC.SetPinValue (SDA, true);
        Run (10);
        _portC.SetPinValue (SCL, true);
        Run (10);
        // TWSTA written now is acted on by the TWI next cycle (a clock event), the cycle of the repeated START
        _cpu.WriteData (TWCR, TWINT | TWSTA | TWEN);
        _cpu.Cycles++;
        _portC.SetPinValue (SDA, false); // repeated START: the bus has been busy since the first one
        _cpu.Tick ();
        Run (500);
        Assert.That (StartTaken, Is.False, "no STOP was seen: the START must wait");
    }

    [Test (Description = "Control: TWSTA one cycle after the same repeated START waits")]
    public void TwstaOneCycleAfterAnotherMastersRepeatedStartWaits ()
    {
        _portC.SetPinValue (SDA, false);
        Run (10);
        _portC.SetPinValue (SCL, false);
        Run (10);
        _portC.SetPinValue (SDA, true);
        Run (10);
        _portC.SetPinValue (SCL, true);
        Run (10);
        _portC.SetPinValue (SDA, false);
        Run (1);
        _cpu.WriteData (TWCR, TWINT | TWSTA | TWEN);
        Run (500);
        Assert.That (StartTaken, Is.False);
    }
}
