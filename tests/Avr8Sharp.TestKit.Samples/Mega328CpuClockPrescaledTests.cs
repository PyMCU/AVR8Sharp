using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) 7.6 against chapter 9: the CPU clock is the prescaled system clock.
/// </summary>
[TestFixture]
public class Mega328CpuClockPrescaledTests
{
    [TestCase(0, 16000)]
    [TestCase(1, 8000)]
    [TestCase(3, 2000)]
    [Description("7.6 says \"No internal clock division is used\"; 9.11: \"The ATmega...328/P has a system clock prescaler, and the system " +
                 "clock can be divided by setting the CLKPR ... it will affect the clock frequency of the CPU ... clkCPU ... divided\" " +
                 "(and Figure 9-1 draws clkCPU after the prescaler): with CLKPS written the Uno's 16 MHz crystal runs the CPU that many times slower")]
    public void CpuCyclesPerMillisecond_FollowClkps(int clkps, int cycles)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($@"
        ldi r16, 0x80
        ldi r17, {clkps}
        sts 0x61, r16
        sts 0x61, r17
loop:   rjmp loop");
        uno.RunCycles(10);
        var before = uno.Cpu.Cycles;
        uno.RunMilliseconds(1);
        Assert.That((long)(uno.Cpu.Cycles - before), Is.EqualTo(cycles).Within(4));
    }
}
