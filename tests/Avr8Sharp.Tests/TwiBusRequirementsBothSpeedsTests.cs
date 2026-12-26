using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The rows of "2-wire Serial Bus Requirements" (ATmega328P 29.7, Table 29-14; ATmega2560 31.6, Table 31-7) that a
/// device on SDA and SCL sees in CPU clock cycles, at fSCL = 100 kHz and 400 kHz with fCK = 16 MHz: "The ... 2-wire
/// Serial Interface meets or exceeds these requirements under the noted conditions". A master and an acknowledging
/// slave on one bus (<see cref="TwiPins.Bus"/>); every edge is dated with Cpu.EventCycle as the master's port sees it.
/// One cycle is 62.5 ns. Characteristics audit of the fifth pass.
/// </summary>
[TestFixture(false)]
[TestFixture(true)]
public class TwiBusRequirementsBothSpeeds(bool mega2560)
{
    const int TWBR = 0xb8, TWSR = 0xb9, TWAR = 0xba, TWDR = 0xbb, TWCR = 0xbc;
    const int TWEN = 0x04, TWSTO = 0x10, TWSTA = 0x20, TWEA = 0x40, TWINT = 0x80;
    const double NsPerCycle = 62.5;

    internal sealed class Chip
    {
        public readonly AvrCpu Cpu = new(new ushort[0x100], 8192);
        public readonly GpioPort Port;
        public readonly byte Sda, Scl;
        public Action<Chip>? Firmware;

        public Chip(bool mega2560, int twbr, int twar = 0xfe, int twcr = TWEN)
        {
            Port = new GpioPort(Cpu, mega2560 ? GpioPort.Mega2560PortDConfig : GpioPort.PortCConfig);
            _ = new TwiPeripheral(Cpu, mega2560 ? TwiPeripheral.Mega2560TwiConfig : TwiPeripheral.TwiConfig, 16_000_000);
            Sda = mega2560 ? (byte)1 : (byte)4;
            Scl = mega2560 ? (byte)0 : (byte)5;
            Cpu.WriteData(TWBR, (byte)twbr);
            Cpu.WriteData(TWAR, (byte)twar);
            Cpu.WriteData(TWCR, (byte)twcr);
        }

        public int Status => Cpu.Mmio.Data[TWSR] & 0xf8;
        public bool Twint => (Cpu.Mmio.Data[TWCR] & TWINT) != 0;
        public bool Twsto => (Cpu.Mmio.Data[TWCR] & TWSTO) != 0;
        public void W(int twcr) => Cpu.WriteData(TWCR, (byte)twcr);
    }

    private readonly List<Chip> _chips = new();
    internal readonly List<(ulong Cycle, char Line, bool Level)> _edges = new();
    private TwiPins.Bus _bus = null!;

    [SetUp]
    public void SetUp() => Clear();

    internal void Clear()
    {
        _chips.Clear();
        _edges.Clear();
        _bus = new TwiPins.Bus();
    }

    internal Chip Add(Chip chip)
    {
        _bus.Attach(chip.Port, chip.Sda, chip.Scl);
        if (_chips.Count == 0)
        {
            chip.Port.AddPinInputListener(chip.Sda, l => _edges.Add((chip.Cpu.EventCycle, 'D', l)));
            chip.Port.AddPinInputListener(chip.Scl, l => _edges.Add((chip.Cpu.EventCycle, 'C', l)));
        }
        _chips.Add(chip);
        return chip;
    }

    private void Step()
    {
        foreach (var c in _chips) c.Cpu.Cycles++;
        foreach (var c in _chips) c.Cpu.Tick();
        foreach (var c in _chips) if (c.Twint) c.Firmware?.Invoke(c);
    }

    private void Run(int cycles) { for (var i = 0; i < cycles; i++) Step(); }

    private void Until(Func<bool> condition, int limit = 200_000)
    {
        for (var i = 0; i < limit && !condition(); i++) Step();
        Assert.That(condition(), Is.True, "condition not met in time");
    }

    internal int Do(Chip m, int twcr) { m.W(twcr); Until(() => m.Twint); return m.Status; }

    internal int Send(Chip m, int value) { m.Cpu.WriteData(TWDR, (byte)value); return Do(m, TWINT | TWEN); }

    // A master writing 0x55 and 0xAA to slave 0x42, a repeated START, a read of two bytes (ACK, then NOT ACK) and a STOP
    internal Chip Transaction(int twbr)
    {
        var m = Add(new Chip(mega2560, twbr));
        var s = Add(new Chip(mega2560, twbr, 0x84, TWEN | TWEA));
        s.Firmware = c =>
        {
            if (c.Status is 0xA8 or 0xB8) c.Cpu.WriteData(TWDR, 0x96);
            c.W(TWINT | TWEA | TWEN);
        };
        Assert.That(Do(m, TWINT | TWSTA | TWEN), Is.EqualTo(0x08));
        Assert.That(Send(m, 0x84), Is.EqualTo(0x18));
        Assert.That(Send(m, 0x55), Is.EqualTo(0x28));
        Assert.That(Send(m, 0xAA), Is.EqualTo(0x28));
        Assert.That(Do(m, TWINT | TWSTA | TWEN), Is.EqualTo(0x10));
        Assert.That(Send(m, 0x85), Is.EqualTo(0x40));
        Assert.That(Do(m, TWINT | TWEA | TWEN), Is.EqualTo(0x50));
        Assert.That(Do(m, TWINT | TWEN), Is.EqualTo(0x58));
        m.W(TWINT | TWSTO | TWEN);
        Until(() => !m.Twsto);
        Run(400);
        return m;
    }

    // The low and the high periods of SCL from the START's SCL fall to the STOP's SCL rise
    private (List<ulong> Low, List<ulong> High) SclPeriods()
    {
        var scl = _edges.Where(e => e.Line == 'C').ToList();
        var low = new List<ulong>();
        var high = new List<ulong>();
        for (var i = 1; i < scl.Count; i++)
            (scl[i - 1].Level ? high : low).Add(scl[i].Cycle - scl[i - 1].Cycle);
        return (low, high);
    }

    // Every SDA change made while SCL is low, in a low period shorter than a whole SCL period (not the one after a START, which
    // lasts while TWINT is set and the firmware loads the next byte): (cycles since the SCL fall, cycles to the next SCL rise)
    private List<(ulong Hold, ulong Setup)> DataChanges(int twbr)
    {
        var period = (ulong)(16 + 2 * twbr);
        var result = new List<(ulong, ulong)>();
        var scl = true;
        ulong fall = 0;
        // The low period after a START or a repeated START lasts while TWINT is set: the TWI stretches it, and the
        // data hold time's maximum does not apply to it (on the ATmega2560, whose low period is two cycles short, it
        // comes out under a period and would pass the filter below)
        var started = false;
        var stretched = false;
        for (var i = 0; i < _edges.Count; i++)
        {
            var e = _edges[i];
            if (e.Line == 'C')
            {
                scl = e.Level;
                if (!scl) { fall = e.Cycle; stretched = started; started = false; }
                continue;
            }
            if (scl) { if (!e.Level) started = true; continue; }
            if (stretched) continue;
            var rise = _edges.Skip(i + 1).First(x => x is { Line: 'C', Level: true }).Cycle;
            if (rise - fall < period) result.Add((e.Cycle - fall, rise - e.Cycle));
        }
        return result;
    }

    // Each START and repeated START: the cycles from SDA's fall with SCL high to SCL's fall
    internal static List<ulong> StartHolds(List<(ulong Cycle, char Line, bool Level)> edges)
    {
        var holds = new List<ulong>();
        var scl = true;
        for (var i = 0; i < edges.Count; i++)
        {
            var e = edges[i];
            if (e.Line == 'C') { scl = e.Level; continue; }
            if (!scl || e.Level) continue;
            holds.Add(edges.Skip(i + 1).First(x => x is { Line: 'C', Level: false }).Cycle - e.Cycle);
        }
        return holds;
    }

    [TestCase(72, 4000.0, Description = "tHD;STA \"Hold Time (repeated) START Condition\", fSCL <= 100 kHz: 4.0 us min, the START")]
    [TestCase(12, 600.0, Description = "tHD;STA, fSCL > 100 kHz: 0.6 us min, the START")]
    public void StartHoldTime(int twbr, double minNs)
    {
        Transaction(twbr);
        var holds = StartHolds(_edges);
        Assert.That(holds, Has.Count.EqualTo(2), "a START and a repeated START");
        Assert.That(holds[0] * NsPerCycle, Is.GreaterThanOrEqualTo(minNs));
    }

    [Test(Description = "tHD;STA \"Hold Time (repeated) START Condition\", fSCL > 100 kHz: 0.6 us min, the repeated START")]
    public void RepeatedStartHoldTimeAt400kHz()
    {
        Transaction(12);
        var holds = StartHolds(_edges);
        Assert.That(holds, Has.Count.EqualTo(2), "a START and a repeated START");
        Assert.That(holds[1] * NsPerCycle, Is.GreaterThanOrEqualTo(600.0));
    }

    [TestCase(72, 4700.0, Description = "tLOW \"Low Period of the SCL Clock\", fSCL <= 100 kHz: 4.7 us min")]
    public void SclLowPeriod(int twbr, double minNs)
    {
        Transaction(twbr);
        var (low, _) = SclPeriods();
        Assert.That(low, Has.Count.GreaterThan(40));
        Assert.That(low.Min() * NsPerCycle, Is.GreaterThanOrEqualTo(minNs));
    }

    [TestCase(72, 4000.0, Description = "tHIGH \"High period of the SCL clock\", fSCL <= 100 kHz: 4.0 us min")]
    [TestCase(12, 600.0, Description = "tHIGH, fSCL > 100 kHz: 0.6 us min")]
    public void SclHighPeriod(int twbr, double minNs)
    {
        Transaction(twbr);
        var (_, high) = SclPeriods();
        Assert.That(high, Has.Count.GreaterThan(40));
        Assert.That(high.Min() * NsPerCycle, Is.GreaterThanOrEqualTo(minNs));
    }

    [TestCase(72, 250.0, 3450.0, Description = "tSU;DAT \"Data setup time\" 250 ns min and tHD;DAT \"Data hold time\" 0 to 3.45 us, fSCL <= 100 kHz")]
    [TestCase(12, 100.0, 900.0, Description = "tSU;DAT 100 ns min and tHD;DAT 0 to 0.9 us, fSCL > 100 kHz")]
    public void DataSetupAndHoldTimes(int twbr, double setupNs, double maxHoldNs)
    {
        Transaction(twbr);
        var changes = DataChanges(twbr);
        Assert.That(changes, Has.Count.GreaterThan(20));
        Assert.That(changes.Min(c => c.Setup) * NsPerCycle, Is.GreaterThanOrEqualTo(setupNs), "tSU;DAT");
        Assert.That(changes.Max(c => c.Hold) * NsPerCycle, Is.LessThanOrEqualTo(maxHoldNs), "tHD;DAT max");
    }

    [Test(Description = "tSU;STA \"Set-up time for a repeated START condition\", fSCL > 100 kHz: 0.6 us min, from SCL high to the repeated START's SDA fall")]
    public void RepeatedStartSetupTimeAt400kHz()
    {
        var m = Add(new Chip(mega2560, 12));
        Do(m, TWINT | TWSTA | TWEN);
        Send(m, 0xA4);
        _edges.Clear();
        Assert.That(Do(m, TWINT | TWSTA | TWEN), Is.EqualTo(0x10));
        var sclRise = _edges.First(e => e is { Line: 'C', Level: true }).Cycle;
        var sdaFall = _edges.Last(e => e is { Line: 'D', Level: false } && e.Cycle >= sclRise).Cycle;
        Assert.That((sdaFall - sclRise) * NsPerCycle, Is.GreaterThanOrEqualTo(600.0));
    }

    [Test(Description = "tSU;STO \"Setup time for STOP condition\", fSCL > 100 kHz: 0.6 us min, from SCL high to the STOP's SDA rise")]
    public void StopSetupTimeAt400kHz()
    {
        var m = Add(new Chip(mega2560, 12));
        Do(m, TWINT | TWSTA | TWEN);
        Send(m, 0xA4);
        _edges.Clear();
        m.W(TWINT | TWSTO | TWEN);
        Until(() => !m.Twsto);
        Run(100);
        var sclRise = _edges.Last(e => e is { Line: 'C', Level: true }).Cycle;
        var sdaRise = _edges.Last(e => e is { Line: 'D', Level: true }).Cycle;
        Assert.That((sdaRise - sclRise) * NsPerCycle, Is.GreaterThanOrEqualTo(600.0));
    }
}
