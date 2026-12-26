using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using Chip = Avr8Sharp.Tests.TwiStatusTablesPins.Chip;

namespace Avr8Sharp.Tests;

/// <summary>
/// The cells of Tables 22-2 to 22-5 of the ATmega328P datasheet (2-wire Serial Interface) that the third audit's
/// citations did not reach: the data rows of the slave receiver and transmitter with TWEA both ways, the master
/// receiver's 0x50 with ACK, the master transmitter's data after data and the SLA+W loaded at 0x10 in Master
/// Transmitter mode. Each row is driven through every column: what goes to or comes from TWDR, the TWCR value
/// written, and the next action, on the byte-level path and on SDA and SCL.
/// </summary>
[TestFixture]
public class TwiStatusTableCellsBytePath : AvrTestBase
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
    private Handler _handler = null!;

    private sealed class Handler(Func<TwiPeripheral> twi) : ITwiEventHandler
    {
        public readonly List<string> Events = new();
        public (byte Address, bool Write)? WinnerAddress;
        public byte NextRead = 0x61;

        public void Start(bool repeated) { Events.Add(repeated ? "Sr" : "S"); twi().CompleteStart(); }
        public void Stop() { Events.Add("P"); twi().CompleteStop(); }
        public void ConnectToSlave(byte address, bool write)
        {
            Events.Add($"A{address:X2}{(write ? "W" : "R")}");
            if (WinnerAddress is { } w) twi().CompleteArbitrationLost(w.Address, w.Write);
            else twi().CompleteConnect(true);
        }
        public void WriteByte(byte data) { Events.Add($"D{data:X2}"); twi().CompleteWrite(true); }
        public void ReadByte(bool ack) { Events.Add(ack ? "RA" : "RN"); twi().CompleteRead(NextRead++); }
    }

    protected override void SetupPeripherals()
    {
        _twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
        _handler = new Handler(() => _twi);
        _twi.EventHandler = _handler;
    }

    // TWSR as it holds the status: a CPU read sees it from the cycle after TWINT ("In the next clock cycle, the TWI Status
    // Register (TWSR) is updated", Control Unit), and these tests read it in the cycle the host's event raised TWINT
    private int Status => Cpu.Mmio.Data[TWSR] & 0xf8;
    private bool TwintSet => (Cpu.ReadData(TWCR) & TWINT) != 0;

    private void Step(int twcr)
    {
        Cpu.WriteData(TWCR, (byte)twcr);
        for (var i = 0; i < 200; i++)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
    }

    private void Send(int twdr, int twcr = TWINT | TWEN)
    {
        Cpu.WriteData(TWDR, (byte)twdr);
        Step(twcr);
    }

    [Test(Description = "Table 22-4, rows 0x60, 0x68, 0x70 and 0x80, No TWDR action / Read data byte: X 0 1 0 \"Data byte will be received " +
                        "and NOT ACK will be returned\"; X 0 1 1 \"Data byte will be received and ACK will be returned\". 0x60, 0x68 and 0x80 " +
                        "lead to 0x80 or 0x88, 0x70 to 0x90 or 0x98, and TWDR holds the byte")]
    public void SlaveReceiverDataRows([Values(0x60, 0x68, 0x70, 0x80)] int status, [Values] bool twea)
    {
        Cpu.WriteData(TWAR, 0x85); // 0x42, general call recognised
        switch (status)
        {
            case 0x68:
                _handler.WinnerAddress = (0x42, true);
                Step(TWINT | TWSTA | TWEA | TWEN);
                Send(0xA4, TWINT | TWEA | TWEN);
                break;
            default:
                Cpu.WriteData(TWCR, TWEN | TWEA);
                _twi.SimulateIncomingAddress(status == 0x70 ? (byte)0x00 : (byte)0x42, true);
                if (status == 0x80)
                {
                    Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
                    _twi.SimulateIncomingData(0x11);
                }
                break;
        }
        Assert.That(Status, Is.EqualTo(status), "status reached");
        Assert.That(TwintSet, Is.True);

        Cpu.WriteData(TWCR, (byte)(TWINT | TWEN | (twea ? TWEA : 0)));
        var acked = _twi.SimulateIncomingData(0x3C);

        var expected = status == 0x70 ? (twea ? 0x90 : 0x98) : (twea ? 0x80 : 0x88);
        Assert.Multiple(() =>
        {
            Assert.That(acked, Is.EqualTo(twea), "ACK returned with TWEA, NOT ACK without");
            Assert.That(Status, Is.EqualTo(expected));
            Assert.That(TwintSet, Is.True);
            Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0x3C), "data byte received");
        });
    }

    [Test(Description = "Table 22-5, rows 0xA8 and 0xB8, Load data byte: X 0 1 0 \"Last data byte will be transmitted and NOT ACK should be " +
                        "received\"; X 0 1 1 \"Data byte will be transmitted and ACK should be received\". The byte loaded goes out, and an " +
                        "ACK gives 0xB8 after a byte sent with TWEA set and 0xC8 after the last byte")]
    public void SlaveTransmitterDataRows([Values(0xA8, 0xB8)] int status, [Values] bool twea)
    {
        Cpu.WriteData(TWAR, 0x84);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        _twi.SimulateIncomingAddress(0x42, false);
        if (status == 0xB8)
        {
            Cpu.WriteData(TWDR, 0x11);
            Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
            _twi.SimulateIncomingAck(true);
        }
        Assert.That(Status, Is.EqualTo(status), "status reached");

        Cpu.WriteData(TWDR, 0x5A);
        Cpu.WriteData(TWCR, (byte)(TWINT | TWEN | (twea ? TWEA : 0)));
        var sent = _twi.ReadSlaveTransmitByte();
        _twi.SimulateIncomingAck(true);

        Assert.Multiple(() =>
        {
            Assert.That(sent, Is.EqualTo(0x5A), "the byte loaded is transmitted");
            Assert.That(Status, Is.EqualTo(twea ? 0xB8 : 0xC8));
            Assert.That(TwintSet, Is.True);
        });
    }

    [Test(Description = "Table 22-3, row 0x50, Read data byte, 0 0 1 1: \"Data byte will be received and ACK will be returned\": TWDR holds the " +
                        "byte received at 0x50, and TWINT written with TWEA reads the next byte with an ACK, 0x50 again")]
    public void MasterReceiverAcknowledgesAfter0x50()
    {
        Step(TWINT | TWSTA | TWEN);
        Send(0x85);
        Step(TWINT | TWEA | TWEN);
        Assert.That(Status, Is.EqualTo(0x50));
        var first = Cpu.ReadData(TWDR);
        _handler.Events.Clear();

        Step(TWINT | TWEA | TWEN);

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(0x61));
            Assert.That(_handler.Events, Is.EqualTo(new[] { "RA" }));
            Assert.That(Status, Is.EqualTo(0x50));
            Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0x62));
        });
    }

    [Test(Description = "Table 22-2, rows 0x18 and 0x28, Load data byte, 0 0 1 X: \"Data byte will be transmitted and ACK or NOT ACK will be " +
                        "received\", with TWEA either way; and row 0x10, Load SLA+W, 0 0 1 X: \"SLA+W will be transmitted; ACK or NOT ACK will " +
                        "be received\", after a repeated START in Master Transmitter mode")]
    public void MasterTransmitterDataAndRepeatedStartSlaW([Values] bool twea)
    {
        var ea = twea ? TWEA : 0;
        Step(TWINT | TWSTA | TWEN);
        Send(0x84, TWINT | TWEN | ea);
        var afterAddress = Status;
        Send(0x11, TWINT | TWEN | ea);
        var afterFirst = Status;
        Send(0x22, TWINT | TWEN | ea);
        var afterSecond = Status;
        Step(TWINT | TWSTA | TWEN);
        var afterRepeated = Status;
        Send(0x90, TWINT | TWEN | ea);

        Assert.Multiple(() =>
        {
            Assert.That((afterAddress, afterFirst, afterSecond, afterRepeated), Is.EqualTo((0x18, 0x28, 0x28, 0x10)));
            Assert.That(_handler.Events, Is.EqualTo(new[] { "S", "A42W", "D11", "D22", "Sr", "A48W" }));
            Assert.That(Status, Is.EqualTo(0x18));
        });
    }
}

/// <summary>
/// The same cells as <see cref="TwiStatusTableCellsBytePath"/> on SDA and SCL, two or three emulated chips on one bus
/// (<see cref="TwiPins.Bus"/>) in lockstep, the test playing every chip's firmware.
/// </summary>
[TestFixture]
public class TwiStatusTableCellsPins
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

    private void Step()
    {
        foreach (var c in _chips) c.Cpu.Cycles++;
        foreach (var c in _chips) c.Cpu.Tick();
        foreach (var c in _chips) if (c.Twint) c.Firmware?.Invoke(c);
    }

    private void Until(Func<bool> condition, int limit = 20_000)
    {
        for (var i = 0; i < limit && !condition(); i++) Step();
        Assert.That(condition(), Is.True, "condition not met in time");
    }

    private int Do(Chip m, int twcr)
    {
        m.W(twcr);
        Until(() => m.Twint);
        return m.Status;
    }

    private int Send(Chip m, int value, int twcr = TWINT | TWEN)
    {
        m.Twdr = (byte)value;
        return Do(m, twcr);
    }

    [Test(Description = "Table 22-4 on the pins, rows 0x60, 0x70 and 0x80: X 0 1 0 \"Data byte will be received and NOT ACK will be returned\"; " +
                        "X 0 1 1 \"Data byte will be received and ACK will be returned\": the slave pulls SDA in the ninth clock only with TWEA, " +
                        "the master reads 0x28 or 0x30, and the slave's TWDR holds the byte; STA is X: with TWSTA written too the byte is received the same")]
    public void SlaveReceiverDataRows([Values(0x60, 0x70, 0x80)] int status, [Values] bool twea, [Values] bool sta)
    {
        var m = Add(new Chip());
        var s = Add(new Chip(0x85, TWEN | TWEA));
        Do(m, TWINT | TWSTA | TWEN);
        Assert.That(Send(m, status == 0x70 ? 0x00 : 0x84), Is.EqualTo(0x18));
        if (status == 0x80)
        {
            s.W(TWINT | TWEA | TWEN);
            Assert.That(Send(m, 0x11), Is.EqualTo(0x28));
        }
        Assert.That(s.Status, Is.EqualTo(status), "status reached");

        s.W(TWINT | TWEN | (twea ? TWEA : 0) | (sta ? TWSTA : 0));
        var master = Send(m, 0x3C);
        Until(() => s.Twint);

        Assert.Multiple(() =>
        {
            Assert.That(master, Is.EqualTo(twea ? 0x28 : 0x30));
            Assert.That(s.Status, Is.EqualTo(status == 0x70 ? (twea ? 0x90 : 0x98) : (twea ? 0x80 : 0x88)));
            Assert.That(s.Twdr, Is.EqualTo(0x3C));
        });
    }

    [Test(Description = "Table 22-4 on the pins, row 0x68 (arbitration lost in SLA+R/W as master, own SLA+W received, ACK returned): X 0 1 0 " +
                        "\"Data byte will be received and NOT ACK will be returned\"; X 0 1 1 \"Data byte will be received and ACK will be returned\"; STA either way")]
    public void OwnAddressAfterArbitrationLoss([Values] bool twea, [Values] bool sta)
    {
        var m1 = Add(new Chip());
        var m2 = Add(new Chip(0x84, TWEN | TWEA)); // own address 0x42
        m1.W(TWINT | TWSTA | TWEN);
        m2.W(TWINT | TWSTA | TWEA | TWEN);
        Until(() => m1.Twint && m2.Twint);
        m1.Twdr = 0x84; // SLA+W for m2
        m2.Twdr = 0xA4; // a one in bit 5 where m1 sends a zero
        m1.W(TWINT | TWEN);
        m2.W(TWINT | TWEA | TWEN);
        Until(() => m1.Twint && m2.Twint);
        Assert.That((m1.Status, m2.Status), Is.EqualTo((0x18, 0x68)));

        m2.W(TWINT | TWEN | (twea ? TWEA : 0) | (sta ? TWSTA : 0));
        var master = Send(m1, 0x3C);
        Until(() => m2.Twint);

        Assert.Multiple(() =>
        {
            Assert.That(master, Is.EqualTo(twea ? 0x28 : 0x30));
            Assert.That(m2.Status, Is.EqualTo(twea ? 0x80 : 0x88));
            Assert.That(m2.Twdr, Is.EqualTo(0x3C));
        });
    }

    [Test(Description = "Table 22-5 on the pins, rows 0xA8 and 0xB8, Load data byte: X 0 1 0 \"Last data byte will be transmitted and NOT ACK " +
                        "should be received\"; X 0 1 1 \"Data byte will be transmitted and ACK should be received\": the byte goes out on SDA, " +
                        "and the master's ACK gives 0xB8, or 0xC8 after the last byte; STA is X: the same with TWSTA written")]
    public void SlaveTransmitterDataRows([Values(0xA8, 0xB8)] int status, [Values] bool twea, [Values] bool sta)
    {
        var m = Add(new Chip());
        var s = Add(new Chip(0x84, TWEN | TWEA));
        Do(m, TWINT | TWSTA | TWEN);
        Assert.That(Send(m, 0x85), Is.EqualTo(0x40));
        if (status == 0xB8)
        {
            s.Twdr = 0x11;
            s.W(TWINT | TWEA | TWEN);
            Assert.That(Do(m, TWINT | TWEA | TWEN), Is.EqualTo(0x50));
            Until(() => s.Twint);
        }
        Assert.That(s.Status, Is.EqualTo(status), "status reached");

        s.Twdr = 0x5A;
        s.W(TWINT | TWEN | (twea ? TWEA : 0) | (sta ? TWSTA : 0));
        var master = Do(m, TWINT | TWEA | TWEN);
        Until(() => s.Twint);

        Assert.Multiple(() =>
        {
            Assert.That(master, Is.EqualTo(0x50));
            Assert.That(m.Twdr, Is.EqualTo(0x5A));
            Assert.That(s.Status, Is.EqualTo(twea ? 0xB8 : 0xC8));
        });
    }

    [Test(Description = "Table 22-3 on the pins, row 0x50, Read data byte, 0 0 1 1: \"Data byte will be received and ACK will be returned\": " +
                        "the master pulls SDA in the ninth clock, reads 0x50 again, and the slave transmitter sees the ACK (0xB8)")]
    public void MasterReceiverAcknowledgesAfter0x50()
    {
        var m = Add(new Chip());
        var s = Add(new Chip(0x84, TWEN | TWEA));
        var replies = new Queue<byte>(new byte[] { 0x96, 0x3C, 0x77 });
        var slaveStatuses = new List<int>();
        s.Firmware = c =>
        {
            slaveStatuses.Add(c.Status);
            if (c.Status is 0xA8 or 0xB8) c.Twdr = replies.Dequeue();
            c.W(TWINT | TWEA | TWEN);
        };
        Do(m, TWINT | TWSTA | TWEN);
        Assert.That(Send(m, 0x85), Is.EqualTo(0x40));
        Assert.That(Do(m, TWINT | TWEA | TWEN), Is.EqualTo(0x50));
        var first = m.Twdr;

        var next = Do(m, TWINT | TWEA | TWEN);

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(0x96));
            Assert.That(next, Is.EqualTo(0x50));
            Assert.That(m.Twdr, Is.EqualTo(0x3C));
            Assert.That(slaveStatuses, Is.EqualTo(new[] { 0xA8, 0xB8, 0xB8 }));
        });
    }

    [Test(Description = "Table 22-2 on the pins, row 0x10, Load SLA+W, 0 0 1 X: \"SLA+W will be transmitted; ACK or NOT ACK will be received\", " +
                        "after a repeated START in Master Transmitter mode")]
    public void RepeatedStartThenSlaWInMasterTransmitter()
    {
        var m = Add(new Chip());
        var s = Add(new Chip(0x84, TWEN | TWEA));
        var slaveStatuses = new List<int>();
        s.Firmware = c => { slaveStatuses.Add(c.Status); c.W(TWINT | TWEA | TWEN); };
        Do(m, TWINT | TWSTA | TWEN);
        Send(m, 0x84);
        Assert.That(Send(m, 0x11), Is.EqualTo(0x28));
        Assert.That(Do(m, TWINT | TWSTA | TWEN), Is.EqualTo(0x10));

        var afterAddress = Send(m, 0x84);
        var afterData = Send(m, 0x22);

        Assert.Multiple(() =>
        {
            Assert.That((afterAddress, afterData), Is.EqualTo((0x18, 0x28)));
            Assert.That(slaveStatuses, Is.EqualTo(new[] { 0x60, 0x80, 0xA0, 0x60, 0x80 }));
            Assert.That(s.Twdr, Is.EqualTo(0x22));
        });
    }
}
