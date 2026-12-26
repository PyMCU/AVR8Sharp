using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;
using AVR8Sharp.Core;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The wake-up after a sleep entered with BODS active, which turns the brown-out detector off for the sleep. Each chip has its
/// own sentence: ATmega328P 10.2, ATtiny13A 7.2 and ATtiny24/44/84 7.2 (with Table 6-10, note 1): "When the BOD has been
/// disabled, the wake-up time from sleep mode will be approximately 60 µs to ensure that the BOD is working correctly before
/// the MCU continues executing code"; ATtiny25/45/85 7.2: "When the BOD has been disabled, the wake-up time from sleep mode
/// will be the same as that for wakeing up from RESET". The ATmega2560 has no BODS.
/// </summary>
[TestFixture]
public class BodDisabledWakeUpTests
{
    // Cycles from the INT0 low level to the start of its interrupt response, power-down, the calibrated RC oscillator (6 CK)
    private static long WakeLatency(bool bodsBeforeSleep)
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = 0xE2;
        Assert.That(uno.SelfProgramming.ExtendedFuse & 0x07, Is.Not.EqualTo(0x07), "BODLEVEL: the BOD is enabled (Uno 0xFD, 2.7 V)");
        var bods = bodsBeforeSleep ? @"
            ldi r16, 0x60       ; BODS | BODSE
            ldi r17, 0x40       ; BODS
            out 0x35, r16
            out 0x35, r17" : "";
        uno.WithAsm($@"
            rjmp main
.org 0x04
            reti
.org 0x100
main:       ldi r16, 1
            out 0x1d, r16       ; INT0, low level
            ldi r16, 0x05       ; power-down, SE
            out 0x33, r16
            sei
loop:       {bods}
            sleep
            rjmp loop");
        ulong dispatched = 0;
        uno.Cpu.OnInterruptDispatch += (_, _) => { if (dispatched == 0) dispatched = uno.Cpu.Cycles; };
        uno.PortD.SetPinValue(2, true);
        uno.RunMilliseconds(1);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep");
        var low = uno.Cpu.Cycles;
        uno.PortD.SetPinValue(2, false);
        uno.RunMilliseconds(2);
        Assert.That(dispatched, Is.Not.Zero, "woken");
        return (long)(dispatched - low);
    }

    [Test(Description = "10.2: \"If BOD is disabled in software, the BOD function is turned off immediately after entering the sleep mode. " +
                        "Upon wake-up from sleep, BOD is automatically enabled again\" and \"When the BOD has been disabled, the wake-up " +
                        "time from sleep mode will be approximately 60 µs to ensure that the BOD is working correctly before the MCU " +
                        "continues executing code\"; Table 10-1, column BOD Disable: power-down; 10.11.2: \"A sleep instruction must be " +
                        "executed while BODS is active in order to turn off the BOD for the actual sleep mode\". The Uno's BOD is on " +
                        "(BODLEVEL 101): at 16 MHz, 60 µs are 960 cycles, against 6 CK of start-up without BODS")]
    public void PowerDownWithBodsSet_WakesInAboutSixtyMicroseconds()
    {
        var withoutBods = WakeLatency(false);
        var withBods = WakeLatency(true);
        Assert.Multiple(() =>
        {
            Assert.That(withoutBods, Is.LessThan(20), "BOD on: the 6 CK start-up");
            Assert.That(withBods, Is.GreaterThanOrEqualTo(900), "BOD disabled in the sleep: about 60 µs (960 cycles)");
        });
    }

    // Cycles from the watchdog time-out to the first instruction of its vector, with or without BODS set before SLEEP
    static ulong Tiny13WakeUpCycles(bool bods)
    {
        var sim = new ATtiny13Simulation();
        sim.SelfProgramming.HighFuse = 0xFB;    // BODLEVEL1:0 = 01: the BOD enabled (Table 18-6)
        sim.WithAsm($"""
                rjmp main
            .org 0x10
                rjmp wdt
            main:
                ldi r16, 0x30
                out 0x35, r16       ; MCUCR: SE, power-down
                ldi r17, 0x03       ; BODS | BODSE
                ldi r18, 0x02       ; BODS
                sei
                ldi r16, 0x40
                out 0x21, r16       ; WDTCR: WDTIE, 16 ms from here
                {(bods ? "out 0x30, r17\nout 0x30, r18" : "nop\nnop")}
                sleep
                break
            wdt:
                ldi r20, 1
                break
            """);
        sim.RunInstructions(7);                 // up to the WDTCR write
        var start = sim.Cpu.Cycles;
        sim.RunToBreak(10_000_000);
        Assert.That(sim.Data[20], Is.EqualTo(1), "in the WDT vector");
        return sim.Cpu.Cycles - start - 153_600;
    }

    [Test(Description = "7.2: \"When the BOD has been disabled, the wake-up time from sleep mode will be approximately 60µs to ensure " +
                        "that the BOD is working correctly before the MCU continues executing code\"; 7.5.1 BODS: \"A sleep instruction must " +
                        "be executed while BODS is active in order to turn off the BOD for the actual sleep mode\". 60 us is 576 cycles at " +
                        "9.6 MHz; the test asks for at least half of it on top of the wake-up with the BOD left on")]
    public void BodDisabledInSleepLengthensTheWakeUpToAbout60Us()
    {
        var withBod = Tiny13WakeUpCycles(bods: false);
        var bodOff = Tiny13WakeUpCycles(bods: true);
        Assert.That(bodOff - withBod, Is.GreaterThanOrEqualTo(288UL),
            $"wake-up with the BOD left on {withBod} cycles, with BODS {bodOff} cycles");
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

    [Test]
    [Description("7.2: \"When the Brown-out Detector (BOD) is enabled by BODLEVEL fuses ... When the BOD has been disabled, the wake-up time " +
                 "from sleep mode will be the same as that for wakeing up from RESET\": high fuse 0xDD (BODLEVEL 101), low fuse 0xE2 (6 CK " +
                 "from power-down, 14CK + 64 ms more from reset, Table 6-7): BODS set before SLEEP lengthens the wake-up by 14CK + 64 ms")]
    public void Bods_Gives_The_Wake_Up_Time_Of_A_Reset()
    {
        var plain = BodWakeUp(0xDD, false);
        var disabled = BodWakeUp(0xDD, true);
        Assert.That((double)(disabled - plain), Is.EqualTo(14 + 512_000).Within(64));
    }

    [Test]
    [Description("7.2: with BODLEVEL 111 the BOD is disabled by the fuses and BODS changes nothing: the wake-up time stays the power-down one")]
    public void Bods_Without_The_Bod_Changes_Nothing()
    {
        Assert.That(BodWakeUp(0xDF, true), Is.EqualTo(BodWakeUp(0xDF, false)));
    }

    // PA0 in PCMSK0, PCIE0; r16 then r17 written to MCUCR right before SLEEP
    static ulong Tiny84WakeUpCycles(byte first, byte second)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.HighFuse = 0xDD;        // BODLEVEL2:0 = 101: the BOD is enabled by the fuses
        sim.WithAsm($@"
            rjmp main
            .org 0x04
            ldi r21, 1          ; PCINT0
            break
        main:
            ldi r16, 0x01
            out 0x12, r16       ; PCMSK0: PA0
            ldi r16, 0x10
            out 0x3B, r16       ; GIMSK: PCIE0
            ldi r16, 0x{first:X2}
            ldi r17, 0x{second:X2}
            sei
            out 0x35, r16
            out 0x35, r17
            sleep
        loop:
            rjmp loop");
        sim.RunCycles(500);
        Assume.That(sim.Cpu.IsSleeping, Is.True);
        var dispatched = 0UL;
        sim.Cpu.OnInterruptDispatch += (_, _) => dispatched = sim.Cpu.Cycles;
        var request = sim.Cpu.Cycles;
        sim.PortA.SetPinValue(0, true);
        sim.RunToBreak(100_000);
        return dispatched - request;
    }

    [Test(Description = "7.2: \"When the BOD has been disabled, the wake-up time from sleep mode will be approximately 60µs to ensure that the BOD is " +
                        "working correctly before the MCU continues executing code\" (also Table 6-10, note 1): with BODLEVEL programmed and BODS set by " +
                        "its timed sequence before a power-down, a pin change wakes the chip about 60 us (480 cycles at 8 MHz) later than without BODS")]
    public void BodDisabledBySoftwareLengthensTheWakeUp()
    {
        var plain = Tiny84WakeUpCycles(0x30, 0x30);               // SE, power-down
        var bodOff = Tiny84WakeUpCycles(0x84, 0xB0);              // BODS + BODSE, then BODS + SE + power-down
        Assert.That((double)(bodOff - plain), Is.InRange(30e-6 * 8e6, 90e-6 * 8e6),
            $"wake-up {plain} cycles without BODS, {bodOff} with BODS");
    }
}
