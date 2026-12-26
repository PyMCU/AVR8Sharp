using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// PLLCSR of the ATtiny85 with the PLL as the system clock (CKSEL = 0001), ATtiny25/45/85 datasheet 2586Q, 12.3.9.
/// </summary>
[TestFixture]
public class Attiny85Timer1PllSystemClockTests
{
    const ushort PLLCSR = 0x47;
    const byte LSM = 1 << 7;
    const byte PLLE = 1 << 1;
    const byte PLOCK = 1 << 0;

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
