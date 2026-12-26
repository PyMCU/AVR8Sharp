using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 Table 10-5, PB0 and PB2: "DIEOE = PCINTn • PCIE + (AIN0D or ADC1D) + USISIE" (ATtiny24/44/84 Tables 10-4
/// and 10-5 the same for PA6 and PA4), and 10.2.5: "The signal denoted SLEEP in the figure, is set by the MCU Sleep
/// Controller in Power-down mode ... SLEEP is also overridden by various other alternate functions": in power-down the
/// USI's pins keep their input only while USISIE (or their pin change interrupt) is set.
/// </summary>
[TestFixture]
public class UsiSleepClampTests
{
    // USICR = 0x20 (two-wire) or 0xA0 (two-wire, USISIE); MCUCR = SE | SM1, power-down
    static ATtiny85Simulation Sleeper(string usicr, string extra = "")
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(@"
            rjmp main
            .org 0x04
            reti            ; PCINT0
            .org 0x18
            reti            ; WDT
            reti            ; USI_START: USISIF left set
        main:
            ldi r16, 0xF0
            out 0x0E, r16
            ldi r16, " + usicr + @"
            out 0x0D, r16
" + extra + @"
            ldi r16, 0x30
            out 0x35, r16
            sei
            sleep
            ldi r17, 1
        loop:
            rjmp loop
        ");
        tiny.PortB.SetPinValue(0, true);
        tiny.PortB.SetPinValue(2, true);
        tiny.RunMilliseconds(1);
        return tiny;
    }

    [Test(Description = "USISIE set: a start condition in power-down sets USISIF and wakes the chip")]
    public void UsisieKeepsTheInputs()
    {
        var tiny = Sleeper("0xA0");
        Assume.That(tiny.Cpu.IsSleeping, Is.True);
        tiny.PortB.SetPinValue(0, false);   // SDA falls while SCL is high
        tiny.RunMilliseconds(0.1);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Cpu.Mmio.Data[17], Is.EqualTo(1), "woken");
            Assert.That(tiny.Cpu.Mmio.Data[0x2E] & 0x80, Is.EqualTo(0x80), "USISIF");
        });
    }

    [Test(Description = "USISIE clear and no pin change interrupt: the pins are clamped, and a start condition in power-down sets nothing")]
    public void WithoutUsisieTheInputsAreClamped()
    {
        var tiny = Sleeper("0x20");
        Assume.That(tiny.Cpu.IsSleeping, Is.True);
        tiny.PortB.SetPinValue(0, false);
        tiny.RunMilliseconds(0.1);
        tiny.PortB.SetPinValue(0, true);    // and a stop condition
        tiny.RunMilliseconds(0.1);
        Assert.That(tiny.Cpu.Mmio.Data[0x2E] & 0xA0, Is.Zero, "neither USISIF nor USIPF");
    }

    [Test(Description = "USISIE clear but PCINT0 enabled with PCIE: DIEOE = PCINT0 • PCIE keeps SDA's input, and SCL's is kept by PCINT2")]
    public void APinChangeInterruptKeepsTheInputs()
    {
        // PCMSK = PCINT0 | PCINT2, GIMSK = PCIE; the pin change vector is a RETI
        var tiny = Sleeper("0x20", "ldi r16, 0x05\n out 0x15, r16\n ldi r16, 0x20\n out 0x3B, r16");
        Assume.That(tiny.Cpu.IsSleeping, Is.True);
        tiny.PortB.SetPinValue(0, false);
        tiny.RunMilliseconds(0.1);
        Assert.That(tiny.Cpu.Mmio.Data[0x2E] & 0x80, Is.EqualTo(0x80), "the detector heard the start condition");
    }

    [Test(Description = "The clamp coming off at the wake-up is both lines rising together: no start condition (SDA does not fall)")]
    public void TheReleaseOfTheClampIsNoStartCondition()
    {
        // The watchdog interrupt wakes the chip
        var tiny = Sleeper("0x20", "ldi r16, 0x40\n out 0x21, r16");    // WDTCR: WDIE
        tiny.RunMilliseconds(20);
        Assert.That(tiny.Cpu.Mmio.Data[0x2E] & 0x80, Is.Zero);
    }
}
