using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The application responses of Tables 22-2 to 22-5 of the ATmega328P datasheet (2-wire Serial Interface), row by row,
/// on SDA and SCL: two or three emulated chips on one bus (<see cref="TwiPins.Bus"/>), stepped in lockstep. The test
/// plays the firmware of every chip by writing its registers. The same rows on the byte-level path are in
/// <see cref="TwiStatusTablesBytePath"/>.
/// </summary>
[TestFixture]
public class TwiStatusTablesPins
{
    const int PINC = 0x26;
    const byte SDA = 4;
    const byte SCL = 5;
    const int TWBR = 0xb8;
    const int TWSR = 0xb9;
    const int TWAR = 0xba;
    const int TWDR = 0xbb;
    const int TWCR = 0xbc;
    const int TWEN = 0x04;
    const int TWSTO = 0x10;
    const int TWSTA = 0x20;
    const int TWEA = 0x40;
    const int TWINT = 0x80;

    internal sealed class Chip
    {
        public readonly AvrCpu Cpu = new(new ushort[0x100], 2048);
        public readonly GpioPort PortC;
        public readonly TwiPeripheral Twi;
        // The firmware's answer when TWINT is set; null for a chip the test drives step by step
        public Action<Chip>? Firmware;

        // On the ATmega2560 PortC is port D, with SDA on PD1 and SCL on PD0
        private readonly bool _mega2560;

        public Chip(int twar = 0xfe, int twcr = TWEN, bool mega2560 = false)
        {
            _mega2560 = mega2560;
            PortC = new GpioPort(Cpu, mega2560 ? GpioPort.Mega2560PortDConfig : GpioPort.PortCConfig);
            Twi = new TwiPeripheral(Cpu, mega2560 ? TwiPeripheral.Mega2560TwiConfig : TwiPeripheral.TwiConfig, 16_000_000);
            Cpu.WriteData(TWAR, (byte)twar);
            Cpu.WriteData(TWCR, (byte)twcr);
        }

        public int Status => Cpu.Mmio.Data[TWSR] & 0xf8;
        public bool Twint => (Cpu.Mmio.Data[TWCR] & TWINT) != 0;
        public bool Twsto => (Cpu.Mmio.Data[TWCR] & TWSTO) != 0;
        public byte Twdr { get => Cpu.Mmio.Data[TWDR]; set => Cpu.WriteData(TWDR, value); }
        public void W(int twcr) => Cpu.WriteData(TWCR, (byte)twcr);
        public bool Sda => _mega2560 ? (Cpu.Mmio.Data[0x29] & 0x02) != 0 : (Cpu.Mmio.Data[PINC] & (1 << SDA)) != 0;
        public bool Scl => _mega2560 ? (Cpu.Mmio.Data[0x29] & 0x01) != 0 : (Cpu.Mmio.Data[PINC] & (1 << SCL)) != 0;
    }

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

    // Every chip on the same cycle before any acts, so that what one does reaches the others on that cycle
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

    // Writes TWCR of a master and waits for its next status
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

    // STOP: no TWINT follows, TWSTO clears when it is on the bus
    private void Stop(Chip m)
    {
        m.W(TWINT | TWSTO | TWEN);
        Until(() => !m.Twsto);
        Run(20);
    }

    // A slave 0x42 whose firmware acknowledges data while ackData says so and answers reads with the bytes given
    private Chip AnsweringSlave(Func<bool> ackData, params byte[] replies)
    {
        var next = 0;
        var s = Add(new Chip(0x84, TWEN | TWEA));
        s.Firmware = c =>
        {
            switch (c.Status)
            {
                case 0x60:
                case 0x80:
                    c.W(TWINT | TWEN | (ackData() ? TWEA : 0));
                    break;
                case 0xA8:
                case 0xB8:
                    c.Twdr = replies.Length == 0 ? (byte)0x5A : replies[Math.Min(next++, replies.Length - 1)];
                    c.W(TWINT | TWEA | TWEN);
                    break;
                default:
                    c.W(TWINT | TWEA | TWEN);
                    break;
            }
        };
        return s;
    }

    // Brings master m to a status of Tables 22-2 and 22-3 against the answering slave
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

    [Test(Description = "Tables 22-2 and 22-3 on the pins, rows 0x18, 0x20, 0x28, 0x30, 0x48, 0x58: STA 1 STO 0 TWINT 1 \"Repeated START " +
                        "will be transmitted\"; STA 0 STO 1 \"STOP condition will be transmitted and TWSTO Flag will be reset\"; STA 1 STO 1 " +
                        "\"STOP condition followed by a START condition will be transmitted and TWSTO Flag will be reset\"")]
    public void MasterRepeatedStartStopAndStopStart(
        [Values(0x18, 0x20, 0x28, 0x30, 0x48, 0x58)] int status,
        [Values("Sr", "P", "PS")] string response)
    {
        var m = Add(new Chip());
        var ack = true;
        AnsweringSlave(() => ack);
        ReachMaster(m, status, a => ack = a);

        m.W(TWINT | TWEN | response switch { "Sr" => TWSTA, "P" => TWSTO, _ => TWSTA | TWSTO });
        Run(100);

        Assert.Multiple(() =>
        {
            Assert.That(m.Twsto, Is.False, "TWSTO reset");
            switch (response)
            {
                case "Sr":
                    Assert.That(_conditions, Is.EqualTo(new[] { "S" }), "a START with SCL high, no STOP before it");
                    Assert.That(m.Status, Is.EqualTo(0x10));
                    Assert.That(m.Twint, Is.True);
                    break;
                case "P":
                    Assert.That(_conditions, Is.EqualTo(new[] { "P" }));
                    Assert.That(m.Twint, Is.False);
                    Assert.That(m.Sda && m.Scl, Is.True, "bus released");
                    break;
                default:
                    Assert.That(_conditions, Is.EqualTo(new[] { "P", "S" }));
                    Assert.That(m.Status, Is.EqualTo(0x08));
                    Assert.That(m.Twint, Is.True);
                    break;
            }
        });
    }

    [Test(Description = "Table 22-2 on the pins, 0x20 and 0x30, Load data byte, 0 0 1 X: \"Data byte will be transmitted and ACK or NOT ACK " +
                        "will be received\": after SLA+W NOT ACK, and after a data byte NOT ACK, the next byte goes out on SDA")]
    public void MasterSendsDataAfterNotAck([Values(0x20, 0x30)] int status)
    {
        var m = Add(new Chip());
        var ack = true;
        var s = AnsweringSlave(() => ack);
        ReachMaster(m, status, a => ack = a);
        var bits = new List<bool>();
        m.PortC.AddPinInputListener(SCL, high => { if (high) bits.Add(m.Sda); });

        var next = Send(m, 0xC5);

        Assert.Multiple(() =>
        {
            Assert.That(next, Is.EqualTo(0x30), "the slave is not addressed: NOT ACK");
            Assert.That(bits.Take(8), Is.EqualTo(new[] { true, true, false, false, false, true, false, true }), "0xC5 on SDA, MSB first");
            Assert.That(s.Twdr, Is.Not.EqualTo(0xC5), "not received by the slave");
        });
    }

    [Test(Description = "Table 22-3 on the pins, 0x40 and 0x50, 0 0 1 0: \"Data byte will be received and NOT ACK will be returned\": the " +
                        "master leaves SDA high in the ninth clock, 0x58, and the slave transmitter sees the NOT ACK (0xC0)")]
    public void MasterReceiverReturnsNotAck([Values(0x40, 0x50)] int status)
    {
        var m = Add(new Chip());
        var ack = true;
        var s = AnsweringSlave(() => ack, 0x96, 0x3C);
        var slaveStatuses = new List<int>();
        var answer = s.Firmware!;
        s.Firmware = c => { slaveStatuses.Add(c.Status); answer(c); };
        ReachMaster(m, status, a => ack = a);

        var next = Do(m, TWINT | TWEN);

        Assert.Multiple(() =>
        {
            Assert.That(next, Is.EqualTo(0x58));
            Assert.That(m.Twdr, Is.EqualTo(status == 0x40 ? 0x96 : 0x3C));
            Assert.That(slaveStatuses.Last(), Is.EqualTo(0xC0));
        });
    }

    [Test(Description = "Table 22-3 on the pins, 0x10, Load SLA+W, 0 0 1 X: \"SLA+W will be transmitted; Logic will switch to Master " +
                        "Transmitter mode\"; Load SLA+R: \"SLA+R will be transmitted\"")]
    public void RepeatedStartFromMasterReceiver([Values(0x84, 0x85)] int sla)
    {
        var m = Add(new Chip());
        var ack = true;
        var s = AnsweringSlave(() => ack, 0x11, 0x22);
        ReachMaster(m, 0x58, a => ack = a); // 0x50 allows no repeated START: the slave goes on driving SDA
        Assert.That(Do(m, TWINT | TWSTA | TWEN), Is.EqualTo(0x10));

        var afterAddress = Send(m, sla);
        var afterData = sla == 0x84 ? Send(m, 0x77) : Do(m, TWINT | TWEN);

        Assert.Multiple(() =>
        {
            Assert.That(afterAddress, Is.EqualTo(sla == 0x84 ? 0x18 : 0x40));
            Assert.That(afterData, Is.EqualTo(sla == 0x84 ? 0x28 : 0x58));
            if (sla == 0x84) Assert.That(s.Twdr, Is.EqualTo(0x77), "the slave received the byte");
        });
    }

    // Two masters that start on the same cycle; m2 loses to m1 where m1's byte has a zero against m2's one
    private (Chip M1, Chip M2) TwoMasters(int m2Twar = 0xfe, int m2Twcr = TWEN, Action? beforeStart = null)
    {
        var m1 = Add(new Chip());
        var m2 = Add(new Chip(m2Twar, m2Twcr));
        beforeStart?.Invoke();
        m1.W(TWINT | TWSTA | TWEN);
        m2.W(TWINT | TWSTA | (m2Twcr & TWEA) | TWEN);
        Until(() => m1.Twint && m2.Twint);
        Assert.That((m1.Status, m2.Status), Is.EqualTo((0x08, 0x08)));
        return (m1, m2);
    }

    private void SendBoth(Chip m1, int v1, Chip m2, int v2, int twcr2 = TWINT | TWEN)
    {
        m1.Twdr = (byte)v1;
        m2.Twdr = (byte)v2;
        m1.W(TWINT | TWEN);
        m2.W(twcr2);
    }

    [Test(Description = "Tables 22-2 and 22-3 on the pins, 0x38 (lost in a data byte of Master Transmitter mode, in SLA+R, in the NOT ACK " +
                        "bit of Master Receiver mode): 0 0 1 X \"2-wire Serial Bus will be released and not addressed Slave mode entered\"; " +
                        "1 0 1 X \"A START condition will be transmitted when the bus becomes free\". 22.8: \"Two or more masters are " +
                        "performing identical communication with the same Slave. In this case, neither the Slave nor any of the masters will " +
                        "know about the bus contention\"")]
    public void ArbitrationLostResponses([Values("data", "SLA+R", "NOT ACK")] string where, [Values] bool start)
    {
        Chip s = null!;
        var (m1, m2) = TwoMasters(beforeStart: () => s = AnsweringSlave(() => true, 0x5A, 0x5A));
        var slaveStatuses = new List<int>();
        var answer = s.Firmware!;
        s.Firmware = c => { slaveStatuses.Add(c.Status); answer(c); };

        switch (where)
        {
            case "data":
                // The same SLA+W from both: the slave acknowledges once and neither master notices
                SendBoth(m1, 0x84, m2, 0x84);
                Until(() => m1.Twint && m2.Twint);
                Assert.That((m1.Status, m2.Status), Is.EqualTo((0x18, 0x18)));
                Assert.That(slaveStatuses, Is.EqualTo(new[] { 0x60 }));
                SendBoth(m1, 0x00, m2, 0x80);
                break;
            case "SLA+R":
                SendBoth(m1, 0x85, m2, 0x87); // m2 sends a one in bit 1 where m1 sends a zero, and nobody calls m2
                break;
            default:
                SendBoth(m1, 0x85, m2, 0x85);
                Until(() => m1.Twint && m2.Twint);
                Assert.That((m1.Status, m2.Status), Is.EqualTo((0x40, 0x40)));
                m1.W(TWINT | TWEA | TWEN);
                m2.W(TWINT | TWEN); // m2 leaves the acknowledge high where m1 pulls it low
                break;
        }
        Until(() => m2.Twint);
        Assert.That(m2.Status, Is.EqualTo(0x38));

        m2.W(TWINT | TWEN | (start ? TWSTA : 0));
        Until(() => m1.Twint);
        Assert.That(m1.Status, Is.EqualTo(where switch { "data" => 0x28, "SLA+R" => 0x40, _ => 0x50 }), "the winner goes on");
        if (where != "data") Do(m1, TWINT | TWEN);
        Run(200);
        Assert.That(m2.Twint, Is.False, "nothing for m2 while the bus is busy");
        _conditions.Clear();

        Stop(m1);
        Run(200);

        Assert.Multiple(() =>
        {
            if (start)
            {
                Assert.That(m2.Twint, Is.True, "the START goes out once the bus is free");
                Assert.That(m2.Status, Is.EqualTo(0x08));
                Assert.That(_conditions, Is.EqualTo(new[] { "P", "S" }));
            }
            else
            {
                Assert.That(m2.Twint, Is.False);
                Assert.That(m2.Status, Is.EqualTo(0xf8));
                Assert.That(_conditions, Is.EqualTo(new[] { "P" }));
                Assert.That(m1.Sda && m1.Scl, Is.True, "bus released");
            }
        });
    }

    [Test(Description = "Table 22-4 on the pins, 0x78 (arbitration lost in SLA+R/W, general call received, ACK returned): X 0 1 0 \"Data byte " +
                        "will be received and NOT ACK will be returned\"; X 0 1 1 \"Data byte will be received and ACK will be returned\"")]
    public void GeneralCallAfterArbitrationLoss([Values] bool twea)
    {
        var (m1, m2) = TwoMasters(0x85, TWEN | TWEA); // m2: own address 0x42, general call recognised
        SendBoth(m1, 0x00, m2, 0x84, TWINT | TWEA | TWEN); // m2 loses on the first bit
        Until(() => m1.Twint && m2.Twint);
        Assert.That((m1.Status, m2.Status), Is.EqualTo((0x18, 0x78)), "m2 acknowledged the general call");

        m2.W(TWINT | TWEN | (twea ? TWEA : 0));
        m1.Twdr = 0x3C;
        m1.W(TWINT | TWEN);
        Until(() => m1.Twint && m2.Twint);

        Assert.Multiple(() =>
        {
            Assert.That(m2.Status, Is.EqualTo(twea ? 0x90 : 0x98));
            Assert.That(m2.Twdr, Is.EqualTo(0x3C));
            Assert.That(m1.Status, Is.EqualTo(twea ? 0x28 : 0x30));
        });
    }

    [Test(Description = "Table 22-5 on the pins, 0xB0 (arbitration lost in SLA+R/W, own SLA+R received, ACK returned), Load data byte: X 0 1 0 " +
                        "\"Last data byte will be transmitted and NOT ACK should be received\"; X 0 1 1 \"Data byte will be transmitted and ACK " +
                        "should be received\"; 22.7.4: \"The Slave Transmitter mode may also be entered if arbitration is lost while the TWI is " +
                        "in the Master mode (see state 0xB0)\"")]
    public void SlaveTransmitterAfterArbitrationLoss([Values] bool twea)
    {
        var (m1, m2) = TwoMasters(0x84, TWEN | TWEA);
        SendBoth(m1, 0x85, m2, 0xA4, TWINT | TWEA | TWEN); // m2 sends a one in bit 5 where m1 sends a zero
        Until(() => m1.Twint && m2.Twint);
        Assert.That((m1.Status, m2.Status), Is.EqualTo((0x40, 0xB0)));

        m2.Twdr = 0x5A;
        m2.W(TWINT | TWEN | (twea ? TWEA : 0));
        m1.W(TWINT | TWEA | TWEN); // m1 acknowledges: it wants more
        Until(() => m1.Twint && m2.Twint);

        Assert.Multiple(() =>
        {
            Assert.That(m1.Status, Is.EqualTo(0x50));
            Assert.That(m1.Twdr, Is.EqualTo(0x5A));
            Assert.That(m2.Status, Is.EqualTo(twea ? 0xB8 : 0xC8));
        });
    }

    [Test(Description = "Table 22-4 on the pins, 0x90 (previously addressed with general call, data received, ACK returned): X 0 1 0 \"Data " +
                        "byte will be received and NOT ACK will be returned\" (0x98); X 0 1 1 \"Data byte will be received and ACK will be " +
                        "returned\" (0x90)")]
    public void GeneralCallDataRows([Values] bool twea)
    {
        var m = Add(new Chip());
        var s = Add(new Chip(0x85, TWEN | TWEA));
        Do(m, TWINT | TWSTA | TWEN);
        Assert.That(Send(m, 0x00), Is.EqualTo(0x18));
        Assert.That(s.Status, Is.EqualTo(0x70));
        s.W(TWINT | TWEA | TWEN);
        Assert.That(Send(m, 0x11), Is.EqualTo(0x28));
        Assert.That(s.Status, Is.EqualTo(0x90));

        s.W(TWINT | TWEN | (twea ? TWEA : 0));
        var master = Send(m, 0x22);

        Assert.Multiple(() =>
        {
            Assert.That(s.Status, Is.EqualTo(twea ? 0x90 : 0x98));
            Assert.That(s.Twdr, Is.EqualTo(0x22));
            Assert.That(master, Is.EqualTo(twea ? 0x28 : 0x30));
        });
    }

    // Brings slave s to a "switched to the not addressed Slave mode" status, with master m holding the bus
    private void ReachNotAddressed(Chip m, Chip s, int status)
    {
        Do(m, TWINT | TWSTA | TWEN);
        switch (status)
        {
            case 0x88:
                Send(m, 0x84);
                s.W(TWINT | TWEN);
                Send(m, 0x11);
                break;
            case 0x98:
                Send(m, 0x00);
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
            case 0xC0:
                Send(m, 0x85);
                s.Twdr = 0x5A;
                s.W(TWINT | TWEA | TWEN);
                Do(m, TWINT | TWEN);
                break;
            case 0xC8:
                Send(m, 0x85);
                s.Twdr = 0x5A;
                s.W(TWINT | TWEN);
                Do(m, TWINT | TWEA | TWEN);
                break;
        }
        Until(() => s.Twint);
        Assert.That(s.Status, Is.EqualTo(status), "status reached");
    }

    [Test(Description = "Tables 22-4 and 22-5 on the pins, rows 0x88, 0x98, 0xA0, 0xC0, 0xC8: \"Switched to the not addressed Slave mode\"; with " +
                        "TWEA 0 \"no recognition of own SLA or GCA\", with TWEA 1 \"own SLA will be recognized; GCA will be recognized if " +
                        "TWGCE = 1\"; with STA 1 \"a START condition will be transmitted when the bus becomes free\"")]
    public void NotAddressedSlaveResponses(
        [Values(0x88, 0x98, 0xA0, 0xC0, 0xC8)] int status,
        [Values] bool sta,
        [Values] bool twea,
        [Values("own SLA", "GCA", "START")] string check)
    {
        var m = Add(new Chip());
        var s = Add(new Chip(0x85, TWEN | TWEA)); // 0x42, general call recognised
        ReachNotAddressed(m, s, status);
        _conditions.Clear();

        s.W(TWINT | TWEN | (sta ? TWSTA : 0) | (twea ? TWEA : 0));
        Run(200);
        Assert.That(s.Twint, Is.False, "nothing while the other master holds the bus");

        if (check == "START")
        {
            Stop(m);
            Run(200);
            Assert.Multiple(() =>
            {
                Assert.That(s.Twint, Is.EqualTo(sta));
                Assert.That(s.Status, Is.EqualTo(sta ? 0x08 : 0xf8));
                Assert.That(_conditions, Is.EqualTo(sta ? new[] { "P", "S" } : new[] { "P" }));
            });
            return;
        }

        if (m.Status != 0x10) Assert.That(Do(m, TWINT | TWSTA | TWEN), Is.EqualTo(0x10));
        var master = Send(m, check == "GCA" ? 0x00 : 0x84);
        Assert.Multiple(() =>
        {
            Assert.That(master, Is.EqualTo(twea ? 0x18 : 0x20));
            Assert.That(s.Twint, Is.EqualTo(twea));
            if (twea) Assert.That(s.Status, Is.EqualTo(check == "GCA" ? 0x70 : 0x60));
        });
    }

    [Test(Description = "Table 22-5 on the pins, 0xC8, 0 0 1 1: \"Switched to the not addressed Slave mode\"; 22.7.4: \"The TWI is switched to " +
                        "the not addressed Slave mode, and will ignore the Master if it continues the transfer. Thus the Master Receiver " +
                        "receives all 1 as serial data\"")]
    public void LastByteThenAllOnes()
    {
        var m = Add(new Chip());
        var s = Add(new Chip(0x84, TWEN | TWEA));
        ReachNotAddressed(m, s, 0xC8);
        s.W(TWINT | TWEA | TWEN);

        var next = Do(m, TWINT | TWEA | TWEN);

        Assert.Multiple(() =>
        {
            Assert.That(next, Is.EqualTo(0x50));
            Assert.That(m.Twdr, Is.EqualTo(0xff));
            Assert.That(s.Twint, Is.False);
        });
    }

    [Test(Description = "TWDR: \"The data in TWDR remains stable as long as TWINT is set\": a slave receiver holding 0x80 keeps its byte while " +
                        "the master tries to send the next one")]
    public void TwdrStableWhileTwintIsSet()
    {
        var m = Add(new Chip());
        var s = Add(new Chip(0x84, TWEN | TWEA));
        Do(m, TWINT | TWSTA | TWEN);
        Send(m, 0x84);
        s.W(TWINT | TWEA | TWEN);
        Send(m, 0x5A);
        Assert.That(s.Status, Is.EqualTo(0x80));

        m.Twdr = 0xA5;
        m.W(TWINT | TWEN);
        Run(2000);

        Assert.Multiple(() =>
        {
            Assert.That(s.Twdr, Is.EqualTo(0x5A));
            Assert.That(s.Twint, Is.True);
            Assert.That(m.Twint, Is.False, "the master waits on the stretched SCL");
        });
    }

    [Test(Description = "22.5.2 Bit Rate Generator Unit: \"Slave operation does not depend on Bit Rate or Prescaler settings\": a slave with " +
                        "TWBR = 255 and prescaler 64 receives from a master at TWBR = 0")]
    public void SlaveIndependentOfBitRate()
    {
        var m = Add(new Chip());
        var s = Add(new Chip(0x84, TWEN | TWEA));
        s.Cpu.WriteData(TWBR, 255);
        s.Cpu.WriteData(TWSR, 3);
        Do(m, TWINT | TWSTA | TWEN);

        var address = Send(m, 0x84);
        s.W(TWINT | TWEA | TWEN);
        var data = Send(m, 0x3C);

        Assert.Multiple(() =>
        {
            Assert.That((address, data), Is.EqualTo((0x18, 0x28)));
            Assert.That(s.Status, Is.EqualTo(0x80));
            Assert.That(s.Twdr, Is.EqualTo(0x3C));
        });
    }
}
