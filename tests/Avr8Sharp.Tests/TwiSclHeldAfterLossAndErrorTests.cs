using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// SCL held low while TWINT is set with 0x38 and 0x00 (from the second datasheet audit of the serial chapters).
/// </summary>
[TestFixture]
public class TwiSclHeldAfterLossAndError : AvrTestBase
{
    const int PINC = 0x26;
    const byte SDA = 4;
    const byte SCL = 5;
    const int TWSR = 0xb9;
    const int TWAR = 0xba;
    const int TWDR = 0xbb;
    const int TWCR = 0xbc;
    const int TWEN = 0x04;
    const int TWSTO = 0x10;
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
    private bool SclLine => (Cpu.Mmio.Data[PINC] & (1 << SCL)) != 0;

    private void Run(int cycles)
    {
        for (var i = 0; i < cycles; i++)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
    }

    private void RunUntil(Func<bool> condition, int limit = 10_000)
    {
        for (var i = 0; i < limit && !condition(); i++) Run(1);
        Assert.That(condition(), Is.True, "condition not met in time");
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

    // The other device pulls SCL low for a while and lets go: true when the line stays low (stretched by this TWI)
    private bool SclStretchedAfterAClock()
    {
        _portC.SetPinValue(SCL, false);
        Run(4);
        _portC.SetPinValue(SCL, true);
        Run(4);
        return !SclLine;
    }

    [Test(Description = "TWI 0x38, ATmega328P 22.5.6 Control Unit: \"As long as the TWINT Flag is set, the SCL line is held low\"; " +
                        "TWCR TWINT: \"While the TWINT Flag is set, the SCL low period is stretched\"; Table 22-2 0x38 with TWINT written: " +
                        "\"2-wire Serial Bus will be released\". A master that lost arbitration in a data byte stretches the winner's next SCL low period until TWINT is written")]
    public void ArbitrationLostInData_SclHeldLowWhileTwintIsSet()
    {
        _portC.SetPinValue(SDA, true);
        _portC.SetPinValue(SCL, true);
        var falls = 0;
        _portC.AddPinInputListener(SCL, level =>
        {
            if (level) return;
            falls++;
            if (falls == 8) _portC.SetPinValue(SDA, false); // ACK of the address, then the winner's zero in data bit 0
        });
        Cpu.WriteData(TWCR, TWEN);
        Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);
        falls = 0;
        Cpu.WriteData(TWDR, 0xA4);
        Cpu.WriteData(TWCR, TWINT | TWEN);
        RunUntil(() => TwintSet);
        Assert.That(Status, Is.EqualTo(0x18));
        Cpu.WriteData(TWDR, 0x80);
        Cpu.WriteData(TWCR, TWINT | TWEN);
        RunUntil(() => TwintSet);
        Assert.That(Status, Is.EqualTo(0x38));

        // The winner clocks on: the rest of the byte, its acknowledge and the next byte's first low period
        var stretched = false;
        for (var clock = 0; clock < 10 && !stretched; clock++) stretched = SclStretchedAfterAClock();
        Assert.That(TwintSet, Is.True);
        Assert.That(stretched, Is.True, "SCL low period stretched while TWINT is set with 0x38");
    }

    [Test(Description = "TWI 0x00, ATmega328P 22.5.6 Control Unit: \"As long as the TWINT Flag is set, the SCL line is held low\"; " +
                        "Table 22-6 0x00 with TWSTO and TWINT written: \"In all cases, the bus is released\". After a bus error the TWI stretches the next SCL low period until the recovery")]
    public void BusError_SclHeldLowWhileTwintIsSet()
    {
        _portC.SetPinValue(SDA, true);
        _portC.SetPinValue(SCL, true);
        Cpu.WriteData(TWAR, 0x84);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        // START, SLA+W 0x84 acknowledged
        _portC.SetPinValue(SDA, false);
        Run(4);
        _portC.SetPinValue(SCL, false);
        Run(4);
        for (var i = 0; i < 8; i++) BusBit(((0x84 << i) & 0x80) != 0);
        BusBit(true);
        Assert.That(Status, Is.EqualTo(0x60));
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        // Two data bits, then a START inside the byte: SDA high, SCL high, SDA falls
        BusBit(true);
        BusBit(false);
        _portC.SetPinValue(SDA, true);
        Run(4);
        _portC.SetPinValue(SCL, true);
        Run(4);
        _portC.SetPinValue(SDA, false);
        Run(4);
        Assert.That(TwintSet, Is.True);
        Assert.That(Status, Is.EqualTo(0x00));

        Assert.That(SclStretchedAfterAClock(), Is.True, "SCL low period stretched while TWINT is set with 0x00");
        Cpu.WriteData(TWCR, TWINT | TWSTO | TWEN);
        Run(1);
        Assert.That(SclLine, Is.True, "released by the recovery");
    }
}
