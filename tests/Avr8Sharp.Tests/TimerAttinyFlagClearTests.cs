using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// A one written to a flag of the ATtiny85's Timer/Counter1. 12.2: "The registers TCCR1, GTCCR, OCR1A, OCR1B, and OCR1C
/// can be read back right after writing the register. The read back values are delayed for the Timer/Counter1 (TCNT1)
/// register and flags (OCF1A, OCF1B, and TOV1), because of the input and output synchronization." 12.3.8: a flag "is
/// cleared, after synchronization clock cycle, by writing a logic one to the flag". Figure 12-2 writes the flags through
/// OCF1A_SI, OCF1B_SI and TOV1_SI (1/2 CK and 1 CK on CK, 1..2 PCK and 1 PCK on PCK) and reads them back through
/// OCF1A_SO, OCF1B_SO and TOV1_SO (1 CK and 1/2 CK on CK, about 1 CK and no delay on PCK), the columns of TCNT1. A clear
/// written in cycle W is in the counter in W + 3 on CK and W + 2 on PCK, and TIFR reads it from W + 4 and W + 2, as a
/// TCNT1 written in W. "When the I-bit in SREG, OCIE1A, and OCF1A are set (one), the Timer/Counter1 A compare match
/// interrupt is executed" (12.3.8): the request lasts as long as the flag reads set.
/// </summary>
[TestFixture]
public class TimerAttinyFlagClear : AvrTestBase
{
    const int TCCR1 = 0x50;
    const int OCR1A = 0x4e;
    const int OCR1C = 0x4d;
    const int TIFR = 0x58;
    const int TIMSK = 0x59;
    const int PLLCSR = 0x47;
    const int OCF1A = 1 << 6;
    const int TOV1 = 1 << 2;
    const int OCIE1A = 1 << 6;
    const int CTC1 = 1 << 7;
    const int PWM1A = 1 << 6;

    protected override int FlashByteCount => 0x1000;

    protected override void SetupPeripherals()
    {
        _ = new GpioPort(Cpu, new GpioPortConfig(pin: 0x36, ddr: 0x37, port: 0x38));
        _ = new AttinyTimer1Peripheral(Cpu);
    }

    private void Step(ulong cycle)
    {
        while (Cpu.Cycles < cycle)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
    }

    // CK: CTC1 at CK/1 with OCR1C = 19, a match with OCR1A = 10 every 20 cycles, the flag read a cycle after its clock.
    // PCK: 64 MHz with an 8 MHz CPU, PCK/64 (eight cycles a clock) with OCR1C = 4, a match every 40 cycles, read in the
    // cycle of its clock
    private (ulong Period, ulong ReadDelay, ulong ClearDelay) Run(bool pck, int mode = CTC1)
    {
        if (pck)
        {
            Cpu.WriteData(PLLCSR, 2);
            Cpu.WriteData(PLLCSR, 6);
        }
        Cpu.WriteData(OCR1C, (byte)(pck ? 4 : 19));
        Cpu.WriteData(OCR1A, (byte)(pck ? 2 : 10));
        Cpu.WriteData(TCCR1, (byte)(mode | (pck ? 7 : 1)));
        return pck ? (40UL, 0UL, 2UL) : (20UL, 1UL, 4UL);
    }

    // The cycle OCF1A next reads set from
    private ulong NextArrival()
    {
        for (var i = 0; i < 200 && (Cpu.ReadData(TIFR) & OCF1A) == 0; i++) Step(Cpu.Cycles + 1);
        Assert.That(Cpu.ReadData(TIFR) & OCF1A, Is.EqualTo(OCF1A), "set-up");
        return Cpu.Cycles;
    }

    private bool Set(int flag) => (Cpu.Mmio.Data[TIFR] & flag) != 0;

    [Test(Description = "12.2: the read back of a cleared flag is delayed as that of TCNT1: still set in W + 1 to W + 3 on CK and in W + 1 on PCK, clear from W + 4 and W + 2, for IN and for a host reading the data array alike")]
    public void ClearReadsBackLate([Values(false, true)] bool pck)
    {
        var (period, _, delay) = Run(pck);
        var w = NextArrival() + period / 2;
        Step(w);
        Cpu.WriteData(TIFR, OCF1A);
        for (var c = w; c < w + delay; c++)
        {
            Step(c);
            Assert.That(Cpu.ReadData(TIFR) & OCF1A, Is.EqualTo(OCF1A), $"IN in W + {c - w}");
            Assert.That(Set(OCF1A), Is.True, $"the data array in W + {c - w}");
        }
        Step(w + delay);
        Assert.That(Set(OCF1A), Is.False, "the data array once the clear is through");
        Assert.That(Cpu.ReadData(TIFR) & OCF1A, Is.Zero, "IN once the clear is through");
    }

    [Test(Description = "The timer sets the flag again k cycles after the write that clears it. A set in the counter before the clear reaches it (W + 3 on CK, W + 2 on PCK) is cleared by it, as the counts before a TCNT1 write reaches the counter give way to the write; a set from that cycle on stays: it reads set on and on, and requests when it would have without the clear")]
    public void FlagSetAgainDuringTheDelay([Values(false, true)] bool pck, [Values(1UL, 2UL, 3UL)] ulong k)
    {
        var (period, readDelay, delay) = Run(pck);
        Cpu.WriteData(TIMSK, OCIE1A);
        var second = NextArrival() + period; // the cycle the next OCF1A reads set from
        var raise = second - readDelay;
        var w = raise - k;
        Step(w);
        Cpu.WriteData(TIFR, OCF1A);
        var landing = w + delay - readDelay;
        var survives = raise >= landing;
        // The clear comes through in W + delay; a set from the cycle it reaches the counter on arrives with it or after
        var through = w + delay;
        for (var c = w; c < Math.Max(through, second); c++)
        {
            Step(c);
            // Until the clear is through, the flag of before; then, if the new one comes later (PCK, k = 3), a gap
            Assert.That(Set(OCF1A), Is.EqualTo(c < through), $"W + {c - w}");
        }
        Step(Math.Max(through, second));
        Assert.That(Set(OCF1A), Is.EqualTo(survives), survives ? "the second set stays" : "cleared with the first");
        Step(Math.Max(through, second) + 3);
        Assert.That(Set(OCF1A), Is.EqualTo(survives), "and goes on reading so");
        // The request of a set comes a cycle after it reads set, as without the clear; I is clear, so it waits
        Step(second + 1);
        Assert.That(Cpu.Pc, Is.Zero);
        Cpu.Mmio.Data[SREG] = 0x80;
        Step(Cpu.Cycles + 3);
        Assert.That(Cpu.Pc, Is.EqualTo(survives ? 3 : 0), survives ? "COMPA for the second set" : "no request");
    }

    [Test(Description = "Two clears in a row (W and W + 1): a set the first lets through but the second reaches the counter after is cleared by the second, one cycle after the first came through")]
    public void TwoClearsInARow()
    {
        var (period, readDelay, _) = Run(false);
        var raise = NextArrival() + period - readDelay;
        var w = raise - 3; // the first clear reaches the counter with the raise, the second a cycle after it
        Step(w);
        Cpu.WriteData(TIFR, OCF1A);
        Step(w + 1);
        Cpu.WriteData(TIFR, OCF1A);
        Step(w + 3);
        Assert.That(Set(OCF1A), Is.True, "W + 3: the flag of before");
        Step(w + 4);
        Assert.That(Set(OCF1A), Is.True, "W + 4: the first clear is through, the new set with it");
        Step(w + 5);
        Assert.That(Set(OCF1A), Is.False, "W + 5: the second clear is through");
    }

    [Test(Description = "TOV1 cleared in the cycle OCF1A is set by the counter (OCF1A then in its output delay): OCF1A reads set from the next cycle, TOV1 still reads set until W + 4 and clear from then")]
    public void ClearOfOneFlagWhileAnotherArrives()
    {
        var (period, readDelay, _) = Run(false, PWM1A);
        var arrival = NextArrival();
        Cpu.WriteData(TIFR, OCF1A); // the old OCF1A out of the way
        var w = arrival + period - readDelay;
        Step(w);
        Assert.That(Set(TOV1), Is.True, "TOV1 set by the wrap");
        Assert.That(Set(OCF1A), Is.False, "OCF1A still in its output delay");
        Cpu.WriteData(TIFR, TOV1);
        Step(w + 1);
        Assert.Multiple(() =>
        {
            Assert.That(Set(OCF1A), Is.True, "W + 1: OCF1A arrives");
            Assert.That(Set(TOV1), Is.True, "W + 1: TOV1 still reads set");
        });
        Step(w + 4);
        Assert.Multiple(() =>
        {
            Assert.That(Set(OCF1A), Is.True, "W + 4: OCF1A stays");
            Assert.That(Set(TOV1), Is.False, "W + 4: the clear of TOV1 is through");
        });
    }

    [Test(Description = "12.3.8: the flag is \"cleared, after synchronization clock cycle\", and \"When the I-bit in SREG, OCIE1A, and OCF1A are set (one), the Timer/Counter1 A compare match interrupt is executed\". With OCIE1A set and I clear, a one written to OCF1A and then I set: while the flag still reads set the interrupt is executed; I set once the clear is through takes none")]
    public void RequestLastsWhileTheFlagReadsSet([Values(false, true)] bool pck, [Values(1UL, 2UL, 3UL, 4UL)] ulong k)
    {
        var (_, _, delay) = Run(pck);
        Cpu.WriteData(TIMSK, OCIE1A);
        var w = NextArrival() + 5;
        Step(w);
        Cpu.WriteData(TIFR, OCF1A);
        Step(w + k - 1);
        var readsSet = w + k - 1 < w + delay;
        Assert.That(Set(OCF1A), Is.EqualTo(readsSet), $"TIFR in W + {k - 1}");
        // I set by the host now is first looked at in the Tick of W + k, after the clock events of that cycle
        Cpu.Mmio.Data[SREG] = 0x80;
        var taken = k < delay;
        Step(w + k + 3);
        Assert.That(Cpu.Pc, Is.EqualTo(taken ? 3 : 0), taken ? "COMPA: I, OCIE1A and OCF1A set together" : "the clear is through: none");
    }

    [Test(Description = "OCIE1A set while a clear of OCF1A is on its way: the flag still reads set, so with I set the interrupt is executed; set once the clear is through, none")]
    public void EnableWhileTheClearIsOnItsWay([Values(1UL, 5UL)] ulong after)
    {
        Run(false);
        var w = NextArrival() + 5;
        Step(w);
        Cpu.WriteData(TIFR, OCF1A);
        Cpu.Mmio.Data[SREG] = 0x80;
        Step(w + after);
        Cpu.WriteData(TIMSK, OCIE1A);
        Step(w + after + 4);
        Assert.That(Cpu.Pc, Is.EqualTo(after < 4 ? 3 : 0));
    }

    [Test(Description = "The vector taken while a clear is on its way clears the flag at once (\"cleared by hardware when executing the corresponding interrupt handling vector\"); the clear then comes through on a clear flag, and the next match sets it again")]
    public void VectorTakenWhileTheClearIsOnItsWay()
    {
        var (period, _, _) = Run(false);
        Cpu.WriteData(TIMSK, OCIE1A);
        var arrival = NextArrival();
        var w = arrival + 5;
        Step(w);
        Cpu.WriteData(TIFR, OCF1A);
        Cpu.Mmio.Data[SREG] = 0x80;
        Step(w + 1);
        Assert.Multiple(() =>
        {
            Assert.That(Cpu.Pc, Is.EqualTo(3), "COMPA taken in the window");
            Assert.That(Set(OCF1A), Is.False, "cleared by the vector");
        });
        Cpu.Mmio.Data[SREG] = 0;
        Step(w + 6);
        Assert.That(Set(OCF1A), Is.False, "the clear came through on a clear flag");
        Step(arrival + period);
        Assert.That(Set(OCF1A), Is.True, "the next match sets it again");
    }

    [Test(Description = "12.3.8: \"OCF1A is cleared by hardware when executing the corresponding interrupt handling vector\": no synchronisation is named for it (12.2 delays the read back of values written), so the flag reads clear once the vector is taken")]
    public void VectorClearsAtOnce()
    {
        Run(false);
        Cpu.WriteData(TIMSK, OCIE1A);
        Cpu.Mmio.Data[SREG] = 0x80;
        for (var i = 0; i < 100 && Cpu.Pc != 3; i++) Step(Cpu.Cycles + 1);
        Assert.Multiple(() =>
        {
            Assert.That(Cpu.Pc, Is.EqualTo(3), "COMPA taken");
            Assert.That(Set(OCF1A), Is.False, "the data array");
            Assert.That(Cpu.ReadData(TIFR) & OCF1A, Is.Zero, "IN");
        });
    }

    [Test(Description = "A reset while a clear is on its way drops it: a flag a host sets after the reset stays set")]
    public void ResetDropsTheClear()
    {
        Run(false);
        var w = NextArrival() + 5;
        Step(w);
        Cpu.WriteData(TIFR, OCF1A);
        Step(w + 1);
        Cpu.Reset();
        Cpu.Mmio.Data[TIFR] = OCF1A;
        Step(Cpu.Cycles + 10);
        Assert.That(Set(OCF1A), Is.True);
    }
}
