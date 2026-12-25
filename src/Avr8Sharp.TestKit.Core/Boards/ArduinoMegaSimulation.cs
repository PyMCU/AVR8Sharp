using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Probes;

namespace Avr8Sharp.TestKit.Boards;

/// <summary>
/// Pre-configured simulation for the <b>Arduino Mega 2560</b> (ATmega2560).
/// <para>
/// Includes all 11 GPIO ports (A–L), six timers (0–5), and four USART
/// channels (Serial0–3). Each serial channel is captured in a
/// <see cref="SerialProbe"/> accessible via <see cref="Serial0"/>–<see cref="Serial3"/>.
/// </para>
/// </summary>
/// <example>
/// <code>
/// var mega = new ArduinoMegaSimulation()
///     .WithHex(File.ReadAllText("sketch.hex"));
///
/// mega.RunMilliseconds(1000);
///
/// mega.PortB.Should().HavePinHigh(7);   // digital pin 13
/// mega.Serial0.Should().Contain("Ready");
/// </code>
/// </example>
public sealed class ArduinoMegaSimulation : AvrTestSimulation
{
    // ATmega2560: 256 KB flash, 8 KB SRAM + 256 B extended I/O, 4 KB EEPROM, 16 MHz
    // Sram = 0x100 (extended I/O, 0x100-0x1FF) + 0x2000 (SRAM, 0x200-0x21FF) = 0x2100
    // Total _ram = Sram + RegisterSpace (0x100) = 0x2200, covering 0x0000–0x21FF.
    private const int Flash = 0x40000;
    private const int Sram = 0x2100;
    private const uint Frequency = 16_000_000;
    private const uint EepromSize = 4096;

    // ── ATmega2560 Timer interrupt vectors (JMP/4-byte vectors) ──────────────
    // ATmega2560 uses 4-byte JMP entries; vector N sits at byte address (N-1)×4.
    // Interrupt addresses are WORD indices (byte_address / 2) because DoInterrupt
    // sets cpu.Pc = address directly and Pc is a word index into ProgramMemory[].

    private static readonly TimerConfig Mega2560Timer0Config =
        TimerPeripheral.Timer0Config.CreateNew(
            comparatorAInterrupt: 0x2A,   // vector 22 — word addr (byte 0x54)
            comparatorBInterrupt: 0x2C,   // vector 23 — word addr (byte 0x58)
            overflowInterrupt:    0x2E);  // vector 24 — word addr (byte 0x5C)

    private static readonly TimerConfig Mega2560Timer1Config =
        TimerPeripheral.Timer1Config.CreateNew(
            captureInterrupt:     0x20,   // vector 17 — word addr (byte 0x40)
            comparatorAInterrupt: 0x22,   // vector 18 — word addr (byte 0x44)
            comparatorBInterrupt: 0x24,   // vector 19 — word addr (byte 0x48)
            comparatorCInterrupt: 0x26,   // vector 20 — word addr (byte 0x4C)
            overflowInterrupt:    0x28);  // vector 21 — word addr (byte 0x50)

    private static readonly TimerConfig Mega2560Timer2Config =
        TimerPeripheral.Timer2Config.CreateNew(
            comparatorAInterrupt: 0x1A,   // vector 14 — word addr (byte 0x34)
            comparatorBInterrupt: 0x1C,   // vector 15 — word addr (byte 0x38)
            overflowInterrupt:    0x1E);  // vector 16 — word addr (byte 0x3C)

    // Timer 3 — 16-bit, registers 0x90–0x9C, TIMSK3 0x71, TIFR3 0x38
    private static readonly TimerConfig Mega2560Timer3Config = new TimerConfig(
        bits:                 16,
        dividers:             TimerPeripheral.Timer01Dividers,
        captureInterrupt:     0x3E,   // vector 32 — word addr (byte 0x7C)
        comparatorAInterrupt: 0x40,   // vector 33 — word addr (byte 0x80)
        comparatorBInterrupt: 0x42,   // vector 34 — word addr (byte 0x84)
        comparatorCInterrupt: 0x44,   // vector 35 — word addr (byte 0x88)
        overflowInterrupt:    0x46,   // vector 36 — word addr (byte 0x8C)
        tccra: 0x90, tccrb: 0x91, tccrc: 0x92,
        tcnt:  0x94, ocra:  0x98, ocrb: 0x9A, ocrc: 0x9C, icr: 0x96,
        timsk: 0x71, tifr:  0x38,
        comparatorPortA: GpioPort.PortEConfig.PORT, comparatorPinA: 3,
        comparatorPortB: GpioPort.PortEConfig.PORT, comparatorPinB: 4,
        comparatorPortC: GpioPort.PortEConfig.PORT, comparatorPinC: 5,
        externalClockPort: GpioPort.PortEConfig.PORT, externalClockPin: 6,
        tov: 1, ocfa: 2, ocfb: 4, ocfc: 8,
        toie: 1, ociea: 2, ocieb: 4, ociec: 8);

    // Timer 4 — 16-bit, registers 0xA0–0xAC, TIMSK4 0x72, TIFR4 0x39
    private static readonly TimerConfig Mega2560Timer4Config = new TimerConfig(
        bits:                 16,
        dividers:             TimerPeripheral.Timer01Dividers,
        captureInterrupt:     0x52,   // vector 42 — word addr (byte 0xA4)
        comparatorAInterrupt: 0x54,   // vector 43 — word addr (byte 0xA8)
        comparatorBInterrupt: 0x56,   // vector 44 — word addr (byte 0xAC)
        comparatorCInterrupt: 0x58,   // vector 45 — word addr (byte 0xB0)
        overflowInterrupt:    0x5A,   // vector 46 — word addr (byte 0xB4)
        tccra: 0xA0, tccrb: 0xA1, tccrc: 0xA2,
        tcnt:  0xA4, ocra:  0xA8, ocrb: 0xAA, ocrc: 0xAC, icr: 0xA6,
        timsk: 0x72, tifr:  0x39,
        comparatorPortA: GpioPort.PortHConfig.PORT, comparatorPinA: 3,
        comparatorPortB: GpioPort.PortHConfig.PORT, comparatorPinB: 4,
        comparatorPortC: GpioPort.PortHConfig.PORT, comparatorPinC: 5,
        externalClockPort: GpioPort.PortHConfig.PORT, externalClockPin: 3,
        tov: 1, ocfa: 2, ocfb: 4, ocfc: 8,
        toie: 1, ociea: 2, ocieb: 4, ociec: 8);

    // Timer 5 — 16-bit, registers 0x120–0x12D, TIMSK5 0x73, TIFR5 0x3A
    private static readonly TimerConfig Mega2560Timer5Config = new TimerConfig(
        bits:                 16,
        dividers:             TimerPeripheral.Timer01Dividers,
        captureInterrupt:     0x5C,   // vector 47 — word addr (byte 0xB8)
        comparatorAInterrupt: 0x5E,   // vector 48 — word addr (byte 0xBC)
        comparatorBInterrupt: 0x60,   // vector 49 — word addr (byte 0xC0)
        comparatorCInterrupt: 0x62,   // vector 50 — word addr (byte 0xC4)
        overflowInterrupt:    0x64,   // vector 51 — word addr (byte 0xC8)
        tccra: 0x120, tccrb: 0x121, tccrc: 0x122,
        tcnt:  0x124, icr:   0x126,
        ocra:  0x128, ocrb:  0x12A, ocrc: 0x12C,
        timsk: 0x73,  tifr:  0x3A,
        comparatorPortA: GpioPort.PortLConfig.PORT, comparatorPinA: 3,
        comparatorPortB: GpioPort.PortLConfig.PORT, comparatorPinB: 4,
        comparatorPortC: GpioPort.PortLConfig.PORT, comparatorPinC: 5,
        externalClockPort: GpioPort.PortLConfig.PORT, externalClockPin: 2,
        tov: 1, ocfa: 2, ocfb: 4, ocfc: 8,
        toie: 1, ociea: 2, ocieb: 4, ociec: 8,
        icf: 0x20, icie: 0x20);

    // USART0 — same I/O registers as ATmega328P (0xC0–0xC6) but different interrupt vectors
    private static readonly UsartConfig Mega2560Usart0Config = new UsartConfig
    {
        RxCompleteInterrupt        = 0x32,  // Vector 26 — byte addr 0x0064
        DataRegisterEmptyInterrupt = 0x34,  // Vector 27
        TxCompleteInterrupt        = 0x36,  // Vector 28
        UCSRA = 0xC0, UCSRB = 0xC1, UCSRC = 0xC2,
        UBRRL = 0xC4, UBRRH = 0xC5, UDR   = 0xC6,
    };

    // USART1 — registers 0xC8–0xCE
    private static readonly UsartConfig Mega2560Usart1Config = new UsartConfig
    {
        RxCompleteInterrupt        = 0x48,  // Vector 37
        DataRegisterEmptyInterrupt = 0x4A,  // Vector 38
        TxCompleteInterrupt        = 0x4C,  // Vector 39
        UCSRA = 0xC8, UCSRB = 0xC9, UCSRC = 0xCA,
        UBRRL = 0xCC, UBRRH = 0xCD, UDR   = 0xCE,
    };

    // USART2 — registers 0xD0–0xD6
    private static readonly UsartConfig Mega2560Usart2Config = new UsartConfig
    {
        RxCompleteInterrupt        = 0x66,  // Vector 52 — word addr (byte 0xCC)
        DataRegisterEmptyInterrupt = 0x68,  // Vector 53 — word addr (byte 0xD0)
        TxCompleteInterrupt        = 0x6A,  // Vector 54 — word addr (byte 0xD4)
        UCSRA = 0xD0, UCSRB = 0xD1, UCSRC = 0xD2,
        UBRRL = 0xD4, UBRRH = 0xD5, UDR   = 0xD6,
    };

    // USART3 — registers 0x130–0x136
    private static readonly UsartConfig Mega2560Usart3Config = new UsartConfig
    {
        RxCompleteInterrupt        = 0x6C,  // Vector 55
        DataRegisterEmptyInterrupt = 0x6E,  // Vector 56
        TxCompleteInterrupt        = 0x70,  // Vector 57
        UCSRA = 0x130, UCSRB = 0x131, UCSRC = 0x132,
        UBRRL = 0x134, UBRRH = 0x135, UDR   = 0x136,
    };

    // EEPROM — same I/O register addresses as ATmega328P; interrupt vector differs
    // ATmega2560 EE_READY: avr-libc vect_num 30 → word addr 30×2 = 0x3C (byte 0x78).
    // (0x3A is the ADC vector, vect_num 29 — do not confuse the two.)
    private static readonly EepromConfig Mega2560EepromConfig = new EepromConfig(
        eepromReadyInterrupt: 0x3C,
        eecr: 0x3F, eedr: 0x40, eearl: 0x41, eearh: 0x42,
        eraseCycles: 28800, writeCycles: 28800, atomicCycles: 54400);

    // SPI — same I/O registers as ATmega328P (0x4C-0x4E); SPI STC is avr-libc vector 24 -> word 0x30
    private static readonly SpiConfig Mega2560SpiConfig = new SpiConfig
    {
        SpiInterrupt = 0x30,
        SPCR = 0x4c, SPSR = 0x4d, SPDR = 0x4e,
    };

    // TWI — same I/O registers as ATmega328P (0xB8-0xBD); TWI is avr-libc vector 39 -> word 0x4E
    private static readonly TwiConfig Mega2560TwiConfig = new()
    {
        TwiInterrupt = 0x4e,
        TWBR = 0xb8, TWSR = 0xb9, TWAR = 0xba, TWDR = 0xbb, TWCR = 0xbc, TWAMR = 0xbd,
    };

    // Watchdog — MCUSR 0x54 and WDTCSR 0x60 as on the ATmega328P; WDT is avr-libc vector 12 -> word 0x18
    private static readonly WatchdogConfig Mega2560WatchdogConfig = new WatchdogConfig
    {
        WatchdogInterrupt = 0x18,
        MCUSR = 0x54,
        WDTCSR = 0x60,
    };

    // ── GPIO ports ────────────────────────────────────────────────────────────
    /// <summary>Port A — digital pins 22–29.</summary>
    public GpioPort PortA { get; }
    /// <summary>Port B — digital pins 10–13, 50–53 (SPI).</summary>
    public GpioPort PortB { get; }
    /// <summary>Port C — digital pins 30–37.</summary>
    public GpioPort PortC { get; }
    /// <summary>Port D — digital pins 18–21 (USART1/3), external interrupts.</summary>
    public GpioPort PortD { get; }
    /// <summary>Port E — digital pins 0–3 (USART0, PWM).</summary>
    public GpioPort PortE { get; }
    /// <summary>Port F — analog pins A0–A7.</summary>
    public GpioPort PortF { get; }
    /// <summary>Port G — digital pins 39–41.</summary>
    public GpioPort PortG { get; }
    /// <summary>Port H — digital pins 6–9, 16–17 (USART2, PWM).</summary>
    public GpioPort PortH { get; }
    /// <summary>Port J — digital pins 14–15 (USART3).</summary>
    public GpioPort PortJ { get; }
    /// <summary>Port K — analog pins A8–A15.</summary>
    public GpioPort PortK { get; }
    /// <summary>Port L — digital pins 42–49 (PWM).</summary>
    public GpioPort PortL { get; }

    // ── Timers ────────────────────────────────────────────────────────────────
    /// <summary>Timer 0 — 8-bit, configured with ATmega2560 interrupt vectors.</summary>
    public TimerPeripheral Timer0 { get; }
    /// <summary>Timer 1 — 16-bit (with OC1C), configured with ATmega2560 interrupt vectors.</summary>
    public TimerPeripheral Timer1 { get; }
    /// <summary>Timer 2 — 8-bit async, configured with ATmega2560 interrupt vectors.</summary>
    public TimerPeripheral Timer2 { get; }
    /// <summary>Timer 3 — 16-bit, OC3A/B/C on Port E pins 3/4/5.</summary>
    public TimerPeripheral Timer3 { get; }
    /// <summary>Timer 4 — 16-bit, OC4A/B/C on Port H pins 3/4/5.</summary>
    public TimerPeripheral Timer4 { get; }
    /// <summary>Timer 5 — 16-bit, OC5A/B/C on Port L pins 3/4/5.</summary>
    public TimerPeripheral Timer5 { get; }

    // ── USART ─────────────────────────────────────────────────────────────────
    /// <summary>Captures USART0 output (TX = PE1, "Serial" in Arduino IDE).</summary>
    public SerialProbe Serial0 { get; }
    /// <summary>Captures USART1 output (TX = PD3, "Serial1" in Arduino IDE).</summary>
    public SerialProbe Serial1 { get; }
    /// <summary>Captures USART2 output (TX = PH1, "Serial2" in Arduino IDE).</summary>
    public SerialProbe Serial2 { get; }
    /// <summary>Captures USART3 output (TX = PJ1, "Serial3" in Arduino IDE).</summary>
    public SerialProbe Serial3 { get; }

    // ── EEPROM ────────────────────────────────────────────────────────────────
    /// <summary>ATmega2560 internal EEPROM — 4096 bytes, volatile (in-memory backend).</summary>
    public EepromPeripheral Eeprom { get; }

    // ── SPI / TWI / ADC / watchdog ────────────────────────────────────────────
    /// <summary>SPI peripheral (MOSI = PB2, MISO = PB3, SCK = PB1). Transfers are answered by <see cref="SpiBus"/>.</summary>
    public SpiPeripheral Spi { get; }
    /// <summary>Scripted SPI slave: records MOSI bytes, answers with queued responses or 0xFF.</summary>
    public SpiDeviceStub SpiBus { get; }
    /// <summary>TWI (I²C) peripheral (SCL = PD0, SDA = PD1). Transactions are answered by <see cref="TwiBus"/>.</summary>
    public TwiPeripheral Twi { get; }
    /// <summary>Scripted I²C slave; NACKs every address until one is added to <see cref="TwiDeviceStub.Addresses"/>.</summary>
    public TwiDeviceStub TwiBus { get; }
    /// <summary>
    /// 10-bit ADC with 16 single-ended channels (A0-A15; channels 8-15 via MUX5), the 1.1 V bandgap
    /// and GND. Differential inputs are not modelled. Channels read 0 V until set via <see cref="AdcPeripheral.ChannelValues"/>.
    /// </summary>
    public AdcPeripheral Adc { get; }
    /// <summary>Watchdog timer. It also owns MCUSR, which reads PORF (0x01) after construction.</summary>
    public WatchdogPeripheral Watchdog { get; }

    public ArduinoMegaSimulation() : base(Flash, Sram)
    {
        WithFrequency(Frequency);

        // ATmega2560 SRAM starts at 0x200 (extended I/O occupies 0x100-0x1FF); a
        // PUSH/CALL below it has overflowed the stack into the I/O/register space.
        Cpu.StackLowLimit = 0x200;

        AddGpio(GpioPort.PortAConfig, out var pA); PortA = pA;
        AddGpio(GpioPort.PortBConfig, out var pB); PortB = pB;
        AddGpio(GpioPort.PortCConfig, out var pC); PortC = pC;
        AddGpio(GpioPort.PortDConfig, out var pD); PortD = pD;
        AddGpio(GpioPort.PortEConfig, out var pE); PortE = pE;
        AddGpio(GpioPort.PortFConfig, out var pF); PortF = pF;
        AddGpio(GpioPort.PortGConfig, out var pG); PortG = pG;
        AddGpio(GpioPort.PortHConfig, out var pH); PortH = pH;
        AddGpio(GpioPort.PortJConfig, out var pJ); PortJ = pJ;
        AddGpio(GpioPort.PortKConfig, out var pK); PortK = pK;
        AddGpio(GpioPort.PortLConfig, out var pL); PortL = pL;

        AddTimer(Mega2560Timer0Config, out var t0); Timer0 = t0;
        AddTimer(Mega2560Timer1Config, out var t1); Timer1 = t1;
        AddTimer(Mega2560Timer2Config, out var t2); Timer2 = t2;
        AddTimer(Mega2560Timer3Config, out var t3); Timer3 = t3;
        AddTimer(Mega2560Timer4Config, out var t4); Timer4 = t4;
        AddTimer(Mega2560Timer5Config, out var t5); Timer5 = t5;

        AddUsart(Mega2560Usart0Config,     out var s0); Serial0 = s0;
        AddUsart(Mega2560Usart1Config,     out var s1); Serial1 = s1;
        AddUsart(Mega2560Usart2Config,     out var s2); Serial2 = s2;
        AddUsart(Mega2560Usart3Config,     out var s3); Serial3 = s3;

        AddEeprom(Mega2560EepromConfig, out var eeprom, EepromSize); Eeprom = eeprom;

        AddSpi(Mega2560SpiConfig, out var spi); Spi = spi;
        SpiBus = new SpiDeviceStub();
        spi.OnTransfer = SpiBus.Transfer;

        AddTwi(Mega2560TwiConfig, out var twi); Twi = twi;
        TwiBus = new TwiDeviceStub(twi);
        twi.EventHandler = TwiBus;

        AddAdc(AdcPeripheral.Atmega2560AdcConfig, out var adc); Adc = adc;

        AddWatchdog(Mega2560WatchdogConfig, out var watchdog); Watchdog = watchdog;
    }
}
