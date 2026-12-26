using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The ATtiny84's timers (Atmel-8006K chapters 11 and 12) where the earlier tests did not reach the statement: the OCnx
/// register through a system reset, before the direction bit and across a change of mode; the fixed TOP masks of the
/// phase correct modes; and the level of OC0x when Timer/Counter0 starts its count above OCR0x in phase correct PWM.
/// </summary>
[TestFixture]
public class ATtiny84TimerOcRegisterAndWrittenTopTests
{
    const ushort TCCR0A = 0x50, TCCR0B = 0x53, TCNT0 = 0x52, OCR0A = 0x56, OCR0B = 0x5C;
    const ushort TCCR1A = 0x4F, TCCR1B = 0x4E, TCCR1C = 0x42, TCNT1L = 0x4C, OCR1AL = 0x4A, OCR1BL = 0x48;
    const ushort DDRA = 0x3A, DDRB = 0x37;

    static ATtinyX4Simulation New() => ATtinyX4Simulation.ATtiny84();
    static byte R(ATtinyX4Simulation t, ushort a) => t.Cpu.ReadData(a);
    static void W(ATtinyX4Simulation t, ushort a, int v) => t.Cpu.WriteData(a, (byte)v);
    static int R16(ATtinyX4Simulation t, ushort low) { var l = R(t, low); return (R(t, (ushort)(low + 1)) << 8) | l; }
    static void W16(ATtinyX4Simulation t, ushort low, int v) { W(t, (ushort)(low + 1), v >> 8); W(t, low, v & 0xFF); }
    static bool Oc0a(ATtinyX4Simulation t) => t.PortB.GetPinState(2) == PinState.High;
    static bool Oc0b(ATtinyX4Simulation t) => t.PortA.GetPinState(7) == PinState.High;
    static bool Oc1a(ATtinyX4Simulation t) => t.PortA.GetPinState(6) == PinState.High;

    // Timer/Counter0 (OC0A, PB2) or Timer/Counter1 (OC1A, PA6): TCCRnA, the FOCnA strobe register and bit, the pin
    static (ushort tccra, ushort foc, int focBit, Func<ATtinyX4Simulation, bool> pin, ushort ddr, int ddrBit) Unit(int timer) =>
        timer == 0 ? (TCCR0A, TCCR0B, 0x80, Oc0a, DDRB, 1 << 2) : (TCCR1A, TCCR1C, 0x80, Oc1a, DDRA, 1 << 6);

    [TestCase(0, Description = "11.6: \"If a system reset occur, the OC0x Register is reset to 0\": OC0A set by FOC0A, then " +
                               "a reset; COM0A = 11 (set on match, no match yet) shows OC0A low on PB2")]
    [TestCase(1, Description = "12.7: \"If a system reset occur, the OC1x Register is reset to 0\": the same on OC1A (PA6)")]
    public void SystemResetClearsTheOcRegister(int timer)
    {
        var (tccra, foc, focBit, pin, ddr, ddrBit) = Unit(timer);
        var t = New();
        t.WithAsm("loop: rjmp loop");
        W(t, ddr, ddrBit);
        W(t, tccra, 0xC0);
        W(t, foc, focBit);
        Assert.That(pin(t), Is.True, "OC set by the strobe");
        t.Reset();
        W(t, ddr, ddrBit);
        W(t, tccra, 0xC0);
        Assert.That(pin(t), Is.False, "the reset cleared the OC register");
    }

    [TestCase(0, Description = "11.5.3: \"The setup of the OC0x should be performed before setting the Data Direction " +
                               "Register for the port pin to output. The easiest way of setting the OC0x value is to use the Force " +
                               "Output Compare (FOC0x) strobe bits in Normal mode\": OC0A set with PB2 an input, shown once DDB2 is set")]
    [TestCase(1, Description = "12.6.3 and 12.7: the same procedure for OC1A on PA6 (\"The OC1x state can be initialised " +
                               "before the output is enabled\")")]
    public void OcRegisterIsSetUpBeforeTheDirection(int timer)
    {
        var (tccra, foc, focBit, pin, ddr, ddrBit) = Unit(timer);
        var t = New();
        W(t, tccra, 0xC0);
        W(t, foc, focBit);
        Assert.That(pin(t), Is.False, "an input without pull-up");
        W(t, ddr, ddrBit);
        Assert.That(pin(t), Is.True, "the OC register drives the pin once it is an output");
    }

    [TestCase(0, Description = "11.5.3: \"The OC0x Registers keep their values even when changing between Waveform " +
                               "Generation modes\": OC0A set in Normal mode, then CTC and fast PWM with the timer stopped and " +
                               "TCNT0 past OCR0A; OC0A stays high until a clock acts")]
    [TestCase(1, Description = "12.6.3: \"The OC1x Registers keep their values even when changing between Waveform " +
                               "Generation modes\": the same on OC1A, mode 0, then 4 and 5")]
    public void OcRegisterKeepsItsValueAcrossModes(int timer)
    {
        var (tccra, foc, focBit, pin, ddr, ddrBit) = Unit(timer);
        var t = New();
        W(t, ddr, ddrBit);
        if (timer == 0) { W(t, OCR0A, 50); W(t, TCNT0, 100); }
        else { W16(t, OCR1AL, 50); W16(t, TCNT1L, 100); }
        W(t, tccra, 0xC0);
        W(t, foc, focBit);
        Assert.That(pin(t), Is.True);
        if (timer == 0) W(t, TCCR0A, 0x80 | 2);              // CTC, clear on match
        else { W(t, TCCR1A, 0x80); W(t, TCCR1B, 0x08); }    // mode 4, clear on match
        t.RunCycles(10);
        Assert.That(pin(t), Is.True, "CTC");
        if (timer == 0) W(t, TCCR0A, 0x80 | 3);              // fast PWM mode 3, non-inverting
        else { W(t, TCCR1A, 0x81); W(t, TCCR1B, 0x08); }    // mode 5, non-inverting
        t.RunCycles(10);
        Assert.That(pin(t), Is.True, "fast PWM");
    }

    [TestCase(1, 0x0034, Description = "12.8.4 and Table 12-5 mode 1 (8-bit phase correct, TOP 0x00FF): \"when using " +
                                              "fixed TOP values the unused bits are masked to zero when any of the OCR1x Registers are written\"")]
    [TestCase(2, 0x0034, Description = "12.8.4, mode 2 (9-bit, TOP 0x01FF)")]
    [TestCase(3, 0x0234, Description = "12.8.4, mode 3 (10-bit, TOP 0x03FF)")]
    [TestCase(5, 0x0034, Description = "12.8.3, mode 5 (fast PWM 8-bit)")]
    [TestCase(6, 0x0034, Description = "12.8.3, mode 6 (fast PWM 9-bit)")]
    [TestCase(7, 0x0234, Description = "12.8.3, mode 7 (fast PWM 10-bit)")]
    public void FixedTopMasksBothCompareRegisters(int mode, int expected)
    {
        var t = New();
        W(t, TCCR1A, mode & 3);
        W(t, TCCR1B, (mode & 4) != 0 ? 0x08 : 0);
        W16(t, OCR1AL, 0x1234);
        W16(t, OCR1BL, 0x1234);
        Assert.Multiple(() =>
        {
            Assert.That(R16(t, OCR1AL), Is.EqualTo(expected), "OCR1A");
            Assert.That(R16(t, OCR1BL), Is.EqualTo(expected), "OCR1B");
        });
    }

    // Phase correct PWM of Timer/Counter0, mode 1 (TOP 0xFF) or 5 (TOP OCR0A = 200), with the channel under test on OCR0x
    // = 100 (OC0A in mode 1, OC0B in both). Counts up to 40 at clk/1, then TCNT0 is written; returns OC level samples, one
    // per clock, with the count
    static List<(int n, bool level)> AfterWrite(int mode, bool channelB, bool inverted, int written, bool stopped = false)
    {
        var t = New();
        W(t, DDRB, 1 << 2);
        W(t, DDRA, 1 << 7);
        var com = inverted ? 3 : 2;
        if (mode == 5) { W(t, OCR0A, 200); W(t, OCR0B, 100); }
        else if (channelB) W(t, OCR0B, 100);
        else W(t, OCR0A, 100);
        W(t, TCCR0A, (channelB ? com << 4 : com << 6) | 1);
        if (stopped)
        {
            W(t, TCNT0, written);
            W(t, TCCR0B, mode == 5 ? 0x09 : 0x01);
        }
        else
        {
            W(t, TCCR0B, mode == 5 ? 0x09 : 0x01);
            while (R(t, TCNT0) < 40) t.RunCycles(1);
            W(t, TCNT0, written);
        }
        var samples = new List<(int, bool)>();
        for (var i = 0; i < 400; i++)
        {
            t.RunCycles(1);
            samples.Add((R(t, TCNT0), channelB ? Oc0b(t) : Oc0a(t)));
        }
        return samples;
    }

    static readonly object[] UpLevelCases =
    [
        new object[] { 1, false, false, 0xFF }, new object[] { 1, false, true, 0xFF },
        new object[] { 1, true, false, 0xFF }, new object[] { 1, true, true, 0xFF },
        new object[] { 1, false, false, 150 }, new object[] { 1, true, true, 150 },
        new object[] { 5, true, false, 150 }, new object[] { 5, true, true, 150 },
    ];

    [TestCaseSource(nameof(UpLevelCases))]
    [Description("11.7.4: \"There are two cases that give a transition without Compare Match ... The timer starts counting " +
                 "from a value higher than the one in OCR0A, and for that reason misses the Compare Match and hence the OCn " +
                 "change that would have happened on the way up\", since \"To ensure symmetry around BOTTOM the OCn value at " +
                 "MAX must correspond to the result of an up-counting Compare Match\": counting up below OCR0x (the level of " +
                 "the down-counting match), TCNT0 written to the fixed TOP 0xFF or to 150 above OCR0x = 100; from TOP down to " +
                 "OCR0x the output has the up-counting level (low non-inverted, high inverted), and the down-counting match " +
                 "at OCR0x gives the other")]
    public void WrittenAboveTheCompareValueTakesTheUpLevelAtTop(int mode, bool channelB, bool inverted, int written)
    {
        var s = AfterWrite(mode, channelB, inverted, written);
        var top = mode == 5 ? 200 : 0xFF;
        var upLevel = inverted;
        var turned = s.FindIndex(x => x.n == top) + 1;
        var down = s.FindIndex(turned, x => x.n < 100);
        Assert.Multiple(() =>
        {
            Assert.That(s[turned].n, Is.EqualTo(top - 1), "reaches TOP and turns");
            Assert.That(s.Skip(turned).Take(down - turned - 1).Select(x => x.level), Is.All.EqualTo(upLevel), "TOP down to OCR0x");
            Assert.That(s[down + 1].level, Is.EqualTo(!upLevel), "the down-counting match");
        });
    }

    [Test(Description = "11.7.4: \"if set equal to MAX the output will be continuously high for non-inverted PWM mode\", " +
                        "and \"When the OCR0A value is MAX the OCn pin value is the same as the result of a down-counting " +
                        "Compare Match\": OCR0A = 0xFF, TCNT0 written to 0xFF, OC0A stays high")]
    public void OcrAtMaxStaysHighWhenTheCounterIsWrittenToTop()
    {
        var t = New();
        W(t, DDRB, 1 << 2);
        W(t, OCR0A, 0xFF);
        W(t, TCCR0A, 0x81);
        W(t, TCCR0B, 1);
        t.RunCycles(600);
        W(t, TCNT0, 0xFF);
        for (var i = 0; i < 600; i++)
        {
            t.RunCycles(1);
            Assert.That(Oc0a(t), Is.True, $"cycle {i}");
        }
    }

    [Test(Description = "11.7.4, the same sentence, with the counter written to the fixed TOP while it is stopped and then " +
                        "started (inverted, COM0A = 11, OC0A 0 from the reset): high from TOP down to OCR0A = 100, then low")]
    public void WrittenToTopWhileStoppedTakesTheUpLevelOnTheFirstClock()
    {
        var s = AfterWrite(1, false, true, 0xFF, stopped: true);
        var down = s.FindIndex(x => x.n < 100);
        Assert.Multiple(() =>
        {
            Assert.That(s.Skip(2).Take(down - 3).Select(x => x.level), Is.All.True, "the up-counting level from TOP");
            Assert.That(s[down + 1].level, Is.False, "cleared by the down-counting match");
        });
    }
}
