using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 datasheet (8006K), chapter 14 "USI" and the rows of Table 10-5 that name it, on the
/// <see cref="ATtinyX4Simulation"/> preset (DI/SDA PA6, DO PA5, USCK/SCL PA4). Registers by data address.
/// </summary>
[TestFixture]
public class Audit5UsiTiny84Tests
{
    const int USICR = 0x2D, USISR = 0x2E, USIDR = 0x2F, USIBR = 0x30;
    const int PINA = 0x39, DIDR0 = 0x21, PCMSK0 = 0x32, GIMSK = 0x5B;
    const byte DI = 6, USCK = 4;

    [Test(Description = "ATtiny84 5.x I/O Memory: \"Note that CBI and SBI instructions will only operate on the specified bit\"; 14.5.4 " +
                        "USICLK with USICS1 = 1 is \"a Clock Select Register\" and reads as zero: SBI USICR,USITC leaves the select " +
                        "written before, so the strobe counts (Table 14-2 row 1 0 1) and the USCK edges from outside do not")]
    public void SbiOnUsicrKeepsTheUsiclkSelect()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.PortA.SetPinValue(USCK, false);
        tiny.PortA.SetPinValue(DI, true);
        tiny.WithAsm(@"
            ldi r16, 0x0A          ; USICS1 | USICLK
            out 0x0D, r16
            in r20, 0x0D           ; USICLK reads as zero
            sbi 0x0D, 0            ; USITC
        loop:
            rjmp loop
        ");
        tiny.RunCycles(10);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[20], Is.EqualTo(0x08), "USICLK reads as zero");
            Assert.That(tiny.Data[USISR] & 0x0F, Is.EqualTo(1), "USITC clocked the counter: the select stayed");
        });
        tiny.PortA.SetPinValue(USCK, true);
        tiny.RunCycles(4);
        tiny.PortA.SetPinValue(USCK, false);
        tiny.RunCycles(4);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USISR] & 0x0F, Is.EqualTo(1), "the pin edges are not the counter's clock");
            Assert.That(tiny.Data[USIDR], Is.EqualTo(0x01), "the positive edge still shifts USIDR");
        });
    }

    [TestCase("in", Description = "ATtiny84 14.5.2 USIBR: \"USI flags as set similarly as when reading the USIDR register\": reading USIBR or USIDR by IN leaves USISR as it was")]
    [TestCase("lds", Description = "ATtiny84 14.5.2: the same with LDS")]
    public void ReadingUsibrSetsTheFlagsAsReadingUsidr(string reader)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.Cpu.WriteData(USIDR, 0x5A);
        tiny.Cpu.WriteData(USISR, 0x0F);
        tiny.Cpu.WriteData(USICR, 0x02);      // USICLK: overflow, USIBR loaded, USIOIF
        var read = reader == "in" ? "in r20, 0x10\nin r21, 0x0E\nin r22, 0x0F\nin r23, 0x0E\n"
                                  : "lds r20, 0x30\nlds r21, 0x2E\nlds r22, 0x2F\nlds r23, 0x2E\n";
        tiny.WithAsm(read + "loop: rjmp loop\n");
        var before = tiny.Data[USISR];
        tiny.RunCycles(12);
        Assert.Multiple(() =>
        {
            Assert.That(before & 0x40, Is.EqualTo(0x40), "USIOIF set before the reads");
            Assert.That(tiny.Data[20], Is.EqualTo(tiny.Data[USIBR]), "USIBR read");
            Assert.That(tiny.Data[21] & 0xEF, Is.EqualTo(before), "USISR after reading USIBR (USIDC aside)");
            Assert.That(tiny.Data[23], Is.EqualTo(tiny.Data[21]), "USISR after reading USIDR: the same");
        });
    }

    [Test(Description = "ATtiny84 14.5.3 USIPF: \"Note that this is not an interrupt flag\": in two-wire mode with USISIE, USIOIE and I set, " +
                        "a stop condition sets USIPF and takes no vector")]
    public void UsipfTakesNoVector()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.PortA.SetPinValue(USCK, true);
        tiny.PortA.SetPinValue(DI, false);
        tiny.WithAsm(@"
            rjmp main
            .org 0x1E
            inc r21                ; USI_STR
            reti
            inc r22                ; USI_OVF
            reti
        main:
            ldi r16, 0xE0          ; USISIE | USIOIE | USIWM1
            out 0x0D, r16
            ldi r16, 0xE0          ; clear USISIF, set by the host's USCK edge in output disable mode
            out 0x0E, r16
            sei
        loop:
            rjmp loop
        ");
        tiny.RunCycles(20);
        tiny.PortA.SetPinValue(DI, true);     // SDA rises while SCL is high: a stop
        tiny.RunCycles(50);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USISR] & 0x20, Is.EqualTo(0x20), "USIPF");
            Assert.That(tiny.Data[21], Is.Zero, $"no start vector (USISR {tiny.Data[USISR]:X2})");
            Assert.That(tiny.Data[22], Is.Zero, "no overflow vector");
        });
    }

    [Test(Description = "ATtiny84 Table 10-5 PA4: \"DIEOE = USISIE + (PCINT4 • PCIE0) + ADC4D\", \"DIEOV = USISIE + (PCINT4 • PCIE0)\": with " +
                        "ADC4D and USISIE set, PINA4 reads the pin, also once PCIE0 is set with only PCINT0 in PCMSK0")]
    public void UsisieKeepsPa4WhilePcie0IsSetForAnotherPin()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.WithAsm("loop: rjmp loop");
        tiny.PortA.SetPinValue(USCK, true);
        tiny.Cpu.WriteData(USICR, 0x80);
        tiny.Cpu.WriteData(DIDR0, 1 << 4);
        tiny.RunCycles(4);
        Assert.That(tiny.Data[PINA] & 0x10, Is.EqualTo(0x10), "USISIE alone keeps the input");
        tiny.Cpu.WriteData(PCMSK0, 0x01);
        tiny.Cpu.WriteData(GIMSK, 0x10);
        tiny.RunCycles(4);
        Assert.That(tiny.Data[PINA] & 0x10, Is.EqualTo(0x10), "USISIE still holds beside PCINT0 • PCIE0");
        tiny.Cpu.WriteData(USICR, 0x00);
        tiny.RunCycles(4);
        Assert.That(tiny.Data[PINA] & 0x10, Is.Zero, "without USISIE ADC4D disables the input");
    }

    [TestCase(-1, 5, Description = "Choice probe, ATtiny84 14.5.3 USICNT written (5) in cycle C, an external edge dated C - 1: the write wins")]
    [TestCase(0, 5, Description = "Choice probe: the edge dated C is served before the write: 5")]
    [TestCase(1, 6, Description = "Choice probe: the edge dated C + 1, the landing, counts after the write (the USIDR rule of 14.5.1 is not applied to the counter)")]
    [TestCase(2, 6, Description = "Choice probe: the edge dated C + 2 counts")]
    public void UsicntWrittenOnTheCycleOfAnEdge(int offset, int expected)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.PortA.SetPinValue(USCK, false);
        tiny.Cpu.WriteData(USICR, 0x08);      // USICS1: external, both edges count
        const int c = 6;
        tiny.PortA.SetPinValue(USCK, true, (ulong)(c + offset));
        tiny.WithAsm("ldi r16, 0x05\n" + string.Concat(Enumerable.Repeat("nop\n", c - 1)) + "out 0x0E, r16\nnop\nnop\nnop\nloop: rjmp loop\n");
        tiny.RunCycles(c + 6);
        Assert.That(tiny.Data[USISR] & 0x0F, Is.EqualTo(expected));
    }

    [TestCase(true, Description = "Choice probe, ATtiny84 14.2 / Table 14-2 \"Timer/Counter0 Compare Match\" (Figure 14-1: TIM0 COMP): compare match A clocks the USI")]
    [TestCase(false, Description = "Choice probe: compare match B alone does not")]
    public void WhichCompareMatchClocksTheUsi(bool matchA)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.WithAsm("loop: rjmp loop");
        tiny.Cpu.WriteData(USICR, 0x04);      // USICS0
        // Normal mode, clk/1: OCR0x = 10 matches once per 256 cycles; the other compare register at 200
        tiny.Cpu.WriteData(0x56, (byte)(matchA ? 10 : 200));   // OCR0A
        tiny.Cpu.WriteData(0x5C, (byte)(matchA ? 200 : 10));   // OCR0B
        tiny.Cpu.WriteData(0x53, 0x01);
        tiny.RunCycles(100);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[0x58] & (matchA ? 0x02 : 0x04), Is.Not.Zero, "the compare match happened");
            Assert.That(tiny.Data[USISR] & 0x0F, Is.EqualTo(matchA ? 1 : 0));
        });
    }
}
