using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The SCL hold of 0x38 and 0x00 when a sleep mode that stops clkI/O begins before the next SCL low period (fourth datasheet
/// audit, ATmega328P 22.5.5 against 22.7.3 and 10.5). The datasheet does not decide it: "As long as the TWINT Flag is set, the
/// SCL line is held low" (Control Unit), against "In all sleep modes other than Idle mode, the clock system to the TWI is
/// turned off" (22.7.3) and Power-down, where only "the 2-wire Serial Interface address watch" continues (10.5). The
/// emulator's choice: the hold needs no clkI/O, as the address match's hold of SCL during the wake-up does not ("the TWI
/// will hold the SCL clock low during the wake up", Address Match Unit), so the next SCL low period is held asleep in
/// all three cases.
/// </summary>
[TestFixture]
public class TwiSclHoldInSleep : AvrTestBase
{
    const int PINC = 0x26;
    const byte SDA = 4;
    const byte SCL = 5;
    const int TWSR = 0xb9;
    const int TWAR = 0xba;
    const int TWDR = 0xbb;
    const int TWCR = 0xbc;
    const int TWEN = 0x04;
    const int TWSTA = 0x20;
    const int TWEA = 0x40;
    const int TWINT = 0x80;

    private GpioPort _portC = null!;
    private TwiPeripheral _twi = null!;

    protected override void SetupPeripherals()
    {
        _portC = new GpioPort(Cpu, GpioPort.PortCConfig);
        _twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
    }

    private int Status => Cpu.Mmio.Data[TWSR] & 0xf8;
    private bool TwintSet => (Cpu.Mmio.Data[TWCR] & TWINT) != 0;
    private bool SclHeld => _portC.GetPinState(SCL) == PinState.Low;

    private void Run(int n) { for (var i = 0; i < n; i++) { Cpu.Cycles++; Cpu.Tick(); } }

    private void BusBit(bool level)
    {
        _portC.SetPinValue(SDA, level); Run(4);
        _portC.SetPinValue(SCL, true); Run(4);
        _portC.SetPinValue(SCL, false); Run(4);
    }

    private void Fall() { _portC.SetPinValue(SCL, false); Run(4); }
    private void Rise() { _portC.SetPinValue(SCL, true); Run(4); }

    [Test(Description = "0x38 after a loss in a data byte, sleep begun before the next SCL fall: the fall asleep is held, and SCL stays low after the wake-up, TWINT still set")]
    public void LostInData_HoldTakenAsleep()
    {
        _portC.SetPinValue(SDA, true);
        _portC.SetPinValue(SCL, true);
        var falls = 0;
        Action<bool> l = level => { if (!level && ++falls == 8) _portC.SetPinValue(SDA, false); };
        _portC.AddPinInputListener(SCL, l);
        Cpu.WriteData(TWCR, TWEN);
        Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
        for (var i = 0; i < 1000 && !TwintSet; i++) Run(1);
        falls = 0;
        Cpu.WriteData(TWDR, 0xA4);
        Cpu.WriteData(TWCR, TWINT | TWEN);
        for (var i = 0; i < 1000 && !TwintSet; i++) Run(1);
        Assert.That(Status, Is.EqualTo(0x18));
        _portC.RemovePinInputListener(SCL, l);
        Cpu.WriteData(TWDR, 0x80);
        Cpu.WriteData(TWCR, TWINT | TWEN);
        for (var i = 0; i < 1000 && !TwintSet; i++) Run(1);
        Assert.That(Status, Is.EqualTo(0x38));
        Assert.That(SclHeld, Is.False, "SCL high at the losing bit");
        _twi.ClockGate.SetStoppedBySleep(true);
        Fall();
        Rise();
        var heldAsleep = SclHeld;
        _twi.ClockGate.SetStoppedBySleep(false);
        Fall();
        Rise();
        Assert.Multiple(() =>
        {
            Assert.That(heldAsleep, Is.True);
            Assert.That(SclHeld, Is.True);
            Assert.That(TwintSet, Is.True);
        });
    }

    [Test(Description = "0x00, sleep begun before the next SCL fall: after a START inside a data byte, and after a STOP inside a data byte and a new START on the free bus, the fall asleep is held")]
    public void BusError_HoldAsleep([Values] bool byStart)
    {
        _portC.SetPinValue(SDA, true);
        _portC.SetPinValue(SCL, true);
        Cpu.WriteData(TWAR, 0x84);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        _portC.SetPinValue(SDA, false); Run(4); Fall();
        for (var i = 0; i < 8; i++) BusBit(((0x84 << i) & 0x80) != 0);
        BusBit(true);
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        BusBit(true); BusBit(false);
        if (byStart)
        {
            _portC.SetPinValue(SDA, true); Run(4); Rise(); _portC.SetPinValue(SDA, false); Run(4);
        }
        else
        {
            _portC.SetPinValue(SDA, false); Run(4); Rise(); _portC.SetPinValue(SDA, true); Run(4);
            _portC.SetPinValue(SDA, false); Run(4); // a new START on the free bus
        }
        Assert.That(Status, Is.EqualTo(0x00));
        Assert.That(TwintSet, Is.True);
        _twi.ClockGate.SetStoppedBySleep(true);
        Fall();
        Rise();
        Assert.That(SclHeld, Is.True);
    }
}
