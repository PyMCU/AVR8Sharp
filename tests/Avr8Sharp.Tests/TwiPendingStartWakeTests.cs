using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// A START waiting for the bus ("if the bus is not free, the TWI waits until a STOP condition is detected", TWSTA)
/// while the TWI's clock is stopped, by a sleep that stops clkI/O or by PRTWI. The START and STOP detectors follow the
/// bus without a clock; the START goes out when the clock runs again, if the bus is free then.
/// </summary>
[TestFixture]
public class TwiPendingStartWake
{
    const byte SDA = 4;
    const byte SCL = 5;
    const int PRR = PowerReductionPeripheral.MegaPrr;
    const int PRTWI = 0x80;
    const int TWSR = 0xb9;
    const int TWCR = 0xbc;
    const int TWEN = 0x04;
    const int TWSTA = 0x20;
    const int TWINT = 0x80;

    private AvrCpu _cpu = null!;
    private GpioPort _portC = null!;
    private TwiPeripheral _twi = null!;
    private bool _sdaPulled;

    [SetUp]
    public void SetUp ()
    {
        _cpu = new AvrCpu (new ushort[0x100], 2048);
        _portC = new GpioPort (_cpu, GpioPort.PortCConfig);
        _twi = new TwiPeripheral (_cpu, TwiPeripheral.TwiConfig, 16_000_000);
        _ = new PowerReductionPeripheral (_cpu, PRR, null, null, null, null, null, null, null, _twi.ClockGate);
        _cpu.WriteData (TWCR, TWEN);
        _portC.SetPinValue (SDA, true);
        _portC.SetPinValue (SCL, true);
        Run (10);
        // The other master takes the bus: START, then SCL low
        _portC.SetPinValue (SDA, false);
        Run (10);
        _portC.SetPinValue (SCL, false);
        Run (10);
        // This one wants it too: the START waits for the STOP
        _cpu.WriteData (TWCR, TWINT | TWSTA | TWEN);
        Run (100);
        Assert.That (Twint, Is.False);
        _sdaPulled = false;
        _portC.AddPinInputListener (SDA, level => { if (!level && _portC.GetPinState (SDA) == PinState.Low) _sdaPulled = true; });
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

    private void OtherMasterStop ()
    {
        _portC.SetPinValue (SDA, false);
        Run (5);
        _portC.SetPinValue (SCL, true);
        Run (5);
        _portC.SetPinValue (SDA, true);
        Run (10);
    }

    private void OtherMasterStart ()
    {
        _portC.SetPinValue (SDA, false);
        Run (10);
        _portC.SetPinValue (SCL, false);
        Run (10);
    }

    private void StartGoesOut ()
    {
        for (var i = 0; i < 1000 && !Twint; i++) Run (1);
        Assert.Multiple (() => {
            Assert.That ((Twint, Status), Is.EqualTo ((true, 0x08)));
            Assert.That (_sdaPulled, Is.True, "this TWI pulled SDA low for its START");
        });
    }

    [Test (Description = "Asleep (clkI/O stopped) through the other master's STOP: nothing is driven, and the START goes out at the wake-up")]
    public void StopSeenAsleep_StartAtTheWakeUp ()
    {
        _twi.ClockGate.SetStoppedBySleep (true);
        OtherMasterStop ();
        Run (500);
        Assert.That ((Twint, _sdaPulled), Is.EqualTo ((false, false)), "no clock, nothing driven");

        _twi.ClockGate.SetStoppedBySleep (false);
        StartGoesOut ();
    }

    [Test (Description = "With PRTWI set through the other master's STOP: nothing is driven, and the START goes out when PRTWI is cleared")]
    public void StopSeenUnderPrtwi_StartWhenCleared ()
    {
        _cpu.WriteData (PRR, PRTWI);
        OtherMasterStop ();
        Run (500);
        Assert.That ((Twint, _sdaPulled), Is.EqualTo ((false, false)), "no clock, nothing driven");

        _cpu.WriteData (PRR, 0);
        StartGoesOut ();
    }

    [Test (Description = "Asleep through a STOP and a new START of the other master: at the wake-up the bus is busy, and the START waits for the next STOP")]
    public void BusBusyAgainAtTheWakeUp_WaitsForTheStop ()
    {
        _twi.ClockGate.SetStoppedBySleep (true);
        OtherMasterStop ();
        OtherMasterStart ();
        _twi.ClockGate.SetStoppedBySleep (false);
        Run (500);
        Assert.That ((Twint, _sdaPulled), Is.EqualTo ((false, false)), "the bus is busy");

        OtherMasterStop ();
        StartGoesOut ();
    }
}
