using AVR8Sharp.Core.Utils;
using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.TestKit.Boards;

/// <summary>
/// Pre-configured simulation for the <b>ATtiny85</b>.
/// <para>
/// Its peripherals are created automatically:
/// Port B (the only GPIO port), Timer 0, Timer 1 with its PLL, the USI, the EEPROM, the ADC, the
/// analog comparator, the watchdog, the clock prescaler (CLKPR), the power reduction register and
/// flash self-programming.
/// The ATtiny85 has no hardware USART; its serial interface is the <see cref="Usi"/>, which firmware
/// uses for SPI and I2C and whose other side is played through the pins of <see cref="PortB"/>.
/// </para>
/// <para>
/// Timer 1 note: the ATtiny85 TC1 is an 8-bit timer with its own register layout (TCCR1 with
/// CTC1, PWM1A, COM1A and CS13:CS10, plus GTCCR with PWM1B and COM1B, and OCR1C as TOP). It is
/// modelled by <see cref="AttinyTimer1Peripheral"/>, not by the generic ATmega timer.
/// </para>
/// </summary>
/// <example>
/// <code>
/// var tiny = new ATtiny85Simulation();
/// tiny.WithHex(File.ReadAllText("firmware.hex"));
///
/// tiny.RunMilliseconds(250);
///
/// tiny.PortB.Should().HavePinHigh(0);   // PB0
/// tiny.PortB.Should().HavePinLow(1);    // PB1
/// </code>
/// </example>
public sealed class ATtiny85Simulation : AvrTestSimulation
{
    // ATtiny85: 8 KB flash, 512 B SRAM, 8 MHz internal RC oscillator
    private const int Flash = 0x2000;
    private const int Sram  = 512;
    private const uint Frequency = 8_000_000;

    // ── ATtiny85 Port B config ────────────────────────────────────────────────
    // Registers: PIN 0x36, DDR 0x37, PORT 0x38
    // INT0 on PB2, PCINT0 on all pins
    private static readonly ExternalInterrupt Tiny85Int0 = new(
        eicr: 0x55, iscOffset: 0, eimsk: 0x5B, eifr: 0x5A, index: 6, interrupt: 1, edgeNeedsIoClock: true);

    private static readonly GpioPortConfig Tiny85PortBConfig = new(
        pin: 0x36, ddr: 0x37, port: 0x38,
        pinChange: new PinChangeInterrupt(
            pcie: 5, pcicr: 0x5B, pcifr: 0x5A, pcmsk: 0x35,
            pinChangeInterrupt: 2, mask: 0x3F, offset: 0),
        externalInterrupts: [null, null, Tiny85Int0],
        pullUpDisable: 1 << 6,
        digitalInputDisable: 0x34, digitalInputDisableMask: 0x3F)
    {
        // USICR 0x2D: SDA on PB0, SCL on PB2 (Table 10-5, "+ USISIE")
        Usicr = 0x2D, UsiPins = 0x05,
    };

    // ── ATtiny85 Timer 0 config ───────────────────────────────────────────────
    // 8-bit, registers at 0x48–0x53 area; one word per vector, so the vector number is the word address.
    // TIFR 0x58, TIMSK 0x59; OVF vector 5, COMPA 10, COMPB 11 (iotnx5.h:383, 412, 419)
    // GTCCR 0x4C: TSM bit 7 and PSR0 bit 0 are this timer's, the rest Timer/Counter1's (iotnx5.h:261-269)
    private static readonly TimerConfig Tiny85Timer0Config = new(
        bits: 8,
        dividers: TimerPeripheral.Timer01Dividers,
        captureInterrupt:     0,
        comparatorAInterrupt: 0x0A,
        comparatorBInterrupt: 0x0B,
        comparatorCInterrupt: 0,
        overflowInterrupt:    0x05,
        tccra: 0x4A, tccrb: 0x53, tccrc: 0x00,
        tcnt:  0x52, ocra:  0x49,  ocrb: 0x48, ocrc: 0, icr: 0,
        timsk: 0x59, tifr:  0x58,
        comparatorPortA: Tiny85PortBConfig.PORT, comparatorPinA: 0,
        comparatorPortB: Tiny85PortBConfig.PORT, comparatorPinB: 1,
        comparatorPortC: 0, comparatorPinC: 0,
        externalClockPort: Tiny85PortBConfig.PORT, externalClockPin: 2,
        tov: 2, ocfa: 16, ocfb: 8, ocfc: 0,
        toie: 2, ociea: 16, ocieb: 8, ociec: 0) { Gtccr = 0x4C, GtccrShared = true, PwmCom01OnChannelAReserved = true };

    // ── ATtiny85 Timer 1 ──────────────────────────────────────────────────────
    // TC1 is not the ATmega timer, so it has its own model (AttinyTimer1Peripheral): TCCR1 (I/O 0x30),
    // GTCCR (0x2C), TCNT1 (0x2F), OCR1A/B/C (0x2E/0x2B/0x2D), CTC1, PWM1A/B, OCR1C as TOP and
    // prescalers /1../16384. The data-space addresses are I/O + 0x20 and are the defaults of
    // AttinyTimer1Config. TIFR (0x58) and TIMSK (0x59) are shared with Timer0 through the
    // MmioController hook chain.
    private static readonly AttinyTimer1Config Tiny85Timer1Config = new(
        comparatorPort: Tiny85PortBConfig.PORT, comparatorPinA: 1, comparatorPinB: 4);

    // ── EEPROM ────────────────────────────────────────────────────────────────
    // ATtiny85: EECR=0x3C, EEDR=0x3D, EEARL=0x3E, EEARH=0x3F (I/O 0x1C..0x1F + 0x20).
    // The address is 9 bits wide, so EEARH only has bit 0; the backend ignores the other bits.
    // EE_RDY: vector 6, word address 0x06 (iotnx5.h:390)
    private static readonly EepromConfig Tiny85EepromConfig = new EepromConfig(
        eepromReadyInterrupt: 0x06,
        eecr: 0x3C, eedr: 0x3D, eearl: 0x3E, eearh: 0x3F,
        eraseCycles: 28800, writeCycles: 28800, atomicCycles: 54400);

    // ── GPIO ──────────────────────────────────────────────────────────────────
    /// <summary>
    /// Port B — the only I/O port on the ATtiny85.
    /// Pins: PB0–PB5 (PB5=RESET by default).
    /// </summary>
    public GpioPort PortB { get; }

    // ── Timers ────────────────────────────────────────────────────────────────
    /// <summary>Timer 0 — 8-bit, OC0A on PB0, OC0B on PB1.</summary>
    public TimerPeripheral Timer0 { get; }

    /// <summary>
    /// Timer 1 — 8-bit TC1 (ATtiny85-specific): Normal, CTC1 and PWM1A/PWM1B modes with
    /// OCR1C as TOP, prescalers /1 to /16384. OC1A on PB1, OC1B on PB4.
    /// </summary>
    public AttinyTimer1Peripheral Timer1 { get; }

    /// <summary>ATtiny85 internal EEPROM — 512 bytes, volatile (in-memory backend).</summary>
    public EepromPeripheral Eeprom { get; }

    /// <summary>10-bit ADC: ADC0 on PB5, ADC1 on PB2, ADC2 on PB4, ADC3 on PB3. Channels read 0 V until set via <see cref="AdcPeripheral.ChannelValues"/>.</summary>
    public AdcPeripheral Adc { get; }

    /// <summary>Watchdog timer. It also owns MCUSR, which reads PORF (0x01) after construction.</summary>
    public WatchdogPeripheral Watchdog { get; }

    // The low I/O space holds ADC/USI/timer registers here, so a missing ATmega port is not detectable.
    protected override bool ChecksUnmountedPorts => false;

    /// <summary>USI: DI/SDA on PB0, DO on PB1, USCK/SCL on PB2. The other side of the bus is played through the pins.</summary>
    public UsiPeripheral Usi { get; }

    /// <summary>Analog comparator (ACSR at 0x28): AIN0 is PB0, AIN1 is PB1. Set its input voltages on it.</summary>
    public AnalogComparatorPeripheral Comparator { get; }

    /// <summary>Flash self-programming (with SELFPRGEN), fuses, lock bits and signature.</summary>
    public SelfProgrammingPeripheral SelfProgramming { get; }

    public ATtiny85Simulation() : base(Flash, Sram, 0x60)
    {
        WithFrequency(Frequency);
        Cpu.RamStart = 0x60;
        Cpu.StackPointerBits = 10;   // SPH has SP9 and SP8 only
        Cpu.HasMultiplier = false;    // AVRe core: MUL and its siblings do nothing
        Cpu.StackLowLimit = 0x60;   // SRAM starts at 0x60 on ATtiny parts
        Cpu.SleepConfig = SleepConfig.McucrTiny;
        Cpu.OscillatorStartUpCycles = 6;    // internal RC oscillator, default start-up fuses

        AddClock(ClockPeripheral.Attiny85ClockConfig, out var clock);
        AddGpio(Tiny85PortBConfig, out var portB); PortB = portB;
        AddTimer(Tiny85Timer0Config, out var t0);  Timer0 = t0;
        Timer1 = new AttinyTimer1Peripheral(Cpu, Tiny85Timer1Config, Frequency);
        clock.FrequencyChanged += hz => Timer1.ClockFrequency = hz;
        AddEeprom(Tiny85EepromConfig, out var eeprom, 512); Eeprom = eeprom;
        AddAdc(AdcPeripheral.Attiny85AdcConfig, out var adc); Adc = adc;
        AddWatchdog(WatchdogPeripheral.Tiny85WatchdogConfig, out var watchdog); Watchdog = watchdog;

        Usi = new UsiPeripheral(Cpu, UsiPeripheral.Attiny85UsiConfig, t0);
        Comparator = new AnalogComparatorPeripheral(Cpu, AnalogComparatorPeripheral.Attiny85Config, adc);
        SelfProgramming = new SelfProgrammingPeripheral(Cpu, SelfProgrammingPeripheral.Attiny85Config, Frequency);
        clock.FrequencyChanged += hz => SelfProgramming.FrequencyHz = hz;
        // CKSEL = 0011, the ATtiny15 compatibility mode, gives Timer/Counter1 the ATtiny15's prescaler
        Timer1.Attiny15Mode = SelfProgramming.Attiny15Mode;
        SelfProgramming.Attiny15ModeChanged += mode => Timer1.Attiny15Mode = mode;
        // CKSEL = 0001, the PLL as system clock, keeps PLLE set
        Timer1.PllSystemClock = SelfProgramming.PllSystemClock;
        SelfProgramming.PllSystemClockChanged += pll => Timer1.PllSystemClock = pll;
        // The PLL runs from the RC oscillator, which OSCCAL moves (6.1.5). On that oscillator the CPU clock is it divided
        // by CLKPR, so PCK is eight CPU cycles' worth of the undivided clock; with the PLL as system clock the CPU runs
        // at PCK / 4 (Table 6-4), so the oscillator is half the undivided clock; on another clock source OSCCAL moves
        // only the PLL
        void UpdateRcOscillator() => Timer1.RcOscillatorFrequency = clock.InternalOscillator
            ? (uint)((ulong)clock.Frequency * (ulong)clock.Prescaler / (SelfProgramming.PllSystemClock ? 2UL : 1UL))
            : (uint)Math.Round(8_000_000 * clock.RcOscillatorFactor);
        UpdateRcOscillator();
        clock.FrequencyChanged += _ => UpdateRcOscillator();
        clock.RcOscillatorChanged += UpdateRcOscillator;
        SelfProgramming.PllSystemClockChanged += _ => UpdateRcOscillator();
        // PRR: PRADC, PRUSI, PRTIM0, PRTIM1
        _ = new PowerReductionPeripheral(Cpu, PowerReductionPeripheral.Attiny85Prr,
            adc.ClockGate, Usi.ClockGate, t0.ClockGate, Timer1.ClockGate);
        ReservedBits.Apply(Cpu.Mmio, ReservedBits.ATtiny85);
    }
}
