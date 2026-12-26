using AVR8Sharp.Core.Utils;
using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.TestKit.Boards;

/// <summary>
/// Pre-configured simulation for the <b>ATtiny24/44/84</b> family (avr25 core).
/// <para>
/// Two GPIO ports are wired: Port A (PA0–PA7) and Port B (PB0–PB3). The variants differ only
/// in flash, SRAM and EEPROM size — use <see cref="ATtiny84"/>, <see cref="ATtiny44"/>, <see cref="ATtiny24"/>.
/// </para>
/// <para>
/// Wired: Timer/Counter0 (OC0A on PB2, OC0B on PA7, T0 on PA3), the 16-bit Timer/Counter1 (OC1A on
/// PA6, OC1B on PA5, ICP1 on PA7, T1 on PA4), INT0 on PB2, both pin change groups, the ADC, the
/// EEPROM, the watchdog, the clock prescaler (CLKPR), the USI, the analog comparator, the power
/// reduction register and flash self-programming with the fuses, lock bits and signature of the
/// chip the flash size names. 8 MHz internal RC.
/// </para>
/// </summary>
public sealed class ATtinyX4Simulation : AvrTestSimulation
{
    private const uint Frequency = 8_000_000;

    // One word per vector, so the vector number is the word address (iotnx4.h:393-476).
    // INT0: ISC01:0 in MCUCR (0x55), INT0 bit 6 of GIMSK (0x5B), INTF0 bit 6 of GIFR (0x5A); vector 1 (iotnx4.h:343-381, 393)
    private static readonly ExternalInterrupt Int0 = new(
        eicr: 0x55, iscOffset: 0, eimsk: 0x5B, eifr: 0x5A, index: 6, interrupt: 1, edgeNeedsIoClock: true);

    // Port A — PIN 0x39, DDR 0x3A, PORT 0x3B; PCINT0-7 in PCMSK0 (0x32), PCIE0 bit 4, vector 2;
    // DIDR0 (0x21) bit n is PAn (iotnx4.h:64-72, 161, 195-215, 378-381, 400)
    private static readonly GpioPortConfig PortAConfig = new(
        pin: 0x39, ddr: 0x3A, port: 0x3B,
        pinChange: new PinChangeInterrupt(
            pcie: 4, pcicr: 0x5B, pcifr: 0x5A, pcmsk: 0x32,
            pinChangeInterrupt: 2, mask: 0xFF, offset: 0),
        pullUpDisable: 1 << 6,
        digitalInputDisable: 0x21, digitalInputDisableMask: 0xFF)
    {
        // Table 10-4: PA5 "PVOV = three-wire • DO + not three-wire • OC1B", PA6 "PVOV = not (USIWM1 • DDA6) • OC1A"
        AlternateWins = 0x60,
        // USICR 0x2D: SCL on PA4, SDA on PA6 (Tables 10-4 and 10-5, "USISIE +")
        Usicr = 0x2D, UsiPins = 0x50,
    };
    // Port B — PIN 0x36, DDR 0x37, PORT 0x38 (PB3 is RESET by default); PCINT8-11 in PCMSK1 (0x40),
    // PCIE1 bit 5, vector 3 (iotnx4.h:177-193, 242, 378-381, 405)
    private static readonly GpioPortConfig PortBConfig = new(
        pin: 0x36, ddr: 0x37, port: 0x38,
        pinChange: new PinChangeInterrupt(
            pcie: 5, pcicr: 0x5B, pcifr: 0x5A, pcmsk: 0x40,
            pinChangeInterrupt: 3, mask: 0x0F, offset: 0),
        externalInterrupts: [null, null, Int0],
        pullUpDisable: 1 << 6);

    // Timer/Counter0: TCCR0A 0x50, TCCR0B 0x53, TCNT0 0x52, OCR0A 0x56, OCR0B 0x5C, TIFR0 0x58, TIMSK0 0x59,
    // GTCCR 0x43 (iotnx4.h:262, 317-335, 353, 363-371, 383). COMPA vector 9, COMPB 10, OVF 11 (iotnx4.h:439-449).
    private static readonly TimerConfig Timer0Config = new(
        bits: 8,
        dividers: TimerPeripheral.Timer01Dividers,
        comparatorAInterrupt: 9,
        comparatorBInterrupt: 10,
        overflowInterrupt: 11,
        tccra: 0x50, tccrb: 0x53,
        tcnt: 0x52, ocra: 0x56, ocrb: 0x5C,
        timsk: 0x59, tifr: 0x58,
        comparatorPortA: 0x38, comparatorPinA: 2,
        comparatorPortB: 0x3B, comparatorPinB: 7,
        externalClockPort: 0x3B, externalClockPin: 3,
        tov: 1, ocfa: 2, ocfb: 4,
        toie: 1, ociea: 2, ocieb: 4) { Gtccr = 0x43 };

    // Timer/Counter1: TCCR1A 0x4F, TCCR1B 0x4E, TCCR1C 0x42, TCNT1 0x4C, OCR1A 0x4A, OCR1B 0x48, ICR1 0x44,
    // TIFR1 0x2B, TIMSK1 0x2C, ICF1/ICIE1 bit 5 (iotnx4.h:123-133, 258-309). CAPT vector 5, COMPA 6, COMPB 7,
    // OVF 8 (iotnx4.h:417-434).
    private static readonly TimerConfig Timer1Config = new(
        bits: 16,
        dividers: TimerPeripheral.Timer01Dividers,
        captureInterrupt: 5,
        comparatorAInterrupt: 6,
        comparatorBInterrupt: 7,
        overflowInterrupt: 8,
        tccra: 0x4F, tccrb: 0x4E, tccrc: 0x42,
        tcnt: 0x4C, ocra: 0x4A, ocrb: 0x48, icr: 0x44,
        timsk: 0x2C, tifr: 0x2B,
        comparatorPortA: 0x3B, comparatorPinA: 6,
        comparatorPortB: 0x3B, comparatorPinB: 5,
        externalClockPort: 0x3B, externalClockPin: 4,
        icpPort: 0x3B, icpPin: 7,
        tov: 1, ocfa: 2, ocfb: 4, icf: 0x20,
        toie: 1, ociea: 2, ocieb: 4, icie: 0x20) { Gtccr = 0x43, Wgm13TogglesOcaInDualSlopeModes = true };

    // EECR 0x3C, EEDR 0x3D, EEARL 0x3E, EEARH 0x3F (iotnx4.h:226-240); EE_RDY vector 14 (iotnx4.h:464)
    private static readonly EepromConfig EepromConfig = new(
        eepromReadyInterrupt: 14,
        eecr: 0x3C, eedr: 0x3D, eearl: 0x3E, eearh: 0x3F,
        eraseCycles: 28800, writeCycles: 28800, atomicCycles: 54400);

    /// <summary>Port A — PA0–PA7.</summary>
    public GpioPort PortA { get; }
    /// <summary>Port B — PB0–PB3.</summary>
    public GpioPort PortB { get; }

    /// <summary>Timer/Counter0 — 8-bit, OC0A on PB2, OC0B on PA7.</summary>
    public TimerPeripheral Timer0 { get; }
    /// <summary>Timer/Counter1 — 16-bit, OC1A on PA6, OC1B on PA5, ICP1 on PA7.</summary>
    public TimerPeripheral Timer1 { get; }

    /// <summary>Internal EEPROM — 128, 256 or 512 bytes by variant, volatile (in-memory backend).</summary>
    public EepromPeripheral Eeprom { get; }

    /// <summary>10-bit ADC: ADC0–ADC7 on PA0–PA7. Channels read 0 V until set via <see cref="AdcPeripheral.ChannelValues"/>.</summary>
    public AdcPeripheral Adc { get; }

    /// <summary>Watchdog timer. It also owns MCUSR, which reads PORF (0x01) after construction.</summary>
    public WatchdogPeripheral Watchdog { get; }

    // The low I/O space holds ADC/USI/timer registers here, so a missing ATmega port is not detectable.
    protected override bool ChecksUnmountedPorts => false;

    /// <summary>USI: DI/SDA on PA6, DO on PA5, USCK/SCL on PA4. The other side of the bus is played through the pins.</summary>
    public UsiPeripheral Usi { get; }

    /// <summary>Analog comparator (ACSR at 0x28): AIN0 is PA1, AIN1 is PA2. Set its input voltages on it.</summary>
    public AnalogComparatorPeripheral Comparator { get; }

    /// <summary>Flash self-programming (with SELFPRGEN), fuses, lock bits and signature.</summary>
    public SelfProgrammingPeripheral SelfProgramming { get; }

    public ATtinyX4Simulation(int flash, int sram) : base(flash, sram, 0x60)
    {
        WithFrequency(Frequency);
        Cpu.StackLowLimit = 0x60;   // SRAM starts at 0x60 on ATtiny parts
        Cpu.RamStart = 0x60;
        Cpu.StackPointerBits = 10;   // SPH has SP9 and SP8 only
        Cpu.HasMultiplier = false;    // AVRe core: MUL and its siblings do nothing
        Cpu.SleepConfig = SleepConfig.McucrTinyX4;
        Cpu.OscillatorStartUpCycles = 6;    // internal RC oscillator, default start-up fuses

        AddClock(ClockPeripheral.AttinyX4ClockConfig, out var clock);
        AddGpio(PortAConfig, out var pa); PortA = pa;
        AddGpio(PortBConfig, out var pb); PortB = pb;
        AddTimer(Timer0Config, out var t0); Timer0 = t0;
        AddTimer(Timer1Config, out var t1); Timer1 = t1;
        // E2END is 0x7F, 0xFF and 0x1FF for the 24, 44 and 84 (iotn24.h:44, iotn44.h:45, iotn84.h:45): flash / 16
        AddEeprom(EepromConfig, out var eeprom, (uint)Math.Max(flash / 16, 1)); Eeprom = eeprom;
        AddAdc(AdcPeripheral.AttinyX4AdcConfig, out var adc); Adc = adc;
        AddWatchdog(WatchdogPeripheral.TinyX4WatchdogConfig, out var watchdog); Watchdog = watchdog;

        Usi = new UsiPeripheral(Cpu, UsiPeripheral.AttinyX4UsiConfig, t0);
        Comparator = new AnalogComparatorPeripheral(Cpu, AnalogComparatorPeripheral.AttinyX4Config, adc, t1);
        // PRR: PRADC, PRUSI, PRTIM0, PRTIM1
        _ = new PowerReductionPeripheral(Cpu, PowerReductionPeripheral.AttinyX4Prr,
            adc.ClockGate, Usi.ClockGate, t0.ClockGate, t1.ClockGate);
        // The signature and page size follow the chip, which the flash size names
        var spm = flash switch
        {
            0x0800 => SelfProgrammingPeripheral.Attiny24Config,
            0x1000 => SelfProgrammingPeripheral.Attiny44Config,
            _ => SelfProgrammingPeripheral.Attiny84Config,
        };
        SelfProgramming = new SelfProgrammingPeripheral(Cpu, spm, Frequency);
        clock.FrequencyChanged += hz => SelfProgramming.FrequencyHz = hz;
        ReservedBits.Apply(Cpu.Mmio, ReservedBits.ATtiny84);
        // EEAR8 (and EEAR7 on the 24) "is reserved and will always read zero" in the parts with less EEPROM
        Cpu.Mmio.SetImplementedBits(0x3E, (byte)(flash / 16 - 1));
        Cpu.Mmio.SetImplementedBits(0x3F, (byte)((flash / 16 - 1) >> 8));
    }

    /// <summary>ATtiny84 — 8 KB flash, 512 B SRAM, 512 B EEPROM.</summary>
    public static ATtinyX4Simulation ATtiny84() => new(0x2000, 512);
    /// <summary>ATtiny44 — 4 KB flash, 256 B SRAM, 256 B EEPROM.</summary>
    public static ATtinyX4Simulation ATtiny44() => new(0x1000, 256);
    /// <summary>ATtiny24 — 2 KB flash, 128 B SRAM, 128 B EEPROM.</summary>
    public static ATtinyX4Simulation ATtiny24() => new(0x0800, 128);
}
