using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using Chip = Avr8Sharp.Tests.TwiStatusTablesPins.Chip;

namespace Avr8Sharp.Tests;

/// <summary>
/// Address bytes and TWDR, from the fourth datasheet audit of the ATmega328P TWI chapter (22.3.3, 22.9.4, 22.9.5, Table 22-5),
/// on the byte-level path.
/// </summary>
[TestFixture]
public class TwiAddressBytesFourthPass : AvrTestBase
{
    const int TWSR = 0xb9;
    const int TWAR = 0xba;
    const int TWDR = 0xbb;
    const int TWCR = 0xbc;
    const int TWEN = 0x04;
    const int TWSTA = 0x20;
    const int TWEA = 0x40;
    const int TWINT = 0x80;

    private TwiPeripheral _twi = null!;

    private sealed class LosesTo(Func<TwiPeripheral> twi, byte address, bool write) : ITwiEventHandler
    {
        public void Start(bool repeated) => twi().CompleteStart();
        public void Stop() => twi().CompleteStop();
        public void ConnectToSlave(byte a, bool w) => twi().CompleteArbitrationLost(address, write);
        public void WriteByte(byte data) => twi().CompleteWrite(true);
        public void ReadByte(bool ack) => twi().CompleteRead(0);
    }

    protected override void SetupPeripherals()
    {
        _twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
    }

    private void Step(int twcr)
    {
        Cpu.WriteData(TWCR, (byte)twcr);
        for (var i = 0; i < 200; i++)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
    }

    [Test(Description = "22.9.4 TWDR: \"While data is shifted out, data on the bus is simultaneously shifted in. TWDR always contains the last " +
                        "byte present on the bus\"; \"In the case of a lost bus arbitration, no data is lost in the transition from Master to " +
                        "Slave\". A master that loses its SLA+W 0xA4 to another master's SLA+W 0x90 for a third device: 0x38, and TWDR holds 0x90")]
    public void LostInTheAddress_TwdrHoldsTheWinnersAddress()
    {
        _twi.EventHandler = new LosesTo(() => _twi, 0x48, true);
        Cpu.WriteData(TWAR, 0x84);
        Step(TWINT | TWSTA | TWEA | TWEN);
        Cpu.WriteData(TWDR, 0xA4);
        Step(TWINT | TWEA | TWEN);

        Assert.Multiple(() =>
        {
            Assert.That(Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo(0x38));
            Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0x90));
        });
    }

    [Test(Description = "22.3.3: \"All addresses of the format 1111 xxx should be reserved for future purposes\" is advice to the designer; " +
                        "22.9.5 TWAR: \"These seven bits constitute the slave address of the TWI unit\". TWAR = 1111 000: the address 0x78 " +
                        "is matched as any other (0x60)")]
    public void ReservedAddressFormat_MatchedAsAnyOther()
    {
        Cpu.WriteData(TWAR, 0x78 << 1);
        Cpu.WriteData(TWCR, TWEN | TWEA);

        Assert.Multiple(() =>
        {
            Assert.That(_twi.SimulateIncomingAddress(0x78, true), Is.True);
            Assert.That(Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo(0x60));
        });
    }

    [Test(Description = "22.7.4: the TWI \"waits until it is addressed by its own slave address (or the general call address if enabled) " +
                        "followed by the data direction bit. If the direction bit is \"1\" (read), the TWI will operate in ST mode\"; 22.3.3: " +
                        "\"transmitting the general call address followed by a Read bit is meaningless, as this would cause contention if several " +
                        "slaves started transmitting different data\". Two statements over Table 22-5 having no row of its own: with TWGCE set, " +
                        "0000 000 + R is acknowledged with the status of an SLA+R received, 0xA8")]
    public void GeneralCallWithRead_SlaveTransmitter()
    {
        Cpu.WriteData(TWAR, (0x42 << 1) | 1);
        Cpu.WriteData(TWCR, TWEN | TWEA);

        Assert.Multiple(() =>
        {
            Assert.That(_twi.SimulateIncomingAddress(0x00, false), Is.True);
            Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.EqualTo(TWINT));
            Assert.That(Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo(0xA8));
        });
    }

    [Test(Description = "22.7.5: \"To recover from a bus error, the TWSTO Flag must set and TWINT must be cleared by writing a logic one to it. " +
                        "This causes the TWI to enter the not addressed Slave mode and to clear the TWSTO Flag (no other bits in TWCR are " +
                        "affected)\". After 0x00, TWINT | TWSTO | TWEA | TWEN | TWIE leaves TWEA, TWEN and TWIE set")]
    public void BusErrorRecovery_NoOtherTwcrBitAffected()
    {
        Cpu.WriteData(TWAR, 0x84);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        _twi.SimulateIncomingAddress(0x42, true);
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        _twi.SimulateBusError();
        Assert.That(Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo(0x00));

        Step(TWINT | 0x10 | TWEA | TWEN | 0x01);

        Assert.Multiple(() =>
        {
            Assert.That(Cpu.ReadData(TWCR), Is.EqualTo(TWEA | TWEN | 0x01));
            Assert.That(Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo(0xf8));
            Assert.That(_twi.SimulateIncomingAddress(0x42, true), Is.True, "not addressed Slave mode, own SLA recognised");
        });
    }
}

/// <summary>
/// TWDR of a TWI that is not addressed, on SDA and SCL, after its own transfer ended (the fix "TWDR of a TWI that is not
/// addressed holds the address on the bus", fourth datasheet audit).
/// </summary>
[TestFixture]
public class TwiAddressBytesFourthPassPins
{
    const byte SDA = 4;
    const byte SCL = 5;
    const int TWEN = 0x04;
    const int TWSTA = 0x20;
    const int TWEA = 0x40;
    const int TWINT = 0x80;

    private readonly List<Chip> _chips = new();
    private TwiPins.Bus _bus = null!;

    [SetUp]
    public void SetUp()
    {
        _chips.Clear();
        _bus = new TwiPins.Bus();
    }

    private Chip Add(Chip chip)
    {
        _bus.Attach(chip.PortC, SDA, SCL);
        _chips.Add(chip);
        return chip;
    }

    private void Until(Func<bool> condition, int limit = 20_000)
    {
        for (var i = 0; i < limit && !condition(); i++)
        {
            foreach (var c in _chips) c.Cpu.Cycles++;
            foreach (var c in _chips) c.Cpu.Tick();
            foreach (var c in _chips) if (c.Twint) c.Firmware?.Invoke(c);
        }
        Assert.That(condition(), Is.True, "condition not met in time");
    }

    private int Send(Chip m, int value, int twcr = TWINT | TWEN)
    {
        m.Twdr = (byte)value;
        m.W(twcr);
        Until(() => m.Twint);
        return m.Status;
    }

    [Test(Description = "22.9.4 TWDR: \"TWDR always contains the last byte present on the bus\". A slave that received a byte, then saw the " +
                        "repeated START (0xA0) and the master's SLA+W for another device (0x48) and a general call it does not take (TWGCE " +
                        "clear): TWDR holds each address, no TWINT")]
    public void AfterItsOwnTransfer_TwdrFollowsTheNextAddresses()
    {
        var m = Add(new Chip());
        var s = Add(new Chip(0x84, TWEN | TWEA));
        var statuses = new List<int>();
        s.Firmware = c => { statuses.Add(c.Status); c.W(TWINT | TWEA | TWEN); };
        m.W(TWINT | TWSTA | TWEN);
        Until(() => m.Twint);
        Send(m, 0x84);
        Send(m, 0x11);
        m.W(TWINT | TWSTA | TWEN);
        Until(() => m.Twint);

        var other = Send(m, 0x90);
        var afterOther = s.Twdr;
        m.W(TWINT | TWSTA | TWEN);
        Until(() => m.Twint);
        var generalCall = Send(m, 0x00);

        Assert.Multiple(() =>
        {
            Assert.That(statuses, Is.EqualTo(new[] { 0x60, 0x80, 0xA0 }));
            Assert.That((other, generalCall), Is.EqualTo((0x20, 0x20)), "nobody answers");
            Assert.That(afterOther, Is.EqualTo(0x90));
            Assert.That(s.Twdr, Is.EqualTo(0x00));
            Assert.That(s.Twint, Is.False);
        });
    }
}
