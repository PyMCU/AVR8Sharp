using AVR8Sharp.Core.Peripherals;
using Chip = Avr8Sharp.Tests.TwiBusRequirementsBothSpeeds.Chip;

namespace Avr8Sharp.Tests;

/// <summary>
/// Findings of the characteristics audit (fifth pass) in "2-wire Serial Bus Requirements": ATmega328P 29.7, Table 29-14,
/// ATmega2560 31.6, Table 31-7, which "the ... 2-wire Serial Interface meets or exceeds ... under the noted conditions".
/// fCK = 16 MHz, one cycle 62.5 ns. The master's SCL period is 16 + 2 * TWBR cycles (from the characteristics audit).
/// </summary>
[TestFixture]
public class TwiBusRequirementsCharacteristics
{
    const int TWDR = 0xbb;
    const int TWEN = 0x04, TWSTA = 0x20, TWINT = 0x80;
    const double NsPerCycle = 62.5;

    private readonly List<(ulong Cycle, char Line, bool Level)> _edges = new();

    // A lone master: START, SLA+W 0xA4 (no slave: NOT ACK, 0x20), one data byte, as the master's port sees the bus
    private void Run(bool mega2560, int twbr)
    {
        _edges.Clear();
        var bus = new TwiPins.Bus();
        var m = new Chip(mega2560, twbr);
        bus.Attach(m.Port, m.Sda, m.Scl);
        m.Port.AddPinInputListener(m.Sda, l => _edges.Add((m.Cpu.EventCycle, 'D', l)));
        m.Port.AddPinInputListener(m.Scl, l => _edges.Add((m.Cpu.EventCycle, 'C', l)));
        void Do(int twcr)
        {
            m.W(twcr);
            for (var i = 0; i < 100_000 && !m.Twint; i++) { m.Cpu.Cycles++; m.Cpu.Tick(); }
            Assert.That(m.Twint, Is.True, "TWINT in time");
        }
        Do(TWINT | TWSTA | TWEN);
        m.Cpu.WriteData(TWDR, 0xA4);
        Do(TWINT | TWEN);
        Assert.That(m.Status, Is.EqualTo(0x20));
        m.Cpu.WriteData(TWDR, 0x55);
        Do(TWINT | TWEN);
    }

    // The SCL low periods (those TWINT stretches among them), and each SDA change's time since SCL fell in a low period shorter
    // than a whole SCL period (not the one after the START, which lasts while TWINT is set)
    private (List<ulong> Low, List<ulong> Hold) Measure(int twbr)
    {
        var period = (ulong)(16 + 2 * twbr);
        var low = new List<ulong>();
        var hold = new List<ulong>();
        var pending = new List<ulong>();
        var scl = true;
        ulong fall = 0;
        // The low period after the START lasts while TWINT is set, stretched by the TWI: the hold time's maximum does not
        // apply to it (on the ATmega2560, whose low period is two cycles short, it comes out under a period)
        var started = false;
        var stretched = false;
        foreach (var e in _edges)
        {
            if (e.Line == 'C')
            {
                if (!e.Level) { fall = e.Cycle; pending.Clear(); stretched = started; started = false; }
                else if (!scl)
                {
                    low.Add(e.Cycle - fall);
                    if (e.Cycle - fall < period && !stretched) hold.AddRange(pending);
                }
                scl = e.Level;
            }
            else if (!scl) pending.Add(e.Cycle - fall);
            else if (!e.Level) started = true;
        }
        return (low, hold);
    }

    // Every edition of the ATmega328P's datasheet found (Atmel 7810D-AVR-01/15 automotive ATmega328P, Atmel 42735B ATmega328/P
    // 11/2016, Microchip DS40002061B) has the row's notes 1 to 5 only, without the ATmega2560's notes 6 and 7 on the low
    // period: the low period is half the period, as the bit rate formula gives it, and the row's 1.3 us minimum is not met
    // between 384.6 and 400 kHz, at 16 MHz at TWBR 12 alone (1.25 us). A choice, written down in the docs.
    [Test(Description = "ATmega328P Table 29-14, tLOW, fSCL > 100 kHz: 1.3 us min; at 400 kHz (TWBR 12) the low half is 20 cycles, 1.25 us, the one setting at 16 MHz where the formula and the row disagree; at TWBR 13 it is 21 cycles, 1.3125 us")]
    public void Mega328_SclLowPeriodAt400kHz()
    {
        Run(false, 12);
        var (low, _) = Measure(12);
        Assert.That(low, Has.Count.GreaterThan(10));
        Assert.That(low.Min(), Is.EqualTo(20UL), "half the period");
        Run(false, 13);
        (low, _) = Measure(13);
        Assert.That(low.Min() * NsPerCycle, Is.GreaterThanOrEqualTo(1300.0));
    }

    [TestCase(false, 152, 3450.0, Description = "ATmega328P Table 29-14, tHD;DAT \"Data hold time\", fSCL <= 100 kHz: 3.45 us max (55.2 cycles); fSCL = 50 kHz (TWBR 152): the emulator moves SDA 80 cycles (5 us) after SCL falls")]
    [TestCase(false, 32, 900.0, Description = "ATmega328P Table 29-14, tHD;DAT, fSCL > 100 kHz: 0.9 us max (14.4 cycles); fSCL = 200 kHz (TWBR 32): the emulator moves SDA 20 cycles (1.25 us) after SCL falls")]
    [TestCase(true, 152, 3450.0, Description = "ATmega2560 Table 31-7, tHD;DAT, fSCL <= 100 kHz: 3.45 us max; fSCL = 50 kHz (TWBR 152): 80 cycles")]
    [TestCase(true, 32, 900.0, Description = "ATmega2560 Table 31-7, tHD;DAT, fSCL > 100 kHz: 0.9 us max; fSCL = 200 kHz (TWBR 32): 20 cycles")]
    public void DataHoldTimeMaximum(bool mega2560, int twbr, double maxNs)
    {
        Run(mega2560, twbr);
        var (_, hold) = Measure(twbr);
        Assert.That(hold, Has.Count.GreaterThan(5));
        Assert.That(hold.Max() * NsPerCycle, Is.LessThanOrEqualTo(maxNs));
    }

    [TestCase(72, Description = "fSCL = 100 kHz (TWBR 72, a period of 160 cycles): low 78 cycles")]
    [TestCase(12, Description = "fSCL = 400 kHz (TWBR 12, 40 cycles): low 18 cycles")]
    [Description("ATmega2560 Table 31-7, notes 6 and 7: \"The actual low period generated by the ATmega640/1280/1281/2560/2561 2-wire Serial " +
                 "Interface is (1/fSCL - 2/fCK), thus fCK must be greater than 6MHz for the low time requirement to be strictly met at fSCL = 100kHz\"; " +
                 "\"... thus the low time requirement will not be strictly met for fSCL > 308kHz when fCK = 8MHz\". Both conclusions follow from half " +
                 "the period less two CPU cycles (8 MHz / 26 = 307.7 kHz is the last setting with 13 - 2 = 11 cycles >= 1.3 us), the formula's " +
                 "1/fSCL standing for half the period; read literally (the whole period less two cycles) it contradicts the emulator as well. " +
                 "The emulator holds SCL low for exactly half the period")]
    public void Mega2560_LowPeriodIsHalfThePeriodLessTwoCycles(int twbr)
    {
        Run(true, twbr);
        var (low, _) = Measure(twbr);
        var period = 16 + 2 * twbr;
        Assert.That(low, Has.Count.GreaterThan(10));
        // The lows that TWINT stretches are longer; the shortest is the one the bit rate generator makes
        Assert.That(low.Min(), Is.EqualTo((ulong)(period / 2 - 2)));
    }

    [TestCase(false, Description = "ATmega328P Table 29-14")]
    [TestCase(true, Description = "ATmega2560 Table 31-7")]
    [Description("tHD;STA \"Hold Time (repeated) START Condition\", fSCL <= 100 kHz: 4.0 us min (64 cycles), for the repeated START: the emulator " +
                 "pulls SCL low a quarter period (40 cycles, 2.5 us at TWBR 72) after the repeated START's SDA fall")]
    public void RepeatedStartHoldTimeAt100kHz(bool mega2560)
    {
        var t = new TwiBusRequirementsBothSpeeds(mega2560);
        t.Clear();
        t.Transaction(72);
        var holds = TwiBusRequirementsBothSpeeds.StartHolds(t._edges);
        Assert.That(holds, Has.Count.EqualTo(2), "a START and a repeated START");
        Assert.That(holds[1] * NsPerCycle, Is.GreaterThanOrEqualTo(4000.0));
    }

    [TestCase(false, Description = "ATmega328P Table 29-14")]
    [TestCase(true, Description = "ATmega2560 Table 31-7")]
    [Description("tBUF \"Bus free time between a STOP and START condition\", fSCL > 100 kHz: 1.3 us min (20.8 cycles), a master's own STOP " +
                 "followed by a START (TWSTA and TWSTO written together) at TWBR 12: the emulator leaves 10 cycles (0.625 us). The same row at " +
                 "fSCL <= 100 kHz is the first wave's TwiBusTimingRequirementsFinding")]
    public void BusFreeTimeAt400kHz(bool mega2560)
    {
        var t = new TwiBusRequirementsBothSpeeds(mega2560);
        t.Clear();
        var m = t.Add(new Chip(mega2560, 12));
        t.Do(m, TWINT | TWSTA | TWEN);
        t.Send(m, 0xA4);
        t._edges.Clear();
        Assert.That(t.Do(m, TWINT | TWSTA | 0x10 | TWEN), Is.EqualTo(0x08));
        var scl = true;
        ulong? stop = null;
        ulong free = 0;
        foreach (var e in t._edges)
        {
            if (e.Line == 'C') { scl = e.Level; continue; }
            if (!scl) continue;
            if (e.Level) stop = e.Cycle;
            else if (stop is { } p) { free = e.Cycle - p; break; }
        }
        Assert.That(stop, Is.Not.Null, "a STOP");
        Assert.That(free * NsPerCycle, Is.GreaterThanOrEqualTo(1300.0));
    }
}
