using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The application responses of Tables 22-2 to 22-5 of the ATmega328P datasheet (2-wire Serial Interface), row by row,
/// on the byte-level path: a host handler answers the master's events and the SimulateIncoming calls play the other
/// master. The same rows on the pins are in <see cref="TwiStatusTablesPins"/>.
/// </summary>
[TestFixture]
public class TwiStatusTablesBytePath : AvrTestBase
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
        _twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
        _handler = new Handler(() => _twi);
        _twi.EventHandler = _handler;
    }

    private bool TwintSet => (Cpu.ReadData(TWCR) & TWINT) != 0;
    // TWSR as it holds the status: a CPU read sees it from the cycle after TWINT ("In the next clock cycle, the TWI Status
    // Register (TWSR) is updated", Control Unit), and these tests read it in the cycle the host's event raised TWINT
    private int Status => Cpu.Mmio.Data[TWSR] & 0xf8;

    private void Run(int cycles)
    {
        for (var i = 0; i < cycles; i++)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
    }

    // Writes TWCR and lets the event take its wire time (TWBR = 0: a byte is 144 cycles)
    private void Step(int twcr)
    {
        Cpu.WriteData(TWCR, (byte)twcr);
        Run(200);
    }

    private void Address(byte sla)
    {
        Step(TWINT | TWSTA | TWEN);
        Cpu.WriteData(TWDR, sla);
        Step(TWINT | TWEN);
    }

    // Brings the master to one of the statuses of Tables 22-2 and 22-3, with a slave 0x42 that answers by Ack
    private void ReachMaster(int status)
    {
        switch (status)
        {
            case 0x18: Address(0x84); break;
            case 0x20: _handler.Ack = false; Address(0x84); break;
            case 0x28: Address(0x84); Cpu.WriteData(TWDR, 0x55); Step(TWINT | TWEN); break;
            case 0x30: Address(0x84); _handler.Ack = false; Cpu.WriteData(TWDR, 0x55); Step(TWINT | TWEN); break;
            case 0x40: Address(0x85); break;
            case 0x48: _handler.Ack = false; Address(0x85); break;
            case 0x50: Address(0x85); Step(TWINT | TWEA | TWEN); break;
            case 0x58: Address(0x85); Step(TWINT | TWEN); break;
        }
        _handler.Ack = true;
        Assert.That(Status, Is.EqualTo(status), "status reached");
        Assert.That(TwintSet, Is.True);
        _handler.Events.Clear();
    }

    [Test(Description = "Tables 22-2 and 22-3, rows 0x18, 0x20, 0x28, 0x30, 0x48, 0x58: STA 1 STO 0 TWINT 1 \"Repeated START will be " +
                        "transmitted\"; STA 0 STO 1 \"STOP condition will be transmitted and TWSTO Flag will be reset\"; STA 1 STO 1 " +
                        "\"STOP condition followed by a START condition will be transmitted and TWSTO Flag will be reset\"")]
    public void MasterRepeatedStartStopAndStopStart(
        [Values(0x18, 0x20, 0x28, 0x30, 0x48, 0x58)] int status,
        [Values("Sr", "P", "PS")] string response)
    {
        ReachMaster(status);

        Step(TWINT | TWEN | response switch { "Sr" => TWSTA, "P" => TWSTO, _ => TWSTA | TWSTO });

        Assert.Multiple(() =>
        {
            Assert.That(Cpu.ReadData(TWCR) & TWSTO, Is.Zero, "TWSTO reset");
            switch (response)
            {
                case "Sr":
                    Assert.That(_handler.Events, Is.EqualTo(new[] { "Sr" }));
                    Assert.That(Status, Is.EqualTo(0x10));
                    Assert.That(TwintSet, Is.True);
                    break;
                case "P":
                    Assert.That(_handler.Events, Is.EqualTo(new[] { "P" }));
                    Assert.That(TwintSet, Is.False, "TWINT is not set after a STOP");
                    Assert.That(Status, Is.EqualTo(0xf8));
                    break;
                default:
                    Assert.That(_handler.Events, Is.EqualTo(new[] { "P", "S" }));
                    Assert.That(Status, Is.EqualTo(0x08));
                    Assert.That(TwintSet, Is.True);
                    break;
            }
        });
    }

    [Test(Description = "Table 22-2, 0x10, Load SLA+R, 0 0 1 X: \"SLA+R will be transmitted; Logic will switch to Master Receiver mode\"")]
    public void RepeatedStartThenSlaRSwitchesToMasterReceiver()
    {
        ReachMaster(0x28);
        Step(TWINT | TWSTA | TWEN);
        Assert.That(Status, Is.EqualTo(0x10));

        Cpu.WriteData(TWDR, 0x85);
        Step(TWINT | TWEN);
        var afterAddress = Status;
        Step(TWINT | TWEA | TWEN);

        Assert.Multiple(() =>
        {
            Assert.That(afterAddress, Is.EqualTo(0x40));
            Assert.That(_handler.Events, Is.EqualTo(new[] { "Sr", "A42R", "RA" }));
            Assert.That(Status, Is.EqualTo(0x50));
            Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0x66));
        });
    }

    [Test(Description = "Table 22-3, 0x10, Load SLA+R, 0 0 1 X: \"SLA+R will be transmitted\"; Load SLA+W, 0 0 1 X: \"SLA+W will be " +
                        "transmitted; Logic will switch to Master Transmitter mode\"")]
    public void RepeatedStartInMasterReceiver([Values(0x85, 0x84)] int sla)
    {
        ReachMaster(0x50);
        Step(TWINT | TWSTA | TWEN);
        Assert.That(Status, Is.EqualTo(0x10));

        Cpu.WriteData(TWDR, (byte)sla);
        Step(TWINT | TWEN);
        var afterAddress = Status;
        Cpu.WriteData(TWDR, 0x5A);
        Step(TWINT | TWEA | TWEN);

        Assert.Multiple(() =>
        {
            if (sla == 0x85)
            {
                Assert.That(afterAddress, Is.EqualTo(0x40));
                Assert.That(_handler.Events, Is.EqualTo(new[] { "Sr", "A42R", "RA" }));
                Assert.That(Status, Is.EqualTo(0x50));
            }
            else
            {
                Assert.That(afterAddress, Is.EqualTo(0x18));
                Assert.That(_handler.Events, Is.EqualTo(new[] { "Sr", "A42W", "D5A" }));
                Assert.That(Status, Is.EqualTo(0x28));
            }
        });
    }

    [Test(Description = "Tables 22-2 and 22-3, 0x38: 0 0 1 X \"2-wire Serial Bus will be released and not addressed Slave mode " +
                        "entered\"; 1 0 1 X \"A START condition will be transmitted when the bus becomes free\". Lost in SLA+W, a data " +
                        "byte, SLA+R or the NOT ACK bit")]
    public void ArbitrationLostResponses([Values("SLA+W", "data", "SLA+R", "NOT ACK")] string where, [Values] bool start)
    {
        Cpu.WriteData(TWAR, 0x84);
        switch (where)
        {
            case "SLA+W": _handler.LoseConnect = true; Address(0x84); break;
            case "data": ReachMaster(0x18); _handler.LoseWrite = true; Cpu.WriteData(TWDR, 0xff); Step(TWINT | TWEA | TWEN); break;
            case "SLA+R": _handler.LoseConnect = true; Address(0x85); break;
            default: ReachMaster(0x40); _handler.LoseRead = true; Step(TWINT | TWEN); break;
        }
        Assert.That(Status, Is.EqualTo(0x38));
        _handler.LoseConnect = _handler.LoseWrite = _handler.LoseRead = false;
        _handler.Events.Clear();

        Step(TWINT | TWEN | (start ? TWSTA : 0));

        Assert.Multiple(() =>
        {
            if (start)
            {
                Assert.That(_handler.Events, Is.EqualTo(new[] { "S" }), "a START, not a repeated START: the bus was released");
                Assert.That(Status, Is.EqualTo(0x08));
            }
            else
            {
                Assert.That(_handler.Events, Is.Empty);
                Assert.That(TwintSet, Is.False);
                Assert.That(Status, Is.EqualTo(0xf8));
                Assert.That(_twi.SimulateIncomingData(0x11), Is.False, "not addressed");
            }
        });
    }

    [Test(Description = "Table 22-4, 0x78 (arbitration lost in SLA+R/W, general call received, ACK returned): X 0 1 0 \"Data byte will be " +
                        "received and NOT ACK will be returned\" (0x98); X 0 1 1 \"Data byte will be received and ACK will be returned\" (0x90)")]
    public void GeneralCallAfterArbitrationLoss([Values] bool twea)
    {
        Cpu.WriteData(TWAR, 0x85);
        _handler.WinnerAddress = (0x00, true);
        Step(TWINT | TWSTA | TWEA | TWEN);
        Cpu.WriteData(TWDR, 0x84);
        Step(TWINT | TWEA | TWEN);
        Assert.That(Status, Is.EqualTo(0x78));

        Cpu.WriteData(TWCR, (byte)(TWINT | TWEN | (twea ? TWEA : 0)));
        var acked = _twi.SimulateIncomingData(0x3C);

        Assert.Multiple(() =>
        {
            Assert.That(acked, Is.EqualTo(twea));
            Assert.That(Status, Is.EqualTo(twea ? 0x90 : 0x98));
            Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0x3C));
        });
    }

    [Test(Description = "Table 22-5, 0xB0 (arbitration lost in SLA+R/W, own SLA+R received, ACK returned), Load data byte: X 0 1 0 \"Last " +
                        "data byte will be transmitted and NOT ACK should be received\"; X 0 1 1 \"Data byte will be transmitted and ACK should " +
                        "be received\". 22.7.4: \"The Slave Transmitter mode may also be entered if arbitration is lost while the TWI is in " +
                        "the Master mode (see state 0xB0)\"")]
    public void SlaveTransmitterAfterArbitrationLoss([Values] bool twea)
    {
        Cpu.WriteData(TWAR, 0x84);
        _handler.WinnerAddress = (0x42, false);
        Step(TWINT | TWSTA | TWEA | TWEN);
        Cpu.WriteData(TWDR, 0xA4);
        Step(TWINT | TWEA | TWEN);
        Assert.That(Status, Is.EqualTo(0xB0));

        Cpu.WriteData(TWDR, 0x5A);
        Cpu.WriteData(TWCR, (byte)(TWINT | TWEN | (twea ? TWEA : 0)));
        var sent = _twi.ReadSlaveTransmitByte();
        _twi.SimulateIncomingAck(true);

        Assert.Multiple(() =>
        {
            Assert.That(sent, Is.EqualTo(0x5A));
            Assert.That(Status, Is.EqualTo(twea ? 0xB8 : 0xC8), "ACK after the last byte gives 0xC8");
        });
    }

    // Brings the slave to one of the "switched to the not addressed Slave mode" statuses of Tables 22-4 and 22-5
    private void ReachNotAddressed(int status)
    {
        Cpu.WriteData(TWAR, 0x85); // 0x42, general call recognised
        Cpu.WriteData(TWCR, TWEN | TWEA);
        switch (status)
        {
            case 0x88:
                _twi.SimulateIncomingAddress(0x42, true);
                Cpu.WriteData(TWCR, TWINT | TWEN);
                _twi.SimulateIncomingData(0x11);
                break;
            case 0x98:
                _twi.SimulateIncomingAddress(0x00, true);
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
            case 0xC0:
                _twi.SimulateIncomingAddress(0x42, false);
                Cpu.WriteData(TWDR, 0x5A);
                Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
                _twi.SimulateIncomingAck(false);
                break;
            case 0xC8:
                _twi.SimulateIncomingAddress(0x42, false);
                Cpu.WriteData(TWDR, 0x5A);
                Cpu.WriteData(TWCR, TWINT | TWEN);
                _twi.SimulateIncomingAck(true);
                break;
        }
        Assert.That(Status, Is.EqualTo(status), "status reached");
        Assert.That(TwintSet, Is.True);
    }

    [Test(Description = "Tables 22-4 and 22-5, rows 0x88, 0x98, 0xA0, 0xC0, 0xC8: \"Switched to the not addressed Slave mode\"; with TWEA 0 " +
                        "\"no recognition of own SLA or GCA\", with TWEA 1 \"own SLA will be recognized; GCA will be recognized if TWGCE = 1\"; " +
                        "with STA 1 \"a START condition will be transmitted when the bus becomes free\" (the byte path hands it to the host)")]
    public void NotAddressedSlaveResponses(
        [Values(0x88, 0x98, 0xA0, 0xC0, 0xC8)] int status,
        [Values] bool sta,
        [Values] bool twea,
        [Values("own SLA", "GCA", "START")] string check)
    {
        _handler.Hold = check != "START";
        ReachNotAddressed(status);

        Cpu.WriteData(TWCR, (byte)(TWINT | TWEN | (sta ? TWSTA : 0) | (twea ? TWEA : 0)));
        Assert.That(Status, Is.EqualTo(0xf8));
        Assert.That(TwintSet, Is.False);

        switch (check)
        {
            case "own SLA":
                Assert.That(_twi.SimulateIncomingAddress(0x42, true), Is.EqualTo(twea));
                if (twea) Assert.That(Status, Is.EqualTo(0x60));
                break;
            case "GCA":
                Assert.That(_twi.SimulateIncomingAddress(0x00, true), Is.EqualTo(twea));
                if (twea) Assert.That(Status, Is.EqualTo(0x70));
                break;
            default:
                Run(200);
                Assert.That(_handler.Events, Is.EqualTo(sta ? new[] { "S" } : Array.Empty<string>()));
                Assert.That(Status, Is.EqualTo(sta ? 0x08 : 0xf8));
                break;
        }
    }

    [Test(Description = "Table 22-4, rows 0x60 to 0x90: STA is X, \"Data byte will be received\": with TWSTA written with TWINT the slave " +
                        "still receives the next byte")]
    public void SlaveDataRowsIgnoreTwsta([Values(0x60, 0x70, 0x80, 0x90)] int status)
    {
        _handler.Hold = true;
        Cpu.WriteData(TWAR, 0x85);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        _twi.SimulateIncomingAddress(status is 0x60 or 0x80 ? (byte)0x42 : (byte)0x00, true);
        if (status is 0x80 or 0x90)
        {
            Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
            _twi.SimulateIncomingData(0x11);
        }
        Assert.That(Status, Is.EqualTo(status));

        Cpu.WriteData(TWCR, TWINT | TWSTA | TWEA | TWEN);
        Run(1);
        var acked = _twi.SimulateIncomingData(0x22);

        Assert.Multiple(() =>
        {
            Assert.That(acked, Is.True);
            Assert.That(Status, Is.EqualTo(status is 0x60 or 0x80 ? 0x80 : 0x90));
            Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0x22));
        });
    }

    [Test(Description = "22.6 Using the TWI: \"After all TWI Register updates ... have been completed, TWCR is written ... The TWI will then " +
                        "commence executing whatever operation was specified by the TWCR setting\"; TWCR TWINT: \"all accesses to ... TWDR must " +
                        "be complete before clearing this flag\". The byte sent is the TWDR written before TWCR; a later write is refused")]
    public void TwdrCapturedWhenTwcrIsWritten()
    {
        Step(TWINT | TWSTA | TWEN);
        Cpu.WriteData(TWDR, 0x84);
        Cpu.WriteData(TWCR, TWINT | TWEN);
        Cpu.WriteData(TWDR, 0x90); // TWINT is low now: discarded, TWWC
        Run(200);

        Assert.Multiple(() =>
        {
            Assert.That(_handler.Events, Is.EqualTo(new[] { "S", "A42W" }));
            Assert.That(Status, Is.EqualTo(0x18));
            Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0x84));
        });
    }
}
