using System.Runtime.CompilerServices;
using AVR8Sharp.Core;

namespace AVR8Sharp.Core.Peripherals;

public class TimerPeripheral
{
    // Force Output Compare (FOC) bits
    const int FOCA = 1 << 7;
    const int FOCB = 1 << 6;
    const int FOCC = 1 << 5;

    const int TOP_OCRA = 1;
    const int TOP_ICR = 2;

    const int OC_TOGGLE = 1;

    // GTCCR bits
    const int TSM = 1 << 7;
    const int PSRASY = 1 << 1;
    const int PSRSYNC = 1 << 0;

    // ASSR bits; the update busy flags are indexed by AsyncTcnt..AsyncTccrb
    const int AS2 = 1 << 5;
    const int EXCLK = 1 << 6;
    private static readonly byte[] UpdateBusy = [1 << 4, 1 << 3, 1 << 2, 1 << 1, 1 << 0];
    const int AsyncTcnt = 0, AsyncOcra = 1, AsyncOcrb = 2, AsyncTccra = 3, AsyncTccrb = 4;

    // The timers of each CPU that share its GTCCR
    private static readonly ConditionalWeakTable<Cpu, List<TimerPeripheral>> GtccrTimers = new();

    public static readonly int[] Timer01Dividers = new[]
    {
        0,
        1,
        8,
        64,
        256,
        1024,
        0, // External clock - see ExternalClockMode
        0, // Ditto
    };

    public static readonly TimerConfig DefaultTimerBits = new TimerConfig(
        // TIFR bits
        tov: 1,
        ocfa: 2,
        ocfb: 4,
        ocfc: 0, // Unused

        // TIMSK bits
        toie: 1,
        ociea: 2,
        ocieb: 4,
        ociec: 0 // Unused
    );

    public static readonly TimerConfig Timer0Config = new TimerConfig(
        bits: 8,
        dividers: Timer01Dividers,
        captureInterrupt: 0, // Not Available
        comparatorAInterrupt: 0x1c,
        comparatorBInterrupt: 0x1e,
        comparatorCInterrupt: 0,
        overflowInterrupt: 0x20,
        tifr: 0x35,
        ocra: 0x47,
        ocrb: 0x48,
        ocrc: 0, // Not Available
        icr: 0, // Not Available
        tcnt: 0x46,
        tccra: 0x44,
        tccrb: 0x45,
        tccrc: 0, // Not Available
        timsk: 0x6e,
        comparatorPortA: GpioPort.PortDConfig.PORT,
        comparatorPinA: 6,
        comparatorPortB: GpioPort.PortDConfig.PORT,
        comparatorPinB: 5,
        comparatorPortC: 0, // Not Available
        comparatorPinC: 0,
        externalClockPort: GpioPort.PortDConfig.PORT,
        externalClockPin: 4,
        // Apply default bits
        tov: DefaultTimerBits.TOV,
        ocfa: DefaultTimerBits.OCFA,
        ocfb: DefaultTimerBits.OCFB,
        ocfc: DefaultTimerBits.OCFC,
        toie: DefaultTimerBits.TOIE,
        ociea: DefaultTimerBits.OCIEA,
        ocieb: DefaultTimerBits.OCIEB,
        ociec: DefaultTimerBits.OCIEC
    ) { Gtccr = 0x43 };

    public static readonly TimerConfig Timer1Config = new TimerConfig(
        bits: 16,
        dividers: Timer01Dividers,
        captureInterrupt: 0x14,
        comparatorAInterrupt: 0x16,
        comparatorBInterrupt: 0x18,
        comparatorCInterrupt: 0,
        overflowInterrupt: 0x1a,
        tifr: 0x36,
        ocra: 0x88,
        ocrb: 0x8a,
        ocrc: 0, // Not Available
        icr: 0x86,
        tcnt: 0x84,
        tccra: 0x80,
        tccrb: 0x81,
        tccrc: 0x82,
        timsk: 0x6f,
        comparatorPortA: GpioPort.PortBConfig.PORT,
        comparatorPinA: 1,
        comparatorPortB: GpioPort.PortBConfig.PORT,
        comparatorPinB: 2,
        comparatorPortC: 0, // Not Available
        comparatorPinC: 0,
        externalClockPort: GpioPort.PortDConfig.PORT,
        externalClockPin: 5,
        icpPort: GpioPort.PortBConfig.PORT,
        icpPin: 0,
        // Apply default bits
        tov: DefaultTimerBits.TOV,
        ocfa: DefaultTimerBits.OCFA,
        ocfb: DefaultTimerBits.OCFB,
        ocfc: DefaultTimerBits.OCFC,
        icf: 0x20,  // ICF1 = TIFR1 bit 5 (ATmega328P datasheet)
        toie: DefaultTimerBits.TOIE,
        ociea: DefaultTimerBits.OCIEA,
        ocieb: DefaultTimerBits.OCIEB,
        ociec: DefaultTimerBits.OCIEC,
        icie: 0x20  // ICIE1 = TIMSK1 bit 5 (ATmega328P datasheet)
    ) { Gtccr = 0x43 };

    public static readonly TimerConfig Timer2Config = new TimerConfig(
        bits: 8,
        dividers:
        [
            0,
            1,
            8,
            32,
            64,
            128,
            256,
            1024
        ],
        captureInterrupt: 0, // Not Available
        comparatorAInterrupt: 0x0e,
        comparatorBInterrupt: 0x10,
        comparatorCInterrupt: 0,
        overflowInterrupt: 0x12,
        tifr: 0x37,
        ocra: 0xb3,
        ocrb: 0xb4,
        ocrc: 0, // Not Available
        icr: 0, // Not Available
        tcnt: 0xb2,
        tccra: 0xb0,
        tccrb: 0xb1,
        tccrc: 0, // Not Available
        timsk: 0x70,
        comparatorPortA: GpioPort.PortBConfig.PORT,
        comparatorPinA: 3,
        comparatorPortB: GpioPort.PortDConfig.PORT,
        comparatorPinB: 3,
        comparatorPortC: 0, // Not Available
        comparatorPinC: 0,
        externalClockPort: 0, // Not Available
        externalClockPin: 0,
        // Apply default bits
        tov: DefaultTimerBits.TOV,
        ocfa: DefaultTimerBits.OCFA,
        ocfb: DefaultTimerBits.OCFB,
        ocfc: DefaultTimerBits.OCFC,
        toie: DefaultTimerBits.TOIE,
        ociea: DefaultTimerBits.OCIEA,
        ocieb: DefaultTimerBits.OCIEB,
        ociec: DefaultTimerBits.OCIEC
    ) { Gtccr = 0x43, AsyncPrescaler = true, Assr = 0xb6 };

    // ── ATmega2560 ──────────────────────────────────────────────────────────
    // Naming: Mega2560Timer<N>Config. Interrupt "address" values are word indices = avr-libc vector
    // number x 2. Output compare / T / ICP pins follow the ATmega2560 datasheet pin table.

    /// <summary>ATmega2560 Timer0: 8-bit, OC0A = PB7, OC0B = PG5, T0 = PD7. Vectors COMPA 0x2A, COMPB 0x2C, OVF 0x2E.</summary>
    public static readonly TimerConfig Mega2560Timer0Config = Timer0Config.CreateNew(
        comparatorAInterrupt: 0x2a,
        comparatorBInterrupt: 0x2c,
        overflowInterrupt: 0x2e,
        comparatorPortA: GpioPort.Mega2560PortBConfig.PORT,
        comparatorPinA: 7,
        comparatorPortB: GpioPort.Mega2560PortGConfig.PORT,
        comparatorPinB: 5,
        externalClockPort: GpioPort.Mega2560PortDConfig.PORT,
        externalClockPin: 7,
        modulatorChannel: 'A');

    /// <summary>ATmega2560 Timer1: 16-bit with channel C (OCR1C 0x8C), OC1A = PB5, OC1B = PB6, OC1C = PB7, T1 = PD6, ICP1 = PD4. Vectors CAPT 0x20, COMPA 0x22, COMPB 0x24, COMPC 0x26, OVF 0x28.</summary>
    public static readonly TimerConfig Mega2560Timer1Config = Timer1Config.CreateNew(
        captureInterrupt: 0x20,
        comparatorAInterrupt: 0x22,
        comparatorBInterrupt: 0x24,
        comparatorCInterrupt: 0x26,
        overflowInterrupt: 0x28,
        ocrc: 0x8c,
        ocfc: 0x08,
        ociec: 0x08,
        comparatorPortA: GpioPort.Mega2560PortBConfig.PORT,
        comparatorPinA: 5,
        comparatorPortB: GpioPort.Mega2560PortBConfig.PORT,
        comparatorPinB: 6,
        comparatorPortC: GpioPort.Mega2560PortBConfig.PORT,
        comparatorPinC: 7,
        externalClockPort: GpioPort.Mega2560PortDConfig.PORT,
        externalClockPin: 6,
        icpPort: GpioPort.Mega2560PortDConfig.PORT,
        icpPin: 4,
        modulatorChannel: 'C');

    /// <summary>ATmega2560 Timer2: 8-bit async, OC2A = PB4, OC2B = PH6. Vectors COMPA 0x1A, COMPB 0x1C, OVF 0x1E.</summary>
    public static readonly TimerConfig Mega2560Timer2Config = Timer2Config.CreateNew(
        comparatorAInterrupt: 0x1a,
        comparatorBInterrupt: 0x1c,
        overflowInterrupt: 0x1e,
        comparatorPortA: GpioPort.Mega2560PortBConfig.PORT,
        comparatorPinA: 4,
        comparatorPortB: GpioPort.Mega2560PortHConfig.PORT,
        comparatorPinB: 6,
        sleepWithinTosc1CycleLosesInterrupt: true);

    /// <summary>ATmega2560 Timer3: 16-bit, OC3A/B/C = PE3/PE4/PE5, T3 = PE6, ICP3 = PE7. Vectors CAPT 0x3E, COMPA 0x40, COMPB 0x42, COMPC 0x44, OVF 0x46.</summary>
    public static readonly TimerConfig Mega2560Timer3Config = new TimerConfig(
        bits: 16,
        dividers: Timer01Dividers,
        captureInterrupt: 0x3e,
        comparatorAInterrupt: 0x40,
        comparatorBInterrupt: 0x42,
        comparatorCInterrupt: 0x44,
        overflowInterrupt: 0x46,
        tifr: 0x38,
        ocra: 0x98,
        ocrb: 0x9a,
        ocrc: 0x9c,
        icr: 0x96,
        tcnt: 0x94,
        tccra: 0x90,
        tccrb: 0x91,
        tccrc: 0x92,
        timsk: 0x71,
        comparatorPortA: GpioPort.Mega2560PortEConfig.PORT,
        comparatorPinA: 3,
        comparatorPortB: GpioPort.Mega2560PortEConfig.PORT,
        comparatorPinB: 4,
        comparatorPortC: GpioPort.Mega2560PortEConfig.PORT,
        comparatorPinC: 5,
        externalClockPort: GpioPort.Mega2560PortEConfig.PORT,
        externalClockPin: 6,
        icpPort: GpioPort.Mega2560PortEConfig.PORT,
        icpPin: 7,
        tov: DefaultTimerBits.TOV,
        ocfa: DefaultTimerBits.OCFA,
        ocfb: DefaultTimerBits.OCFB,
        ocfc: 0x08,
        icf: 0x20,
        toie: DefaultTimerBits.TOIE,
        ociea: DefaultTimerBits.OCIEA,
        ocieb: DefaultTimerBits.OCIEB,
        ociec: 0x08,
        icie: 0x20
    ) { Gtccr = 0x43 };

    /// <summary>ATmega2560 Timer4: 16-bit, OC4A/B/C = PH3/PH4/PH5, T4 = PH7, ICP4 = PL0. Vectors CAPT 0x52, COMPA 0x54, COMPB 0x56, COMPC 0x58, OVF 0x5A.</summary>
    public static readonly TimerConfig Mega2560Timer4Config = new TimerConfig(
        bits: 16,
        dividers: Timer01Dividers,
        captureInterrupt: 0x52,
        comparatorAInterrupt: 0x54,
        comparatorBInterrupt: 0x56,
        comparatorCInterrupt: 0x58,
        overflowInterrupt: 0x5a,
        tifr: 0x39,
        ocra: 0xa8,
        ocrb: 0xaa,
        ocrc: 0xac,
        icr: 0xa6,
        tcnt: 0xa4,
        tccra: 0xa0,
        tccrb: 0xa1,
        tccrc: 0xa2,
        timsk: 0x72,
        comparatorPortA: GpioPort.Mega2560PortHConfig.PORT,
        comparatorPinA: 3,
        comparatorPortB: GpioPort.Mega2560PortHConfig.PORT,
        comparatorPinB: 4,
        comparatorPortC: GpioPort.Mega2560PortHConfig.PORT,
        comparatorPinC: 5,
        externalClockPort: GpioPort.Mega2560PortHConfig.PORT,
        externalClockPin: 7,
        icpPort: GpioPort.Mega2560PortLConfig.PORT,
        icpPin: 0,
        tov: DefaultTimerBits.TOV,
        ocfa: DefaultTimerBits.OCFA,
        ocfb: DefaultTimerBits.OCFB,
        ocfc: 0x08,
        icf: 0x20,
        toie: DefaultTimerBits.TOIE,
        ociea: DefaultTimerBits.OCIEA,
        ocieb: DefaultTimerBits.OCIEB,
        ociec: 0x08,
        icie: 0x20
    ) { Gtccr = 0x43 };

    /// <summary>ATmega2560 Timer5: 16-bit, OC5A/B/C = PL3/PL4/PL5, T5 = PL2, ICP5 = PL1. Vectors CAPT 0x5C, COMPA 0x5E, COMPB 0x60, COMPC 0x62, OVF 0x64.</summary>
    public static readonly TimerConfig Mega2560Timer5Config = new TimerConfig(
        bits: 16,
        dividers: Timer01Dividers,
        captureInterrupt: 0x5c,
        comparatorAInterrupt: 0x5e,
        comparatorBInterrupt: 0x60,
        comparatorCInterrupt: 0x62,
        overflowInterrupt: 0x64,
        tifr: 0x3a,
        ocra: 0x128,
        ocrb: 0x12a,
        ocrc: 0x12c,
        icr: 0x126,
        tcnt: 0x124,
        tccra: 0x120,
        tccrb: 0x121,
        tccrc: 0x122,
        timsk: 0x73,
        comparatorPortA: GpioPort.Mega2560PortLConfig.PORT,
        comparatorPinA: 3,
        comparatorPortB: GpioPort.Mega2560PortLConfig.PORT,
        comparatorPinB: 4,
        comparatorPortC: GpioPort.Mega2560PortLConfig.PORT,
        comparatorPinC: 5,
        externalClockPort: GpioPort.Mega2560PortLConfig.PORT,
        externalClockPin: 2,
        icpPort: GpioPort.Mega2560PortLConfig.PORT,
        icpPin: 1,
        tov: DefaultTimerBits.TOV,
        ocfa: DefaultTimerBits.OCFA,
        ocfb: DefaultTimerBits.OCFB,
        ocfc: 0x08,
        icf: 0x20,
        toie: DefaultTimerBits.TOIE,
        ociea: DefaultTimerBits.OCIEA,
        ocieb: DefaultTimerBits.OCIEB,
        ociec: 0x08,
        icie: 0x20
    ) { Gtccr = 0x43 };

    public static readonly WgmConfig[] WgmModes8Bit =
    [
        new WgmConfig(mode: TimerMode.Normal, timerTopValue: 0xff, ocrUpdateMode: OcrUpdateMode.Immediate,
            tovUpdateMode: TovUpdateMode.Max, flags: 0),
        new WgmConfig(mode: TimerMode.PWMPhaseCorrect, timerTopValue: 0xff, ocrUpdateMode: OcrUpdateMode.Top,
            tovUpdateMode: TovUpdateMode.Bottom, flags: 0),
        new WgmConfig(mode: TimerMode.CTC, timerTopValue: TOP_OCRA, ocrUpdateMode: OcrUpdateMode.Immediate,
            tovUpdateMode: TovUpdateMode.Max, flags: 0),
        new WgmConfig(mode: TimerMode.FastPWM, timerTopValue: 0xff, ocrUpdateMode: OcrUpdateMode.Bottom,
            tovUpdateMode: TovUpdateMode.Max, flags: 0),
        new WgmConfig(mode: TimerMode.Reserved, timerTopValue: 0xff, ocrUpdateMode: OcrUpdateMode.Immediate,
            tovUpdateMode: TovUpdateMode.Max, flags: 0),
        new WgmConfig(mode: TimerMode.PWMPhaseCorrect, timerTopValue: TOP_OCRA, ocrUpdateMode: OcrUpdateMode.Top,
            tovUpdateMode: TovUpdateMode.Bottom, flags: OC_TOGGLE),
        new WgmConfig(mode: TimerMode.Reserved, timerTopValue: 0xff, ocrUpdateMode: OcrUpdateMode.Immediate,
            tovUpdateMode: TovUpdateMode.Max, flags: 0),
        new WgmConfig(mode: TimerMode.FastPWM, timerTopValue: TOP_OCRA, ocrUpdateMode: OcrUpdateMode.Bottom,
            tovUpdateMode: TovUpdateMode.Top, flags: OC_TOGGLE),
    ];

    public static readonly WgmConfig[] WgmModes16Bits =
    [
        new WgmConfig(mode: TimerMode.Normal, timerTopValue: 0xffff, ocrUpdateMode: OcrUpdateMode.Immediate,
            tovUpdateMode: TovUpdateMode.Max, flags: 0),
        new WgmConfig(mode: TimerMode.PWMPhaseCorrect, timerTopValue: 0x00ff, ocrUpdateMode: OcrUpdateMode.Top,
            tovUpdateMode: TovUpdateMode.Bottom, flags: 0),
        new WgmConfig(mode: TimerMode.PWMPhaseCorrect, timerTopValue: 0x01ff, ocrUpdateMode: OcrUpdateMode.Top,
            tovUpdateMode: TovUpdateMode.Bottom, flags: 0),
        new WgmConfig(mode: TimerMode.PWMPhaseCorrect, timerTopValue: 0x03ff, ocrUpdateMode: OcrUpdateMode.Top,
            tovUpdateMode: TovUpdateMode.Bottom, flags: 0),
        new WgmConfig(mode: TimerMode.CTC, timerTopValue: TOP_OCRA, ocrUpdateMode: OcrUpdateMode.Immediate,
            tovUpdateMode: TovUpdateMode.Max, flags: 0),
        new WgmConfig(mode: TimerMode.FastPWM, timerTopValue: 0x00ff, ocrUpdateMode: OcrUpdateMode.Bottom,
            tovUpdateMode: TovUpdateMode.Top, flags: 0),
        new WgmConfig(mode: TimerMode.FastPWM, timerTopValue: 0x01ff, ocrUpdateMode: OcrUpdateMode.Bottom,
            tovUpdateMode: TovUpdateMode.Top, flags: 0),
        new WgmConfig(mode: TimerMode.FastPWM, timerTopValue: 0x03ff, ocrUpdateMode: OcrUpdateMode.Bottom,
            tovUpdateMode: TovUpdateMode.Top, flags: 0),
        new WgmConfig(mode: TimerMode.PWMPhaseFrequencyCorrect, timerTopValue: TOP_ICR,
            ocrUpdateMode: OcrUpdateMode.Bottom, tovUpdateMode: TovUpdateMode.Bottom, flags: 0),
        new WgmConfig(mode: TimerMode.PWMPhaseFrequencyCorrect, timerTopValue: TOP_OCRA,
            ocrUpdateMode: OcrUpdateMode.Bottom, tovUpdateMode: TovUpdateMode.Bottom, flags: OC_TOGGLE),
        new WgmConfig(mode: TimerMode.PWMPhaseCorrect, timerTopValue: TOP_ICR, ocrUpdateMode: OcrUpdateMode.Top,
            tovUpdateMode: TovUpdateMode.Bottom, flags: 0),
        new WgmConfig(mode: TimerMode.PWMPhaseCorrect, timerTopValue: TOP_OCRA, ocrUpdateMode: OcrUpdateMode.Top,
            tovUpdateMode: TovUpdateMode.Bottom, flags: OC_TOGGLE),
        new WgmConfig(mode: TimerMode.CTC, timerTopValue: TOP_ICR, ocrUpdateMode: OcrUpdateMode.Immediate,
            tovUpdateMode: TovUpdateMode.Max, flags: 0),
        new WgmConfig(mode: TimerMode.Reserved, timerTopValue: 0xffff, ocrUpdateMode: OcrUpdateMode.Immediate,
            tovUpdateMode: TovUpdateMode.Max, flags: 0),
        new WgmConfig(mode: TimerMode.FastPWM, timerTopValue: TOP_ICR, ocrUpdateMode: OcrUpdateMode.Bottom,
            tovUpdateMode: TovUpdateMode.Top, flags: OC_TOGGLE),
        new WgmConfig(mode: TimerMode.FastPWM, timerTopValue: TOP_OCRA, ocrUpdateMode: OcrUpdateMode.Bottom,
            tovUpdateMode: TovUpdateMode.Top, flags: OC_TOGGLE),
    ];

    private readonly Cpu _cpu;
    // The timer counts in the cycles of this clock and schedules on it, so it stands still where the chip stops it
    private readonly ClockGate _clock;

    /// <summary>The timer's clock, for the power reduction register (PRTIMn).</summary>
    public ClockGate ClockGate => _clock;

    // PRTIMn set: "The current state of the peripheral is frozen and the I/O registers can not be read or written"
    // (ATmega328P 10.9; ATmega2560 11.8: "The associated registers can not be read or written"). A write changes
    // nothing, a read gives what the register holds and moves nothing
    // PRTIM2 "shuts down the Timer/Counter2 module in synchronous mode (AS2 is 0)": not on its crystal
    private bool Frozen => _clock.PowerReduced && !_async;

    // A register this timer shares with another (TIMSK and TIFR of the ATtiny85): its own bits keep their value
    // while it is frozen, the others take the write. shortcut: a write the hooks before this one left equal to the
    // old value is taken as not yet stored, which is wrong only for a write that changes nobody's bits but frozen ones
    private bool KeepFrozenBits(ushort address, byte value, byte oldValue, int mine)
    {
        var data = _cpu.Mmio.Data[address];
        var written = data == oldValue ? value : data;
        _cpu.Mmio.Data[address] = (byte)((written & ~mine) | (oldValue & mine));
        return true;
    }
    private readonly TimerConfig _config;

    private readonly int _max;
    private readonly bool _hasCaptureInterrupt;
    // _lastCycle, _prescalerEpoch and _divider are in timer time, see Now: CPU cycles unless Timer2 runs from TOSC1
    private ulong _lastCycle = 0;

    // The prescaler runs free from this cycle (CPU reset or prescaler reset), whatever the clock select. On the
    // synchronous clock it is a cycle of _prescalerClock: the prescaler is not part of the timer's module, and a PRTIMn
    // that stops the counter leaves it running ("Timer/Counter0 and Timer/Counter1 share the same prescaler module",
    // "The prescaler is free running"), so a timer stopped by its power reduction bit counts again in its phase
    private ulong _prescalerEpoch;
    private readonly ClockGate _prescalerClock;
    private ulong _prescalerOffsetSeen;
    // Prescaler time less timer time: the cycles PRTIMn has kept the counter stopped
    private ulong PrescalerOffset => _async ? 0 : _prescalerClock.Cycles - _clock.Cycles;
    // TSM keeps the prescaler reset asserted: the timer is halted
    private bool _prescalerHeld;

    // Asynchronous clocking (AS2): timer time counts CPU cycles since _timeBase times _timeScale, so a
    // CPU cycle is CrystalFrequency units and a TOSC1 period ClockFrequency units, both exact
    private bool _async;
    private ulong _timeBase;
    private ulong _timeScale = 1;
    private ulong _prescalerTick = 1;
    private uint _clockFrequency = 16_000_000;
    private uint _crystalFrequency = 32_768;
    // The temporary registers of TCNT2, OCR2A, OCR2B, TCCR2A and TCCR2B, latched on the second TOSC1 edge
    private readonly byte[] _asyncTemp = new byte[5];
    private readonly ClockEventHandle[] _asyncLatchEvents = new ClockEventHandle[5];
    private readonly Action[]? _asyncLatchActions;
    // Interrupt flags in asynchronous mode reach TIFR2 one timer clock and 3 CPU cycles late
    private readonly ClockEventHandle[] _flagEvents = new ClockEventHandle[5];
    private readonly Action[]? _flagActions;
    private readonly Action? _asyncPrescalerResetAction;
    private ClockEventHandle _asyncPrescalerResetEvent;
    private ulong _asyncPrescalerResetEpoch;

    // Lazy scheduling: the count event is only scheduled for the next timer clock on which
    // something other than the counter changes (a compare match, a compare output, TOP,
    // BOTTOM, an overflow). _boring is how many clocks ahead of _lastCycle are known to be
    // such plain counts; they are added to _tcnt in one go when the event fires, or
    // earlier when a register access needs the counter. 0 is per-clock scheduling.
    private int _boring = 0;

    // The most CPU cycles between two Tick() calls for which the lazy schedule is the
    // per-clock one in every configuration: periods shorter than this are not scheduled
    // lazily, see BoringClocks(). An instruction plus an interrupt entry stays under 16.
    internal const int MaxStep = 64;

    /// <summary>Schedules the count event on every timer clock, as it was before lazy scheduling.</summary>
    internal bool EagerScheduling;

    /// <summary>How many times the count clock event has fired.</summary>
    internal int CountEvents;

    private ushort _ocrA = 0;
    private ushort _nextOcrA = 0;
    private ushort _ocrB = 0;
    private ushort _nextOcrB = 0;
    private readonly bool _hasOcrC;
    private ushort _ocrC = 0;
    private ushort _nextOcrC = 0;
    private OcrUpdateMode _ocrUpdateMode = OcrUpdateMode.Immediate;
    private TovUpdateMode _tovUpdateMode = TovUpdateMode.Max;
    private ushort _icr = 0; // Only for 16-bit timers
    private TimerMode _timerMode;
    private int _topValue;
    private ushort _tcnt = 0;
    private ushort _tcntNext = 0;
    private byte _compA = 0;
    // OCnx has its pin (COMnx not 0, but for the rows that disconnect it in words)
    private bool _connA, _connB, _connC;
    private byte _compB = 0;
    private byte _compC = 0;
    private bool _tcntUpdated = false;
    // The value a CPU write left in TCNTn until the first timer clock counts from it, else -1
    private int _tcntWritten = -1;
    private bool _updateDivider = false;
    private bool _countingUp = true;
    private ulong _divider = 0;
    private int _cachedTop;
    private GpioPort? _externalClockPort;
    private readonly Action _countAction;
    private ClockEventHandle _countEvent;
    private readonly Action<bool> _externalClockAction;

    // This is the temporary register used to access 16-bit registers (section 16.3 of the datasheet)
    private byte _highByteTemp = 0;

    // Interrupts
    private readonly InterruptConfig _ovf;
    private readonly InterruptConfig _ocfa;
    private readonly InterruptConfig _ocfb;
    private readonly InterruptConfig _ocfc;
    private readonly InterruptConfig? _capt; // Input Capture — only for 16-bit timers

    /// <summary>
    /// Raised on the cycle of every overflow, compare match and input capture, whether or not its flag was
    /// already set or its interrupt is enabled. The USI takes its clock from the compare match this way.
    /// </summary>
    public Action<TimerEvent>? OnTimerEvent;

    /// <summary>
    /// The CPU clock in Hz (16,000,000 by default), which converts TOSC1 periods into CPU cycles while
    /// AS2 in ASSR clocks the timer asynchronously. The datasheet asks for more than four times
    /// <see cref="CrystalFrequency"/>. A board whose clock is not 16 MHz sets it.
    /// </summary>
    public uint ClockFrequency
    {
        get => _clockFrequency;
        set { _clockFrequency = value; if (_async) SwitchClock(); }
    }

    /// <summary>
    /// The frequency in Hz on TOSC1 (32,768 by default): the watch crystal, or the external clock
    /// with EXCLK set. Only used while AS2 in ASSR clocks the timer asynchronously.
    /// </summary>
    public uint CrystalFrequency
    {
        get => _crystalFrequency;
        set { _crystalFrequency = value; if (_async) SwitchClock(); }
    }

    // Timer time: CPU cycles, or in asynchronous mode units of 1 / (ClockFrequency * CrystalFrequency) s
    private ulong Now => (_clock.Cycles - _timeBase) * _timeScale;

    // CPU cycles from now to the first CPU cycle at or after timer time t
    private int CyclesUntil(ulong t) => (int)(_timeBase + (t + _timeScale - 1) / _timeScale - _clock.Cycles);

    public byte TCCRA
    {
        get { return _cpu.Mmio.Data[_config.TCCRA]; }
    }

    public byte TCCRB
    {
        get { return _cpu.Mmio.Data[_config.TCCRB]; }
    }

    public byte TIMSK
    {
        get { return _cpu.Mmio.Data[_config.TIMSK]; }
    }

    public int CS
    {
        get { return TCCRB & 0x7; }
    }

    public int WGM
    {
        get
        {
            var mask = _config.Bits == 16 ? 0x18 : 0x8;
            return ((TCCRB & mask) >> 1) | (TCCRA & 0x3);
        }
    }

    public int TOP
    {
        get
        {
            switch (_topValue)
            {
                case TOP_OCRA:
                    return _ocrA;
                case TOP_ICR:
                    return _icr;
                default:
                    return _topValue;
            }
        }
    }

    public int OcrMask
    {
        get
        {
            switch (_topValue)
            {
                case TOP_OCRA:
                case TOP_ICR:
                    return 0xffff;
                default:
                    return _topValue;
            }
        }
    }

    public int DebugTCNT
    {
        get
        {
            Sync();
            return _tcnt;
        }
    }

    public TimerPeripheral(Cpu cpu, TimerConfig config)
    {
        _cpu = cpu;
        _config = config;
        _clock = cpu.CreateClockGate(SynchronousKind);
        _prescalerClock = cpu.CreateClockGate(SynchronousKind);
        _clock.Resumed = PowerReductionReleased;

        _max = config.Bits == 16 ? 0xffff : 0xff;
        _hasOcrC = config.OCRC != 0;
        _hasCaptureInterrupt = config.CaptureInterrupt != 0 && config.ICF != 0;

        _countAction = () => Count(true, false);
        _externalClockAction = ExternalClockCallback;
        _tnLine = new EdgeLine(cpu, _clock, TnEdgeArrived);
        _captureLine = new EdgeLine(cpu, _clock, CaptureInputChanged);

        _ovf = new InterruptConfig(
            address: config.OverflowInterrupt,
            enableRegister: config.TIMSK,
            enableMask: config.TOIE,
            flagRegister: config.TIFR,
            flagMask: config.TOV
        );

        _ocfa = new InterruptConfig(
            address: config.ComparatorAInterrupt,
            enableRegister: config.TIMSK,
            enableMask: config.OCIEA,
            flagRegister: config.TIFR,
            flagMask: config.OCFA
        );

        _ocfb = new InterruptConfig(
            address: config.ComparatorBInterrupt,
            enableRegister: config.TIMSK,
            enableMask: config.OCIEB,
            flagRegister: config.TIFR,
            flagMask: config.OCFB
        );

        _ocfc = new InterruptConfig(
            address: config.ComparatorCInterrupt,
            enableRegister: config.TIMSK,
            enableMask: config.OCIEC,
            flagRegister: config.TIFR,
            flagMask: config.OCFC
        );

        if (_hasCaptureInterrupt)
        {
            _capt = new InterruptConfig(
                address: config.CaptureInterrupt,
                enableRegister: config.TIMSK,
                enableMask: config.ICIE,
                flagRegister: config.TIFR,
                flagMask: config.ICF
            );
        }

        UpdateWgmConfig();

        cpu.Mmio.RegisterRead(config.TCNT, ReadTcnt);
        cpu.Mmio.RegisterWrite(config.TCNT, WriteTcnt);

        cpu.Mmio.RegisterWrite(config.OCRA, WriteOcra);
        cpu.Mmio.RegisterWrite(config.OCRB, WriteOcrb);
        if (_hasOcrC)
        {
            cpu.Mmio.RegisterWrite(config.OCRC, WriteOcrc);
        }

        if (_config.Bits == 16)
        {
            cpu.Mmio.RegisterWrite(config.ICR, WriteIcr);

            // "Each 16-bit timer has a single 8-bit register for temporary storing of the high byte of the 16-bit
            // access. The same temporary register is shared between all 16-bit registers within each 16-bit timer"
            // (Accessing 16-bit Registers). A high byte write goes to TEMP and nowhere else; the low byte write
            // stores both. The data memory of each high byte keeps the register's own high byte
            Func<byte, byte, ushort, byte, bool> writeTemp = (value, _, _, _) =>
            {
                if (!Frozen) _highByteTemp = value;
                return true;
            };
            // "When the CPU does an access to the TCNTnH I/O location, the CPU accesses the high byte temporary
            // register (TEMP)", and "When the CPU reads the ICRnH I/O location it will access the TEMP Register"
            Func<ushort, byte> readTemp = _ => _highByteTemp;

            cpu.Mmio.RegisterWrite((ushort)(config.TCNT + 1), writeTemp);
            cpu.Mmio.RegisterRead((ushort)(config.TCNT + 1), readTemp);
            cpu.Mmio.RegisterWrite((ushort)(config.OCRA + 1), writeTemp);
            cpu.Mmio.RegisterWrite((ushort)(config.OCRB + 1), writeTemp);
            if (_hasOcrC)
            {
                cpu.Mmio.RegisterWrite((ushort)(config.OCRC + 1), writeTemp);
            }

            cpu.Mmio.RegisterWrite((ushort)(config.ICR + 1), writeTemp);
            cpu.Mmio.RegisterRead((ushort)(config.ICR + 1), readTemp);
            // "When the low byte is read the high byte is copied into the high byte temporary register (TEMP)"
            cpu.Mmio.RegisterRead(config.ICR, addr =>
            {
                if (!Frozen) _highByteTemp = _cpu.Mmio.Data[addr + 1];
                return _cpu.Mmio.Data[addr];
            });
        }

        cpu.Mmio.RegisterWrite(config.TCCRA, (value, _, _, _) =>
        {
            if (Frozen) return true;
            if (_async) return Defer(AsyncTccra, value);
            WriteTccra(value);
            return true;
        });

        cpu.Mmio.RegisterWrite(config.TCCRB, (value, _, _, _) =>
        {
            if (Frozen) return true;
            if (_async) return Defer(AsyncTccrb, value);
            WriteTccrb(value);
            return true;
        });

        if (_config.TCCRC != 0)
        {
            cpu.Mmio.RegisterWrite(config.TCCRC, (value, _, _, _) =>
            {
                if (Frozen) return true;
                CheckForceCompare(value);
                // "The FOCnA/FOCnB/FOCnC bits are always read as zero": strobes, never stored
                _cpu.Mmio.Data[_config.TCCRC] = (byte)(value & ~(FOCA | FOCB | FOCC));
                return true;
            });
        }

        cpu.Mmio.RegisterWrite(config.TIFR, (value, _, _, mask) =>
        {
            // TIFR flags are cleared by writing 1; writing 0 leaves them untouched (datasheet:
            // "cleared by writing a logic one"), so the written value is never stored.
            if (Frozen) return true;
            // "The CBI and SBI instructions will only operate on the specified bit" (I/O Memory): SBI clears its own
            // flag and no other that reads as set, CBI clears none
            value &= mask;
            _cpu.ClearInterruptByFlag(_ovf, value);
            _cpu.ClearInterruptByFlag(_ocfa, value);
            _cpu.ClearInterruptByFlag(_ocfb, value);
            if (_hasOcrC) _cpu.ClearInterruptByFlag(_ocfc, value);
            if (_hasCaptureInterrupt) _cpu.ClearInterruptByFlag(_capt!, value);
            return true;
        });

        cpu.Mmio.RegisterWrite(config.TIMSK, (value, oldValue, address, _) =>
        {
            if (Frozen) return KeepFrozenBits(address, value, oldValue, config.TOIE | config.OCIEA | config.OCIEB | config.OCIEC | config.ICIE);
            _cpu.UpdateInterruptEnable(_ovf, value);
            _cpu.UpdateInterruptEnable(_ocfa, value);
            _cpu.UpdateInterruptEnable(_ocfb, value);
            if (_hasOcrC) _cpu.UpdateInterruptEnable(_ocfc, value);
            if (_hasCaptureInterrupt) _cpu.UpdateInterruptEnable(_capt!, value);
            return false;
        });

        if (config.Gtccr != 0)
        {
            if (!GtccrTimers.TryGetValue(cpu, out var timers))
            {
                timers = [];
                GtccrTimers.Add(cpu, timers);
                var gtccr = config.Gtccr;
                cpu.Mmio.RegisterWrite(gtccr, (value, _, _, _) =>
                {
                    WriteGtccr(cpu, timers, gtccr, value);
                    return true;
                });
            }

            timers.Add(this);
        }

        if (config.Assr != 0)
        {
            _asyncLatchActions = [() => Latch(AsyncTcnt), () => Latch(AsyncOcra), () => Latch(AsyncOcrb), () => Latch(AsyncTccra), () => Latch(AsyncTccrb)];
            _flagActions = [() => RaiseFlag(_ovf, TimerEvent.Overflow), () => RaiseFlag(_ocfa, TimerEvent.CompareA), () => RaiseFlag(_ocfb, TimerEvent.CompareB), () => { }, () => { }];
            _asyncPrescalerResetAction = AsyncPrescalerReset;
            _ioClock = cpu.CreateClockGate(ClockKind.Io);
            cpu.OnSleep += _ => EnteringSleep();
            // Reading OCR2x and TCCR2x returns the temporary register, TCNT2 the counter
            cpu.Mmio.RegisterRead(config.OCRA, ReadAsyncTemp);
            cpu.Mmio.RegisterRead(config.OCRB, ReadAsyncTemp);
            cpu.Mmio.RegisterRead(config.TCCRA, ReadAsyncTemp);
            cpu.Mmio.RegisterRead(config.TCCRB, ReadAsyncTemp);
            cpu.Mmio.RegisterWrite(config.Assr, (value, old, _, _) =>
            {
                if (Frozen) return true;
                // EXCLK and AS2 are writable, the update busy flags are not
                _cpu.Mmio.Data[_config.Assr] = (byte)((value & (EXCLK | AS2)) | (old & 0x1f));
                var async = (value & AS2) != 0;
                if (async != _async)
                {
                    _async = async;
                    SwitchClock();
                }

                return true;
            });
        }

        _prescalerEpoch = _prescalerClock.Cycles;
        cpu.OnPeripheralReset += ResetFromCpu;
        TryAttachIcp();
        TryAttachTn();
    }

    private void WriteTccra(byte value)
    {
        Sync();
        _cpu.Mmio.Data[_config.TCCRA] = value;
        UpdateWgmConfig();
        Reschedule();
    }

    private void WriteTccrb(byte value)
    {
        Sync();
        _boring = 0;
        if (_config.TCCRC == 0)
        {
            CheckForceCompare(value);
            value &= ~(FOCA | FOCB) & 0xff;
        }

        _cpu.Mmio.Data[_config.TCCRB] = value;
        TryAttachIcp();
        _updateDivider = true;
        _cpu.CancelClockEvent(_countEvent);
        _countEvent = _cpu.ScheduleClockEvent(_countAction, 0, _clock);
        UpdateWgmConfig();
    }

    /// <summary>
    /// A write to TCNT2, OCR2x or TCCR2x in asynchronous mode goes to its temporary register and sets
    /// its update busy flag in ASSR; the value is latched after two positive edges on TOSC1. A second
    /// write while the flag is set replaces the value in transfer (the chip may corrupt it instead).
    /// </summary>
    private bool Defer(int index, byte value)
    {
        _asyncTemp[index] = value;
        if ((_cpu.Mmio.Data[_config.Assr] & UpdateBusy[index]) == 0)
        {
            _cpu.Mmio.Data[_config.Assr] |= UpdateBusy[index];
            _asyncLatchEvents[index] = _cpu.ScheduleClockEvent(_asyncLatchActions![index], CyclesUntil(ToscEdge(2)), _clock);
        }

        return true;
    }

    private void Latch(int index)
    {
        _cpu.Mmio.Data[_config.Assr] &= (byte)~UpdateBusy[index];
        var value = _asyncTemp[index];
        switch (index)
        {
            case AsyncTcnt:
                ApplyTcnt(value);
                _cpu.Mmio.Data[_config.TCNT] = value;
                break;
            case AsyncOcra:
                ApplyOcra(value);
                _cpu.Mmio.Data[_config.OCRA] = value;
                break;
            case AsyncOcrb:
                ApplyOcrb(value);
                _cpu.Mmio.Data[_config.OCRB] = value;
                break;
            case AsyncTccra:
                WriteTccra(value);
                break;
            default:
                WriteTccrb(value);
                break;
        }
    }

    private byte ReadAsyncTemp(ushort addr)
    {
        var index = addr == _config.OCRA ? AsyncOcra : addr == _config.OCRB ? AsyncOcrb : addr == _config.TCCRA ? AsyncTccra : AsyncTccrb;
        if ((_cpu.Mmio.Data[_config.Assr] & UpdateBusy[index]) == 0) return _cpu.Mmio.Data[addr];
        return (byte)(index == AsyncTccrb ? _asyncTemp[index] & ~(FOCA | FOCB) : _asyncTemp[index]);
    }

    // The n-th TOSC1 rising edge after now, in timer time
    private ulong ToscEdge(int n) => (Now / _prescalerTick + (ulong)n) * _prescalerTick;

    /// <summary>
    /// AS2 changed, or a frequency while it is set. The prescaler restarts on the new clock, and
    /// TCNT2, OCR2x and TCCR2x keep their values: the datasheet only says they "might be corrupted".
    /// Writes still in transfer when AS2 is cleared take effect at once.
    /// </summary>
    private void SwitchClock()
    {
        Sync();
        _boring = 0;
        if (!_async)
        {
            for (var i = 0; i < UpdateBusy.Length; i++)
            {
                if ((_cpu.Mmio.Data[_config.Assr] & UpdateBusy[i]) == 0) continue;
                _cpu.CancelClockEvent(_asyncLatchEvents[i]);
                Latch(i);
            }

            _cpu.CancelClockEvent(_asyncPrescalerResetEvent);
        }

        // The crystal on TOSC1 keeps running where the I/O clock stops (power-save, ADC noise reduction)
        // Clocked from clkI/O the timer has no asynchronous interrupt logic to wait for
        if (!_async) _interruptLogicNotReset = false;
        _clock.Kind = _async ? ClockKind.Asynchronous : SynchronousKind;
        _timeBase = _async ? _clock.Cycles : 0;
        _timeScale = _async ? _crystalFrequency : 1UL;
        _prescalerTick = _async ? _clockFrequency : 1UL;
        _prescalerEpoch = Now + PrescalerOffset;
        _prescalerOffsetSeen = PrescalerOffset;
        _divider = 0;
        _lastCycle = 0;
        _updateDivider = true;
        _cpu.CancelClockEvent(_countEvent);
        _countEvent = _cpu.ScheduleClockEvent(_countAction, 0, _clock);
    }

    private static void WriteGtccr(Cpu cpu, List<TimerPeripheral> timers, ushort address, byte value)
    {
        var tsm = (value & TSM) != 0;
        var keep = 0;
        foreach (var timer in timers)
        {
            // GTCCR is the prescalers' register. TSM and PSRSYNC act on the prescaler that Timer/Counter0 and 1
            // share, which runs on clkI/O whatever PRTIMn says; PSRASY resets the prescaler of Timer/Counter2,
            // part of that timer, frozen with it: the write leaves the bit as it was
            if (timer._config.AsyncPrescaler && timer.Frozen)
            {
                keep |= cpu.Mmio.Data[address] & PSRASY;
                value = (byte)((value & ~PSRASY) | (cpu.Mmio.Data[address] & PSRASY));
                continue;
            }
            var reset = (value & (timer._config.AsyncPrescaler ? PSRASY : PSRSYNC)) != 0;
            if (timer._async && !tsm && (reset || timer._prescalerHeld))
            {
                // Clocked from TOSC1 the reset waits for the next TOSC1 edge, and PSRASY reads one until then
                timer.ResetPrescalerOnToscEdge();
                if (reset) keep = PSRASY;
            }
            else if (reset || timer._prescalerHeld) timer.ResetPrescaler(reset && tsm);
        }

        // The register's other owner stores it, with the same rule for TSM and the prescaler reset bit
        if (timers[0]._config.GtccrShared) return;
        // PSRASY and PSRSYNC clear at once unless TSM keeps them
        cpu.Mmio.Data[address] = (byte)(tsm ? value & (TSM | PSRASY | PSRSYNC) : keep);
    }

    private void ResetPrescalerOnToscEdge()
    {
        _cpu.CancelClockEvent(_asyncPrescalerResetEvent);
        _asyncPrescalerResetEpoch = ToscEdge(1);
        _asyncPrescalerResetEvent = _cpu.ScheduleClockEvent(_asyncPrescalerResetAction!, CyclesUntil(_asyncPrescalerResetEpoch), _clock);
    }

    private void AsyncPrescalerReset()
    {
        if ((_cpu.Mmio.Data[_config.Gtccr] & TSM) != 0) return;
        ResetPrescaler(false, _asyncPrescalerResetEpoch);
        _cpu.Mmio.Data[_config.Gtccr] &= ~PSRASY & 0xff;
    }

    // PSRSYNC, PSR10 or PSRASY on the system clock, or the release of TSM. The prescaler is a counter on the system clock,
    // and a write wins over its count at the clock edge that lands it, as "A CPU write overrides (has priority over) all
    // counter clear or count operations" has it for TCNTn: it holds zero through the cycle after the write and its tap
    // for clk/N goes over N clocks after the landing, so that "The number of system clock cycles from when the timer is
    // enabled to the first count occurs can be from 1 to N+1 system clock cycles". The landing is EventCycle: the cycle
    // after an instruction's write, the cycle itself for a host's
    private void ResetPrescaler(bool hold) => ResetPrescaler(hold, Now + PrescalerOffset + (_cpu.EventCycle - _cpu.Cycles) * _timeScale);

    private void ResetPrescaler(bool hold, ulong epoch)
    {
        // "The Timer/Counter can be clocked directly by the system clock (by setting the CSn2:0 = 1)", and the prescaler
        // figure takes that clock, and Tn, past the prescaler whose Clear the reset drives: a timer at clk/1 (clkT2S/1 for
        // Timer/Counter2), on Tn or stopped counts on as before; only the phase is kept for a later prescaled clock. TSM,
        // which by its own text halts the timers, is not this case
        if (!hold && !_prescalerHeld && CS is 0 or 1 or 6 or 7)
        {
            _prescalerEpoch = epoch;
            return;
        }
        Sync();
        _boring = 0;
        _prescalerEpoch = epoch;
        _prescalerHeld = hold;
        _updateDivider = true;
        if (epoch > Now + PrescalerOffset)
        {
            // An instruction's write: the clock of the landing is the write's, not a count of the old prescaler phase.
            // The new phase applies now, from the landing
            Count(false);
            return;
        }
        _cpu.CancelClockEvent(_countEvent);
        _countEvent = _cpu.ScheduleClockEvent(_countAction, 0, _clock);
    }

    /// <summary>
    /// CPU reset: the timer stops (no clock source until TCCRnB is written again), counters
    /// and compare buffers clear, and the waveform mode returns to Normal. Pin overrides are
    /// released by the GPIO reset, so only the local bookkeeping is cleared here.
    /// </summary>
    private void ResetFromCpu()
    {
        // Cpu.Reset() dropped the count event with the others: no plain clocks are left to count, and
        // Reset() must not queue the event again for them
        _boring = 0;
        Reset();
        // ASSR reads 0 again: the timer is back on the I/O clock, nothing is in transfer
        _async = false;
        _timeBase = 0;
        _timeScale = 1;
        _prescalerTick = 1;
        _clock.Kind = SynchronousKind;
        _prescalerEpoch = _prescalerClock.Cycles;
        _prescalerOffsetSeen = PrescalerOffset;
        _comparatorCapture = false;
        // Cpu.Reset() dropped the events that served them
        _tnLine.Clear();
        _captureLine.Clear();
        _readHeld = false;
        _upMatchA = _upMatchB = false;
        _wakeEvents = 0;
        _wakeWindowEnd = 0;
        _interruptLogicNotReset = false;
        _raisedSinceSleep = false;
        _prescalerHeld = false;
        _highByteTemp = 0;
        _oc = 0;
        _compA = 0;
        _compB = 0;
        _compC = 0;
        _connA = _connB = _connC = false;
        _tnRecent0 = _tnRecent1 = default;

        UpdateWgmConfig();
    }

    private readonly EdgeLine _tnLine;
    private readonly EdgeLine _captureLine;
    private GpioPort? _icpPort;
    private bool _icpAttached;
    private bool _icpFiltered;
    private Action? _icncAction;
    private ClockEventHandle _icncEvent;
    // ACIC: the analog comparator output takes the place of the ICPn pin
    private bool _comparatorCapture;
    private bool _icpPinLevel;
    private bool _comparatorLevel;

    /// <summary>
    /// Hooks the ICPn pin (when the config models it) so an edge selected by ICESn (TCCRnB bit 6)
    /// triggers an input capture. Retried on TCCRB writes in case the port was added after the timer.
    /// </summary>
    private void TryAttachIcp()
    {
        if (_icpAttached || !_hasCaptureInterrupt || _config.IcpPort == 0) return;
        var port = _cpu.GpioByPort.GetValueOrDefault(_config.IcpPort);
        if (port == null) return;
        _icncAction ??= IcncElapsed;
        port.ExternalClockListeners[_config.IcpPin] = IcpPinChanged;
        _icpPort = port;
        _icpAttached = true;
    }

    // "Both the Input Capture pin (ICP1) and the Analog Comparator output (ACO) inputs are sampled using the same
    // technique as for the T1 pin. The edge detector is also identical": see TnEdgeDelay
    private void IcpPinChanged(bool level)
    {
        _icpPinLevel = level;
        if (!_comparatorCapture && _clock.Running)
            _captureLine.Add(level, _icpPort!.ListenerSyncedCycle + TnEdgeDelay);
    }

    /// <summary>The analog comparator output (ACO) changed; it reaches the capture logic while ACIC selects it.</summary>
    internal void ComparatorOutputChanged(bool level)
    {
        _comparatorLevel = level;
        // ACO has been through the comparator's own synchroniser ("a delay of 1 - 2 clock cycles"), which stands
        // for the pin synchroniser of ICPn: the edge detector's two clocks are left
        if (_comparatorCapture && _clock.Running) _captureLine.Add(level, _cpu.EventCycle + TnEdgeDelay);
    }

    /// <summary>
    /// ACIC in ACSR: the comparator output replaces the ICPn pin as the input capture source, through
    /// the edge select and the noise canceller. "Changing trigger source can trigger a capture."
    /// </summary>
    internal void SelectComparatorCapture(bool comparator)
    {
        if (comparator == _comparatorCapture) return;
        _comparatorCapture = comparator;
        // Left as it was: the datasheet gives no delay for the switch of the source
        CaptureInputChanged(comparator ? _comparatorLevel : _icpPinLevel, 0);
    }

    // The capture source as the edge detector (or the noise canceller before it) sees it, from late clock cycles ago
    private void CaptureInputChanged(bool level, ulong late)
    {
        if (!_clock.Running) return;
        if ((_cpu.Mmio.Data[_config.TCCRB] & 0x80) == 0)
        {
            if (level == _icpFiltered) return;
            _icpFiltered = level;
            CaptureOnEdge(late);
            return;
        }

        _icncAction ??= IcncElapsed;

        // ICNCn: the edge detector sees the pin once four successive samples agree, "which increases the delay by
        // four system clock cycles"
        _cpu.CancelClockEvent(_icncEvent);
        if (level == _icpFiltered) return;
        if (late >= 4)
        {
            _icpFiltered = level;
            CaptureOnEdge(late - 4);
            return;
        }
        _icncEvent = _cpu.ScheduleClockEvent(_icncAction!, (int)(4 - late), _clock);
    }

    private void IcncElapsed()
    {
        _icpFiltered = !_icpFiltered;
        CaptureOnEdge(_cpu.Cycles - Math.Min(_cpu.EventCycle, _cpu.Cycles));
    }

    // ICRn takes the count of the cycle the edge reaches it, `late` cycles ago when its event is served after an
    // instruction that spans that cycle
    private void CaptureOnEdge(ulong late)
    {
        var risingEdgeSelected = (_cpu.Mmio.Data[_config.TCCRB] & 0x40) != 0;
        if (_icpFiltered == risingEdgeSelected) TriggerCapture(late);
    }

    // Count(false) counts up to here and no further: the clocks after it are left to the count event
    private ulong _countUpTo = ulong.MaxValue;

    private byte ReadTcnt(ushort addr)
    {
        if (_readHeld && ReadStillHeld()) return _readAtSleep;
        // A read counts the clocks gone by and nothing more: a TCNTn or TCCRnB write still waiting for its count event is
        // left to that event, so that a read by the host, which may come on the cycle of the write, changes nothing after it
        if (_tcntUpdated || _updateDivider)
        {
            _readDefers = _cpu.IsClockEventPending(_countEvent);
            Count(false);
            _readDefers = false;
        }
        else
        {
            // The common case, a firmware polling the counter: the plain clocks since the last count, and Count only if a
            // clock that does more than count is due, which it would otherwise find out at length
            Sync();
            if (_divider != 0 && Now - _lastCycle >= _divider) Count(false);
        }
        // A write of TCNTn whose count event has not come yet reads as written
        var tcnt = _tcntUpdated ? _tcntNext : _tcnt;
        // Frozen: the count of the moment PRTIMn stopped it, and the high byte latch stays as it is
        if (Frozen) return (byte)tcnt;
        if (_config.Bits == 16)
        {
            // "The temporary register is updated with the TCNTnH value when the TCNTnL is read"
            _highByteTemp = _cpu.Mmio.Data[addr + 1] = (byte)(tcnt >> 8);
        }

        return _cpu.Mmio.Data[addr] = (byte)(tcnt & 0xff);
    }

    private bool WriteTcnt(byte value, byte _, ushort __, byte ___)
    {
        if (Frozen) return true;
        if (_async) return Defer(AsyncTcnt, value);
        ApplyTcnt(value);
        return false;
    }

    private void ApplyTcnt(byte value)
    {
        Sync();
        _boring = 0;
        _tcntNext = (ushort)((_highByteTemp << 8) | value);
        if (_config.Bits == 16) _cpu.Mmio.Data[_config.TCNT + 1] = _highByteTemp;
        _tcntWritten = _tcntNext;
        _countingUp = WrittenCountsUp(_tcntNext);
        _tcntUpdated = true;
        _cpu.CancelClockEvent(_countEvent);
        _countEvent = _cpu.ScheduleClockEvent(_countAction, 0, _clock);
        if (_divider != 0)
        {
            TimerUpdated(_tcntNext, _tcntNext, 0);
        }
    }
    
    /// <summary>
    /// The count direction after a CPU write of TCNTn. The single-slope modes only count up. In the dual-slope modes a
    /// write leaves the direction as it was: "do not write the TCNTn value equal to BOTTOM when the counter is
    /// downcounting" only means something if a write does not turn it round. Written to BOTTOM the counter counts up
    /// from there, as it does on an ATmega328P in mode 9 (TCNT1 = 0 written, then read 1, 3, 5, 3 two cycles apart
    /// with OCR1A = 5). Written to a variable TOP it counts up too: "Do not write the TCNTn equal to TOP in PWM modes
    /// with variable TOP values. The compare match for the TOP will be ignored and the counter will continue to
    /// 0xFFFF" (16-bit timers, Using the Output Compare Unit), the write blocking the match of the next timer clock.
    /// Written to a fixed TOP, which no compare match makes, it counts down from there, as when it arrives by counting.
    /// </summary>
    private bool WrittenCountsUp(int value)
    {
        if (_timerMode != TimerMode.PWMPhaseCorrect && _timerMode != TimerMode.PWMPhaseFrequencyCorrect) return true;
        if (value == 0) return true;
        if (value == _cachedTop) return _topValue is TOP_OCRA or TOP_ICR;
        return _countingUp;
    }

    private bool WriteOcra(byte value, byte _, ushort __, byte ___)
    {
        if (Frozen) return true;
        if (_async) return Defer(AsyncOcra, value);
        ApplyOcra(value);
        return false;
    }

    private void ApplyOcra(byte value)
    {
        _nextOcrA = OcrWritten(_config.OCRA, value);
        if (_ocrUpdateMode == OcrUpdateMode.Immediate)
        {
            Sync();
            _ocrA = _nextOcrA;
            UpdateCachedTop();
            Reschedule();
        }
    }
    
    private bool WriteOcrb(byte value, byte _, ushort __, byte ___)
    {
        if (Frozen) return true;
        if (_async) return Defer(AsyncOcrb, value);
        ApplyOcrb(value);
        return false;
    }

    private void ApplyOcrb(byte value)
    {
        _nextOcrB = OcrWritten(_config.OCRB, value);
        if (_ocrUpdateMode == OcrUpdateMode.Immediate)
        {
            Sync();
            _ocrB = _nextOcrB;
            Reschedule();
        }
    }
    
    private bool WriteOcrc(byte value, byte _, ushort __, byte ___)
    {
        if (Frozen) return true;
        _nextOcrC = OcrWritten(_config.OCRC, value);
        if (_ocrUpdateMode == OcrUpdateMode.Immediate)
        {
            Sync();
            _ocrC = _nextOcrC;
            Reschedule();
        }

        return false;
    }
    
    // The low byte write of OCRnx: TEMP and the byte written go into the register (the buffer in the PWM modes) at
    // once. "When using fixed TOP values the unused bits are masked to zero when any of the OCRnx Registers are written"
    private ushort OcrWritten(ushort address, byte value)
    {
        var written = (ushort)(((_highByteTemp << 8) | value) & OcrMask);
        if (_config.Bits == 16) _cpu.Mmio.Data[address + 1] = (byte)(written >> 8);
        return written;
    }

    private bool WriteIcr(byte value, byte _, ushort __, byte ___)
    {
        // "The ICRn Register can only be written when using a Waveform Generation mode that utilizes the ICRn Register
        // for defining the counter's TOP value": elsewhere ICRn keeps the last capture. The high byte written before
        // went to TEMP all the same
        if (Frozen || _topValue != TOP_ICR) return true;
        Sync();
        _icr = (ushort)((_highByteTemp << 8) | value);
        _cpu.Mmio.Data[_config.ICR + 1] = _highByteTemp;
        UpdateCachedTop();
        Reschedule();
        return false;
    }

    public void Reset()
    {
        if (_boring != 0)
        {
            // The pending count event applies the reset: it has to fire on the next timer clock
            Sync();
            _boring = 0;
            _cpu.CancelClockEvent(_countEvent);
            _countEvent = _cpu.ScheduleClockEvent(_countAction, CyclesUntil(_lastCycle + _divider), _clock);
        }

        _divider = 0;
        _lastCycle = 0;
        _ocrA = 0;
        _nextOcrA = 0;
        _ocrB = 0;
        _nextOcrB = 0;
        _ocrC = 0;
        _nextOcrC = 0;
        _icr = 0;
        UpdateCachedTop();
        _tcnt = 0;
        _tcntNext = 0;
        _tcntUpdated = false;
        _tcntWritten = -1;
        _countingUp = true;
        _updateDivider = true;
    }

    /// <summary>
    /// Trigger an Input Capture event (equivalent to an edge on the ICPn pin).
    /// Captures the current TCNT value into ICR and sets the ICF flag.
    /// Only has effect on 16-bit timers that have a capture interrupt configured.
    /// </summary>
    public void TriggerCapture() => TriggerCapture(0);

    private void TriggerCapture(ulong late)
    {
        // With ICRn as TOP the input capture function is disabled
        if (!_hasCaptureInterrupt || _capt == null || _topValue == TOP_ICR) return;

        // Capture the TCNT value of the edge's cycle into ICR (per AVR spec §16.6.3)
        if (late != 0) _countUpTo = Now - Math.Min(late, Now);
        Count(false);
        _countUpTo = ulong.MaxValue;
        _icr = _tcnt;
        UpdateCachedTop();
        Reschedule();

        // Update the 16-bit ICR register in memory so firmware can read it
        _cpu.Mmio.Data[_config.ICR] = (byte)(_icr & 0xff);
        _cpu.Mmio.Data[_config.ICR + 1] = (byte)(_icr >> 8);

        SetFlag(_capt, TimerEvent.Capture);
    }

    private void UpdateWgmConfig()
    {
        var wgmModes = _config.Bits == 16 ? WgmModes16Bits : WgmModes8Bit;
        if (wgmModes.Length <= WGM)
        {
            return;
        }

        var wgmConfig = wgmModes[WGM];
        _timerMode = wgmConfig.Mode;
        _topValue = wgmConfig.TimerTopValue;
        UpdateCachedTop();
        _ocrUpdateMode = wgmConfig.OCRUpdateMode;
        _tovUpdateMode = wgmConfig.TOVUpdateMode;
        // "When the double buffering is enabled, the CPU has access to the OCR0x Buffer Register, and if double buffering is
        // disabled the CPU will access the OCR0x directly": with the buffering disabled there is one register, and it holds
        // what the CPU wrote last, the value it reads. A value waiting in the buffer goes into the compare register as a
        // mode without buffering is entered. The way back needs nothing: the buffer is then a copy of the register
        if (_ocrUpdateMode == OcrUpdateMode.Immediate && (_ocrA != _nextOcrA || _ocrB != _nextOcrB || _ocrC != _nextOcrC))
        {
            _ocrA = _nextOcrA;
            _ocrB = _nextOcrB;
            _ocrC = _nextOcrC;
            UpdateCachedTop();
        }
        var flags = wgmConfig.Flags;

        var pwmMode = _timerMode == TimerMode.FastPWM ||
                      _timerMode == TimerMode.PWMPhaseCorrect ||
                      _timerMode == TimerMode.PWMPhaseFrequencyCorrect;

        // The ATtiny84's Table 12-4 gives the toggle of OC1A for "WGM13=1" in the dual-slope modes: 8 and 10 as well
        if (_config.Wgm13TogglesOcaInDualSlopeModes && _timerMode is TimerMode.PWMPhaseCorrect or TimerMode.PWMPhaseFrequencyCorrect &&
            (WGM & 8) != 0) flags |= OC_TOGGLE;

        // COMnx picks the action of the waveform generator; whether OCnx has the pin is a separate matter. "If one or both
        // of the COM0B1:0 bits are set, the OC0B output overrides the normal port functionality of the I/O pin it is
        // connected to", and "The port override function is independent of the Waveform Generation mode" (8-bit timers,
        // Compare Match Output Unit). A PWM row that reads "Reserved" gives the generator no action and says nothing of
        // the pin: the pin shows the OCnx register, which keeps its level. A row that says "Normal port operation, OCnx
        // disconnected" in words takes the pin away: the 8-bit timers' COM0A = 01 with WGM02 = 0 (but on the ATtiny85, whose
        // table calls it "Reserved"), and the 16-bit timers' COMnx = 01 rows, which the chapter lists among the exceptions
        // to that independence (ATtiny84 Table 12-4: "WGM13=0 ... OC1A/OC1B disconnected. WGM13=1: Toggle OC1A on Compare
        // Match, OC1B reserved")
        var connA = (TCCRA & 0xc0) != 0;
        _compA = (byte)((TCCRA >> 6) & 0x3);
        if (_compA == 1 && pwmMode && (flags & OC_TOGGLE) == 0)
        {
            _compA = 0;
            connA = _config.Bits == 8 && _config.PwmCom01OnChannelAReserved;
        }

        if (connA != _connA)
        {
            _connA = connA;
            UpdateCompA(connA ? PinOverrideMode.Enable : PinOverrideMode.None);
        }

        var connB = (TCCRA & 0x30) != 0;
        _compB = (byte)((TCCRA >> 4) & 0x3);
        if (_compB == 1 && pwmMode)
        {
            _compB = 0;
            connB = _config.Bits == 8 || _config.Wgm13TogglesOcaInDualSlopeModes && (WGM & 8) != 0;
        }

        if (connB != _connB)
        {
            _connB = connB;
            UpdateCompB(connB ? PinOverrideMode.Enable : PinOverrideMode.None);
        }

        if (!_hasOcrC) return;
        var connC = (TCCRA & 0x0c) != 0;
        _compC = (byte)((TCCRA >> 2) & 0x3);
        if (_compC == 1 && pwmMode)
        {
            _compC = 0;
            connC = false;   // ATmega2560 Tables 17-4 and 17-5: "OC1B and OC1C disconnected (normal port operation)"
        }

        if (connC != _connC)
        {
            _connC = connC;
            UpdateCompC(connC ? PinOverrideMode.Enable : PinOverrideMode.None);
        }
        
        UpdateCachedTop();
    }

    // original count function
    // Set by a read of TCNTn around its Count while a write waits for its count event
    private bool _readDefers;

    public void Count(bool reschedule, bool external = false)
    {
        if (reschedule) CountEvents++;
        // The count event counts up to its own cycle and no further: served late, at the boundary after an instruction
        // that spans the cycle it was due on, the clocks after its cycle are left to the next occurrence, which then
        // falls on a cycle that has passed and is served in the same pass, on that cycle. So what a clock moves is dated
        // by the clock and not by the instruction that ran before it
        var countTo = reschedule ? TimeOfCycle(_cpu.EventCycle) : Math.Min(Now, _countUpTo);
        // Wrapping: the last tick of a prescaler phase may lie before the timer's time 0
        var delta = (long)(countTo - _lastCycle) > 0 ? countTo - _lastCycle : 0;

        if (_divider != 0 && delta >= _divider || external)
        {
            var countsFromWrite = !_tcntUpdated;
            var counterDelta = external ? 1UL : delta / _divider;
            _lastCycle += counterDelta * _divider;
            counterDelta -= (ulong)SkipBoring(counterDelta);
            int val = _tcnt;
            var clocks = (int)counterDelta;
            var phasePwm = _timerMode == TimerMode.PWMPhaseCorrect || _timerMode == TimerMode.PWMPhaseFrequencyCorrect;
            if (phasePwm)
            {
                var newVal = PhasePwmCount(_tcnt, clocks);
                // A CPU write overrides (has priority over) all counter clear or count operations.
                if (!_tcntUpdated) _tcnt = (ushort)newVal;
            }
            else
            {
                // A TCNTn write of a variable TOP blocks the TOP match too: "the counter will continue to 0xFFFF" (15.7.3)
                var above = val > _cachedTop || val == _tcntWritten && val == _cachedTop && val != _max && _topValue is TOP_OCRA or TOP_ICR;
                if (above && clocks > _max - val)
                {
                    // Above TOP no match clears the counter: it runs up to MAX and wraps (15.7.2, 16.9.3)
                    clocks = Wrap(val, _max, clocks, _tovUpdateMode == TovUpdateMode.Max);
                    val = 0;
                    above = false;
                }

                if (above || clocks <= _cachedTop - val)
                {
                    Advance(val + clocks, val, (ulong)clocks);
                }
                else
                {
                    // OCRUpdateMode.Bottom only occurs in Phase Correct modes, handled by phasePwmCount().
                    // Thus we only handle TOVUpdateMode.Top or TOVUpdateMode.Max here.
                    clocks = Wrap(val, _cachedTop, clocks, _tovUpdateMode == TovUpdateMode.Top || _cachedTop == _max);
                    // With ICRn as TOP, ICFn is set with TOVn in fast PWM: on the clock from TOP to BOTTOM
                    if (_topValue == TOP_ICR && _capt != null) SetFlag(_capt, TimerEvent.Capture);
                    if (clocks <= _cachedTop)
                    {
                        Advance(clocks, 0, (ulong)clocks);
                    }
                    else
                    {
                        // Whole periods more: the last wrap came after every match but those up to where the count ends
                        var end = clocks % (_cachedTop + 1);
                        Advance(end, 0, (ulong)clocks);
                        if (_timerMode == TimerMode.FastPWM) BottomPins(end);
                    }
                }
            }

            if (countsFromWrite) _tcntWritten = -1;
        }

        if (_tcntUpdated && !_readDefers)
        {
            _tcnt = _tcntNext;
            _tcntUpdated = false;
            // A counter written to its update point takes the buffered OCRnx there, as one that counts to it does. This
            // rests on a measurement, not on the text, which ties the update to TOP or BOTTOM on a timer clock: an
            // ATmega328P in mode 9 with OCR1A = 8, OCR1AL = 5 written into the buffer, then TCNT1L = 0, read 1, 3, 5, 3
            // two cycles apart, turning at the 5 the write of BOTTOM had loaded. The other buffered modes share the logic
            if (_tcnt == 0 && _ocrUpdateMode == OcrUpdateMode.Bottom ||
                _tcnt == _cachedTop && _ocrUpdateMode == OcrUpdateMode.Top)
            {
                _ocrA = _nextOcrA;
                _ocrB = _nextOcrB;
                _ocrC = _nextOcrC;
                UpdateCachedTop();
            }
        }

        if (_updateDivider && !_readDefers)
        {
            var newDivider = _prescalerHeld ? 0 : (ulong)(_config.Dividers?[CS] ?? 0) * _prescalerTick;
            // The first count comes on the next tick of the free-running prescaler
            var now = countTo;
            // A prescaler reset that lands after now (an instruction's write) starts its phase there
            var offset = PrescalerOffset;
            var prescalerNow = now + offset;
            _lastCycle = newDivider == 0 ? 0 : prescalerNow >= _prescalerEpoch ? now - (prescalerNow - _prescalerEpoch) % newDivider : _prescalerEpoch - offset;
            _updateDivider = false;
            _divider = newDivider;
            TryAttachTn();

            if (newDivider != 0)
            {
                Schedule(!reschedule);
            }
            else if (ExternalClockSelected)
            {
                // The edges still in the synchroniser and edge detector reach the counter now that it takes them
                ReplayTn(ref _tnRecent0);
                ReplayTn(ref _tnRecent1);
            }

            return;
        }

        if (reschedule && _divider != 0)
        {
            Schedule(false);
        }
    }

    // A CPU write overrides (has priority over) all counter clear or count operations.
    private void Advance(int value, int prevNumber, ulong clocks)
    {
        if (_tcntUpdated) return;
        _tcnt = (ushort)value;
        TimerUpdated(value, prevNumber, clocks);
        if (clocks != 0) _tcntWritten = -1;
    }

    /// <summary>
    /// Counts a single-slope count up to <paramref name="from"/> and through the wrap to BOTTOM, in
    /// that order, so the compare matches see neither the values past the wrap point nor the
    /// compare registers loaded at BOTTOM.
    /// </summary>
    /// <returns>The clocks left after the wrap</returns>
    private int Wrap(int val, int from, int clocks, bool overflow)
    {
        Advance(from, val, (ulong)(from - val));
        Advance(0, from, 1);
        Bottom(overflow);
        return clocks - (from + 1 - val);
    }

    /// <summary>
    /// The clock on which a single-slope count wraps to BOTTOM: the fast PWM outputs take their
    /// BOTTOM level and the buffered compare registers are loaded (Table 15-8 "Update of OCRx at").
    /// </summary>
    private void Bottom(bool overflow)
    {
        if (_timerMode == TimerMode.FastPWM) BottomPins(0);

        if (_ocrUpdateMode == OcrUpdateMode.Bottom)
        {
            // OCRUpdateMode.Top only occurs in Phase Correct modes, handled by phasePwmCount()
            _ocrA = _nextOcrA;
            _ocrB = _nextOcrB;
            _ocrC = _nextOcrC;
            UpdateCachedTop();
        }

        if (overflow)
        {
            SetFlag(_ovf, TimerEvent.Overflow);
        }
    }

    /// <summary>
    /// The fast PWM outputs at BOTTOM, but for a channel whose match came after it, by the
    /// count to <paramref name="end"/>: that output keeps the level of its match.
    /// </summary>
    private void BottomPins(int end)
    {
        if (_compA != 0 && !MatchedBy(PinCompareValue(_ocrA, _compA), end))
        {
            UpdateCompPin(_compA, 'A', true);
        }

        if (_compB != 0 && !MatchedBy(PinCompareValue(_ocrB, _compB), end))
        {
            UpdateCompPin(_compB, 'B', true);
        }

        if (_hasOcrC && _compC != 0 && !MatchedBy(PinCompareValue(_ocrC, _compC), end))
        {
            UpdateCompPin(_compC, 'C', true);
        }
    }

    private static bool MatchedBy(int compare, int end) => compare >= 0 && compare < end;

    /// <summary>
    /// Schedules the count event for the first timer clock that is not a plain count.
    /// </summary>
    /// <param name="replace">A count event is still queued and has to go</param>
    private void Schedule(bool replace)
    {
        _boring = EagerScheduling ? 0 : BoringClocks();
        var cycles = CyclesUntil(_lastCycle + (ulong)(_boring + 1) * _divider);
        if (replace) _cpu.CancelClockEvent(_countEvent);
        // A clock due on a cycle that has passed (the event before it was served late) keeps its own cycle
        _countEvent = cycles <= 0 && _clock.Running
            ? _cpu.ScheduleClockEventAt(_countAction, (ulong)((long)_cpu.Cycles + cycles))
            : _cpu.ScheduleClockEvent(_countAction, cycles, _clock);
    }

    // Timer time at the CPU cycle given, which is now or before it
    private ulong TimeOfCycle(ulong cycle)
    {
        var back = _cpu.Cycles - Math.Min(cycle, _cpu.Cycles);
        var clock = _clock.Cycles - Math.Min(back, _clock.Cycles);
        return clock > _timeBase ? (clock - _timeBase) * _timeScale : 0;
    }

    /// <summary>
    /// Moves the count event after a write changed which clocks are plain counts. Without
    /// plain counts ahead the event is already due on the next clock, and stays there.
    /// </summary>
    private void Reschedule()
    {
        if (_boring != 0)
        {
            Schedule(true);
        }
    }

    /// <summary>
    /// Counts the plain clocks that have gone by since the last count. Every write that
    /// changes what the next clocks do calls this first, so those clocks are counted the
    /// way they were configured. Flags and pins never change here: a clock that touches
    /// them is left for the count event.
    /// </summary>
    private void Sync()
    {
        if (_boring != 0)
        {
            _lastCycle += (ulong)SkipBoring((Now - _lastCycle) / _divider) * _divider;
        }
    }

    /// <summary>
    /// Moves the counter over up to <paramref name="clocks"/> plain clocks.
    /// </summary>
    /// <returns>The number of clocks counted</returns>
    private int SkipBoring(ulong clocks)
    {
        if (_boring == 0) return 0;
        var skip = (int)Math.Min(clocks, (ulong)_boring);
        if (skip != 0) _tcntWritten = -1;
        _boring -= skip;
        var down = !_countingUp &&
                   (_timerMode == TimerMode.PWMPhaseCorrect || _timerMode == TimerMode.PWMPhaseFrequencyCorrect);
        // Past TOP a dual-slope run can take in the plain wrap from MAX to BOTTOM
        _tcnt = (ushort)((down ? _tcnt - skip : _tcnt + skip) & _max);
        return skip;
    }

    /// <summary>
    /// How many timer clocks ahead of the current count change nothing but the counter.
    /// Too few only costs a clock event, too many loses a flag or a pin change, so every
    /// counter value that <see cref="TimerUpdated"/>, <see cref="PhasePwmCount"/> or the
    /// overflow handling of <see cref="Count"/> looks at ends the run.
    /// </summary>
    private int BoringClocks()
    {
        // A match acts as the counter leaves OCRnx, so it ends the run on the clock that reaches OCRnx + 1;
        // the pins act on the same clocks as the flags
        int val = _tcnt, next;
        if (_timerMode == TimerMode.PWMPhaseCorrect || _timerMode == TimerMode.PWMPhaseFrequencyCorrect)
        {
            // The clocks that leave BOTTOM and TOP turn the counter round, or it holds (TOP = 0)
            if (val == 0 && (_cachedTop == 0 || !_countingUp) || val == _cachedTop && (_countingUp || val == _tcntWritten)) return 0;
            if (!_countingUp)
            {
                next = 0;
                if (_ocrA <= val && _ocrA > next) next = _ocrA;
                if (_ocrB <= val && _ocrB > next) next = _ocrB;
                if (_hasOcrC && _ocrC <= val && _ocrC > next) next = _ocrC;
                return val - next;
            }

            // Past TOP the counter runs up to the end of the register and leaves BOTTOM on the way up
            next = _max + 2;
            if (_cachedTop > val) next = _cachedTop + 1;
        }
        else
        {
            // What a count that spans a whole period does depends on where it started: how
            // often it comes up on a compare value, and in fast PWM whether a match comes
            // after the last wrap to BOTTOM. Only the per-clock schedule knows where counts
            // start, so periods a single CPU step can cover keep it.
            if (val > _cachedTop || (ulong)_cachedTop * _divider < MaxStep * _timeScale) return 0;
            next = _cachedTop + 1;
        }

        next = Nearer(_ocrA + 1, val, next);
        next = Nearer(_ocrB + 1, val, next);
        if (_hasOcrC) next = Nearer(_ocrC + 1, val, next);
        return next - val - 1;
    }

    private static int Nearer(int compare, int val, int next)
    {
        return compare > val && compare < next ? compare : next;
    }
    
    private void UpdateCachedTop()
    {
        switch (_topValue)
        {
            case TOP_OCRA:
                _cachedTop = _ocrA;
                break;
            case TOP_ICR:
                _cachedTop = _icr;
                break;
            default:
                _cachedTop = _topValue;
                break;
        }
    }

    private void SetFlag(InterruptConfig flag, TimerEvent name)
    {
        if (_async)
        {
            if (name == TimerEvent.CompareA && CompareDisabled('A') || name == TimerEvent.CompareB && CompareDisabled('B')) return;
            DeferFlag(name);
            return;
        }

        RaiseFlag(flag, name);
    }

    // "The synchronization of the interrupt flags for the asynchronous timer takes 3 processor cycles plus one
    // timer cycle", and "when the interrupt condition is met, the wake up process is started on the following
    // cycle of the timer clock, that is, the timer is always advanced by at least one before the processor can
    // read the counter value". For an overflow the condition is the clock that brings TCNT2 to zero, so its flag
    // waits for one more. A compare match already acts on the clock after TCNT2 equals OCR2x, which is that
    // following cycle: its flag only waits for the three processor cycles.
    private void DeferFlag(TimerEvent name)
    {
        var i = (int)name;
        if (_cpu.IsClockEventPending(_flagEvents[i])) return;
        var timerCycle = name == TimerEvent.Overflow ? CyclesUntil(_lastCycle + _divider) : 0;
        _flagEvents[i] = _cpu.ScheduleClockEvent(_flagActions![i], timerCycle + 3, _clock);
        // Asleep with the CPU clock stopped (power-save, ADC noise reduction, extended standby) the three processor
        // cycles cannot be what the wake-up waits for: it starts on that following cycle of the timer clock, and the
        // flag is still set three cycles later for whoever reads it
        if (!_cpu.IsSleeping || _cpu.SleepMode == SleepMode.Idle) return;
        if (timerCycle == 0) StartWakeUp(name);
        else _cpu.ScheduleClockEvent(_wakeOnOverflow ??= () => StartWakeUp(TimerEvent.Overflow), timerCycle, _clock);
    }

    // Only an overflow waits for a timer clock first
    private Action? _wakeOnOverflow;

    private void StartWakeUp(TimerEvent name)
    {
        var flag = name switch { TimerEvent.Overflow => _ovf, TimerEvent.CompareA => _ocfa, _ => _ocfb };
        if (flag == null || _interruptLogicNotReset || (_cpu.Mmio.Data[flag.EnableRegister] & flag.EnableMask) == 0) return;
        _cpu.StartWakeUp();
    }

    // The timer that can run from a crystal keeps the I/O clock in power-save and extended standby
    // PRTIMn cleared: the counter goes on from the count it stopped at, on the ticks of the prescaler that ran meanwhile
    private void PowerReductionReleased()
    {
        var offset = PrescalerOffset;
        if (offset == _prescalerOffsetSeen) return;
        _prescalerOffsetSeen = offset;
        if (_divider <= 1 || _prescalerHeld || _updateDivider || CS is 0 or 1 or 6 or 7) return;
        Count(false);
        // The clock runs from the next cycle; the last tick of the prescaler up to now is gone by for the stopped counter
        var now = Now;
        var prescalerNow = now + offset;
        _lastCycle = prescalerNow >= _prescalerEpoch ? now - (prescalerNow - _prescalerEpoch) % _divider : _prescalerEpoch - offset - _divider;
        Schedule(true);
    }

    private ClockKind SynchronousKind => _config.Assr != 0 ? ClockKind.Timer2Synchronous : ClockKind.Io;

    private void RaiseFlag(InterruptConfig flag, TimerEvent name)
    {
        if (_interruptLogicNotReset)
        {
            // The sleep that began too soon after the wake-up lasts: "the interrupt will not occur"
            if (_cpu.IsSleeping) return;
            _interruptLogicNotReset = false;
        }
        _cpu.SetInterruptFlag(flag);
        OnTimerEvent?.Invoke(name);
        if (_async) RememberWake(name);
    }

    // "The Output Compare function is disabled during writing to OCR2x or TCNT2. If the write cycle is not
    // finished, and the MCU enters sleep mode before the corresponding OCR2xUB bit returns to zero, the device will
    // never receive a compare match interrupt": while TCN2UB or the channel's own OCR2xUB is set, a match sets no
    // flag and moves no pin. "Corresponding" ties a channel to its own OCR2xUB, so an OCR2A write leaves compare B
    private bool CompareDisabled(char channel) =>
        _async && !_forcing &&
        (_cpu.Mmio.Data[_config.Assr] & (UpdateBusy[AsyncTcnt] | UpdateBusy[channel == 'A' ? AsyncOcra : AsyncOcrb])) != 0;

    // FOC2x is a strobe of its own, not a compare match
    private bool _forcing;

    // The flags raised on the clock of TOSC1 in progress and the timer time at which one TOSC1 cycle from the first of
    // them is over: "If re-entering sleep mode within the TOSC1 cycle, the interrupt will immediately occur and the
    // device wake up again. The result is multiple interrupts and wake-ups within one TOSC1 cycle from the first
    // interrupt"
    private int _wakeEvents;
    private ulong _wakeWindowEnd;
    // ATmega2560: a sleep entered within the TOSC1 cycle of a wake-up, until something else wakes the CPU
    private bool _interruptLogicNotReset;

    private void RememberWake(TimerEvent name)
    {
        var now = Now;
        if (now >= _wakeWindowEnd)
        {
            _wakeEvents = 0;
            _wakeWindowEnd = now + _prescalerTick;
        }
        _wakeEvents |= 1 << (int)name;
        _raisedSinceSleep = true;
    }

    // A flag of the timer on its crystal was raised since the last sleep began: its interrupt logic is the one to reset
    private bool _raisedSinceSleep;

    // Timer/Counter2 sees a SLEEP: the interrupts of the TOSC1 cycle come again, and TCNT2 as read stands still
    private void EnteringSleep()
    {
        var mode = _cpu.SleepMode;
        var deep = _async && mode is SleepMode.PowerSave or SleepMode.AdcNoiseReduction;
        var timerRaised = _raisedSinceSleep;
        _raisedSinceSleep = false;
        // ATmega2560 20.8: "The interrupt logic needs one TOSC1 cycle to be reset. If the time between wake-up and
        // re-entering sleep mode is less than one TOSC1 cycle, the interrupt will not occur, and the device will fail to
        // wake up". The wake-up is where the start-up time ends: "After wake-up, the MCU is halted for four cycles"
        // (20.8), "halted for four cycles in addition to the start-up time" (11.1). clkI/O stops in power-save and ADC
        // noise reduction and comes back there, so the I/O cycles since the last sleep are the time since the wake-up.
        // The chip is awake from the start of the wake-up's cycle to the end of the SLEEP's own, which counts. The loss is
        // that sleep's: each sleep decides afresh, so one entered later than that loses nothing
        _interruptLogicNotReset = deep && timerRaised && _config.SleepWithinTosc1CycleLosesInterrupt && _ioClock != null &&
                                  (_ioClock.Cycles - _ioCyclesAtSleep + 1) * _crystalFrequency < _clockFrequency;
        if (!_async) return;
        // ATmega328P 18.9: "If re-entering sleep mode within the TOSC1 cycle, the interrupt will immediately occur and the
        // device wake up again ... within one TOSC1 cycle from the first interrupt": counted from the interrupt
        if (deep && Now < _wakeWindowEnd && !_config.SleepWithinTosc1CycleLosesInterrupt)
        {
            if ((_wakeEvents & 1 << (int)TimerEvent.Overflow) != 0) _cpu.SetInterruptFlag(_ovf);
            if ((_wakeEvents & 1 << (int)TimerEvent.CompareA) != 0) _cpu.SetInterruptFlag(_ocfa);
            if ((_wakeEvents & 1 << (int)TimerEvent.CompareB) != 0) _cpu.SetInterruptFlag(_ocfb);
        }

        // "TCNT2 is clocked on the asynchronous TOSC clock, reading TCNT2 must be done through a register
        // synchronized to the internal I/O clock domain. Synchronization takes place for every rising TOSC1 edge.
        // When waking up from Power-save mode, and the I/O clock (clkI/O) again becomes active, TCNT2 will read as the
        // previous value (before entering sleep) until the next rising TOSC1 edge"
        Count(false);
        _readAtSleep = (byte)_tcnt;
        _sleepCycle = _cpu.Cycles;
        _ioCyclesAtSleep = _ioClock!.Cycles;
        _readHeld = true;
    }

    private bool _readHeld;
    private byte _readAtSleep;
    private ulong _sleepCycle;
    private ulong _ioCyclesAtSleep;
    // Only looked at, to tell when clkI/O stopped and started again
    private readonly ClockGate? _ioClock;

    // TCNT2 as read while the synchronisation register still holds the value from before the sleep
    private bool ReadStillHeld()
    {
        var ioRan = _ioClock!.Cycles - _ioCyclesAtSleep;
        var elapsed = _cpu.Cycles - _sleepCycle;
        if (ioRan < elapsed && _async)
        {
            // clkI/O came back ioRan cycles ago; the crystal ran all along
            var wake = Now - Math.Min(ioRan * _timeScale, Now);
            if (Now < (wake / _prescalerTick + 1) * _prescalerTick) return true;
        }
        _readHeld = false;
        return false;
    }

    // "The synchronization and edge detector logic introduces a delay of 2.5 to 3.5 system clock cycles from an edge
    // has been applied to the T1/T0 pin to the counter is updated" (Figure 17-1: a latch and a flip-flop that make the
    // pin synchroniser, the flip-flop of the edge detector, then the counter). A level the host applies at the start
    // of cycle t reads in PINx from t + 1, as the pin synchroniser gives it, and counts at t + 3, two clocks later
    private const ulong TnEdgeDelay = 2;

    // "The T1/T0 pin is sampled once every system clock cycle by the pin synchronization logic. The synchronized
    // (sampled) signal is then passed through the edge detector" (External Clock Source): the synchroniser and the edge
    // detector run whatever CSn2:0 selects, and the clock select logic takes their output. An edge counts if it reaches
    // the counter while CSn2:0 selects the external clock on its polarity: one still in the synchroniser when the
    // selection takes effect counts, one still there when the selection ends does not
    private bool ExternalClockSelected => CS is (int)ExternalClockMode.FallingEdge or (int)ExternalClockMode.RisingEdge;

    private void TryAttachTn()
    {
        if (_externalClockPort != null || _config.ExternalClockPort == 0) return;
        _externalClockPort = _cpu.GpioByPort.GetValueOrDefault(_config.ExternalClockPort);
        if (_externalClockPort != null) _externalClockPort.ExternalClockListeners[_config.ExternalClockPin] += _externalClockAction;
    }

    // The last two changes of Tn while the external clock was not selected, with the CPU cycle each reaches the counter:
    // "Each half period of the external clock applied must be longer than one system clock cycle", so no more than two
    // are on their way at once
    private (bool Level, ulong Due) _tnRecent0, _tnRecent1;

    private void ExternalClockCallback(bool value)
    {
        // The Tn pin is sampled with the I/O clock: no clock, no count
        if (!_clock.Running) return;
        var due = _externalClockPort!.ListenerSyncedCycle + TnEdgeDelay;
        if (ExternalClockSelected)
        {
            _tnLine.Add(value, due);
            return;
        }
        // Sampled once a cycle: a change undone before the sample is none
        if (_tnRecent1.Due == due)
        {
            _tnRecent1 = _tnRecent0;
            _tnRecent0 = default;
            return;
        }
        _tnRecent0 = _tnRecent1;
        _tnRecent1 = (value, due);
    }

    private void ReplayTn(ref (bool Level, ulong Due) recent)
    {
        if (recent.Due != 0 && recent.Due >= _cpu.Cycles) _tnLine.Add(recent.Level, recent.Due);
        recent = default;
    }

    private void TnEdgeArrived(bool value, ulong late)
    {
        // Clocked by this edge of Tn if CSn2:0 selects its polarity as it reaches the counter, and TSM does not hold the
        // prescaler reset: "This ensures that the corresponding Timer/Counters are halted", whatever their clock source
        if (!_prescalerHeld && (value ? CS == (int)ExternalClockMode.RisingEdge : CS == (int)ExternalClockMode.FallingEdge))
        {
            Count(false, true);
        }
    }

    /// <summary>
    /// Edges on their way through a synchroniser and an edge detector, in order. "Each half period of the external
    /// clock applied must be longer than one system clock cycle", so a few are on their way at most; one clock event
    /// serves them all, and nothing is allocated per edge.
    /// </summary>
    private sealed class EdgeLine
    {
        private const int Capacity = 8;
        private readonly Cpu _cpu;
        private readonly ClockGate _clock;
        private readonly Action<bool, ulong> _arrive;
        private readonly Action _serve;
        // When each edge arrives, on the clock's own count (it stands still in a sleep that stops the clock)
        private readonly ulong[] _due = new ulong[Capacity];
        private readonly bool[] _level = new bool[Capacity];
        private int _head;
        private int _count;
        private ClockEventHandle _event;

        public EdgeLine(Cpu cpu, ClockGate clock, Action<bool, ulong> arrive)
        {
            _cpu = cpu;
            _clock = clock;
            _arrive = arrive;
            _serve = Serve;
        }

        /// <summary>An edge that arrives on CPU cycle <paramref name="cycle"/>.</summary>
        public void Add(bool level, ulong cycle)
        {
            var now = _clock.Cycles;
            var due = cycle > _cpu.Cycles ? now + (cycle - _cpu.Cycles) : now - Math.Min(_cpu.Cycles - cycle, now);
            // "The T1/T0 pin is sampled once every system clock cycle by the pin synchronization logic", and ICPn "using the
            // same technique": two changes the same sample would see (the level is changed and changed back before it) are
            // no change at all. Each change turns the level over, so the one before is cancelled
            if (_count > 0 && _due[(_head + _count - 1) & (Capacity - 1)] == due)
            {
                _count--;
                if (_count == 0 && !_serving) _cpu.CancelClockEvent(_event);
                return;
            }
            // shortcut: edges far closer than the datasheet allows; the oldest arrives early to make room
            if (_count == Capacity) ArriveHead(now);
            var tail = (_head + _count) & (Capacity - 1);
            _due[tail] = due;
            _level[tail] = level;
            // While Serve runs, it schedules what is left when it ends. An edge that has arrived already (its event was
            // served late) is served on its own cycle, so that what it does carries that date
            if (++_count == 1 && !_serving)
                _event = due <= now ? _cpu.ScheduleClockEventAt(_serve, cycle) : _cpu.ScheduleClockEvent(_serve, (int)(due - now), _clock);
        }

        // An edge arriving can move a pin whose listener adds another
        private bool _serving;

        private void Serve()
        {
            var now = _clock.Cycles;
            // The edges due by this event's own cycle; one due after it, which has arrived too if the event is served
            // late, gets an event of its own on its own cycle
            var served = now - Math.Min(_cpu.Cycles - Math.Min(_cpu.EventCycle, _cpu.Cycles), now);
            _serving = true;
            while (_count > 0 && _due[_head] <= served) ArriveHead(now);
            _serving = false;
            if (_count == 0) return;
            var due = _due[_head];
            _event = due <= now ? _cpu.ScheduleClockEventAt(_serve, _cpu.Cycles - (now - due)) : _cpu.ScheduleClockEvent(_serve, (int)(due - now), _clock);
        }

        private void ArriveHead(ulong now)
        {
            var due = _due[_head];
            var level = _level[_head];
            _head = (_head + 1) & (Capacity - 1);
            _count--;
            _arrive(level, now > due ? now - due : 0);
        }

        public void Clear()
        {
            _cpu.CancelClockEvent(_event);
            _count = 0;
            _serving = false;
        }
    }

    /// <summary>
    /// Counts <paramref name="delta"/> dual-slope clocks. Each clock acts on the value the counter
    /// held before it, as Figure 15-12 shows: the turn at TOP and BOTTOM, the compare matches, TOVn,
    /// ICFn and the buffered OCRnx come on the clock that leaves the value.
    /// </summary>
    private int PhasePwmCount(ushort value, int delta)
    {
        // A CPU write overrides (has priority over) all counter clear or count operations.
        if (_tcntUpdated) return value;

        // The match on the written value, TOP included, is blocked for one clock
        var blocked = _tcntWritten;
        for (; delta > 0; delta--)
        {
            var prev = value;
            if (prev == 0 && _cachedTop == 0)
            {
                // TOP = 0 holds the counter at BOTTOM, which is TOP as well: each timer clock is the one on which it is
                // at both turns. So "The Timer/Counter Overflow Flag (TOVn) is set at the same timer clock cycle as
                // the OCRnx Registers are updated with the double buffer value (at BOTTOM)" in phase and frequency
                // correct PWM, the update at TOP of phase correct PWM comes too, and so do the compare flags of the
                // channels at 0 and ICFn with ICRn as TOP. A buffered OCRnA written meanwhile is loaded here and the
                // counter leaves BOTTOM on the next clock, as an ATmega328P in mode 9 with OCR1A still 0 does (the
                // program then written to OCR1A blinks its LED). The outputs keep their level: with OCRnx at both
                // BOTTOM ("continuously low") and TOP ("continuously high") the chapters leave it open
                _countingUp = true;
                if (prev != blocked)
                {
                    if (_ocrA == 0) SetFlag(_ocfa, TimerEvent.CompareA);
                    if (_ocrB == 0) SetFlag(_ocfb, TimerEvent.CompareB);
                    if (_hasOcrC && _ocrC == 0) SetFlag(_ocfc, TimerEvent.CompareC);
                }
                SetFlag(_ovf, TimerEvent.Overflow);
                if (_topValue == TOP_ICR && _capt != null) SetFlag(_capt, TimerEvent.Capture);
                UpdateOcrs();
                blocked = -1;
                continue;
            }

            // A counter written to a fixed TOP leaves it downwards on this clock, as one that turns there does
            var fromWrittenTop = prev == blocked && !_countingUp && prev == _cachedTop;
            var turn = false;
            if (_countingUp)
            {
                turn = prev == _cachedTop && prev != blocked;
                if (turn) _countingUp = false;
            }
            else
            {
                turn = prev == 0;
                if (turn) _countingUp = true;
            }

            value = (ushort)((_countingUp ? value + 1 : value - 1) & _max);

            if (prev != blocked)
            {
                if (prev == _ocrA)
                {
                    SetFlag(_ocfa, TimerEvent.CompareA);
                    if (_compA != 0) UpdateCompPin(_compA, 'A');
                    if (_countingUp) _upMatchA = true;
                }

                if (prev == _ocrB)
                {
                    SetFlag(_ocfb, TimerEvent.CompareB);
                    if (_compB != 0) UpdateCompPin(_compB, 'B');
                    if (_countingUp) _upMatchB = true;
                }

                if (_hasOcrC && prev == _ocrC)
                {
                    SetFlag(_ocfc, TimerEvent.CompareC);
                    if (_compC != 0) UpdateCompPin(_compC, 'C');
                }
            }

            if (turn)
            {
                if (_countingUp)
                {
                    SetFlag(_ovf, TimerEvent.Overflow);
                }
                else if (_topValue == TOP_ICR && _capt != null)
                {
                    SetFlag(_capt, TimerEvent.Capture);
                }

                if (_ocrUpdateMode == (_countingUp ? OcrUpdateMode.Bottom : OcrUpdateMode.Top)) UpdateOcrs();
                if (!_countingUp && _config.Bits == 8) LevelAtTop();
            }
            else if (fromWrittenTop && _config.Bits == 8)
            {
                // "The timer starts counting from a value higher than the one in OCRnx, and for that reason misses the
                // Compare Match and hence the OCnx change that would have happened on the way up": at TOP the output
                // takes the level of the up-counting match all the same
                LevelAtTop();
            }

            blocked = -1;
        }

        return value & _max;
    }

    /// <summary>
    /// Phase correct PWM of the 8-bit timers at TOP, where a period of Figure 15-7 starts: "To ensure symmetry around
    /// BOTTOM the OCnx value at MAX must correspond to the result of an up-counting Compare Match". The output was left
    /// at the other level when "OCRnx changes its value from MAX" (at MAX it is "the same as the result of a
    /// down-counting Compare Match") or when "the timer starts counting from a value higher than the one in OCRnx, and
    /// for that reason misses the Compare Match": it takes the up-counting level here, a transition without a match.
    /// With OCRnx at TOP it keeps the down-counting one, "continuously high" for the non-inverted output.
    /// </summary>
    private void LevelAtTop()
    {
        // COMnx = 2 clears on the up-counting match, 3 sets on it; the toggle of COM0A = 1 has no such level. A period
        // whose up-counting match came has the output there already
        if (!_upMatchA && _compA >= 2 && _ocrA < _cachedTop) UpdateCompA(_compA == 3 ? PinOverrideMode.Set : PinOverrideMode.Clear);
        if (!_upMatchB && _compB >= 2 && _ocrB < _cachedTop) UpdateCompB(_compB == 3 ? PinOverrideMode.Set : PinOverrideMode.Clear);
        _upMatchA = _upMatchB = false;
    }

    // An up-counting compare match came in the period running since the last TOP
    private bool _upMatchA;
    private bool _upMatchB;

    private void UpdateOcrs()
    {
        _ocrA = _nextOcrA;
        _ocrB = _nextOcrB;
        _ocrC = _nextOcrC;
        UpdateCachedTop();
    }

    private void TimerUpdated(int value, int prevNumber, ulong clocks)
    {
        if (clocks > (ulong)_cachedTop && prevNumber <= _cachedTop)
        {
            WholePeriodUpdated(prevNumber, clocks);
            return;
        }

        // "A match will set the Output Compare Flag at the next timer clock cycle": the clock that
        // leaves OCRnx. The pins act on the same clock. See PinCompareValue.
        if (CompareLeft(value, prevNumber, _ocrA))
        {
            SetFlag(_ocfa, TimerEvent.CompareA);
        }

        if (_compA != 0 && CompareLeft(value, prevNumber, PinCompareValue(_ocrA, _compA)))
        {
            UpdateCompPin(_compA, 'A');
        }

        if (CompareLeft(value, prevNumber, _ocrB))
        {
            SetFlag(_ocfb, TimerEvent.CompareB);
        }

        if (_compB != 0 && CompareLeft(value, prevNumber, PinCompareValue(_ocrB, _compB)))
        {
            UpdateCompPin(_compB, 'B');
        }

        if (!_hasOcrC) return;

        if (CompareLeft(value, prevNumber, _ocrC))
        {
            SetFlag(_ocfc, TimerEvent.CompareC);
        }

        if (_compC != 0 && CompareLeft(value, prevNumber, PinCompareValue(_ocrC, _compC)))
        {
            UpdateCompPin(_compC, 'C');
        }
    }

    /// <summary>
    /// <see cref="TimerUpdated"/> for a count of a whole period or more. The counter ends where
    /// it started or past it, so <see cref="CompareLeft"/> cannot tell which values came up:
    /// all of them up to TOP did, at least once. A flag is set by one match as by two, but a
    /// toggle that comes up twice leaves the pin as it was.
    /// </summary>
    private void WholePeriodUpdated(int prevNumber, ulong clocks)
    {
        if (Matches(prevNumber, clocks, _ocrA) != 0) SetFlag(_ocfa, TimerEvent.CompareA);
        if (_compA != 0 && PinActs(Matches(prevNumber, clocks, PinCompareValue(_ocrA, _compA)), _compA)) UpdateCompPin(_compA, 'A');
        if (Matches(prevNumber, clocks, _ocrB) != 0) SetFlag(_ocfb, TimerEvent.CompareB);
        if (_compB != 0 && PinActs(Matches(prevNumber, clocks, PinCompareValue(_ocrB, _compB)), _compB)) UpdateCompPin(_compB, 'B');
        if (!_hasOcrC) return;
        if (Matches(prevNumber, clocks, _ocrC) != 0) SetFlag(_ocfc, TimerEvent.CompareC);
        if (_compC != 0 && PinActs(Matches(prevNumber, clocks, PinCompareValue(_ocrC, _compC)), _compC)) UpdateCompPin(_compC, 'C');
    }

    /// <summary>
    /// How often the counter leaves <paramref name="compare"/> in a count of at least a period
    /// from <paramref name="prevNumber"/>: 0 if never, 1 for an odd number of times, 2 for an
    /// even number. It leaves it first after <c>first</c> clocks, then once a period.
    /// </summary>
    private int Matches(int prevNumber, ulong clocks, int compare)
    {
        if (compare < 0 || compare > _cachedTop) return 0;
        var period = _cachedTop + 1;
        var first = (ulong)((compare - prevNumber + period) % period + 1);
        // The TCNTn write blocked the first one
        if (compare == prevNumber && compare == _tcntWritten) first += (ulong)period;
        if (clocks < first) return 0;
        return (clocks - first) / (ulong)period % 2 == 0 ? 1 : 2;
    }

    // A set or clear acts on any number of matches, a toggle only on an odd one
    private static bool PinActs(int matches, byte compValue) => compValue == 1 ? matches == 1 : matches != 0;

    /// <summary>
    /// Whether the counter left <paramref name="compare"/> on its way from
    /// <paramref name="prevNumber"/> to <paramref name="value"/>: a count up leaves every value
    /// from <paramref name="prevNumber"/> to <paramref name="value"/> - 1, the clock that wraps
    /// to BOTTOM leaves <paramref name="prevNumber"/>. A negative <paramref name="compare"/> is
    /// never left, and a TCNTn write blocks the match on the clock that leaves the written value.
    /// </summary>
    private bool CompareLeft(int value, int prevNumber, int compare)
    {
        if (compare < 0 || compare == prevNumber && compare == _tcntWritten) return false;
        return prevNumber > value ? compare == prevNumber : prevNumber <= compare && compare < value;
    }

    /// <summary>
    /// The counter value whose match reaches the output pin.
    /// <para>
    /// In fast PWM the pin acts on the match like the flag, on the clock that leaves OCRnx, so
    /// the pulse is OCRnx + 1 counts wide. The ATmega328P datasheet spells out both ends of
    /// that: OCRnx at BOTTOM gives a narrow spike once per period, and OCRnx at TOP a constant
    /// level, the match and BOTTOM coming on the same clock. Past TOP there is no match left to
    /// reach the pin, which this reports as -1, and the level written at BOTTOM stands for the
    /// whole period.
    /// </para>
    /// <para>
    /// Toggle mode (COMnx = 1) and the non-PWM modes keep the match value: in fast PWM mode 7
    /// OCRnA is TOP, so clamping would leave nothing to toggle on.
    /// </para>
    /// </summary>
    private int PinCompareValue(int ocr, byte compValue)
    {
        if (_timerMode != TimerMode.FastPWM || compValue == 1) return ocr;
        return ocr >= _cachedTop ? -1 : ocr;
    }

    private void CheckForceCompare(int value)
    {
        _forcing = true;
        try { ForceCompare(value); } finally { _forcing = false; }
    }

    private void ForceCompare(int value)
    {
        if (_timerMode == TimerMode.FastPWM || _timerMode == TimerMode.PWMPhaseCorrect ||
            _timerMode == TimerMode.PWMPhaseFrequencyCorrect)
        {
            // The FOCnA/FOCnB/FOCnC bits are only active when the WGMn3:0 bits specifies a non-PWM mode
            return;
        }

        // COMnx = 0 disconnects OCnx, so FOCnx has nothing to act on
        if ((value & FOCA) != 0 && _compA != 0)
        {
            UpdateCompPin(_compA, 'A');
        }

        if ((value & FOCB) != 0 && _compB != 0)
        {
            UpdateCompPin(_compB, 'B');
        }

        if (_config.ComparatorPortC != 0 && (value & FOCC) != 0 && _compC != 0)
        {
            UpdateCompPin(_compC, 'C');
        }
    }

    private void UpdateCompPin(byte compValue, char pinName, bool bottom = false)
    {
        if (!bottom && CompareDisabled(pinName)) return;
        var newValue = PinOverrideMode.None;
        var invertingMode = compValue == 3;
        var isSet = _countingUp == invertingMode;
        switch (_timerMode)
        {
            case TimerMode.Normal:
            case TimerMode.CTC:
                newValue = CompToOverride(compValue);
                break;
            case TimerMode.FastPWM:
                if (compValue == 1)
                    newValue = bottom ? PinOverrideMode.None : PinOverrideMode.Toggle;
                else
                    newValue = invertingMode ^ bottom ? PinOverrideMode.Set : PinOverrideMode.Clear;
                break;
            case TimerMode.PWMPhaseCorrect:
            case TimerMode.PWMPhaseFrequencyCorrect:
                if (compValue == 1)
                    newValue = PinOverrideMode.Toggle;
                else
                    newValue = isSet ? PinOverrideMode.Set : PinOverrideMode.Clear;
                break;
        }

        if (newValue != PinOverrideMode.None)
        {
            switch (pinName)
            {
                case 'A':
                    UpdateCompA(newValue);
                    break;
                case 'B':
                    UpdateCompB(newValue);
                    break;
                case 'C':
                    UpdateCompC(newValue);
                    break;
            }
        }
    }

    private void UpdateCompA(PinOverrideMode mode) => OverrideCompPin(_config.ComparatorPortA, _config.ComparatorPinA, mode, 'A');

    private void UpdateCompB(PinOverrideMode mode) => OverrideCompPin(_config.ComparatorPortB, _config.ComparatorPinB, mode, 'B');

    private void UpdateCompC(PinOverrideMode mode) => OverrideCompPin(_config.ComparatorPortC, _config.ComparatorPinC, mode, 'C');

    // The OCnx registers, bit 0 for A, 1 for B, 2 for C: "When referring to the OCnx state, the reference is for the
    // internal OCnx Register, not the OCnx pin. If a system reset occur, the OCnx Register is reset to 0" (Compare Match
    // Output Unit). Every compare match, force and BOTTOM or TOP rule of a channel whose COMnx is not 0 moves it; "setting
    // the COMnx1:0 = 0 tells the Waveform Generator that no action on the OCnx Register is to be performed", so it keeps
    // its value while the pin is the port's, and "the OCnx Registers keep their values even when changing between
    // Waveform Generation modes". The pin shows it from the moment COMnx is not 0 (Figure 15-4)
    private byte _oc;

    private void OverrideCompPin(ushort portAddress, byte pin, PinOverrideMode mode, char channel)
    {
        var bit = (byte)(1 << (channel - 'A'));
        switch (mode)
        {
            case PinOverrideMode.Set: _oc |= bit; break;
            case PinOverrideMode.Clear: _oc &= (byte)~bit; break;
            case PinOverrideMode.Toggle: _oc ^= bit; break;
        }
        // Connecting the pin connects it to the register as it stands, not to the PORT bit
        if (mode == PinOverrideMode.Enable) mode = (_oc & bit) != 0 ? PinOverrideMode.Set : PinOverrideMode.Clear;
        if (!_cpu.GpioByPort.TryGetValue(portAddress, out var port)) return;
        // Tells the port's own TimerOverridePin, also through a host's wrapper, which modulator input this is
        port.ModulatorChannel = _config.ModulatorChannel == channel ? channel : '\0';
        port.TimerOverridePin(pin, mode);
        port.ModulatorChannel = '\0';
    }

    private static PinOverrideMode CompToOverride(byte comp)
    {
        switch (comp)
        {
            case 1:
                return PinOverrideMode.Toggle;
            case 2:
                return PinOverrideMode.Clear;
            case 3:
                return PinOverrideMode.Set;
            default:
                return PinOverrideMode.Enable;
        }
    }
}

public class TimerConfig
{
    public byte Bits { get; set; }
    public int[]? Dividers { get; set; }

    // Interrupt Vectors
    public readonly byte CaptureInterrupt;
    public readonly byte ComparatorAInterrupt;
    public readonly byte ComparatorBInterrupt;
    public readonly byte ComparatorCInterrupt; // Optional: 0 if not used
    public readonly byte OverflowInterrupt;

    // Register Addresses
    public readonly ushort TIFR;
    public readonly ushort OCRA;
    public readonly ushort OCRB;
    public readonly ushort OCRC; // Optional: 0 if not used
    public readonly ushort ICR;
    public readonly ushort TCNT;
    public readonly ushort TCCRA;
    public readonly ushort TCCRB;
    public readonly ushort TCCRC;
    public readonly ushort TIMSK;

    // TIFR bits
    public readonly byte TOV;
    public readonly byte OCFA;
    public readonly byte OCFB;
    public readonly byte OCFC; // Optional: Only if CompareCInterrupt is != 0
    public readonly byte ICF;  // Input Capture Flag — optional, 16-bit timers only

    // TIMSK bits
    public readonly byte TOIE;
    public readonly byte OCIEA;
    public readonly byte OCIEB;
    public readonly byte OCIEC; // Optional: Only if CompareCInterrupt is != 0
    public readonly byte ICIE;  // Input Capture Interrupt Enable — optional, 16-bit timers only

    // Output Compare Inputs
    public readonly ushort ComparatorPortA;
    public readonly byte ComparatorPinA;
    public readonly ushort ComparatorPortB;
    public readonly byte ComparatorPinB;
    public readonly ushort ComparatorPortC; // Optional: 0 if not used
    public readonly byte ComparatorPinC;

    // External clock pin
    public readonly ushort ExternalClockPort;
    public readonly byte ExternalClockPin;

    // Input capture pin (ICPn) and its port. Optional: 0 if the pin is not modelled.
    public readonly ushort IcpPort;
    public readonly byte IcpPin;

    /// <summary>GTCCR address (TSM, PSRASY, PSRSYNC). Optional: 0 if not modelled.</summary>
    public ushort Gtccr { get; init; }

    /// <summary>
    /// Another peripheral keeps the value of GTCCR: on the ATtiny85 the register also holds PWM1B, COM1B, FOC1x
    /// and PSR1 of Timer/Counter1, whose model stores it. This timer then only acts on TSM and PSR0.
    /// </summary>
    public bool GtccrShared { get; init; }

    /// <summary>
    /// Timer/Counter2 of the ATmega2560: a sleep entered within one TOSC1 cycle of the wake-up loses the next interrupt
    /// ("the interrupt will not occur, and the device will fail to wake up", 20.8). Clear, as on the ATmega328P, the
    /// interrupts of that TOSC1 cycle come again ("the interrupt will immediately occur and the device wake up again", 18.9).
    /// </summary>
    public bool SleepWithinTosc1CycleLosesInterrupt { get; init; }

    /// <summary>
    /// COM1A1:0 = 01 toggles OC1A on compare match in every phase correct and phase and frequency correct mode with
    /// WGM13 set (8, 9, 10 and 11), as the ATtiny84's Table 12-4 has it: "WGM13=1: Toggle OC1A on Compare Match, OC1B
    /// Reserved". Clear, as on the ATmega328P and ATmega2560 ("WGM13:0 = 9 or 11: Toggle OC1A on Compare Match"), only
    /// in modes 9 and 11.
    /// </summary>
    public bool Wgm13TogglesOcaInDualSlopeModes { get; init; }

    /// <summary>
    /// COM0A1:0 = 01 with WGM02 = 0 in the PWM modes is "Reserved" (ATtiny85 Tables 11-3 and 11-4): no compare action, and
    /// OC0A keeps the pin, as "If any of the COM0A[1:0] bits are set, the OC0A output overrides the normal port
    /// functionality" (11.9.2). Clear, as on the ATmega328P, ATmega2560, ATtiny13A and ATtiny84, where the row reads "WGM02 =
    /// 0: Normal Port Operation, OC0A Disconnected".
    /// </summary>
    public bool PwmCom01OnChannelAReserved { get; init; }

    /// <summary>The timer is clocked by the Timer/Counter2 prescaler, reset by PSRASY, instead of the synchronous one reset by PSRSYNC.</summary>
    public bool AsyncPrescaler { get; init; }

    /// <summary>ASSR address (EXCLK, AS2 and the update busy flags) of a timer that can be clocked from TOSC1. Optional: 0 if there is none.</summary>
    public ushort Assr { get; init; }

    /// <summary>
    /// The channel whose output feeds the Output Compare Modulator, which shares one pin between two timers: 'A' on
    /// Timer0 and 'C' on Timer1 of the ATmega2560 (OC0A and OC1C on PB7). '\0', the default, for none.
    /// </summary>
    public char ModulatorChannel { get; init; }

    public TimerConfig(
        byte bits = 0,
        int[]? dividers = null,
        byte captureInterrupt = 0,
        byte comparatorAInterrupt = 0,
        byte comparatorBInterrupt = 0,
        byte comparatorCInterrupt = 0,
        byte overflowInterrupt = 0,
        ushort tifr = 0,
        ushort ocra = 0,
        ushort ocrb = 0,
        ushort ocrc = 0,
        ushort icr = 0,
        ushort tcnt = 0,
        ushort tccra = 0,
        ushort tccrb = 0,
        ushort tccrc = 0,
        ushort timsk = 0,
        byte tov = 0,
        byte ocfa = 0,
        byte ocfb = 0,
        byte ocfc = 0,
        byte icf = 0,
        byte toie = 0,
        byte ociea = 0,
        byte ocieb = 0,
        byte ociec = 0,
        byte icie = 0,
        ushort comparatorPortA = 0,
        byte comparatorPinA = 0,
        ushort comparatorPortB = 0,
        byte comparatorPinB = 0,
        ushort comparatorPortC = 0,
        byte comparatorPinC = 0,
        ushort externalClockPort = 0,
        byte externalClockPin = 0,
        ushort icpPort = 0,
        byte icpPin = 0
    )
    {
        Bits = bits;
        Dividers = dividers;
        CaptureInterrupt = captureInterrupt;
        ComparatorAInterrupt = comparatorAInterrupt;
        ComparatorBInterrupt = comparatorBInterrupt;
        ComparatorCInterrupt = comparatorCInterrupt;
        OverflowInterrupt = overflowInterrupt;
        TIFR = tifr;
        OCRA = ocra;
        OCRB = ocrb;
        OCRC = ocrc;
        ICR = icr;
        TCNT = tcnt;
        TCCRA = tccra;
        TCCRB = tccrb;
        TCCRC = tccrc;
        TIMSK = timsk;
        TOV = tov;
        OCFA = ocfa;
        OCFB = ocfb;
        OCFC = ocfc;
        ICF = icf;
        TOIE = toie;
        OCIEA = ociea;
        OCIEB = ocieb;
        OCIEC = ociec;
        ICIE = icie;
        ComparatorPortA = comparatorPortA;
        ComparatorPinA = comparatorPinA;
        ComparatorPortB = comparatorPortB;
        ComparatorPinB = comparatorPinB;
        ComparatorPortC = comparatorPortC;
        ComparatorPinC = comparatorPinC;
        ExternalClockPort = externalClockPort;
        ExternalClockPin = externalClockPin;
        IcpPort = icpPort;
        IcpPin = icpPin;
    }

    /// <summary>
    /// Creates a copy of this config replacing only the values that are passed. A parameter left
    /// <c>null</c> keeps the source value, so an explicit <c>0</c> (for example pin 0 or bit 0)
    /// is honoured.
    /// </summary>
    public TimerConfig CreateNew(byte? bits = null,
        int[]? dividers = null,
        byte? captureInterrupt = null,
        byte? comparatorAInterrupt = null,
        byte? comparatorBInterrupt = null,
        byte? comparatorCInterrupt = null,
        byte? overflowInterrupt = null,
        ushort? tifr = null,
        ushort? ocra = null,
        ushort? ocrb = null,
        ushort? ocrc = null,
        ushort? icr = null,
        ushort? tcnt = null,
        ushort? tccra = null,
        ushort? tccrb = null,
        ushort? tccrc = null,
        ushort? timsk = null,
        byte? tov = null,
        byte? ocfa = null,
        byte? ocfb = null,
        byte? ocfc = null,
        byte? icf = null,
        byte? toie = null,
        byte? ociea = null,
        byte? ocieb = null,
        byte? ociec = null,
        byte? icie = null,
        ushort? comparatorPortA = null,
        byte? comparatorPinA = null,
        ushort? comparatorPortB = null,
        byte? comparatorPinB = null,
        ushort? comparatorPortC = null,
        byte? comparatorPinC = null,
        ushort? externalClockPort = null,
        byte? externalClockPin = null,
        ushort? icpPort = null,
        byte? icpPin = null,
        char? modulatorChannel = null,
        bool? sleepWithinTosc1CycleLosesInterrupt = null,
        bool? wgm13TogglesOcaInDualSlopeModes = null)
    {
        return new TimerConfig(
            bits: bits ?? Bits,
            dividers: dividers ?? Dividers,
            captureInterrupt: captureInterrupt ?? CaptureInterrupt,
            comparatorAInterrupt: comparatorAInterrupt ?? ComparatorAInterrupt,
            comparatorBInterrupt: comparatorBInterrupt ?? ComparatorBInterrupt,
            comparatorCInterrupt: comparatorCInterrupt ?? ComparatorCInterrupt,
            overflowInterrupt: overflowInterrupt ?? OverflowInterrupt,
            tifr: tifr ?? TIFR,
            ocra: ocra ?? OCRA,
            ocrb: ocrb ?? OCRB,
            ocrc: ocrc ?? OCRC,
            icr: icr ?? ICR,
            tcnt: tcnt ?? TCNT,
            tccra: tccra ?? TCCRA,
            tccrb: tccrb ?? TCCRB,
            tccrc: tccrc ?? TCCRC,
            timsk: timsk ?? TIMSK,
            tov: tov ?? TOV,
            ocfa: ocfa ?? OCFA,
            ocfb: ocfb ?? OCFB,
            ocfc: ocfc ?? OCFC,
            icf: icf ?? ICF,
            toie: toie ?? TOIE,
            ociea: ociea ?? OCIEA,
            ocieb: ocieb ?? OCIEB,
            ociec: ociec ?? OCIEC,
            icie: icie ?? ICIE,
            comparatorPortA: comparatorPortA ?? ComparatorPortA,
            comparatorPinA: comparatorPinA ?? ComparatorPinA,
            comparatorPortB: comparatorPortB ?? ComparatorPortB,
            comparatorPinB: comparatorPinB ?? ComparatorPinB,
            comparatorPortC: comparatorPortC ?? ComparatorPortC,
            comparatorPinC: comparatorPinC ?? ComparatorPinC,
            externalClockPort: externalClockPort ?? ExternalClockPort,
            externalClockPin: externalClockPin ?? ExternalClockPin,
            icpPort: icpPort ?? IcpPort,
            icpPin: icpPin ?? IcpPin
        ) { Gtccr = Gtccr, GtccrShared = GtccrShared, AsyncPrescaler = AsyncPrescaler, Assr = Assr,
            ModulatorChannel = modulatorChannel ?? ModulatorChannel,
            SleepWithinTosc1CycleLosesInterrupt = sleepWithinTosc1CycleLosesInterrupt ?? SleepWithinTosc1CycleLosesInterrupt,
            Wgm13TogglesOcaInDualSlopeModes = wgm13TogglesOcaInDualSlopeModes ?? Wgm13TogglesOcaInDualSlopeModes,
            PwmCom01OnChannelAReserved = PwmCom01OnChannelAReserved };
    }
}

public class WgmConfig(
    TimerMode mode,
    int timerTopValue,
    OcrUpdateMode ocrUpdateMode,
    TovUpdateMode tovUpdateMode,
    int flags)
{
    public readonly TimerMode Mode = mode;
    public readonly int TimerTopValue = timerTopValue;
    public readonly OcrUpdateMode OCRUpdateMode = ocrUpdateMode;
    public readonly TovUpdateMode TOVUpdateMode = tovUpdateMode;
    public readonly int Flags = flags;
}

public enum TimerEvent
{
    Overflow,
    CompareA,
    CompareB,
    CompareC,
    Capture,
}

public enum ExternalClockMode
{
    FallingEdge = 6,
    RisingEdge = 7,
}

public enum TimerMode
{
    Normal,
    PWMPhaseCorrect,
    CTC,
    FastPWM,
    PWMPhaseFrequencyCorrect,
    Reserved,
}

public enum TovUpdateMode
{
    Max,
    Top,
    Bottom,
}

public enum OcrUpdateMode
{
    Immediate,
    Top,
    Bottom,
}