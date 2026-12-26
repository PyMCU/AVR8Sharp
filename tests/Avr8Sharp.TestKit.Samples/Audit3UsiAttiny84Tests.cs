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
    const int USIPF = 0x20;
    const int USIWM1 = 0x20, USIWM0 = 0x10, USICS1 = 0x08, USICS0 = 0x04, USICLK = 0x02, USITC = 0x01;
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
        Assert.That(tiny.Data[USIBR], Is.EqualTo(0x80));
        Assert.That(tiny.Data[USISR], Is.EqualTo(USIOIF | 0x07));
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
        Assert.That(tiny.PortA.GetPinState(SDA), Is.EqualTo(PinState.InputPullup));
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
        Assert.That(tiny.Cpu.IsSleeping, Is.True);
        tiny.PortA.SetPinValue(SCL, true);
        tiny.RunCycles(50);
        tiny.PortA.SetPinValue(SDA, false);
        tiny.RunCycles(20000);
        Assert.That(tiny.Data[17], Is.EqualTo(1));
    }

    [TestCase("0x20", true, Description = "14.5.3 USIOIF: \"A counter overflow interrupt will wakeup the processor from Idle sleep mode\"")]
    [TestCase("0x28", false, Description = "14.5.3 USIOIF / Table 7-1: the overflow does not wake the processor from ADC noise reduction, where 7.1.2 \"halts clkI/O\" and 7.3 \"In all other sleep modes, the clock is already stopped\": the counter is frozen and does not overflow at all")]
    public void OverflowWakesFromIdleOnly(string mcucr, bool wakes)
    {
        var tiny = Sleeper(mcucr, "0x58");    // USIOIE | USIWM0 | USICS1
        Assert.That(tiny.Cpu.IsSleeping, Is.True);
        for (var edge = 0; edge < 16; edge++)
        {
            tiny.PortA.SetPinValue(SCL, edge % 2 == 0);
            tiny.RunCycles(50);
        }

        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USISR] & USIOIF, Is.EqualTo(wakes ? USIOIF : 0), wakes ? "the counter overflowed" : "the USI's clock stopped: nothing counted");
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

    [TestCase(0, Description = "14.3.1 Figure 14-3, external clock mode 0 (USICS0 = 0) on PA4/PA5/PA6: DI sampled at positive edges, DO changed at negative edges, MSB first; 16 edges overflow the counter, USIBR takes the byte")]
    [TestCase(1, Description = "14.3.1 Figure 14-3, external clock mode 1 (USICS0 = 1, inverted USCK): sampled at negative edges, output changed at positive edges")]
    public void ThreeWireTimingDiagram(int mode)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        var idle = mode == 1;
        tiny.PortA.SetPinValue(SCL, idle);
        cpu.WriteData(DDRA, 1 << DO);
        cpu.WriteData(USICR, (byte)(USIWM0 | USICS1 | (mode == 1 ? USICS0 : 0)));
        cpu.WriteData(USISR, USISIF | USIOIF);
        const byte sent = 0x96, received = 0xC3;
        cpu.WriteData(USIDR, sent);
        for (var bit = 7; bit >= 0; bit--)
        {
            var level = ((sent >> bit) & 1) != 0 ? PinState.High : PinState.Low;
            Assert.That(tiny.PortA.GetPinState(DO), Is.EqualTo(level), $"bit {bit} before C");
            tiny.PortA.SetPinValue(SDA, ((received >> bit) & 1) != 0);
            tiny.PortA.SetPinValue(SCL, !idle);
            Assert.That(tiny.PortA.GetPinState(DO), Is.EqualTo(level), $"bit {bit} held through C");
            tiny.PortA.SetPinValue(SCL, idle);
        }

        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USIDR], Is.EqualTo(received));
            Assert.That(tiny.Data[USISR] & USIOIF, Is.EqualTo(USIOIF));
            Assert.That(tiny.Data[USIBR], Is.EqualTo(received));
        });
    }

    [Test(Description = "Table 14-2 row 0 0 0 \"No Clock\", row 0 1 X (USICLK no strobe), row 0 0 1 (USICLK strobe shifts and counts), row 1 1 1 (negative edge shifts, USITC counts); 14.5.4 USICLK and USITC read as zero")]
    public void ClockSourceRows()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        tiny.PortA.SetPinValue(SCL, false);
        tiny.PortA.SetPinValue(SDA, true);
        cpu.WriteData(USIDR, 0x01);
        cpu.WriteData(USICR, USIWM0);
        tiny.PortA.SetPinValue(SCL, true);
        tiny.PortA.SetPinValue(SCL, false);
        Assert.That(tiny.Data[USIDR] | Counter(tiny), Is.EqualTo(0x01), "000: no clock");
        cpu.WriteData(USICR, USICS0 | USICLK);
        Assert.That(tiny.Data[USIDR] | Counter(tiny), Is.EqualTo(0x01), "01X: USICLK is no strobe");
        tiny.RunCycles(2);
        cpu.WriteData(USICR, USICLK);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USIDR], Is.EqualTo(0x03), "001: the strobe shifts DI in");
            Assert.That(Counter(tiny), Is.EqualTo(1));
            Assert.That(tiny.Data[USICR], Is.Zero, "USICLK reads as zero");
        });
        cpu.WriteData(USICR, USICS1 | USICS0 | USICLK);
        tiny.PortA.SetPinValue(SCL, true);
        Assert.That(tiny.Data[USIDR], Is.EqualTo(0x03), "111: no shift on the positive edge");
        tiny.PortA.SetPinValue(SCL, false);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USIDR], Is.EqualTo(0x07), "111: shift on the negative edge");
            Assert.That(Counter(tiny), Is.EqualTo(1), "111: pin edges do not count");
        });
        cpu.WriteData(USICR, USICS1 | USICS0 | USICLK | USITC);
        Assert.Multiple(() =>
        {
            Assert.That(Counter(tiny), Is.EqualTo(2), "111: USITC counts");
            Assert.That(tiny.Data[USICR], Is.EqualTo(USICS1 | USICS0), "USITC reads as zero");
        });
    }

    [Test(Description = "14.5.3 on PA4/PA6: USISIF set by a start condition in two-wire mode and by any USCK edge in three-wire mode, cleared only by writing a one; USIPF set by a stop in two-wire mode only and cleared by a one; 14.3.5 no start detector in three-wire mode")]
    public void StatusFlags()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        tiny.PortA.SetPinValue(SDA, true);
        cpu.WriteData(USICR, USIWM0);
        tiny.PortA.SetPinValue(SCL, true);
        Assert.That(tiny.Data[USISR] & USISIF, Is.EqualTo(USISIF), "three-wire: a USCK edge");
        cpu.WriteData(USISR, 0x00);
        Assert.That(tiny.Data[USISR] & USISIF, Is.EqualTo(USISIF), "a zero does not clear it");
        cpu.WriteData(USISR, USISIF);
        tiny.PortA.SetPinValue(SDA, false);
        tiny.PortA.SetPinValue(SDA, true);
        Assert.That(tiny.Data[USISR] & (USISIF | USIPF), Is.Zero, "three-wire: no start, no stop");
        cpu.WriteData(USICR, USIWM1);
        tiny.PortA.SetPinValue(SDA, false);
        Assert.That(tiny.Data[USISR] & USISIF, Is.EqualTo(USISIF), "two-wire: start");
        tiny.PortA.SetPinValue(SDA, true);
        Assert.That(tiny.Data[USISR] & USIPF, Is.EqualTo(USIPF), "two-wire: stop");
        cpu.WriteData(USISR, USIPF | USISIF);
        Assert.That(tiny.Data[USISR] & (USISIF | USIPF), Is.Zero);
    }

    [Test(Description = "14.5.3 USIDC: \"This bit is logical one when bit 7 in the USI Data Register differs from the physical pin value\" (PA6 in two-wire mode), read only")]
    public void Usidc()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.WriteData(USICR, USIWM1);
        cpu.WriteData(USIDR, 0x80);
        tiny.PortA.SetPinValue(SDA, false);
        Assert.That(cpu.ReadData(USISR) & 0x10, Is.EqualTo(0x10));
        tiny.PortA.SetPinValue(SDA, true);
        Assert.That(cpu.ReadData(USISR) & 0x10, Is.Zero);
    }

    [Test(Description = "Table 14-1 USIWM = 11: \"the SCL line is also held low when a counter overflow occurs, and until the Counter Overflow Flag (USIOIF) is cleared\" (counter set to 14, 14.3.4 step 5)")]
    public void OverflowHoldInMode11()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.WriteData(USIDR, 0xFF);
        cpu.WriteData(DDRA, 1 << SCL);
        cpu.WriteData(PORTA, 1 << SCL);
        cpu.WriteData(USICR, USIWM1 | USIWM0 | USICS1);
        cpu.WriteData(USISR, 0xFE);
        cpu.WriteData(PORTA, 0);
        cpu.WriteData(PORTA, 1 << SCL);
        Assert.That(tiny.PortA.GetPinState(SCL), Is.EqualTo(PinState.Low));
        cpu.WriteData(USISR, USIOIF);
        Assert.That(tiny.PortA.GetPinState(SCL), Is.EqualTo(PinState.Input));
    }

    [Test(Description = "14.5.4 USISIE: a pending start condition flag takes USI_STR (word 0x000F) as soon as USISIE is set; 14.4.4 the counter at F makes one USCK edge an external interrupt on USI_OVF")]
    public void PendingStartAndEdgeTriggeredInterrupt()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.PortA.SetPinValue(SCL, false);
        tiny.WithAsm(@"
            rjmp main
            .org 0x1E
            rjmp str
            inc r22                ; USI_OVF
            ldi r17, 0x40
            out 0x0E, r17
            reti
        str:
            inc r21
            ldi r17, 0x8F          ; clear USISIF, keep the counter at 15
            out 0x0E, r17
            ldi r17, 0x48          ; USIOIE | USICS1
            out 0x0D, r17
            reti
        main:
            ldi r16, 0x0F
            out 0x0E, r16          ; counter 15
            sei
        wait:
            sbis 0x0E, 7           ; USISIF from a host edge, output disable mode
            rjmp wait
            ldi r16, 0x80
            out 0x0D, r16
        loop:
            rjmp loop
        ");
        tiny.RunCycles(50);
        tiny.PortA.SetPinValue(SCL, true);    // USISIF, and the counter clock is still off
        tiny.RunCycles(50);
        Assert.That(tiny.Data[21], Is.EqualTo(1), "the start vector after the enable");
        Assert.That(tiny.Data[22], Is.Zero);
        tiny.PortA.SetPinValue(SCL, false);   // the counter at F overflows on one edge
        tiny.RunCycles(50);
        Assert.That(tiny.Data[22], Is.EqualTo(1));
    }

    [Test(Description = "14.5.4 USIOIE: \"If there is a pending interrupt and USIOIE and the Global Interrupt Enable Flag are set to one the interrupt will be executed immediately\"")]
    public void PendingOverflowTakesTheVectorWhenEnabled()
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
            ldi r16, 0x02          ; USICLK: overflow, USIOIF pending
            out 0x0D, r16
            sei
            nop
            nop
            mov r22, r21           ; 0: not yet enabled
            ldi r16, 0x40
            out 0x0D, r16
            nop
            mov r23, r21
        loop:
            rjmp loop
        ");
        tiny.RunCycles(100);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[22], Is.Zero);
            Assert.That(tiny.Data[23], Is.EqualTo(1));
        });
    }
}
