using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>Probes of the ATtiny25/45/85 core chapters (Atmel-2586Q) written by the second audit and left uncommitted there: the sleep modes and their wake-up sources, INT0, the pin change interrupt, the stack pointer, reserved bits and the watchdog count.</summary>
[TestFixture]
public class Attiny85SecondAuditProbeTests
{
    const ushort SREG = 0x5F, SPH = 0x5E, SPL = 0x5D;
    const ushort GIMSK = 0x5B, GIFR = 0x5A, MCUCR = 0x55, MCUSR = 0x54;
    const ushort WDTCR = 0x41, PRR = 0x40, CLKPR = 0x46, PCMSK = 0x35;
    const ushort PORTB = 0x38, DDRB = 0x37, PINB = 0x36;
    const byte WDIF = 0x80, WDIE = 0x40, WDCE = 0x10, WDE = 0x08;
    const byte INT0 = 0x40, INTF0 = 0x40, PCIE = 0x20, PCIF = 0x20;
    // 2K cycles of the 128 kHz oscillator at 8 MHz: 16 ms
    const int Timeout16Ms = 128_000;

    static void Advance(AVR8Sharp.Core.Cpu cpu, int cycles)
    {
        cpu.Cycles += (ulong)cycles;
        cpu.Tick();
    }

    [Test(Description = "ATtiny85 8.4: \"The WDR – Watchdog Reset – instruction resets the Watchdog Timer. The Watchdog Timer is also " +
        "reset when it is disabled and when a Chip Reset occurs.\" A write to WDTCR that leaves it enabled (setting WDIE, as " +
        "8.5.2 asks after each interrupt) does not restart the count: the time-out comes 16 ms after the WDTCR write that enabled it")]
    public void WdtcrWriteDoesNotRestartTheCount()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        cpu.Pc = 0x20;
        cpu.WriteData(WDTCR, WDE);              // reset mode, 16 ms, no timed sequence needed to set WDE
        Advance(cpu, Timeout16Ms / 2);
        cpu.WriteData(WDTCR, WDE | WDIE);       // interrupt and reset mode: WDIE is not protected
        Advance(cpu, Timeout16Ms / 2);
        var at16 = cpu.ReadData(WDTCR) & WDIF;
        Advance(cpu, Timeout16Ms / 2);
        Assert.Multiple(() =>
        {
            Assert.That(at16, Is.EqualTo(WDIF), "the time-out 16 ms after the watchdog was enabled");
            Assert.That(cpu.ReadData(WDTCR) & WDIF, Is.EqualTo(WDIF), "control: the emulator's time-out has come by 24 ms");
        });
    }


    [Test(Description = "ATtiny85 9.3.3 INTF0: \"This flag is always cleared when INT0 is configured as a level interrupt.\"")]
    public void Intf0ReadsZeroInLevelMode()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        cpu.WriteData(MCUCR, 0x02);             // falling edge
        tiny.PortB.SetPinValue(2, true);
        Advance(cpu, 4);
        tiny.PortB.SetPinValue(2, false);
        Advance(cpu, 4);
        var edge = cpu.ReadData(GIFR);
        cpu.WriteData(MCUCR, 0x00);             // low level
        Advance(cpu, 1);
        Assert.Multiple(() =>
        {
            Assert.That(edge & INTF0, Is.EqualTo(INTF0), "the edge set INTF0");
            Assert.That(cpu.ReadData(GIFR) & INTF0, Is.Zero, "level mode");
        });
    }

    [Test(Description = "ATtiny85 9.2: \"if enabled, the interrupts will trigger even if the INT0 or PCINT[5:0] pins are configured as outputs\"")]
    public void PinChangeOnAnOutput()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        cpu.WriteData(PCMSK, 0x08);
        cpu.WriteData(GIMSK, PCIE);
        cpu.WriteData(DDRB, 0x08);
        cpu.WriteData(PORTB, 0x08);
        Advance(cpu, 4);
        Assert.That(cpu.ReadData(GIFR) & PCIF, Is.EqualTo(PCIF));
    }

    [Test(Description = "ATtiny85 4.6.1 / 23: SPH has SP9 and SP8; the stack pointer resets to RAMEND 0x025F")]
    public void StackPointerResetValue()
    {
        var cpu = new ATtiny85Simulation().Cpu;
        cpu.WriteData(SPH, 0xFF);
        var sph = cpu.ReadData(SPH);
        cpu.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(sph, Is.EqualTo(0x03));
            Assert.That(cpu.ReadData(SPH), Is.EqualTo(0x02));
            Assert.That(cpu.ReadData(SPL), Is.EqualTo(0x5F));
        });
    }

    [Test(Description = "ATtiny85 register descriptions: the reserved bits of MCUSR, PRR, CLKPR, GIMSK, GIFR, PCMSK, PORTB, DDRB read zero")]
    public void ReservedBitsReadZero()
    {
        var cpu = new ATtiny85Simulation().Cpu;
        cpu.WriteData(MCUSR, 0xFF);
        cpu.WriteData(PRR, 0xF0);
        cpu.WriteData(GIMSK, 0x9F);
        cpu.WriteData(PCMSK, 0xC0);
        cpu.WriteData(PORTB, 0xC0);
        cpu.WriteData(DDRB, 0xC0);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.ReadData(MCUSR) & 0xF0, Is.Zero);
            Assert.That(cpu.ReadData(PRR), Is.Zero);
            Assert.That(cpu.ReadData(GIMSK), Is.Zero);
            Assert.That(cpu.ReadData(PCMSK), Is.Zero);
            Assert.That(cpu.ReadData(PORTB), Is.Zero);
            Assert.That(cpu.ReadData(DDRB), Is.Zero);
        });
    }

    [Test(Description = "ATtiny85 8.5.2 WDTCR: a watchdog interrupt (WDE = 0, WDIE = 1) wakes the chip from power-down (7.1.3)")]
    public void WatchdogInterruptWakesFromPowerDown()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(@"
            rjmp main
            .org 0x18
            reti
        main:
            ldi r16, 0x40
            out 0x21, r16     ; WDTCR = WDIE
            ldi r16, 0x30
            out 0x35, r16     ; MCUCR = SE | SM1 (power-down)
            sei
            sleep
            ldi r17, 1
        loop:
            rjmp loop
        ");
        tiny.RunMilliseconds(20);
        Assert.That(tiny.Cpu.Mmio.Data[17], Is.EqualTo(1));
    }

    static ATtiny85Simulation Sleeper(string setup, string mcucr)
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(@"
            rjmp main
            .org 0x02
            reti            ; INT0
            reti            ; PCINT0
            .org 0x1A
            rjmp usi_start
            reti            ; USI_OVF
        usi_start:
            ldi r18, 0x80
            out 0x0E, r18
            reti
        main:
" + setup + @"
            ldi r16, " + mcucr + @"
            out 0x35, r16
            sei
            sleep
            ldi r17, 1
        loop:
            rjmp loop
        ");
        return tiny;
    }

    [Test(Description = "ATtiny85 7.1.3: in power-down \"an external level interrupt on INT0\" wakes the MCU")]
    public void Int0LowLevelWakesFromPowerDown()
    {
        var tiny = Sleeper("ldi r16, 0x40\n out 0x3B, r16", "0x30");
        tiny.PortB.SetPinValue(2, true);
        tiny.RunMilliseconds(1);
        Assert.That(tiny.Cpu.Mmio.Data[17], Is.Zero, "asleep");
        tiny.PortB.SetPinValue(2, false);
        tiny.RunMilliseconds(1);
        Assert.That(tiny.Cpu.Mmio.Data[17], Is.EqualTo(1));
    }

    [Test(Description = "ATtiny85 7.1.2 / Table 7-1: an INT0 edge does not wake the MCU from ADC noise reduction (only the level)")]
    public void Int0EdgeDoesNotWakeFromAdcNoiseReduction()
    {
        var tiny = Sleeper("ldi r16, 0x03\n out 0x35, r16\n ldi r16, 0x40\n out 0x3B, r16", "0x2B");
        tiny.PortB.SetPinValue(2, false);
        tiny.RunMilliseconds(1);
        tiny.PortB.SetPinValue(2, true);
        tiny.RunMilliseconds(1);
        Assert.That(tiny.Cpu.Mmio.Data[17], Is.Zero);
    }

    [Test(Description = "ATtiny85 7.1.3: \"USI start condition interupt\" wakes the MCU from power-down")]
    public void UsiStartWakesFromPowerDown()
    {
        // USISR flags cleared, then USICR = USISIE | USIWM1 (two-wire mode)
        var tiny = Sleeper("ldi r16, 0xF0\n out 0x0E, r16\n ldi r16, 0xA0\n out 0x0D, r16", "0x30");
        tiny.PortB.SetPinValue(0, true);
        tiny.PortB.SetPinValue(2, true);
        tiny.RunMilliseconds(1);
        Assert.That(tiny.Cpu.Mmio.Data[17], Is.Zero, "asleep");
        tiny.PortB.SetPinValue(0, false);  // SDA falls while SCL is high
        tiny.RunMilliseconds(0.1);
        Assert.That(tiny.Cpu.Mmio.Data[17], Is.EqualTo(1));
    }

    [Test(Description = "ATtiny85 7.1.2: ADC noise reduction halts clkI/O: a Timer0 overflow does not wake the MCU")]
    public void TimerOverflowDoesNotWakeFromAdcNoiseReduction()
    {
        // TIMSK = TOIE0, TCCR0B = clk/1
        var tiny = Sleeper("ldi r16, 0x02\n out 0x39, r16\n ldi r16, 0x01\n out 0x33, r16", "0x28");
        tiny.RunMilliseconds(1);
        Assert.That(tiny.Cpu.Mmio.Data[17], Is.Zero);
    }
}
