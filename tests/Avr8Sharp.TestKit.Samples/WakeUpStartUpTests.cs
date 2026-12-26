using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The start-up time from power-down is given in cycles of the clock source ("16K CK"), and "An internal ripple counter
/// monitors the oscillator output clock" (ATmega328P, Clock Start-up Sequence), while the system clock prescaler divides
/// "clkI/O, clkADC, clkCPU, and clkFLASH" (System Clock Prescaler): with CLKPR at 8 a start-up of 16K CK lasts 2K CPU
/// cycles. A sleep leaves CLKPR as it was.
/// </summary>
[TestFixture]
public class WakeUpStartUpTests
{
    // Cycles from the INT0 level that wakes the chip to the dispatch of its vector, when the start-up time is zero
    private static long Latency(AvrTestSimulation sim, Action<bool> int0, Func<ulong> cycles)
    {
        ulong dispatched = 0;
        sim.Cpu.OnInterruptDispatch += (_, _) => { if (dispatched == 0) dispatched = cycles(); };
        int0(true);
        sim.RunMilliseconds(1);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "asleep before the level");
        var low = cycles();
        int0(false);
        sim.RunMilliseconds(20);
        Assert.That(dispatched, Is.Not.Zero, "woken");
        return (long)(dispatched - low);
    }

    // CLKPR to 1, 2 or 8, INT0 low level enabled, power-down, sleep for ever
    private static string UnoFirmware(int clkps) => $@"
        RJMP main
        RETI
.org 0x80
main:   LDI r16, 0x80
        STS 0x61, r16
        LDI r16, {clkps}
        STS 0x61, r16
        LDI r16, 1
        OUT 0x1d, r16
        LDI r16, 0x05
        OUT 0x33, r16
        SEI
loop:   SLEEP
        RJMP loop
";

    [Test(Description = "Uno, low fuse 0xFF: 16K CK from power-down are 16,384, 8,192 and 2,048 CPU cycles at CLKPR 1, 2 and 8")]
    public void Uno_StartUpFollowsClkpr()
    {
        var latencies = new Dictionary<int, long>();
        foreach (var (clkps, divider) in new[] { (0, 1), (1, 2), (3, 8) })
        {
            var uno = new ArduinoUnoSimulation();
            uno.WithAsm(UnoFirmware(clkps));
            latencies[divider] = Latency(uno, level => uno.PortD.SetPinValue(2, level), () => uno.Cpu.Cycles);
        }
        var fixedPart = latencies[1] - 16_384;
        Assert.Multiple(() =>
        {
            Assert.That(fixedPart, Is.InRange(1, 16), "the cycles besides the start-up time");
            Assert.That(latencies[2], Is.EqualTo(fixedPart + 8_192), "CLKPR 2");
            Assert.That(latencies[8], Is.EqualTo(fixedPart + 2_048), "CLKPR 8");
        });
    }

    // INT0 low level enabled, power-down, sleep for ever
    private const string TinyFirmware = @"
        RJMP main
        RETI
.org 0x40
main:   LDI r16, 0x40
        OUT 0x3b, r16
        LDI r16, 0x30
        OUT 0x35, r16
        SEI
loop:   SLEEP
        RJMP loop
";

    private static long TinyLatency(byte lowFuse)
    {
        var tiny = new ATtiny85Simulation();
        tiny.SelfProgramming.LowFuse = lowFuse;
        tiny.WithAsm(TinyFirmware);
        return Latency(tiny, level => tiny.PortB.SetPinValue(2, level), () => tiny.Cpu.Cycles);
    }

    [Test(Description = "ATtiny85: the 6 CK of the RC oscillator are 1 CPU cycle with CKDIV8 programmed; in ATtiny15 mode SUT 11 starts in 1 CK")]
    public void Attiny85_StartUpInClockSourceCycles()
    {
        var rc = TinyLatency(0xe2);              // calibrated oscillator, 6 CK
        var divided = TinyLatency(0x62);         // the same with CKDIV8 programmed: 6 CK / 8, rounded up
        var tiny15 = TinyLatency(0xf3);          // ATtiny15 mode, SUT 11: "1 CK" (Table 6-8)
        var tiny15Sut10 = TinyLatency(0xe3);     // ATtiny15 mode, SUT 10: 6 CK
        Assert.Multiple(() =>
        {
            Assert.That(divided, Is.EqualTo(rc - 6 + 1), "CKDIV8");
            Assert.That(tiny15, Is.EqualTo(rc - 6 + 1), "ATtiny15 mode, SUT 11");
            Assert.That(tiny15Sut10, Is.EqualTo(rc), "ATtiny15 mode, SUT 10");
        });
    }
}
