using AVR8Sharp.Core.Peripherals;
using Chip = Avr8Sharp.Tests.TwiStatusTablesPins.Chip;

namespace Avr8Sharp.Tests;

/// <summary>
/// The START that STA = 1 leaves pending in a slave row, on SDA and SCL. Tables 22-4 and 22-5 (24-4 and 24-5), rows 0x88, 0x98,
/// 0xA0, 0xC0, 0xC8, response 1 0 1 X: "Switched to the not addressed Slave mode ...; a START condition will be transmitted when
/// the bus becomes free"; TWCR TWSTA: "if the bus is not free, the TWI waits until a STOP condition is detected, and then generates
/// a new START condition"; 22.3.2: "After a REPEATED START, the bus is considered busy until the next STOP". Fifth datasheet audit.
/// </summary>
[TestFixture(false)]
[TestFixture(true)]
public class TwiPendingStartFromSlaveRowsFifthPass(bool mega2560)
{
    const int TWEN = 0x04, TWSTO = 0x10, TWSTA = 0x20, TWEA = 0x40, TWINT = 0x80;
    private readonly byte SDA = mega2560 ? (byte)1 : (byte)4;
    private readonly byte SCL = mega2560 ? (byte)0 : (byte)5;

    private readonly List<Chip> _chips = new();
    private TwiPins.Bus _bus = null!;
    // START and STOP conditions on the bus, with the chip that made them: the one pulling SDA low for an S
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
            chip.PortC.AddPinInputListener(SDA, level =>
            {
                if (!chip.Scl) return;
                if (level) { _conditions.Add("P"); return; }
                var by = _chips.FindIndex(c => c.PortC.GetPinState(SDA) == PinState.Low);
                _conditions.Add($"S{by}");
            });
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

    private void Until(Func<bool> condition, int limit = 40_000)
    {
        for (var i = 0; i < limit && !condition(); i++) Step();
        Assert.That(condition(), Is.True, "condition not met in time");
    }

    private int Do(Chip m, int twcr) { m.W(twcr); Until(() => m.Twint); return m.Status; }
    private int Send(Chip m, int value) { m.Twdr = (byte)value; return Do(m, TWINT | TWEN); }

    private void Stop(Chip m)
    {
        m.W(TWINT | TWSTO | TWEN);
        Until(() => !m.Twsto);
    }

    // m: the master, address 0x7F; s: 0x42 with the general call recognised. Brings s to `status` with TWINT set.
    private void Reach(Chip m, Chip s, int status)
    {
        Do(m, TWINT | TWSTA | TWEN);
        switch (status)
        {
            case 0x88: Send(m, 0x84); s.W(TWINT | TWEN); Send(m, 0x11); break;
            case 0x98: Send(m, 0x00); s.W(TWINT | TWEN); Send(m, 0x11); break;
            case 0xA0:
                Send(m, 0x84); s.W(TWINT | TWEA | TWEN); Send(m, 0x11); s.W(TWINT | TWEA | TWEN);
                Do(m, TWINT | TWSTA | TWEN);
                break;
            case 0xC0: Send(m, 0x85); s.Twdr = 0x5A; s.W(TWINT | TWEA | TWEN); Do(m, TWINT | TWEN); break;
            case 0xC8: Send(m, 0x85); s.Twdr = 0x5A; s.W(TWINT | TWEN); Do(m, TWINT | TWEA | TWEN); break;
        }
        Until(() => s.Twint);
        Assert.That(s.Status, Is.EqualTo(status), "status reached");
    }

    [Test(Description = "Rows 0x88, 0x98, 0xA0 (Table 22-4) and 0xC0, 0xC8 (Table 22-5), 1 0 1 1: the START waits while the other master goes on " +
                        "with a repeated START and an address for another device (the bus stays busy), goes out after its STOP, and 0x08 follows")]
    public void StartWaitsThroughARepeatedStartAndGoesOutAfterTheStop([Values(0x88, 0x98, 0xA0, 0xC0, 0xC8)] int status)
    {
        var m = Add(new Chip(mega2560: mega2560));
        var s = Add(new Chip(0x85, TWEN | TWEA, mega2560));
        Reach(m, s, status);
        s.W(TWINT | TWSTA | TWEA | TWEN);
        _conditions.Clear();

        var srHere = m.Status != 0x10;
        if (srHere) Assert.That(Do(m, TWINT | TWSTA | TWEN), Is.EqualTo(0x10));
        Assert.That(Send(m, 0x90), Is.EqualTo(0x20), "SLA+W for nobody");
        Assert.That(Send(m, 0x33), Is.EqualTo(0x30));
        Run(500);
        var whileBusy = (_conditions.ToArray(), s.Twint);

        Stop(m);
        Until(() => s.Twint);

        Assert.Multiple(() =>
        {
            Assert.That(whileBusy.Item1, Is.EqualTo(srHere ? new[] { "S0" } : Array.Empty<string>()),
                "only the master's repeated START while the bus is busy");
            Assert.That(whileBusy.Twint, Is.False);
            Assert.That(_conditions.Skip(whileBusy.Item1.Length), Is.EqualTo(new[] { "P", "S1" }), "the STOP, then this chip's START");
            Assert.That(s.Status, Is.EqualTo(0x08));
        });
    }

    [Test(Description = "TWSTA written in the slave data rows while the chip stays addressed (Table 22-4, 0x60 and 0x80, STA X): no START while " +
                        "it is addressed, through a repeated START that addresses it again (0xA0, then 0x60), and none while the master keeps " +
                        "the bus; after the STOP, 0xA0, and the 0xA0 row's 1 0 1 1 sends the START: 0x08")]
    public void TwstaWhileStillAddressed_NoStartUntilTheBusIsFree()
    {
        var m = Add(new Chip(mega2560: mega2560));
        var s = Add(new Chip(0x84, TWEN | TWEA, mega2560));
        var statuses = new List<int>();
        s.Firmware = c => { statuses.Add(c.Status); c.W(TWINT | TWSTA | TWEA | TWEN); };

        Do(m, TWINT | TWSTA | TWEN);
        Send(m, 0x84);
        Send(m, 0x11);
        Do(m, TWINT | TWSTA | TWEN);
        Assert.That(Send(m, 0x84), Is.EqualTo(0x18), "addressed again after the repeated START");
        Send(m, 0x22);
        Run(1000);
        var beforeStop = (statuses.ToArray(), _conditions.Count(x => x == "S1"));
        Stop(m);
        Until(() => statuses.Count >= 6 && statuses[^1] == 0x08 || statuses.Count > 8);

        Assert.Multiple(() =>
        {
            Assert.That(beforeStop.Item1, Is.EqualTo(new[] { 0x60, 0x80, 0xA0, 0x60, 0x80 }));
            Assert.That(beforeStop.Item2, Is.Zero, "no START of the slave while the bus is busy");
            Assert.That(statuses.Skip(5), Is.EqualTo(new[] { 0xA0, 0x08 }));
            Assert.That(_conditions.Count(x => x == "S1"), Is.EqualTo(1));
        });
    }
}
