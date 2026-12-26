using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Each pin a fuse or a state bit takes, row by row of its port table: with DDxn and PORTxn written one, is the driver
/// off (DDOE 1, DDOV 0), is the pull-up off or forced (PUOE, PUOV), and does PINxn read a high level a host holds on the
/// pin (DIEOE, DIEOV)?
/// </summary>
[TestFixture]
public class TakenPinRowTests
{
    private static (PinState State, int Pin) Probe(AvrTestSimulation sim, GpioPort port, int pin, ushort pinRegister,
        Action<AvrTestSimulation> setup)
    {
        setup(sim);
        var ddr = (ushort)(pinRegister + 1);
        sim.Cpu.WriteData(ddr, (byte)(sim.Cpu.ReadData(ddr) | (1 << pin)));
        sim.Cpu.WriteData((ushort)(ddr + 1), (byte)(sim.Cpu.ReadData((ushort)(ddr + 1)) | (1 << pin)));
        sim.RunCycles(4);
        var state = port.GetPinState((byte)pin);
        port.SetPinValue((byte)pin, true);
        sim.RunCycles(4);
        return (state, (sim.Data[pinRegister] >> pin) & 1);
    }

    private static readonly Action<AvrTestSimulation> None = _ => { };

    [Test(Description = "ATmega328P Table 14-4, PB6 with the Uno's crystal: PUOE = DDOE = DIEOE = 1 (\"INTRC\" barred), PUOV = DDOV = 0, DIEOV = \"INTRC • AS2\" = 0; \"DDB6, PORTB6 and PINB6 will all read 0\"")]
    public void Uno_Pb6Crystal()
    {
        var uno = new ArduinoUnoSimulation();
        Assert.That(Probe(uno, uno.PortB, 6, 0x23, None), Is.EqualTo((PinState.Input, 0)));
    }

    [Test(Description = "ATmega328P Table 14-4, PB7 on the RC oscillator with AS2 and EXCLK: PUOE = DDOE = DIEOE = AS2, PUOV = DDOV = 0, DIEOV = \"(INTRC + EXTCK) • AS2\" (AS2 barred) = 0")]
    public void Uno_Pb7As2Exclk()
    {
        var uno = new ArduinoUnoSimulation();
        Assert.That(Probe(uno, uno.PortB, 7, 0x23, s =>
        {
            ((ArduinoUnoSimulation)s).SelfProgramming.LowFuse = 0xE2;
            s.Cpu.WriteData(0xB6, 0x40);
            s.Cpu.WriteData(0xB6, 0x60);
        }), Is.EqualTo((PinState.Input, 0)));
        Assert.That(uno.Data[0x24] & 0x80, Is.EqualTo(0x80), "DDB7 keeps what is written: PB7 is no clock pin with EXCLK");
    }

    [Test(Description = "ATmega328P Table 14-7, PC6 as RESET: PUOV 1, DDOV 0; \"PINC6 will all read 0\"")]
    public void Uno_Pc6Reset()
    {
        var uno = new ArduinoUnoSimulation();
        Assert.That(Probe(uno, uno.PortC, 6, 0x26, None), Is.EqualTo((PinState.InputPullup, 0)));
    }

    [Test(Description = "ATmega2560 Table 13-22, PG4 with AS2 and EXCLK: PUOE = DDOE = DIEOE = AS2, PUOV = DDOV = 0, DIEOV = EXCLK: no driver, no pull-up, the input reads the pin")]
    public void Mega_Pg4As2Exclk()
    {
        var mega = new ArduinoMegaSimulation();
        Assert.That(Probe(mega, mega.PortG, 4, 0x32, s => { s.Cpu.WriteData(0xB6, 0x40); s.Cpu.WriteData(0xB6, 0x60); }),
            Is.EqualTo((PinState.Input, 1)));
    }

    [Test(Description = "ATmega2560 Table 13-22/13-23, PG4 and PG3 with AS2 alone: every override on, PUOV = DDOV = DIEOV = 0")]
    public void Mega_Pg4Pg3As2()
    {
        var mega = new ArduinoMegaSimulation();
        Assert.That(Probe(mega, mega.PortG, 4, 0x32, s => s.Cpu.WriteData(0xB6, 0x20)), Is.EqualTo((PinState.Input, 0)), "PG4");
        var second = new ArduinoMegaSimulation();
        Assert.That(Probe(second, second.PortG, 3, 0x32, s => s.Cpu.WriteData(0xB6, 0x20)), Is.EqualTo((PinState.Input, 0)), "PG3");
    }

    [TestCase(4, PinState.InputPullup, TestName = "ATmega2560 Table 13-19, PF4 (TCK) with JTAGEN: PUOV 1, DDOV 0, DIEOV 0")]
    [TestCase(5, PinState.InputPullup, TestName = "ATmega2560 Table 13-19, PF5 (TMS) with JTAGEN: PUOV 1")]
    [TestCase(6, PinState.Input, TestName = "ATmega2560 Table 13-19, PF6 (TDO) with JTAGEN: PUOV 0, tri-stated outside a shift")]
    [TestCase(7, PinState.InputPullup, TestName = "ATmega2560 Table 13-19, PF7 (TDI) with JTAGEN: PUOV 1")]
    public void Mega_JtagPins(int pin, PinState state)
    {
        var mega = new ArduinoMegaSimulation();
        Assert.That(Probe(mega, mega.PortF, pin, 0x2F, s => ((ArduinoMegaSimulation)s).SelfProgramming.HighFuse = 0x98),
            Is.EqualTo((state, 0)));
    }

    // ATtiny25/45/85 Table 10-4 gives PB3 and PB4 no override for XTAL1, CLKI and XTAL2: the text takes the driver ("can
    // not be used as an I/O pin"), and the pull-up (PORTBn) and the digital input stay
    [TestCase(0xE0, 3, TestName = "ATtiny85 PB3 with an external clock (CLKI)")]
    [TestCase(0xFF, 3, TestName = "ATtiny85 PB3 with a crystal (XTAL1)")]
    [TestCase(0xFF, 4, TestName = "ATtiny85 PB4 with a crystal (XTAL2)")]
    public void Attiny85_ClockPins(int lowFuse, int pin)
    {
        var tiny = new ATtiny85Simulation();
        Assert.That(Probe(tiny, tiny.PortB, pin, 0x36, s => ((ATtiny85Simulation)s).SelfProgramming.LowFuse = (byte)lowFuse),
            Is.EqualTo((PinState.InputPullup, 1)));
    }

    [Test(Description = "ATtiny85 PB5 as RESET: \"Pullup is activated and output driver and digital input are deactivated\"")]
    public void Attiny85_Pb5Reset()
    {
        var tiny = new ATtiny85Simulation();
        Assert.That(Probe(tiny, tiny.PortB, 5, 0x36, None), Is.EqualTo((PinState.InputPullup, 0)));
    }

    // ATtiny24/44/84 Table 10-9: EXT_OSC (a crystal) takes PB0 and PB1 with PUOV, DDOV and DIEOV 0; EXT_CLOCK takes PB0
    // with PUOV and DDOV 0 and DIEOV "EXT_CLOCK • PWR_DOWN" (PWR_DOWN barred): the input stays on awake
    [TestCase(0xFF, 0, 0, TestName = "ATtiny84 PB0 with a crystal")]
    [TestCase(0xFF, 1, 0, TestName = "ATtiny84 PB1 with a crystal")]
    [TestCase(0xE0, 0, 1, TestName = "ATtiny84 PB0 with an external clock: the input reads the pin")]
    public void Attiny84_ClockPins(int lowFuse, int pin, int reads)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        Assert.That(Probe(tiny, tiny.PortB, pin, 0x36, s => ((ATtinyX4Simulation)s).SelfProgramming.LowFuse = (byte)lowFuse),
            Is.EqualTo((PinState.Input, reads)));
    }

    [Test(Description = "ATtiny84 Table 10-8, PB3 as RESET: PUOV 1, DDOV 0 without debugWIRE, DIEOV 0")]
    public void Attiny84_Pb3Reset()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        Assert.That(Probe(tiny, tiny.PortB, 3, 0x36, None), Is.EqualTo((PinState.InputPullup, 0)));
    }

    [Test(Description = "ATtiny13A PB5 as RESET (Table 10-4 and the Reset Logic figure), and PB3 with an external clock: no CLKI override in the table")]
    public void Attiny13_Pins()
    {
        var tiny = new ATtiny13Simulation();
        Assert.That(Probe(tiny, tiny.PortB, 5, 0x36, None), Is.EqualTo((PinState.InputPullup, 0)), "PB5");
        var clocked = new ATtiny13Simulation();
        Assert.That(Probe(clocked, clocked.PortB, 3, 0x36, s => ((ATtiny13Simulation)s).SelfProgramming.LowFuse = 0x78),
            Is.EqualTo((PinState.High, 1)), "PB3");
    }

    // ATtiny24/44/84 Table 10-9, PB0 with an external clock: DIEOE = EXT_CLOCK + EXT_OSC + (PCINT8 • PCIE1), DIEOV =
    // (EXT_CLOCK • PWR_DOWN barred) + (EXT_CLOCK barred • EXT_OSC barred • PCINT8 • PCIE1). Firmware: INT0 vector and
    // PCINT1 vector return; PCMSK1, GIMSK and MCUCR are set from the test, then SEI and SLEEP; GIFR into r20, and r21
    // counts the PCINT1 vector.
    private static string Tiny84Sleep(int gimsk, int mcucr) => $@"
            rjmp main
            reti
            reti
            inc r21
            reti
            .org 0x40
        main:
            ldi r16, 0x01
            out 0x20, r16      ; PCMSK1: PCINT8
            ldi r16, 0x70
            out 0x3A, r16      ; GIFR: clear the flags
            ldi r16, {gimsk}
            out 0x3B, r16
            ldi r16, {mcucr}
            out 0x35, r16
            sei
            sleep
            in r20, 0x3A
            break
        ";

    private static ATtinyX4Simulation ExternalClockTiny84(int gimsk, int mcucr, out bool woke)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.SelfProgramming.LowFuse = 0xE0;
        tiny.PortB.SetPinValue(0, false);
        tiny.WithAsm(Tiny84Sleep(gimsk, mcucr));
        tiny.RunCycles(300);
        Assume.That(tiny.Cpu.IsSleeping, Is.True, "asleep");
        tiny.PortB.SetPinValue(0, true);
        tiny.RunCycles(50);
        tiny.PortB.SetPinValue(0, false);
        tiny.RunCycles(50);
        woke = !tiny.Cpu.IsSleeping;
        return tiny;
    }

    [Test(Description = "ATtiny84 PB0 with an external clock in standby, PCINT8 set and PCIE1 clear: the row keeps the input on, so a pulse sets PCIF1")]
    public void Attiny84_ExternalClockInputStaysOnInStandby()
    {
        var tiny = ExternalClockTiny84(gimsk: 0x00, mcucr: 0x38, out _);
        Assert.That(tiny.Data[0x5A] & 0x20, Is.EqualTo(0x20), "PCIF1");
    }

    [Test(Description = "ATtiny84 PB0 with an external clock in power-down, PCINT8 and PCIE1 set: the row turns the input off, so a pulse sets nothing and does not wake the chip")]
    public void Attiny84_ExternalClockInputOffInPowerDown()
    {
        var tiny = ExternalClockTiny84(gimsk: 0x20, mcucr: 0x30, out var woke);
        Assert.Multiple(() =>
        {
            Assert.That(woke, Is.False, "the chip woke");
            Assert.That(tiny.Data[21], Is.Zero, "the PCINT1 vector ran");
            Assert.That(tiny.Data[0x5A] & 0x20, Is.Zero, "PCIF1");
        });
    }
}
