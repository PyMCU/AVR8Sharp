using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The synchronisation registers of the ATtiny85's Timer/Counter1, Figure 12-2 of the datasheet: "The Timer/Counter1
/// register values go through the internal synchronization registers, which cause the input synchronization delay,
/// before affecting the counter operation. The registers TCCR1, GTCCR, OCR1A, OCR1B, and OCR1C can be read back right
/// after writing the register. The read back values are delayed for the Timer/Counter1 (TCNT1) register and flags
/// (OCF1A, OCF1B, and TOV1), because of the input and output synchronization." On CK: "1/2 CK Delay, 1 CK Delay" in
/// and "1 CK Delay, 1/2 CK Delay" out; on PCK: "1..2 PCK Delay, 1 PCK Delay" in and "~1 CK Delay, No Delay" out.
/// </summary>
[TestFixture]
public class TimerAttinySynchronisation : AvrTestBase
{
    const int TCCR1 = 0x50;
    const int TCNT1 = 0x4f;
    const int OCR1A = 0x4e;
    const int OCR1C = 0x4d;
    const int TIFR = 0x58;
    const int TIMSK = 0x59;
    const int PLLCSR = 0x47;
    const int OCF1A = 1 << 6;
    const int OCIE1A = 1 << 6;
    const int CTC1 = 1 << 7;

    private AttinyTimer1Peripheral _timer = null!;

    protected override int FlashByteCount => 0x1000;

    protected override void SetupPeripherals()
    {
        _ = new GpioPort(Cpu, new GpioPortConfig(pin: 0x36, ddr: 0x37, port: 0x38));
        _timer = new AttinyTimer1Peripheral(Cpu);
    }

    private void Step(ulong cycle)
    {
        while (Cpu.Cycles < cycle)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
    }

    [Test(Description = "OUT TCNT1 in cycle 0: the counter has the value from cycle 3, and IN shows it from cycle 4, three clocks")]
    public void TcntRoundTripIsThreeClocks()
    {
        Cpu.WriteData(TCNT1, 77);
        Assert.That(Cpu.Mmio.Data[TCNT1], Is.EqualTo(77), "the I/O register");
        Step(2);
        Assert.That(_timer.DebugTCNT, Is.Zero, "the counter in cycle 2");
        Step(3);
        Assert.That(_timer.DebugTCNT, Is.EqualTo(77), "the counter in cycle 3");
        Assert.That(Cpu.ReadData(TCNT1), Is.Zero, "IN in cycle 3");
        Step(4);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(77), "IN in cycle 4");
    }

    [Test(Description = "A host that looks at the data array, with interrupts off and nothing reading TIFR, sees TOV1 on the cycle the output synchronisation gives")]
    public void HostSeesTov1InTheDataArray()
    {
        const int TOV1 = 1 << 2;
        // Both writes reach the counter in cycle 3: 0xFD there, 0xFE in 4, 0xFF in 5, the overflow to 0 on the clock of 6
        Cpu.WriteData(TCNT1, 0xfd);
        Cpu.WriteData(TCCR1, 1);
        Step(6);
        Assert.That(Cpu.Mmio.Data[TIFR] & TOV1, Is.Zero, "cycle 6, the clock of the overflow");
        Step(7);
        Assert.That(Cpu.Mmio.Data[TIFR] & TOV1, Is.EqualTo(TOV1), "cycle 7");
    }

    [Test(Description = "A running counter reads as its count of the cycle before")]
    public void TcntReadsTheCountOfTheCycleBefore()
    {
        Cpu.WriteData(TCCR1, 1);
        Step(10);
        var counts = new List<int>();
        var reads = new List<int>();
        for (var cycle = 10UL; cycle < 40; cycle++)
        {
            Step(cycle);
            counts.Add(_timer.DebugTCNT);
            reads.Add(Cpu.ReadData(TCNT1));
        }
        Assert.That(reads.Skip(1), Is.EqualTo(counts.Take(counts.Count - 1)));
    }

    [Test(Description = "An OCR1A write in cycle W is used by the counter clocks from W + 3")]
    public void OcrWriteActsFromTheThirdClock([Values(2, 3)] int ahead)
    {
        Cpu.WriteData(OCR1A, 0xf0);
        Cpu.WriteData(TCCR1, 1);
        Step(20);
        var count = _timer.DebugTCNT;
        // The value the counter reaches on the clock of cycle 20 + ahead
        Cpu.WriteData(OCR1A, (byte)(count + ahead));
        Step(30);
        Assert.That(Cpu.Mmio.Data[TIFR] & OCF1A, Is.EqualTo(ahead == 3 ? OCF1A : 0));
    }

    [Test(Description = "A match on the clock of cycle T: OCF1A reads from T + 1, the interrupt is taken from T + 2")]
    public void FlagReadsOneCycleLaterAndRequestsTwo()
    {
        Cpu.WriteData(OCR1C, 99);
        Cpu.WriteData(OCR1A, 20);
        Cpu.WriteData(TCCR1, CTC1 | 1);
        Cpu.WriteData(TIMSK, OCIE1A);
        Step(3);
        var start = Cpu.Cycles - (ulong)_timer.DebugTCNT;
        // TCNT1 reaches 20 on the clock of cycle start + 20
        var match = start + 20;
        Cpu.Mmio.Data[SREG] = 0x80;
        Step(match);
        Assert.That(Cpu.Mmio.Data[TIFR] & OCF1A, Is.Zero, "cycle T");
        Step(match + 1);
        Assert.Multiple(() =>
        {
            Assert.That(Cpu.Mmio.Data[TIFR] & OCF1A, Is.EqualTo(OCF1A), "cycle T + 1");
            Assert.That(Cpu.Pc, Is.Zero, "no interrupt yet");
        });
        Step(match + 2);
        Assert.That(Cpu.Pc, Is.EqualTo(3), "COMPA taken");
    }

    [Test(Description = "12.3.8: \"OCF1A is cleared, after synchronization clock cycle, by writing a logic one to the flag. When the I-bit in SREG, OCIE1A, and OCF1A are set (one), the Timer/Counter1 A compare match interrupt is executed.\" A one written to OCF1A the cycle it reaches TIFR leaves its request, which comes a cycle later, until the clear is through: with I set the interrupt is executed")]
    public void ClearingTheFlagLeavesTheRequestUntilTheClearIsThrough()
    {
        Cpu.WriteData(OCR1C, 99);
        Cpu.WriteData(OCR1A, 20);
        Cpu.WriteData(TCCR1, CTC1 | 1);
        Cpu.WriteData(TIMSK, OCIE1A);
        Step(3);
        var match = Cpu.Cycles - (ulong)_timer.DebugTCNT + 20;
        Cpu.Mmio.Data[SREG] = 0x80;
        Step(match + 1);
        Cpu.WriteData(TIFR, OCF1A);
        Assert.That(Cpu.Mmio.Data[TIFR] & OCF1A, Is.EqualTo(OCF1A), "the clear reads back later");
        Step(match + 5);
        Assert.Multiple(() =>
        {
            Assert.That(Cpu.Pc, Is.EqualTo(3), "COMPA executed while the flag was still set");
            Assert.That(Cpu.Mmio.Data[TIFR] & OCF1A, Is.Zero, "cleared, by the vector or by the clear coming through");
        });
    }

    [Test(Description = "On PCK a write reaches the counter from W + 2, TCNT1 reads without delay and a request comes a cycle after the flag")]
    public void PckDelays()
    {
        Cpu.WriteData(PLLCSR, 2);
        Cpu.WriteData(PLLCSR, 6);
        Cpu.WriteData(TCNT1, 50);
        Step(1);
        Assert.That(_timer.DebugTCNT, Is.Zero, "the counter in cycle 1");
        Step(2);
        Assert.Multiple(() =>
        {
            Assert.That(_timer.DebugTCNT, Is.EqualTo(50), "the counter in cycle 2");
            Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(50), "IN in cycle 2");
        });
    }
}
