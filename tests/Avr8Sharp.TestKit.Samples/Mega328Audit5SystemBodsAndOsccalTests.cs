using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B), fifth audit pass: the column "Software BOD Disable" of Table 10-1 mode by mode, and OSCCAL timing the
/// EEPROM write on the Uno's crystal (8.6.3, 9.12.1).
/// </summary>
[TestFixture]
public class Mega328Audit5SystemBodsAndOsccalTests
{
    // Cycles from an INT0 low level to the start of its interrupt response, with or without BODS set right before SLEEP
    static long WakeLatency(byte lowFuse, byte extendedFuse, byte smcr, bool bods)
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = lowFuse;
        uno.SelfProgramming.ExtendedFuse = extendedFuse;
        var sequence = bods ? "out 0x35, r18\nout 0x35, r19" : "nop\nnop";
        uno.WithAsm($@"
            rjmp main
.org 0x04
            reti
.org 0x100
main:       ldi r16, 1
            out 0x1d, r16       ; INT0, low level
            ldi r16, 0x{smcr:X2}
            out 0x33, r16
            ldi r18, 0x60       ; BODS | BODSE
            ldi r19, 0x40       ; BODS
            sei
            {sequence}
            sleep
loop:       rjmp loop");
        ulong dispatched = 0;
        uno.Cpu.OnInterruptDispatch += (_, _) => { if (dispatched == 0) dispatched = uno.Cpu.Cycles; };
        uno.PortD.SetPinValue(2, true);
        uno.RunMilliseconds(1);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep");
        var low = uno.Cpu.Cycles;
        uno.PortD.SetPinValue(2, false);
        uno.RunMilliseconds(3);
        Assert.That(dispatched, Is.Not.Zero, "woken");
        return (long)(dispatched - low);
    }

    [TestCase(0xE2, 0x01, false, TestName = "T10-1 idle: no BOD disable, BODS changes nothing")]
    [TestCase(0xE2, 0x03, false, TestName = "T10-1 ADC noise reduction: no BOD disable, BODS changes nothing")]
    [TestCase(0xE2, 0x05, true, TestName = "T10-1 power-down: BOD disable, about 60 µs")]
    [TestCase(0xE2, 0x07, true, TestName = "T10-1 power-save: BOD disable, about 60 µs")]
    [TestCase(0xFF, 0x0D, true, TestName = "T10-1 standby on the crystal: BOD disable, about 60 µs")]
    [TestCase(0xFF, 0x0F, true, TestName = "T10-1 extended standby on the crystal: BOD disable, about 60 µs")]
    [Description("Table 10-1, column \"Software BOD Disable\": power-down, power-save, standby and extended standby, not idle nor ADC noise " +
                 "reduction; 10.2: \"When the BOD has been disabled, the wake-up time from sleep mode will be approximately 60 µs\" (960 " +
                 "cycles at 16 MHz). Start-up of 6 CK in each mode (the RC oscillator from power-down and power-save, the running crystal " +
                 "in standby), so the 60 µs stand out")]
    public void BodsActsInTheModesOfItsColumn(int lowFuse, int smcr, bool slower)
    {
        var plain = WakeLatency((byte)lowFuse, 0xFD, (byte)smcr, false);
        var withBods = WakeLatency((byte)lowFuse, 0xFD, (byte)smcr, true);
        Assert.Multiple(() =>
        {
            Assert.That(plain, Is.LessThan(20), "BOD on: 6 CK or no start-up");
            if (slower) Assert.That(withBods, Is.InRange(900, 1100), "BOD disabled in the sleep: about 60 µs");
            else Assert.That(withBods, Is.EqualTo(plain), "no BOD disable in this mode");
        });
    }

    [Test(Description = "10.2: \"When the Brown-out Detector (BOD) is enabled by BODLEVEL fuses ... it is possible to disable the BOD by " +
                        "software\": with BODLEVEL 111 (extended fuse 0xFF) the BOD is off already and BODS does not lengthen the wake-up " +
                        "from power-down")]
    public void BodsWithoutTheBod_ChangesNothing()
    {
        Assert.That(WakeLatency(0xE2, 0xFF, 0x05, true), Is.EqualTo(WakeLatency(0xE2, 0xFF, 0x05, false)));
    }

    // CPU cycles of an atomic EEPROM write with OSCCAL at the given value, and the CPU clock during it
    static (long Cycles, uint Frequency) EepromWrite(byte? osccal)
    {
        var uno = new ArduinoUnoSimulation();
        var set = osccal is { } v ? $"ldi r16, 0x{v:X2}\nsts 0x66, r16\n" : "";
        uno.WithAsm(set + @"
            ldi r16, 0
            out 0x21, r16
            out 0x20, r16
            sbi 0x1f, 2
            sbi 0x1f, 1
loop:       rjmp loop");
        uno.RunUntil(s => (s.Data[0x3f] & 0x02) != 0, 100);
        var started = uno.Cpu.Cycles;
        uno.RunUntil(s => (s.Data[0x3f] & 0x02) == 0, 400_000);
        return ((long)(uno.Cpu.Cycles - started), uno.Clock!.Frequency);
    }

    [Test(Description = "8.6.3: \"The calibrated Oscillator is used to time the EEPROM accesses\"; 9.12.1 OSCCAL: \"Note that this oscillator " +
                        "is used to time EEPROM and Flash write accesses, and these write times will be affected accordingly\". On the Uno's " +
                        "16 MHz crystal (low fuse 0xFF) OSCCAL = 0x00 slows the RC oscillator: the write lasts longer in CPU cycles, OSCCAL = " +
                        "0xFF makes it shorter, and the CPU clock stays where it is")]
    public void Osccal_MovesTheEepromWriteTime_OnTheCrystal()
    {
        var (nominal, f0) = EepromWrite(null);
        var (slow, f1) = EepromWrite(0x00);
        var (fast, f2) = EepromWrite(0xFF);
        Assert.Multiple(() =>
        {
            Assert.That(nominal, Is.EqualTo(54_400).Within(4), "3.4 ms at the calibration value");
            Assert.That(slow, Is.GreaterThan(nominal + 10_000), "OSCCAL 0x00: slower oscillator, longer write");
            Assert.That(fast, Is.LessThan(nominal - 10_000), "OSCCAL 0xFF: faster oscillator, shorter write");
            Assert.That(new[] { f0, f1, f2 }, Is.All.EqualTo(16_000_000u), "the crystal clock");
        });
    }
    [Test(Description = "9.12.1 OSCCAL: \"The application software can write this register to change the oscillator frequency\"; 9.6: the " +
                        "calibrated RC oscillator as the system clock (low fuse 0xE2). OSCCAL written by STS, whose write is in its second " +
                        "cycle: by the rule the new frequency counts from the landing, so both cycles of the STS keep 62.5 ns and the two " +
                        "NOPs after it take the period of OSCCAL = 0x00, and the CPU clock has moved")]
    public void Osccal_MovesTheRcClockFromTheLandingOfSts()
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = 0xE2;
        uno.WithAsm("ldi r16, 0\nsts 0x66, r16\nnop\nnop\nbreak");
        uno.RunInstructions(1);
        double before = uno.Clock!.TimeNanos;
        uno.RunInstructions(3);
        var slow = 1e9 / uno.Clock.Frequency;
        Assert.Multiple(() =>
        {
            Assert.That(uno.Clock.Frequency, Is.LessThan(12_000_000u), "OSCCAL 0x00 slows the RC oscillator");
            Assert.That(uno.Clock.TimeNanos - before, Is.EqualTo(2 * 62.5 + 2 * slow).Within(2));
        });
    }
    [Test(Description = "9.12.1 OSCCAL: \"The two frequency ranges are overlapping, in other words a setting of OSCCAL = 0x7F gives a higher " +
                        "frequency than OSCCAL = 0x80\"; \"A setting of 0x00 gives the lowest frequency in that range, and a setting of 0x7F " +
                        "gives the highest\": on the Uno with the calibrated RC oscillator selected (low fuse 0xE2)")]
    public void Osccal_RangesOverlap()
    {
        uint At(byte osccal)
        {
            var uno = new ArduinoUnoSimulation();
            uno.SelfProgramming.LowFuse = 0xE2;
            uno.WithAsm($"ldi r16, 0x{osccal:X2}\nsts 0x66, r16\nnop\nbreak");
            uno.RunToBreak();
            return uno.Clock!.Frequency;
        }
        Assert.Multiple(() =>
        {
            Assert.That(At(0x7F), Is.GreaterThan(At(0x80)), "0x7F above 0x80");
            Assert.That(At(0x00), Is.LessThan(At(0x7F)), "low range: 0x00 lowest, 0x7F highest");
            Assert.That(At(0x80), Is.LessThan(At(0xFF)), "high range: 0x80 lowest, 0xFF highest");
        });
    }
}
