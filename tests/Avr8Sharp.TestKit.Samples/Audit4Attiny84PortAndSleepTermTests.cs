using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K), fourth audit: the port A rows of Tables 10-4 and 10-5 that a choice or a fix of the third
/// pass rests on (USISIE against DIDR0, one sleep clamp per pin, one value slot per source, no SPI on PA5 and PA6), and the
/// comparator in power-down (7.4.2).
/// </summary>
[TestFixture]
public class Audit4Attiny84PortAndSleepTermTests
{
    const ushort PINA = 0x39, DDRA = 0x3A, PORTA = 0x3B, GIMSK = 0x5B, GIFR = 0x5A, PCMSK0 = 0x32, DIDR0 = 0x21;
    const ushort USICR = 0x2D, USIDR = 0x2F, TCCR1A = 0x4F, TCCR1C = 0x42;

    static void Step(Cpu cpu, int cycles)
    {
        for (var i = 0; i < cycles; i++) { cpu.Cycles++; cpu.Tick(); }
    }

    [TestCase(6, true, TestName = "PA6: USISIE keeps the input")]
    [TestCase(4, true, TestName = "PA4: USISIE keeps the input")]
    [TestCase(5, false, TestName = "PA5: no USISIE term, the input stays off")]
    [Description("Table 10-4 PA6 \"DIEOE = USISIE + (PCINT6 • PCIE0) + ADC6D\", \"DIEOV = USISIE + ...\"; Table 10-5 PA4 likewise; Table 10-4 PA5 " +
                 "\"DIEOE = PCINT5 • PCIE + ADC5D\", \"DIEOV = PCINT5 • PCIE\": with ADCnD set, USISIE turns the digital input of PA6 and PA4 on again, " +
                 "not that of PA5")]
    public void UsisieAgainstDidr0(int pin, bool kept)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.PortA.SetPinValue((byte)pin, true);
        cpu.WriteData(DIDR0, (byte)(1 << pin));
        Step(cpu, 3);
        var off = cpu.ReadData(PINA) & (1 << pin);
        cpu.WriteData(USICR, 0x80);
        Step(cpu, 3);
        var withUsisie = cpu.ReadData(PINA) & (1 << pin);
        Assert.Multiple(() =>
        {
            Assert.That(off, Is.Zero, "ADCnD alone");
            Assert.That(withUsisie != 0, Is.EqualTo(kept), "ADCnD with USISIE");
        });
    }

    [TestCase(false, false, TestName = "ADC6D, PCIE0 clear, USISIE clear: the toggle is not seen")]
    [TestCase(true, true, TestName = "ADC6D, PCIE0 clear, USISIE set: the toggle sets PCIF0")]
    [Description("Table 10-4 PA6: \"DIEOE = USISIE + (PCINT6 • PCIE0) + ADC6D\", \"DIEOV = USISIE + PCINT7 • PCIE0\" (PCINT7 read as PCINT6); DI " +
                 "\"DI/SDA/PCINT6 Input\": with ADC6D set and PCIE0 clear the pin change logic sees PA6 only while USISIE turns the input on")]
    public void Didr0InputFeedsThePinChangeLogicOnlyWhenATermEnablesIt(bool usisie, bool seen)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.PortA.SetPinValue(4, false);        // SCL low: no start condition
        cpu.WriteData(DIDR0, 0x40);
        cpu.WriteData(PCMSK0, 0x40);
        if (usisie) cpu.WriteData(USICR, 0x80);
        Step(cpu, 3);
        cpu.WriteData(GIFR, 0x30);
        Step(cpu, 3);
        sim.PortA.SetPinValue(6, true);
        Step(cpu, 4);
        sim.PortA.SetPinValue(6, false);
        Step(cpu, 4);
        Assert.That((cpu.ReadData(GIFR) & 0x10) != 0, Is.EqualTo(seen));
    }

    // the watchdog interrupt (16 ms) wakes the chip; r17 holds GIFR after the wake-up
    static ATtinyX4Simulation Sleeper(string setup)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            rjmp main
            .org 0x02
            reti            ; INT0
            reti            ; PCINT0
            reti            ; PCINT1
            reti            ; WDT
            .org 0x1E
            reti            ; USI_STR
            reti
        main:
" + setup + @"
            ldi r16, 0x40
            out 0x21, r16   ; WDTCSR: WDIE, 16 ms
            in r16, 0x35
            ori r16, 0x30
            out 0x35, r16   ; SE, power-down, ISC01:0 kept
            sei
            sleep
            in r17, 0x3A
            ldi r18, 1
        loop:
            rjmp loop
        ");
        return sim;
    }

    [TestCase("ldi r16, 0x01\n out 0x35, r16\n ldi r16, 0x40\n out 0x3B, r16\n ldi r16, 0x04\n out 0x20, r16", 1, 2, 0x20, true,
        TestName = "PB2: INT0 enabled (any change), PCINT10 set, PCIE1 clear: the pulse reaches PCIF1")]
    [TestCase("ldi r16, 0x04\n out 0x20, r16", 1, 2, 0x20, false,
        TestName = "PB2: INT0 and PCIE1 clear: clamped, no PCIF1")]
    [TestCase("ldi r16, 0x40\n out 0x12, r16\n ldi r16, 0x80\n out 0x0D, r16", 0, 6, 0x10, true,
        TestName = "PA6: USISIE set, PCINT6 set, PCIE0 clear: the pulse reaches PCIF0")]
    [TestCase("ldi r16, 0x40\n out 0x12, r16", 0, 6, 0x10, false,
        TestName = "PA6: USISIE and PCIE0 clear: clamped, no PCIF0")]
    [Description("10.1.5 \"SLEEP is overridden for port pins enabled as external interrupt pins ... SLEEP is also overridden by various other " +
                 "alternate functions\"; Table 10-8 PB2 \"DIEOE = PCINT10 • PCIE1 + INT0\" and Table 10-4 PA6 \"DIEOE = USISIE + (PCINT6 • PCIE0) + " +
                 "ADC6D\": any term of the pin's row keeps its input on in power-down, so a pulse there reaches the pin change logic although " +
                 "the pin change interrupt itself is disabled")]
    public void AnyTermOfTheRowLiftsTheSleepClamp(string setup, int port, int pin, int flag, bool seen)
    {
        var sim = Sleeper(setup);
        var gpio = port == 0 ? sim.PortA : sim.PortB;
        sim.RunMilliseconds(2);
        Assume.That(sim.Cpu.IsSleeping, Is.True);
        gpio.SetPinValue((byte)pin, true);
        sim.RunCycles(20);
        gpio.SetPinValue((byte)pin, false);
        sim.RunMilliseconds(20);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[18], Is.EqualTo(1), "woken");
            Assert.That((sim.Data[17] & flag) != 0, Is.EqualTo(seen));
        });
    }

    [Test(Description = "10.2.1 PA5/PA6 name MISO and MOSI of an SPI \"forced ... to be an input\" regardless of DDA5/DDA6, but the chip's serial " +
                        "interface is the USI and Table 10-4 has no such term: PA5 DDOE = 0, PA6 DDOE = USIWM1, so in three-wire mode DDA5 and DDA6 " +
                        "keep the directions and \"USI Three-wire mode does not override normal port functions\" on PA6")]
    public void ThreeWireModeLeavesTheDirectionsToDdra()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(USICR, 0x10);
        cpu.WriteData(DDRA, 0x40);
        cpu.WriteData(PORTA, 0x60);
        var pa5Input = sim.PortA.GetPinState(5);
        var pa6High = sim.PortA.GetPinState(6);
        cpu.WriteData(PORTA, 0x20);
        var pa6Low = sim.PortA.GetPinState(6);
        cpu.WriteData(DDRA, 0x20);
        cpu.WriteData(PORTA, 0x40);
        cpu.WriteData(USIDR, 0x80);
        var pa5Do = sim.PortA.GetPinState(5);
        var pa6Input = sim.PortA.GetPinState(6);
        Assert.Multiple(() =>
        {
            Assert.That(pa5Input, Is.EqualTo(PinState.InputPullup), "PA5 with DDA5 clear: an input with its pull-up");
            Assert.That(pa6High, Is.EqualTo(PinState.High), "PA6 with DDA6 set follows PORTA6");
            Assert.That(pa6Low, Is.EqualTo(PinState.Low));
            Assert.That(pa5Do, Is.EqualTo(PinState.High), "PA5 with DDA5 set drives DO");
            Assert.That(pa6Input, Is.EqualTo(PinState.InputPullup), "PA6 with DDA6 clear stays an input");
        });
    }

    [Test(Description = "Table 10-4 PA6: DDOE = USIWM1, DDOV = (/SDA + /PORTA6) • DDA6, PVOE = (USIWM1 • DDA6) + OC1A enable, PVOV = /(USIWM1 • DDA6) " +
                        "• OC1A: in two-wire mode with DDA6 clear the driver is off, so OC1A high does not reach the pin")]
    public void TwoWireModeWithDda6ClearKeepsOc1aOffThePin()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(TCCR1A, 0xC0);            // COM1A1:0 = 11, set on compare match
        cpu.WriteData(TCCR1C, 0x80);            // FOC1A: OC1A high
        cpu.WriteData(USICR, 0x20);             // two-wire mode
        cpu.WriteData(PORTA, 0x00);
        cpu.WriteData(DDRA, 0x00);
        var cleared = sim.PortA.GetPinState(6);
        cpu.WriteData(DDRA, 0x40);
        var set = sim.PortA.GetPinState(6);
        Assert.Multiple(() =>
        {
            Assert.That(cleared, Is.EqualTo(PinState.Input), "DDA6 clear: not driven");
            Assert.That(set, Is.EqualTo(PinState.Low), "DDA6 set, PORTA6 low: pulled low (open drain)");
        });
    }

    [TestCase(6)]
    [TestCase(4)]
    [Description("Tables 10-4 (PA6) and 10-5 (PA4) give PUOE = 0, but 14.5.4 Table 14-1, USIWM = 10: \"Pull-ups on the SDA and SCL port pin are disabled in " +
                 "Two-wire mode\": the emulator follows the USI chapter (a choice), so with DDAn clear and PORTAn set the pin floats in two-wire mode")]
    public void TwoWireModeTurnsThePullUpsOff(int pin)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(PORTA, (byte)(1 << pin));
        var before = sim.PortA.GetPinState((byte)pin);
        cpu.WriteData(USICR, 0x20);
        var twoWire = sim.PortA.GetPinState((byte)pin);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo(PinState.InputPullup));
            Assert.That(twoWire, Is.EqualTo(PinState.Input));
        });
    }

    [Test(Description = "Table 10-4 PA5: PVOE = (/USIWM1 • USIWM0) + OC1B enable, PVOV = /USIWM1 • USIWM0 • DO + (USIWM1 + /USIWM0) • OC1B: each " +
                        "source keeps its own term, so the pin goes DO, then OC1B when the USI leaves three-wire mode, then PORTA5 when OC1B is disconnected")]
    public void Pa5GivesTheValueBackSourceBySource()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(DDRA, 0x20);
        cpu.WriteData(PORTA, 0x20);
        cpu.WriteData(TCCR1A, 0x20);            // COM1B1:0 = 10, clear on compare match
        cpu.WriteData(TCCR1C, 0x40);            // FOC1B: OC1B low
        var oc1b = sim.PortA.GetPinState(5);
        cpu.WriteData(USIDR, 0x80);
        cpu.WriteData(USICR, 0x10);             // three-wire, DO = 1
        var usi = sim.PortA.GetPinState(5);
        cpu.WriteData(USICR, 0x00);
        var oc1bAgain = sim.PortA.GetPinState(5);
        cpu.WriteData(TCCR1A, 0x00);
        var port = sim.PortA.GetPinState(5);
        Assert.That(new[] { oc1b, usi, oc1bAgain, port }, Is.EqualTo(new[] { PinState.Low, PinState.High, PinState.Low, PinState.High }));
    }

    [TestCase((byte)0x30, false, TestName = "Power-down: the comparator does not wake the chip")]
    [TestCase((byte)0x20, true, TestName = "Idle: the comparator wakes the chip")]
    [Description("7.4.2 \"In the other sleep modes [than Idle and ADC Noise Reduction], the Analog Comparator is automatically disabled\"; Table 7-1 " +
                 "lists no comparator wake-up in power-down: a crossing with ACIE set wakes the CPU from idle, not from power-down")]
    public void ComparatorIsOffInPowerDown(byte mcucr, bool woken)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.Comparator.Ain0Volts = 1;
        sim.Comparator.Ain1Volts = 2;
        sim.WithAsm($@"
            rjmp main
            .org 0x18
            ldi r21, 1          ; ANA_COMP
            reti
        main:
            ldi r16, 0x08
            out 0x08, r16       ; ACIE, toggle
            ldi r16, 0x{mcucr:X2}
            out 0x35, r16
            sei
            sleep
            ldi r22, 1
        loop:
            rjmp loop");
        sim.RunCycles(200);
        Assume.That(sim.Cpu.IsSleeping, Is.True);
        sim.Comparator.Ain0Volts = 3;
        sim.Comparator.Update();
        sim.RunCycles(200);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[21] == 1, Is.EqualTo(woken), "comparator interrupt");
            Assert.That(sim.Cpu.IsSleeping, Is.EqualTo(!woken));
        });
    }
}
