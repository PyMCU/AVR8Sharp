using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Review of c00eb90: a mega whose low fuse selects the calibrated RC oscillator (CKSEL = 0010) runs from the oscillator
/// that times its EEPROM writes, so a write lasts the same number of CPU cycles at any OSCCAL (ATmega328P 8.4 / ATmega2560
/// 8.3.1: "The calibrated Oscillator is used to time the EEPROM accesses"; docs/peripherals/power.md: "on the oscillator a
/// write lasts the same number of CPU cycles at any OSCCAL").
/// </summary>
[TestFixture]
public class MegaRcOscillatorWriteTimeTests
{
    public static IEnumerable<TestCaseData> Megas()
    {
        yield return new TestCaseData(new Func<AvrTestSimulation>(() =>
        {
            var uno = new ArduinoUnoSimulation();
            uno.SelfProgramming.LowFuse = 0xE2;
            return uno;
        })).SetName("ATmega328P on its RC oscillator");
        yield return new TestCaseData(new Func<AvrTestSimulation>(() =>
        {
            var mega = new ArduinoMegaSimulation();
            mega.SelfProgramming.LowFuse = 0xE2;
            return mega;
        })).SetName("ATmega2560 on its RC oscillator");
    }

    [TestCaseSource(nameof(Megas))]
    public void EepromWriteCyclesDoNotFollowOsccalOnTheRcOscillator(Func<AvrTestSimulation> create)
    {
        var sim = create();
        var nominal = sim.Clock!.Frequency;
        sim.WithAsm(@"
        LDI r16, 0
        STS 0x66, r16
        OUT 0x21, r16
        OUT 0x20, r16
        SBI 0x1f, 2
        SBI 0x1f, 1
loop:   RJMP loop
");
        sim.RunUntil(s => (s.Data[0x3f] & 0x02) != 0, 100);
        var started = sim.Cpu.Cycles;
        sim.RunUntil(s => (s.Data[0x3f] & 0x02) == 0, 400_000);
        var cycles = (long)(sim.Cpu.Cycles - started);
        // OSCCAL moves the oscillator, the CPU clock and the write together: 3.4 ms at the frequency of the calibration
        // value, in CPU cycles, whatever OSCCAL says
        Assert.Multiple(() =>
        {
            Assert.That(sim.Clock!.Frequency, Is.LessThan(nominal * 0.8), "the CPU clock follows OSCCAL");
            Assert.That(cycles, Is.EqualTo(0.0034 * nominal).Within(30));
        });
    }
}
