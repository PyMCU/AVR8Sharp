using AVR8Sharp.Core;
using ADCMuxConfiguration = System.Collections.Generic.Dictionary<int, AVR8Sharp.Core.Peripherals.AdcMuxInput>;

namespace AVR8Sharp.Core.Peripherals;

public class AdcPeripheral
{
    // The interrupt flag behind each auto trigger source, ADTS2:0 = 0 to 7 (ADCSRB tables of the datasheets);
    // free running has none. Addresses and bits from the avr-libc headers.

    /// <summary>ATmega328P and ATmega2560: ACI, INTF0, OCF0A, TOV0, OCF1B, TOV1, ICF1.</summary>
    public static readonly AdcTriggerFlag[] MegaTriggerFlags =
    [
        default, new(0x50, 0x10), new(0x3c, 0x01), new(0x35, 0x02), new(0x35, 0x01),
        new(0x36, 0x04), new(0x36, 0x01), new(0x36, 0x20)
    ];

    /// <summary>ATtiny25/45/85: ACI, INTF0, OCF0A, TOV0, OCF0B, PCIF.</summary>
    public static readonly AdcTriggerFlag[] Attiny85TriggerFlags =
    [
        default, new(0x28, 0x10), new(0x5a, 0x40), new(0x58, 0x10), new(0x58, 0x02),
        new(0x58, 0x08), new(0x5a, 0x20), default
    ];

    /// <summary>ATtiny13: the sources of the ATtiny85, with the Timer0 flags of its own TIFR0.</summary>
    public static readonly AdcTriggerFlag[] Attiny13TriggerFlags =
    [
        default, new(0x28, 0x10), new(0x5a, 0x40), new(0x58, 0x04), new(0x58, 0x02),
        new(0x58, 0x08), new(0x5a, 0x20), default
    ];

    /// <summary>ATtiny24/44/84: ACI, INTF0, OCF0A, TOV0, OCF1B, TOV1, ICF1.</summary>
    public static readonly AdcTriggerFlag[] AttinyX4TriggerFlags =
    [
        default, new(0x28, 0x10), new(0x5a, 0x40), new(0x58, 0x02), new(0x58, 0x01),
        new(0x2b, 0x04), new(0x2b, 0x01), new(0x2b, 0x20)
    ];

    public static ADCMuxConfiguration Atmega328Channels { get; } = new ADCMuxConfiguration
    {
        { 0, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 0) },
        { 1, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 1) },
        { 2, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 2) },
        { 3, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 3) },
        { 4, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 4) },
        { 5, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 5) },
        { 6, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 6) },
        { 7, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 7) },
        { 8, new AdcMuxInput(type: AdcMuxInputType.Temperature) },
        { 14, new AdcMuxInput(type: AdcMuxInputType.Constant, voltage: 1.1) },
        { 15, new AdcMuxInput(type: AdcMuxInputType.Constant, voltage: 0) },
    };

    /// <summary>
    /// ATmega2560 mux (datasheet table 26-4): single-ended ADC0..ADC7 (MUX5=0, MUX 0..7) and
    /// ADC8..ADC15 (MUX5=1, MUX 0..7, index 0x20..0x27), the differential pairs with gain 1, 10
    /// and 200 of each bank, 1.1 V bandgap (0x1E) and GND (0x1F).
    /// </summary>
    public static ADCMuxConfiguration Atmega2560Channels { get; } = BuildAtmega2560Channels();

    private static ADCMuxConfiguration BuildAtmega2560Channels()
    {
        var map = new ADCMuxConfiguration();
        for (var bank = 0; bank < 2; bank++)
        {
            var mux = bank * 0x20;
            var adc = bank * 8;
            for (var i = 0; i < 8; i++)
            {
                map[mux + i] = new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: adc + i);
                map[mux + 0x10 + i] = new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: adc + i, negativeChannel: adc + 1, gain: 1);
                // 001000..001111: ADC0/1 - ADC0 and ADC2/3 - ADC2, gain 10 then 200
                var negative = adc + (i >> 2) * 2;
                map[mux + 0x08 + i] = new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: negative + (i & 1), negativeChannel: negative, gain: (i & 2) != 0 ? 200 : 10);
            }
            for (var i = 0; i < 6; i++)
            {
                map[mux + 0x18 + i] = new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: adc + i, negativeChannel: adc + 2, gain: 1);
            }
        }
        map[0x1e] = new AdcMuxInput(type: AdcMuxInputType.Constant, voltage: 1.1);
        map[0x1f] = new AdcMuxInput(type: AdcMuxInputType.Constant, voltage: 0);
        return map;
    }

    /// <summary>ATmega2560 ADC: same register block as the ATmega328P, 16 channels, ADC vector 29.</summary>
    public static readonly AdcConfig Atmega2560AdcConfig = new AdcConfig(
        admux: 0x7c,
        adcsra: 0x7a,
        adcsrb: 0x7b,
        adcl: 0x78,
        adch: 0x79,
        didr0: 0x7e,
        adcInterrupt: 0x3a,
        numChannels: 16,
        muxInputMask: 0x1f,
        muxChannels: Atmega2560Channels,
        adcReferences:
        [
            AdcReference.AREF,
            AdcReference.AVCC,
            AdcReference.Internal1V1,
            AdcReference.Internal2V56
        ]
    )
    {
        TriggerFlags = MegaTriggerFlags,
        DifferentialSynchronisation = true,
        AdcsrbMask = 0x4f,
    };

    /// <summary>Alias of <see cref="Atmega2560AdcConfig"/> following the Mega2560&lt;Peripheral&gt;Config naming scheme.</summary>
    public static readonly AdcConfig Mega2560AdcConfig = Atmega2560AdcConfig;

    /// <summary>ATtiny25/45/85 trigger sources, ADTS2:0 = 0 to 7 (datasheet table 17-6); 111 is not listed.</summary>
    public static readonly AdcTriggerSource?[] AttinyTriggerSources =
    [
        AdcTriggerSource.FreeRunning,
        AdcTriggerSource.AnalogComparator,
        AdcTriggerSource.ExternalInterrupt0,
        AdcTriggerSource.Timer0CompareMatchA,
        AdcTriggerSource.Timer0Overflow,
        AdcTriggerSource.Timer0CompareMatchB,
        AdcTriggerSource.PinChange,
        null
    ];

    /// <summary>ATtiny25/45/85 MUX3:0 (datasheet table 17-4): ADC0..ADC3, differential pairs with gain 1 and 20, VBG, GND, ADC4 (temperature).</summary>
    public static ADCMuxConfiguration Attiny85Channels { get; } = new ADCMuxConfiguration
    {
        { 0, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 0) },
        { 1, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 1) },
        { 2, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 2) },
        { 3, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 3) },
        { 4, new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: 2, negativeChannel: 2, gain: 1) },
        { 5, new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: 2, negativeChannel: 2, gain: 20) },
        { 6, new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: 2, negativeChannel: 3, gain: 1) },
        { 7, new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: 2, negativeChannel: 3, gain: 20) },
        { 8, new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: 0, negativeChannel: 0, gain: 1) },
        { 9, new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: 0, negativeChannel: 0, gain: 20) },
        { 10, new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: 0, negativeChannel: 1, gain: 1) },
        { 11, new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: 0, negativeChannel: 1, gain: 20) },
        { 12, new AdcMuxInput(type: AdcMuxInputType.Constant, voltage: 1.1) },
        { 13, new AdcMuxInput(type: AdcMuxInputType.Constant, voltage: 0) },
        { 15, new AdcMuxInput(type: AdcMuxInputType.Temperature) },
    };

    // "+25°C: 300 LSB" with the 1.1 V reference (ATtiny25/45/85 table 17-2, ATtiny24/44/84 table 16-2); 300.2 LSB, so it floors to 300
    private const double AttinyTemperatureVoltage = 0.3225;

    /// <summary>ATtiny25/45/85 ADC: ADMUX holds REFS1:0, ADLAR, REFS2 and MUX3:0; BIN and IPR in ADCSRB; ADC vector 8.</summary>
    public static readonly AdcConfig Attiny85AdcConfig = new AdcConfig(
        admux: 0x27,
        adcsra: 0x26,
        adcsrb: 0x23,
        adcl: 0x24,
        adch: 0x25,
        didr0: 0x34,
        adcInterrupt: 8,
        numChannels: 4,
        muxInputMask: 0xf,
        muxChannels: Attiny85Channels,
        // REFS2:0 = X00 Vcc, X01 AREF, 010 1.1 V, 011 reserved, 11X 2.56 V (datasheet table 17-3)
        adcReferences:
        [
            AdcReference.AVCC,
            AdcReference.AREF,
            AdcReference.Internal1V1,
            null,
            AdcReference.AVCC,
            AdcReference.AREF,
            AdcReference.Internal2V56,
            AdcReference.Internal2V56
        ]
    )
    {
        Refs2Mask = 0x10,
        BinMask = 0x80,
        IprMask = 0x20,
        TriggerSources = AttinyTriggerSources,
        TriggerFlags = Attiny85TriggerFlags,
        TemperatureVoltage = AttinyTemperatureVoltage,
        RefsChangeExtendsConversion = true,
        AdcsrbMask = 0xe7,
        // REFS2:0 = X01, the AREF pin, and 111, 2.56 V "with external bypass capacitor at PB0 (AREF) pin"
        ArefPort = 0x38,
        ArefReferences = 0b1010_0010,
        // 17.3: "Voltage reference and input channel selections will not go into effect until ADEN is set"
        ArefNeedsAden = true,
        Didr0Mask = 0x3f,
    };

    /// <summary>
    /// ATtiny24/44/84 MUX5:0 (datasheet tables 16-4 and 16-5): ADC0..ADC7, twelve differential pairs
    /// with gain 1 and 20 and their reversals, GND, 1.1 V, ADC8 (temperature) and the offset channels.
    /// </summary>
    public static ADCMuxConfiguration AttinyX4Channels { get; } = BuildAttinyX4Channels();

    private static ADCMuxConfiguration BuildAttinyX4Channels()
    {
        var map = new ADCMuxConfiguration();
        for (var i = 0; i < 8; i++)
        {
            map[i] = new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: i);
        }
        (int Positive, int Negative)[] pairs = [(0, 1), (0, 3), (1, 2), (1, 3), (2, 3), (3, 4), (3, 5), (3, 6), (3, 7), (4, 5), (5, 6), (6, 7)];
        for (var k = 0; k < pairs.Length; k++)
        {
            // Pairs sit at 8, 10 .. 30: MUX0 selects gain 20 and MUX5 swaps the inputs
            var (p, n) = pairs[k];
            var mux = 8 + 2 * k;
            map[mux] = new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: p, negativeChannel: n, gain: 1);
            map[mux | 1] = new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: p, negativeChannel: n, gain: 20);
            map[mux | 0x20] = new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: n, negativeChannel: p, gain: 1);
            map[mux | 0x21] = new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: n, negativeChannel: p, gain: 20);
        }
        map[0x20] = new AdcMuxInput(type: AdcMuxInputType.Constant, voltage: 0);
        map[0x21] = new AdcMuxInput(type: AdcMuxInputType.Constant, voltage: 1.1);
        map[0x22] = new AdcMuxInput(type: AdcMuxInputType.Temperature);
        map[0x23] = new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: 0, negativeChannel: 0, gain: 20);
        map[0x24] = new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: 3, negativeChannel: 3, gain: 1);
        map[0x25] = new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: 3, negativeChannel: 3, gain: 20);
        map[0x26] = new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: 7, negativeChannel: 7, gain: 1);
        map[0x27] = new AdcMuxInput(type: AdcMuxInputType.Differential, positiveChannel: 7, negativeChannel: 7, gain: 20);
        return map;
    }

    /// <summary>ATtiny24/44/84 ADC: ADMUX holds REFS1:0 and MUX5:0; ADLAR and BIN are in ADCSRB; ADC vector 13.</summary>
    public static readonly AdcConfig AttinyX4AdcConfig = new AdcConfig(
        admux: 0x27,
        adcsra: 0x26,
        adcsrb: 0x23,
        adcl: 0x24,
        adch: 0x25,
        didr0: 0x21,
        adcInterrupt: 13,
        numChannels: 8,
        muxInputMask: 0x3f,
        muxChannels: AttinyX4Channels,
        // REFS1:0 = 00 Vcc, 01 AREF (PA0), 10 1.1 V, 11 reserved (datasheet table 16-3)
        adcReferences:
        [
            AdcReference.AVCC,
            AdcReference.AREF,
            AdcReference.Internal1V1,
            null
        ]
    )
    {
        AdlarRegister = 0x23,
        AdlarMask = 0x10,
        BinMask = 0x80,
        TriggerFlags = AttinyX4TriggerFlags,
        TemperatureVoltage = AttinyTemperatureVoltage,
        RefsChangeExtendsConversion = true,
        FreeRunningClocks = 14,
        AdifKeptByCbi = true,
        // REFS0 set: 01, the AREF pin, and the reserved 11 (Table 10-6: the override of PA0 is REFS0)
        ArefPort = 0x3b,
        ArefReferences = 0b1010,
    };

    public static ADCMuxConfiguration Attiny13Channels { get; } = new ADCMuxConfiguration
    {
        { 0, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 0) },
        { 1, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 1) },
        { 2, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 2) },
        { 3, new AdcMuxInput(type: AdcMuxInputType.SingleEnded, channel: 3) },
    };

    /// <summary>ATtiny13 ADC: ADMUX holds REFS0, ADLAR and MUX1:0; ADC vector 9.</summary>
    public static readonly AdcConfig Attiny13AdcConfig = new AdcConfig(
        admux: 0x27,
        adcsra: 0x26,
        adcsrb: 0x23,
        adcl: 0x24,
        adch: 0x25,
        didr0: 0x34,
        adcInterrupt: 9,
        numChannels: 4,
        muxInputMask: 0x3,
        muxChannels: Attiny13Channels,
        // REFS0 = 0 Vcc, 1 internal 1.1 V (datasheet table 14-2)
        adcReferences:
        [
            AdcReference.AVCC,
            AdcReference.Internal1V1
        ]
    )
    {
        RefsMask = 0x1,
        TriggerSources = AttinyTriggerSources,
        TriggerFlags = Attiny13TriggerFlags,
        AdmuxMask = 0x63,
        AdcsrbMask = 0x47,
        Didr0Mask = 0x3f,
    };

    public static readonly AdcMuxInput FallbackMuxInput = new AdcMuxInput(type: AdcMuxInputType.Constant, voltage: 0);

    public static readonly AdcConfig AdcConfig = new AdcConfig(
        admux: 0x7c,
        adcsra: 0x7a,
        adcsrb: 0x7b,
        adcl: 0x78,
        adch: 0x79,
        didr0: 0x7e,
        adcInterrupt: 0x2a,
        numChannels: 8,
        muxInputMask: 0xf,
        muxChannels: Atmega328Channels,
        // REFS1:0 = 00 AREF, 01 AVCC, 10 reserved, 11 internal 1.1 V (datasheet table 28-3)
        adcReferences:
        [
            AdcReference.AREF,
            AdcReference.AVCC,
            null,
            AdcReference.Internal1V1
        ]
    )
    {
        TriggerFlags = MegaTriggerFlags,
        AdmuxMask = 0xef,
        AcmeMux3Erratum = true,
        AdcsrbMask = 0x47,
        Didr0Mask = 0x3f,
    };

    public const int ADPS_MASK = 0x7;
    public const int ADIE = 0x8;
    public const int ADIF = 0x10;
    public const int ADATE = 0x20; // ADC Auto Trigger Enable (in ADCSRA)
    public const int ADSC = 0x40;
    public const int ADEN = 0x80;
    public const int ADTS_MASK = 0x7; // Auto Trigger Source bits in ADCSRB (000 = free-running)
    // ADCSRB bit 6 on all five chips; it belongs to the analog comparator
    private const int ACME = 0x40;

    public const int MUX_MASK = 0x1f;
    public const int ADLAR = 0x20;
    public const int MUX5 = 0x8;
    public const int REFS2 = 0x8;
    public const int REFS_MASK = 0x3;
    public const int REFS_SHIFT = 6;

    readonly Cpu _cpu;
    bool _converting = false;
    int _conversionCycles = 25;
    readonly AdcConfig _config;
    readonly InterruptConfig _adc;
    private double avcc = 5.0;
    private double aref = 5.0;

    /// <summary>
    /// The voltage on the AVCC pin, which is the reference when ADMUX selects AVCC (the
    /// Arduino core's DEFAULT). 5 V unless the host says otherwise; a board fed from a
    /// different supply, or a 3.3 V board, sets it so conversions scale like the chip's do.
    /// </summary>
    public double Avcc
    {
        get => avcc;
        set { avcc = value; UpdateCaches(); }
    }

    /// <summary>The voltage on the AREF pin, the reference when ADMUX selects EXTERNAL.</summary>
    public double Aref
    {
        get => aref;
        set { aref = value; UpdateCaches(); }
    }
    
    private double _cachedReferenceVoltage;
    private readonly AdcMuxInput[] _muxArray = new AdcMuxInput[64];
    private int _pendingAdcResult;
    private readonly Action _completeAdcAction;
    private readonly Action _sampleAction;
    private AdcMuxInput _convertingInput = FallbackMuxInput;
    private double _convertingReference;
    private ClockEventHandle _sampleEvent;
    private ClockEventHandle _completeEvent;
    private bool _dataLocked;
    // In cycles of _clock: the last reset of the ADC prescaler, the start and the end of the conversion in flight
    private ulong _prescalerOrigin;
    private ulong _startAt;
    // Until when a write of ADMUX (or MUX5) still selects the conversion in flight: its start edge, and for an auto triggered
    // one at the latest one ADC clock after the trigger
    private ulong _lockAt;
    private ulong _completeAt;
    // REFS changed during a conversion: the next one is extended (ATtiny25/45/85, ATtiny24/44/84)
    private bool _longNext;
    // The conversion in flight: how it was started, CKADC2 when the user initiated it, the division factor
    private StartKind _startKind;
    private bool _ckAdc2High;
    private ulong _prescaler = 2;
    // The result ADCL and ADCH present, which ADLAR rearranges at once
    private int _shownResult;
    // Conversions take their time on clkADC, which runs in idle and ADC noise reduction only
    private readonly ClockGate _clock;

    /// <summary>The ADC's clock, for the power reduction register (PRADC).</summary>
    public ClockGate ClockGate => _clock;

    public int SampleCycles
    {
        get { return _conversionCycles * Prescaler; }
    }

    public int Prescaler
    {
        get
        {
            var adcsra = _cpu.Mmio.Data[_config.ADCSRA];
            var adps = adcsra & ADPS_MASK;
            switch (adps)
            {
                case 0:
                case 1:
                    return 2;
                case 2:
                    return 4;
                case 3:
                    return 8;
                case 4:
                    return 16;
                case 5:
                    return 32;
                case 6:
                    return 64;
                default:
                    return 128;
            }
        }
    }

    public AdcReference ReferenceVoltageType
    {
        get
        {
            return _config.AdcReferences[ReferenceIndex()] ?? AdcReference.AVCC;
        }
    }

    public double ReferenceVoltage
    {
        get
        {
            switch (ReferenceVoltageType)
            {
                case AdcReference.AVCC:
                    return avcc;
                case AdcReference.AREF:
                    return aref;
                case AdcReference.Internal1V1:
                    return 1.1;
                case AdcReference.Internal2V56:
                    return 2.56;
                default:
                    return avcc;
            }
        }
    }

    public double[] ChannelValues { get; }

    /// <summary>
    /// When set, asked for the voltage of a channel at the moment the sample-and-hold takes it
    /// (once per side for a differential input); when null, <see cref="ChannelValues"/> is read.
    /// </summary>
    public Func<int, double>? ReadChannelVolts;

    /// <summary>
    /// Voltage returned by the internal temperature sensor channel (mux input 8 on ATmega328P).
    /// Starts at the configuration's <see cref="AdcConfig.TemperatureVoltage"/>, meant to read about 25 °C.
    /// Set this to simulate a different ambient temperature.
    /// </summary>
    public double TemperatureVoltage { get; set; }

    public AdcPeripheral(Cpu cpu, AdcConfig config)
    {
        _cpu = cpu;
        _clock = cpu.CreateClockGate(ClockKind.Adc);
        _config = config;
        TemperatureVoltage = config.TemperatureVoltage;
        _adc = new InterruptConfig(
            address: _config.AdcInterrupt,
            flagRegister: _config.ADCSRA,
            flagMask: ADIF,
            enableRegister: _config.ADCSRA,
            enableMask: ADIE
        );
        ChannelValues = new double[config.NumChannels];
        
        for (var i = 0; i < _muxArray.Length; i++)
        {
            _muxArray[i] = config.MuxChannels.GetValueOrDefault(i, FallbackMuxInput);
        }

        _completeAdcAction = () => CompleteAdcRead(_pendingAdcResult);
        _sampleAction = () => _pendingAdcResult = Sample(_convertingInput, _convertingReference);

        _cpu.Mmio.RegisterWrite(config.ADMUX, (value, oldValue, _, _) => {
            // "The current state of the peripheral is frozen and the I/O registers can not be read or written" (Power Reduction Register)
            if (_clock.PowerReduced) return true;
            value &= config.AdmuxMask;
            _cpu.Mmio.Data[config.ADMUX] = value;
            UpdateCaches();
            // "Whenever these bits are changed, the next conversion will take 25 ADC clock cycles" (ATtiny25/45/85 and ATtiny24/44/84, REFS)
            var refs = (_config.RefsMask << REFS_SHIFT) | _config.Refs2Mask;
            if (_config.RefsChangeExtendsConversion && ((value ^ oldValue) & refs) != 0)
            {
                // A conversion whose selection is not locked yet takes the new reference, so it is the next one
                if (_converting && Now >= _lockAt) _longNext = true;
                else _conversionCycles = 25;
            }

            SelectionWritten(config.ADMUX, oldValue, value);
            if (_config.ArefPort != 0) TakeArefPin();
            return true;
        });
        
        _cpu.Mmio.RegisterWrite(config.ADCSRA, (value, oldValue, _, mask) =>
        {
            if (_clock.PowerReduced) return true;
            if ((value & ADEN) != 0 && (oldValue & ADEN) == 0)
            {
                // "The prescaler starts counting from the moment the ADC is switched on by setting the ADEN bit"
                // The first conversion after ADEN is the extended one, so an extension still owed is paid by it
                _conversionCycles = 25;
                _longNext = false;
                _prescalerOrigin = Now;
            }

            if (_converting && (value & ADEN) == 0)
            {
                // Turning the ADC off terminates the conversion; the ADSC written back by cbi is not a new start
                _cpu.CancelClockEvent(_sampleEvent);
                _cpu.CancelClockEvent(_completeEvent);
                _converting = false;
                value &= ~ADSC & 0xff;
            }

            // ADIF is cleared by writing a one and never stored (datasheet 24.9.2, so sbi on
            // ADCSRA clears it); ADSC cannot be cleared by firmware while a conversion runs.
            // SBI and CBI write back what they read, ADIF included: "Beware that if doing a Read-Modify-Write on ADCSRA, a
            // pending interrupt can be disabled. This also applies if the SBI and CBI instructions are used" (ADIF). The
            // ATtiny24/44/84 names SBI only; for its CBI the register summary's note stands, which acts on one bit.
            var written = _config.AdifKeptByCbi && mask != 0xff && (value & mask) == 0 ? (byte)(value & mask) : value;
            value = (byte)((value & ~ADIF) | (oldValue & ADIF));
            if (_converting) value |= ADSC;
            // The ADC clock "is continuously reset when ADEN is low", so no conversion starts, and "ADSC will
            // read as one as long as a conversion is in progress" (ADC Prescaling, ADCSRA)
            if ((value & ADEN) == 0) value &= ~ADSC & 0xff;
            cpu.Mmio.Data[config.ADCSRA] = value;
            if (_config.ArefNeedsAden && ((value ^ oldValue) & ADEN) != 0) TakeArefPin();
            UpdateCaches();
            cpu.UpdateInterruptEnable(_adc, value);
            cpu.ClearInterruptByFlag(_adc, written);

            if (!_converting && (value & ADSC) != 0)
            {
                StartConversion(StartKind.User);
            }

            return true;
        });

        // "If the ADC is enabled, a conversion starts automatically when this mode is entered" (Sleep Modes, Idle and ADC
        // Noise Reduction), with no condition on ADATE: the noise canceler's "Single Conversion mode must be selected" is
        // an instruction to the user. Mode entry is no trigger event, so the conversion is timed as one started by ADSC
        // (from the next rising edge of the ADC clock, 25 clocks if it is the first); with ADTS = 000 it begins the free
        // running chain, with another source the next trigger edge after it starts the next. A conversion already
        // running is not started twice. It wakes the CPU only with ADIE set.
        _cpu.OnSleep += _ =>
        {
            if (_cpu.SleepMode is not (SleepMode.Idle or SleepMode.AdcNoiseReduction) || _converting || _clock.PowerReduced) return;
            // SLEEP takes one cycle and the mode is entered at its end: the conversion starts at the first rising edge
            // after that moment, as one after ADSC starts at the first after the write lands
            if ((_cpu.Mmio.Data[_config.ADCSRA] & ADEN) != 0) StartConversion(StartKind.User, Now + 1);
        };

        if (config.TriggerFlags != null) _cpu.InterruptFlagRaised += FlagRaised;
        _cpu.Mmio.RegisterWrite(config.ADCSRB, (value, oldValue, address, mask) =>
        {
            var newValue = (byte)(((oldValue & ~mask) | (value & mask)) & config.AdcsrbMask);
            if (_clock.PowerReduced)
            {
                // Only ACME, the comparator's bit, is written while the ADC is shut down
                _cpu.Mmio.Data[address] = (byte)((oldValue & ~ACME) | (newValue & ACME));
                AcmeWritten(oldValue, _cpu.Mmio.Data[address]);
                return true;
            }

            _cpu.Mmio.Data[address] = newValue;
            AcmeWritten(oldValue, newValue);
            // "Switching from a trigger source that is cleared to a trigger source that is set, will
            // generate a positive edge on the trigger signal"
            if (config.TriggerFlags != null && !TriggerLevel(oldValue & ADTS_MASK) && TriggerLevel(newValue & ADTS_MASK)) StartAutoTriggered();
            SelectionWritten(address, oldValue, newValue);
            return true;
        });

        // Reserved bits read as zero. DIDR0 is the port's register; this hook, registered after the port's, has the last word
        if (config.Didr0Mask != 0xff)
        {
            _cpu.Mmio.RegisterWrite(config.DIDR0, (value, oldValue, address, mask) =>
            {
                _cpu.Mmio.Data[address] = (byte)(((oldValue & ~mask) | (value & mask)) & config.Didr0Mask);
                return true;
            });
        }

        // "ADCL and ADCH - The ADC Data Register": every bit R, for both ADLAR settings. A write stores nothing and leaves
        // the lock of the pair where it is
        _cpu.Mmio.RegisterWrite(config.ADCL, (_, _, _, _) => true);
        _cpu.Mmio.RegisterWrite(config.ADCH, (_, _, _, _) => true);

        // A read of a shut down ADC moves nothing: the lock stays where it is
        _cpu.Mmio.RegisterRead(config.ADCL, _ => {
            if (!_clock.PowerReduced) _dataLocked = true;
            return _cpu.Mmio.Data[config.ADCL];
        });

        _cpu.Mmio.RegisterRead(config.ADCH, _ => {
            if (!_clock.PowerReduced) _dataLocked = false;
            return _cpu.Mmio.Data[config.ADCH];
        });

        UpdateCaches();

        cpu.OnPeripheralReset += () =>
        {
            // A conversion in flight lost its completion event with the clock events
            _converting = false;
            _pendingAdcResult = 0;
            _conversionCycles = 25;
            _longNext = false;
            _shownResult = 0;
            _muxesOff = false;
            _dataLocked = false;
            UpdateCaches();
            // ADMUX is zero again: the port has the AREF pin back
            if (_config.ArefPort != 0) TakeArefPin();
        };
    }

    // "Pullup and output driver are disabled on PB0 when the pin is used as an external reference or Internal Voltage
    // Reference with external capacitor at the AREF pin" (ATtiny25/45/85 10.3.1; ATtiny24/44/84 10.2.1 for PA0)
    private bool _arefTaken;

    private void TakeArefPin()
    {
        var take = ((_config.ArefReferences >> ReferenceIndex()) & 1) != 0 &&
            (!_config.ArefNeedsAden || (_cpu.Mmio.Data[_config.ADCSRA] & ADEN) != 0);
        if (take == _arefTaken || !_cpu.GpioByPort.TryGetValue(_config.ArefPort, out var port)) return;
        _arefTaken = take;
        var pin = (byte)(1 << _config.ArefPin);
        port.AdcNoPullUp = (byte)(take ? port.AdcNoPullUp | pin : port.AdcNoPullUp & ~pin);
        // DDOE with DDOV = 0 makes the pin an input; PVOE with PVOV = 0 has no effect on an input
        port.OverrideDirection(pin, take ? pin : (byte)0, 0);
    }

    private enum StartKind { User, Auto, FreeRunning }

    // The present moment on the ADC's clock: the landing of an instruction's write (the end of its cycle), the cycle of a
    // clock event being served, the cycle in progress for the host (Cpu.EventCycle)
    private ulong Now => _clock.Cycles + _cpu.EventCycle - _cpu.Cycles;

    /// <summary>
    /// Begins a conversion on the channel currently selected by ADMUX/MUX5, marking ADSC and
    /// the internal converting state. Shared by the firmware-initiated path, free-running
    /// auto-restart, and external auto-triggers.
    /// </summary>
    private void StartConversion(StartKind kind) => StartConversion(kind, Now);

    private void StartConversion(StartKind kind, ulong now)
    {
        _cpu.Mmio.Data[_config.ADCSRA] |= ADSC;
        BeginConversion(SelectedInput(), kind, now);
    }

    private AdcMuxInput SelectedInput()
    {
        var channel = _cpu.Mmio.Data[_config.ADMUX] & _config.MuxInputMask;
        if ((_cpu.Mmio.Data[_config.ADCSRB] & _config.Mux5Mask) != 0)
        {
            channel |= 0x20;
        }

        return _muxArray[channel & 0x3F];
    }

    /// <summary>
    /// Notifies the ADC that an auto-trigger event fired. When ADATE=1, the ADC is enabled,
    /// no conversion is in progress, and <paramref name="source"/> is the one the ADTS2:0 bits
    /// in ADCSRB select (see <see cref="AdcConfig.TriggerSources"/>), a new conversion starts on
    /// the rising edge of the trigger (the call itself is the edge). Free-running (ADTS=000)
    /// self-triggers via <see cref="CompleteAdcRead"/> and is not driven here. Boards wire the
    /// relevant timer/comparator/external-interrupt event to this.
    /// </summary>
    public void Trigger(AdcTriggerSource source)
    {
        if (source == AdcTriggerSource.FreeRunning) return;

        var adts = _cpu.Mmio.Data[_config.ADCSRB] & ADTS_MASK;
        var selected = _config.TriggerSources != null ? _config.TriggerSources[adts] : (AdcTriggerSource)adts;
        if (selected != source) return;

        StartAutoTriggered();
    }

    private void StartAutoTriggered()
    {
        var adcsra = _cpu.Mmio.Data[_config.ADCSRA];
        if ((adcsra & ADEN) == 0 || (adcsra & ADATE) == 0 || _converting || _clock.PowerReduced) return;

        StartConversion(StartKind.Auto);
    }

    // "A conversion will be triggered by the rising edge of the selected Interrupt Flag" (ADC, Starting a Conversion)
    private void FlagRaised(InterruptConfig flag)
    {
        var trigger = _config.TriggerFlags![_cpu.Mmio.Data[_config.ADCSRB] & ADTS_MASK];
        if (flag.FlagRegister == trigger.Register && (flag.FlagMask & trigger.Mask) != 0) StartAutoTriggered();
    }

    private bool TriggerLevel(int adts)
    {
        var trigger = _config.TriggerFlags![adts];
        return trigger.Mask != 0 && (_cpu.Mmio.Data[trigger.Register] & trigger.Mask) != 0;
    }

    /// <summary>Converts <paramref name="input"/> as a conversion started by ADSC: from the next rising edge of the ADC clock, sampled after 1.5 ADC clocks (13.5 on the first), done after 13 (25).</summary>
    public void OnADCRead(AdcMuxInput input) => BeginConversion(input, StartKind.User, Now);

    // The ADC clock rises n/2 CPU cycles after the prescaler is reset and every n cycles after that. This places
    // the auto-triggered conversion, which starts with a prescaler reset, half an ADC clock after it, as the
    // table of conversion times has it: sample-and-hold at 2 ADC clocks and the end at 13.5, against 1.5 and 13.
    private ulong NextEdge(ulong now, ulong n)
    {
        var since = (long)now - (long)_prescalerOrigin - (long)(n / 2);
        return since < 0 ? _prescalerOrigin + n / 2 : _prescalerOrigin + n / 2 + (ulong)(since / (long)n + 1) * n;
    }

    // CKADC2, half the ADC clock: low at the prescaler reset and toggled by each rising edge of the ADC clock
    private bool CkAdc2High(ulong now, ulong n)
    {
        var since = (long)now - (long)_prescalerOrigin - (long)(n / 2);
        return since >= 0 && (since / (long)n & 1) == 0;
    }

    private void BeginConversion(AdcMuxInput input, StartKind kind, ulong now)
    {
        var n = (ulong)Prescaler;
        _startKind = kind;
        switch (kind)
        {
            case StartKind.Auto:
                // "When Auto Triggering is used, the prescaler is reset when the trigger event occurs ... the
                // sample-and-hold takes place two ADC clock cycles after the rising edge on the trigger source
                // signal. Three additional CPU clock cycles are used for synchronization logic."
                _prescalerOrigin = now + 3;
                _startAt = _prescalerOrigin + n / 2;
                // "ADMUX can be safely updated ... During conversion, minimum one ADC clock cycle after the trigger event
                // ... the new settings will affect the next ADC conversion": the selection is the triggered conversion's
                // no later than one ADC clock after the trigger, which at clk/2 and clk/4 is before its start edge
                _lockAt = Math.Min(_startAt, now + n);
                break;
            case StartKind.FreeRunning:
                // "In Free Running mode, a new conversion will be started immediately after the conversion completes"
                _startAt = _completeAt;
                _lockAt = _startAt;
                break;
            default:
                // "When initiating a single ended conversion by setting the ADSC bit in ADCSRA, the conversion starts
                // at the following rising edge of the ADC clock cycle"
                _startAt = NextEdge(now, n);
                _lockAt = _startAt;
                // CKADC2 as it is when the user initiates the conversion
                _ckAdc2High = CkAdc2High(now, n);
                break;
        }

        _converting = true;
        _prescaler = n;
        Latch(input);
    }

    // The channel and reference are latched when the conversion starts (datasheet 24.5), and with them what the
    // conversion takes: extended or not, differential or single ended. Called again for a write before the start edge.
    private void Latch(AdcMuxInput input)
    {
        _convertingInput = input;
        _convertingReference = _cachedReferenceVoltage;
        // In half ADC clocks from the start: sample-and-hold and end (Table "ADC Conversion Time")
        var first = _conversionCycles == 25;
        ulong sample = first ? 27UL : 3;
        ulong total = first ? 50UL : 26;
        var synchronised = _config.DifferentialSynchronisation && input.Type == AdcMuxInputType.Differential;
        if (_startKind == StartKind.FreeRunning)
        {
            // The ATtiny24/44/84 table gives 2.5 and 14 for these; the ATmega2560 "all automatically started
            // (that is, all but the first) Free Running conversions will take 14 ADC clock cycles" when differential
            if (!first && (_config.FreeRunningClocks == 14 || synchronised))
            {
                sample = 5;
                total = 28;
            }
        }
        else if (_startKind == StartKind.User && synchronised && _ckAdc2High)
        {
            // "A conversion initiated by the user when CKADC2 is high will take 14 ADC clock cycles" (ATmega2560)
            sample += 2;
            total += 2;
        }

        _cpu.CancelClockEvent(_sampleEvent);
        _cpu.CancelClockEvent(_completeEvent);
        _completeAt = _startAt + total * _prescaler / 2;
        _sampleEvent = ScheduleAt(_sampleAction, _startAt + sample * _prescaler / 2);
        _completeEvent = ScheduleAt(_completeAdcAction, _completeAt);
    }

    // At a cycle of the ADC's clock. A clock event served late (after the instruction that ran when it fell due) may
    // schedule one on a cycle that has passed: it is served in the same round, dated by its own cycle
    private ClockEventHandle ScheduleAt(Action action, ulong at)
    {
        var wait = (long)at - (long)_clock.Cycles;
        return wait >= 1 ? _cpu.ScheduleClockEvent(action, (int)wait, _clock) : _cpu.ScheduleClockEventAt(action, (ulong)((long)_cpu.Cycles + wait));
    }

    // A write to ADMUX or ADCSRB after ADSC but before the conversion starts still selects its channel and
    // reference: "the conversion starts on the following rising ADC clock edge after ADSC is written"; and
    // "Changing the ADLAR bit will affect the ADC Data Register immediately, regardless of any ongoing conversions"
    private void SelectionWritten(ushort address, byte oldValue, byte newValue)
    {
        if (_converting && Now < _lockAt) Latch(SelectedInput());

        if (address == _config.AdlarRegister && ((oldValue ^ newValue) & _config.AdlarMask) != 0) Present();
    }

    private double Volts(int channel) => ReadChannelVolts != null ? ReadChannelVolts(channel) : ChannelValues[channel];

    // ATmega328P errata DS80000855C, 2.4.1 "Analog MUX Can Be Turned Off When Setting the ACME Bit": "If the ACME
    // (Analog Comparator Multiplexer Enabled) bit in ADCSRB is set while MUX3 in ADMUX is '1' (ADMUX[3:0]=1xxx), all MUXs
    // are turned off until the ACME bit is cleared." Read by the comparator too
    private bool _muxesOff;
    internal bool MuxesOff => _muxesOff;

    private void AcmeWritten(byte oldValue, byte newValue)
    {
        if (!_config.AcmeMux3Erratum) return;
        if ((newValue & ACME) == 0) _muxesOff = false;
        else if ((oldValue & ACME) == 0 && (_cpu.Mmio.Data[_config.ADMUX] & 0x08) != 0) _muxesOff = true;
    }

    private int Sample(AdcMuxInput input, double reference)
    {
        // With the multiplexers off the converter's input is connected to nothing, which the erratum gives no level for:
        // it converts 0 V, as a reserved channel does here (a choice)
        if (_muxesOff) return 0;
        if (input.Type == AdcMuxInputType.Differential)
        {
            // Floored. The accuracy definitions that place the transitions half an LSB from the codes are those of "An
            // n-bit single-ended ADC", and the ATmega2560's Table 26-2 fits no single rule: flooring breaks its rows
            // VREF x 0.001 / GAIN (0 where it reads 0x001) and -0.999 (-512 where it reads 0x201), rounding to the
            // nearest code breaks 0.998 (511 where it reads 0x1FE). The ATtinies' differential chapters give no values.
            var positive = Volts(input.PositiveChannel);
            var negative = Volts(input.NegativeChannel);
            var adcsrb = _cpu.Mmio.Data[_config.ADCSRB];
            var difference = (adcsrb & _config.IprMask) != 0 ? negative - positive : positive - negative;
            if (_config.BinMask == 0 || (adcsrb & _config.BinMask) != 0)
            {
                // Bipolar: 9 bits and a sign, two's complement in 10 bits
                return Math.Clamp((int)Math.Floor(difference * input.Gain / reference * 512), -512, 511) & 0x3ff;
            }

            return Math.Clamp((int)Math.Floor(difference * input.Gain / reference * 1024), 0, 1023);
        }

        var voltage = input.Type switch
        {
            AdcMuxInputType.Constant => input.Voltage,
            AdcMuxInputType.SingleEnded => Volts(input.Channel),
            AdcMuxInputType.Temperature => TemperatureVoltage,
            _ => 0.0
        };

        // The ideal converter of the accuracy definitions: "the first transition (0x000 to 0x001) ... (at 0.5 LSB)", the last
        // (0x3FE to 0x3FF) "at 1.5 LSB below maximum", and a quantization error "Always ±0.5 LSB": the nearest code
        return Math.Clamp((int)Math.Floor(voltage / reference * 1024 + 0.5), 0, 1023);
    }

    public void CompleteAdcRead(int result)
    {
        _converting = false;
        _conversionCycles = _longNext ? 25 : 13;
        _longNext = false;
        var adcsra = _config.ADCSRA;
        // Once ADCL is read a result is lost until ADCH is read, but ADIF is still set (datasheet 24.2)
        if (!_dataLocked)
        {
            _shownResult = result;
            Present();
        }

        _cpu.Mmio.Data[adcsra] &= ~ADSC & 0xff;
        _cpu.SetInterruptFlag(_adc);

        // Auto-trigger: only free-running mode (ADATE=1, ADTS=000) restarts itself. Other
        // trigger sources are edge-driven externally through Trigger().
        if ((_cpu.Mmio.Data[adcsra] & ADEN) != 0 &&
            (_cpu.Mmio.Data[adcsra] & ADATE) != 0 &&
            (_cpu.Mmio.Data[_config.ADCSRB] & ADTS_MASK) == 0)
        {
            StartConversion(StartKind.FreeRunning);
        }
    }

    private void Present()
    {
        var result = _shownResult;
        if ((_cpu.Mmio.Data[_config.AdlarRegister] & _config.AdlarMask) != 0)
        {
            _cpu.Mmio.Data[_config.ADCL] = (byte)((result << 6) & 0xff);
            _cpu.Mmio.Data[_config.ADCH] = (byte)(result >> 2);
        }
        else
        {
            _cpu.Mmio.Data[_config.ADCL] = (byte)(result & 0xff);
            _cpu.Mmio.Data[_config.ADCH] = (byte)((result >> 8) & 0x3);
        }
    }

    private void UpdateCaches()
    {
        _cachedReferenceVoltage = ReferenceVoltage;
    }

    private int ReferenceIndex()
    {
        var admux = _cpu.Mmio.Data[_config.ADMUX];
        var refs = (admux >> REFS_SHIFT) & _config.RefsMask;
        if ((admux & _config.Refs2Mask) != 0) refs |= 0x4;
        return refs;
    }
}

public enum AdcReference
{
    AVCC = 0,
    AREF = 1,
    Internal1V1 = 2,
    Internal2V56 = 3,
    Reserved = 4,
}

public enum AdcMuxInputType
{
    SingleEnded = 0,
    Differential = 1,
    Constant = 2,
    Temperature = 3,
}

/// <summary>
/// ADC auto-trigger sources, encoded as the ADTS2:0 bits in ADCSRB (ATmega328P §24.9.4).
/// </summary>
public enum AdcTriggerSource
{
    FreeRunning = 0,
    AnalogComparator = 1,
    ExternalInterrupt0 = 2,
    Timer0CompareMatchA = 3,
    Timer0Overflow = 4,
    Timer1CompareMatchB = 5,
    Timer1Overflow = 6,
    Timer1CaptureEvent = 7,
    // Sources of the ATtiny trigger tables, which have no ATmega328P ADTS value
    Timer0CompareMatchB = 8,
    PinChange = 9,
}

public class AdcMuxInput(
    AdcMuxInputType type,
    int channel = 0,
    double voltage = 0,
    int positiveChannel = 0,
    int negativeChannel = 0,
    int gain = 1)
{
    public readonly AdcMuxInputType Type = type;
    public readonly int Channel = channel;
    public readonly double Voltage = voltage;
    public readonly int PositiveChannel = positiveChannel;
    public readonly int NegativeChannel = negativeChannel;
    public readonly int Gain = gain;
}

public class AdcConfig(
    byte admux,
    byte adcsra,
    byte adcsrb,
    byte adcl,
    byte adch,
    byte didr0,
    byte adcInterrupt,
    byte numChannels,
    byte muxInputMask,
    ADCMuxConfiguration muxChannels,
    AdcReference?[] adcReferences)
{
    public readonly byte ADMUX = admux;
    public readonly byte ADCSRA = adcsra;
    public readonly byte ADCSRB = adcsrb;
    public readonly byte ADCL = adcl;
    public readonly byte ADCH = adch;
    public readonly byte DIDR0 = didr0;
    public readonly byte AdcInterrupt = adcInterrupt;
    public readonly byte NumChannels = numChannels;
    public readonly byte MuxInputMask = muxInputMask;
    public readonly ADCMuxConfiguration MuxChannels = muxChannels;
    public readonly AdcReference?[] AdcReferences = adcReferences;

    /// <summary>REFS1:0 after the shift of 6: 0x3, or 0x1 where only REFS0 exists (ATtiny13).</summary>
    public byte RefsMask { get; init; } = 0x3;

    /// <summary>The REFS2 bit in ADMUX (0x10 on the ATtiny25/45/85), 0 where there is none.</summary>
    public byte Refs2Mask { get; init; }

    /// <summary>The register that holds ADLAR: ADMUX, or ADCSRB on the ATtiny24/44/84.</summary>
    public byte AdlarRegister { get; init; } = admux;

    public byte AdlarMask { get; init; } = 0x20;

    /// <summary>MUX5 in ADCSRB: bit 3 on the ATmega2560, bit 5 on the ATmega32U4, 0 where MUX5 is in ADMUX or absent.</summary>
    public byte Mux5Mask { get; init; } = (byte)(numChannels > 8 ? 0x08 : 0);

    /// <summary>BIN in ADCSRB; 0 on chips whose differential results are always two's complement (ATmega2560).</summary>
    public byte BinMask { get; init; }

    /// <summary>IPR in ADCSRB (ATtiny25/45/85), which swaps the inputs of a differential pair.</summary>
    public byte IprMask { get; init; }

    /// <summary>The trigger source each ADTS2:0 value selects; null means the ATmega328P table.</summary>
    public AdcTriggerSource?[]? TriggerSources { get; init; }

    /// <summary>
    /// The interrupt flag behind each ADTS2:0 value. With it the ADC starts a conversion on the rising
    /// edge of the selected flag by itself; null leaves that to calls of <see cref="AdcPeripheral.Trigger"/>.
    /// </summary>
    public AdcTriggerFlag[]? TriggerFlags { get; init; }

    /// <summary>
    /// What the temperature sensor gives until the host sets <see cref="AdcPeripheral.TemperatureVoltage"/>:
    /// the typical value at +25 °C. The default is the ATmega328P's, 314 mV ("Temperature vs. Sensor Output
    /// Voltage (Typical Case)": 242 mV at -45 °C, 314 mV at +25 °C, 380 mV at +85 °C), about 292 with the 1.1 V
    /// reference. The sensor "varies from one chip to another": a sketch that uses constants fitted to one chip
    /// reads something else.
    /// </summary>
    public double TemperatureVoltage { get; init; } = 0.314;

    /// <summary>
    /// ADC clocks of a free running conversion after the first: 13, or 14 on the ATtiny24/44/84, whose table of
    /// conversion times gives "Free Running conversion 2.5 14" (sample-and-hold, conversion time).
    /// </summary>
    public byte FreeRunningClocks { get; init; } = 13;

    /// <summary>
    /// Differential conversions are synchronised to CKADC2, half the ADC clock, and take one ADC clock more when
    /// started while it is high and when free running (ATmega2560, "Differential Channels").
    /// </summary>
    public bool DifferentialSynchronisation { get; init; }

    /// <summary>A change of the REFS bits makes the next conversion an extended one of 25 ADC clocks (ATtiny25/45/85, ATtiny24/44/84).</summary>
    public bool RefsChangeExtendsConversion { get; init; }

    /// <summary>
    /// CBI on ADCSRA leaves a pending ADIF (ATtiny24/44/84, whose ADIF description warns of SBI only); elsewhere CBI, like
    /// SBI and any read-modify-write, writes the flag back as a one and clears it.
    /// </summary>
    public bool AdifKeptByCbi { get; init; }

    /// <summary>The bits of ADMUX the register table marks R/W; the others read as zero.</summary>
    public byte AdmuxMask { get; init; } = 0xff;

    /// <summary>The bits of ADCSRB the register table marks R/W; the others read as zero.</summary>
    public byte AdcsrbMask { get; init; } = 0xff;

    /// <summary>The bits of DIDR0 the register table marks R/W; the others read as zero.</summary>
    public byte Didr0Mask { get; init; } = 0xff;

    /// <summary>The PORTx address of the port that has the AREF pin, 0 where AREF is a pin of its own or absent.</summary>
    public ushort ArefPort { get; init; }

    /// <summary>The AREF pin's bit in that port.</summary>
    public byte ArefPin { get; init; }

    /// <summary>The reference selections (bit n for reference index n, see <see cref="AdcReferences"/>) that take the AREF pin from the port.</summary>
    public byte ArefReferences { get; init; }

    /// <summary>
    /// The selection takes the AREF pin only while ADEN is set (ATtiny25/45/85: "Voltage reference and input channel
    /// selections will not go into effect until ADEN is set"); the ATtiny24/44/84's Table 10-6 gives PA0's override from
    /// REFS0 alone.
    /// </summary>
    public bool ArefNeedsAden { get; init; }

    /// <summary>
    /// The ATmega328P's erratum 2.4.1 (DS80000855C): ACME set while MUX3 is 1 turns every multiplexer off until ACME is
    /// cleared. All silicon revisions of the ATmega48A/PA/88A/PA/168A/PA/328/P.
    /// </summary>
    public bool AcmeMux3Erratum { get; init; }
}

/// <summary>Where the interrupt flag of an auto trigger source is; a zero mask means the source has none.</summary>
public readonly record struct AdcTriggerFlag(ushort Register, byte Mask);