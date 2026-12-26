using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapter 10, I/O Ports, on the ATtiny84 preset: the rows of the override Tables 10-4 to 10-9
/// and section 10.1.5 that the second audit had read in the code only.
/// </summary>
[TestFixture]
public class Attiny84PortTableTests
{
    const ushort PINA = 0x39, DDRA = 0x3A, PORTA = 0x3B, PINB = 0x36, DDRB = 0x37, PORTB = 0x38;
    const ushort GIMSK = 0x5B, GIFR = 0x5A, PCMSK0 = 0x32, DIDR0 = 0x21, USICR = 0x2D, USISR = 0x2E, USIDR = 0x2F;

    static void Step(Cpu cpu, int cycles)
    {
        for (var i = 0; i < cycles; i++) { cpu.Cycles++; cpu.Tick(); }
    }

    [Test(Description = "Tables 10-4 to 10-6, DIEOE/DIEOV of PA7 to PA0: \"PCINTn • PCIE0 + ADCnD\" / \"PCINTn • PCIE0\": with ADCnD set the digital " +
                        "input is off (PINAn reads 0), and the pin's pin change interrupt enabled turns it on again (the DIEOV rows of PA6 and PA2 name " +
                        "PCINT7 and PCINT3, read as the pin's own)")]
    public void DidrDisablesTheInputUnlessThePinChangeInterruptIsOn([Range(0, 7)] int pin)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.PortA.SetPinValue((byte)pin, true);
        Step(cpu, 3);
        var enabled = cpu.ReadData(PINA);
        cpu.WriteData(DIDR0, (byte)(1 << pin));
        Step(cpu, 3);
        var disabled = cpu.ReadData(PINA);
        cpu.WriteData(PCMSK0, (byte)(1 << pin));
        cpu.WriteData(GIMSK, 0x10);
        Step(cpu, 3);
        var pinChange = cpu.ReadData(PINA);
        Assert.Multiple(() =>
        {
            Assert.That(enabled & (1 << pin), Is.Not.Zero, "input on");
            Assert.That(disabled & (1 << pin), Is.Zero, "ADCnD");
            Assert.That(pinChange & (1 << pin), Is.Not.Zero, "PCINTn • PCIE0");
        });
    }

    [TestCase(0, true)]
    [TestCase(1, false)]
    [TestCase(2, true)]
    [TestCase(3, true)]
    [Description("Table 10-4 PA5: PVOE = (/USIWM1 • USIWM0) + OC1B enable, PVOV = /USIWM1 • USIWM0 • DO + (USIWM1 + /USIWM0) • OC1B: with OC1B " +
                 "enabled and high and DO = 0, PA5 shows DO in three-wire mode (01) only, and OC1B in the other three USIWM settings")]
    public void Pa5FollowsOc1bOutsideThreeWireMode(int usiwm, bool high)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(DDRA, 0x20);
        cpu.WriteData(0x48, 20);            // OCR1BL
        cpu.WriteData(0x4F, 0x30);          // COM1B1:0 = 11, set OC1B on compare match
        cpu.WriteData(0x4E, 0x01);          // clk/1
        sim.RunCycles(100);
        cpu.WriteData(USIDR, 0x00);         // DO = 0
        cpu.WriteData(USICR, (byte)(usiwm << 4));
        Step(cpu, 3);
        Assert.That((cpu.ReadData(PINA) & 0x20) != 0, Is.EqualTo(high));
    }

    [Test(Description = "Table 10-4 PA5 after a reset: COM1B and USIWM are 0 again, so PVOE = 0 and PA5 is PORTA5's (DO and OC1B gone)")]
    public void ResetGivesPa5BackToThePort()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(DDRA, 0x20);
        cpu.WriteData(USIDR, 0x80);
        cpu.WriteData(USICR, 0x10);         // three-wire: DO = 1 on PA5
        Step(cpu, 3);
        var before = cpu.ReadData(PINA) & 0x20;
        sim.Reset();
        cpu.WriteData(DDRA, 0x20);          // PORTA5 = 0 after the reset
        Step(cpu, 3);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo(0x20), "DO drove it");
            Assert.That(cpu.ReadData(PINA) & 0x20, Is.Zero, "PORTA5 = 0 drives it");
        });
    }

    [Test(Description = "10: \"the direction of one port pin can be changed without unintentionally changing the direction of any other pin\"; an " +
                        "alternate function of one pin (OC0B on PA7) leaves the other pins of the port to PORTA")]
    public void AnAlternateFunctionLeavesTheOtherPinsToThePort()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(DDRA, 0xFF);
        cpu.WriteData(0x5C, 10);            // OCR0B
        cpu.WriteData(0x50, 0x30);          // COM0B1:0 = 11, set OC0B on match
        cpu.WriteData(0x53, 0x01);
        sim.RunCycles(300);
        cpu.WriteData(PORTA, 0x05);
        Step(cpu, 3);
        Assert.That(cpu.ReadData(PINA), Is.EqualTo(0x85), "PA7 from OC0B, the rest from PORTA");
    }

    [TestCase(3, (ushort)0x53, (ushort)0x52, TestName = "T0 on PA3")]
    [TestCase(4, (ushort)0x4E, (ushort)0x4C, TestName = "T1 on PA4")]
    [Description("10.2.1 PA3 \"T0: Timer/Counter0 counter source\", PA4 \"T1: Timer/Counter1 counter source\": rising edges on the pin count the " +
                 "timer with CSn2:0 = 111, one count per edge")]
    public void TimerCounterSourcePins(int pin, ushort tccrb, ushort tcnt)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(tccrb, 0x07);
        sim.PortA.SetPinValue((byte)pin, true);
        Step(cpu, 6);
        sim.PortA.SetPinValue((byte)pin, false);
        Step(cpu, 6);
        var first = cpu.ReadData(tcnt);
        for (var i = 0; i < 5; i++)
        {
            sim.PortA.SetPinValue((byte)pin, true);
            Step(cpu, 6);
            sim.PortA.SetPinValue((byte)pin, false);
            Step(cpu, 6);
        }
        Assert.That(cpu.ReadData(tcnt) - first, Is.EqualTo(5));
    }

    [Test(Description = "10.3.2-10.3.4: PORTA at I/O 0x1B, DDRA at 0x1A, PINA at 0x19; 10.3.5-10.3.7 PORTB 0x18, DDRB 0x17, PINB 0x16: firmware " +
                        "drives the pins through OUT and reads them back with IN")]
    public void PortRegistersAtTheirIoAddresses()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.HighFuse = 0x5F;    // RSTDISBL: PB3 is I/O
        sim.WithAsm(@"
            ldi r16, 0xFF
            out 0x1A, r16
            ldi r16, 0xA5
            out 0x1B, r16
            ldi r16, 0x0F
            out 0x17, r16
            ldi r16, 0x06
            out 0x18, r16
            nop
            in r17, 0x19
            in r18, 0x16
            in r19, 0x1B
            in r20, 0x17
            break");
        sim.RunToBreak();
        Assert.That(new[] { sim.Data[17], sim.Data[18], sim.Data[19], sim.Data[20] }, Is.EqualTo(new byte[] { 0xA5, 0x06, 0xA5, 0x0F }));
    }

    // PA0 in PCMSK0 with PCIE0 clear; the watchdog interrupt (16 ms) wakes the chip from every mode
    static ATtinyX4Simulation Sleeper(byte mcucr, string setup = "ldi r16, 0x01\n out 0x12, r16")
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
            reti            ; USI_STR: USISIF left set
            reti
        main:
" + setup + @"
            ldi r16, 0x40
            out 0x21, r16   ; WDTCSR: WDIE, 16 ms
            ldi r16, " + mcucr + @"
            out 0x35, r16
            sei
            sleep
            in r17, 0x3A
            ldi r18, 1
        loop:
            rjmp loop
        ");
        return sim;
    }

    [TestCase((byte)0x20, true, TestName = "Idle: no clamp")]
    [TestCase((byte)0x28, true, TestName = "ADC noise reduction: no clamp")]
    [TestCase((byte)0x30, false, TestName = "Power-down: clamped")]
    [TestCase((byte)0x38, false, TestName = "Standby: clamped")]
    [Description("10.1.5: \"The signal denoted SLEEP in the figure, is set by the MCU Sleep Controller in Power-down and Standby modes\"; " +
                 "7.4.6 \"In sleep modes where both the I/O clock (clkI/O) and the ADC clock (clkADC) are stopped, the input buffers of the device will " +
                 "be disabled\"; Table 10-6 PA0 DIEOV = PCINT0 • PCIE0: a pulse on PA0 (in PCMSK0, PCIE0 clear) during the sleep sets PCIF0 only " +
                 "where the input is not clamped")]
    public void TheSleepClampCoversPowerDownAndStandbyOnly(byte mcucr, bool seen)
    {
        var sim = Sleeper(mcucr);
        sim.RunMilliseconds(2);
        Assume.That(sim.Cpu.IsSleeping, Is.True);
        sim.PortA.SetPinValue(0, true);
        sim.RunCycles(20);
        sim.PortA.SetPinValue(0, false);
        sim.RunMilliseconds(20);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[18], Is.EqualTo(1), "woken by the watchdog");
            Assert.That((sim.Data[17] & 0x10) != 0, Is.EqualTo(seen));
        });
    }

    [TestCase("ldi r16, 0x40\n out 0x3B, r16", TestName = "INT0 enabled, low level")]
    [TestCase("ldi r16, 0x04\n out 0x20, r16\n ldi r16, 0x20\n out 0x3B, r16", TestName = "PCINT10 with PCIE1")]
    [Description("10.1.5 \"SLEEP is overridden for port pins enabled as external interrupt pins\"; Table 10-8 PB2 \"DIEOE = PCINT10 • PCIE1 + INT0\", " +
                 "\"DIEOV = PCINT10 • PCIE1 + INT0\": PB2 keeps its input in power-down and a low level on it wakes the chip")]
    public void Pb2KeepsItsInputInPowerDown(string setup)
    {
        var sim = Sleeper(0x30, setup);
        sim.PortB.SetPinValue(2, true);
        sim.RunMilliseconds(1);
        Assume.That(sim.Cpu.IsSleeping, Is.True);
        sim.PortB.SetPinValue(2, false);
        sim.RunMilliseconds(1);
        Assert.That(sim.Data[18], Is.EqualTo(1), "woken before the watchdog's 16 ms");
    }

    [Test(Description = "10.1.5 \"If the external interrupt request is not enabled, SLEEP is active also for these pins\": with INT0 masked (any change) " +
                        "a pulse on PB2 during power-down sets no INTF0")]
    public void MaskedInt0IsClampedInPowerDown()
    {
        var sim = Sleeper(0x31, "ldi r16, 0x40\n out 0x3A, r16");
        sim.RunMilliseconds(2);
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(20);
        sim.PortB.SetPinValue(2, false);
        sim.RunMilliseconds(20);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[18], Is.EqualTo(1), "woken by the watchdog");
            Assert.That(sim.Data[17] & 0x40, Is.Zero);
        });
    }

    [Test(Description = "10.1.5 \"If a logic high level ... is present on an asynchronous external interrupt pin configured as ... Any Logic Change ... " +
                        "the corresponding External Interrupt Flag will be set when resuming\": INT0's edges are not asynchronous on this chip (9.2, they need " +
                        "the I/O clock), so the sentence does not name it: PB2 high through power-down leaves INTF0 clear (a choice)")]
    public void HighMaskedInt0SetsNoFlagOnResuming()
    {
        var sim = Sleeper(0x31, "ldi r16, 0x40\n out 0x3A, r16");
        sim.PortB.SetPinValue(2, true);
        sim.RunMilliseconds(20);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[18], Is.EqualTo(1), "woken by the watchdog");
            Assert.That(sim.Data[17] & 0x40, Is.Zero);
        });
    }

    [TestCase("0xA0", true, TestName = "USISIE set: start condition seen")]
    [TestCase("0x20", false, TestName = "USISIE clear: SDA and SCL clamped")]
    [Description("Table 10-4 PA6 and Table 10-5 PA4: DIEOE/DIEOV = USISIE + ...; 10.1.5 \"SLEEP is also overridden by various other alternate " +
                 "functions\": in power-down a start condition on PA6/PA4 sets USISIF and wakes the chip only with USISIE set")]
    public void UsiStartInPowerDown(string usicr, bool seen)
    {
        var sim = Sleeper(0x30, "ldi r16, 0xF0\n out 0x0E, r16\n ldi r16, " + usicr + "\n out 0x0D, r16");
        sim.PortA.SetPinValue(6, true);
        sim.PortA.SetPinValue(4, true);
        sim.RunMilliseconds(1);
        Assume.That(sim.Cpu.IsSleeping, Is.True);
        sim.PortA.SetPinValue(6, false);
        sim.RunMicroseconds(100);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[18], Is.EqualTo(seen ? 1 : 0), "woken at once");
            Assert.That((sim.Cpu.ReadData(USISR) & 0x80) != 0, Is.EqualTo(seen), "USISIF");
        });
    }

    [Test(Description = "Table 10-8 PB2: PVOE = CKOUT + OC0A enable, PVOV = CKOUT • System Clock + /CKOUT • OC0A; 10.2.2 \"The system clock will be " +
                        "output if the CKOUT Fuse is programmed, regardless of the PORTB2 and DDB2 settings\": OC0A toggling does not reach PB2")]
    public void ClockOutputWinsOverOc0a()
    {
        var clockOnly = ATtinyX4Simulation.ATtiny84();
        clockOnly.SelfProgramming.LowFuse = 0xA2;     // CKOUT programmed
        var expected = clockOnly.PortB.GetPinState(2);

        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = 0xA2;
        var cpu = sim.Cpu;
        cpu.WriteData(DDRB, 0x04);
        cpu.WriteData(0x56, 10);            // OCR0A
        cpu.WriteData(0x50, 0x42);          // COM0A1:0 = 01 toggle, CTC
        cpu.WriteData(0x53, 0x01);
        var states = new List<PinState>();
        for (var i = 0; i < 6; i++)
        {
            sim.RunCycles(11);
            states.Add(sim.PortB.GetPinState(2));
        }
        Assert.That(states, Is.All.EqualTo(expected));
        Assert.That(sim.Cpu.ReadData(PINB) & 0x04, Is.Zero, "the clock output's level is not the timer's");
    }

    [TestCase((byte)0xE0, 0x0E, TestName = "External clock (CKSEL 0000): PB0 only")]
    [TestCase((byte)0xE6, 0x0C, TestName = "32 kHz crystal (CKSEL 0110): PB0 and PB1")]
    [Description("Table 10-9: PB0 PUOE/DDOE/PVOE = EXT_CLOCK + EXT_OSC, PB1 = EXT_OSC; 10.2.2 XTAL2 \"When using internal calibratable RC Oscillator " +
                 "or External clock as a Chip clock sources, PB1 serves as an ordinary I/O pin\": the pins a clock fuse takes read 0 in PINB")]
    public void ClockFusesTakeTheirPins(byte lowFuse, int free)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = lowFuse;
        sim.SelfProgramming.HighFuse = 0x5F;    // RSTDISBL: PB3 is I/O
        var cpu = sim.Cpu;
        cpu.WriteData(DDRB, 0x0F);
        cpu.WriteData(PORTB, 0x0F);
        Step(cpu, 3);
        Assert.That(cpu.ReadData(PINB), Is.EqualTo(free));
    }

    [Test(Description = "10.3.1 shows ISC01 and ISC00 as R, 9.3.1 as R/W: the emulator takes 9.3.1, so firmware selects the INT0 sense with them")]
    public void IscBitsAreWritable()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.Cpu.WriteData(0x55, 0x03);
        Assert.That(sim.Cpu.ReadData(0x55) & 0x03, Is.EqualTo(3));
    }
}
