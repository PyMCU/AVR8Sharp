using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapter 10, fifth audit: override rows of Tables 10-2 to 10-9 that no earlier test pinned on this
/// chip (PUOV against PUD, the digital input of the timer source pins against DIDR0, the AREF pin's input, the RESET pin's input
/// with its pin change interrupt enabled).
/// </summary>
[TestFixture]
public class Audit5Attiny84PortRowTests
{
    const ushort PINA = 0x39, PINB = 0x36, DDRB = 0x37, PORTB = 0x38, MCUCR = 0x55, GIMSK = 0x5B, PCMSK0 = 0x32, PCMSK1 = 0x40;
    const ushort DIDR0 = 0x21, ADMUX = 0x27;

    static void Step(Cpu cpu, int cycles)
    {
        for (var i = 0; i < cycles; i++) { cpu.Cycles++; cpu.Tick(); }
    }

    [Test(Description = "Table 10-2 PUOV: \"If PUOE is set, the pull-up is enabled/disabled when PUOV is set/cleared, regardless of the setting of the " +
                        "DDxn, PORTxn, and PUD Register bits\"; Table 10-8 PB3: PUOE = /RSTDISBL + DEBUGWIRE_ENABLE, PUOV = 1; 10.2.2 \"Pullup is " +
                        "activated ... when the pin is used as the RESET pin\": with PUD set the RESET pin keeps its pull-up while PA0 loses its own")]
    public void ResetPinKeepsItsPullUpAgainstPud()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(0x3B, 0x01);          // PORTA0: pull-up on PA0
        cpu.WriteData(PORTB, 0x00);
        cpu.WriteData(MCUCR, 0x40);         // PUD
        Assert.Multiple(() =>
        {
            Assert.That(sim.PortB.GetPinState(3), Is.EqualTo(PinState.InputPullup), "PB3 as RESET: PUOV 1 whatever PUD and PORTB3");
            Assert.That(sim.PortA.GetPinState(0), Is.EqualTo(PinState.Input), "PA0: PUD turns its pull-up off");
        });
    }

    [Test(Description = "Table 10-8 PB3 DIEOE \"RSTDISBL + DEBUGWIRE_ENABLE + PCINT11 • PCIE1\", DIEOV \"DEBUGWIRE_ENABLE + (RSTDISBL • PCINT11 • " +
                        "PCIE1)\", printed without the bar of the other rows, against 10.2.2 \"Pullup is activated and output driver and digital input are " +
                        "deactivated when the pin is used as the RESET pin\": the emulator follows the pin's text (a choice), so with PCINT11 and PCIE1 " +
                        "set the RESET pin's PINB3 still reads 0 although its pull-up holds it high")]
    public void ResetPinInputStaysOffWithItsPinChangeInterrupt()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(PCMSK1, 0x08);
        cpu.WriteData(GIMSK, 0x20);         // PCIE1, I clear
        Step(cpu, 3);
        Assert.Multiple(() =>
        {
            Assert.That(sim.PortB.GetPinState(3), Is.EqualTo(PinState.InputPullup));
            Assert.That(cpu.ReadData(PINB) & 0x08, Is.Zero);
        });
    }

    [TestCase(false, false, 5, TestName = "T0 on PA3: every edge counts")]
    [TestCase(true, false, 0, TestName = "T0 on PA3 with ADC3D: the input is off, nothing counts")]
    [TestCase(true, true, 5, TestName = "T0 on PA3 with ADC3D and PCINT3 • PCIE0: the input is on again")]
    [Description("Table 10-5 PA3: DIEOE = (PCINT3 • PCIE0) + ADC3D, DIEOV = PCINT3 • PCIE0; Table 10-2 DI: \"This is the Digital Input to alternate " +
                 "functions. In the figure, the signal is connected to the output of the schmitt-trigger\", behind the DIEOE/DIEOV gate of Figure 10-5: " +
                 "the T0 counter source sees the pin only while the digital input is enabled")]
    public void T0SourceFollowsTheDigitalInputEnable(bool didr, bool pinChange, int counts)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        if (didr) cpu.WriteData(DIDR0, 0x08);
        if (pinChange)
        {
            cpu.WriteData(PCMSK0, 0x08);
            cpu.WriteData(GIMSK, 0x10);
        }
        cpu.WriteData(0x53, 0x07);          // TCCR0B: T0, rising edge
        Step(cpu, 6);
        var first = cpu.ReadData(0x52);
        for (var i = 0; i < 5; i++)
        {
            sim.PortA.SetPinValue(3, true);
            Step(cpu, 6);
            sim.PortA.SetPinValue(3, false);
            Step(cpu, 6);
        }
        Assert.That(cpu.ReadData(0x52) - first, Is.EqualTo(counts));
    }

    [TestCase(false, 0x20, TestName = "ICP1 on PA7: a rising edge sets ICF1")]
    [TestCase(true, 0, TestName = "ICP1 on PA7 with ADC7D: the input is off, no capture")]
    [Description("Table 10-4 PA7: DIEOE = PCINT7 • PCIE0 + ADC7D, DIEOV = PCINT7 • PCIE0, DI \"PCINT7/ICP1 Input\": with ADC7D set and the pin " +
                 "change interrupt off the input capture pin sees nothing")]
    public void Icp1FollowsTheDigitalInputEnable(bool didr, int icf1)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        if (didr) cpu.WriteData(DIDR0, 0x80);
        cpu.WriteData(0x4E, 0x41);          // TCCR1B: ICES1 (rising), clk/1
        Step(cpu, 10);
        cpu.WriteData(0x2B, 0x20);          // TIFR1: ICF1 cleared
        sim.PortA.SetPinValue(7, true);
        Step(cpu, 10);
        Assert.That(cpu.ReadData(0x2B) & 0x20, Is.EqualTo(icf1));
    }

    [Test(Description = "10.2.1 PA0 AREF: \"Pullup and output driver are disabled on PA0 when the pin is used as an external reference\"; Table 10-6 PA0: " +
                        "PUOE, DDOE, PVOE /RESET • (/REFS1 • REFS0 + REFS1 • REFS0), but DIEOE \"PCINT0 • PCIE0 + ADC0D\" has no REFS term: with REFS0 " +
                        "set the digital input stays on and PINA0 reads what drives the pin")]
    public void ArefPinKeepsItsDigitalInput()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(ADMUX, 0x40);         // REFS1:0 = 01, external AREF on PA0
        sim.PortA.SetPinValue(0, true);
        Step(cpu, 3);
        var high = cpu.ReadData(PINA) & 1;
        sim.PortA.SetPinValue(0, false);
        Step(cpu, 3);
        var low = cpu.ReadData(PINA) & 1;
        Assert.Multiple(() =>
        {
            Assert.That(high, Is.EqualTo(1));
            Assert.That(low, Is.Zero);
        });
    }

    [Test(Description = "Table 10-5 PA4: DIEOE = USISIE + (PCINT4 • PCIE0) + ADC4D, DIEOV = USISIE + (PCINT4 • PCIE0), DI \"USCK/SCL/T1/PCINT4 input\": " +
                        "with ADC4D set the T1 counter source sees nothing, and USISIE turns the input on again")]
    public void T1SourceFollowsTheDigitalInputEnable()
    {
        int Count(bool usisie)
        {
            var sim = ATtinyX4Simulation.ATtiny84();
            var cpu = sim.Cpu;
            cpu.WriteData(DIDR0, 0x10);
            if (usisie) cpu.WriteData(0x2D, 0x80);
            cpu.WriteData(0x4E, 0x07);      // TCCR1B: T1, rising edge
            Step(cpu, 6);
            var first = cpu.ReadData(0x4C);
            for (var i = 0; i < 5; i++)
            {
                sim.PortA.SetPinValue(4, true);
                Step(cpu, 6);
                sim.PortA.SetPinValue(4, false);
                Step(cpu, 6);
            }
            return cpu.ReadData(0x4C) - first;
        }
        Assert.Multiple(() =>
        {
            Assert.That(Count(false), Is.Zero, "ADC4D alone");
            Assert.That(Count(true), Is.EqualTo(5), "ADC4D with USISIE");
        });
    }

    [Test(Description = "10.2.2 PB2 CKOUT: \"It will also be output during reset\", against 6.4 \"Note that the clock will not be output during reset\": " +
                        "the emulator keeps the pin taken by the fuse through a reset (a choice), shown as a driven low, while the other pins are tri-stated")]
    public void ClockOutputPinStaysTakenThroughAReset()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = 0xA2;     // CKOUT programmed, 8 MHz RC
        sim.WithAsm(@"
            ldi r16, 0x08
            out 0x21, r16       ; WDTCSR: WDE, 16 ms
        loop:
            rjmp loop");
        sim.RunMilliseconds(1);
        var running = sim.PortB.GetPinState(2);
        for (var i = 0; i < 400 && !sim.Cpu.InReset; i++) sim.RunCycles(500);
        Assert.That(sim.Cpu.InReset, Is.True, "in the reset time-out after the watchdog reset");
        Assert.Multiple(() =>
        {
            Assert.That(running, Is.EqualTo(PinState.Low), "CKOUT running: a driven pin");
            Assert.That(sim.PortB.GetPinState(2), Is.EqualTo(PinState.Low), "CKOUT during the reset");
            Assert.That(sim.PortB.GetPinState(1), Is.EqualTo(PinState.Input), "PB1 tri-stated");
        });
    }
}
