using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The ATtiny85's Timer/Counter1 against PLLCSR and the PWM chapters (ATtiny25/45/85 datasheet 2586Q), from an audit of
/// those chapters.
/// </summary>
[TestFixture]
public class Attiny85Timer1PllSystemClockTests
{
    const ushort TCCR1 = 0x50;
    const ushort OCR1A = 0x4e;
    const ushort OCR1C = 0x4d;
    const ushort DDRB = 0x37;
    const ushort PLLCSR = 0x47;
    const byte LSM = 1 << 7;
    const byte PLLE = 1 << 1;
    const byte PLOCK = 1 << 0;
    const byte PWM1A = 1 << 6;
    const byte COM1A1 = 1 << 5;

    private static ATtiny85Simulation Tiny(int cksel)
    {
        var tiny = new ATtiny85Simulation();
        tiny.SelfProgramming.LowFuse = (byte)(0xe0 | cksel);
        return tiny;
    }

    [Test(Description = "12.3.9 PLLCSR, Bit 1 PLLE: \"If PLL is selected as a system clock source the value for this bit is always 1.\" (CKSEL = 0001)")]
    public void PlleIsOneWithThePllAsSystemClock()
    {
        var tiny = Tiny(1);
        tiny.RunCycles(10);
        Assert.That(tiny.Cpu.ReadData(PLLCSR) & PLLE, Is.EqualTo(PLLE), "after reset");
        tiny.Cpu.WriteData(PLLCSR, 0);
        Assert.That(tiny.Cpu.ReadData(PLLCSR) & PLLE, Is.EqualTo(PLLE), "written 0");
        // The PLL runs before the CPU does: the start-up from reset with CKSEL = 0001 is 4 ms or more (Table 6-5),
        // past the "steady state ... within 100 us"
        Assert.That(tiny.Cpu.ReadData(PLLCSR) & PLOCK, Is.EqualTo(PLOCK), "PLOCK");
        tiny.Cpu.Reset();
        Assert.That(tiny.Cpu.ReadData(PLLCSR), Is.EqualTo(PLLE | PLOCK), "after a reset");
    }

    [Test(Description = "12.3.9 PLLCSR, Bit 7 LSM: \"Note, that LSM can not be set if PLLCLK is used as system clock.\" (CKSEL = 0001)")]
    public void LsmCannotBeSetWithThePllAsSystemClock()
    {
        var tiny = Tiny(1);
        tiny.Cpu.WriteData(PLLCSR, LSM | PLLE);
        Assert.That(tiny.Cpu.ReadData(PLLCSR) & LSM, Is.Zero);
    }
}
