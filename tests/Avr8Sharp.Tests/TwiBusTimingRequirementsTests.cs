using AVR8Sharp.Core.Peripherals;
using Chip = Avr8Sharp.Tests.TwiStatusTablesPins.Chip;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P 29.7 Two-wire Serial Interface Characteristics, to which 22.2.2 refers for "a detailed specification": "Table 29-14
/// describes the requirements for devices connected to the 2-wire Serial Bus. The ATmega48A/PA/88A/PA/168A/PA/328/P 2-wire Serial
/// Interface meets or exceeds these requirements under the noted conditions." For fSCL &lt;= 100 kHz: tBUF "Bus free time between a
/// STOP and START condition" 4.7 us min, tSU;STO "Setup time for STOP condition" 4.0 us min, tSU;STA "Set-up time for a repeated
/// START condition" 4.7 us min. At 16 MHz with TWBR 72 (SCL 100 kHz): 75.2, 64 and 75.2 cycles. ATmega2560 31.6, Table 31-7 (the
/// same sentence and values). From the fifth datasheet audit.
/// </summary>
[TestFixture(false)]
[TestFixture(true)]
public class TwiBusTimingRequirements(bool mega2560)
{
    const int TWBR = 0xb8;
    const int TWEN = 0x04, TWSTO = 0x10, TWSTA = 0x20, TWEA = 0x40, TWINT = 0x80;
    private readonly byte SDA = mega2560 ? (byte)1 : (byte)4;
    private readonly byte SCL = mega2560 ? (byte)0 : (byte)5;

    private readonly List<Chip> _chips = new();
    private TwiPins.Bus _bus = null!;
    // Every edge on the bus as the first chip sees it: (cycle, line, level)
    private readonly List<(ulong Cycle, char Line, bool Level)> _edges = new();

    [SetUp]
    public void SetUp()
    {
        _chips.Clear();
        _edges.Clear();
        _bus = new TwiPins.Bus();
    }

    private Chip Add(Chip chip)
    {
        chip.Cpu.WriteData(TWBR, 72); // 16 + 2 * 72 = 160 cycles: 100 kHz at 16 MHz
        _bus.Attach(chip.PortC, SDA, SCL);
        if (_chips.Count == 0)
        {
            chip.PortC.AddPinInputListener(SDA, l => _edges.Add((chip.Cpu.EventCycle, 'D', l)));
            chip.PortC.AddPinInputListener(SCL, l => _edges.Add((chip.Cpu.EventCycle, 'C', l)));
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

    private void Until(Func<bool> condition, int limit = 100_000)
    {
        for (var i = 0; i < limit && !condition(); i++) Step();
        Assert.That(condition(), Is.True, "condition not met in time");
    }

    private int Do(Chip m, int twcr) { m.W(twcr); Until(() => m.Twint); return m.Status; }

    // The bus free time: from the STOP's SDA rise (SCL high) to the next START's SDA fall (SCL high)
    private ulong BusFree()
    {
        bool scl = true;
        ulong? stop = null;
        foreach (var e in _edges)
        {
            if (e.Line == 'C') { scl = e.Level; continue; }
            if (!scl) continue;
            if (e.Level) stop = e.Cycle;
            else if (stop is { } p) return e.Cycle - p;
        }
        Assert.Fail("no STOP followed by a START");
        return 0;
    }

    [Test(Description = "29.7 tBUF, fSCL <= 100 kHz, 4.7 us: a master's own STOP followed by a START (TWSTA and TWSTO written together after 0x20)")]
    public void OwnStopThenStart_BusFreeTime()
    {
        var m = Add(new Chip(mega2560: mega2560));
        Do(m, TWINT | TWSTA | TWEN);
        m.Twdr = 0xA4;
        Assert.That(Do(m, TWINT | TWEN), Is.EqualTo(0x20));
        _edges.Clear();
        Assert.That(Do(m, TWINT | TWSTA | TWSTO | TWEN), Is.EqualTo(0x08));
        Assert.That(BusFree(), Is.GreaterThanOrEqualTo(76UL));
    }

    [Test(Description = "29.7 tBUF, 4.7 us: the START a slave row (0x88, 1 0 1 1) left pending, after the other master's STOP")]
    public void PendingStartAfterAnotherMastersStop_BusFreeTime()
    {
        var m = Add(new Chip(mega2560: mega2560));
        var s = Add(new Chip(0x84, TWEN | TWEA, mega2560));
        Do(m, TWINT | TWSTA | TWEN);
        m.Twdr = 0x84;
        Do(m, TWINT | TWEN);
        s.W(TWINT | TWEN);
        m.Twdr = 0x11;
        Do(m, TWINT | TWEN);
        Until(() => s.Twint);
        Assert.That(s.Status, Is.EqualTo(0x88));
        s.W(TWINT | TWSTA | TWEA | TWEN);
        _edges.Clear();
        m.W(TWINT | TWSTO | TWEN);
        Until(() => s.Twint);
        Assert.That(s.Status, Is.EqualTo(0x08));
        Assert.That(BusFree(), Is.GreaterThanOrEqualTo(76UL));
    }

    [Test(Description = "29.7 tSU;STO, fSCL <= 100 kHz, 4.0 us: from SCL high to the STOP's SDA rise")]
    public void StopSetupTime()
    {
        var m = Add(new Chip(mega2560: mega2560));
        Do(m, TWINT | TWSTA | TWEN);
        m.Twdr = 0xA4;
        Do(m, TWINT | TWEN);
        _edges.Clear();
        m.W(TWINT | TWSTO | TWEN);
        Until(() => !m.Twsto);
        var sclRise = _edges.Last(e => e is { Line: 'C', Level: true }).Cycle;
        var sdaRise = _edges.Last(e => e is { Line: 'D', Level: true }).Cycle;
        Assert.That(sdaRise - sclRise, Is.GreaterThanOrEqualTo(64UL));
    }

    [Test(Description = "29.7 tSU;STA, fSCL <= 100 kHz, 4.7 us: from SCL high to the repeated START's SDA fall")]
    public void RepeatedStartSetupTime()
    {
        var m = Add(new Chip(mega2560: mega2560));
        Do(m, TWINT | TWSTA | TWEN);
        m.Twdr = 0xA4;
        Do(m, TWINT | TWEN);
        _edges.Clear();
        Assert.That(Do(m, TWINT | TWSTA | TWEN), Is.EqualTo(0x10));
        var sclRise = _edges.First(e => e is { Line: 'C', Level: true }).Cycle;
        var sdaFall = _edges.Last(e => e is { Line: 'D', Level: false } && e.Cycle >= sclRise).Cycle;
        Assert.That(sdaFall - sclRise, Is.GreaterThanOrEqualTo(76UL));
    }
}
