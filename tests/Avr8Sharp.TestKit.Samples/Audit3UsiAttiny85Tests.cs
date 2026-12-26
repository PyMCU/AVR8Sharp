using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 datasheet (2586Q), chapter 15 "USI - Universal Serial Interface" and Table 10-5, on the
/// <see cref="ATtiny85Simulation"/> preset: the statements no earlier test pinned.
/// </summary>
[TestFixture]
public class Audit3UsiAttiny85Tests
{
    const int USICR = 0x2D, USISR = 0x2E, USIDR = 0x2F, USIBR = 0x30;
    const int DDRB = 0x37, PORTB = 0x38, PRR = 0x40;
    const int USISIF = 0x80, USIOIF = 0x40, USIPF = 0x20;
    const int USISIE = 0x80, USIOIE = 0x40, USIWM1 = 0x20, USIWM0 = 0x10, USICS1 = 0x08, USICS0 = 0x04, USICLK = 0x02, USITC = 0x01;
    const byte DI = 0, DO = 1, USCK = 2;

    static int Counter(ATtiny85Simulation tiny) => tiny.Data[USISR] & 0x0F;

    [TestCase(0, Description = "15.3.1 Figure 15-3, external clock mode 0 (USICS0 = 0): DI is sampled at positive edges and DO changes at negative edges, one bit per USCK cycle, MSB first; 16 edges overflow the counter and USIBR takes the byte")]
    [TestCase(1, Description = "15.3.1 Figure 15-3, external clock mode 1 (USICS0 = 1, USCK idle high as the inverted trace): data is sampled at negative edges and the output changes at positive edges")]
    public void ThreeWireTimingDiagram(int mode)
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        var idle = mode == 1;
        tiny.PortB.SetPinValue(USCK, idle);
        cpu.WriteData(DDRB, 1 << DO);
        cpu.WriteData(USICR, (byte)(USIWM0 | USICS1 | (mode == 1 ? USICS0 : 0)));
        cpu.WriteData(USISR, USISIF | USIOIF);   // the counter at zero, the flag of the USCK set-up edge cleared
        const byte sent = 0xA5, received = 0x3C;
        cpu.WriteData(USIDR, sent);
        for (var bit = 7; bit >= 0; bit--)
        {
            var expectedOut = ((sent >> bit) & 1) != 0;
            Assert.That(tiny.PortB.GetPinState(DO), Is.EqualTo(expectedOut ? PinState.High : PinState.Low), $"DO shows bit {bit} before C");
            tiny.PortB.SetPinValue(DI, ((received >> bit) & 1) != 0);
            tiny.PortB.SetPinValue(USCK, !idle);  // C: the sampling edge
            Assert.That(tiny.PortB.GetPinState(DO), Is.EqualTo(expectedOut ? PinState.High : PinState.Low), $"the latch holds bit {bit} through C");
            tiny.PortB.SetPinValue(USCK, idle);   // D: the output changes
        }

        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USIDR], Is.EqualTo(received));
            Assert.That(tiny.Data[USISR] & USIOIF, Is.EqualTo(USIOIF), "16 edges overflow the counter");
            Assert.That(Counter(tiny), Is.Zero);
            Assert.That(tiny.Data[USIBR], Is.EqualTo(received), "USIBR takes USIDR when the transfer completes");
        });
    }

    [TestCase(false, Description = "15.3.2 SPI master example (with r17 for USICR, as 14.3.2 of the ATtiny24/44/84 prints it), DI held low: the received byte is 0")]
    [TestCase(true, Description = "15.3.2 SPI master example, DI held high: the received byte is 0xFF; the loop ran 16 USITC toggles and USCK ends low")]
    public void SpiMasterExample(bool di)
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(DI, di);
        tiny.WithAsm(@"
            ldi r17, 0x06
            out 0x17, r17          ; DDRB: DO and USCK outputs
            ldi r16, 0x5F
            out 0x3D, r16          ; SPL: RAMEND
            ldi r16, 0x02
            out 0x3E, r16
            ldi r16, 0xA5
            rcall SPITransfer
            mov r20, r16
        done:
            rjmp done
        SPITransfer:
            out 0x0F, r16          ; USIDR
            ldi r16, 0x40
            out 0x0E, r16          ; USISR: USIOIF, counter 0
            ldi r17, 0x1B          ; USIWM0 | USICS1 | USICLK | USITC
        SPITransfer_loop:
            out 0x0D, r17          ; r17 as the ATtiny84's copy has it: the ATtiny85's r16 is overwritten by IN
            in r16, 0x0E
            sbrs r16, 6
            rjmp SPITransfer_loop
            in r16, 0x0F
            ret
        ");
        tiny.RunCycles(400);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[20], Is.EqualTo(di ? 0xFF : 0x00));
            Assert.That(tiny.Data[PORTB] & (1 << USCK), Is.Zero, "an even number of toggles");
            Assert.That(tiny.Data[USISR] & USIOIF, Is.EqualTo(USIOIF));
        });
    }

    [TestCase(false), TestCase(true)]
    [Description("15.3.2 SPI master with maximum speed (fSCK = fCK/2): sixteen OUTs alternating USITC and USITC | USICLK shift eight bits")]
    public void SpiMasterFastExample(bool di)
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(DI, di);
        var outs = string.Concat(Enumerable.Repeat("out 0x0D, r16\n out 0x0D, r17\n", 8));
        tiny.WithAsm(@"
            ldi r18, 0x06
            out 0x17, r18
            ldi r16, 0xA5
            out 0x0F, r16
            ldi r16, 0x11          ; USIWM0 | USITC
            ldi r17, 0x13          ; USIWM0 | USITC | USICLK
            " + outs + @"
            in r20, 0x0F
        done:
            rjmp done
        ");
        tiny.RunCycles(200);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[20], Is.EqualTo(di ? 0xFF : 0x00));
            Assert.That(Counter(tiny), Is.EqualTo(8), "eight USICLK strobes");
            Assert.That(tiny.Data[PORTB] & (1 << USCK), Is.Zero);
        });
    }

    [Test(Description = "15.3.3 SPI slave example: three-wire mode, positive edge clock; a master clocking 8 USCK pulses exchanges the bytes, DO shows MSB first and the loop ends on USIOIF")]
    public void SpiSlaveExample()
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(USCK, false);
        tiny.WithAsm(@"
            ldi r16, 0x18          ; USIWM0 | USICS1
            out 0x0D, r16
            ldi r16, 0x02
            out 0x17, r16          ; DDRB: DO
            ldi r16, 0xA5
            out 0x0F, r16
            ldi r16, 0x40
            out 0x0E, r16
        loop:
            in r16, 0x0E
            sbrs r16, 6
            rjmp loop
            in r16, 0x0F
            mov r20, r16
        done:
            rjmp done
        ");
        tiny.RunCycles(100);
        const byte master = 0x5C;
        var seen = 0;
        for (var bit = 7; bit >= 0; bit--)
        {
            tiny.PortB.SetPinValue(DI, ((master >> bit) & 1) != 0);
            tiny.RunCycles(10);
            seen = (seen << 1) | (tiny.PortB.GetPinState(DO) == PinState.High ? 1 : 0);
            tiny.PortB.SetPinValue(USCK, true);
            tiny.RunCycles(10);
            tiny.PortB.SetPinValue(USCK, false);
            tiny.RunCycles(10);
        }

        tiny.RunCycles(50);
        Assert.Multiple(() =>
        {
            Assert.That(seen, Is.EqualTo(0xA5), "the slave's byte on DO");
            Assert.That(tiny.Data[20], Is.EqualTo(master), "the master's byte in r16");
        });
    }

    [Test(Description = "15.5.1 / Table 10-5 PB1 / 10.3.1 DO: \"Three-wire mode Data output overrides PORTB1 value and it is driven to the port when data direction bit DDB1 is set (one). PORTB1 still enables the pull-up, if the direction is input and PORTB1 is set (one).\"")]
    public void DoNeedsDdb1AndPortb1KeepsThePullUp()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        cpu.WriteData(USICR, USIWM0);
        cpu.WriteData(PORTB, 1 << DO);
        Assert.That(tiny.PortB.GetPinState(DO), Is.EqualTo(PinState.InputPullup), "input: PORTB1 enables the pull-up");
        cpu.WriteData(PORTB, 0);
        Assert.That(tiny.PortB.GetPinState(DO), Is.EqualTo(PinState.Input), "input, PORTB1 = 0: no pull-up, USIDR not driven");
        cpu.WriteData(PORTB, 1 << DO);
        cpu.WriteData(DDRB, 1 << DO);
        Assert.That(tiny.PortB.GetPinState(DO), Is.EqualTo(PinState.Low), "output: USIDR bit 7 (0) overrides PORTB1 (1)");
    }

    [Test(Description = "Table 15-1, USIWM = 01: \"The Data Input (DI) and Serial Clock (USCK) pins do not affect the normal port operation\": USCK as an output shows PORTB2")]
    public void ThreeWireLeavesUsckToThePort()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        cpu.WriteData(USICR, USIWM0);
        cpu.WriteData(DDRB, 1 << USCK);
        cpu.WriteData(PORTB, 1 << USCK);
        Assert.That(tiny.PortB.GetPinState(USCK), Is.EqualTo(PinState.High));
        cpu.WriteData(PORTB, 0);
        Assert.That(tiny.PortB.GetPinState(USCK), Is.EqualTo(PinState.Low));
    }

    [TestCase(0, Description = "Table 15-1, USIWM = 00: \"Outputs, clock hold, and start detector disabled. Port pins operates as normal\"; 15.3.5: \"The start condition detector is only enabled in two-wire mode\"")]
    [TestCase(USIWM0, Description = "15.3.5: \"The start condition detector is only enabled in two-wire mode\": in three-wire mode an SDA fall with SCL high sets no USISIF, a rise no USIPF (15.5.3 USIPF: \"When two-wire mode is selected\")")]
    public void NoStartOrStopDetectorOutsideTwoWireMode(int mode)
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        cpu.WriteData(DDRB, 1 << DO);
        cpu.WriteData(USICR, (byte)mode);
        cpu.WriteData(USIDR, 0x80);
        tiny.PortB.SetPinValue(DI, true);
        tiny.PortB.SetPinValue(USCK, true);
        cpu.WriteData(USISR, USISIF);              // the USCK edge's flag
        tiny.PortB.SetPinValue(DI, false);
        Assert.That(tiny.Data[USISR] & USISIF, Is.Zero, "no start condition");
        tiny.PortB.SetPinValue(DI, true);
        Assert.That(tiny.Data[USISR] & USIPF, Is.Zero, "no stop condition");
        if (mode == 0)
        {
            Assert.That(tiny.PortB.GetPinState(DO), Is.EqualTo(PinState.Low), "DO is PORTB1 (0), not USIDR bit 7");
        }
    }

    [Test(Description = "Table 15-1, USIWM = 10: \"The output drivers are enabled by setting the corresponding bit for SDA and SCL in the DDRB register\": with DDB0 = 0 a zero in USIDR bit 7 does not pull SDA")]
    public void TwoWireSdaNeedsDdb0()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        cpu.WriteData(USICR, USIWM1);
        cpu.WriteData(USIDR, 0x00);
        Assert.That(tiny.PortB.GetPinState(DI), Is.EqualTo(PinState.Input));
        cpu.WriteData(DDRB, 1 << DI);
        Assert.That(tiny.PortB.GetPinState(DI), Is.EqualTo(PinState.Low));
    }

    [Test(Description = "Table 15-1, USIWM = 10: \"When the SCL pin output driver is enabled the SCL line will be forced low if the corresponding bit in the PORTB register is zero ... Otherwise the SCL line will not be driven\"")]
    public void TwoWireSclFollowsPortb2OpenDrain()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        cpu.WriteData(USICR, USIWM1);
        cpu.WriteData(DDRB, 1 << USCK);
        Assert.That(tiny.PortB.GetPinState(USCK), Is.EqualTo(PinState.Low), "PORTB2 = 0");
        cpu.WriteData(PORTB, 1 << USCK);
        Assert.That(tiny.PortB.GetPinState(USCK), Is.EqualTo(PinState.Input), "released, not driven high");
    }

    [Test(Description = "Table 15-1 / Table 10-5 PB2 DDOV = (USI_SCL_HOLD + PORTB2 low) • DDB2: \"The SCL line is held low when a start detector detects a start condition and the output is enabled\"")]
    public void StartHoldNeedsDdb2()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        cpu.WriteData(USIDR, 0xFF);
        cpu.WriteData(DDRB, 1 << USCK);
        cpu.WriteData(PORTB, 1 << USCK);
        cpu.WriteData(USICR, USIWM1);
        tiny.PortB.SetPinValue(DI, true);
        tiny.PortB.SetPinValue(DI, false);         // start
        cpu.WriteData(PORTB, 0);                   // SCL falls
        cpu.WriteData(PORTB, 1 << USCK);
        Assert.That(tiny.PortB.GetPinState(USCK), Is.EqualTo(PinState.Low), "held");
        cpu.WriteData(DDRB, 0);
        Assert.That(tiny.PortB.GetPinState(USCK), Is.EqualTo(PinState.Input), "the hold needs the driver enabled");
        cpu.WriteData(DDRB, 1 << USCK);
        Assert.That(tiny.PortB.GetPinState(USCK), Is.EqualTo(PinState.Low), "still held until USISIF is cleared");
        cpu.WriteData(USISR, USISIF);
        Assert.That(tiny.PortB.GetPinState(USCK), Is.EqualTo(PinState.Input));
    }

    [Test(Description = "Table 15-2 row 0 0 0: \"No Clock\": USCK edges neither shift nor count, and a USITC toggle counts nothing")]
    public void Row000NoClock()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        tiny.PortB.SetPinValue(DI, true);
        cpu.WriteData(USICR, USIWM0);
        cpu.WriteData(USIDR, 0x01);
        tiny.PortB.SetPinValue(USCK, true);
        tiny.PortB.SetPinValue(USCK, false);
        cpu.WriteData(DDRB, 1 << USCK);
        cpu.WriteData(USICR, USIWM0 | USITC);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USIDR], Is.EqualTo(0x01));
            Assert.That(Counter(tiny), Is.Zero);
            Assert.That(tiny.Data[PORTB] & (1 << USCK), Is.EqualTo(1 << USCK), "USITC still toggles");
        });
    }

    [Test(Description = "Table 15-2 row 0 1 X: with Timer/Counter0 Compare Match selected USICLK is no strobe (15.5.4 USICLK: a strobe \"provided that the software clock strobe option has been selected by writing USICS[1:0] bits to zero\")")]
    public void Row01XUsiclkIsNoStrobe()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        cpu.WriteData(USIDR, 0x01);
        cpu.WriteData(USICR, USICS0 | USICLK);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USIDR], Is.EqualTo(0x01));
            Assert.That(Counter(tiny), Is.Zero);
        });
    }

    [Test(Description = "Table 15-2 row 0 1 X on the preset: each Timer/Counter0 Compare Match shifts USIDR and counts, with USICLK set as well")]
    public void Row01XTimer0CompareMatchClocks()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(@"
            ldi r16, 0x01
            out 0x0F, r16          ; USIDR
            ldi r16, 0x06          ; USICS0 | USICLK
            out 0x0D, r16
            ldi r16, 9
            out 0x29, r16          ; OCR0A
            ldi r16, 2
            out 0x2A, r16          ; TCCR0A: CTC
            ldi r16, 1
            out 0x33, r16          ; TCCR0B: clk/1
        loop:
            rjmp loop
        ");
        tiny.RunCycles(55);
        var count = Counter(tiny);
        Assert.Multiple(() =>
        {
            Assert.That(count, Is.InRange(3, 6), "a match every 10 cycles");
            Assert.That(tiny.Data[USIDR], Is.EqualTo(1 << count), "one shift per count");
        });
        tiny.RunCycles(200);
        Assert.That(tiny.Data[USISR] & USIOIF, Is.EqualTo(USIOIF));
    }

    [Test(Description = "Table 15-2 row 1 1 1: \"External, negative edge\" clocks USIDR and \"Software clock strobe (USITC)\" the counter")]
    public void Row111()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        tiny.PortB.SetPinValue(USCK, false);
        tiny.PortB.SetPinValue(DI, true);
        cpu.WriteData(USICR, USICS1 | USICS0 | USICLK);
        tiny.PortB.SetPinValue(USCK, true);
        Assert.That(tiny.Data[USIDR], Is.Zero, "no shift on the positive edge");
        tiny.PortB.SetPinValue(USCK, false);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USIDR], Is.EqualTo(0x01), "shift on the negative edge");
            Assert.That(Counter(tiny), Is.Zero, "the pin edges do not count");
        });
        cpu.WriteData(USICR, USICS1 | USICS0 | USICLK | USITC);
        Assert.That(Counter(tiny), Is.EqualTo(1), "the USITC strobe counts");
    }

    [Test(Description = "15.5.4 USITC: \"The bit will read as zero.\"")]
    public void UsitcReadsZero()
    {
        var tiny = new ATtiny85Simulation();
        tiny.Cpu.WriteData(USICR, USIWM0 | USITC);
        Assert.That(tiny.Cpu.ReadData(USICR), Is.EqualTo(USIWM0));
    }

    [Test(Description = "15.5.3 USIOIF: \"The flag will only be cleared if a one is written to the USIOIF bit\": a write of the counter with USIOIF zero leaves it")]
    public void UsioifSurvivesAWriteOfZero()
    {
        var tiny = new ATtiny85Simulation();
        tiny.Cpu.WriteData(USISR, 0x0F);
        tiny.Cpu.WriteData(USICR, USICLK);
        Assert.That(tiny.Data[USISR] & USIOIF, Is.EqualTo(USIOIF));
        tiny.Cpu.WriteData(USISR, 0x05);
        Assert.That(tiny.Data[USISR], Is.EqualTo(USIOIF | 0x05));
    }

    [Test(Description = "15.5.1-15.5.4: USIDR, USIBR, USISR and USICR have the initial value 0 (after a reset)")]
    public void InitialValues()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        cpu.WriteData(USIDR, 0x40);
        cpu.WriteData(USISR, 0x0F);
        cpu.WriteData(USICR, USICLK);           // overflow: USIBR = 0x80, USIOIF
        cpu.WriteData(USISR, 0x07);
        cpu.WriteData(USICR, USISIE | USIOIE | USIWM0 | USICS1);
        Assert.That(tiny.Data[USIBR], Is.EqualTo(0x80));
        tiny.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USIDR], Is.Zero);
            Assert.That(tiny.Data[USIBR], Is.Zero);
            Assert.That(tiny.Data[USISR], Is.Zero);
            Assert.That(tiny.Data[USICR], Is.Zero);
        });
    }

    [Test(Description = "15.4.4 Edge Triggered External Interrupt: \"By setting the counter to maximum value (F) it can function as an additional external interrupt ... selected by the USICS1 bit\": one USCK edge takes USI_OVF")]
    public void EdgeTriggeredExternalInterrupt()
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(USCK, false);
        tiny.WithAsm(@"
            rjmp main
            .org 0x1C              ; USI_OVF, vector 14
            inc r21
            ldi r17, 0x40
            out 0x0E, r17
            reti
        main:
            ldi r16, 0x0F
            out 0x0E, r16          ; USISR: counter 15
            ldi r16, 0x48          ; USIOIE | USICS1
            out 0x0D, r16
            sei
        loop:
            rjmp loop
        ");
        tiny.RunCycles(50);
        Assert.That(tiny.Data[21], Is.Zero);
        tiny.PortB.SetPinValue(USCK, true);
        tiny.RunCycles(50);
        Assert.That(tiny.Data[21], Is.EqualTo(1));
    }

    [TestCase("0x80", "0x1A", Description = "15.5.4 USISIE: \"If there is a pending interrupt and USISIE and the Global Interrupt Enable Flag are set to one the interrupt will be executed immediately\"")]
    [TestCase("0x40", "0x1C", Description = "15.5.4 USIOIE: \"If there is a pending interrupt and USIOIE and the Global Interrupt Enable Flag are set to one the interrupt will be executed immediately\"")]
    public void PendingFlagTakesTheVectorWhenEnabled(string enable, string vector)
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(USCK, false);
        tiny.WithAsm(@"
            rjmp main
            .org " + vector + @"
            inc r21
            ldi r17, 0xC0
            out 0x0E, r17
            clr r17
            out 0x0D, r17
            reti
        main:
            ldi r16, 0x0F
            out 0x0E, r16          ; counter 15
            ldi r16, 0x02          ; USICLK: the strobe overflows, USIOIF pending
            out 0x0D, r16
            sei
        wait:
            sbis 0x0E, 7           ; USISIF from a host USCK edge (output disable mode)
            rjmp wait
            ldi r16, " + enable + @"
            out 0x0D, r16
            nop
            nop
            mov r22, r21
        done:
            rjmp done
        ");
        tiny.RunCycles(50);
        Assert.That(tiny.Data[USISR] & USIOIF, Is.EqualTo(USIOIF));
        tiny.PortB.SetPinValue(USCK, true);
        tiny.RunCycles(50);
        Assert.That(tiny.Data[22], Is.EqualTo(1), "the vector ran right after the enable");
    }

    [Test(Description = "15.5.3 USIPF: \"Note that this is not an interrupt flag\": a stop condition with USISIE, USIOIE and I set takes no vector")]
    public void UsipfIsNoInterrupt()
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(DI, false);
        tiny.PortB.SetPinValue(USCK, false);
        tiny.WithAsm(@"
            rjmp main
            .org 0x1A
            inc r21
            reti
            inc r21
            reti
        main:
            ldi r16, 0xE0          ; USISIE | USIOIE | USIWM1
            out 0x0D, r16
            sei
        loop:
            rjmp loop
        ");
        tiny.RunCycles(50);
        tiny.PortB.SetPinValue(USCK, true);
        tiny.RunCycles(20);
        tiny.PortB.SetPinValue(DI, true);       // stop: SDA rises while SCL is high
        tiny.RunCycles(50);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USISR] & USIPF, Is.EqualTo(USIPF));
            Assert.That(tiny.Data[21], Is.Zero);
        });
    }

    [TestCase("0x20", Description = "15.5.3 USISIF: \"A start condition interrupt will wakeup the processor from all sleep modes\": idle")]
    [TestCase("0x28", Description = "15.5.3 USISIF / Table 7-1: a start condition wakes the processor from ADC noise reduction")]
    public void StartConditionWakesFromIdleAndAdcNoiseReduction(string mcucr)
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(DI, true);
        tiny.PortB.SetPinValue(USCK, true);
        tiny.WithAsm(@"
            rjmp main
            .org 0x1A
            reti
        main:
            ldi r16, 0xA0          ; USISIE | USIWM1
            out 0x0D, r16
            ldi r16, 0xF0          ; USISIF was set by the edge that brought USCK up in output disable mode
            out 0x0E, r16
            ldi r16, " + mcucr + @"
            out 0x35, r16
            sei
            sleep
            ldi r17, 1
        loop:
            rjmp loop
        ");
        tiny.RunCycles(200);
        Assert.That(tiny.Cpu.IsSleeping, Is.True, "asleep until the start condition");
        Assert.That(tiny.Data[17], Is.Zero);
        tiny.PortB.SetPinValue(DI, false);
        tiny.RunCycles(200);
        Assert.That(tiny.Data[17], Is.EqualTo(1));
    }

    [Test(Description = "7.5.2 PRR, PRUSI on the preset: \"Writing a logic one to this bit shuts down the USI by stopping the clock to the module\": a USCK edge neither shifts nor counts")]
    public void PrusiStopsTheUsi()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        tiny.PortB.SetPinValue(USCK, false);
        tiny.PortB.SetPinValue(DI, true);
        cpu.WriteData(USICR, USIWM0 | USICS1);
        cpu.WriteData(PRR, 0x02);
        tiny.PortB.SetPinValue(USCK, true);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USIDR], Is.Zero);
            Assert.That(Counter(tiny), Is.Zero);
            Assert.That(tiny.Data[USISR] & USISIF, Is.Zero);
        });
    }

    [Test(Description = "15.5.1 USIDR: the latch is \"constantly open when an internal clock source is used (USICS1 = 0)\": with Timer/Counter0 Compare Match selected a new MSB reaches DO at once, whatever USCK is")]
    public void LatchOpenWithTimer0Clock()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        tiny.PortB.SetPinValue(USCK, false);
        cpu.WriteData(DDRB, 1 << DO);
        cpu.WriteData(USICR, USIWM0 | USICS0);
        cpu.WriteData(USIDR, 0x80);
        Assert.That(tiny.PortB.GetPinState(DO), Is.EqualTo(PinState.High));
        tiny.PortB.SetPinValue(USCK, true);
        cpu.WriteData(USIDR, 0x00);
        Assert.That(tiny.PortB.GetPinState(DO), Is.EqualTo(PinState.Low));
    }
}
