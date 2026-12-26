using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using Chip = Avr8Sharp.Tests.TwiStatusTablesPins.Chip;

namespace Avr8Sharp.Tests;

/// <summary>
/// The X cells of Tables 22-2 to 22-6 of the ATmega328P datasheet (Tables 24-2 to 24-6 of the ATmega2560's, the same
/// cells): TWEA in the master rows and in 0x00, STA in the slave data rows. Each row is driven with the bit written
/// zero and one, and what follows is the same: the next status, what goes on the bus, what TWDR holds. Where another
/// statement of the datasheet makes the bit matter afterwards (TWEA decides whether the own address is recognised,
/// TWCR TWEA), the test says so and checks that too. On the byte-level path here, on SDA and SCL in
/// <see cref="TwiStatusTableXCellsPins"/>.
/// </summary>
[TestFixture(false)]
[TestFixture(true)]
public class TwiStatusTableXCellsBytePath(bool mega2560) : AvrTestBase
{
    const int TWSR = 0xb9;
    const int TWAR = 0xba;
    const int TWDR = 0xbb;
    const int TWCR = 0xbc;
    const int TWEN = 0x04;
    const int TWSTO = 0x10;
    const int TWSTA = 0x20;
    const int TWEA = 0x40;
    const int TWINT = 0x80;

    private TwiPeripheral _twi = null!;
    private Handler _handler = null!;

    // Records every bus event and completes it at once, unless Hold is set or a loss is scripted
    private sealed class Handler(Func<TwiPeripheral> twi) : ITwiEventHandler
    {
        public readonly List<string> Events = new();
        public bool Hold;
        public bool Ack = true;
        public bool LoseConnect;
        public bool LoseWrite;
        public bool LoseRead;
        public (byte Address, bool Write)? WinnerAddress;

        public void Start(bool repeated) { Events.Add(repeated ? "Sr" : "S"); if (!Hold) twi().CompleteStart(); }
        public void Stop() { Events.Add("P"); if (!Hold) twi().CompleteStop(); }
        public void ConnectToSlave(byte address, bool write)
        {
            Events.Add($"A{address:X2}{(write ? "W" : "R")}");
            if (WinnerAddress is { } w) twi().CompleteArbitrationLost(w.Address, w.Write);
            else if (LoseConnect) twi().CompleteArbitrationLost();
            else if (!Hold) twi().CompleteConnect(Ack);
        }
        public void WriteByte(byte data)
        {
            Events.Add($"D{data:X2}");
            if (LoseWrite) twi().CompleteArbitrationLost();
            else if (!Hold) twi().CompleteWrite(Ack);
        }
        public void ReadByte(bool ack)
        {
            Events.Add(ack ? "RA" : "RN");
            if (LoseRead) twi().CompleteArbitrationLost();
            else if (!Hold) twi().CompleteRead(0x66);
        }
    }

    protected override void SetupPeripherals()
    {
        _twi = new TwiPeripheral(Cpu, mega2560 ? TwiPeripheral.Mega2560TwiConfig : TwiPeripheral.TwiConfig, DefaultFreq);
        _handler = new Handler(() => _twi);
        _twi.EventHandler = _handler;
    }

    private bool TwintSet => (Cpu.Mmio.Data[TWCR] & TWINT) != 0;
    private int Status => Cpu.Mmio.Data[TWSR] & 0xf8;

    private void Run(int cycles)
    {
        for (var i = 0; i < cycles; i++)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
    }

    private void Step(int twcr)
    {
        Cpu.WriteData(TWCR, (byte)twcr);
        Run(200);
    }

    private void Send(int twdr, int twcr = TWINT | TWEN)
    {
        Cpu.WriteData(TWDR, (byte)twdr);
        Step(twcr);
    }

    // Brings the master to a status of Tables 22-2 and 22-3, slave 0x42 answering by ACK unless the row needs a NOT ACK
    private void ReachMaster(int status)
    {
        Step(TWINT | TWSTA | TWEN);
        switch (status)
        {
            case 0x18: Send(0x84); break;
            case 0x20: _handler.Ack = false; Send(0x84); break;
            case 0x28: Send(0x84); Send(0x55); break;
            case 0x30: Send(0x84); _handler.Ack = false; Send(0x55); break;
            case 0x40: Send(0x85); break;
            case 0x48: _handler.Ack = false; Send(0x85); break;
            case 0x50: Send(0x85); Step(TWINT | TWEA | TWEN); break;
            case 0x58: Send(0x85); Step(TWINT | TWEN); break;
        }
        _handler.Ack = true;
        Assert.That(Status, Is.EqualTo(status), "status reached");
        Assert.That(TwintSet, Is.True);
        _handler.Events.Clear();
    }

    [Test(Description = "Tables 22-2 and 22-3, the rows that load TWDR, TWEA X: 0x08 Load SLA+W / Load SLA+R 0 0 1 X \"SLA+W (SLA+R) will be " +
                        "transmitted; ACK or NOT ACK will be received\"; 0x10 (in either mode) Load SLA+W or Load SLA+R 0 0 1 X, \"Logic will switch " +
                        "to Master Receiver (Transmitter) mode\"; 0x18, 0x20, 0x28, 0x30 Load data byte 0 0 1 X \"Data byte will be transmitted and " +
                        "ACK or NOT ACK will be received\". The same byte, event and next status with TWEA written zero or one")]
    public void MasterLoadRows(
        [Values("MT 0x08 SLA+W", "MR 0x08 SLA+R", "MT 0x10 SLA+W", "MT 0x10 SLA+R", "MR 0x10 SLA+R", "MR 0x10 SLA+W",
            "0x18 data", "0x20 data", "0x28 data", "0x30 data")] string row,
        [Values] bool twea)
    {
        var ea = twea ? TWEA : 0;
        int loaded;
        string[] events;
        int next;
        switch (row)
        {
            case "MT 0x08 SLA+W" or "MR 0x08 SLA+R":
                Step(TWINT | TWSTA | TWEN);
                Assert.That(Status, Is.EqualTo(0x08), "status reached");
                _handler.Events.Clear();
                loaded = row.EndsWith("W") ? 0x84 : 0x85;
                events = new[] { row.EndsWith("W") ? "A42W" : "A42R" };
                next = row.EndsWith("W") ? 0x18 : 0x40;
                break;
            case "MT 0x10 SLA+W" or "MT 0x10 SLA+R" or "MR 0x10 SLA+R" or "MR 0x10 SLA+W":
                ReachMaster(row.StartsWith("MT") ? 0x28 : 0x58);
                Step(TWINT | TWSTA | TWEN);
                Assert.That(Status, Is.EqualTo(0x10), "status reached");
                _handler.Events.Clear();
                loaded = row.EndsWith("W") ? 0x84 : 0x85;
                events = new[] { row.EndsWith("W") ? "A42W" : "A42R" };
                next = row.EndsWith("W") ? 0x18 : 0x40;
                break;
            default:
                ReachMaster(Convert.ToInt32(row[..4], 16));
                loaded = 0xC5;
                events = new[] { "DC5" };
                next = 0x28;
                break;
        }

        Send(loaded, TWINT | TWEN | ea);

        Assert.Multiple(() =>
        {
            Assert.That(_handler.Events, Is.EqualTo(events), "the byte loaded goes out");
            Assert.That(Status, Is.EqualTo(next));
            Assert.That(TwintSet, Is.True);
            Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(loaded), "TWDR holds the last byte on the bus");
        });
    }

    [Test(Description = "Tables 22-2 and 22-3, rows 0x18, 0x20, 0x28, 0x30, 0x48, 0x58, TWEA X: 1 0 1 X \"Repeated START will be transmitted\"; " +
                        "0 1 1 X \"STOP condition will be transmitted and TWSTO Flag will be reset\"; 1 1 1 X \"STOP condition followed by a START " +
                        "condition will be transmitted and TWSTO Flag will be reset\", with TWEA written zero or one")]
    public void MasterRepeatedStartStopAndStopStart(
        [Values(0x18, 0x20, 0x28, 0x30, 0x48, 0x58)] int status,
        [Values("Sr", "P", "PS")] string response,
        [Values] bool twea)
    {
        ReachMaster(status);

        Step(TWINT | TWEN | (twea ? TWEA : 0) | response switch { "Sr" => TWSTA, "P" => TWSTO, _ => TWSTA | TWSTO });

        Assert.Multiple(() =>
        {
            Assert.That(Cpu.Mmio.Data[TWCR] & TWSTO, Is.Zero, "TWSTO reset");
            Assert.That(_handler.Events, Is.EqualTo(response switch { "Sr" => new[] { "Sr" }, "P" => new[] { "P" }, _ => new[] { "P", "S" } }));
            Assert.That(Status, Is.EqualTo(response switch { "Sr" => 0x10, "P" => 0xf8, _ => 0x08 }));
            Assert.That(TwintSet, Is.EqualTo(response != "P"));
        });
    }

    [Test(Description = "Tables 22-2 and 22-3, 0x38 (lost in SLA+W, a data byte, SLA+R or the NOT ACK bit), TWEA X: 0 0 1 X \"2-wire Serial Bus " +
                        "will be released and not addressed Slave mode entered\"; 1 0 1 X \"A START condition will be transmitted when the bus " +
                        "becomes free\". The same with TWEA zero or one; TWEA then decides whether the own SLA is recognised (TWCR, TWEA: \"the " +
                        "ACK pulse is generated ... if ... The device's own slave address has been received\")")]
    public void ArbitrationLost(
        [Values("SLA+W", "data", "SLA+R", "NOT ACK")] string where,
        [Values] bool start,
        [Values] bool twea)
    {
        Cpu.WriteData(TWAR, 0x84);
        switch (where)
        {
            case "SLA+W": _handler.LoseConnect = true; Step(TWINT | TWSTA | TWEN); Send(0x84); break;
            case "data": ReachMaster(0x18); _handler.LoseWrite = true; Send(0xff); break;
            case "SLA+R": _handler.LoseConnect = true; Step(TWINT | TWSTA | TWEN); Send(0x85); break;
            default: ReachMaster(0x40); _handler.LoseRead = true; Step(TWINT | TWEN); break;
        }
        Assert.That(Status, Is.EqualTo(0x38), "status reached");
        _handler.LoseConnect = _handler.LoseWrite = _handler.LoseRead = false;
        _handler.Events.Clear();

        Step(TWINT | TWEN | (start ? TWSTA : 0) | (twea ? TWEA : 0));

        Assert.Multiple(() =>
        {
            Assert.That(_handler.Events, Is.EqualTo(start ? new[] { "S" } : Array.Empty<string>()), "a START, not a repeated START");
            Assert.That(Status, Is.EqualTo(start ? 0x08 : 0xf8));
            Assert.That(TwintSet, Is.EqualTo(start));
            if (!start)
            {
                Assert.That(_twi.SimulateIncomingData(0x11), Is.False, "not addressed");
                Assert.That(_twi.SimulateIncomingAddress(0x42, true), Is.EqualTo(twea), "own SLA recognised with TWEA only");
            }
        });
    }

    // Brings the slave receiver to 0x60, 0x68, 0x70, 0x78, 0x80 or 0x90 (own address 0x42, general call recognised)
    private void ReachSlaveReceiver(int status)
    {
        Cpu.WriteData(TWAR, 0x85);
        if (status is 0x68 or 0x78)
        {
            _handler.WinnerAddress = (status == 0x68 ? (byte)0x42 : (byte)0x00, true);
            Step(TWINT | TWSTA | TWEA | TWEN);
            Send(0xA4, TWINT | TWEA | TWEN);
        }
        else
        {
            Cpu.WriteData(TWCR, TWEN | TWEA);
            _twi.SimulateIncomingAddress(status is 0x60 or 0x80 ? (byte)0x42 : (byte)0x00, true);
            if (status is 0x80 or 0x90)
            {
                Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
                _twi.SimulateIncomingData(0x11);
            }
        }
        Assert.That(Status, Is.EqualTo(status), "status reached");
        Assert.That(TwintSet, Is.True);
    }

    [Test(Description = "Table 22-4, rows 0x60, 0x68, 0x70, 0x78, 0x80, 0x90, STA X: X 0 1 0 \"Data byte will be received and NOT ACK will be " +
                        "returned\"; X 0 1 1 \"Data byte will be received and ACK will be returned\": the byte, the acknowledge and the next status are " +
                        "the same with TWSTA written zero or one. With TWSTA one the START is handed to the host, which sends it when the bus is " +
                        "free (TWCR, TWSTA: \"the TWI waits until a STOP condition is detected\"); here the host holds it")]
    public void SlaveReceiverDataRows([Values(0x60, 0x68, 0x70, 0x78, 0x80, 0x90)] int status, [Values] bool twea, [Values] bool sta)
    {
        ReachSlaveReceiver(status);
        _handler.Hold = true;
        _handler.Events.Clear();

        Cpu.WriteData(TWCR, (byte)(TWINT | TWEN | (twea ? TWEA : 0) | (sta ? TWSTA : 0)));
        Run(1);
        var acked = _twi.SimulateIncomingData(0x3C);

        var general = status is 0x70 or 0x78 or 0x90;
        Assert.Multiple(() =>
        {
            Assert.That(acked, Is.EqualTo(twea), "ACK returned with TWEA, NOT ACK without");
            Assert.That(Status, Is.EqualTo(general ? (twea ? 0x90 : 0x98) : (twea ? 0x80 : 0x88)));
            Assert.That(TwintSet, Is.True);
            Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0x3C), "data byte received");
            Assert.That(_handler.Events.Where(e => e != "S"), Is.Empty, "no master transfer");
        });
    }

    [Test(Description = "Table 22-5, rows 0xA8, 0xB0, 0xB8, Load data byte, STA X: X 0 1 0 \"Last data byte will be transmitted and NOT ACK should " +
                        "be received\"; X 0 1 1 \"Data byte will be transmitted and ACK should be received\": the byte sent and the next status (an ACK " +
                        "gives 0xB8, or 0xC8 after the last byte) are the same with TWSTA written zero or one")]
    public void SlaveTransmitterDataRows([Values(0xA8, 0xB0, 0xB8)] int status, [Values] bool twea, [Values] bool sta)
    {
        Cpu.WriteData(TWAR, 0x84);
        if (status == 0xB0)
        {
            _handler.WinnerAddress = (0x42, false);
            Step(TWINT | TWSTA | TWEA | TWEN);
            Send(0xA4, TWINT | TWEA | TWEN);
        }
        else
        {
            Cpu.WriteData(TWCR, TWEN | TWEA);
            _twi.SimulateIncomingAddress(0x42, false);
            if (status == 0xB8)
            {
                Cpu.WriteData(TWDR, 0x11);
                Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
                _twi.SimulateIncomingAck(true);
            }
        }
        Assert.That(Status, Is.EqualTo(status), "status reached");
        _handler.Hold = true;
        _handler.Events.Clear();

        Cpu.WriteData(TWDR, 0x5A);
        Cpu.WriteData(TWCR, (byte)(TWINT | TWEN | (twea ? TWEA : 0) | (sta ? TWSTA : 0)));
        Run(1);
        var sent = _twi.ReadSlaveTransmitByte();
        _twi.SimulateIncomingAck(true);

        Assert.Multiple(() =>
        {
            Assert.That(sent, Is.EqualTo(0x5A), "the byte loaded is transmitted");
            Assert.That(Status, Is.EqualTo(twea ? 0xB8 : 0xC8));
            Assert.That(TwintSet, Is.True);
            Assert.That(_handler.Events.Where(e => e != "S"), Is.Empty, "no master transfer");
        });
    }

    [Test(Description = "Table 22-6, 0x00, No TWDR action, 0 1 1 X: \"Only the internal hardware is affected, no STOP condition is sent on the " +
                        "bus. In all cases, the bus is released and TWSTO is cleared\", with TWEA written zero or one. 22.7.5: \"This causes the TWI " +
                        "to enter the not addressed Slave mode\"; the own SLA is then recognised with TWEA only (TWCR, TWEA)")]
    public void BusErrorRecovery([Values] bool twea)
    {
        Cpu.WriteData(TWAR, 0x84);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        _twi.SimulateIncomingAddress(0x42, true);
        Cpu.WriteData(TWCR, TWINT | TWEN | TWEA);
        _twi.SimulateBusError();
        Assert.That((TwintSet, Status), Is.EqualTo((true, 0x00)), "status reached");

        Step(TWINT | TWSTO | TWEN | (twea ? TWEA : 0));

        Assert.Multiple(() =>
        {
            Assert.That(_handler.Events, Is.Empty, "no STOP condition is sent on the bus");
            Assert.That(Cpu.Mmio.Data[TWCR] & TWSTO, Is.Zero, "TWSTO cleared");
            Assert.That((TwintSet, Status), Is.EqualTo((false, 0xf8)));
            Assert.That(_twi.SimulateIncomingData(0x01), Is.False, "the slave transfer is over");
            Assert.That(_twi.SimulateIncomingAddress(0x42, true), Is.EqualTo(twea), "own SLA recognised with TWEA only");
        });
    }

    [Test(Description = "Tables 22-4 and 22-5, rows 0x88, 0x98, 0xA0, 0xC0, 0xC8, 0 0 1 1: \"own SLA will be recognized; GCA will be recognized " +
                        "if TWGCE = 1\": with TWGCE written zero the general call is not acknowledged, the own SLA is")]
    public void NotAddressedRowsWithoutTwgce([Values(0x88, 0x98, 0xA0, 0xC0, 0xC8)] int status, [Values("own SLA", "GCA")] string check)
    {
        _handler.Hold = true;
        Cpu.WriteData(TWAR, 0x85);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        switch (status)
        {
            case 0x88 or 0x98:
                _twi.SimulateIncomingAddress(status == 0x88 ? (byte)0x42 : (byte)0x00, true);
                Cpu.WriteData(TWCR, TWINT | TWEN);
                _twi.SimulateIncomingData(0x11);
                break;
            case 0xA0:
                _twi.SimulateIncomingAddress(0x42, true);
                Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
                _twi.SimulateIncomingData(0x11);
                Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
                _twi.SimulateIncomingStop();
                break;
            default:
                _twi.SimulateIncomingAddress(0x42, false);
                Cpu.WriteData(TWDR, 0x5A);
                Cpu.WriteData(TWCR, (byte)(status == 0xC0 ? TWINT | TWEA | TWEN : TWINT | TWEN));
                _twi.SimulateIncomingAck(status == 0xC8);
                break;
        }
        Assert.That(Status, Is.EqualTo(status), "status reached");

        Cpu.WriteData(TWAR, 0x84); // TWGCE zero
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);

        Assert.That(_twi.SimulateIncomingAddress(check == "GCA" ? (byte)0x00 : (byte)0x42, true), Is.EqualTo(check != "GCA"));
    }

    [Test(Description = "Table 22-3, 0x40, No TWDR action, 0 0 1 0: \"Data byte will be received and NOT ACK will be returned\": the byte is " +
                        "read with a NOT ACK, 0x58, and TWDR holds it")]
    public void MasterReceiverNotAckAfter0x40()
    {
        ReachMaster(0x40);

        Step(TWINT | TWEN);

        Assert.Multiple(() =>
        {
            Assert.That(_handler.Events, Is.EqualTo(new[] { "RN" }));
            Assert.That(Status, Is.EqualTo(0x58));
            Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0x66));
        });
    }
}

/// <summary>
/// The X cells of <see cref="TwiStatusTableXCellsBytePath"/> on SDA and SCL: two or three emulated chips on one bus
/// (<see cref="TwiPins.Bus"/>) in lockstep, the test playing every chip's firmware.
/// </summary>
[TestFixture(false)]
[TestFixture(true)]
public class TwiStatusTableXCellsPins(bool mega2560)
{
    // ATmega328P: SDA PC4, SCL PC5; ATmega2560: SDA PD1, SCL PD0
    private readonly byte SDA = mega2560 ? (byte)1 : (byte)4;
    private readonly byte SCL = mega2560 ? (byte)0 : (byte)5;
    const int TWEN = 0x04;
    const int TWSTO = 0x10;
    const int TWSTA = 0x20;
    const int TWEA = 0x40;
    const int TWINT = 0x80;

    private readonly List<Chip> _chips = new();
    private TwiPins.Bus _bus = null!;
    // START and STOP conditions on the bus, as the first chip sees them
    private readonly List<string> _conditions = new();

    [SetUp]
    public void SetUp()
    {
        _chips.Clear();
        _conditions.Clear();
        _bus = new TwiPins.Bus();
    }

    private Chip Add(Chip chip)
    {
        _bus.Attach(chip.PortC, SDA, SCL);
        if (_chips.Count == 0)
            chip.PortC.AddPinInputListener(SDA, level => { if (chip.Scl) _conditions.Add(level ? "P" : "S"); });
        _chips.Add(chip);
        return chip;
    }

    private void Step()
    {
        foreach (var c in _chips) c.Cpu.Cycles++;
        foreach (var c in _chips) c.Cpu.Tick();
        foreach (var c in _chips) if (c.Twint) c.Firmware?.Invoke(c);
    }

    private void Run(int cycles)
    {
        for (var i = 0; i < cycles; i++) Step();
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

    private void Stop(Chip m)
    {
        m.W(TWINT | TWSTO | TWEN);
        Until(() => !m.Twsto);
        Run(20);
    }

    // A slave 0x42 that acknowledges data while ackData says so, answers reads with 0x5A, and records its statuses
    private Chip AnsweringSlave(Func<bool> ackData, List<int>? statuses = null)
    {
        var s = Add(new Chip(0x84, TWEN | TWEA, mega2560));
        s.Firmware = c =>
        {
            statuses?.Add(c.Status);
            switch (c.Status)
            {
                case 0x60:
                case 0x80:
                    c.W(TWINT | TWEN | (ackData() ? TWEA : 0));
                    break;
                case 0xA8:
                case 0xB8:
                    c.Twdr = 0x5A;
                    c.W(TWINT | TWEA | TWEN);
                    break;
                default:
                    c.W(TWINT | TWEA | TWEN);
                    break;
            }
        };
        return s;
    }

    private void ReachMaster(Chip m, int status, Action<bool> setAck)
    {
        Assert.That(Do(m, TWINT | TWSTA | TWEN), Is.EqualTo(0x08));
        switch (status)
        {
            case 0x18: Send(m, 0x84); break;
            case 0x20: Send(m, 0x90); break;
            case 0x28: Send(m, 0x84); Send(m, 0x55); break;
            case 0x30: setAck(false); Send(m, 0x84); Send(m, 0x55); setAck(true); break;
            case 0x40: Send(m, 0x85); break;
            case 0x48: Send(m, 0x91); break;
            case 0x50: Send(m, 0x85); Do(m, TWINT | TWEA | TWEN); break;
            case 0x58: Send(m, 0x85); Do(m, TWINT | TWEN); break;
        }
        Assert.That(m.Status, Is.EqualTo(status), "status reached");
        _conditions.Clear();
    }

    [Test(Description = "Tables 22-2 and 22-3 on the pins, the rows that load TWDR, TWEA X: 0x08 Load SLA+W / Load SLA+R 0 0 1 X; 0x10 (in either " +
                        "mode) Load SLA+W or Load SLA+R 0 0 1 X, \"Logic will switch to Master Receiver (Transmitter) mode\"; 0x18, 0x20, 0x28, 0x30 " +
                        "Load data byte 0 0 1 X \"Data byte will be transmitted and ACK or NOT ACK will be received\". The same byte on SDA and the " +
                        "same next status with TWEA written zero or one")]
    public void MasterLoadRows(
        [Values("MT 0x08 SLA+W", "MR 0x08 SLA+R", "MT 0x10 SLA+W", "MT 0x10 SLA+R", "MR 0x10 SLA+R", "MR 0x10 SLA+W",
            "0x18 data", "0x20 data", "0x28 data", "0x30 data")] string row,
        [Values] bool twea)
    {
        var m = Add(new Chip(mega2560: mega2560));
        var ack = true;
        var slaveStatuses = new List<int>();
        var s = AnsweringSlave(() => ack, slaveStatuses);
        int loaded;
        int next;
        if (row.Contains("SLA"))
        {
            if (row.Contains("0x10"))
            {
                ReachMaster(m, row.StartsWith("MT") ? 0x28 : 0x58, a => ack = a);
                Assert.That(Do(m, TWINT | TWSTA | TWEN), Is.EqualTo(0x10), "status reached");
            }
            else Assert.That(Do(m, TWINT | TWSTA | TWEN), Is.EqualTo(0x08), "status reached");
            loaded = row.EndsWith("W") ? 0x84 : 0x85;
            next = row.EndsWith("W") ? 0x18 : 0x40;
        }
        else
        {
            var status = Convert.ToInt32(row[..4], 16);
            ReachMaster(m, status, a => ack = a);
            loaded = 0xC5;
            next = status is 0x20 or 0x30 ? 0x30 : 0x28; // after a NOT ACK the slave is not addressed
        }
        slaveStatuses.Clear();
        var bits = new List<bool>();
        m.PortC.AddPinInputListener(SCL, high => { if (high) bits.Add(m.Sda); });

        var after = Send(m, loaded, TWINT | TWEN | (twea ? TWEA : 0));
        if (next == 0x40) Until(() => slaveStatuses.Count > 0);

        var sent = bits.Take(8).Aggregate(0, (v, b) => (v << 1) | (b ? 1 : 0));
        Assert.Multiple(() =>
        {
            Assert.That(sent, Is.EqualTo(loaded), "the byte loaded on SDA, MSB first");
            Assert.That(after, Is.EqualTo(next));
            Assert.That(m.Twdr, Is.EqualTo(loaded), "TWDR holds the last byte on the bus");
            Assert.That(slaveStatuses.FirstOrDefault(), Is.EqualTo(next switch { 0x18 => 0x60, 0x40 => 0xA8, 0x28 => 0x80, _ => 0 }),
                "what the slave saw");
            if (next == 0x28) Assert.That(s.Twdr, Is.EqualTo(0xC5));
        });
    }

    [Test(Description = "Tables 22-2 and 22-3 on the pins, rows 0x18, 0x20, 0x28, 0x30, 0x48, 0x58, TWEA X: 1 0 1 X \"Repeated START will be " +
                        "transmitted\"; 0 1 1 X \"STOP condition will be transmitted and TWSTO Flag will be reset\"; 1 1 1 X \"STOP condition followed " +
                        "by a START condition will be transmitted and TWSTO Flag will be reset\", with TWEA written zero or one")]
    public void MasterRepeatedStartStopAndStopStart(
        [Values(0x18, 0x20, 0x28, 0x30, 0x48, 0x58)] int status,
        [Values("Sr", "P", "PS")] string response,
        [Values] bool twea)
    {
        var m = Add(new Chip(mega2560: mega2560));
        var ack = true;
        AnsweringSlave(() => ack);
        ReachMaster(m, status, a => ack = a);

        m.W(TWINT | TWEN | (twea ? TWEA : 0) | response switch { "Sr" => TWSTA, "P" => TWSTO, _ => TWSTA | TWSTO });
        Run(100);

        Assert.Multiple(() =>
        {
            Assert.That(m.Twsto, Is.False, "TWSTO reset");
            Assert.That(_conditions, Is.EqualTo(response switch { "Sr" => new[] { "S" }, "P" => new[] { "P" }, _ => new[] { "P", "S" } }));
            Assert.That(m.Twint, Is.EqualTo(response != "P"));
            if (response == "P") Assert.That(m.Sda && m.Scl, Is.True, "bus released");
            else Assert.That(m.Status, Is.EqualTo(response == "Sr" ? 0x10 : 0x08));
        });
    }

    [Test(Description = "Tables 22-2 and 22-3 on the pins, 0x38 (lost in SLA+W, a data byte, SLA+R or the NOT ACK bit), TWEA X: 0 0 1 X \"2-wire " +
                        "Serial Bus will be released and not addressed Slave mode entered\"; 1 0 1 X \"A START condition will be transmitted when " +
                        "the bus becomes free\". The same with TWEA zero or one; TWEA then decides whether the own SLA is recognised (TWCR, TWEA)")]
    public void ArbitrationLost(
        [Values("SLA+W", "data", "SLA+R", "NOT ACK")] string where,
        [Values] bool start,
        [Values] bool twea)
    {
        var m1 = Add(new Chip(mega2560: mega2560));
        var m2 = Add(new Chip(mega2560: mega2560)); // own address 0x7F
        AnsweringSlave(() => true);
        m1.W(TWINT | TWSTA | TWEN);
        m2.W(TWINT | TWSTA | TWEN);
        Until(() => m1.Twint && m2.Twint);
        Assert.That((m1.Status, m2.Status), Is.EqualTo((0x08, 0x08)));

        void Both(int v1, int v2, int twcr2 = TWINT | TWEN)
        {
            m1.Twdr = (byte)v1;
            m2.Twdr = (byte)v2;
            m1.W(TWINT | TWEN);
            m2.W(twcr2);
        }

        switch (where)
        {
            case "SLA+W":
                Both(0x84, 0x86); // m2 sends a one in bit 1 where m1 sends a zero
                break;
            case "data":
                Both(0x84, 0x84);
                Until(() => m1.Twint && m2.Twint);
                Assert.That((m1.Status, m2.Status), Is.EqualTo((0x18, 0x18)));
                Both(0x00, 0x80);
                break;
            case "SLA+R":
                Both(0x85, 0x87);
                break;
            default:
                Both(0x85, 0x85);
                Until(() => m1.Twint && m2.Twint);
                Assert.That((m1.Status, m2.Status), Is.EqualTo((0x40, 0x40)));
                m1.W(TWINT | TWEA | TWEN);
                m2.W(TWINT | TWEN); // m2 leaves the acknowledge high where m1 pulls it low
                break;
        }
        Until(() => m2.Twint);
        Assert.That(m2.Status, Is.EqualTo(0x38), "status reached");

        m2.W(TWINT | TWEN | (start ? TWSTA : 0) | (twea ? TWEA : 0));
        Until(() => m1.Twint);
        Assert.That(m1.Status, Is.EqualTo(where switch { "SLA+W" => 0x18, "data" => 0x28, "SLA+R" => 0x40, _ => 0x50 }), "the winner goes on");
        if (m1.Status is 0x40 or 0x50) Do(m1, TWINT | TWEN);
        Run(200);
        Assert.That(m2.Twint, Is.False, "nothing for m2 while the bus is busy");
        _conditions.Clear();

        Stop(m1);
        Run(200);

        Assert.Multiple(() =>
        {
            Assert.That(m2.Twint, Is.EqualTo(start), "the START goes out once the bus is free");
            Assert.That(m2.Status, Is.EqualTo(start ? 0x08 : 0xf8));
            Assert.That(_conditions, Is.EqualTo(start ? new[] { "P", "S" } : new[] { "P" }));
        });
        if (start) return;

        Assert.That(m1.Sda && m1.Scl, Is.True, "bus released");
        Assert.That(Do(m1, TWINT | TWSTA | TWEN), Is.EqualTo(0x08));
        var addressed = Send(m1, 0xFE);
        Assert.Multiple(() =>
        {
            Assert.That(addressed, Is.EqualTo(twea ? 0x18 : 0x20), "own SLA recognised with TWEA only");
            Assert.That(m2.Twint, Is.EqualTo(twea));
        });
    }

    [Test(Description = "Table 22-4 on the pins, 0x78 (arbitration lost in SLA+R/W, general call received, ACK returned), STA X: X 0 1 0 \"Data byte " +
                        "will be received and NOT ACK will be returned\"; X 0 1 1 \"Data byte will be received and ACK will be returned\", with TWSTA " +
                        "written zero or one")]
    public void GeneralCallAfterArbitrationLoss([Values] bool twea, [Values] bool sta)
    {
        var m1 = Add(new Chip(mega2560: mega2560));
        var m2 = Add(new Chip(0x85, TWEN | TWEA, mega2560)); // own address 0x42, general call recognised
        m1.W(TWINT | TWSTA | TWEN);
        m2.W(TWINT | TWSTA | TWEA | TWEN);
        Until(() => m1.Twint && m2.Twint);
        m1.Twdr = 0x00;
        m2.Twdr = 0x84; // loses on the first bit
        m1.W(TWINT | TWEN);
        m2.W(TWINT | TWEA | TWEN);
        Until(() => m1.Twint && m2.Twint);
        Assert.That((m1.Status, m2.Status), Is.EqualTo((0x18, 0x78)), "status reached");

        m2.W(TWINT | TWEN | (twea ? TWEA : 0) | (sta ? TWSTA : 0));
        var master = Send(m1, 0x3C);
        Until(() => m2.Twint);

        Assert.Multiple(() =>
        {
            Assert.That(master, Is.EqualTo(twea ? 0x28 : 0x30));
            Assert.That(m2.Status, Is.EqualTo(twea ? 0x90 : 0x98));
            Assert.That(m2.Twdr, Is.EqualTo(0x3C));
        });
    }

    [Test(Description = "Table 22-4 on the pins, 0x90 (previously addressed with general call, data received, ACK returned), STA X: X 0 1 0 \"Data " +
                        "byte will be received and NOT ACK will be returned\"; X 0 1 1 \"Data byte will be received and ACK will be returned\", with " +
                        "TWSTA written zero or one")]
    public void GeneralCallDataRow([Values] bool twea, [Values] bool sta)
    {
        var m = Add(new Chip(mega2560: mega2560));
        var s = Add(new Chip(0x85, TWEN | TWEA, mega2560));
        Do(m, TWINT | TWSTA | TWEN);
        Assert.That(Send(m, 0x00), Is.EqualTo(0x18));
        s.W(TWINT | TWEA | TWEN);
        Assert.That(Send(m, 0x11), Is.EqualTo(0x28));
        Assert.That(s.Status, Is.EqualTo(0x90), "status reached");

        s.W(TWINT | TWEN | (twea ? TWEA : 0) | (sta ? TWSTA : 0));
        var master = Send(m, 0x22);
        Until(() => s.Twint);

        Assert.Multiple(() =>
        {
            Assert.That(master, Is.EqualTo(twea ? 0x28 : 0x30));
            Assert.That(s.Status, Is.EqualTo(twea ? 0x90 : 0x98));
            Assert.That(s.Twdr, Is.EqualTo(0x22));
        });
    }

    [Test(Description = "Table 22-5 on the pins, 0xB0 (arbitration lost in SLA+R/W, own SLA+R received, ACK returned), Load data byte, STA X: X 0 1 0 " +
                        "\"Last data byte will be transmitted and NOT ACK should be received\"; X 0 1 1 \"Data byte will be transmitted and ACK should " +
                        "be received\", with TWSTA written zero or one")]
    public void SlaveTransmitterAfterArbitrationLoss([Values] bool twea, [Values] bool sta)
    {
        var m1 = Add(new Chip(mega2560: mega2560));
        var m2 = Add(new Chip(0x84, TWEN | TWEA, mega2560));
        m1.W(TWINT | TWSTA | TWEN);
        m2.W(TWINT | TWSTA | TWEA | TWEN);
        Until(() => m1.Twint && m2.Twint);
        m1.Twdr = 0x85;
        m2.Twdr = 0xA4; // a one in bit 5 where m1 sends a zero
        m1.W(TWINT | TWEN);
        m2.W(TWINT | TWEA | TWEN);
        Until(() => m1.Twint && m2.Twint);
        Assert.That((m1.Status, m2.Status), Is.EqualTo((0x40, 0xB0)), "status reached");

        m2.Twdr = 0x5A;
        m2.W(TWINT | TWEN | (twea ? TWEA : 0) | (sta ? TWSTA : 0));
        m1.W(TWINT | TWEA | TWEN);
        Until(() => m1.Twint && m2.Twint);

        Assert.Multiple(() =>
        {
            Assert.That(m1.Status, Is.EqualTo(0x50));
            Assert.That(m1.Twdr, Is.EqualTo(0x5A));
            Assert.That(m2.Status, Is.EqualTo(twea ? 0xB8 : 0xC8));
        });
    }

    [Test(Description = "Table 22-6 on the pins, 0x00, No TWDR action, 0 1 1 X: \"Only the internal hardware is affected, no STOP condition is sent " +
                        "on the bus. In all cases, the bus is released and TWSTO is cleared\", with TWEA written zero or one: neither line is pulled " +
                        "low after the recovery write. Then the own SLA is acknowledged with TWEA only (TWCR, TWEA)")]
    public void BusErrorRecovery([Values] bool twea)
    {
        var chip = new Chip(mega2560: mega2560);
        var cpu = chip.Cpu;
        void Run1(int n) { for (var i = 0; i < n; i++) { cpu.Cycles++; cpu.Tick(); } }
        void Set(byte pin, bool level) { chip.PortC.SetPinValue(pin, level); Run1(4); }
        void Bits(int value, int count)
        {
            for (var bit = 0; bit < count; bit++)
            {
                Set(SDA, ((value << bit) & 0x80) != 0);
                Set(SCL, true);
                Set(SCL, false);
            }
        }
        Set(SDA, true);
        Set(SCL, true);
        cpu.WriteData(0xba, 0x84); // TWAR: own address 0x42
        chip.W(TWEN | TWEA);
        Set(SDA, false);
        Set(SCL, false);
        Bits(0x80, 3);
        Set(SDA, true);
        Set(SCL, true);
        Set(SDA, false); // a START where the fourth bit should be
        Assert.That((chip.Twint, chip.Status), Is.EqualTo((true, 0x00)), "status reached");

        chip.W(TWINT | TWSTO | TWEN | (twea ? TWEA : 0));
        var pulledLow = new List<string>();
        for (var i = 0; i < 100; i++)
        {
            Run1(1);
            if (chip.PortC.GetPinState(SDA) == PinState.Low) pulledLow.Add($"SDA@{i}");
            if (chip.PortC.GetPinState(SCL) == PinState.Low) pulledLow.Add($"SCL@{i}");
        }
        Assert.Multiple(() =>
        {
            Assert.That(pulledLow, Is.Empty);
            Assert.That(chip.Twsto, Is.False, "TWSTO cleared");
            Assert.That((chip.Twint, chip.Status), Is.EqualTo((false, 0xf8)));
        });

        // A STOP, then a START and the own SLA+W
        Set(SDA, false);
        Set(SDA, true);
        Set(SDA, false);
        Set(SCL, false);
        Bits(0x84, 8);
        var acked = chip.PortC.GetPinState(SDA) == PinState.Low;
        Set(SCL, true);
        Set(SCL, false);

        Assert.Multiple(() =>
        {
            Assert.That(acked, Is.EqualTo(twea), "ACK of the own address with TWEA only");
            Assert.That(chip.Twint, Is.EqualTo(twea));
        });
    }

    [Test(Description = "Tables 22-4 and 22-5 on the pins, rows 0x88, 0x98, 0xA0, 0xC0, 0xC8, 0 0 1 1: \"own SLA will be recognized; GCA will be " +
                        "recognized if TWGCE = 1\": with TWGCE written zero the general call is not acknowledged")]
    public void NotAddressedRowsWithoutTwgce([Values(0x88, 0x98, 0xA0, 0xC0, 0xC8)] int status)
    {
        var m = Add(new Chip(mega2560: mega2560));
        var s = Add(new Chip(0x85, TWEN | TWEA, mega2560));
        Do(m, TWINT | TWSTA | TWEN);
        switch (status)
        {
            case 0x88 or 0x98:
                Send(m, status == 0x88 ? 0x84 : 0x00);
                s.W(TWINT | TWEN);
                Send(m, 0x11);
                break;
            case 0xA0:
                Send(m, 0x84);
                s.W(TWINT | TWEA | TWEN);
                Send(m, 0x11);
                s.W(TWINT | TWEA | TWEN);
                Do(m, TWINT | TWSTA | TWEN);
                break;
            default:
                Send(m, 0x85);
                s.Twdr = 0x5A;
                s.W(status == 0xC0 ? TWINT | TWEA | TWEN : TWINT | TWEN);
                Do(m, status == 0xC0 ? TWINT | TWEN : TWINT | TWEA | TWEN);
                break;
        }
        Until(() => s.Twint);
        Assert.That(s.Status, Is.EqualTo(status), "status reached");

        s.Cpu.WriteData(0xba, 0x84); // TWAR: TWGCE zero
        s.W(TWINT | TWEA | TWEN);
        if (m.Status != 0x10) Assert.That(Do(m, TWINT | TWSTA | TWEN), Is.EqualTo(0x10));
        var master = Send(m, 0x00);

        Assert.Multiple(() =>
        {
            Assert.That(master, Is.EqualTo(0x20), "general call not acknowledged");
            Assert.That(s.Twint, Is.False);
        });
    }

    [Test(Description = "Table 22-6 on the pins, 0xF8, No TWDR action, No TWCR action: \"No relevant state information available; TWINT = 0\", " +
                        "\"Wait or proceed current transfer\": while a master sends its address and a slave receives a byte on SDA and SCL, each " +
                        "reads 0xF8 with TWINT clear, and the transfer goes on to its next status")]
    public void NoRelevantStateBetweenStates()
    {
        var m = Add(new Chip(mega2560: mega2560));
        var s = Add(new Chip(0x84, TWEN | TWEA, mega2560));
        Do(m, TWINT | TWSTA | TWEN);
        m.Twdr = 0x84;
        m.W(TWINT | TWEN);
        Run(40);
        var masterMid = (m.Twint, m.Cpu.ReadData(0xb9) & 0xf8);
        Until(() => m.Twint);
        var masterAfter = m.Status;
        Assert.That(s.Status, Is.EqualTo(0x60), "status reached");
        s.W(TWINT | TWEA | TWEN);
        m.Twdr = 0x3C;
        m.W(TWINT | TWEN);
        Run(40);
        var slaveMid = (s.Twint, s.Cpu.ReadData(0xb9) & 0xf8);
        Until(() => m.Twint && s.Twint);

        Assert.Multiple(() =>
        {
            Assert.That(masterMid, Is.EqualTo((false, 0xf8)));
            Assert.That(masterAfter, Is.EqualTo(0x18));
            Assert.That(slaveMid, Is.EqualTo((false, 0xf8)));
            Assert.That((m.Status, s.Status, s.Twdr), Is.EqualTo((0x28, 0x80, (byte)0x3C)));
        });
    }
}
