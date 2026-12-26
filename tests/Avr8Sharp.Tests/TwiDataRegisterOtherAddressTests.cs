using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// TWDR of a TWI that is not addressed (from the third datasheet audit of the TWI chapter, ATmega328P 22.9.4).
/// </summary>
[TestFixture]
public class TwiDataRegisterOtherAddress : AvrTestBase
{
    const int PINC = 0x26;
    const byte SDA = 4;
    const byte SCL = 5;
    const int TWSR = 0xb9;
    const int TWAR = 0xba;
    const int TWDR = 0xbb;
    const int TWCR = 0xbc;
    const int TWEN = 0x04;
    const int TWEA = 0x40;
    const int TWINT = 0x80;

    private GpioPort _portC = null!;
    private TwiPeripheral _twi = null!;

    protected override void SetupPeripherals()
    {
        _portC = new GpioPort(Cpu, GpioPort.PortCConfig);
        _twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
    }

    private void Run(int cycles)
    {
        for (var i = 0; i < cycles; i++)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
    }

    private void BusBit(bool level)
    {
        _portC.SetPinValue(SDA, level);
        Run(4);
        _portC.SetPinValue(SCL, true);
        Run(4);
        _portC.SetPinValue(SCL, false);
        Run(4);
    }

    [Test(Description = "22.9.4 TWDR: \"While data is shifted out, data on the bus is simultaneously shifted in. TWDR always contains the last " +
                        "byte present on the bus, except after a wake up from a sleep mode by the TWI interrupt\"; 22.5.3: the Bus Interface " +
                        "Unit's \"Data and Address Shift Register (TWDR)\"; 22.5.4: \"The Address Match unit checks if received address bytes " +
                        "match\". An enabled TWI that is not called receives another slave's SLA+W: TWDR holds it")]
    public void NotAddressedSlave_TwdrHoldsTheAddressOnTheBus()
    {
        _portC.SetPinValue(SDA, true);
        _portC.SetPinValue(SCL, true);
        Cpu.WriteData(TWAR, 0x84); // own address 0x42
        Cpu.WriteData(TWCR, TWEN | TWEA);
        Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0xff));

        // START, SLA+W 0x90 for another slave, its ninth bit left high: nobody answers
        _portC.SetPinValue(SDA, false);
        Run(4);
        _portC.SetPinValue(SCL, false);
        Run(4);
        for (var i = 0; i < 8; i++) BusBit(((0x90 << i) & 0x80) != 0);
        BusBit(true);

        Assert.Multiple(() =>
        {
            Assert.That(Cpu.ReadData(TWCR) & TWINT, Is.Zero, "not addressed: no TWINT");
            Assert.That(Cpu.ReadData(TWSR) & 0xf8, Is.EqualTo(0xf8));
            Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0x90), "the last byte present on the bus");
        });
    }

    [Test(Description = "The data bytes of a transfer between other devices are not taken: after another slave's SLA+W 0x90, acknowledged by it, and a data byte 0x5A, TWDR still holds the address")]
    public void NotAddressedSlave_DataOfOtherDevicesNotTaken()
    {
        _portC.SetPinValue(SDA, true);
        _portC.SetPinValue(SCL, true);
        Cpu.WriteData(TWAR, 0x84);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        _portC.SetPinValue(SDA, false);
        Run(4);
        _portC.SetPinValue(SCL, false);
        Run(4);
        for (var i = 0; i < 8; i++) BusBit(((0x90 << i) & 0x80) != 0);
        BusBit(false); // the other slave's ACK
        for (var i = 0; i < 8; i++) BusBit(((0x5A << i) & 0x80) != 0);
        BusBit(false);
        Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0x90));
    }

    [Test(Description = "TWEA clear, \"virtually disconnected\": the TWI does not follow the address byte, TWDR keeps its value")]
    public void TweaClear_TwdrKept()
    {
        _portC.SetPinValue(SDA, true);
        _portC.SetPinValue(SCL, true);
        Cpu.WriteData(TWAR, 0x84);
        Cpu.WriteData(TWCR, TWEN);
        _portC.SetPinValue(SDA, false);
        Run(4);
        _portC.SetPinValue(SCL, false);
        Run(4);
        for (var i = 0; i < 8; i++) BusBit(((0x90 << i) & 0x80) != 0);
        BusBit(true);
        Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0xff));
    }

    [Test(Description = "Byte path: an address for another device given by SimulateIncomingAddress is in TWDR too")]
    public void BytePath_OtherAddressInTwdr()
    {
        Cpu.WriteData(TWAR, 0x84);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        Assert.That(_twi.SimulateIncomingAddress(0x48, false), Is.False);
        Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0x91));
    }
}
