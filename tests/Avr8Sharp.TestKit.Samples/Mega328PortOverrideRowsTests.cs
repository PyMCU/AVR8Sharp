using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) 14.3, "Overriding Signals for Alternate Functions", Tables 14-4, 14-5, 14-7, 14-8, 14-10 and
/// 14-11 (pages 93 to 99), row by row: PUOE, PUOV, DDOE, DDOV, PVOE, PVOV, DIEOE, DIEOV and DI of every pin, read as
/// Table 14-2 defines them. A pull-up shows as an input with pull-up and as a 1 in PINx on a pin nothing drives; an
/// enabled digital input as a pin change flag set by a pulse in power-down (where SLEEP clamps every other input) or as
/// a host level read in PINx; DI as the alternate function seeing the pin.
/// </summary>
[TestFixture]
public class Mega328PortOverrideRowsTests
{
    private const int PINB = 0x23, DDRB = 0x24, PORTB = 0x25, PINC = 0x26, DDRC = 0x27, PORTC = 0x28;
    private const int PIND = 0x29, DDRD = 0x2A, PORTD = 0x2B;
    private const int PCIFR = 0x3B, EIFR = 0x3C, EIMSK = 0x3D, TCCR0A = 0x44, TCCR0B = 0x45;
    private const int SPCR = 0x4C, SPDR = 0x4E, MCUCR = 0x55;
    private const int PCICR = 0x68, EICRA = 0x69, PCMSK0 = 0x6B, PCMSK1 = 0x6C, PCMSK2 = 0x6D;
    private const int ADCSRA = 0x7A, ADMUX = 0x7C, DIDR0 = 0x7E;
    private const int TCCR1A = 0x80, TCCR1B = 0x81, TCCR1C = 0x82, TCCR2A = 0xB0, TCCR2B = 0xB1, ASSR = 0xB6;
    private const int TWCR = 0xBC, UCSR0B = 0xC1, UCSR0C = 0xC2;

    // Low fuses: the calibrated RC oscillator frees PB6 and PB7, a crystal (the Uno's) takes both, an external clock PB6
    private const int Rc = 0xE2, Crystal = 0xFF, ExternalClock = 0xE0;
    // High fuses: RSTDISBL unprogrammed (PC6 is RESET, the Uno's) or programmed (PC6 an I/O pin)
    private const int ResetPin = 0xDE, Pc6Io = 0x5E;

    private static ArduinoUnoSimulation Uno(int lowFuse = Rc, int highFuse = Pc6Io)
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = (byte)lowFuse;
        uno.SelfProgramming.HighFuse = (byte)highFuse;
        // A host watching the pins: the serial functions move them edge by edge only then
        foreach (var port in new[] { uno.PortB, uno.PortC, uno.PortD }) port.AddListener((_, _) => { });
        return uno;
    }

    private static void W(ArduinoUnoSimulation uno, int address, int value) => uno.Cpu.WriteData((ushort)address, (byte)value);

    private static GpioPort Port(ArduinoUnoSimulation uno, char port) => port switch
    {
        'B' => uno.PortB,
        'C' => uno.PortC,
        _ => uno.PortD,
    };

    private static int PinRegister(char port) => port switch { 'B' => PINB, 'C' => PINC, _ => PIND };

    private static PinState State(ArduinoUnoSimulation uno, char port, int n)
    {
        uno.RunCycles(3);
        return Port(uno, port).GetPinState((byte)n);
    }

    // The pin as PINx reads it a few cycles on
    private static int Read(ArduinoUnoSimulation uno, char port, int n)
    {
        uno.RunCycles(3);
        return (uno.Data[PinRegister(port)] >> n) & 1;
    }

    // Pull-up on: an input with pull-up, which a floating pin reads as 1; off: an input reading 0
    private static void Pull(ArduinoUnoSimulation uno, char port, int n, bool on, string why)
    {
        Assert.That(State(uno, port, n), Is.EqualTo(on ? PinState.InputPullup : PinState.Input), why);
        Assert.That(Read(uno, port, n), Is.EqualTo(on ? 1 : 0), why + " (PINx)");
    }

    private static void Driven(ArduinoUnoSimulation uno, char port, int n, PinState expected, string why) =>
        Assert.That(State(uno, port, n), Is.EqualTo(expected), why);

    private static void NotDriven(ArduinoUnoSimulation uno, char port, int n, string why) =>
        Assert.That(State(uno, port, n), Is.AnyOf(PinState.Input, PinState.InputPullup), why);

    // The digital input as the pin change logic takes it (DI = PCINTn INPUT): a host pulse awake sets PCIFx
    private static bool PcintSees(ArduinoUnoSimulation uno, char port, int n)
    {
        var (pcmsk, flag) = port switch { 'B' => (PCMSK0, 1), 'C' => (PCMSK1, 2), _ => (PCMSK2, 4) };
        Port(uno, port).SetPinValue((byte)n, false);
        uno.RunCycles(5);
        W(uno, pcmsk, uno.Data[pcmsk] | (1 << n));
        W(uno, PCIFR, 7);
        Port(uno, port).SetPinValue((byte)n, true);
        uno.RunCycles(5);
        Port(uno, port).SetPinValue((byte)n, false);
        uno.RunCycles(5);
        return (uno.Data[PCIFR] & flag) != 0;
    }

    // Power-down with I clear (nothing wakes): a host pulse on the pin, then the flags. SLEEP clamps the input unless a
    // DIEOE/DIEOV pair keeps it enabled.
    private static (int Pcifr, int Eifr) PulseInPowerDown(ArduinoUnoSimulation uno, char port, int n)
    {
        var p = Port(uno, port);
        p.SetPinValue((byte)n, false);
        uno.Cpu.Pc = 0;
        uno.WithAsm("ldi r16, 0x05\nout 0x33, r16\nloop: sleep\nrjmp loop");
        uno.RunCycles(20);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep in power-down");
        W(uno, PCIFR, 7);
        W(uno, EIFR, 3);
        p.SetPinValue((byte)n, true);
        uno.RunCycles(10);
        p.SetPinValue((byte)n, false);
        uno.RunCycles(10);
        return (uno.Data[PCIFR], uno.Data[EIFR]);
    }

    private static int PcifFlag(char port) => port switch { 'B' => 1, 'C' => 2, _ => 4 };

    // PCINTn • PCIEx in DIEOE with DIEOV 1: the pin's input stays on in power-down
    private static void PcintKeepsInputInSleep(char port, int n, int lowFuse = Rc, int highFuse = Pc6Io)
    {
        var (pcmsk, pcie) = port switch { 'B' => (PCMSK0, 1), 'C' => (PCMSK1, 2), _ => (PCMSK2, 4) };
        var on = Uno(lowFuse, highFuse);
        W(on, pcmsk, 1 << n);
        W(on, PCICR, pcie);
        Assert.That(PulseInPowerDown(on, port, n).Pcifr & PcifFlag(port), Is.Not.Zero, "PCINTn • PCIEx: input enabled in power-down");
        var off = Uno(lowFuse, highFuse);
        W(off, pcmsk, 1 << n);
        Assert.That(PulseInPowerDown(off, port, n).Pcifr & PcifFlag(port), Is.Zero, "PCIEx clear: DIEOE 0, SLEEP clamps the input");
    }

    private static void FollowsPort(ArduinoUnoSimulation uno, char port, int n, string why)
    {
        var (ddr, prt) = port switch { 'B' => (DDRB, PORTB), 'C' => (DDRC, PORTC), _ => (DDRD, PORTD) };
        W(uno, ddr, uno.Data[ddr] | (1 << n));
        W(uno, prt, uno.Data[prt] | (1 << n));
        Driven(uno, port, n, PinState.High, why + ": PORTxn 1");
        W(uno, prt, uno.Data[prt] & ~(1 << n));
        Driven(uno, port, n, PinState.Low, why + ": PORTxn 0");
    }

    private static void PullFromPort(ArduinoUnoSimulation uno, char port, int n, string why)
    {
        var (ddr, prt) = port switch { 'B' => (DDRB, PORTB), 'C' => (DDRC, PORTC), _ => (DDRD, PORTD) };
        W(uno, ddr, uno.Data[ddr] & ~(1 << n));
        W(uno, prt, uno.Data[prt] | (1 << n));
        Pull(uno, port, n, true, why + ": DDxn 0, PORTxn 1");
        W(uno, MCUCR, 0x10);
        Pull(uno, port, n, false, why + ": PUD");
        W(uno, MCUCR, 0);
        W(uno, prt, uno.Data[prt] & ~(1 << n));
        Pull(uno, port, n, false, why + ": PORTxn 0");
    }

    private static void DirectionFromDdr(ArduinoUnoSimulation uno, char port, int n, string why)
    {
        var (ddr, prt) = port switch { 'B' => (DDRB, PORTB), 'C' => (DDRC, PORTC), _ => (DDRD, PORTD) };
        W(uno, prt, uno.Data[prt] | (1 << n));
        W(uno, ddr, uno.Data[ddr] | (1 << n));
        Driven(uno, port, n, PinState.High, why + ": DDxn 1");
        W(uno, ddr, uno.Data[ddr] & ~(1 << n));
        NotDriven(uno, port, n, why + ": DDxn 0");
    }

    // Starts the SPI as a master (SS an output keeps it one) or as a slave selected by a low SS
    private static void SpiMaster(ArduinoUnoSimulation uno, int extra = 0)
    {
        W(uno, DDRB, uno.Data[DDRB] | 0x04);
        W(uno, SPCR, 0x50 | extra);
    }

    private static void SpiSlave(ArduinoUnoSimulation uno)
    {
        uno.PortB.SetPinValue(2, false);
        W(uno, SPCR, 0x40);
    }

    public static IEnumerable<TestCaseData> Rows()
    {
        TestCaseData Row(string name, string statement, Action check) =>
            new TestCaseData(check).SetName(name).SetDescription(statement);

        // ── Table 14-4, PB7 / XTAL2 / TOSC2 / PCINT7 ──
        yield return Row("T14_4_PB7_PUOE", "Table 14-4 PB7: PUOE = !INTRC • !EXTCK + AS2", () =>
        {
            var c = Uno(Crystal); W(c, PORTB, 0x80); Pull(c, 'B', 7, false, "crystal: overridden (PUOV 0)");
            var e = Uno(ExternalClock); W(e, PORTB, 0x80); Pull(e, 'B', 7, true, "external clock: PUOE 0, PORTB7");
            var r = Uno(); W(r, PORTB, 0x80); Pull(r, 'B', 7, true, "RC oscillator: PUOE 0, PORTB7");
        });
        yield return Row("T14_4_PB7_PUOV", "Table 14-4 PB7: PUOV = 0", () =>
        {
            var r = Uno(); W(r, PORTB, 0x80); W(r, ASSR, 0x20); Pull(r, 'B', 7, false, "AS2: pull-up off whatever PORTB7");
        });
        yield return Row("T14_4_PB7_DDOE", "Table 14-4 PB7: DDOE = !INTRC • !EXTCK + AS2", () =>
        {
            var c = Uno(Crystal); W(c, DDRB, 0x80); W(c, PORTB, 0x80); NotDriven(c, 'B', 7, "crystal: DDB7 has no effect");
            var e = Uno(ExternalClock); W(e, DDRB, 0x80); W(e, PORTB, 0x80); Driven(e, 'B', 7, PinState.High, "external clock: DDB7 drives");
        });
        yield return Row("T14_4_PB7_DDOV", "Table 14-4 PB7: DDOV = 0", () =>
        {
            var r = Uno(); W(r, ASSR, 0x20); W(r, DDRB, 0x80); W(r, PORTB, 0x80); NotDriven(r, 'B', 7, "AS2: output driver off");
        });
        yield return Row("T14_4_PB7_PVOE", "Table 14-4 PB7: PVOE = 0", () => FollowsPort(Uno(), 'B', 7, "RC oscillator"));
        yield return Row("T14_4_PB7_PVOV", "Table 14-4 PB7: PVOV = 0", () => FollowsPort(Uno(ExternalClock), 'B', 7, "external clock"));
        yield return Row("T14_4_PB7_DIEOE", "Table 14-4 PB7: DIEOE = !INTRC • !EXTCK + AS2 + PCINT7 • PCIE0", () =>
        {
            var c = Uno(Crystal); c.PortB.SetPinValue(7, true); Assert.That(Read(c, 'B', 7), Is.Zero, "crystal: input disabled awake");
            PcintKeepsInputInSleep('B', 7);
        });
        yield return Row("T14_4_PB7_DIEOV", "Table 14-4 PB7: DIEOV = (INTRC + EXTCK) • !AS2", () =>
        {
            var r = Uno(); W(r, ASSR, 0x20); W(r, PCMSK0, 0x80); W(r, PCICR, 1);
            Assert.That(PcintSees(r, 'B', 7), Is.False, "AS2 with PCINT7 • PCIE0: DIEOV 0, input disabled");
            var e = Uno(ExternalClock); W(e, PCMSK0, 0x80); W(e, PCICR, 1);
            Assert.That(PulseInPowerDown(e, 'B', 7).Pcifr & 1, Is.Not.Zero, "external clock, PCINT7 • PCIE0: DIEOV 1");
        });
        yield return Row("T14_4_PB7_DI", "Table 14-4 PB7: DI = PCINT7 INPUT", () => Assert.That(PcintSees(Uno(), 'B', 7), Is.True));

        // ── Table 14-4, PB6 / XTAL1 / TOSC1 / PCINT6 ──
        yield return Row("T14_4_PB6_PUOE", "Table 14-4 PB6: PUOE = !INTRC + AS2", () =>
        {
            var e = Uno(ExternalClock); W(e, PORTB, 0x40); Pull(e, 'B', 6, false, "external clock: overridden");
            var c = Uno(Crystal); W(c, PORTB, 0x40); Pull(c, 'B', 6, false, "crystal: overridden");
            var r = Uno(); W(r, PORTB, 0x40); Pull(r, 'B', 6, true, "RC oscillator: PORTB6");
        });
        yield return Row("T14_4_PB6_PUOV", "Table 14-4 PB6: PUOV = 0", () =>
        {
            var r = Uno(); W(r, PORTB, 0x40); W(r, ASSR, 0x20); Pull(r, 'B', 6, false, "AS2: pull-up off");
        });
        yield return Row("T14_4_PB6_DDOE", "Table 14-4 PB6: DDOE = !INTRC + AS2", () =>
        {
            var e = Uno(ExternalClock); W(e, DDRB, 0x40); W(e, PORTB, 0x40); NotDriven(e, 'B', 6, "external clock: DDB6 has no effect");
            var r = Uno(); W(r, DDRB, 0x40); W(r, PORTB, 0x40); Driven(r, 'B', 6, PinState.High, "RC oscillator: DDB6 drives");
        });
        yield return Row("T14_4_PB6_DDOV", "Table 14-4 PB6: DDOV = 0", () =>
        {
            var r = Uno(); W(r, ASSR, 0x20); W(r, DDRB, 0x40); W(r, PORTB, 0x40); NotDriven(r, 'B', 6, "AS2: output driver off");
        });
        yield return Row("T14_4_PB6_PVOE", "Table 14-4 PB6: PVOE = 0", () => FollowsPort(Uno(), 'B', 6, "RC oscillator"));
        yield return Row("T14_4_PB6_PVOV", "Table 14-4 PB6: PVOV = 0", () =>
        {
            var r = Uno(); W(r, TCCR2A, 0xC0); W(r, TCCR2B, 0x80); FollowsPort(r, 'B', 6, "RC oscillator, Timer/Counter2 running synchronously");
        });
        yield return Row("T14_4_PB6_DIEOE", "Table 14-4 PB6: DIEOE = !INTRC + AS2 + PCINT6 • PCIE0", () =>
        {
            var e = Uno(ExternalClock); e.PortB.SetPinValue(6, true); Assert.That(Read(e, 'B', 6), Is.Zero, "external clock: input disabled awake");
            PcintKeepsInputInSleep('B', 6);
        });
        yield return Row("T14_4_PB6_DIEOV", "Table 14-4 PB6: DIEOV = INTRC • !AS2", () =>
        {
            var r = Uno(); W(r, ASSR, 0x20); W(r, PCMSK0, 0x40); W(r, PCICR, 1);
            Assert.That(PcintSees(r, 'B', 6), Is.False, "AS2 with PCINT6 • PCIE0: DIEOV 0");
            var c = Uno(Crystal); W(c, PCMSK0, 0x40); W(c, PCICR, 1);
            Assert.That(PcintSees(c, 'B', 6), Is.False, "crystal with PCINT6 • PCIE0: DIEOV 0");
        });
        yield return Row("T14_4_PB6_DI", "Table 14-4 PB6: DI = PCINT6 INPUT", () => Assert.That(PcintSees(Uno(), 'B', 6), Is.True));

        // ── Table 14-4, PB5 / SCK / PCINT5 ──
        yield return Row("T14_4_PB5_PUOE", "Table 14-4 PB5: PUOE = SPE • !MSTR", () =>
        {
            var s = Uno(); W(s, DDRB, 0x20); W(s, PORTB, 0x20); SpiSlave(s); Pull(s, 'B', 5, true, "slave: pull-up by PUOV though DDB5 is 1");
            var m = Uno(); SpiMaster(m); PullFromPort(m, 'B', 5, "master: PUOE 0");
        });
        yield return Row("T14_4_PB5_PUOV", "Table 14-4 PB5: PUOV = PORTB5 • !PUD", () =>
        {
            var s = Uno(); W(s, DDRB, 0x20); SpiSlave(s);
            W(s, PORTB, 0x20); Pull(s, 'B', 5, true, "PORTB5 1");
            W(s, MCUCR, 0x10); Pull(s, 'B', 5, false, "PUD");
            W(s, MCUCR, 0); W(s, PORTB, 0); Pull(s, 'B', 5, false, "PORTB5 0");
        });
        yield return Row("T14_4_PB5_DDOE", "Table 14-4 PB5: DDOE = SPE • !MSTR", () =>
        {
            var s = Uno(); W(s, DDRB, 0x20); SpiSlave(s); NotDriven(s, 'B', 5, "slave: input whatever DDB5");
            var m = Uno(); SpiMaster(m); W(m, DDRB, 0x04); NotDriven(m, 'B', 5, "master: DDB5 0, an input");
        });
        yield return Row("T14_4_PB5_DDOV", "Table 14-4 PB5: DDOV = 0", () =>
        {
            var s = Uno(); W(s, DDRB, 0x20); W(s, PORTB, 0); SpiSlave(s); Driven(s, 'B', 5, PinState.Input, "slave: output driver off");
        });
        yield return Row("T14_4_PB5_PVOE", "Table 14-4 PB5: PVOE = SPE • MSTR", () =>
        {
            var m = Uno(); W(m, DDRB, 0x20); W(m, PORTB, 0x00); SpiMaster(m, 0x08);
            Driven(m, 'B', 5, PinState.High, "master, CPOL 1: SCK idles high whatever PORTB5");
        });
        yield return Row("T14_4_PB5_PVOV", "Table 14-4 PB5: PVOV = SCK OUTPUT", () =>
        {
            var m = Uno(); W(m, DDRB, 0x20); W(m, PORTB, 0x20); SpiMaster(m);
            Driven(m, 'B', 5, PinState.Low, "master, CPOL 0: SCK idles low whatever PORTB5");
            var edges = 0;
            m.PortB.AddListener((now, before) => edges += ((now ^ before) & 0x20) != 0 ? 1 : 0);
            W(m, SPDR, 0x00); m.RunCycles(40);
            Assert.That(edges, Is.EqualTo(16), "eight SCK pulses of the transfer on the pin");
        });
        yield return Row("T14_4_PB5_DIEOE", "Table 14-4 PB5: DIEOE = PCINT5 • PCIE0", () => PcintKeepsInputInSleep('B', 5));
        yield return Row("T14_4_PB5_DIEOV", "Table 14-4 PB5: DIEOV = 1", () =>
        {
            var s = Uno(); SpiSlave(s); W(s, PCMSK0, 0x20); W(s, PCICR, 1);
            Assert.That(PulseInPowerDown(s, 'B', 5).Pcifr & 1, Is.Not.Zero, "SPI slave and PCINT5 • PCIE0: input on");
        });
        yield return Row("T14_4_PB5_DI", "Table 14-4 PB5: DI = PCINT5 INPUT, SCK INPUT", () =>
        {
            var s = Uno(); SpiSlave(s); Assert.That(PcintSees(s, 'B', 5), Is.True, "PCINT5 INPUT while the SPI takes SCK");
        });

        // ── Table 14-4, PB4 / MISO / PCINT4 ──
        yield return Row("T14_4_PB4_PUOE", "Table 14-4 PB4: PUOE = SPE • MSTR", () =>
        {
            var m = Uno(); W(m, DDRB, 0x10); W(m, PORTB, 0x10); SpiMaster(m); Pull(m, 'B', 4, true, "master: pull-up by PUOV though DDB4 is 1");
            var s = Uno(); SpiSlave(s); PullFromPort(s, 'B', 4, "slave: PUOE 0");
        });
        yield return Row("T14_4_PB4_PUOV", "Table 14-4 PB4: PUOV = PORTB4 • !PUD", () =>
        {
            var m = Uno(); W(m, DDRB, 0x10); SpiMaster(m);
            W(m, PORTB, 0x10); Pull(m, 'B', 4, true, "PORTB4 1");
            W(m, MCUCR, 0x10); Pull(m, 'B', 4, false, "PUD");
            W(m, MCUCR, 0); W(m, PORTB, 0); Pull(m, 'B', 4, false, "PORTB4 0");
        });
        yield return Row("T14_4_PB4_DDOE", "Table 14-4 PB4: DDOE = SPE • MSTR", () =>
        {
            var m = Uno(); W(m, DDRB, 0x10); SpiMaster(m); NotDriven(m, 'B', 4, "master: input whatever DDB4");
            var s = Uno(); SpiSlave(s); W(s, DDRB, 0x10);
            Assert.That(State(s, 'B', 4), Is.AnyOf(PinState.High, PinState.Low), "selected slave: DDB4 1 drives");
            W(s, DDRB, 0); NotDriven(s, 'B', 4, "selected slave: DDB4 0, an input");
        });
        yield return Row("T14_4_PB4_DDOV", "Table 14-4 PB4: DDOV = 0", () =>
        {
            var m = Uno(); W(m, DDRB, 0x10); W(m, PORTB, 0); SpiMaster(m); Driven(m, 'B', 4, PinState.Input, "master: output driver off");
        });
        yield return Row("T14_4_PB4_PVOE", "Table 14-4 PB4: PVOE = SPE • !MSTR", () =>
        {
            var s = Uno(); W(s, DDRB, 0x10); W(s, PORTB, 0); SpiSlave(s); W(s, SPDR, 0x80);
            Driven(s, 'B', 4, PinState.High, "selected slave: MISO shows SPDR's first bit, not PORTB4");
        });
        yield return Row("T14_4_PB4_PVOV", "Table 14-4 PB4: PVOV = SPI SLAVE OUTPUT", () =>
        {
            var s = Uno(); W(s, DDRB, 0x10); W(s, PORTB, 0x10); SpiSlave(s); W(s, SPDR, 0x00);
            Driven(s, 'B', 4, PinState.Low, "selected slave: MISO 0 with PORTB4 1");
        });
        yield return Row("T14_4_PB4_DIEOE", "Table 14-4 PB4: DIEOE = PCINT4 • PCIE0", () => PcintKeepsInputInSleep('B', 4));
        yield return Row("T14_4_PB4_DIEOV", "Table 14-4 PB4: DIEOV = 1", () =>
        {
            var m = Uno(); SpiMaster(m); W(m, PCMSK0, 0x10); W(m, PCICR, 1);
            Assert.That(PulseInPowerDown(m, 'B', 4).Pcifr & 1, Is.Not.Zero, "SPI master and PCINT4 • PCIE0: input on");
        });
        yield return Row("T14_4_PB4_DI", "Table 14-4 PB4: DI = PCINT4 INPUT, SPI MSTR INPUT", () =>
        {
            var m = Uno(); SpiMaster(m); Assert.That(PcintSees(m, 'B', 4), Is.True, "PCINT4 INPUT while the master takes MISO");
        });

        // ── Table 14-5, PB3 / MOSI / OC2A / PCINT3 ──
        yield return Row("T14_5_PB3_PUOE", "Table 14-5 PB3: PUOE = SPE • !MSTR", () =>
        {
            var s = Uno(); W(s, DDRB, 0x08); W(s, PORTB, 0x08); SpiSlave(s); Pull(s, 'B', 3, true, "slave: pull-up by PUOV though DDB3 is 1");
            var m = Uno(); SpiMaster(m); PullFromPort(m, 'B', 3, "master: PUOE 0");
        });
        yield return Row("T14_5_PB3_PUOV", "Table 14-5 PB3: PUOV = PORTB3 • !PUD", () =>
        {
            var s = Uno(); W(s, DDRB, 0x08); SpiSlave(s);
            W(s, PORTB, 0x08); Pull(s, 'B', 3, true, "PORTB3 1");
            W(s, MCUCR, 0x10); Pull(s, 'B', 3, false, "PUD");
        });
        yield return Row("T14_5_PB3_DDOE", "Table 14-5 PB3: DDOE = SPE • !MSTR", () =>
        {
            var s = Uno(); W(s, DDRB, 0x08); SpiSlave(s); NotDriven(s, 'B', 3, "slave: input whatever DDB3");
            var m = Uno(); SpiMaster(m); W(m, DDRB, 0x0C);
            Assert.That(State(m, 'B', 3), Is.AnyOf(PinState.High, PinState.Low), "master: DDB3 1 drives");
            W(m, DDRB, 0x04); NotDriven(m, 'B', 3, "master: DDB3 0, an input");
        });
        yield return Row("T14_5_PB3_DDOV", "Table 14-5 PB3: DDOV = 0 (also against OC2A enabled)", () =>
        {
            var s = Uno(); W(s, DDRB, 0x08); SpiSlave(s); W(s, TCCR2A, 0xC0); W(s, TCCR2B, 0x80);
            NotDriven(s, 'B', 3, "slave with OC2A set: the output driver stays off");
        });
        yield return Row("T14_5_PB3_PVOE", "Table 14-5 PB3: PVOE = SPE • MSTR + OC2A ENABLE", () =>
        {
            var m = Uno(); W(m, DDRB, 0x08); W(m, PORTB, 0); SpiMaster(m); W(m, SPDR, 0x80);
            Driven(m, 'B', 3, PinState.High, "SPI master: MOSI, not PORTB3");
            var t = Uno(); W(t, DDRB, 0x08); W(t, PORTB, 0); W(t, TCCR2A, 0xC0); W(t, TCCR2B, 0x80);
            Driven(t, 'B', 3, PinState.High, "OC2A enabled: OC2A, not PORTB3");
        });
        yield return Row("T14_5_PB3_PVOV", "Table 14-5 PB3: PVOV = SPI MSTR OUTPUT + OC2A", () =>
        {
            var m = Uno(); W(m, DDRB, 0x08); W(m, PORTB, 0x08); SpiMaster(m); W(m, SPDR, 0x00); W(m, TCCR2A, 0x80); W(m, TCCR2B, 0x80);
            Driven(m, 'B', 3, PinState.Low, "MOSI 0 + OC2A 0 = 0 though PORTB3 is 1");
            W(m, TCCR2A, 0xC0); W(m, TCCR2B, 0x80);
            Driven(m, 'B', 3, PinState.High, "MOSI 0 + OC2A 1 = 1");
        });
        yield return Row("T14_5_PB3_DIEOE", "Table 14-5 PB3: DIEOE = PCINT3 • PCIE0", () => PcintKeepsInputInSleep('B', 3));
        yield return Row("T14_5_PB3_DIEOV", "Table 14-5 PB3: DIEOV = 1", () =>
        {
            var s = Uno(); SpiSlave(s); W(s, PCMSK0, 0x08); W(s, PCICR, 1);
            Assert.That(PulseInPowerDown(s, 'B', 3).Pcifr & 1, Is.Not.Zero, "SPI slave and PCINT3 • PCIE0: input on");
        });
        yield return Row("T14_5_PB3_DI", "Table 14-5 PB3: DI = PCINT3 INPUT, SPI SLAVE INPUT", () =>
        {
            var s = Uno(); SpiSlave(s); Assert.That(PcintSees(s, 'B', 3), Is.True, "PCINT3 INPUT while the slave takes MOSI");
        });

        // ── Table 14-5, PB2 / SS / OC1B / PCINT2 ──
        yield return Row("T14_5_PB2_PUOE", "Table 14-5 PB2: PUOE = SPE • !MSTR", () =>
        {
            var s = Uno(); W(s, DDRB, 0x04); W(s, PORTB, 0x04); W(s, SPCR, 0x40); Pull(s, 'B', 2, true, "slave: pull-up by PUOV though DDB2 is 1");
            var m = Uno(); W(m, SPCR, 0x50); W(m, DDRB, 0x04); W(m, PORTB, 0x04); Driven(m, 'B', 2, PinState.High, "master: DDB2 and PORTB2 as written");
        });
        yield return Row("T14_5_PB2_PUOV", "Table 14-5 PB2: PUOV = PORTB2 • !PUD", () =>
        {
            var s = Uno(); W(s, DDRB, 0x04); W(s, SPCR, 0x40);
            W(s, PORTB, 0x04); Pull(s, 'B', 2, true, "PORTB2 1");
            W(s, MCUCR, 0x10); Pull(s, 'B', 2, false, "PUD");
        });
        yield return Row("T14_5_PB2_DDOE", "Table 14-5 PB2: DDOE = SPE • !MSTR", () =>
        {
            var s = Uno(); W(s, DDRB, 0x04); W(s, SPCR, 0x40); NotDriven(s, 'B', 2, "slave: input whatever DDB2");
        });
        yield return Row("T14_5_PB2_DDOV", "Table 14-5 PB2: DDOV = 0 (also against OC1B enabled)", () =>
        {
            var s = Uno(); W(s, DDRB, 0x04); W(s, SPCR, 0x40); W(s, TCCR1A, 0x30); W(s, TCCR1C, 0x40);
            NotDriven(s, 'B', 2, "slave with OC1B set: the output driver stays off");
        });
        yield return Row("T14_5_PB2_PVOE", "Table 14-5 PB2: PVOE = OC1B ENABLE", () =>
        {
            var t = Uno(); W(t, DDRB, 0x04); W(t, PORTB, 0); W(t, TCCR1A, 0x30); W(t, TCCR1C, 0x40);
            Driven(t, 'B', 2, PinState.High, "OC1B enabled: OC1B, not PORTB2");
            var o = Uno(); W(o, TCCR1A, 0x30); W(o, TCCR1C, 0x40); W(o, PORTB, 0x04);
            Pull(o, 'B', 2, true, "OC1B enabled, DDB2 0: an input, PORTB2 its pull-up (DDOE, PUOE 0)");
        });
        yield return Row("T14_5_PB2_PVOV", "Table 14-5 PB2: PVOV = OC1B", () =>
        {
            var t = Uno(); W(t, DDRB, 0x04); W(t, PORTB, 0x04); W(t, TCCR1A, 0x20); W(t, TCCR1C, 0x40);
            Driven(t, 'B', 2, PinState.Low, "OC1B 0 with PORTB2 1");
        });
        yield return Row("T14_5_PB2_DIEOE", "Table 14-5 PB2: DIEOE = PCINT2 • PCIE0", () => PcintKeepsInputInSleep('B', 2));
        yield return Row("T14_5_PB2_DIEOV", "Table 14-5 PB2: DIEOV = 1", () =>
        {
            var t = Uno(); W(t, TCCR1A, 0x30); W(t, PCMSK0, 0x04); W(t, PCICR, 1);
            Assert.That(PulseInPowerDown(t, 'B', 2).Pcifr & 1, Is.Not.Zero, "OC1B enabled and PCINT2 • PCIE0: input on");
        });
        yield return Row("T14_5_PB2_DI", "Table 14-5 PB2: DI = PCINT2 INPUT, SPI SS", () =>
        {
            var s = Uno(); W(s, SPCR, 0x40); Assert.That(PcintSees(s, 'B', 2), Is.True, "PCINT2 INPUT while the slave takes SS");
        });

        // ── Table 14-5, PB1 / OC1A / PCINT1 ──
        yield return Row("T14_5_PB1_PUOE", "Table 14-5 PB1: PUOE = 0", () =>
        {
            var t = Uno(); W(t, TCCR1A, 0xC0); W(t, TCCR1C, 0x80); PullFromPort(t, 'B', 1, "OC1A enabled");
        });
        yield return Row("T14_5_PB1_PUOV", "Table 14-5 PB1: PUOV = 0", () =>
        {
            var t = Uno(); W(t, TCCR1A, 0xC0); W(t, TCCR1C, 0x80); W(t, PORTB, 0x02); Pull(t, 'B', 1, true, "PUOE 0: PORTB1 decides, OC1A does not");
        });
        yield return Row("T14_5_PB1_DDOE", "Table 14-5 PB1: DDOE = 0", () =>
        {
            var t = Uno(); W(t, TCCR1A, 0xC0); W(t, TCCR1C, 0x80); DirectionFromDdr(t, 'B', 1, "OC1A enabled");
        });
        yield return Row("T14_5_PB1_DDOV", "Table 14-5 PB1: DDOV = 0", () =>
        {
            var t = Uno(); W(t, TCCR1A, 0xC0); W(t, TCCR1C, 0x80); NotDriven(t, 'B', 1, "OC1A 1 and DDB1 0: no output");
        });
        yield return Row("T14_5_PB1_PVOE", "Table 14-5 PB1: PVOE = OC1A ENABLE", () =>
        {
            var t = Uno(); W(t, DDRB, 0x02); W(t, PORTB, 0); W(t, TCCR1A, 0xC0); W(t, TCCR1C, 0x80);
            Driven(t, 'B', 1, PinState.High, "OC1A enabled: OC1A, not PORTB1");
            W(t, TCCR1A, 0); FollowsPort(t, 'B', 1, "COM1A 0: PORTB1");
        });
        yield return Row("T14_5_PB1_PVOV", "Table 14-5 PB1: PVOV = OC1A", () =>
        {
            var t = Uno(); W(t, DDRB, 0x02); W(t, PORTB, 0x02); W(t, TCCR1A, 0x80); W(t, TCCR1C, 0x80);
            Driven(t, 'B', 1, PinState.Low, "OC1A 0 with PORTB1 1");
        });
        yield return Row("T14_5_PB1_DIEOE", "Table 14-5 PB1: DIEOE = PCINT1 • PCIE0", () => PcintKeepsInputInSleep('B', 1));
        yield return Row("T14_5_PB1_DIEOV", "Table 14-5 PB1: DIEOV = 1", () =>
        {
            var t = Uno(); W(t, TCCR1A, 0xC0); W(t, PCMSK0, 0x02); W(t, PCICR, 1);
            Assert.That(PulseInPowerDown(t, 'B', 1).Pcifr & 1, Is.Not.Zero, "OC1A enabled and PCINT1 • PCIE0: input on");
        });
        yield return Row("T14_5_PB1_DI", "Table 14-5 PB1: DI = PCINT1 INPUT", () => Assert.That(PcintSees(Uno(), 'B', 1), Is.True));

        // ── Table 14-5, PB0 / ICP1 / PCINT0 (CKOUT unprogrammed) ──
        yield return Row("T14_5_PB0_PUOE", "Table 14-5 PB0: PUOE = 0", () =>
        {
            var t = Uno(); W(t, TCCR1B, 0x41); PullFromPort(t, 'B', 0, "Timer/Counter1 running, ICES1 set");
        });
        yield return Row("T14_5_PB0_PUOV", "Table 14-5 PB0: PUOV = 0", () =>
        {
            var t = Uno(); W(t, TCCR1B, 0xC1); W(t, PORTB, 0x01); Pull(t, 'B', 0, true, "ICNC1 and ICES1: PORTB0 decides");
        });
        yield return Row("T14_5_PB0_DDOE", "Table 14-5 PB0: DDOE = 0", () =>
        {
            var t = Uno(); W(t, TCCR1B, 0x41); DirectionFromDdr(t, 'B', 0, "input capture on");
        });
        yield return Row("T14_5_PB0_DDOV", "Table 14-5 PB0: DDOV = 0", () =>
        {
            var t = Uno(); W(t, TCCR1B, 0x41); W(t, PORTB, 1); Pull(t, 'B', 0, true, "DDB0 0: an input");
        });
        yield return Row("T14_5_PB0_PVOE", "Table 14-5 PB0: PVOE = 0", () =>
        {
            var t = Uno(); W(t, TCCR1B, 0x41); FollowsPort(t, 'B', 0, "input capture on");
        });
        yield return Row("T14_5_PB0_PVOV", "Table 14-5 PB0: PVOV = 0", () => FollowsPort(Uno(), 'B', 0, "nothing enabled"));
        yield return Row("T14_5_PB0_DIEOE", "Table 14-5 PB0: DIEOE = PCINT0 • PCIE0", () => PcintKeepsInputInSleep('B', 0));
        yield return Row("T14_5_PB0_DIEOV", "Table 14-5 PB0: DIEOV = 1", () =>
        {
            var t = Uno(); W(t, TCCR1B, 0x41); W(t, PCMSK0, 0x01); W(t, PCICR, 1);
            Assert.That(PulseInPowerDown(t, 'B', 0).Pcifr & 1, Is.Not.Zero, "PCINT0 • PCIE0: input on");
        });
        yield return Row("T14_5_PB0_DI", "Table 14-5 PB0: DI = PCINT0 INPUT, ICP1 INPUT", () =>
        {
            var t = Uno(); W(t, TCCR1B, 0x41); Assert.That(PcintSees(t, 'B', 0), Is.True, "PCINT0 INPUT");
            Assert.That(t.Data[0x36] & 0x20, Is.Not.Zero, "ICF1: the capture saw the rising edge (ICES1)");
        });

        // ── Table 14-7, PC6 / RESET / PCINT14 ──
        yield return Row("T14_7_PC6_PUOE", "Table 14-7 PC6: PUOE = RSTDISBL (the RESET function selected)", () =>
        {
            var r = Uno(Rc, ResetPin); W(r, MCUCR, 0x10);
            Assert.That(State(r, 'C', 6), Is.EqualTo(PinState.InputPullup), "reset pin: pulled up with PORTC6 0 and PUD 1");
            var io = Uno(); PullFromPort(io, 'C', 6, "RSTDISBL programmed: an I/O pin");
        });
        yield return Row("T14_7_PC6_PUOV", "Table 14-7 PC6: PUOV = 1", () =>
        {
            var r = Uno(Rc, ResetPin); W(r, PORTC, 0);
            Assert.That(State(r, 'C', 6), Is.EqualTo(PinState.InputPullup), "reset pin: pull-up on");
        });
        yield return Row("T14_7_PC6_DDOE", "Table 14-7 PC6: DDOE = RSTDISBL (the RESET function selected)", () =>
        {
            var r = Uno(Rc, ResetPin); W(r, DDRC, 0x40); W(r, PORTC, 0x40); NotDriven(r, 'C', 6, "reset pin: DDC6 has no effect");
            var io = Uno(); DirectionFromDdr(io, 'C', 6, "I/O pin: DDC6");
        });
        yield return Row("T14_7_PC6_DDOV", "Table 14-7 PC6: DDOV = 0", () =>
        {
            var r = Uno(Rc, ResetPin); W(r, DDRC, 0x40); NotDriven(r, 'C', 6, "reset pin: output driver off");
        });
        yield return Row("T14_7_PC6_PVOE", "Table 14-7 PC6: PVOE = 0", () => FollowsPort(Uno(), 'C', 6, "I/O pin"));
        yield return Row("T14_7_PC6_PVOV", "Table 14-7 PC6: PVOV = 0", () =>
        {
            var io = Uno(); W(io, PCMSK1, 0x40); W(io, PCICR, 2); FollowsPort(io, 'C', 6, "I/O pin with PCINT14 enabled");
        });
        yield return Row("T14_7_PC6_DI", "Table 14-7 PC6: DI = PCINT14 INPUT", () => Assert.That(PcintSees(Uno(), 'C', 6), Is.True, "RSTDISBL programmed"));

        // ── Table 14-7, PC5 / SCL and PC4 / SDA ──
        foreach (var (n, name, line) in new[] { (5, "PC5", "SCL_OUT"), (4, "PC4", "SDA_OUT") })
        {
            var bit = 1 << n;
            yield return Row($"T14_7_{name}_PUOE", $"Table 14-7 {name}: PUOE = TWEN", () =>
            {
                var t = Uno(); W(t, DDRC, bit); W(t, PORTC, bit); W(t, TWCR, 0x04);
                Pull(t, 'C', n, true, "TWEN: pull-up by PUOV though DDC is 1");
                var o = Uno(); PullFromPort(o, 'C', n, "TWEN clear");
            });
            yield return Row($"T14_7_{name}_PUOV", $"Table 14-7 {name}: PUOV = PORTC{n} • !PUD", () =>
            {
                var t = Uno(); W(t, TWCR, 0x04);
                W(t, PORTC, bit); Pull(t, 'C', n, true, "PORTC 1");
                W(t, MCUCR, 0x10); Pull(t, 'C', n, false, "PUD");
                W(t, MCUCR, 0); W(t, PORTC, 0); Pull(t, 'C', n, false, "PORTC 0");
            });
            yield return Row($"T14_7_{name}_DDOE", $"Table 14-7 {name}: DDOE = TWEN", () =>
            {
                var t = Uno(); W(t, DDRC, bit); W(t, PORTC, 0); W(t, TWCR, 0x04);
                NotDriven(t, 'C', n, "TWEN, bus idle: DDC has no effect");
            });
            yield return Row($"T14_7_{name}_DDOV", $"Table 14-7 {name}: DDOV = {line}", () =>
            {
                var t = Uno(); W(t, PORTC, 0x30);
                W(t, TWCR, 0xA4);   // TWINT | TWSTA | TWEN: a START pulls SDA, then SCL, low
                t.RunCycles(200);
                Assert.That(t.PortC.GetPinState((byte)n), Is.EqualTo(PinState.Low), $"{line} 1: driven");
            });
            yield return Row($"T14_7_{name}_PVOE", $"Table 14-7 {name}: PVOE = TWEN", () =>
            {
                var t = Uno(); W(t, DDRC, bit); W(t, PORTC, bit); W(t, TWCR, 0x04);
                Assert.That(State(t, 'C', n), Is.Not.EqualTo(PinState.High), "TWEN: PORTC 1 never drives the pin high");
            });
            yield return Row($"T14_7_{name}_PVOV", $"Table 14-7 {name}: PVOV = 0", () =>
            {
                var t = Uno(); W(t, PORTC, 0x30); W(t, DDRC, 0x30); W(t, TWCR, 0xA4);
                t.RunCycles(200);
                Assert.That(t.PortC.GetPinState((byte)n), Is.EqualTo(PinState.Low), "driven to 0 with PORTC 1");
            });
            yield return Row($"T14_7_{name}_DIEOE", $"Table 14-7 {name}: DIEOE = PCINT{8 + n} • PCIE1 + ADC{n}D", () =>
            {
                var d = Uno(); W(d, DIDR0, bit); d.PortC.SetPinValue((byte)n, true);
                Assert.That(Read(d, 'C', n), Is.Zero, $"ADC{n}D: input disabled awake");
                PcintKeepsInputInSleep('C', n);
            });
            yield return Row($"T14_7_{name}_DIEOV", $"Table 14-7 {name}: DIEOV = PCINT{8 + n} • PCIE1", () =>
            {
                var d = Uno(); W(d, DIDR0, bit); W(d, PCMSK1, bit); W(d, PCICR, 2); d.PortC.SetPinValue((byte)n, true);
                Assert.That(Read(d, 'C', n), Is.EqualTo(1), $"ADC{n}D with PCINT • PCIE1: input enabled");
            });
            yield return Row($"T14_7_{name}_DI", $"Table 14-7 {name}: DI = PCINT{8 + n} INPUT", () =>
            {
                var t = Uno(); W(t, TWCR, 0x04); Assert.That(PcintSees(t, 'C', n), Is.True, "with TWEN too");
            });
        }

        // ── Table 14-8, PC3..PC0 / ADC3..0 / PCINT11..8 ──
        for (var k = 3; k >= 0; k--)
        {
            var n = k;
            var bit = 1 << n;
            var name = $"PC{n}";
            ArduinoUnoSimulation AdcOn() { var u = Uno(); W(u, ADMUX, 0x40 | n); W(u, ADCSRA, 0xC7); return u; }
            yield return Row($"T14_8_{name}_PUOE", $"Table 14-8 {name}: PUOE = 0", () => PullFromPort(AdcOn(), 'C', n, $"ADC converting channel {n}"));
            yield return Row($"T14_8_{name}_PUOV", $"Table 14-8 {name}: PUOV = 0", () =>
            {
                var u = AdcOn(); W(u, PORTC, bit); Pull(u, 'C', n, true, "PORTC decides with the ADC on the channel");
            });
            yield return Row($"T14_8_{name}_DDOE", $"Table 14-8 {name}: DDOE = 0", () => DirectionFromDdr(AdcOn(), 'C', n, $"ADC converting channel {n}"));
            yield return Row($"T14_8_{name}_DDOV", $"Table 14-8 {name}: DDOV = 0", () =>
            {
                var u = AdcOn(); W(u, DIDR0, bit); W(u, PORTC, bit); NotDriven(u, 'C', n, "DDC 0 with ADC and DIDR: an input");
            });
            yield return Row($"T14_8_{name}_PVOE", $"Table 14-8 {name}: PVOE = 0", () => FollowsPort(AdcOn(), 'C', n, $"ADC converting channel {n}"));
            yield return Row($"T14_8_{name}_PVOV", $"Table 14-8 {name}: PVOV = 0", () =>
            {
                var u = AdcOn(); W(u, DIDR0, bit); FollowsPort(u, 'C', n, $"ADC{n}D set");
            });
            yield return Row($"T14_8_{name}_DIEOE", $"Table 14-8 {name}: DIEOE = PCINT{8 + n} • PCIE1 + ADC{n}D", () =>
            {
                var d = Uno(); W(d, DIDR0, bit); d.PortC.SetPinValue((byte)n, true);
                Assert.That(Read(d, 'C', n), Is.Zero, $"ADC{n}D: input disabled awake");
                PcintKeepsInputInSleep('C', n);
            });
            yield return Row($"T14_8_{name}_DIEOV", $"Table 14-8 {name}: DIEOV = PCINT{8 + n} • PCIE1", () =>
            {
                var d = Uno(); W(d, DIDR0, bit); W(d, PCMSK1, bit); W(d, PCICR, 2); d.PortC.SetPinValue((byte)n, true);
                Assert.That(Read(d, 'C', n), Is.EqualTo(1), $"ADC{n}D with PCINT • PCIE1: input enabled");
            });
            yield return Row($"T14_8_{name}_DI", $"Table 14-8 {name}: DI = PCINT{8 + n} INPUT", () => Assert.That(PcintSees(AdcOn(), 'C', n), Is.True));
        }

        // ── Table 14-10, PD7 / AIN1 / PCINT23 ──
        yield return Row("T14_10_PD7_PUOE", "Table 14-10 PD7: PUOE = 0", () => PullFromPort(Uno(), 'D', 7, "comparator on (ACD 0)"));
        yield return Row("T14_10_PD7_PUOV", "Table 14-10 PD7: PUOV = 0", () =>
        {
            var u = Uno(); W(u, PORTD, 0x80); Pull(u, 'D', 7, true, "PORTD7 decides with the comparator on");
        });
        yield return Row("T14_10_PD7_DDOE", "Table 14-10 PD7: DDOE = 0", () => DirectionFromDdr(Uno(), 'D', 7, "comparator on"));
        yield return Row("T14_10_PD7_DDOV", "Table 14-10 PD7: DDOV = 0", () =>
        {
            var u = Uno(); W(u, 0x50, 0x08); W(u, PORTD, 0x80); NotDriven(u, 'D', 7, "ACIE set, DDD7 0: an input");
        });
        yield return Row("T14_10_PD7_PVOE", "Table 14-10 PD7: PVOE = 0", () => FollowsPort(Uno(), 'D', 7, "comparator on"));
        yield return Row("T14_10_PD7_PVOV", "Table 14-10 PD7: PVOV = 0", () =>
        {
            var u = Uno(); W(u, 0x50, 0x08); W(u, TCCR2A, 0x30); W(u, TCCR2B, 0x40);
            FollowsPort(u, 'D', 7, "ACIE set, and OC2B (which the PD7 bullet of 14.3.3 names) enabled and high");
        });
        yield return Row("T14_10_PD7_DIEOE", "Table 14-10 PD7: DIEOE = PCINT23 • PCIE2", () => PcintKeepsInputInSleep('D', 7));
        yield return Row("T14_10_PD7_DIEOV", "Table 14-10 PD7: DIEOV = 1", () =>
        {
            var u = Uno(); W(u, PCMSK2, 0x80); W(u, PCICR, 4);
            Assert.That(PulseInPowerDown(u, 'D', 7).Pcifr & 4, Is.Not.Zero);
        });
        yield return Row("T14_10_PD7_DI", "Table 14-10 PD7: DI = PCINT23 INPUT", () => Assert.That(PcintSees(Uno(), 'D', 7), Is.True));

        // ── Table 14-10, PD6 / AIN0 / OC0A and PD5 / T1 / OC0B ──
        foreach (var (n, name, com, foc, oc) in new[] { (6, "PD6", 0xC0, 0x80, "OC0A"), (5, "PD5", 0x30, 0x40, "OC0B") })
        {
            var bit = 1 << n;
            var clearOnMatch = com & 0xA0;
            ArduinoUnoSimulation OcHigh() { var u = Uno(); W(u, TCCR0A, com); W(u, TCCR0B, foc); return u; }
            yield return Row($"T14_10_{name}_PUOE", $"Table 14-10 {name}: PUOE = 0", () => PullFromPort(OcHigh(), 'D', n, $"{oc} enabled"));
            yield return Row($"T14_10_{name}_PUOV", $"Table 14-10 {name}: PUOV = 0", () =>
            {
                var u = OcHigh(); W(u, PORTD, bit); Pull(u, 'D', n, true, $"PORTD decides with {oc} enabled");
            });
            yield return Row($"T14_10_{name}_DDOE", $"Table 14-10 {name}: DDOE = 0", () => DirectionFromDdr(OcHigh(), 'D', n, $"{oc} enabled"));
            yield return Row($"T14_10_{name}_DDOV", $"Table 14-10 {name}: DDOV = 0", () => NotDriven(OcHigh(), 'D', n, $"{oc} 1, DDD 0: no output"));
            yield return Row($"T14_10_{name}_PVOE", $"Table 14-10 {name}: PVOE = {oc} ENABLE", () =>
            {
                var u = OcHigh(); W(u, DDRD, bit); W(u, PORTD, 0); Driven(u, 'D', n, PinState.High, $"{oc} enabled: {oc}, not PORTD");
                W(u, TCCR0A, 0); FollowsPort(u, 'D', n, "COM 0: PORTD");
            });
            yield return Row($"T14_10_{name}_PVOV", $"Table 14-10 {name}: PVOV = {oc}", () =>
            {
                var u = Uno(); W(u, DDRD, bit); W(u, PORTD, bit); W(u, TCCR0A, clearOnMatch); W(u, TCCR0B, foc);
                Driven(u, 'D', n, PinState.Low, $"{oc} 0 with PORTD 1");
            });
            yield return Row($"T14_10_{name}_DIEOE", $"Table 14-10 {name}: DIEOE = PCINT{16 + n} • PCIE2", () => PcintKeepsInputInSleep('D', n));
            yield return Row($"T14_10_{name}_DIEOV", $"Table 14-10 {name}: DIEOV = 1", () =>
            {
                var u = OcHigh(); W(u, PCMSK2, bit); W(u, PCICR, 4);
                Assert.That(PulseInPowerDown(u, 'D', n).Pcifr & 4, Is.Not.Zero, $"{oc} enabled and PCINT • PCIE2: input on");
            });
        }
        yield return Row("T14_10_PD6_DI", "Table 14-10 PD6: DI = PCINT22 INPUT", () => Assert.That(PcintSees(Uno(), 'D', 6), Is.True));
        yield return Row("T14_10_PD5_DI", "Table 14-10 PD5: DI = PCINT21 INPUT, T1 INPUT", () =>
        {
            var u = Uno(); W(u, TCCR1B, 0x07);   // Timer/Counter1 clocked by T1, rising edge
            Assert.That(PcintSees(u, 'D', 5), Is.True, "PCINT21 INPUT");
            Assert.That(u.Cpu.ReadData(0x84), Is.EqualTo(1), "TCNT1: the T1 input counted the rising edge");
        });

        // ── Table 14-10, PD4 / XCK / T0 / PCINT20 ──
        yield return Row("T14_10_PD4_PUOE", "Table 14-10 PD4: PUOE = 0", () =>
        {
            var u = Uno(); W(u, UCSR0C, 0x46); PullFromPort(u, 'D', 4, "synchronous USART (UMSEL 01), slave clock");
        });
        yield return Row("T14_10_PD4_PUOV", "Table 14-10 PD4: PUOV = 0", () =>
        {
            var u = Uno(); W(u, UCSR0C, 0x46); W(u, PORTD, 0x10); Pull(u, 'D', 4, true, "PORTD4 decides");
        });
        yield return Row("T14_10_PD4_DDOE", "Table 14-10 PD4: DDOE = 0", () =>
        {
            var u = Uno(); W(u, UCSR0C, 0x46); W(u, PORTD, 0x10); W(u, DDRD, 0x10);
            Assert.That(State(u, 'D', 4), Is.AnyOf(PinState.High, PinState.Low), "DDD4 1: driven");
            W(u, DDRD, 0); NotDriven(u, 'D', 4, "DDD4 0: an input");
        });
        yield return Row("T14_10_PD4_DDOV", "Table 14-10 PD4: DDOV = 0", () =>
        {
            var u = Uno(); W(u, UCSR0C, 0x46); W(u, UCSR0B, 0x18); NotDriven(u, 'D', 4, "USART on, DDD4 0: no output");
        });
        yield return Row("T14_10_PD4_PVOE", "Table 14-10 PD4: PVOE = UMSEL", () =>
        {
            var u = Uno(); W(u, DDRD, 0x10); W(u, PORTD, 0x10); W(u, UCSR0C, 0x46);
            // Read at once: as a synchronous master the USART clocks XCK from the next cycle on
            Assert.That(u.PortD.GetPinState(4), Is.EqualTo(PinState.Low), "UMSEL 01: XCK (idle at UCPOL 0), not PORTD4");
            W(u, UCSR0C, 0x06); Driven(u, 'D', 4, PinState.High, "UMSEL 00: PORTD4");
        });
        yield return Row("T14_10_PD4_PVOV", "Table 14-10 PD4: PVOV = XCK OUTPUT", () =>
        {
            var u = Uno(); W(u, DDRD, 0x10); W(u, PORTD, 0); W(u, UCSR0C, 0x47);
            Assert.That(u.PortD.GetPinState(4), Is.EqualTo(PinState.High), "XCK idles at UCPOL 1 with PORTD4 0");
            var edges = 0;
            u.PortD.AddListener((now, before) => edges += ((now ^ before) & 0x10) != 0 ? 1 : 0);
            u.RunCycles(20);
            Assert.That(edges, Is.GreaterThan(0), "XCK OUTPUT: the master's clock on the pin, PORTD4 0 throughout");
        });
        yield return Row("T14_10_PD4_DIEOE", "Table 14-10 PD4: DIEOE = PCINT20 • PCIE2", () => PcintKeepsInputInSleep('D', 4));
        yield return Row("T14_10_PD4_DIEOV", "Table 14-10 PD4: DIEOV = 1", () =>
        {
            var u = Uno(); W(u, UCSR0C, 0x46); W(u, PCMSK2, 0x10); W(u, PCICR, 4);
            Assert.That(PulseInPowerDown(u, 'D', 4).Pcifr & 4, Is.Not.Zero);
        });
        yield return Row("T14_10_PD4_DI", "Table 14-10 PD4: DI = PCINT20 INPUT, XCK INPUT, T0 INPUT", () =>
        {
            var u = Uno(); W(u, TCCR0B, 0x07);   // Timer/Counter0 clocked by T0, rising edge
            Assert.That(PcintSees(u, 'D', 4), Is.True, "PCINT20 INPUT");
            Assert.That(u.Cpu.ReadData(0x46), Is.EqualTo(1), "TCNT0: the T0 input counted the rising edge");
        });

        // ── Table 14-11, PD3 / INT1 / OC2B and PD2 / INT0 ──
        yield return Row("T14_11_PD3_PUOE", "Table 14-11 PD3: PUOE = 0", () =>
        {
            var u = Uno(); W(u, TCCR2A, 0x30); W(u, TCCR2B, 0x40); W(u, EIMSK, 2); PullFromPort(u, 'D', 3, "OC2B and INT1 enabled");
        });
        yield return Row("T14_11_PD3_PUOV", "Table 14-11 PD3: PUOV = 0", () =>
        {
            var u = Uno(); W(u, TCCR2A, 0x30); W(u, PORTD, 0x08); Pull(u, 'D', 3, true, "PORTD3 decides");
        });
        yield return Row("T14_11_PD3_DDOE", "Table 14-11 PD3: DDOE = 0", () =>
        {
            var u = Uno(); W(u, TCCR2A, 0x30); W(u, TCCR2B, 0x40); DirectionFromDdr(u, 'D', 3, "OC2B enabled");
        });
        yield return Row("T14_11_PD3_DDOV", "Table 14-11 PD3: DDOV = 0", () =>
        {
            var u = Uno(); W(u, TCCR2A, 0x30); W(u, TCCR2B, 0x40); NotDriven(u, 'D', 3, "OC2B 1, DDD3 0: no output");
        });
        yield return Row("T14_11_PD3_PVOE", "Table 14-11 PD3: PVOE = OC2B ENABLE", () =>
        {
            var u = Uno(); W(u, DDRD, 0x08); W(u, PORTD, 0); W(u, TCCR2A, 0x30); W(u, TCCR2B, 0x40);
            Driven(u, 'D', 3, PinState.High, "OC2B enabled: OC2B, not PORTD3");
            W(u, TCCR2A, 0); FollowsPort(u, 'D', 3, "COM2B 0: PORTD3");
        });
        yield return Row("T14_11_PD3_PVOV", "Table 14-11 PD3: PVOV = OC2B", () =>
        {
            var u = Uno(); W(u, DDRD, 0x08); W(u, PORTD, 0x08); W(u, TCCR2A, 0x20); W(u, TCCR2B, 0x40);
            Driven(u, 'D', 3, PinState.Low, "OC2B 0 with PORTD3 1");
        });
        foreach (var (n, name, intn, pcint) in new[] { (3, "PD3", 1, 19), (2, "PD2", 0, 18) })
        {
            var bit = 1 << n;
            var table = "Table 14-11";
            yield return Row($"T14_11_{name}_DIEOE", $"{table} {name}: DIEOE = INT{intn} ENABLE + PCINT{pcint} • PCIE2 (PCIE1 printed for PD2)", () =>
            {
                var e = Uno(); W(e, EICRA, 1 << (2 * intn)); W(e, EIMSK, 1 << intn);
                Assert.That(PulseInPowerDown(e, 'D', n).Eifr & (1 << intn), Is.Not.Zero, $"INT{intn} enabled (any change): input on, INTF{intn} set");
                var m = Uno(); W(m, EICRA, 1 << (2 * intn));
                Assert.That(PulseInPowerDown(m, 'D', n).Eifr & (1 << intn), Is.Zero, $"INT{intn} masked: SLEEP clamps the input");
                PcintKeepsInputInSleep('D', n);
            });
            yield return Row($"T14_11_{name}_DIEOV", $"{table} {name}: DIEOV = 1", () =>
            {
                var e = Uno(); W(e, EICRA, 3 << (2 * intn)); W(e, EIMSK, 1 << intn); W(e, PCMSK2, bit); W(e, PCICR, 4);
                var (pcifr, eifr) = PulseInPowerDown(e, 'D', n);
                Assert.That((pcifr & 4, eifr & (1 << intn)), Is.EqualTo((4, 1 << intn)), "both functions see the pin");
            });
            yield return Row($"T14_11_{name}_DI", $"{table} {name}: DI = PCINT{pcint} INPUT, INT{intn} INPUT", () =>
            {
                var u = Uno(); W(u, EICRA, 3 << (2 * intn));
                Assert.That(PcintSees(u, 'D', n), Is.True, $"PCINT{pcint} INPUT");
                Assert.That(u.Data[EIFR] & (1 << intn), Is.Not.Zero, $"INT{intn} INPUT: rising edge flagged");
            });
        }
        yield return Row("T14_11_PD2_PUOE", "Table 14-11 PD2: PUOE = 0", () =>
        {
            var u = Uno(); W(u, EIMSK, 1); PullFromPort(u, 'D', 2, "INT0 enabled");
        });
        yield return Row("T14_11_PD2_PUOV", "Table 14-11 PD2: PUOV = 0", () =>
        {
            var u = Uno(); W(u, EIMSK, 1); W(u, PORTD, 0x04); Pull(u, 'D', 2, true, "PORTD2 decides");
        });
        yield return Row("T14_11_PD2_DDOE", "Table 14-11 PD2: DDOE = 0", () =>
        {
            var u = Uno(); W(u, EIMSK, 1); DirectionFromDdr(u, 'D', 2, "INT0 enabled");
        });
        yield return Row("T14_11_PD2_DDOV", "Table 14-11 PD2: DDOV = 0", () =>
        {
            var u = Uno(); W(u, EIMSK, 1); W(u, PORTD, 0x04); NotDriven(u, 'D', 2, "INT0 enabled, DDD2 0: no output");
        });
        yield return Row("T14_11_PD2_PVOE", "Table 14-11 PD2: PVOE = 0", () =>
        {
            var u = Uno(); W(u, EIMSK, 1); W(u, EICRA, 3); FollowsPort(u, 'D', 2, "INT0 enabled");
        });
        yield return Row("T14_11_PD2_PVOV", "Table 14-11 PD2: PVOV = 0", () => FollowsPort(Uno(), 'D', 2, "nothing enabled"));

        // ── Table 14-11, PD1 / TXD ──
        yield return Row("T14_11_PD1_PUOE", "Table 14-11 PD1: PUOE = TXEN", () =>
        {
            var u = Uno(); W(u, PORTD, 0x02); W(u, UCSR0B, 0x08);
            Driven(u, 'D', 1, PinState.High, "TXEN: no pull-up input but the transmitter's output");
            var o = Uno(); PullFromPort(o, 'D', 1, "TXEN clear");
        });
        yield return Row("T14_11_PD1_PUOV", "Table 14-11 PD1: PUOV = 0", () =>
        {
            var u = Uno(); W(u, PORTD, 0x02); W(u, UCSR0B, 0x08);
            Assert.That(State(u, 'D', 1), Is.Not.EqualTo(PinState.InputPullup), "TXEN: pull-up off");
        });
        yield return Row("T14_11_PD1_DDOE", "Table 14-11 PD1: DDOE = TXEN", () =>
        {
            var u = Uno(); W(u, DDRD, 0); W(u, UCSR0B, 0x08); Driven(u, 'D', 1, PinState.High, "TXEN with DDD1 0: an output");
        });
        yield return Row("T14_11_PD1_DDOV", "Table 14-11 PD1: DDOV = 1", () =>
        {
            var u = Uno(); W(u, UCSR0B, 0x08); W(u, DDRD, 0x02); W(u, DDRD, 0);
            Driven(u, 'D', 1, PinState.High, "DDD1 written 1 then 0: still an output");
        });
        yield return Row("T14_11_PD1_PVOE", "Table 14-11 PD1: PVOE = TXEN", () =>
        {
            var u = Uno(); W(u, DDRD, 0x02); W(u, PORTD, 0); W(u, UCSR0B, 0x08);
            Driven(u, 'D', 1, PinState.High, "TXEN: TXD idles high, not PORTD1");
            W(u, UCSR0B, 0); Driven(u, 'D', 1, PinState.Low, "TXEN clear: PORTD1");
        });
        yield return Row("T14_11_PD1_PVOV", "Table 14-11 PD1: PVOV = TXD", () =>
        {
            var u = Uno(); W(u, 0xC4, 0); W(u, UCSR0B, 0x08); W(u, PORTD, 0x02); W(u, 0xC6, 0x00);
            u.RunCycles(40);
            Assert.That(u.PortD.GetPinState(1), Is.EqualTo(PinState.Low), "a 0 data bit on TXD with PORTD1 1");
        });
        yield return Row("T14_11_PD1_DIEOE", "Table 14-11 PD1: DIEOE = PCINT17 • PCIE2", () => PcintKeepsInputInSleep('D', 1));
        yield return Row("T14_11_PD1_DIEOV", "Table 14-11 PD1: DIEOV = 1", () =>
        {
            var u = Uno(); W(u, PCMSK2, 0x02); W(u, PCICR, 4);
            Assert.That(PulseInPowerDown(u, 'D', 1).Pcifr & 4, Is.Not.Zero);
        });
        yield return Row("T14_11_PD1_DI", "Table 14-11 PD1: DI = PCINT17 INPUT", () => Assert.That(PcintSees(Uno(), 'D', 1), Is.True));

        // ── Table 14-11, PD0 / RXD ──
        yield return Row("T14_11_PD0_PUOE", "Table 14-11 PD0: PUOE = RXEN", () =>
        {
            var u = Uno(); W(u, DDRD, 1); W(u, PORTD, 1); W(u, UCSR0B, 0x10); Pull(u, 'D', 0, true, "RXEN: pull-up by PUOV though DDD0 is 1");
            var o = Uno(); PullFromPort(o, 'D', 0, "RXEN clear");
        });
        yield return Row("T14_11_PD0_PUOV", "Table 14-11 PD0: PUOV = PORTD0 • !PUD", () =>
        {
            var u = Uno(); W(u, UCSR0B, 0x10);
            W(u, PORTD, 1); Pull(u, 'D', 0, true, "PORTD0 1");
            W(u, MCUCR, 0x10); Pull(u, 'D', 0, false, "PUD");
            W(u, MCUCR, 0); W(u, PORTD, 0); Pull(u, 'D', 0, false, "PORTD0 0");
        });
        yield return Row("T14_11_PD0_DDOE", "Table 14-11 PD0: DDOE = RXEN", () =>
        {
            var u = Uno(); W(u, DDRD, 1); W(u, UCSR0B, 0x10); NotDriven(u, 'D', 0, "RXEN: input whatever DDD0");
        });
        yield return Row("T14_11_PD0_DDOV", "Table 14-11 PD0: DDOV = 0", () =>
        {
            var u = Uno(); W(u, DDRD, 1); W(u, PORTD, 0); W(u, UCSR0B, 0x10); Driven(u, 'D', 0, PinState.Input, "RXEN: output driver off");
        });
        yield return Row("T14_11_PD0_PVOE", "Table 14-11 PD0: PVOE = 0", () => FollowsPort(Uno(), 'D', 0, "RXEN clear"));
        yield return Row("T14_11_PD0_PVOV", "Table 14-11 PD0: PVOV = 0", () =>
        {
            var u = Uno(); W(u, UCSR0B, 0x08); FollowsPort(u, 'D', 0, "transmitter on, receiver off");
        });
        yield return Row("T14_11_PD0_DIEOE", "Table 14-11 PD0: DIEOE = PCINT16 • PCIE2", () => PcintKeepsInputInSleep('D', 0));
        yield return Row("T14_11_PD0_DIEOV", "Table 14-11 PD0: DIEOV = 1", () =>
        {
            var u = Uno(); W(u, UCSR0B, 0x10); W(u, PCMSK2, 0x01); W(u, PCICR, 4);
            Assert.That(PulseInPowerDown(u, 'D', 0).Pcifr & 4, Is.Not.Zero, "RXEN and PCINT16 • PCIE2: input on");
        });
        yield return Row("T14_11_PD0_DI", "Table 14-11 PD0: DI = PCINT16 INPUT, RXD", () =>
        {
            var u = Uno(); W(u, UCSR0B, 0x10); Assert.That(PcintSees(u, 'D', 0), Is.True, "PCINT16 INPUT while the receiver takes RXD");
        });
    }

    [TestCase('B', 0x6B, 1, Description = "13.2.8: \"If PCINT[7:0] is cleared, pin change interrupt on the corresponding I/O pin is disabled\"")]
    [TestCase('C', 0x6C, 2, Description = "13.2.7: \"If PCINT[14:8] is cleared, pin change interrupt on the corresponding I/O pin is disabled\"")]
    [TestCase('D', 0x6D, 4, Description = "13.2.6: \"If PCINT[23:16] is cleared, pin change interrupt on the corresponding I/O pin is disabled\"")]
    public void ClearedMaskBitDisablesThePin(char port, int pcmsk, int flag)
    {
        var uno = Uno();
        W(uno, PCICR, 7);
        W(uno, pcmsk, 0xFE);   // every pin but bit 0
        var p = Port(uno, port);
        p.SetPinValue(0, false);
        uno.RunCycles(5);
        p.SetPinValue(0, true);
        uno.RunCycles(5);
        Assert.That(uno.Data[PCIFR] & flag, Is.Zero);
    }

    [TestCaseSource(nameof(Rows))]
    public void Row(Action check) => check();
}
