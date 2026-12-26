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
}
