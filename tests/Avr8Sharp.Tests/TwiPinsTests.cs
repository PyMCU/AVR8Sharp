using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The TWI on SDA (PC4) and SCL (PC5): the open-drain overrides, the master's START, bits, repeated START and STOP
/// at the bit rate, clock stretching, arbitration, and the slave driven from the pins. Every edge is checked at
/// its exact cycle. The test plays the rest of the bus with <see cref="GpioPort.SetPinValue(byte, bool)"/>: a line
/// it sets high is the pull-up resistor, a line it sets low is another device pulling it.
/// </summary>
[TestFixture]
public class TwiPins : AvrTestBase
{
    const int PINC = 0x26;
    const int DDRC = 0x27;
    const int PORTC = 0x28;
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
    const int TWGCE = 0x01;

    private GpioPort _portC = null!;
    private TwiPeripheral _twi = null!;
    private readonly List<(ulong Cycle, char Line, bool Level)> _edges = new();

    protected override void SetupPeripherals()
    {
        _portC = new GpioPort(Cpu, GpioPort.PortCConfig);
        _twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
        _edges.Clear();
    }

    private int Status => Cpu.Mmio.Data[TWSR] & 0xf8;
    private bool TwintSet => (Cpu.Mmio.Data[TWCR] & TWINT) != 0;
    private bool SdaLine => (Cpu.Mmio.Data[PINC] & (1 << SDA)) != 0;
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

    // Both lines pulled up by the bus, and every level change of them noted with its cycle
    private void Watch()
    {
        _portC.SetPinValue(SDA, true);
        _portC.SetPinValue(SCL, true);
        _portC.AddPinInputListener(SDA, level => _edges.Add((Cpu.Cycles, 'D', level)));
        _portC.AddPinInputListener(SCL, level => _edges.Add((Cpu.Cycles, 'C', level)));
    }

    // Writes TWCR and returns the cycle of the next Tick, where the TWI acts on it
    private ulong Command(int twcr)
    {
        Cpu.WriteData(TWCR, (byte)twcr);
        return Cpu.Cycles + 1;
    }

    // The edges of one byte clocked by the master from SCL low at `start`, period 16: SDA set up on the cycle SCL fell when it
    // changes (Table 29-14, tHD;DAT: no delay, see Twi.cs DataHold), formerly at +4
    // changes, SCL high at +8 and low at +16, for each of the nine bits. `sda` gives the line level of each bit.
    private static IEnumerable<(ulong, char, bool)> ByteEdges(ulong start, bool sdaBefore, Func<int, bool> sda)
    {
        var level = sdaBefore;
        for (var bit = 0; bit < 9; bit++)
        {
            var t = start + (ulong)(16 * bit);
            if (sda(bit) != level)
            {
                level = sda(bit);
                yield return (t, 'D', level);
            }
            yield return (t + 8, 'C', true);
            yield return (t + 16, 'C', false);
        }
    }

    // ── Pins ─────────────────────────────────────────────────────────────────

    [Test(Description = "TWEN takes SDA and SCL whatever DDRC holds; released they are inputs whose pull-up PORTC selects, and clearing TWEN gives them back")]
    public void Pins_TakenByTwen()
    {
        Cpu.WriteData(DDRC, (1 << SDA) | (1 << SCL));
        Cpu.WriteData(PORTC, 1 << SCL);
        Assert.That(_portC.GetPinState(SDA), Is.EqualTo(PinState.Low));
        Assert.That(_portC.GetPinState(SCL), Is.EqualTo(PinState.High));

        Cpu.WriteData(TWCR, TWEN);
        Assert.Multiple(() =>
        {
            Assert.That(_portC.GetPinState(SDA), Is.EqualTo(PinState.Input), "no pull-up: PORTC4 is clear");
            Assert.That(_portC.GetPinState(SCL), Is.EqualTo(PinState.InputPullup), "pull-up from PORTC5");
            Assert.That(SclLine, Is.True);
        });

        Cpu.WriteData(TWCR, 0);
        Assert.That(_portC.GetPinState(SDA), Is.EqualTo(PinState.Low));
        Assert.That(_portC.GetPinState(SCL), Is.EqualTo(PinState.High));
    }

    [Test(Description = "ATmega2560: TWEN takes SCL on PD0 and SDA on PD1")]
    public void Pins_Mega2560()
    {
        var cpu = new AvrCpu(new ushort[0x100], 8192);
        var portD = new GpioPort(cpu, GpioPort.Mega2560PortDConfig);
        _ = new TwiPeripheral(cpu, TwiPeripheral.Mega2560TwiConfig, DefaultFreq);
        cpu.WriteData(0x2a, 0x03); // DDRD: PD0 and PD1 outputs, low
        cpu.WriteData(0x2b, 0x01); // PORTD0: pull-up on SCL

        cpu.WriteData(TWCR, TWEN);

        Assert.That(portD.GetPinState(0), Is.EqualTo(PinState.InputPullup));
        Assert.That(portD.GetPinState(1), Is.EqualTo(PinState.Input));
    }

    [Test(Description = "A configuration without pins leaves SDA and SCL to DDRC and PORTC")]
    public void Pins_ConfigurationWithoutPins()
    {
        var cpu = new AvrCpu(new ushort[0x100], 2048);
        var port = new GpioPort(cpu, GpioPort.PortCConfig);
        _ = new TwiPeripheral(cpu, TwiPeripheral.TwiConfig with { Port = 0 }, DefaultFreq);
        cpu.WriteData(DDRC, 1 << SDA);

        cpu.WriteData(TWCR, TWEN);

        Assert.That(port.GetPinState(SDA), Is.EqualTo(PinState.Low));
    }

    // ── Master ───────────────────────────────────────────────────────────────

    [Test(Description = "Master: START pulls SDA low and SCL half a period later, TWINT a period after the START; SLA+W is nine bits of 16 cycles at TWBR = 0, and a released ACK bit is a NACK")]
    public void Master_StartAndAddress_EdgesAtTheBitRate()
    {
        Watch();
        Cpu.WriteData(TWCR, TWEN);
        Run(3);

        var start = Command(TWINT | TWSTA | TWEN);
        Run(16);
        Assert.That(TwintSet, Is.False);
        Run(1);
        Assert.That(Status, Is.EqualTo(0x08));
        Assert.That(_edges, Is.EqualTo(new[] { (start, 'D', false), (start + 8, 'C', false) }));
        _edges.Clear();

        Run(5);
        Cpu.WriteData(TWDR, 0xA4); // SLA+W for 0x52
        var address = Command(TWINT | TWEN);
        Run(144);
        Assert.That(TwintSet, Is.False);
        Run(1);

        Assert.That(Status, Is.EqualTo(0x20), "SLA+W sent, NACK: nothing pulled SDA in the ninth bit");
        Assert.That(_edges, Is.EqualTo(ByteEdges(address, false, bit => bit == 8 || ((0xA4 << bit) & 0x80) != 0)));
    }

    [Test(Description = "Master: the bit rate follows TWBR and the prescaler, 16 + 2 * TWBR * 4^TWPS cycles a bit")]
    public void Master_BitRateFromTwbrAndPrescaler()
    {
        Watch();
        Cpu.WriteData(TWBR, 3);
        Cpu.WriteData(TWSR, 1); // prescaler 4: 16 + 2 * 3 * 4 = 40 cycles
        Cpu.WriteData(TWCR, TWEN);
        Command(TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);
        _edges.Clear();

        Cpu.WriteData(TWDR, 0x00);
        var address = Command(TWINT | TWEN);
        RunUntil(() => TwintSet);

        var rises = _edges.Where(e => e is { Line: 'C', Level: true }).Select(e => e.Cycle - address);
        Assert.That(rises, Is.EqualTo(Enumerable.Range(0, 9).Select(i => (ulong)(40 * i + 20))));
        Assert.That(Cpu.Cycles - address, Is.EqualTo(9 * 40));
    }

    [Test(Description = "Master: an ACK pulled on SDA in the ninth bit gives 0x18, a data byte ACKed 0x28, then a STOP: SDA low, SCL released, SDA released while SCL is high, TWSTO cleared and no TWINT")]
    public void Master_WriteAndStop()
    {
        Watch();
        // A device that acknowledges every byte: it pulls SDA low on the eighth SCL fall and lets go on the ninth
        var falls = 0;
        _portC.AddPinInputListener(SCL, level =>
        {
            if (level || falls < 0) return;
            falls++;
            if (falls % 9 == 8) _portC.SetPinValue(SDA, false);
            if (falls % 9 == 0) _portC.SetPinValue(SDA, true);
        });
        Cpu.WriteData(TWCR, TWEN);
        Command(TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);
        falls = 0; // the START's SCL fall is not a bit

        Cpu.WriteData(TWDR, 0xA4);
        Command(TWINT | TWEN);
        RunUntil(() => TwintSet);
        Assert.That(Status, Is.EqualTo(0x18));

        Cpu.WriteData(TWDR, 0x3C);
        Command(TWINT | TWEN);
        RunUntil(() => TwintSet);
        Assert.That(Status, Is.EqualTo(0x28));
        falls = -1;
        _edges.Clear();

        var stop = Command(TWINT | TWSTO | TWEN);
        Run(21);
        // Table 29-14: tSU;STA, tHD;STA and tSU;STO are one half period of SCL, tBUF two (see Twi.cs, BusTimes)
        Assert.Multiple(() =>
        {
            Assert.That(_edges, Is.EqualTo(new[] { (stop, 'D', false), (stop + 8, 'C', true), (stop + 16, 'D', true) }));
            Assert.That(Cpu.Mmio.Data[TWCR] & TWSTO, Is.Zero);
            Assert.That(TwintSet, Is.False);
            Assert.That(Status, Is.EqualTo(0xf8));
        });
    }

    [Test(Description = "Master receiver: the data is sampled from SDA while SCL is high, the master drives its ACK from TWEA, and 0x50 then 0x58")]
    public void Master_ReadsFromSda()
    {
        Watch();
        Cpu.WriteData(TWCR, TWEN);
        Command(TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);
        // SLA+R, acknowledged by the test
        var falls = 0;
        var reply = new byte[] { 0x96, 0x3C };
        var ackSeen = new List<bool>();
        _portC.AddPinInputListener(SCL, level =>
        {
            if (level)
            {
                if (falls % 9 == 8 && falls > 9) ackSeen.Add(!SdaLine);
                return;
            }
            falls++;
            var bit = falls % 9;
            if (falls == 8) _portC.SetPinValue(SDA, false); // address ACK
            else if (falls < 9) return;
            else if (bit == 8) _portC.SetPinValue(SDA, true); // the master's ACK bit
            else
            {
                var data = reply[Math.Min((falls - 9) / 9, 1)];
                _portC.SetPinValue(SDA, ((data << bit) & 0x80) != 0);
            }
        });
        Cpu.WriteData(TWDR, 0xA5);
        Command(TWINT | TWEN);
        RunUntil(() => TwintSet);
        Assert.That(Status, Is.EqualTo(0x40));

        Command(TWINT | TWEA | TWEN);
        RunUntil(() => TwintSet);
        Assert.That(Status, Is.EqualTo(0x50));
        Assert.That(Cpu.Mmio.Data[TWDR], Is.EqualTo(0x96));

        Command(TWINT | TWEN);
        RunUntil(() => TwintSet);
        Assert.That(Status, Is.EqualTo(0x58));
        Assert.That(Cpu.Mmio.Data[TWDR], Is.EqualTo(0x3C));
        Assert.That(ackSeen, Is.EqualTo(new[] { true, false }), "ACK after the first byte, NOT ACK after the last");
    }

    [Test(Description = "Master: a slave that holds SCL low stretches the bit; the high half is counted from the moment SCL rises")]
    public void Master_ClockStretchedBySlave()
    {
        Watch();
        Cpu.WriteData(TWCR, TWEN);
        Command(TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);
        _portC.SetPinValue(SCL, false); // the slave holds SCL
        _edges.Clear();

        Cpu.WriteData(TWDR, 0xA4);
        var address = Command(TWINT | TWEN);
        Run(100);
        Assert.That(_edges.Where(e => e.Line == 'C'), Is.Empty, "SCL stays low");
        var release = Cpu.Cycles;
        _portC.SetPinValue(SCL, true);
        Run(8);

        Assert.That(_edges.Where(e => e.Line == 'C'), Is.EqualTo(new[] { (release, 'C', true), (release + 8, 'C', false) }));
        RunUntil(() => TwintSet);
        Assert.That(Cpu.Cycles - address, Is.EqualTo(release - address + 9 * 16 - 8), "longer by the time SCL was held past its rise");
    }

    [Test(Description = "Master: with SDA read low where it sent a one, in a data byte, it loses arbitration: 0x38 at once and both lines released")]
    public void Master_LosesArbitrationInData()
    {
        Watch();
        var falls = 0;
        _portC.AddPinInputListener(SCL, level =>
        {
            if (level) return;
            falls++;
            if (falls == 8) _portC.SetPinValue(SDA, false); // ACK of the address
            // ACK released, and another master sends a zero in the first data bit
        });
        Cpu.WriteData(TWCR, TWEN);
        Command(TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);
        falls = 0;
        Cpu.WriteData(TWDR, 0xA4);
        Command(TWINT | TWEN);
        RunUntil(() => TwintSet);
        Assert.That(Status, Is.EqualTo(0x18));

        Cpu.WriteData(TWDR, 0x80);
        var data = Command(TWINT | TWEN);
        RunUntil(() => TwintSet);

        Assert.Multiple(() =>
        {
            Assert.That(Status, Is.EqualTo(0x38));
            Assert.That(Cpu.Cycles - data, Is.EqualTo(8), "at the first rise of SCL");
            Assert.That(_portC.GetPinState(SDA), Is.Not.EqualTo(PinState.Low));
            Assert.That(_portC.GetPinState(SCL), Is.Not.EqualTo(PinState.Low));
        });
    }

    [Test(Description = "Master: arbitration lost in the address to a master that addresses this device: it shifts in the rest, acknowledges and raises 0x68, holding SCL")]
    public void Master_LosesArbitrationToItsOwnAddress()
    {
        Watch();
        Cpu.WriteData(TWAR, 0x84); // own address 0x42
        Cpu.WriteData(TWCR, TWEN | TWEA);
        Command(TWINT | TWSTA | TWEA | TWEN);
        RunUntil(() => TwintSet);
        // The winner sends 0x84 (0x42, write) against this master's 0xA4: they differ in bit 5
        const int winner = 0x84;
        var falls = 0;
        _portC.AddPinInputListener(SCL, level =>
        {
            if (level || ++falls > 8) return;
            if (falls < 8) _portC.SetPinValue(SDA, ((winner << falls) & 0x80) != 0);
        });
        _portC.SetPinValue(SDA, (winner & 0x80) != 0);
        Cpu.WriteData(TWDR, 0xA4);
        Command(TWINT | TWEA | TWEN);
        Run(3 * 16);
        Assert.That(TwintSet, Is.False);
        Assert.That(_portC.GetPinState(SCL), Is.Not.EqualTo(PinState.Low), "the master let go of SCL at the rise of bit 2");

        // The winner clocks the remaining bits
        for (var bit = 3; bit < 8; bit++)
        {
            _portC.SetPinValue(SCL, false);
            Run(4);
            _portC.SetPinValue(SCL, true);
            Run(4);
        }
        _portC.SetPinValue(SCL, false);
        Assert.That(SdaLine, Is.False, "ACK from this device");
        _portC.SetPinValue(SDA, true);
        Run(4);
        _portC.SetPinValue(SCL, true);
        Run(4);
        Assert.That(TwintSet, Is.False);
        _portC.SetPinValue(SCL, false);

        Assert.Multiple(() =>
        {
            Assert.That(Status, Is.EqualTo(0x68));
            Assert.That(SdaLine, Is.True, "ACK released");
            Assert.That(_portC.GetPinState(SCL), Is.EqualTo(PinState.Low), "SCL held while TWINT is set");
        });
    }

    [Test(Description = "Master: a repeated START from SCL low releases SDA, lets SCL rise, pulls SDA low with SCL high and SCL after it, and raises 0x10")]
    public void Master_RepeatedStart()
    {
        Watch();
        Cpu.WriteData(TWCR, TWEN);
        Command(TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);
        Cpu.WriteData(TWDR, 0x00);
        Command(TWINT | TWEN);
        RunUntil(() => TwintSet); // SCL low, SDA high from the released NACK bit
        _edges.Clear();

        var repeated = Command(TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);

        Assert.That(Status, Is.EqualTo(0x10));
        // Table 29-14: tSU;STA, tHD;STA and tSU;STO are one half period of SCL, tBUF two (see Twi.cs, BusTimes)
        Assert.That(_edges, Is.EqualTo(new[] { (repeated + 8, 'C', true), (repeated + 16, 'D', false), (repeated + 24, 'C', false) }));
    }

    [Test(Description = "Master: a START while another master holds the bus waits for its STOP")]
    public void Master_StartWaitsForTheBus()
    {
        Watch();
        Cpu.WriteData(TWCR, TWEN);
        _portC.SetPinValue(SDA, false); // another master's START
        Run(10);
        Command(TWINT | TWSTA | TWEN);
        Run(100);
        Assert.That(TwintSet, Is.False);
        Assert.That(_portC.GetPinState(SDA), Is.Not.EqualTo(PinState.Low));

        var stop = Cpu.Cycles;
        _portC.SetPinValue(SDA, true);
        Run(32);

        // Table 29-14: tSU;STA, tHD;STA and tSU;STO are one half period of SCL, tBUF two (see Twi.cs, BusTimes): the START waits two half periods after the STOP
        Assert.That(Status, Is.EqualTo(0x08));
        Assert.That(_edges.Where(e => e.Cycle >= stop), Is.EqualTo(new[] { (stop, 'D', true), (stop + 16, 'D', false), (stop + 24, 'C', false) }));
    }

    [Test(Description = "Master with a byte-level handler and nothing watching the port: the pins stay still and the handler answers")]
    public void Master_HandlerNotWatched_PinsStill()
    {
        var handler = new AckAll(_twi);
        _twi.EventHandler = handler;
        Cpu.WriteData(PORTC, (1 << SDA) | (1 << SCL));
        Cpu.WriteData(TWCR, TWEN);
        var sdaChanges = 0;
        _portC.AddPeripheralInput(SDA, _ => sdaChanges++);

        Command(TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);
        Cpu.WriteData(TWDR, 0xA4);
        Command(TWINT | TWEN);
        RunUntil(() => TwintSet);

        Assert.That(Status, Is.EqualTo(0x18), "the handler's ACK");
        Assert.That(sdaChanges, Is.Zero);
    }

    [Test(Description = "Master with a byte-level handler and a listener on the port: the pins show the master's side at the bit rate, the handler answers")]
    public void Master_HandlerWatched_ShowsItsSide()
    {
        var handler = new AckAll(_twi);
        _twi.EventHandler = handler;
        Watch();
        Cpu.WriteData(TWCR, TWEN);
        var start = Command(TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);
        Cpu.WriteData(TWDR, 0xA4);
        var address = Command(TWINT | TWEN);
        RunUntil(() => TwintSet);

        Assert.That(Status, Is.EqualTo(0x18), "the handler's ACK, not the released SDA");
        Assert.That(Cpu.Cycles - address, Is.EqualTo(9 * 16));
        var expected = new List<(ulong, char, bool)> { (start, 'D', false), (start + 8, 'C', false) };
        expected.AddRange(ByteEdges(address, false, bit => bit == 8 || ((0xA4 << bit) & 0x80) != 0));
        Assert.That(_edges, Is.EqualTo(expected));
    }

    private sealed class AckAll(TwiPeripheral twi) : ITwiEventHandler
    {
        public void Start(bool repeated) => twi.CompleteStart();
        public void Stop() => twi.CompleteStop();
        public void ConnectToSlave(byte address, bool write) => twi.CompleteConnect(true);
        public void WriteByte(byte data) => twi.CompleteWrite(true);
        public void ReadByte(bool ack) => twi.CompleteRead(0x55);
    }

    [Test(Description = "Master: a stopped clock (PRTWI) holds the byte where it is, and it carries on when the clock runs again")]
    public void Master_FrozenByItsClock()
    {
        Watch();
        Cpu.WriteData(TWCR, TWEN);
        Command(TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);
        Cpu.WriteData(TWDR, 0xA4);
        var address = Command(TWINT | TWEN);
        Run(20);
        _twi.ClockGate.PowerReduced = true;
        var frozen = _edges.Count;
        Run(500);
        Assert.That(_edges, Has.Count.EqualTo(frozen));
        _twi.ClockGate.PowerReduced = false;
        RunUntil(() => TwintSet);
        Assert.That(Cpu.Cycles - address, Is.EqualTo(500 + 9 * 16));
    }

    [Test(Description = "Master: clearing TWEN during a byte releases both lines and drops the byte")]
    public void Master_TwenClearedDuringByte()
    {
        Watch();
        Cpu.WriteData(TWCR, TWEN);
        Command(TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);
        Cpu.WriteData(TWDR, 0x00);
        Command(TWINT | TWEN);
        Run(20);

        Cpu.WriteData(TWCR, 0);
        Run(500);

        Assert.That(TwintSet, Is.False);
        Assert.That(SdaLine && SclLine, Is.True, "both released to the pull-ups");

        // And the next transfer runs normally
        Cpu.WriteData(TWCR, TWEN);
        Command(TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);
        Assert.That(Status, Is.EqualTo(0x08));
    }

    // ── Slave ────────────────────────────────────────────────────────────────

    // The test as the master on the bus, with 4 cycles for each quarter of a bit
    private void BusStart()
    {
        _portC.SetPinValue(SDA, false);
        Run(4);
        _portC.SetPinValue(SCL, false);
        Run(4);
    }

    // Clocks one bit and returns SDA as read while SCL is high
    private bool BusBit(bool level)
    {
        _portC.SetPinValue(SDA, level);
        Run(4);
        _portC.SetPinValue(SCL, true);
        Run(4);
        var read = SdaLine;
        _portC.SetPinValue(SCL, false);
        Run(4);
        return read;
    }

    // Eight bits out, then the ninth bit with SDA released: returns the byte read back and whether it was ACKed
    private (int Read, bool Ack) BusByte(int value, bool ackBit = true)
    {
        var read = 0;
        for (var i = 0; i < 8; i++) read = (read << 1) | (BusBit(((value << i) & 0x80) != 0) ? 1 : 0);
        return (read, !BusBit(ackBit));
    }

    private void BusStop()
    {
        _portC.SetPinValue(SDA, false);
        Run(4);
        _portC.SetPinValue(SCL, true);
        Run(4);
        _portC.SetPinValue(SDA, true);
        Run(4);
    }

    private void BusRepeatedStart()
    {
        _portC.SetPinValue(SDA, true);
        Run(4);
        _portC.SetPinValue(SCL, true);
        Run(4);
        BusStart();
    }

    private void SlaveListening(int twar = 0x84)
    {
        _portC.SetPinValue(SDA, true);
        _portC.SetPinValue(SCL, true);
        Cpu.WriteData(TWAR, (byte)twar);
        Cpu.WriteData(TWCR, TWEN | TWEA);
    }

    [Test(Description = "Slave receiver on the pins: START, SLA+W acknowledged on the ninth clock, 0x60 with SCL held until TWINT is written, data 0x80, STOP 0xA0")]
    public void Slave_ReceivesFromThePins()
    {
        SlaveListening();
        BusStart();

        var (_, ack) = BusByte(0x84);
        Assert.Multiple(() =>
        {
            Assert.That(ack, Is.True);
            Assert.That(Status, Is.EqualTo(0x60));
            Assert.That(_portC.GetPinState(SCL), Is.EqualTo(PinState.Low), "SCL stretched");
            Assert.That(SdaLine, Is.True, "ACK released on the ninth fall");
        });
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        Assert.That(_portC.GetPinState(SCL), Is.Not.EqualTo(PinState.Low), "released by writing TWINT");

        (_, ack) = BusByte(0x5A);
        Assert.That(ack, Is.True);
        Assert.That(Status, Is.EqualTo(0x80));
        Assert.That(Cpu.Mmio.Data[TWDR], Is.EqualTo(0x5A));
        Cpu.WriteData(TWCR, TWINT | TWEN); // TWEA clear: the next byte is refused
        (_, ack) = BusByte(0x33);
        Assert.That(ack, Is.False);
        Assert.That(Status, Is.EqualTo(0x88));
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);

        BusStop();
        Assert.That(TwintSet, Is.False, "no longer addressed after the NACK: the STOP raises nothing");
    }

    [Test(Description = "Slave receiver on the pins: a STOP after the data raises 0xA0, and a repeated START does too")]
    public void Slave_StopAndRepeatedStart()
    {
        SlaveListening();
        BusStart();
        BusByte(0x84);
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        BusByte(0x11);
        Assert.That(Status, Is.EqualTo(0x80));
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);

        BusRepeatedStart();
        Assert.That(Status, Is.EqualTo(0xA0));
        Assert.That(_portC.GetPinState(SCL), Is.EqualTo(PinState.Low), "held from the first SCL fall after the START");
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);

        var (_, ack) = BusByte(0x84);
        Assert.That(ack, Is.True);
        Assert.That(Status, Is.EqualTo(0x60));
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        BusByte(0x22);
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        BusStop();
        Assert.That(Status, Is.EqualTo(0xA0));
    }

    [Test(Description = "Slave transmitter on the pins: SLA+R gives 0xA8, TWDR goes out from the TWINT write, ACK 0xB8, NACK 0xC0, and then SDA stays released")]
    public void Slave_TransmitsOnThePins()
    {
        SlaveListening();
        BusStart();
        var (_, ack) = BusByte(0x85);
        Assert.That(ack, Is.True);
        Assert.That(Status, Is.EqualTo(0xA8));

        Cpu.WriteData(TWDR, 0x5A);
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        var (read, _) = BusByte(0xff, ackBit: false);
        Assert.That(read, Is.EqualTo(0x5A));
        Assert.That(Status, Is.EqualTo(0xB8));

        Cpu.WriteData(TWDR, 0xC3);
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        (read, _) = BusByte(0xff, ackBit: true);
        Assert.That(read, Is.EqualTo(0xC3));
        Assert.That(Status, Is.EqualTo(0xC0));
        Assert.That(_portC.GetPinState(SCL), Is.EqualTo(PinState.Low));

        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        (read, _) = BusByte(0xff, ackBit: true);
        Assert.That(read, Is.EqualTo(0xff), "not addressed any more");
        Assert.That(TwintSet, Is.False);
    }

    [Test(Description = "Slave: an address it does not own is not acknowledged and raises nothing; a general call is acknowledged with TWGCE (0x70, then 0x90)")]
    public void Slave_OtherAddressAndGeneralCall()
    {
        SlaveListening();
        BusStart();
        var (_, ack) = BusByte(0x90);
        Assert.That(ack, Is.False);
        Assert.That(TwintSet, Is.False);
        BusStop();

        BusStart();
        (_, ack) = BusByte(0x00);
        Assert.That(ack, Is.False, "no TWGCE");
        BusStop();

        Cpu.WriteData(TWAR, 0x84 | TWGCE);
        BusStart();
        (_, ack) = BusByte(0x00);
        Assert.That(ack, Is.True);
        Assert.That(Status, Is.EqualTo(0x70));
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        BusByte(0x12);
        Assert.That(Status, Is.EqualTo(0x90));
    }

    [Test(Description = "Slave: the address match works with the I/O clock stopped by sleep, but not with PRTWI set")]
    public void Slave_AddressMatchWithTheClockStopped()
    {
        SlaveListening();
        _twi.ClockGate.SetStoppedBySleep(true);
        BusStart();
        var (_, ack) = BusByte(0x84);
        Assert.That(ack, Is.True);
        Assert.That(Status, Is.EqualTo(0x60));
        Assert.That(_portC.GetPinState(SCL), Is.EqualTo(PinState.Low), "SCL held during the wake-up");
        _twi.ClockGate.SetStoppedBySleep(false);
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        BusStop();
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);

        _twi.ClockGate.PowerReduced = true;
        BusStart();
        (_, ack) = BusByte(0x84);
        Assert.That(ack, Is.False);
    }

    [Test(Description = "Slave: a STOP in the middle of a data byte is a bus error, 0x00")]
    public void Slave_StopInsideAByteIsABusError()
    {
        SlaveListening();
        BusStart();
        BusByte(0x84);
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        BusBit(true);
        BusBit(false);
        BusStop();
        Assert.That(TwintSet, Is.True);
        Assert.That(Status, Is.EqualTo(0x00));
    }

    // ── Who has the bus ──────────────────────────────────────────────────────

    [Test(Description = "BusOnPins: true by default and with the NoopTwiEventHandler, false once a host installs a handler or calls a SimulateIncoming method, and settable")]
    public void BusOnPins_FollowsTheHost()
    {
        Assert.That(_twi.BusOnPins, Is.True);
        _twi.EventHandler = new AckAll(_twi);
        Assert.That(_twi.BusOnPins, Is.False);
        _twi.EventHandler = new NoopTwiEventHandler(_twi);
        Assert.That(_twi.BusOnPins, Is.True);
        _twi.SimulateIncomingStop();
        Assert.That(_twi.BusOnPins, Is.False);
        _twi.BusOnPins = true;
        Assert.That(_twi.BusOnPins, Is.True);
    }

    [Test(Description = "Slave driven by events: SDA falling while SCL is high on the pins is not a repeated START, and the host's next byte is taken")]
    public void Slave_DrivenByEvents_IgnoresThePins()
    {
        SlaveListening();
        Assert.That(_twi.SimulateIncomingAddress(0x42, true), Is.True);
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        Assert.That(_twi.SimulateIncomingData(0x11), Is.True);
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);

        // The host copies the bus levels onto the pins
        _portC.SetPinValue(SDA, false);
        Run(4);
        _portC.SetPinValue(SDA, true);
        Run(4);

        Assert.That(TwintSet, Is.False);
        Assert.That(_portC.GetPinState(SCL), Is.Not.EqualTo(PinState.Low));
        Assert.That(_twi.SimulateIncomingData(0x22), Is.True);
        Assert.That(Status, Is.EqualTo(0x80));
    }

    [Test(Description = "Slave with a byte-level handler installed: an address on the pins is not acknowledged")]
    public void Slave_WithAHandler_DoesNotListen()
    {
        _twi.EventHandler = new AckAll(_twi);
        SlaveListening();
        BusStart();
        var (_, ack) = BusByte(0x84);
        Assert.That(ack, Is.False);
        Assert.That(TwintSet, Is.False);
    }

    [Test(Description = "Master: a START drawn on the watched pins, then the watcher removed: the STOP by the handler leaves both lines released")]
    public void Master_WatcherRemovedMidTransaction_ReleasesTheLines()
    {
        _twi.EventHandler = new AckAll(_twi);
        _portC.SetPinValue(SDA, true);
        _portC.SetPinValue(SCL, true);
        Action<bool> watcher = _ => { };
        _portC.AddPinInputListener(SDA, watcher);
        Cpu.WriteData(TWCR, TWEN);
        Command(TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);
        Assert.That(SdaLine || SclLine, Is.False, "the START drawn");

        _portC.RemovePinInputListener(SDA, watcher);
        Cpu.WriteData(TWDR, 0xA4);
        Command(TWINT | TWEN);
        RunUntil(() => TwintSet);
        Command(TWINT | TWSTO | TWEN);
        Run(100);

        Assert.That(Status, Is.EqualTo(0xf8));
        Assert.That(SdaLine && SclLine, Is.True);
    }

    [Test(Description = "Master: a handler installed after a START made on the pins: the rest goes through the handler and the lines are released")]
    public void Master_HandlerInstalledAfterStartOnThePins_ReleasesTheLines()
    {
        _portC.SetPinValue(SDA, true);
        _portC.SetPinValue(SCL, true);
        Cpu.WriteData(TWCR, TWEN);
        Command(TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);
        _twi.EventHandler = new AckAll(_twi);

        Cpu.WriteData(TWDR, 0xA4);
        Command(TWINT | TWEN);
        RunUntil(() => TwintSet);
        Assert.That(Status, Is.EqualTo(0x18), "the handler's ACK");
        Command(TWINT | TWSTO | TWEN);
        Run(100);

        Assert.That(SdaLine && SclLine, Is.True);
    }

    // The test as another master holds the bus; this chip asks for a START, which waits for the STOP
    private void StartWaitingForTheBus()
    {
        SlaveListening();
        BusStart();
        Command(TWINT | TWSTA | TWEA | TWEN);
        Run(100);
        Assert.That(TwintSet, Is.False);
    }

    [Test(Description = "Master: a START waiting for the bus is withdrawn when TWSTA is written zero; the STOP then raises 0xA0 and nothing else")]
    public void Master_PendingStartWithdrawnByTwsta()
    {
        StartWaitingForTheBus();
        BusByte(0x84);
        Assert.That(Status, Is.EqualTo(0x60));
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN); // as Wire's slave interrupt routine: TWSTA clear
        BusByte(0x11);
        Assert.That(Status, Is.EqualTo(0x80));
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);

        BusStop();
        Assert.That(Status, Is.EqualTo(0xA0));
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        Run(200);

        Assert.That(TwintSet, Is.False);
        Assert.That(SdaLine, Is.True, "no START sent");
    }

    [Test(Description = "Master: a START still requested when the STOP raises 0xA0 waits while TWINT is set, and goes out when the firmware writes TWINT with TWSTA")]
    public void Master_PendingStartWaitsForTwint()
    {
        StartWaitingForTheBus();
        BusByte(0x84);
        Cpu.WriteData(TWCR, TWINT | TWSTA | TWEA | TWEN);
        BusByte(0x11);
        Cpu.WriteData(TWCR, TWINT | TWSTA | TWEA | TWEN);

        BusStop();
        Assert.That(Status, Is.EqualTo(0xA0));
        Run(200);
        Assert.That(Status, Is.EqualTo(0xA0), "nothing on the bus while TWINT is set");
        Assert.That(SdaLine, Is.True);

        // "A START condition will be transmitted when the bus becomes free" (status 0xA0, TWSTA = 1)
        Command(TWINT | TWSTA | TWEA | TWEN);
        RunUntil(() => TwintSet);
        Assert.That(Status, Is.EqualTo(0x08));
    }

    // ── Two chips ────────────────────────────────────────────────────────────

    // A chip whose program the test plays by writing its registers
    private sealed class Chip
    {
        public readonly AvrCpu Cpu;
        public readonly GpioPort PortC;
        public readonly TwiPeripheral Twi;

        public Chip()
        {
            Cpu = new AvrCpu(new ushort[0x100], 2048);
            PortC = new GpioPort(Cpu, GpioPort.PortCConfig);
            Twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
        }

        public int Status => Cpu.Mmio.Data[TWSR] & 0xf8;
        public bool Twint => (Cpu.Mmio.Data[TWCR] & TWINT) != 0;
    }

    /// <summary>
    /// Two-wire bus: each line is the wired AND of what the chips pull, high from the pull-up resistor otherwise.
    /// A falling SCL reaches the chips before an SDA change, and a rising one after it.
    /// </summary>
    internal sealed class Bus
    {
        private readonly List<(GpioPort Port, byte Sda, byte Scl)> _chips = new();
        private bool _sda = true;
        private bool _scl = true;
        private bool _updating;
        private bool _again;

        public void Attach(GpioPort port, byte sda, byte scl)
        {
            _chips.Add((port, sda, scl));
            port.SetPinValue(sda, true);
            port.SetPinValue(scl, true);
            port.AddListener((_, _) => Update());
        }

        private void Update()
        {
            if (_updating)
            {
                _again = true;
                return;
            }
            _updating = true;
            do
            {
                _again = false;
                var sda = true;
                var scl = true;
                foreach (var (port, sdaPin, sclPin) in _chips)
                {
                    sda &= port.GetPinState(sdaPin) != PinState.Low;
                    scl &= port.GetPinState(sclPin) != PinState.Low;
                }
                if (!scl && _scl) SetScl(false);
                if (sda != _sda)
                {
                    _sda = sda;
                    foreach (var (port, sdaPin, _) in _chips) port.SetPinValue(sdaPin, sda);
                }
                if (scl && !_scl) SetScl(true);
            } while (_again);
            _updating = false;
        }

        private void SetScl(bool level)
        {
            _scl = level;
            foreach (var (port, _, sclPin) in _chips) port.SetPinValue(sclPin, level);
        }
    }

    private static void Lockstep(Chip a, Chip b, Func<bool> until, int limit = 100_000)
    {
        for (var i = 0; i < limit && !until(); i++)
        {
            a.Cpu.Cycles++;
            a.Cpu.Tick();
            b.Cpu.Cycles++;
            b.Cpu.Tick();
        }
        Assert.That(until(), Is.True, "condition not met in time");
    }

    [Test(Description = "Two chips wired SDA to SDA and SCL to SCL: a write, then a read after a repeated START, each status on both sides")]
    public void TwoChips_WriteThenReadWithRepeatedStart()
    {
        var master = new Chip();
        var slave = new Chip();
        var bus = new Bus();
        bus.Attach(master.PortC, SDA, SCL);
        bus.Attach(slave.PortC, SDA, SCL);
        slave.Cpu.WriteData(TWAR, 0x84);
        slave.Cpu.WriteData(TWCR, TWEN | TWEA);
        master.Cpu.WriteData(TWBR, 12);
        master.Cpu.WriteData(TWCR, TWEN);
        var masterStatuses = new List<int>();
        var slaveStatuses = new List<int>();

        void MasterStep(int twcr, int? twdr = null)
        {
            if (twdr != null) master.Cpu.WriteData(TWDR, (byte)twdr);
            master.Cpu.WriteData(TWCR, (byte)twcr);
            master.Cpu.Cycles++;
            master.Cpu.Tick();
        }

        // The slave's firmware answers each status at once: it stores what it gets, sends 0xA1 then 0xB2
        var received = new List<byte>();
        var reply = new Queue<byte>(new byte[] { 0xA1, 0xB2 });
        void Serve()
        {
            while (slave.Twint)
            {
                var status = slave.Status;
                slaveStatuses.Add(status);
                if (status is 0x80) received.Add(slave.Cpu.Mmio.Data[TWDR]);
                if (status is 0xA8 or 0xB8) slave.Cpu.WriteData(TWDR, reply.Count > 0 ? reply.Dequeue() : (byte)0xff);
                slave.Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
            }
        }

        bool Wait()
        {
            Lockstep(master, slave, () => { Serve(); return master.Twint; });
            masterStatuses.Add(master.Status);
            return true;
        }

        MasterStep(TWINT | TWSTA | TWEN); Wait();
        MasterStep(TWINT | TWEN, 0x84); Wait();
        MasterStep(TWINT | TWEN, 0x10); Wait();
        MasterStep(TWINT | TWEN, 0x20); Wait();
        MasterStep(TWINT | TWSTA | TWEN); Wait();
        MasterStep(TWINT | TWEN, 0x85); Wait();
        MasterStep(TWINT | TWEA | TWEN); Wait();
        var first = master.Cpu.Mmio.Data[TWDR];
        MasterStep(TWINT | TWEN); Wait();
        var second = master.Cpu.Mmio.Data[TWDR];
        MasterStep(TWINT | TWSTO | TWEN);
        Lockstep(master, slave, () => { Serve(); return (master.Cpu.Mmio.Data[TWCR] & TWSTO) == 0; });
        Lockstep(master, slave, () => { Serve(); return true; });

        Assert.Multiple(() =>
        {
            Assert.That(masterStatuses, Is.EqualTo(new[] { 0x08, 0x18, 0x28, 0x28, 0x10, 0x40, 0x50, 0x58 }));
            Assert.That(slaveStatuses, Is.EqualTo(new[] { 0x60, 0x80, 0x80, 0xA0, 0xA8, 0xB8, 0xC0 }));
            Assert.That(received, Is.EqualTo(new byte[] { 0x10, 0x20 }));
            Assert.That(first, Is.EqualTo(0xA1));
            Assert.That(second, Is.EqualTo(0xB2));
        });
    }

    // ── Allocations ──────────────────────────────────────────────────────────

    [Test(Description = "Allocations: a master transaction on the pins, and a slave byte clocked on them, do not allocate")]
    public void PinTransfers_DoNotAllocate()
    {
        _portC.SetPinValue(SDA, true);
        _portC.SetPinValue(SCL, true);
        var falls = 0;
        _portC.AddPinInputListener(SCL, level =>
        {
            if (level || falls < 0) return;
            if (++falls == 8) _portC.SetPinValue(SDA, false);
            if (falls == 9) _portC.SetPinValue(SDA, true);
        });
        Cpu.WriteData(TWCR, TWEN);
        var acked = 0;
        Allocations.AssertNoAllocations(() =>
        {
            Command(TWINT | TWSTA | TWEN);
            Run(17);
            falls = 0;
            Cpu.WriteData(TWDR, 0xA4);
            Command(TWINT | TWEN);
            Run(9 * 16 + 1);
            if (Status == 0x18) acked++;
            falls = -1;
            Command(TWINT | TWSTO | TWEN);
            Run(37); // the STOP, and the bus free time before the next START (Table 29-14, tBUF: two half periods)
        });
        Assert.That(acked, Is.EqualTo(1064));

        Cpu.WriteData(TWAR, 0x84);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        var bytes = 0;
        Allocations.AssertNoAllocations(() =>
        {
            BusStart();
            BusByte(0x84);
            Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
            BusByte(0x5A);
            if (Status == 0x80) bytes++;
            Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
            BusStop();
            Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        });
        Assert.That(bytes, Is.EqualTo(1064));
    }
}
