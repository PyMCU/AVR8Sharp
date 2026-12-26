using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q-AVR-02/2014) 29.6.12: the SPM programming time is timed by the calibrated RC oscillator, so it stays
/// 3.7 ms to 4.5 ms whatever the CPU clock. On the Mega preset (16 MHz crystal) firmware in the boot section divides the
/// clock by two with CLKPR and erases an RWW page.
/// </summary>
[TestFixture]
public class Audit5M2560C2_ProgrammingTimeTests
{
    [TestCase(0x00, 59_200, 72_000, TestName = "CPU at 16 MHz: the page erase takes 59,200 to 72,000 cycles")]
    [TestCase(0x01, 29_600, 36_000, TestName = "CPU at 8 MHz (CLKPS 0001): the page erase takes 29,600 to 36,000 cycles")]
    [Description("29.6.12: \"The calibrated RC Oscillator is used to time Flash accesses\"; Table 29-6 \"Flash write (Page Erase, Page Write, " +
                 "and write Lock bits by SPM) Min Programming Time 3.7ms, Max 4.5ms\"")]
    public void EraseTimeIsInMilliseconds(int clkps, int min, int max)
    {
        var mega = new ArduinoMegaSimulation();
        var start = mega.SelfProgramming.BootStart;
        Assert.That(start, Is.EqualTo(0x1F000u), "precondition: BOOTSZ 00");
        var program = new AVR8Sharp.Core.Utils.AvrAssembler().Assemble($@"
            ldi r16, 0x80
            ldi r17, 0x{clkps:X2}
            sts 0x61, r16
            sts 0x61, r17
            ldi r30, 0x00
            ldi r31, 0x01
            ldi r16, 0x03
            out 0x37, r16
            spm
        wait:
            in r17, 0x37
            sbrc r17, 0
            rjmp wait
            break");
        for (var i = 0; i < program.Length / 2; i++)
            mega.Cpu.ProgramMemory[(int)start + i] = (ushort)(program[2 * i] | program[2 * i + 1] << 8);
        mega.Cpu.Pc = start;
        var before = mega.Cpu.Cycles;
        mega.RunToBreak(1_000_000);
        Assert.That(mega.Cpu.Cycles - before, Is.InRange((ulong)min, (ulong)max));
    }
}
