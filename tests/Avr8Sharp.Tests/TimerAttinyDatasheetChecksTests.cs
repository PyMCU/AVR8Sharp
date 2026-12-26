using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The ATtiny85 Timer/Counter1 against statements of its register descriptions, from a line-by-line audit of the chapters.
/// </summary>
[TestFixture]
public class TimerAttinyDatasheetChecks : AvrTestBase
{
    const int PINB = 0x36;
    const int DDRB = 0x37;
    const int PORTB = 0x38;
    const int TCCR1 = 0x50;
    const int TCNT1 = 0x4f;
    const int OCR1C = 0x4d;
    const int TIFR = 0x58;
    const int TOV1 = 1 << 2;
    const int CTC1 = 1 << 7;
    const int PWM1A = 1 << 6;
    const int CS10 = 1;

    protected override int FlashByteCount => 0x1000;

    protected override void SetupPeripherals()
    {
        _portB = new GpioPort(Cpu, new GpioPortConfig(pin: PINB, ddr: DDRB, port: PORTB));
        _timer = new AttinyTimer1Peripheral(Cpu);
    }

    private GpioPort _portB = null!;
    private AttinyTimer1Peripheral _timer = null!;

    private void Step(ulong cycles)
    {
        var end = Cpu.Cycles + cycles;
        while (Cpu.Cycles < end)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
    }

    [TestCase(CTC1, Description = "12.3.6 OCR1C: \"A software write that sets TCNT1 and OCR1C to the same value does not generate a compare match. If the CTC1 bit in TCCR1 is set, a compare match will clear TCNT1.\" No match, no clear: the counter goes on past OCR1C")]
    [TestCase(PWM1A, Description = "12.3.6 OCR1C: \"A software write that sets TCNT1 and OCR1C to the same value does not generate a compare match\"; 12.3.8 TIFR: in PWM mode \"TOV1 is set (one) when compare match occurs between Timer/Counter1 and data value in OCR1C\". No match: no clear, no TOV1")]
    public void TcntWrittenToOcr1cGeneratesNoMatch(int mode)
    {
        Cpu.WriteData(OCR1C, 9);
        Cpu.WriteData(TCNT1, 9);
        Step(5);
        Cpu.WriteData(TCCR1, (byte)(mode | CS10));
        // Well past the input synchronisation: the counter has taken a few clocks from 9
        Step(10);
        Assert.Multiple(() =>
        {
            Assert.That(Cpu.ReadData(TCNT1), Is.GreaterThan(9), "the counter was cleared at OCR1C without a compare match");
            Assert.That(Cpu.ReadData(TIFR) & TOV1, Is.Zero, "TOV1 was set without a compare match");
        });
    }

    [Test(Description = "12.3.6 OCR1C: \"A software write that sets TCNT1 and OCR1C to the same value does not generate a compare match.\" OCR1C written to the count of a stopped timer: the counter goes on past it in CTC mode")]
    public void Ocr1cWrittenToTcntGeneratesNoMatch()
    {
        Cpu.WriteData(TCNT1, 9);
        Step(5);
        Cpu.WriteData(OCR1C, 9);
        Step(5);
        Cpu.WriteData(TCCR1, CTC1 | CS10);
        Step(10);
        Assert.That(Cpu.ReadData(TCNT1), Is.GreaterThan(9));
    }

    // Second look at behaviours only the code covered (expected to pass)

    [Test(Description = "12.3.7 TIMSK, OCIE1B: \"The corresponding interrupt at vector $009 is executed if a compare matchB occurs\"; 12.3.8 TIFR: \"OCF1B is cleared by hardware when executing the corresponding interrupt handling vector\"")]
    public void CompBInterruptAtVector9ClearsOcf1b()
    {
        Cpu.WriteData(0x4b, 10);           // OCR1B
        Cpu.WriteData(TCNT1, 8);
        Step(5);
        Cpu.WriteData(0x59, 1 << 5);       // OCIE1B
        Cpu.Mmio.Data[0x5f] = 0x80;
        Cpu.WriteData(TCCR1, CS10);
        for (var i = 0; i < 20 && Cpu.Pc != 0x09; i++) Step(1);
        Assert.Multiple(() =>
        {
            Assert.That(Cpu.Pc, Is.EqualTo(0x09));
            Assert.That(Cpu.ReadData(TIFR) & (1 << 5), Is.Zero);
        });
    }

    [Test(Description = "12.3.4 OCR1A: \"A software write that sets TCNT1 and OCR1A to the same value does not generate a compare match.\"")]
    public void TcntWrittenToOcr1aGeneratesNoMatch()
    {
        Cpu.WriteData(0x4e, 9);            // OCR1A
        Cpu.WriteData(TCCR1, CS10 | (1 << 3)); // CK/128: no clock in the test
        Step(5);
        Cpu.WriteData(TCNT1, 9);
        Step(10);
        Assert.That(Cpu.ReadData(TIFR) & (1 << 6), Is.Zero);
    }

    // OC1A (PB1) and inverted OC1A (PB0) over several periods
    private void AssertHeld(int ocr1a, int tccr1, string pins)
    {
        Cpu.WriteData(DDRB, 0x1f);
        Cpu.WriteData(OCR1C, 20);
        Cpu.WriteData(0x4e, (byte)ocr1a);
        Cpu.WriteData(TCCR1, (byte)tccr1);
        Step(5);
        for (var i = 0; i < 100; i++)
        {
            Step(1);
            var now = $"{(_portB.GetPinState(1) == PinState.High ? 1 : 0)}{(_portB.GetPinState(0) == PinState.High ? 1 : 0)}";
            Assert.That(now, Is.EqualTo(pins), $"cycle {i}");
        }
    }

    [TestCase(0, "01", Description = "Table 12-2: COM1x = 01, OCR1x = $00: OC1x L, inverted OC1x H")]
    [TestCase(20, "10", Description = "Table 12-2: COM1x = 01, OCR1x = OCR1C: OC1x H, inverted OC1x L")]
    public void Table12_2Com01(int ocr1a, string pins) => AssertHeld(ocr1a, PWM1A | (1 << 4) | CS10, pins);

    [TestCase(0, PinState.High, Description = "Table 13-2 (ATtiny15 mode): COM1A = 11, OCR1A = $00: OC1A H")]
    [TestCase(20, PinState.Low, Description = "Table 13-2 (ATtiny15 mode): COM1A = 11, OCR1A = OCR1C: OC1A L")]
    [TestCase(-1, PinState.Low, Description = "Table 13-2 (ATtiny15 mode): COM1A = 10, OCR1A = $00: OC1A L")]
    [TestCase(-20, PinState.High, Description = "Table 13-2 (ATtiny15 mode): COM1A = 10, OCR1A = OCR1C: OC1A H")]
    public void Table13_2(int ocr, PinState held)
    {
        _timer.Attiny15Mode = true;
        var com = ocr < 0 ? 0x20 : 0x30;
        ocr = ocr == -1 ? 0 : Math.Abs(ocr);
        Cpu.WriteData(DDRB, 0x1f);
        Cpu.WriteData(OCR1C, 20);
        Cpu.WriteData(0x4e, (byte)ocr);
        Cpu.WriteData(TCCR1, (byte)(PWM1A | com | 1));
        Step(5);
        for (var i = 0; i < 100; i++)
        {
            Step(1);
            Assert.That(_portB.GetPinState(1), Is.EqualTo(held), $"cycle {i}");
        }
    }

    // The same reading of 12.3.6 on the fast peripheral clock, in the ATtiny15 mode, for OCR1A and OCR1B in both orders
    // of writing, and what follows: the counter runs on to $FF and wraps there

    private void EnablePck()
    {
        Cpu.WriteData(0x47, 1 << 1);              // PLLE
        Cpu.WriteData(0x47, (1 << 1) | (1 << 2)); // PCKE
    }

    [TestCase(false, false, Description = "12.3.6 on CK")]
    [TestCase(true, false, Description = "12.3.6 on PCK: \"A software write that sets TCNT1 and OCR1C to the same value does not generate a compare match\"")]
    [TestCase(false, true, Description = "13.3.5 in the ATtiny15 mode: the same sentence")]
    public void Ocr1cWriteMatchesNothingAndTheCounterWrapsAtFF(bool pck, bool attiny15)
    {
        _timer.Attiny15Mode = attiny15;
        if (pck) EnablePck();
        Cpu.WriteData(OCR1C, 9);
        Cpu.WriteData(TCNT1, 9);
        Step(5);
        Cpu.WriteData(TCCR1, (byte)(PWM1A | CS10));
        var seen = new HashSet<int>();
        var tov1 = false;
        for (var i = 0; i < 300 && !tov1; i++)
        {
            Step(1);
            seen.Add(Cpu.ReadData(TCNT1));
            tov1 = (Cpu.ReadData(TIFR) & TOV1) != 0;
        }
        Assert.Multiple(() =>
        {
            // 12.3.8: TOV1 "is set (one) when compare match occurs between Timer/Counter1 and data value in OCR1C" or, in
            // PWM mode, when the counter "counts from $FF to $00" (12.2.2)
            Assert.That(tov1, Is.True, "TOV1 at the wrap from $FF");
            // On PCK several counts go by in a cycle: the reads see most of the way up, not each count
            Assert.That(seen.Max(), Is.GreaterThan(200), "before TOV1, the counter went on towards $FF");
        });
    }

    [TestCase(0x4e, 1 << 6, true, Description = "12.3.4 OCR1A: \"A software write that sets TCNT1 and OCR1A to the same value does not generate a compare match\"; TCNT1 written last")]
    [TestCase(0x4e, 1 << 6, false, Description = "12.3.4 OCR1A, OCR1A written last")]
    [TestCase(0x4b, 1 << 5, true, Description = "12.3.5 OCR1B: \"A software write that sets TCNT1 and OCR1B to the same value does not generate a compare match\"; TCNT1 written last")]
    [TestCase(0x4b, 1 << 5, false, Description = "12.3.5 OCR1B, OCR1B written last")]
    public void WriteToTheCompareValueMatchesNothing(int ocr, int flag, bool tcntLast)
    {
        if (tcntLast)
        {
            Cpu.WriteData((ushort)ocr, 9);
            Cpu.WriteData(TCNT1, 9);
        }
        else
        {
            Cpu.WriteData(TCNT1, 9);
            Step(5);
            Cpu.WriteData((ushort)ocr, 9);
        }
        Step(5);
        Cpu.WriteData(TCCR1, CS10);
        Step(10);
        Assert.Multiple(() =>
        {
            Assert.That(Cpu.ReadData(TCNT1), Is.GreaterThan(9), "counting");
            Assert.That(Cpu.ReadData(TIFR) & flag, Is.Zero, "no compare match");
        });
    }

    // CK/64: the count stands at OCR1C for a whole timer clock
    [TestCase(CTC1, Description = "12.3.6 OCR1C: \"A compare match does only occur if Timer/Counter1 counts to the OCR1C value ... If the " +
                                  "CTC1 bit in TCCR1 is set, a compare match will clear TCNT1.\" The counter counted to OCR1C = 9; firmware " +
                                  "that writes the same 9 to OCR1C again while the count stands there (a loop that sets the period each pass) " +
                                  "changes neither register, so the counter is cleared on its next clock as without the write")]
    [TestCase(PWM1A, Description = "12.3.8 TIFR, TOV1: in PWM mode set \"when compare match occurs between Timer/Counter1 and data value in " +
                                   "OCR1C\"; the counter counted to OCR1C, and rewriting OCR1C with its own value takes neither the clear nor TOV1 away")]
    public void Ocr1cRewrittenWithItsValueAtTop_StillClears(int mode)
    {
        Cpu.WriteData(OCR1C, 9);
        Cpu.WriteData(TCCR1, (byte)(mode | 7));
        // Up to the count of 9, reached by counting (64 cycles per timer clock)
        for (var i = 0; i < 2000 && Cpu.ReadData(TCNT1) != 9; i++) Step(1);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(9));
        Cpu.WriteData(TIFR, TOV1);
        Step(10);
        Cpu.WriteData(OCR1C, 9); // same value
        Step(200);
        Assert.Multiple(() =>
        {
            Assert.That(Cpu.ReadData(TCNT1), Is.LessThan(9), "the counter ran on past OCR1C towards $FF");
            if (mode == PWM1A) Assert.That(Cpu.ReadData(TIFR) & TOV1, Is.EqualTo(TOV1), "no TOV1 at OCR1C");
        });
    }

    // ── How TCNT1 and OCR1C came to be equal ──────────────────────────────────
    // 12.3.6: "A compare match does only occur if Timer/Counter1 counts to the OCR1C value. A software write that sets
    // TCNT1 and OCR1C to the same value does not generate a compare match." Equal by counting: a match, whatever is
    // written afterwards that leaves both registers as they are. Equal by a write (TCNT1 to the value, or OCR1C to the
    // count): no match, and the counter runs on to $FF. Clocks: CK/1, CK/64, PCK/64 and the ATtiny15 mode's CS1 = 0111
    // (CK/4), so the count stands at OCR1C for a while

    private void Clocked(string clock, int mode)
    {
        if (clock == "PCK") EnablePck();
        if (clock == "T15") _timer.Attiny15Mode = true;
        Cpu.WriteData(OCR1C, 9);
        Cpu.WriteData(TCCR1, (byte)(mode | (clock == "CK/1" ? 1 : 7)));
    }

    // Steps until TCNT1 reads value, then returns
    private void UntilTcnt(int value)
    {
        for (var i = 0; i < 5000 && Cpu.ReadData(TCNT1) != value; i++) Step(1);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(value), "set-up");
    }

    // Over the next 300 timer clocks or so: the highest count read, and whether TOV1 was set
    private (int Max, bool Tov1) Watch()
    {
        var max = 0;
        var tov1 = false;
        for (var i = 0; i < 20_000; i++)
        {
            Step(1);
            max = Math.Max(max, Cpu.ReadData(TCNT1));
            tov1 |= (Cpu.ReadData(TIFR) & TOV1) != 0;
        }
        return (max, tov1);
    }

    private void AssertCleared((int Max, bool Tov1) seen, int mode)
    {
        Assert.Multiple(() =>
        {
            Assert.That(seen.Max, Is.EqualTo(9), "cleared at OCR1C");
            // In PWM mode TOV1 comes at the match with OCR1C; the clear of CTC1 is no overflow
            Assert.That(seen.Tov1, Is.EqualTo(mode == PWM1A), "TOV1 at OCR1C in PWM mode only");
        });
    }

    private void AssertRanOn((int Max, bool Tov1) seen, int mode)
    {
        Assert.Multiple(() =>
        {
            Assert.That(seen.Max, Is.GreaterThan(200), "no match: the counter ran on towards $FF");
            // TOV1 "when Timer/Counter1 counts from $FF to $00", in both modes (12.2.2)
            Assert.That(seen.Tov1, Is.True, "TOV1 at the wrap from $FF");
        });
    }

    [Test, Description("OCR1C rewritten with its value before the count reaches it: the count then counts to it, a match")]
    public void Ocr1cRewrittenBeforeTheCountReachesIt(
        [Values("CK/1", "CK/64", "PCK", "T15")] string clock, [Values(CTC1, PWM1A)] int mode)
    {
        Clocked(clock, mode);
        UntilTcnt(clock == "CK/1" ? 3 : 5);
        Cpu.WriteData(OCR1C, 9);
        AssertCleared(Watch(), mode);
    }

    [Test, Description("OCR1C rewritten with its value on the clock the count reaches it (CK/1: the write lands two cycles after OUT, in the cycle of that clock): a match")]
    public void Ocr1cRewrittenOnTheClockTheCountReachesIt([Values(CTC1, PWM1A)] int mode)
    {
        Clocked("CK/1", mode);
        for (var i = 0; i < 1000 && _timer.DebugTCNT != 7; i++) Step(1);
        Cpu.WriteData(OCR1C, 9);
        Step(2);
        Assert.That(_timer.DebugTCNT, Is.EqualTo(9), "the write lands in the cycle the count reaches OCR1C");
        AssertCleared(Watch(), mode);
    }

    [Test, Description("OCR1C rewritten with its value while the count stands at it: neither register changes, a match")]
    public void Ocr1cRewrittenWhileTheCountStandsAtIt([Values("CK/64", "PCK", "T15")] string clock, [Values(CTC1, PWM1A)] int mode)
    {
        Clocked(clock, mode);
        UntilTcnt(9);
        Cpu.WriteData(OCR1C, 9);
        AssertCleared(Watch(), mode);
    }

    [Test, Description("OCR1C changed to another value and back while the count stands at the old one: the write that makes them equal again is a write, no match")]
    public void Ocr1cChangedAndBackWhileTheCountStandsAtIt([Values("CK/64", "PCK", "T15")] string clock, [Values(CTC1, PWM1A)] int mode)
    {
        Clocked(clock, mode);
        UntilTcnt(9);
        Cpu.WriteData(OCR1C, 20);
        Cpu.WriteData(OCR1C, 9);
        AssertRanOn(Watch(), mode);
    }

    [Test, Description("TCNT1 rewritten with its value while it stands at OCR1C after counting there: \"A software write that sets TCNT1 and OCR1C to the same value\", no match")]
    public void TcntRewrittenWhileItStandsAtOcr1c([Values("CK/64", "PCK", "T15")] string clock, [Values(CTC1, PWM1A)] int mode)
    {
        Clocked(clock, mode);
        UntilTcnt(9);
        Cpu.WriteData(TCNT1, 9);
        AssertRanOn(Watch(), mode);
    }

    [Test, Description("12.3.4 and 12.3.5: OCR1A or OCR1B rewritten with its value while the count stands at it, after the match of counting there: no second match")]
    public void OcrRewrittenAtTheCountMatchesOnce([Values(0x4e, 0x4b)] int ocr, [Values("CK/64", "PCK")] string clock)
    {
        var flag = ocr == 0x4e ? 1 << 6 : 1 << 5;
        if (clock == "PCK") EnablePck();
        Cpu.WriteData((ushort)ocr, 5);
        Cpu.WriteData(TCCR1, 7); // normal mode
        UntilTcnt(5);
        Step(2);
        Assert.That(Cpu.ReadData(TIFR) & flag, Is.EqualTo(flag), "the match of counting to 5");
        Cpu.WriteData(TIFR, (byte)flag);
        Cpu.WriteData((ushort)ocr, 5);
        UntilTcnt(6);
        Step(2);
        Assert.That(Cpu.ReadData(TIFR) & flag, Is.Zero, "no match from the rewrite");
    }

    [Test, Description("PWM1A with COM1A = 01 and a dead time, TCNT1 written to OCR1C: no match, so OC1A keeps its level after the compare match with OCR1A until the wrap from $FF, then rises DT1AH dead time clocks after the inverted output falls")]
    public void PwmWaveformWithTheCounterWrittenToTop([Values("CK/1", "PCK", "T15")] string clock)
    {
        if (clock == "PCK") EnablePck();
        if (clock == "T15") _timer.Attiny15Mode = true;
        Cpu.WriteData(DDRB, 0x03);
        Cpu.WriteData(0x45, 0x20); // DT1A: DT1AH = 2, DT1AL = 0
        Cpu.WriteData(OCR1C, 20);
        Cpu.WriteData(0x4e, 10);   // OCR1A
        Cpu.WriteData(TCNT1, 20);
        Step(5);
        // In the ATtiny15 mode COM1A = 01 is "not connected" (Table 13-1): COM1A = 10 there, no inverted output
        var com = clock == "T15" ? 0x20 : 0x10;
        Cpu.WriteData(TCCR1, (byte)(PWM1A | com | 1));
        var counts = new List<int>();
        var pins = new List<string>();
        for (var i = 0; i < 400; i++)
        {
            Step(1);
            counts.Add(_timer.DebugTCNT);
            pins.Add($"{(_portB.GetPinState(1) == PinState.High ? 1 : 0)}{(_portB.GetPinState(0) == PinState.High ? 1 : 0)}");
        }
        // The counter went on past OCR1C: OC1A low (OCR1A = 10 < count), and with COM1A = 01 the inverted output high
        var past = counts.FindIndex(c => c > 20 && c < 0xf0);
        Assert.That(past, Is.GreaterThanOrEqualTo(0), "the counter ran on past OCR1C");
        Assert.That(pins[past][0], Is.EqualTo('0'), "OC1A low past OCR1A");
        if (clock != "T15") Assert.That(pins[past][1], Is.EqualTo('1'), "inverted OC1A high");
        // After the wrap from $FF the period is the normal one, with OC1A set at BOTTOM
        var wrapped = counts.FindIndex(past, c => c < 10);
        Assert.That(wrapped, Is.GreaterThan(past), "wrapped at $FF");
        Assert.That(pins.Skip(wrapped).Take(40).Any(p => p[0] == '1'), Is.True, "OC1A set after BOTTOM");
    }

    [TestCase(CTC1, Description = "13.3.1 CTC1 (ATtiny15 mode) says \"reset to $00 in the CPU clock cycle after a compare match with OCR1A register\", but 13.3.5 \"If the CTC1 bit in TCCR1 is set, a compare match will clear TCNT1\" (of OCR1C) and 13.2 \"OCR1C holds the Timer/Counter maximum value, i.e. the clear on compare match value\": the counter clears at OCR1C")]
    [TestCase(PWM1A, Description = "13.3.1 PWM1A: \"the counter value is reset to $00 in the CPU clock cycle after a compare match with OCR1C register value\"")]
    public void Attiny15ModeClearsAtOcr1cNotOcr1a(int mode)
    {
        _timer.Attiny15Mode = true;
        Cpu.WriteData(OCR1C, 9);
        Cpu.WriteData(0x4e, 5); // OCR1A
        Cpu.WriteData(TCCR1, (byte)(mode | 7)); // CK/4 in the mode
        var max = 0;
        for (var i = 0; i < 400; i++)
        {
            Step(1);
            max = Math.Max(max, Cpu.ReadData(TCNT1));
        }
        Assert.That(max, Is.EqualTo(9));
    }
}
