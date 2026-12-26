using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The digital input of the USI's pins against DIDR0, USISIE, the sleep clamp, PRUSI and reset, on the presets.
/// ATtiny24/44/84 Table 10-4, PA6: "DIEOE = USISIE + (PCINT6 • PCIE0) + ADC6D", "DIEOV = USISIE + PCINT7 • PCIE0" (PCINT7 a
/// misprint of the PA6 column); Table 10-5, PA4: "DIEOV = USISIE + (PCINT4 • PCIE0)". ATtiny25/45/85 Table 10-5, PB0:
/// "DIEOE = PCINT0 • PCIE + AIN0D + USISIE", DIEOV printed "AIN0D" and read with the bar it needs.
/// </summary>
[TestFixture]
public class Audit4UsiPinInputEnableTests
{
    const int USICR = 0x2D, USISR = 0x2E, PRR85 = 0x40;   // ATtiny85 PRR, I/O 0x20
    const int USISIF = 0x80;

    [Test(Description = "ATtiny84 Table 10-4 PA6, DIEOV = USISIE + ...: with ADC6D and USISIE set in two-wire mode, PINA6 reads the pin and a start condition on PA6 sets USISIF")]
    public void Attiny84_UsisieKeepsSdaAgainstAdc6d()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.PortA.SetPinValue(4, true);
        tiny.PortA.SetPinValue(6, true);
        tiny.Cpu.WriteData(0x21, 0x40);           // DIDR0: ADC6D
        tiny.Cpu.WriteData(USICR, 0xA0);          // USISIE, USIWM = 10
        tiny.Cpu.WriteData(USISR, 0xE0);          // the USCK edges of output disable mode set USISIF
        tiny.RunCycles(2);
        Assert.That(tiny.Data[0x39] & 0x40, Is.EqualTo(0x40), "PINA6 reads the pin");
        tiny.PortA.SetPinValue(6, false);         // SDA falls while SCL is high
        tiny.RunCycles(2);
        Assert.That(tiny.Data[USISR] & USISIF, Is.EqualTo(USISIF));
    }

    [Test(Description = "ATtiny84 DIDR0: \"The corresponding PIN Register bit will always read as zero when this bit is set\": ADC6D set and USISIE clear, PINA6 reads 0 and a start condition sets nothing")]
    public void Attiny84_Adc6dWithoutUsisieDisablesSda()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.PortA.SetPinValue(4, true);
        tiny.PortA.SetPinValue(6, true);
        tiny.Cpu.WriteData(0x21, 0x40);
        tiny.Cpu.WriteData(USICR, 0x20);
        tiny.Cpu.WriteData(USISR, 0xE0);
        tiny.RunCycles(2);
        Assert.That(tiny.Data[0x39] & 0x40, Is.Zero, "PINA6");
        tiny.PortA.SetPinValue(6, false);
        tiny.RunCycles(2);
        Assert.That(tiny.Data[USISR] & USISIF, Is.Zero);
    }

    [Test(Description = "ATtiny85 Table 10-5 PB0, DIEOE = PCINT0 • PCIE + AIN0D + USISIE: with AIN0D and USISIE set in two-wire mode, PINB0 reads the pin and a start condition sets USISIF")]
    public void Attiny85_UsisieKeepsSdaAgainstAin0d()
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(2, true);
        tiny.PortB.SetPinValue(0, true);
        tiny.Cpu.WriteData(0x34, 0x01);           // DIDR0: AIN0D
        tiny.Cpu.WriteData(USICR, 0xA0);
        tiny.Cpu.WriteData(USISR, 0xE0);
        tiny.RunCycles(2);
        Assert.That(tiny.Data[0x36] & 0x01, Is.EqualTo(0x01), "PINB0 reads the pin");
        tiny.PortB.SetPinValue(0, false);
        tiny.RunCycles(2);
        Assert.That(tiny.Data[USISR] & USISIF, Is.EqualTo(USISIF));
    }

    // MCUCR on the ATtiny84: SE = 0x20, SM1:0 in bits 4:3; 0x38 standby, 0x30 power-down
    [TestCase("0x38", Description = "ATtiny84 10.2.5 / Table 10-5 PA4 and Table 10-4 PA6: standby clamps SDA and SCL while USISIE is clear: a start condition sets no USISIF")]
    [TestCase("0x30", Description = "ATtiny84: power-down clamps SDA and SCL while USISIE is clear: a start condition sets no USISIF")]
    public void Attiny84_DeepSleepClampsTheUsiPinsWithoutUsisie(string mcucr)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.PortA.SetPinValue(6, true);
        tiny.PortA.SetPinValue(4, true);
        tiny.WithAsm(@"
            ldi r16, 0x20
            out 0x0D, r16
            ldi r16, 0xE0
            out 0x0E, r16
            ldi r16, " + mcucr + @"
            out 0x35, r16
            sleep
        loop:
            rjmp loop
        ");
        tiny.RunCycles(200);
        Assert.That(tiny.Cpu.IsSleeping, Is.True);
        tiny.PortA.SetPinValue(6, false);
        tiny.RunCycles(50);
        Assert.That(tiny.Data[USISR] & USISIF, Is.Zero);
    }

    [Test(Description = "ATtiny85 7.5.2 PRUSI: \"shuts down the USI by stopping the clock to the module\" and 7.3 \"the current state of the peripheral is frozen\": a start condition sets no USISIF, and one after PRUSI is cleared does")]
    public void Attiny85_PrusiFreezesTheStartDetector()
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(2, true);
        tiny.PortB.SetPinValue(0, true);
        tiny.Cpu.WriteData(USICR, 0x20);
        tiny.Cpu.WriteData(USISR, 0xE0);
        tiny.Cpu.WriteData(PRR85, 0x02);
        tiny.PortB.SetPinValue(0, false);
        tiny.RunCycles(2);
        Assert.That(tiny.Data[USISR] & USISIF, Is.Zero, "frozen");
        tiny.PortB.SetPinValue(0, true);
        tiny.Cpu.WriteData(PRR85, 0x00);
        tiny.PortB.SetPinValue(0, false);
        tiny.RunCycles(2);
        Assert.That(tiny.Data[USISR] & USISIF, Is.EqualTo(USISIF), "running again");
    }

    [Test(Description = "ATtiny85 15.5.3 USISIF and Table 10-5 PB2 DDOV = (USI_SCL_HOLD + not PORTB2) • DDB2: SCL held low after a start condition is released by a reset (USICR and DDRB read zero)")]
    public void Attiny85_ResetReleasesTheStartHold()
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(0, true);
        tiny.Cpu.WriteData(0x38, 0x05);           // PORTB0, PORTB2
        tiny.Cpu.WriteData(0x37, 0x05);           // DDRB0, DDRB2
        tiny.Cpu.WriteData(USICR, 0x20);
        tiny.Cpu.WriteData(0x2F, 0xFF);           // the latch releases SDA
        tiny.PortB.SetPinValue(0, false);         // start: SDA falls, SCL released high
        tiny.RunCycles(2);
        Assert.That(tiny.Data[USISR] & USISIF, Is.EqualTo(USISIF));
        tiny.PortB.SetPinValue(2, false);         // the master pulls SCL low: the hold takes it
        tiny.PortB.ReleasePin(2);
        tiny.RunCycles(2);
        Assert.That(tiny.PortB.GetPinState(2), Is.EqualTo(AVR8Sharp.Core.Peripherals.PinState.Low), "held");
        tiny.Reset();
        Assert.That(tiny.PortB.GetPinState(2), Is.Not.EqualTo(AVR8Sharp.Core.Peripherals.PinState.Low), "released by the reset");
    }
}
