using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>A master waiting for SCL high (a slave stretching it) stays frozen when SCL rises with PRTWI set.</summary>
[TestFixture]
public class TwiPowerReductionPins
{
    const byte SDA = 4;
    const byte SCL = 5;
    const int PRR = PowerReductionPeripheral.MegaPrr;
    const int PRTWI = 0x80;
    const int TWSR = 0xb9;
    const int TWDR = 0xbb;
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
        var twi = new TwiPeripheral (_cpu, TwiPeripheral.TwiConfig, 16_000_000);
        _ = new PowerReductionPeripheral (_cpu, PRR, null, null, null, null, null, null, null, twi.ClockGate);
        _cpu.WriteData (TWCR, TWEN);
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

    private bool Twint => (_cpu.Mmio.Data[TWCR] & TWINT) != 0;
    private int Status => _cpu.Mmio.Data[TWSR] & 0xf8;

    private void Until (Func<bool> condition)
    {
        for (var i = 0; i < 10_000 && !condition (); i++) Run (1);
        Assert.That (condition (), Is.True, "condition not met in time");
    }

    [Test (Description = "\"The current state of the peripheral is frozen and the I/O registers can not be read or written\" (PRR): SCL released by a stretching slave while PRTWI is set must not lose arbitration nor set TWINT and TWSR")]
    public void SclRiseUnderPrtwiChangesNothing ()
    {
        _cpu.WriteData (TWCR, TWINT | TWSTA | TWEN);
        Until (() => Twint);
        Assert.That (Status, Is.EqualTo (0x08));
        _portC.SetPinValue (SDA, false); // the other side holds SDA low: address bits 0 and the ACK
        _cpu.WriteData (TWDR, 0x00);
        _cpu.WriteData (TWCR, TWINT | TWEN);
        Until (() => Twint);
        Assert.That (Status, Is.EqualTo (0x18));

        _portC.SetPinValue (SCL, false); // a slave stretches the clock
        _cpu.WriteData (TWDR, 0xff);
        _cpu.WriteData (TWCR, TWINT | TWEN);
        Run (300); // the master has let go of SCL for bit 7 and waits for it to rise
        Assert.That (Twint, Is.False);

        _cpu.WriteData (PRR, PRTWI);
        _portC.SetPinValue (SCL, true); // SDA low where the master sends a one
        Run (300);
        Assert.Multiple (() => {
            Assert.That (Twint, Is.False, "TWINT frozen");
            Assert.That (Status, Is.EqualTo (0xf8), "TWSR frozen: 0xF8 between states, since TWINT was written");
        });

        // "Waking up a module ... puts the module in the same state as before shutdown": it takes the rise now and
        // finds SDA low where it sends a one
        _cpu.WriteData (PRR, 0);
        Run (1);
        Assert.That ((Twint, Status), Is.EqualTo ((true, 0x38)));
    }
}
