using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Cells of Tables 22-2 and 22-6 of the ATmega328P datasheet (2-wire Serial Interface) that the fifth audit pass found
/// pinned only in part: the 0x38 row with TWEA set (the X cell the other way), and the bus error recovery on the pins
/// watched cycle by cycle for a STOP.
/// </summary>
[TestFixture]
public class TwiStatusTableRowsFifthPass : AvrTestBase
{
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

    private sealed class LosingHandler(Func<TwiPeripheral> twi) : ITwiEventHandler
    {
        public readonly List<string> Events = new();
        public void Start(bool repeated) { Events.Add(repeated ? "Sr" : "S"); twi().CompleteStart(); }
        public void Stop() { Events.Add("P"); twi().CompleteStop(); }
        public void ConnectToSlave(byte address, bool write) { Events.Add("A"); twi().CompleteArbitrationLost(); }
        public void WriteByte(byte data) { Events.Add("D"); twi().CompleteWrite(true); }
        public void ReadByte(bool ack) { Events.Add("R"); twi().CompleteRead(0x66); }
    }

    private int Status => Cpu.Mmio.Data[TWSR] & 0xf8;
    private bool Twint => (Cpu.Mmio.Data[TWCR] & TWINT) != 0;

    private void Run(int cycles)
    {
        for (var i = 0; i < cycles; i++)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
    }

    [Test(Description = "Table 22-2, 0x38 (Arbitration lost in SLA+W or data bytes), No TWDR action, 0 0 1 X: \"2-wire Serial Bus will be " +
                        "released and not addressed Slave mode entered\", with TWEA written one: nothing goes on the bus, 0xF8, and the own " +
                        "SLA+W is then recognised (0x60)")]
    public void ArbitrationLostWithTweaEntersNotAddressedSlaveMode()
    {
        var twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
        var handler = new LosingHandler(() => twi);
        twi.EventHandler = handler;
        Cpu.WriteData(TWAR, 0x84);
        Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
        Run(200);
        Cpu.WriteData(TWDR, 0x90);
        Cpu.WriteData(TWCR, TWINT | TWEN);
        Run(200);
        Assert.That(Status, Is.EqualTo(0x38));
        handler.Events.Clear();

        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        Run(200);

        Assert.Multiple(() =>
        {
            Assert.That(handler.Events, Is.Empty, "released: no STOP, no START");
            Assert.That(Twint, Is.False);
            Assert.That(Status, Is.EqualTo(0xf8));
            Assert.That(twi.SimulateIncomingAddress(0x42, true), Is.True, "own SLA recognised");
            Assert.That(Status, Is.EqualTo(0x60));
        });
    }

    [Test(Description = "Table 22-6, 0x00, No TWDR action, 0 1 1 X: \"Only the internal hardware is affected, no STOP condition is sent on " +
                        "the bus. In all cases, the bus is released and TWSTO is cleared\": on the pins, SDA and SCL are not pulled low on " +
                        "any cycle after the recovery write")]
    public void BusErrorRecoverySendsNoStopOnThePins()
    {
        var portC = new GpioPort(Cpu, GpioPort.PortCConfig);
        _ = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
        void Set(byte pin, bool level) { portC.SetPinValue(pin, level); Run(4); }
        Set(SDA, true);
        Set(SCL, true);
        Cpu.WriteData(TWAR, 0x84);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        Set(SDA, false);
        Set(SCL, false);
        for (var bit = 0; bit < 3; bit++) // three address bits, 1 0 0
        {
            Set(SDA, bit == 0);
            Set(SCL, true);
            Set(SCL, false);
        }
        Set(SDA, true);
        Set(SCL, true);
        Set(SDA, false); // a START where the fourth bit should be
        Assert.That((Twint, Status), Is.EqualTo((true, 0x00)));

        Cpu.WriteData(TWCR, TWINT | TWSTO | TWEN | TWEA);
        var pulledLow = new List<string>();
        for (var i = 0; i < 100; i++)
        {
            Run(1);
            if (portC.GetPinState(SDA) == PinState.Low) pulledLow.Add($"SDA@{i}");
            if (portC.GetPinState(SCL) == PinState.Low) pulledLow.Add($"SCL@{i}");
        }

        Assert.Multiple(() =>
        {
            Assert.That(pulledLow, Is.Empty);
            Assert.That(Cpu.Mmio.Data[TWCR] & TWSTO, Is.Zero, "TWSTO cleared");
            Assert.That((Twint, Status), Is.EqualTo((false, 0xf8)));
        });
    }
}
