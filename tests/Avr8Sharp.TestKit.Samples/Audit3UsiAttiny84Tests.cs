using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 datasheet (8006K), chapter 14 "USI - Universal Serial Interface" and Tables 10-4 and 10-5, on the
/// <see cref="ATtinyX4Simulation"/> preset: DI/SDA on PA6, DO on PA5, USCK/SCL on PA4.
/// </summary>
[TestFixture]
public class Audit3UsiAttiny84Tests
{
    const int USICR = 0x2D, USISR = 0x2E, USIDR = 0x2F, USIBR = 0x30;
    const int DDRA = 0x3A, PORTA = 0x3B, PRR = 0x20;
    const int USISIF = 0x80, USIOIF = 0x40;
    const int USIWM1 = 0x20, USIWM0 = 0x10, USICS1 = 0x08, USICLK = 0x02, USITC = 0x01;
    const byte SDA = 6, DO = 5, SCL = 4;

    static int Counter(ATtinyX4Simulation tiny) => tiny.Data[USISR] & 0x0F;

    [Test(Description = "14.5.1-14.5.4 and the Register Summary (USIBR 0x10, USIDR 0x0F, USISR 0x0E, USICR 0x0D): initial value 0 after a reset")]
    public void InitialValues()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.WriteData(USIDR, 0x40);
        cpu.WriteData(USISR, 0x0F);
        cpu.WriteData(USICR, USICLK);
        cpu.WriteData(USISR, 0x07);
        cpu.WriteData(USICR, 0xC0 | USIWM0 | USICS1);
        Assume.That(tiny.Data[USIBR], Is.EqualTo(0x80));
        Assume.That(tiny.Data[USISR], Is.EqualTo(USIOIF | 0x07));
        tiny.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USIDR], Is.Zero);
            Assert.That(tiny.Data[USIBR], Is.Zero);
            Assert.That(tiny.Data[USISR], Is.Zero);
            Assert.That(tiny.Data[USICR], Is.Zero);
        });
    }

    [Test(Description = "10.3.1 PA5 DO: \"Data output (DO) overrides PORTA5 value and it is driven to the port when the data direction bit DDA5 is set (one). However the PORTA5 bit still controls the pullup\"")]
    public void DoOnPa5()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.WriteData(USICR, USIWM0);
        cpu.WriteData(PORTA, 1 << DO);
        Assert.That(tiny.PortA.GetPinState(DO), Is.EqualTo(PinState.InputPullup));
        cpu.WriteData(DDRA, 1 << DO);
        Assert.That(tiny.PortA.GetPinState(DO), Is.EqualTo(PinState.Low), "USIDR bit 7 = 0 overrides PORTA5 = 1");
        cpu.WriteData(USIDR, 0x80);
        Assert.That(tiny.PortA.GetPinState(DO), Is.EqualTo(PinState.High));
    }

    [Test(Description = "Table 14-1 USIWM = 10 / Table 10-4 PA6 DDOV = (SDA low + PORTA6 low) • DDA6: SDA is pulled low by USIDR bit 7 or PORTA6, released otherwise, and not driven with DDA6 = 0")]
    public void SdaOnPa6IsOpenDrain()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.WriteData(PORTA, 1 << SDA);
        cpu.WriteData(USICR, USIWM1);
        Assert.That(tiny.PortA.GetPinState(SDA), Is.EqualTo(PinState.Input), "DDA6 = 0: not driven");
        cpu.WriteData(DDRA, 1 << SDA);
        Assert.That(tiny.PortA.GetPinState(SDA), Is.EqualTo(PinState.Low), "USIDR bit 7 = 0");
        cpu.WriteData(USIDR, 0x80);
        Assert.That(tiny.PortA.GetPinState(SDA), Is.EqualTo(PinState.Input), "released");
        cpu.WriteData(PORTA, 0);
        Assert.That(tiny.PortA.GetPinState(SDA), Is.EqualTo(PinState.Low), "PORTA6 = 0");
    }

    [Test(Description = "Table 10-5 PA4: DDOV = (USI_SCL_HOLD + PORTA4 low) • DDA4, PVOV = 0: SCL low by PORTA4 or the start detector hold, only with DDA4 set; clearing USISIF releases it")]
    public void SclOnPa4()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.WriteData(USIDR, 0xFF);
        cpu.WriteData(DDRA, 1 << SCL);
        cpu.WriteData(USICR, USIWM1);
        Assert.That(tiny.PortA.GetPinState(SCL), Is.EqualTo(PinState.Low), "PORTA4 = 0");
        cpu.WriteData(PORTA, 1 << SCL);
        Assert.That(tiny.PortA.GetPinState(SCL), Is.EqualTo(PinState.Input), "released");
        tiny.PortA.SetPinValue(SDA, true);
        tiny.PortA.SetPinValue(SDA, false);      // start
        Assert.That(tiny.Data[USISR] & USISIF, Is.EqualTo(USISIF));
        cpu.WriteData(PORTA, 0);
        cpu.WriteData(PORTA, 1 << SCL);
        Assert.That(tiny.PortA.GetPinState(SCL), Is.EqualTo(PinState.Low), "held after SCL fell");
        cpu.WriteData(DDRA, 0);
        Assert.That(tiny.PortA.GetPinState(SCL), Is.EqualTo(PinState.Input), "no hold without DDA4");
        cpu.WriteData(DDRA, 1 << SCL);
        cpu.WriteData(USISR, USISIF);
        Assert.That(tiny.PortA.GetPinState(SCL), Is.EqualTo(PinState.Input));
    }

    [TestCase(USIWM1, Description = "Table 14-1 USIWM = 10: \"Pull-ups on the SDA and SCL port pin are disabled in Two-wire mode\" (Tables 10-4 and 10-5 give PUOE = 0 for PA6 and PA4: the register description wins)")]
    [TestCase(USIWM1 | USIWM0, Description = "Table 14-1 USIWM = 11: the same as 10 for the pull-ups")]
    public void TwoWireDisablesThePullUps(int mode)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.WriteData(PORTA, (1 << SDA) | (1 << SCL));
        Assume.That(tiny.PortA.GetPinState(SDA), Is.EqualTo(PinState.InputPullup));
        cpu.WriteData(USICR, (byte)mode);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.PortA.GetPinState(SDA), Is.EqualTo(PinState.Input));
            Assert.That(tiny.PortA.GetPinState(SCL), Is.EqualTo(PinState.Input));
        });
    }

    [Test(Description = "14.5.4 USITC: \"Writing a one to this bit location toggles the USCK/SCL value either from 0 to 1, or from 1 to 0\" (PTOE = USI_PTOE on PA4), whatever DDA4 is")]
    public void UsitcTogglesPorta4()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.WriteData(USICR, USIWM0 | USITC);
        Assert.That(tiny.Data[PORTA], Is.EqualTo(1 << SCL));
        cpu.WriteData(USICR, USIWM0 | USITC);
        Assert.That(tiny.Data[PORTA], Is.Zero);
    }

    [Test(Description = "Table 14-2 row 1 0 1 on PA4: USITC with USICS1 and USICLK clocks the 4-bit counter, and 16 strobes overflow it (14.3.2 master example, with r17 as printed)")]
    public void SpiMasterExample()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.PortA.SetPinValue(SDA, true);
        tiny.WithAsm(@"
            ldi r17, 0x30
            out 0x1A, r17          ; DDRA: DO and USCK
            ldi r16, 0xA5
            out 0x0F, r16
            ldi r16, 0x40
            out 0x0E, r16
            ldi r17, 0x1B
        lp:
            out 0x0D, r17
            in r16, 0x0E
            sbrs r16, 6
            rjmp lp
            in r20, 0x0F
        done:
            rjmp done
        ");
        tiny.RunCycles(300);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[20], Is.EqualTo(0xFF));
            Assert.That(tiny.Data[PORTA] & (1 << SCL), Is.Zero);
        });
    }

    [Test(Description = "Table 14-2 row 0 1 X on the preset: each Timer/Counter0 Compare Match shifts USIDR and counts")]
    public void Timer0CompareMatchClocks()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.WithAsm(@"
            ldi r16, 0x01
            out 0x0F, r16          ; USIDR
            ldi r16, 0x04          ; USICS0
            out 0x0D, r16
            ldi r16, 9
            out 0x36, r16          ; OCR0A
            ldi r16, 2
            out 0x30, r16          ; TCCR0A: CTC
            ldi r16, 1
            out 0x33, r16          ; TCCR0B: clk/1
        loop:
            rjmp loop
        ");
        tiny.RunCycles(55);
        var count = Counter(tiny);
        Assert.Multiple(() =>
        {
            Assert.That(count, Is.InRange(3, 6));
            Assert.That(tiny.Data[USIDR], Is.EqualTo(1 << count));
        });
    }

    [Test(Description = "Interrupt vectors: USI_OVF is vector 17 (word 0x0010)")]
    public void OverflowVectorIs0x0010()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.WithAsm(@"
            rjmp main
            .org 0x20
            inc r21
            ldi r17, 0x40
            out 0x0E, r17
            reti
        main:
            ldi r16, 0x0F
            out 0x0E, r16
            ldi r16, 0x40          ; USIOIE
            out 0x0D, r16
            sei
            ldi r16, 0x42          ; USIOIE | USICLK
            out 0x0D, r16
        loop:
            rjmp loop
        ");
        tiny.RunCycles(100);
        Assert.That(tiny.Data[21], Is.EqualTo(1));
    }

    static ATtinyX4Simulation Sleeper(string mcucr, string usicr)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.PortA.SetPinValue(SDA, true);
        tiny.PortA.SetPinValue(SCL, false);
        tiny.WithAsm(@"
            rjmp main
            .org 0x1E
            reti                   ; USI_STR
            reti                   ; USI_OVF
        main:
            ldi r16, " + usicr + @"
            out 0x0D, r16
            ldi r16, " + mcucr + @"
            out 0x35, r16
            sei
            sleep
            ldi r17, 1
        loop:
            rjmp loop
        ");
        tiny.RunCycles(300);
        return tiny;
    }

    [TestCase("0x20", Description = "14.1 \"In Two-wire Mode: Wake-up from All Sleep Modes, Including Power-down Mode\"; 14.5.3: idle")]
    [TestCase("0x28", Description = "14.5.3 USISIF: \"A start condition interrupt will wakeup the processor from all sleep modes\": ADC noise reduction")]
    [TestCase("0x30", Description = "14.3.5: \"The start condition detector works asynchronously and can therefore wake up the processor from power-down sleep mode\"")]
    [TestCase("0x38", Description = "14.5.3 USISIF: all sleep modes: standby")]
    public void StartConditionWakesFromEverySleepMode(string mcucr)
    {
        var tiny = Sleeper(mcucr, "0xA0");
        Assume.That(tiny.Cpu.IsSleeping, Is.True);
        tiny.PortA.SetPinValue(SCL, true);
        tiny.RunCycles(50);
        tiny.PortA.SetPinValue(SDA, false);
        tiny.RunCycles(20000);
        Assert.That(tiny.Data[17], Is.EqualTo(1));
    }

    [TestCase("0x20", true, Description = "14.5.3 USIOIF: \"A counter overflow interrupt will wakeup the processor from Idle sleep mode\"")]
    [TestCase("0x28", false, Description = "14.5.3 USIOIF / Table 7-1: the overflow does not wake the processor from ADC noise reduction")]
    public void OverflowWakesFromIdleOnly(string mcucr, bool wakes)
    {
        var tiny = Sleeper(mcucr, "0x58");    // USIOIE | USIWM0 | USICS1
        Assume.That(tiny.Cpu.IsSleeping, Is.True);
        for (var edge = 0; edge < 16; edge++)
        {
            tiny.PortA.SetPinValue(SCL, edge % 2 == 0);
            tiny.RunCycles(50);
        }

        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USISR] & USIOIF, Is.EqualTo(USIOIF), "the counter overflowed");
            Assert.That(tiny.Data[17], Is.EqualTo(wakes ? 1 : 0));
        });
    }

    [Test(Description = "7.5.2 PRR, PRUSI on the preset: \"Writing a logic one to this bit shuts down the USI by stopping the clock to the module\"")]
    public void PrusiStopsTheUsi()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        tiny.PortA.SetPinValue(SCL, false);
        tiny.PortA.SetPinValue(SDA, true);
        cpu.WriteData(USICR, USIWM0 | USICS1);
        cpu.WriteData(PRR, 0x02);
        tiny.PortA.SetPinValue(SCL, true);
        cpu.WriteData(USIDR, 0x55);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USIDR], Is.Zero);
            Assert.That(Counter(tiny), Is.Zero);
        });
    }
}
