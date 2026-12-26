using AVR8Sharp.Core.Utils;
using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.TestKit.Boards;

/// <summary>
/// Pre-configured simulation for the <b>ATtiny13/13A</b> (avr25 core).
/// <para>
/// One GPIO port: Port B (PB0–PB5, PB5 is RESET by default). 1 KB flash, 64 B SRAM, 64 B EEPROM,
/// 9.6 MHz internal RC by default (modelled at the configured frequency).
/// </para>
/// <para>
/// Wired: Timer/Counter0 (OC0A on PB0, OC0B on PB1, T0 on PB2), INT0 on PB1, the pin change
/// interrupt on PB0–PB5, the ADC, the EEPROM, the watchdog, the clock prescaler (CLKPR), the analog
/// comparator, the power reduction register (ATtiny13A) and flash self-programming with the fuses
/// and lock bits.
/// </para>
/// </summary>
public sealed class ATtiny13Simulation : AvrTestSimulation
{
    private const int Flash = 0x0400;
    private const int Sram = 64;
    private const uint Frequency = 9_600_000;

    // One word per vector, so the vector number is the word address (iotn13.h:285-325).
    // INT0: ISC01:0 in MCUCR (0x55), INT0 bit 6 of GIMSK (0x5B), INTF0 bit 6 of GIFR (0x5A); vector 1 (iotn13.h:228-266, 285)
    private static readonly ExternalInterrupt Int0 = new(
        eicr: 0x55, iscOffset: 0, eimsk: 0x5B, eifr: 0x5A, index: 6, interrupt: 1, edgeNeedsIoClock: true);

    // Port B: PIN 0x36, DDR 0x37, PORT 0x38; PCMSK 0x35, PCIE bit 5, vector 2; PUD bit 6; DIDR0 0x34, bit n is PBn
    // (iotn13.h:98-142, 228, 266, 290)
    private static readonly GpioPortConfig PortBConfig = new(
        pin: 0x36, ddr: 0x37, port: 0x38,
        pinChange: new PinChangeInterrupt(
            pcie: 5, pcicr: 0x5B, pcifr: 0x5A, pcmsk: 0x35,
            pinChangeInterrupt: 2, mask: 0x3F, offset: 0),
        externalInterrupts: [null, Int0],
        pullUpDisable: 1 << 6,
        digitalInputDisable: 0x34, digitalInputDisableMask: 0x3F);

    // Timer/Counter0: TCCR0A 0x4F, TCCR0B 0x53, TCNT0 0x52, OCR0A 0x56, OCR0B 0x49, TIFR0 0x58, TIMSK0 0x59,
    // GTCCR 0x48 (TSM, PSR10); TOV0 bit 1, OCF0A bit 2, OCF0B bit 3 (iotn13.h:186-259).
    // OVF vector 3, COMPA 6, COMPB 7 (iotn13.h:295, 310, 315).
    private static readonly TimerConfig Timer0Config = new(
        bits: 8,
        dividers: TimerPeripheral.Timer01Dividers,
        comparatorAInterrupt: 6,
        comparatorBInterrupt: 7,
        overflowInterrupt: 3,
        tccra: 0x4F, tccrb: 0x53,
        tcnt: 0x52, ocra: 0x56, ocrb: 0x49,
        timsk: 0x59, tifr: 0x58,
        comparatorPortA: 0x38, comparatorPinA: 0,
        comparatorPortB: 0x38, comparatorPinB: 1,
        externalClockPort: 0x38, externalClockPin: 2,
        tov: 1 << 1, ocfa: 1 << 2, ocfb: 1 << 3,
        toie: 1 << 1, ociea: 1 << 2, ocieb: 1 << 3) { Gtccr = 0x48 };

    // EECR 0x3C, EEDR 0x3D, EEARL 0x3E (iotn13.h:151-164). There is no EEARH: 0x3F is reserved and reads 0.
    // EE_RDY vector 4 (iotn13.h:300). E2END 0x3F: 64 bytes (iotn13.h:335).
    private static readonly EepromConfig EepromConfig = new(
        eepromReadyInterrupt: 4,
        eecr: 0x3C, eedr: 0x3D, eearl: 0x3E, eearh: 0x3F,
        eraseCycles: 28800, writeCycles: 28800, atomicCycles: 54400);

    /// <summary>Port B — the only GPIO port (PB0–PB5).</summary>
    public GpioPort PortB { get; }

    /// <summary>Timer/Counter0 — 8-bit, OC0A on PB0, OC0B on PB1.</summary>
    public TimerPeripheral Timer0 { get; }

    /// <summary>Internal EEPROM — 64 bytes, volatile (in-memory backend).</summary>
    public EepromPeripheral Eeprom { get; }

    /// <summary>10-bit ADC: ADC0 on PB5, ADC1 on PB2, ADC2 on PB4, ADC3 on PB3. Channels read 0 V until set via <see cref="AdcPeripheral.ChannelValues"/>.</summary>
    public AdcPeripheral Adc { get; }

    /// <summary>Watchdog timer. It also owns MCUSR, which reads PORF (0x01) after construction.</summary>
    public WatchdogPeripheral Watchdog { get; }

    // The low I/O space holds ADC/USI/timer registers here, so a missing ATmega port is not detectable.
    protected override bool ChecksUnmountedPorts => false;

    /// <summary>Analog comparator (ACSR at 0x28): AIN0 is PB0, AIN1 is PB1. Set its input voltages on it.</summary>
    public AnalogComparatorPeripheral Comparator { get; }

    /// <summary>Flash self-programming (with SELFPRGEN), fuses and lock bits. The ATtiny13 cannot read its signature row.</summary>
    public SelfProgrammingPeripheral SelfProgramming { get; }

    public ATtiny13Simulation() : base(Flash, Sram, 0x60)
    {
        WithFrequency(Frequency);
        Cpu.StackLowLimit = 0x60;
        Cpu.RamStart = 0x60;
        Cpu.StackPointerBits = 8;   // No SPH
        Cpu.HasMultiplier = false;    // AVRe core: MUL and its siblings do nothing
        Cpu.SleepConfig = SleepConfig.McucrTiny;
        Cpu.OscillatorStartUpCycles = 6;    // internal RC oscillator, default start-up fuses

        AddClock(ClockPeripheral.Attiny13ClockConfig, out var clock);
        AddGpio(PortBConfig, out var pb); PortB = pb;
        AddTimer(Timer0Config, out var t0); Timer0 = t0;
        AddEeprom(EepromConfig, out var eeprom, 64); Eeprom = eeprom;
        AddAdc(AdcPeripheral.Attiny13AdcConfig, out var adc); Adc = adc;
        AddWatchdog(WatchdogPeripheral.Tiny13WatchdogConfig, out var watchdog); Watchdog = watchdog;

        Comparator = new AnalogComparatorPeripheral(Cpu, AnalogComparatorPeripheral.Attiny13Config, adc);
        // PRR (ATtiny13A): PRADC, PRTIM0
        _ = new PowerReductionPeripheral(Cpu, PowerReductionPeripheral.Attiny13Prr, adc.ClockGate, t0.ClockGate);
        SelfProgramming = new SelfProgrammingPeripheral(Cpu, SelfProgrammingPeripheral.Attiny13Config, Frequency);
        clock.FrequencyChanged += hz => SelfProgramming.FrequencyHz = hz;
        ReservedBits.Apply(Cpu.Mmio, ReservedBits.ATtiny13A);
    }
}
