using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The 16-bit Timer/Counter1 and the 8-bit Timer/Counter0 of the ATtiny84 against the sentences of its datasheet
/// (12.5, 12.10, 12.11.3) that the ATmega328P's timer chapters share.
/// </summary>
[TestFixture]
public class ATtinyX4TimerTests
{
    const int TCCR1C = 0x42;
    const int FOC1A = 1 << 7;
    const int FOC1B = 1 << 6;

    [Test(Description = "ATtiny84 12.11.3 TCCR1C: \"The FOC1A/FOC1B bits are always read as zero.\"")]
    public void Foc1BitsReadAsZero()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.Cpu.WriteData(TCCR1C, FOC1A | FOC1B);
        Assert.That(tiny.Cpu.ReadData(TCCR1C), Is.Zero);
    }
}
