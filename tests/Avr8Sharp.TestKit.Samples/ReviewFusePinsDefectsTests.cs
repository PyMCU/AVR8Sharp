using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

[TestFixture]
public class ReviewFusePinsDefectsTests
{
    // ATtiny24/44/84 PB3: "Pullup is activated and output driver and digital input are deactivated when the pin is used as
    // the RESET pin" (the ATtiny85's PB5, the ATmega328P's PC6 with its reset pull-up the same): PORTxn written 0
    [Test]
    public void ReviewResetPin_IsPulledUp_Attiny84()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        Assert.That(tiny.PortB.GetPinState(3), Is.EqualTo(PinState.InputPullup));
    }

    [Test]
    public void ReviewResetPin_IsPulledUp_Attiny85()
    {
        var tiny = new ATtiny85Simulation();
        Assert.That(tiny.PortB.GetPinState(5), Is.EqualTo(PinState.InputPullup));
    }

    [Test]
    public void ReviewResetPin_IsPulledUp_Uno()
    {
        var uno = new ArduinoUnoSimulation();
        Assert.That(uno.PortC.GetPinState(6), Is.EqualTo(PinState.InputPullup));
    }
}

/// <summary>The pull-ups the override tables give the pins the fuses and registers take, beside the RESET pins above.</summary>
[TestFixture]
public class TakenPinPullUpTests
{
    [Test(Description = "ATmega2560, JTAGEN programmed: \"the pull-up resistors on pins PF7(TDI), PF5(TMS), and PF4(TCK) will be activated\"; PF6 (TDO) has PUOV 0")]
    public void Mega_JtagPullUps()
    {
        var mega = new ArduinoMegaSimulation();
        mega.SelfProgramming.HighFuse = 0x98;
        mega.Cpu.WriteData(0x31, 0x40);   // PORTF6: its pull-up is overridden off
        Assert.Multiple(() =>
        {
            Assert.That(mega.PortF.GetPinState(7), Is.EqualTo(PinState.InputPullup), "PF7");
            Assert.That(mega.PortF.GetPinState(6), Is.EqualTo(PinState.Input), "PF6");
            Assert.That(mega.PortF.GetPinState(5), Is.EqualTo(PinState.InputPullup), "PF5");
            Assert.That(mega.PortF.GetPinState(4), Is.EqualTo(PinState.InputPullup), "PF4");
            Assert.That(mega.Data[0x2F] & 0xF0, Is.Zero, "PINF7:4: the digital input is disabled");
        });
        mega.SelfProgramming.HighFuse = 0xD8;
        Assert.That(mega.PortF.GetPinState(7), Is.EqualTo(PinState.Input), "PF7 with JTAGEN unprogrammed");
    }

    [Test(Description = "ATmega2560, AS2 set: Table 13-22 and 13-23 give PG4 and PG3 PUOV 0, whatever PORTG says")]
    public void Mega_TimerOscillatorPinsHaveNoPullUp()
    {
        var mega = new ArduinoMegaSimulation();
        mega.Cpu.WriteData(0x34, 0x18);   // PORTG4, PORTG3
        Assert.That(mega.PortG.GetPinState(4), Is.EqualTo(PinState.InputPullup), "before AS2");
        mega.Cpu.WriteData(0xB6, 0x20);
        Assert.Multiple(() =>
        {
            Assert.That(mega.PortG.GetPinState(4), Is.EqualTo(PinState.Input), "PG4");
            Assert.That(mega.PortG.GetPinState(3), Is.EqualTo(PinState.Input), "PG3");
        });
    }

    [Test(Description = "ATtiny84 on a crystal: Table 10-9 gives XTAL1 and XTAL2 PUOV 0, whatever PORTB says")]
    public void Attiny84_ClockPinsHaveNoPullUp()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.SelfProgramming.LowFuse = 0xFF;
        tiny.Cpu.WriteData(0x38, 0x03);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.Input), "PB0");
            Assert.That(tiny.PortB.GetPinState(1), Is.EqualTo(PinState.Input), "PB1");
        });
    }

    [Test(Description = "The RESET pin's pull-up shows to a port listener as a high level, while PINx reads 0")]
    public void Attiny85_ResetPullUpSeenByAListener()
    {
        var tiny = new ATtiny85Simulation();
        byte level = 0;
        tiny.PortB.AddListener((value, _) => level = value);
        tiny.Cpu.WriteData(0x37, 0x01);   // DDRB: any write tells the listener
        Assert.Multiple(() =>
        {
            Assert.That(level & 0x20, Is.EqualTo(0x20), "PB5 to a listener");
            Assert.That(tiny.Data[0x36] & 0x20, Is.Zero, "PINB5");
        });
    }
}

/// <summary>A port listener hears a taken pin's pull-up come and go, as GetPinState reports it.</summary>
[TestFixture]
public class TakenPinPullUpListenerTests
{
    [Test(Description = "A listener hears the RESET pin's pull-up go when the host programs RSTDISBL, as GetPinState does")]
    public void ReviewResetPullUp_ListenerToldOfFuseChange()
    {
        var tiny = new ATtiny85Simulation();
        byte level = 0;
        tiny.PortB.AddListener((value, _) => level = value);
        tiny.Cpu.WriteData(0x37, 0x01);   // DDRB: the listener now holds PB5 high (reset pull-up)
        Assume.That(level & 0x20, Is.EqualTo(0x20));
        tiny.SelfProgramming.HighFuse = 0x5F;   // RSTDISBL programmed: PB5 an I/O pin, PORTB5 = 0
        Assert.Multiple(() =>
        {
            Assert.That(tiny.PortB.GetPinState(5), Is.EqualTo(PinState.Input), "GetPinState");
            Assert.That(level & 0x20, Is.Zero, "listener");
        });
    }

    [Test(Description = "A listener is not called when a fuse write changes nothing it sees")]
    public void ListenerNotCalledWithoutAChange()
    {
        var tiny = new ATtiny85Simulation();
        var calls = 0;
        tiny.PortB.AddListener((_, _) => calls++);
        tiny.SelfProgramming.HighFuse = tiny.SelfProgramming.HighFuse;
        tiny.SelfProgramming.LowFuse = 0xE4;   // the 128 kHz oscillator: no pin changes hands
        Assert.That(calls, Is.Zero);
    }

    [Test(Description = "ATmega2560: setting AS2 turns the pull-ups of PG4 and PG3 off, and a listener hears it")]
    public void Mega_As2PullUpsToldToTheListener()
    {
        var mega = new ArduinoMegaSimulation();
        byte level = 0;
        mega.PortG.AddListener((value, _) => level = value);
        mega.Cpu.WriteData(0x34, 0x18);   // PORTG4 and PORTG3: pull-ups
        Assume.That(level & 0x18, Is.EqualTo(0x18));
        mega.Cpu.WriteData(0xB6, 0x20);   // AS2
        Assert.That(level & 0x18, Is.Zero, "AS2 set");
        mega.Cpu.WriteData(0xB6, 0x00);
        Assert.That(level & 0x18, Is.EqualTo(0x18), "AS2 cleared");
    }

    [Test(Description = "ATmega2560 with JTAGEN programmed: JTD written twice takes the JTAG pull-ups away, and a listener hears it")]
    public void Mega_JtdPullUpsToldToTheListener()
    {
        var mega = new ArduinoMegaSimulation();
        mega.SelfProgramming.HighFuse = 0x98;
        byte level = 0;
        mega.PortF.AddListener((value, _) => level = value);
        mega.Cpu.WriteData(0x30, 0x01);   // DDRF: PF0 an output, so the listener is told the port
        Assume.That(level & 0xF0, Is.EqualTo(0xB0));
        mega.Cpu.WriteData(0x55, 0x80);
        mega.Cpu.WriteData(0x55, 0x80);   // JTD twice within four cycles
        Assert.That(level & 0xF0, Is.Zero);
    }
}
