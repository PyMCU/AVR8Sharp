using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth audit pass, re-check of the USI ledger lines carried over from the fourth pass: the statements whose cited test did
/// not pin them, on the ATtiny25/45/85 (2586Q, chapter 15) and the ATtiny24/44/84 (8006K, chapter 14).
/// </summary>
[TestFixture]
public class Audit5RecheckUsiTests
{
    const int USICR = 0x2D, USISR = 0x2E, USIDR = 0x2F;
    const int USISIF = 0x80, USIOIF = 0x40, USIPF = 0x20, USIDC = 0x10;
    const int USIWM1 = 0x20, USIWM0 = 0x10, USICS1 = 0x08, USICS0 = 0x04, USICLK = 0x02, USITC = 0x01;

    // ATtiny85: PINB 0x36, DDRB 0x37, PORTB 0x38; DI/SDA PB0, DO PB1, USCK/SCL PB2
    const int DDRB = 0x37, PORTB = 0x38;

    // ATtiny84: PINA 0x39, DDRA 0x3A, PORTA 0x3B; DI/SDA PA6, DO PA5, USCK/SCL PA4
    const int PINA = 0x39, DDRA = 0x3A, PORTA = 0x3B;
    const byte SDA = 6, DO = 5, SCL = 4;

    const int C = 12;

    static IEnumerable<TestCaseData> WritersReaders()
    {
        foreach (var writer in new[] { "out", "sts" })
            foreach (var reader in new[] { "in", "lds" })
                yield return new TestCaseData(writer, reader);
    }

    [TestCaseSource(nameof(WritersReaders))]
    [Description("ATtiny85 15.5.1 USIDR: \"The output will be changed immediately when a new MSB is written as long as the latch is open\" " +
                 "(the latch \"is constantly open when an internal clock source is used (USICS1 = 0)\"): three-wire mode, USICS = 00, DDB1 " +
                 "set, USIDR = 0x80 written in cycle C by OUT or STS: DO high at the landing, PINB1 reads 0 in C + 1 and 1 from C + 2")]
    public void Tiny85UsidrWriteMovesDoAtTheLanding(string writer, string reader)
    {
        var tiny = new ATtiny85Simulation();
        tiny.Cpu.WriteData(DDRB, 1 << 1);
        tiny.Cpu.WriteData(USICR, USIWM0);
        var write = writer == "out" ? "out 0x0F, r16" : "sts 0x2F, r16";
        var nops = C - 1 - (writer == "out" ? 0 : 1);
        var reads = reader == "in" ? "in r20, 0x16\nin r21, 0x16\nin r22, 0x16\n" : "lds r20, 0x36\nlds r21, 0x36\n";
        tiny.WithAsm("ldi r16, 0x80\n" + string.Concat(Enumerable.Repeat("nop\n", nops)) + write + "\n" + reads + "loop: rjmp loop\n");
        tiny.RunCycles(C + 10);
        var got = reader == "in"
            ? new Dictionary<int, int> { [C + 1] = tiny.Data[20], [C + 2] = tiny.Data[21], [C + 3] = tiny.Data[22] }
            : new Dictionary<int, int> { [C + 2] = tiny.Data[20], [C + 4] = tiny.Data[21] };
        foreach (var (cycle, value) in got)
            Assert.That(value & 0x02, Is.EqualTo(cycle >= C + 2 ? 0x02 : 0), $"PINB read in cycle {cycle}");
    }

    [Test(Description = "ATtiny85 15.5.4 USITC: \"The toggling is independent of the setting in the Data Direction Register, but if the PORT value is " +
                        "to be shown on the pin the corresponding DDR pin must be set as output (to one)\" (PB2)")]
    public void Tiny85UsitcShowsOnThePinOnlyWithDdb2()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        cpu.WriteData(USICR, USIWM0 | USITC);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[PORTB] & 0x04, Is.EqualTo(0x04), "PORTB2 toggled to one");
            Assert.That(tiny.PortB.GetPinState(2), Is.EqualTo(PinState.InputPullup), "DDB2 = 0: not driven, PORTB2 is the pull-up");
        });
        cpu.WriteData(DDRB, 0x04);
        Assert.That(tiny.PortB.GetPinState(2), Is.EqualTo(PinState.High), "DDB2 = 1: the value shows");
        cpu.WriteData(USICR, USIWM0 | USITC);
        Assert.That(tiny.PortB.GetPinState(2), Is.EqualTo(PinState.Low));
    }

    [Test(Description = "ATtiny84 14.5.4 USITC: \"The toggling is independent of the setting in the Data Direction Register, but if the PORT value is " +
                        "to be shown on the pin the corresponding DDR pin must be set as output (to one)\" (PA4)")]
    public void Tiny84UsitcShowsOnThePinOnlyWithDda4()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.WriteData(USICR, USIWM0 | USITC);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[PORTA] & (1 << SCL), Is.EqualTo(1 << SCL), "PORTA4 toggled to one");
            Assert.That(tiny.PortA.GetPinState(SCL), Is.EqualTo(PinState.InputPullup), "DDA4 = 0: not driven, PORTA4 is the pull-up");
        });
        cpu.WriteData(DDRA, 1 << SCL);
        Assert.That(tiny.PortA.GetPinState(SCL), Is.EqualTo(PinState.High), "DDA4 = 1: the value shows");
        cpu.WriteData(USICR, USIWM0 | USITC);
        Assert.That(tiny.PortA.GetPinState(SCL), Is.EqualTo(PinState.Low));
    }

    [Test(Description = "ATtiny84 14.1 \"Two-wire Synchronous Data Transfer (Master or Slave)\"; Figure 14-5 step 3: \"The slave samples the data and " +
                        "shifts it into the USI Data Register at the positive edge of the SCL clock\"; 14.3.4 \"the shift operation is done " +
                        "automatically in both devices\": two-wire mode, USICS1 = 1, a master played on PA6 and PA4 sends 0xB4 after a start " +
                        "condition; each bit is in USIDR bit 0 right after the rising edge, and 16 edges overflow the counter")]
    public void Tiny84TwoWireSlaveShiftsOnPositiveSclEdges()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        tiny.PortA.SetPinValue(SDA, true);
        tiny.PortA.SetPinValue(SCL, true);
        cpu.WriteData(USICR, USIWM1 | USICS1);
        tiny.PortA.SetPinValue(SDA, false);            // start
        Assert.That(tiny.Data[USISR] & USISIF, Is.EqualTo(USISIF));
        tiny.PortA.SetPinValue(SCL, false);
        cpu.WriteData(USISR, USISIF | USIOIF | USIPF); // the counter at zero
        const byte sent = 0xB4;
        for (var bit = 7; bit >= 0; bit--)
        {
            var one = ((sent >> bit) & 1) != 0;
            tiny.PortA.SetPinValue(SDA, one);
            Assert.That(tiny.Data[USIDR] & 1, Is.EqualTo(bit == 7 ? 0 : (sent >> (bit + 1)) & 1), $"bit {bit} not shifted while SCL is low");
            tiny.PortA.SetPinValue(SCL, true);
            Assert.That(tiny.Data[USIDR] & 1, Is.EqualTo(one ? 1 : 0), $"bit {bit} shifted in at the rising edge");
            tiny.PortA.SetPinValue(SCL, false);
        }

        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USIDR], Is.EqualTo(sent));
            Assert.That(tiny.Data[USISR] & USIOIF, Is.EqualTo(USIOIF), "16 edges");
            Assert.That(tiny.Data[USISR] & USIPF, Is.Zero, "no stop: SDA only changed while SCL was low");
        });
    }

    [Test(Description = "ATtiny84 14.1 \"Two-wire Synchronous Data Transfer (Master or Slave)\"; 14.3.4: \"Clock generation must be implemented in " +
                        "software, but the shift operation is done automatically in both devices\", with 14.5.4 USITC (\"This feature allows " +
                        "easy clock generation when implementing master devices\"): two-wire mode, USICS1 and USICLK, DDA6 and DDA4 set, the bus pulled up by the host; sixteen USITC " +
                        "writes put 0x5A on SDA, MSB first, one bit for each SCL period, and overflow the counter")]
    public void Tiny84TwoWireMasterShiftsOutByUsitc()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        tiny.PortA.SetPinValue(SDA, true);             // the bus pull-ups
        tiny.PortA.SetPinValue(SCL, true);
        cpu.WriteData(DDRA, (1 << SDA) | (1 << SCL));
        cpu.WriteData(PORTA, 1 << SDA);                // SCL driven low, SDA from USIDR
        cpu.WriteData(USICR, USIWM1 | USICS1 | USICLK);
        cpu.WriteData(USISR, USISIF | USIOIF | USIPF);
        const byte sent = 0x5A;
        cpu.WriteData(USIDR, sent);
        var seen = 0;
        for (var bit = 7; bit >= 0; bit--)
        {
            Assert.That(tiny.PortA.GetPinState(SCL), Is.EqualTo(PinState.Low));
            seen = (seen << 1) | (tiny.PortA.GetPinState(SDA) == PinState.Low ? 0 : 1);
            cpu.WriteData(USICR, USIWM1 | USICS1 | USICLK | USITC);   // SCL released: rises
            Assert.That(tiny.PortA.GetPinState(SCL), Is.Not.EqualTo(PinState.Low));
            cpu.WriteData(USICR, USIWM1 | USICS1 | USICLK | USITC);   // SCL low again
        }

        Assert.Multiple(() =>
        {
            Assert.That(seen, Is.EqualTo(sent), "the bits on SDA");
            Assert.That(tiny.Data[USISR] & USIOIF, Is.EqualTo(USIOIF), "sixteen strobes");
            Assert.That(tiny.Data[USIDR], Is.EqualTo(sent), "the bus read back into USIDR at the rising edges");
        });
    }

    [Test(Description = "ATtiny84 14.3.3 SPI Slave Operation Example, as printed (DDRA: DO): three-wire mode, positive edge clock; a master " +
                        "clocking 8 USCK pulses on PA4 exchanges the bytes, DO shows MSB first, and the loop ends on USIOIF with the master's byte in r16")]
    public void Tiny84SpiSlaveExample()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.PortA.SetPinValue(SCL, false);
        tiny.WithAsm(@"
            ldi r16, 0x18          ; init: USIWM0 | USICS1
            out 0x0D, r16
            ldi r16, 0x20
            out 0x1A, r16          ; DDRA: DO
            ldi r16, 0xA5
            out 0x0F, r16          ; SlaveSPITransfer: USIDR
            ldi r16, 0x40
            out 0x0E, r16          ; USISR: USIOIF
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
        const byte master = 0x3B;
        var seen = 0;
        for (var bit = 7; bit >= 0; bit--)
        {
            tiny.PortA.SetPinValue(SDA, ((master >> bit) & 1) != 0);
            tiny.RunCycles(10);
            seen = (seen << 1) | (tiny.PortA.GetPinState(DO) == PinState.High ? 1 : 0);
            tiny.PortA.SetPinValue(SCL, true);
            tiny.RunCycles(10);
            Assert.That(tiny.Data[20], Is.Zero, "the loop still polls");
            tiny.PortA.SetPinValue(SCL, false);
            tiny.RunCycles(10);
        }

        tiny.RunCycles(50);
        Assert.Multiple(() =>
        {
            Assert.That(seen, Is.EqualTo(0xA5), "the slave's byte on DO");
            Assert.That(tiny.Data[20], Is.EqualTo(master), "the master's byte in r16");
        });
    }

    [Test(Description = "ATtiny84 Table 14-1 USIWM = 00: \"Outputs, clock hold, and start detector disabled. Port pins operate as normal\"; " +
                        "14.3.5: \"The start condition detector is only enabled in Two-wire mode\": DO is PORTA5, not USIDR bit 7, and an SDA " +
                        "fall with SCL high sets no USISIF, a rise no USIPF")]
    public void Tiny84Mode00HasNoOutputsAndNoStartDetector()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.WriteData(DDRA, 1 << DO);
        cpu.WriteData(USIDR, 0x80);
        Assert.That(tiny.PortA.GetPinState(DO), Is.EqualTo(PinState.Low), "DO is PORTA5 (0)");
        tiny.PortA.SetPinValue(SDA, true);
        tiny.PortA.SetPinValue(SCL, true);
        cpu.WriteData(USISR, USISIF);                  // the USCK edge's flag
        tiny.PortA.SetPinValue(SDA, false);
        Assert.That(tiny.Data[USISR] & USISIF, Is.Zero, "no start condition");
        tiny.PortA.SetPinValue(SDA, true);
        Assert.That(tiny.Data[USISR] & USIPF, Is.Zero, "no stop condition");
    }

    [Test(Description = "ATtiny84 14.5.3 USISR: bit 4 USIDC is read only (R, while bits 7:5 and 3:0 are R/W): a written one or zero does not change it")]
    public void Tiny84UsidcIsReadOnly()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.WriteData(USICR, USIWM1);
        cpu.WriteData(USIDR, 0x80);
        tiny.PortA.SetPinValue(SDA, false);
        Assert.That(cpu.ReadData(USISR) & USIDC, Is.EqualTo(USIDC));
        cpu.WriteData(USISR, 0x00);
        Assert.That(cpu.ReadData(USISR) & USIDC, Is.EqualTo(USIDC), "a zero does not clear it");
        tiny.PortA.SetPinValue(SDA, true);
        cpu.WriteData(USISR, USIDC);
        Assert.That(cpu.ReadData(USISR), Is.Zero, "a one does not set it");
    }

    [Test(Description = "ATtiny84 Table 14-1 USIWM = 01: \"The Data Input (DI) and Serial Clock (USCK) pins do not affect the normal port operation\": " +
                        "PA4 and PA6 as outputs show PORTA4 and PORTA6")]
    public void Tiny84ThreeWireLeavesUsckAndDiToThePort()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.WriteData(USICR, USIWM0);
        cpu.WriteData(DDRA, (1 << SCL) | (1 << SDA));
        cpu.WriteData(PORTA, (1 << SCL) | (1 << SDA));
        Assert.That(tiny.PortA.GetPinState(SCL), Is.EqualTo(PinState.High));
        Assert.That(tiny.PortA.GetPinState(SDA), Is.EqualTo(PinState.High));
        cpu.WriteData(PORTA, 0);
        Assert.That(tiny.PortA.GetPinState(SCL), Is.EqualTo(PinState.Low));
        Assert.That(tiny.PortA.GetPinState(SDA), Is.EqualTo(PinState.Low));
    }

    [TestCase(USIWM1), TestCase(USIWM1 | USIWM0)]
    [Description("ATtiny84 Table 14-1 USIWM = 10 and 11: \"The SDA and SCL pin inputs is not affected by enabling this mode\": PINA6 and PINA4 read the levels driven from outside, low and high")]
    public void Tiny84TwoWireInputsStillRead(int mode)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.Cpu.WriteData(USICR, (byte)mode);
        foreach (var high in new[] { true, false, true })
        {
            tiny.PortA.SetPinValue(SDA, high);
            tiny.PortA.SetPinValue(SCL, high);
            tiny.RunCycles(2);
            Assert.That(tiny.Data[PINA] & ((1 << SDA) | (1 << SCL)), Is.EqualTo(high ? (1 << SDA) | (1 << SCL) : 0));
        }
    }

    [Test(Description = "ATtiny84 14.5.4 USICS: \"When an external clock source is selected (USICS1 = 1) ... the output latch ... changes at the " +
                        "opposite edge\" and 14.5.1 the latch is \"constantly open when an internal clock source is used (USICS1 = 0)\": with " +
                        "Timer/Counter0 Compare Match selected a new MSB reaches DO (PA5) at once, whatever USCK is")]
    public void Tiny84LatchOpenWithTimer0Clock()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        tiny.PortA.SetPinValue(SCL, false);
        cpu.WriteData(DDRA, 1 << DO);
        cpu.WriteData(USICR, USIWM0 | USICS0);
        cpu.WriteData(USIDR, 0x80);
        Assert.That(tiny.PortA.GetPinState(DO), Is.EqualTo(PinState.High));
        tiny.PortA.SetPinValue(SCL, true);
        cpu.WriteData(USIDR, 0x00);
        Assert.That(tiny.PortA.GetPinState(DO), Is.EqualTo(PinState.Low));
        tiny.PortA.SetPinValue(SCL, false);
        cpu.WriteData(USIDR, 0x80);
        Assert.That(tiny.PortA.GetPinState(DO), Is.EqualTo(PinState.High));
    }
}
