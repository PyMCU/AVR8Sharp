using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 datasheet 6.1.5: "The PLL is locked on the RC oscillator and adjusting the RC oscillator via OSCCAL
/// register will adjust the fast peripheral clock at the same time." PCK is eight times the RC oscillator (four times
/// with LSM, Figure 6-2), whichever clock the CPU runs on.
/// </summary>
[TestFixture]
public class Attiny85PckFollowsOsccalTests
{
    [Test]
    [Description("6.1.5: \"The PLL is locked on the RC oscillator and adjusting the RC oscillator via OSCCAL register will adjust the fast " +
                 "peripheral clock at the same time\" (8x the RC oscillator, Figure 6-2): with the RC oscillator as the system clock and " +
                 "CLKPR at 1, Timer/Counter1 on PCK counts eight per CPU cycle whatever OSCCAL is (below 8 MHz, where the PLL is locked)")]
    public void Osccal_Moves_Pck_With_The_Rc_Oscillator()
    {
        var sim = new ATtiny85Simulation();
        var cpu = sim.Cpu;
        sim.WithAsm("loop: rjmp loop");
        cpu.WriteData(0x51, 0x40);                            // OSCCAL: about 6.2 MHz on the curve
        cpu.WriteData(0x47, 0x02);                            // PLLE
        sim.RunMicroseconds(200);
        cpu.WriteData(0x47, 0x06);                            // PCKE
        cpu.WriteData(0x50, 0x01);                            // CS1 = 0001: PCK
        sim.RunCycles(10);
        var a = cpu.ReadData(0x4F);
        sim.RunCycles(20);
        var b = cpu.ReadData(0x4F);
        Assert.That((byte)(b - a), Is.EqualTo((byte)160));
    }

    // INT0 low level wakes the chip from power-down; with bods the timed sequence sets BODS right before SLEEP
    private static long BodWakeUp(byte highFuse, bool bods)
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.HighFuse = highFuse;
        var sequence = bods ? @"
            out 0x35, r17
            out 0x35, r18" : @"
            nop
            nop";
        sim.WithAsm($@"
            rjmp main
            reti
        .org 0x40
        main:
            ldi r16, 0x40
            out 0x3b, r16       ; GIMSK: INT0, low level
            ldi r16, 0x30
            out 0x35, r16       ; MCUCR: SE, power-down
            ldi r17, 0xB4       ; BODS, SE, power-down, BODSE
            ldi r18, 0xB0       ; BODS, SE, power-down
            sei
        loop:{sequence}
            sleep
            rjmp loop");
        ulong dispatched = 0;
        sim.Cpu.OnInterruptDispatch += (_, _) => { if (dispatched == 0) dispatched = sim.Cpu.Cycles; };
        sim.PortB.SetPinValue(2, true);
        sim.RunMilliseconds(1);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "asleep");
        var low = sim.Cpu.Cycles;
        sim.PortB.SetPinValue(2, false);
        sim.RunMilliseconds(100);
        Assert.That(dispatched, Is.Not.Zero, "woken");
        return (long)(dispatched - low);
    }

    // PCK counts in 20 CPU cycles after the given set-up, OSCCAL = 0x40 (about 0.775 of the calibrated 8 MHz)
    private static int PckCountsIn20Cycles(Action<ATtiny85Simulation>? setup = null, byte pllcsr = 0x06, byte clkpr = 0,
        Action<ATtiny85Simulation>? after = null)
    {
        var sim = new ATtiny85Simulation();
        var cpu = sim.Cpu;
        setup?.Invoke(sim);
        sim.WithAsm("loop: rjmp loop");
        if (clkpr != 0)
        {
            cpu.WriteData(0x46, 0x80);
            cpu.WriteData(0x46, clkpr);
        }
        cpu.WriteData(0x51, 0x40);
        cpu.WriteData(0x47, (byte)(pllcsr & ~0x04));
        sim.RunMicroseconds(200);
        cpu.WriteData(0x47, pllcsr);
        cpu.WriteData(0x50, 0x01);
        sim.RunCycles(10);
        var a = cpu.ReadData(0x4F);
        sim.RunCycles(20);
        after?.Invoke(sim);
        return (byte)(cpu.ReadData(0x4F) - a);
    }

    [Test, Description("CLKPR divides the CPU clock, not PCK: at /2 a CPU cycle lasts sixteen PCK clocks, at any OSCCAL")]
    public void ClkprDividesTheCpuClockNotPck() => Assert.That(PckCountsIn20Cycles(clkpr: 1), Is.EqualTo(320 & 0xff));

    [Test, Description("LSM: \"the PLL will use the output of the RC oscillator divided by two\": four PCK clocks a CPU cycle on the RC oscillator, at any OSCCAL")]
    public void LowSpeedModeIsFourPckClocksACycle() => Assert.That(PckCountsIn20Cycles(pllcsr: 0x86), Is.EqualTo(80));

    [Test, Description("CKSEL = 0000, an external clock at 8 MHz: OSCCAL moves the PLL, still fed by the RC oscillator, and not the CPU clock: PCK at eight times the RC oscillator OSCCAL selects")]
    public void ExternalClockPckMovesAlone()
    {
        var factor = 0.0;
        var n = PckCountsIn20Cycles(sim => sim.SelfProgramming.LowFuse = 0xe0, after: sim => factor = sim.Clock!.RcOscillatorFactor);
        Assert.That(factor, Is.Not.EqualTo(1.0), "OSCCAL moved the RC oscillator");
        Assert.That(n, Is.EqualTo(8 * 20 * factor).Within(1));
    }

    [Test, Description("CKSEL = 0001, the PLL as system clock at 16 MHz (PCK / 4, Table 6-4): four PCK clocks a CPU cycle, at any OSCCAL")]
    public void PllAsSystemClockIsFourPckClocksACycle()
    {
        var n = PckCountsIn20Cycles(sim => { sim.WithFrequency(16_000_000); sim.SelfProgramming.LowFuse = 0xe1; });
        Assert.That(n, Is.EqualTo(80));
    }
}
