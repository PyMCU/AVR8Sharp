using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>The arrival of the ATtiny85's Timer/Counter1 flags in TIFR through the output synchronisation, against the interrupt logic.</summary>
[TestFixture]
public class TimerAttinyFlagArrival : AvrTestBase
{
    const int TCCR1 = 0x50;
    const int TCNT1 = 0x4f;
    const int OCR1A = 0x4e;
    const int OCR1C = 0x4d;
    const int TIFR = 0x58;
    const int TIMSK = 0x59;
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

    [Test(Description = "OCIE1A set in the cycle of the match, while OCF1A is still in the output synchronisation: the flag arrives a cycle later with its interrupt enabled, and COMPA is taken")]
    public void EnableWhileFlagInSynchronisationRequests()
    {
        Cpu.WriteData(OCR1C, 99);
        Cpu.WriteData(OCR1A, 20);
        Cpu.WriteData(TCCR1, CTC1 | 1);
        Step(3);
        var match = Cpu.Cycles - (ulong)_timer.DebugTCNT + 20;
        Cpu.Mmio.Data[SREG] = 0x80;
        Step(match);
        Assert.That(Cpu.Mmio.Data[TIFR] & OCF1A, Is.Zero, "cycle T: the flag is on its way");
        Cpu.WriteData(TIMSK, OCIE1A);
        Step(match + 1);
        Assert.That(Cpu.Mmio.Data[TIFR] & OCF1A, Is.EqualTo(OCF1A), "the flag arrived");
        Step(match + 4);
        // "OCF1A is cleared by hardware when executing the corresponding interrupt handling vector"
        Assert.Multiple(() =>
        {
            Assert.That(Cpu.Mmio.Data[TIFR] & OCF1A, Is.Zero, "served: cleared");
            Assert.That(Cpu.Pc, Is.EqualTo(3), "COMPA taken");
        });
    }
}
