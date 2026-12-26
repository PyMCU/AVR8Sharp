using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The watchdog counts from the landing of the write or of WDR that starts it: the end of the cycle that writes. Measured against the
/// CLKPR switching interval (ATtiny25/45/85 6.5.2) and pinned to the cycle by firmware.
/// </summary>
[TestFixture]
public class WatchdogCountFromTheLandingTests
{
    [Test]
    [Description("6.3.1: \"From the time the CLKPS values are written, it takes between T1 + T2 and T1 + 2*T2 before the new clock " +
                 "frequency is active. In this interval, 2 active clock edges are produced\": from /256 to /1, two CPU cycles take 257 to 258 " +
                 "periods of the 8 MHz clock, counted against the watchdog's 16 ms (128,000 periods), which runs on its own oscillator")]
    public void Clkpr_Switch_From_256_To_1_Gives_Two_Edges_In_T1_Plus_T2()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(@"
            ldi r16, 0x80
            ldi r17, 0x08
            out 0x26, r16
            out 0x26, r17       ; CLKPR /256
            ldi r16, 0x40
            out 0x21, r16       ; WDIE, 16 ms: the count starts here
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            ldi r16, 0x80
            ldi r17, 0x00
            out 0x26, r16
            out 0x26, r17       ; CLKPR /1, 24 cycles of /256 after the WDTCR write
        loop:
            rjmp loop");
        sim.RunInstructions(6);
        var start = sim.Cpu.Cycles;
        sim.RunUntil(s => (s.Cpu.ReadData(0x41) & 0x80) != 0, 1_000_000);
        // 24 cycles of 256 periods, two cycles in 257.5 periods, then one period a cycle up to 128,000
        const double chip = 24 + 2 + (128_000 - 24 * 256 - 257.5);
        Assert.That((double)(sim.Cpu.Cycles - start), Is.EqualTo(chip).Within(64));
    }

    // The watchdog's time-out counts from the landing of the write or of WDR that starts it: an OUT, an STS's write or a WDR in
    // cycle C lands at the start of C + 1 (docs/compat/index.md, "a write lands at the end of its cycle"), and the 16 ms
    // time-out sets WDIF at the start of C + 1 + 2K periods: an IN or LDS in the cycle before reads it clear, in that cycle set.
    private static (int Before, int At) ReadAroundTheTimeOut(AvrTestSimulation sim, string start, string read, int startWords, ulong period)
    {
        sim.WithAsm(start + "\n" + read + "\n" + read + "\nbreak");
        sim.RunInstructions(startWords - 1);
        var c = sim.Cpu.Cycles + (start.Contains("sts") ? 1UL : 0UL);   // the cycle of the write (an STS writes in its second)
        sim.RunInstructions(1);
        var due = c + 1 + period;
        var readCycleOffset = read.StartsWith("lds") ? 1UL : 0UL;          // LDS reads in its second cycle
        // The clock events due by the start of the read's instruction are served between instructions
        sim.Cpu.Cycles = due - 1 - readCycleOffset;
        sim.Cpu.Tick();
        sim.RunInstructions(1);
        var before = sim.Cpu.Mmio.Data[17] & 0x80;
        sim.Cpu.Cycles = due - readCycleOffset;
        sim.Cpu.Tick();
        sim.RunInstructions(1);
        return (before, sim.Cpu.Mmio.Data[17] & 0x80);
    }

    [Test(Description = "ATtiny85: WDTCR written by OUT in cycle C: WDIF set from C + 1 + 128,000 (16 ms at 8 MHz), read by IN")]
    public void Attiny85TimeOutCountsFromTheLandingOfOut()
    {
        var (before, at) = ReadAroundTheTimeOut(new ATtiny85Simulation(), "ldi r16, 0x40\nout 0x21, r16", "in r17, 0x21", 2, 128_000);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero, "the cycle before");
            Assert.That(at, Is.EqualTo(0x80), "the cycle of the time-out");
        });
    }

    [Test(Description = "ATmega2560: WDTCSR written by STS, whose write is in its second cycle C: WDIF set from C + 1 + 256,000 (16 ms at 16 MHz), read by LDS")]
    public void MegaTimeOutCountsFromTheLandingOfSts()
    {
        var (before, at) = ReadAroundTheTimeOut(new ArduinoMegaSimulation(), "ldi r16, 0x40\nsts 0x60, r16", "lds r17, 0x60", 2, 256_000);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero, "the cycle before");
            Assert.That(at, Is.EqualTo(0x80), "the cycle of the time-out");
        });
    }

    [Test(Description = "WDR in cycle C restarts the count at the end of its cycle: \"The WDR - Watchdog Reset - instruction resets the Watchdog " +
                        "Timer\"; the time-out comes at C + 1 + 128,000 on the ATtiny85")]
    public void WdrRestartsTheCountAtTheEndOfItsCycle()
    {
        var sim = new ATtiny85Simulation();
        sim.Cpu.WriteData(0x41, 0x40);                       // WDIE, running
        var (before, at) = ReadAroundTheTimeOut(sim, "wdr", "in r17, 0x21", 1, 128_000);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero, "the cycle before");
            Assert.That(at, Is.EqualTo(0x80), "the cycle of the time-out");
        });
    }
}
