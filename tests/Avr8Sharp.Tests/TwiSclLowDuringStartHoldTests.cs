using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Twi.cs SclChanged, wire stage 10: another master pulls SCL low while this one holds its START (SDA low, SCL high,
/// waiting half a period before it pulls SCL low itself). This master starts its low period at that edge and keeps SCL
/// low after the other lets go, then raises 0x08.
/// </summary>
[TestFixture(false)]
[TestFixture(true)]
public class TwiSclLowDuringStartHold(bool mega2560) : AvrTestBase
{
    const int TWSR = 0xb9;
    const int TWBR = 0xb8;
    const int TWCR = 0xbc;
    const int TWEN = 0x04;
    const int TWSTA = 0x20;
    const int TWINT = 0x80;

    private GpioPort _port = null!;
    private TwiPeripheral _twi = null!;
    private byte _sda, _scl;

    protected override void SetupPeripherals()
    {
        _port = new GpioPort(Cpu, mega2560 ? GpioPort.Mega2560PortDConfig : GpioPort.PortCConfig);
        _twi = new TwiPeripheral(Cpu, mega2560 ? TwiPeripheral.Mega2560TwiConfig : TwiPeripheral.TwiConfig, DefaultFreq);
        (_sda, _scl) = mega2560 ? ((byte)1, (byte)0) : ((byte)4, (byte)5);
        _port.SetPinValue(_sda, true);
        _port.SetPinValue(_scl, true);
    }

    private void Run(int cycles)
    {
        for (var i = 0; i < cycles; i++) { Cpu.Cycles++; Cpu.Tick(); }
    }

    [Test(Description = "22.4 (ATmega2560 24.4) Multi-master Bus Systems: \"all masters listen to the SCL line, effectively starting to count their SCL high and low time-out periods when the combined SCL line goes high or low\". Another master pulls SCL low during this master's START hold (TWBR 8, period 32, half 16): this master's low period starts at that edge, so SCL stays low after the other lets go")]
    public void OtherMasterPullsSclLowDuringTheStartHold_LowPeriodStartsThere()
    {
        Cpu.WriteData(TWBR, 8); // SCL period 16 + 2 * 8 = 32 cycles, half 16
        Cpu.WriteData(TWCR, TWEN);
        Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
        Run(4);
        Assert.That(_port.GetPinState(_sda), Is.EqualTo(PinState.Low), "START: SDA pulled low");
        Assert.That(_port.GetPinState(_scl), Is.Not.EqualTo(PinState.Low), "SCL still high in the hold");

        _port.SetPinValue(_scl, false); // the other master's SCL falls, before this one's hold of 16 cycles is over
        Run(2);
        _port.SetPinValue(_scl, true);  // and it lets go again
        Run(1);
        Assert.That(_port.GetPinState(_scl), Is.EqualTo(PinState.Low), "this master pulls SCL low from the other's fall");
        Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.Zero);
        for (var i = 0; i < 100 && (Cpu.Mmio.Data[TWCR] & TWINT) == 0; i++) Run(1);
        Assert.That(Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo(0x08));
    }
}
