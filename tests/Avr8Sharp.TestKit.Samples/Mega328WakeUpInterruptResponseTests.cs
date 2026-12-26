using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) 7.7.1 on the Uno: the cycles from the INT0 level that wakes the chip to its vector, by the
/// fuses' start-up time, the four cycles a sleep adds and the four of the interrupt response.
/// </summary>
[TestFixture]
public class Mega328WakeUpInterruptResponseTests
{
    // One cycle in which the level is seen, then the start-up time, four cycles of the sleep, four of the response
    [TestCase(0x01, 0xE2, 0, TestName = "idle: no start-up time")]
    [TestCase(0x05, 0xE2, 6, TestName = "power-down, calibrated RC oscillator (Table 9-12, SUT 10): 6 CK")]
    [TestCase(0x05, 0xFF, 16384, TestName = "power-down, the Uno's crystal (Table 9-4, CKSEL0 1, SUT 11): 16K CK")]
    [Description("7.7.1: \"If an interrupt occurs when the MCU is in sleep mode, the interrupt execution response time is increased by four " +
                 "clock cycles. This increase comes in addition to the start-up time from the selected sleep mode\"; \"After four clock cycles " +
                 "the program vector address for the actual interrupt handling routine is executed\"")]
    public void FromSleep_VectorAfterStartUpPlusFourPlusFour(int smcr, int lowFuse, int startUp)
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = (byte)lowFuse;
        uno.WithAsm($@"
        rjmp main
.org 0x04
        reti
.org 0x100
main:   ldi r16, 1
        out 0x1d, r16
        ldi r16, {smcr}
        out 0x33, r16
        sei
loop:   sleep
        rjmp loop");
        uno.PortD.SetPinValue(2, true);
        uno.RunMilliseconds(1);
        Assert.That(uno.Cpu.IsSleeping, Is.True);
        var low = uno.Cpu.Cycles;
        uno.PortD.SetPinValue(2, false);
        while (uno.Cpu.Pc != 2) uno.RunCycles(1);
        Assert.That(uno.Cpu.Cycles - low, Is.EqualTo((ulong)(1 + startUp + 4 + 4)));
    }
}
