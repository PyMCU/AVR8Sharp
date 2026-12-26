using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Compiled C on the small ATtiny presets. The ATtiny13 and ATtiny24 have an 8-bit stack pointer:
/// avr-gcc's startup code for them writes SPL only, so the reset value of SPH has to be right.
/// </summary>
[TestFixture]
public class ATtinyStartupTests
{
    // avr-gcc 8.5 -Os: DDRB = 1; for (;;) toggle(1);  with  noinline toggle(n) { PORTB ^= n; }
    private const string ToggleAttiny13 = """
        :1000000009C00EC00DC00CC00BC00AC009C008C09A
        :1000100007C006C011241FBECFE9CDBF07D00AC05C
        :10002000EFCF98B381E0892788BB089581E087BB33
        :08003000F8DFFECFF894FFCFCA
        :00000001FF
        """;

    private const string ToggleAttiny24 = """
        :1000000010C015C014C013C012C011C010C00FC062
        :100010000EC00DC00CC00BC00AC009C008C007C08C
        :1000200006C011241FBECFEDCDBF07D00AC0E8CF58
        :1000300098B381E0892788BB089581E087BBF8DF0A
        :06004000FECFF894FFCF93
        :00000001FF
        """;

    [Test]
    public void ATtiny13_CompiledCWithACall_Runs()
    {
        var tiny = new ATtiny13Simulation();
        tiny.WithHex(ToggleAttiny13);
        var toggles = 0;
        tiny.PortB.AddListener((_, _) => toggles++);

        tiny.RunCycles(2000);

        Assert.That(toggles, Is.GreaterThan(100));
        Assert.That(tiny.Cpu.Sp, Is.InRange(0x9D, 0x9F));   // RAMEND is 0x9F
    }

    [Test]
    public void ATtiny24_CompiledCWithACall_Runs()
    {
        var tiny = ATtinyX4Simulation.ATtiny24();
        tiny.WithHex(ToggleAttiny24);
        var toggles = 0;
        tiny.PortB.AddListener((_, _) => toggles++);

        tiny.RunCycles(2000);

        Assert.That(toggles, Is.GreaterThan(100));
        Assert.That(tiny.Cpu.Sp, Is.InRange(0xDD, 0xDF));   // RAMEND is 0xDF
    }
}
