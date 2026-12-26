using AVR8Sharp.Core;

namespace AVR8Sharp.Core.Peripherals;

public class ClockPeripheral
{
    public const int CLKPCE = 128;

    // The megas' OSCCAL (data 0x66) moves the calibrated RC oscillator, which times the EEPROM and flash writes ("Note
    // that this oscillator is used to time EEPROM and Flash write accesses, and these write times will be affected
    // accordingly"), and the system clock too while the low fuse selects that oscillator. A mega starts as on a crystal
    // until its fuses say otherwise, as the presets do. The curves are typical data at 25 °C read off each datasheet's
    // figure "Calibrated 8 MHz RC Oscillator Frequency vs. OSCCAL Value", with its two overlapping ranges.

    /// <summary>ATmega328P: CLKPR at 0x61, OSCCAL at 0x66 (Figure 31-370 for the curve).</summary>
    public static readonly ClockConfig ClockConfig = new ClockConfig(0x61)
    {
        Osccal = 0x66,
        StartsOnRcOscillator = false,
        OscillatorCurve =
        [
            (0, 4.25), (32, 4.95), (64, 5.9), (96, 7.15), (127, 9.2),
            (128, 6.3), (160, 7.3), (192, 8.7), (224, 10.6), (255, 13.2),
        ],
    };

    /// <summary>ATmega2560: CLKPR at 0x61, OSCCAL at 0x66 (Figure 32-39 for the curve).</summary>
    public static readonly ClockConfig Mega2560ClockConfig = new ClockConfig(0x61)
    {
        Osccal = 0x66,
        StartsOnRcOscillator = false,
        OscillatorCurve =
        [
            (0, 4.3), (32, 5.0), (64, 5.95), (96, 7.3), (127, 9.4),
            (128, 7.2), (160, 8.35), (192, 9.85), (224, 12.0), (255, 15.0),
        ],
    };

    /// <summary>ATtiny13, ATtiny25/45/85 and ATtiny24/44/84: CLKPR is I/O 0x26, data 0x46. OSCCAL is not modelled.</summary>
    public static readonly ClockConfig AttinyClockConfig = new ClockConfig(0x46);

    // OSCCAL of the ATtinies is I/O 0x31, data 0x51. The frequencies are the typical ones at 25 °C, read off the
    // figure "Calibrated Oscillator Frequency vs. OSCCAL Value" of each datasheet: they are not in a table.
    // "The two frequency ranges are overlapping, in other words a setting of OSCCAL = 0x7F gives a higher
    // frequency than OSCCAL = 0x80."

    /// <summary>ATtiny25/45/85: CLKPR and OSCCAL, with the frequency of the 8 MHz RC oscillator by OSCCAL value.</summary>
    public static readonly ClockConfig Attiny85ClockConfig = new ClockConfig(0x46)
    {
        Osccal = 0x51,
        OscillatorCurve =
        [
            (0, 4.6), (32, 5.25), (64, 6.2), (96, 7.6), (127, 9.8),
            (128, 7.5), (160, 8.6), (192, 10.1), (224, 12.1), (255, 15.2),
        ],
    };

    /// <summary>ATtiny24/44/84: CLKPR and OSCCAL, with the frequency of the 8 MHz RC oscillator by OSCCAL value.</summary>
    public static readonly ClockConfig AttinyX4ClockConfig = new ClockConfig(0x46)
    {
        Osccal = 0x51,
        OscillatorCurve =
        [
            (0, 4.1), (64, 5.4), (96, 6.5), (127, 8.9),
            (128, 6.7), (160, 7.7), (192, 9.2), (224, 11.3), (255, 14.0),
        ],
    };

    /// <summary>
    /// ATtiny13A: CLKPR and OSCCAL, whose bit 7 is "reserved ... and will always read zero", with the frequency
    /// of the 9.6 MHz RC oscillator by OSCCAL value.
    /// </summary>
    public static readonly ClockConfig Attiny13ClockConfig = new ClockConfig(0x46)
    {
        Osccal = 0x51,
        OsccalMask = 0x7f,
        Calibration = 0x58,
        OscillatorCurve =
        [
            (0, 4.4), (16, 4.9), (32, 5.5), (48, 6.2), (64, 7.2), (80, 8.6), (96, 10.4), (112, 13.0), (127, 17.4),
        ],
    };

    // CLKPS reset value with the CKDIV8 fuse programmed: division factor 8
    const int Ckdiv8Index = 3;

    // CLKPS3:0 → system clock division factor. Indices 0..8 are the datasheet-defined
    // factors 1,2,4,…,256 (ATmega328P Table 13-12). Indices 9..15 are marked "Reserved" by
    // the datasheet — their behaviour is undefined and firmware must not select them. The
    // values below were measured on real ATmega328P silicon, where the divider follows the
    // pattern 2^(index-8) (i.e. 2,4,…,128) in that region; they are kept because empirical
    // hardware behaviour is the closest thing to a source of truth for an undefined region.
    public static readonly int[] Prescalers =
    [
        1, 2, 4, 8, 16, 32, 64, 128, 256,
        // Reserved region (empirical ATmega328P measurements — see note above):
        2, 4, 8, 16, 32, 64, 128,
    ];

    ulong _clockEnabledCycles = 0;
    ClockEventHandle _closeWindowEvent;
    // A CLKPS write whose division is not active yet (see the CLKPR hook), and the cycle from which it is
    ClockEventHandle _switchEvent;
    bool _switchPending;
    int _switchPrescaler;
    ulong _switchAt;
    Action? _switchAction;
    int _prescalerValue = 1;
    // Cycles at the current frequency that stand for the time before the last change; fractional, so that a change one cycle
    // after a write keeps the half cycles of the old period
    double _cyclesDelta = 0;
    uint _baseFreqHz = 0;
    bool _ckdiv8;
    // What OSCCAL has moved the RC oscillator by, 1 at the calibration value
    double _oscillatorFactor = 1;
    bool _internalOscillator;
    byte _oscillatorCalibration;
    readonly Cpu _cpu;
    readonly ClockConfig _config;

    /// <summary>Raised with the new <see cref="Frequency"/> whenever CLKPR, a reset or <see cref="BaseFrequency"/> changes it.</summary>
    public event Action<uint>? FrequencyChanged;

    /// <summary>
    /// Raised when OSCCAL, a reset or <see cref="InternalOscillator"/> may have moved the RC oscillator
    /// (<see cref="RcOscillatorFactor"/>), whether or not it is the CPU clock: the ATtiny85's PLL runs from it.
    /// </summary>
    public event Action? RcOscillatorChanged;

    /// <summary>
    /// Effective CPU clock: <see cref="BaseFrequency"/>, moved by OSCCAL where the chip runs from its
    /// calibrated RC oscillator, divided by the CLKPR prescaler.
    /// </summary>
    public uint Frequency
    {
        get { return FrequencyOf(_baseFreqHz, _prescalerValue, _oscillatorFactor); }
    }

    static uint FrequencyOf(uint baseFreqHz, int prescaler, double factor)
    {
        var divided = baseFreqHz / (uint)(prescaler != 0 ? prescaler : 1);
        // The usual case stays in integers, so that no frequency is off by a rounding
        return factor == 1 ? divided : (uint)Math.Round(divided * factor);
    }

    /// <summary>
    /// The chip runs from its calibrated RC oscillator, so that a write to OSCCAL moves its frequency.
    /// True from the start on a configuration that has the oscillator's curve (the ATtiny ones); a board
    /// with a crystal or an external clock clears it, and so does a low fuse that selects one.
    /// </summary>
    public bool InternalOscillator
    {
        get { return _internalOscillator; }
        set
        {
            _internalOscillator = value;
            UpdateOscillator();
        }
    }

    /// <summary>
    /// The OSCCAL value at which the oscillator runs at <see cref="BaseFrequency"/>: the factory
    /// calibration byte, which is also what OSCCAL holds after a reset. It starts at the configuration's
    /// value, a placeholder in the middle of the range: chips differ.
    /// </summary>
    public byte OscillatorCalibration
    {
        get { return _oscillatorCalibration; }
        set
        {
            _oscillatorCalibration = value;
            UpdateOscillator();
        }
    }

    /// <summary>Frequency of the selected clock source (crystal or oscillator) before the CLKPR prescaler.</summary>
    public uint BaseFrequency
    {
        get { return _baseFreqHz; }
        set
        {
            if (value == 0) throw new ArgumentOutOfRangeException(nameof(value), "The clock frequency must be above zero.");
            SetFrequency(value, _prescalerValue);
        }
    }

    /// <summary>
    /// The CKDIV8 fuse is programmed: CLKPR resets to a division factor of 8 (datasheet, CLKPR).
    /// Off by default. Setting it applies the reset value of CLKPR at once, as at power-on.
    /// </summary>
    public bool Ckdiv8
    {
        get { return _ckdiv8; }
        set
        {
            _ckdiv8 = value;
            ResetPrescaler();
        }
    }

    /// <summary>
    /// The ATtiny85 in ATtiny15 compatibility mode (CKSEL = 0011): "The prescaler is disabled in ATtiny15 compatibility
    /// mode and neither writing to CLKPR, nor programming the CKDIV8 fuse has any effect on the system clock". CLKPR
    /// still takes its writes and its reset value, as the text says nothing of what it reads back; the clock stays
    /// undivided.
    /// </summary>
    public bool PrescalerDisabled
    {
        get { return _prescalerDisabled; }
        set
        {
            _prescalerDisabled = value;
            SetFrequency(_baseFreqHz, Prescalers[_cpu.Mmio.Data[_config.CLKPR] & 0xf]);
        }
    }
    private bool _prescalerDisabled;

    /// <summary>
    /// The CPU clock right after a reset: CLKPR back at its reset value (division factor 8 with CKDIV8 programmed,
    /// else 1, and 1 whatever CKDIV8 is with the prescaler disabled) and OSCCAL back at the calibration byte.
    /// </summary>
    public uint ResetFrequency => FrequencyOf(_baseFreqHz, Prescalers[_ckdiv8 && !_prescalerDisabled ? Ckdiv8Index : 0], 1);

    /// <summary>
    /// The division CLKPS selects, as soon as it is written; the CPU clock (<see cref="Frequency"/>) takes it from the end
    /// of the cycle after the write.
    /// </summary>
    public int Prescaler
    {
        get { return _switchPending ? (_prescalerDisabled ? 1 : _switchPrescaler) : _prescalerValue; }
    }

    public uint TimeNanos
    {
        get { return (uint)(((double)_cpu.Cycles + _cyclesDelta) / Frequency * 1e9); }
    }

    public uint TimeMicros
    {
        get { return (uint)(((double)_cpu.Cycles + _cyclesDelta) / Frequency * 1e6); }
    }

    public uint TimeMillis
    {
        get { return (uint)(((double)_cpu.Cycles + _cyclesDelta) / Frequency * 1e3); }
    }

    public ClockPeripheral(Cpu cpu, uint baseFreqHz, ClockConfig clockConfig)
    {
        _baseFreqHz = baseFreqHz;
        _cpu = cpu;
        _config = clockConfig;
        cpu._clock = this;
        _oscillatorCalibration = clockConfig.Calibration;
        if (clockConfig.OscillatorCurve != null && clockConfig.Osccal != 0)
        {
            _internalOscillator = clockConfig.StartsOnRcOscillator;
            cpu.Mmio.Data[clockConfig.Osccal] = _oscillatorCalibration;
            cpu.Mmio.RegisterWrite(clockConfig.Osccal, (value, _, _, _) =>
            {
                cpu.Mmio.Data[clockConfig.Osccal] = (byte)(value & clockConfig.OsccalMask);
                UpdateOscillator();
                return true;
            });
        }
        // "CLKPCE is cleared by hardware four cycles after it is written": it reads one while the window is open
        Action closeWindow = () => cpu.Mmio.Data[clockConfig.CLKPR] &= ~CLKPCE & 0xff;
        cpu.Mmio.RegisterWrite(clockConfig.CLKPR, (clkpr, _, _, _) =>
        {
            var open = _clockEnabledCycles != 0 && _clockEnabledCycles >= cpu.Cycles;
            if (!open && clkpr == CLKPCE)
            {
                _clockEnabledCycles = cpu.Cycles + 4;
                cpu.Mmio.Data[clockConfig.CLKPR] |= CLKPCE;
                // The last write the window takes is four cycles on: the bit is gone at the cycle after it
                _closeWindowEvent = cpu.ScheduleClockEvent(closeWindow, 5);
            }
            // "Rewriting the CLKPCE bit within this time-out period does neither extend the time-out period, nor
            // clear the CLKPCE bit": only a write with CLKPCE zero sets CLKPS
            else if (open && (clkpr & CLKPCE) == 0)
            {
                _clockEnabledCycles = 0;
                cpu.CancelClockEvent(_closeWindowEvent);
                var index = clkpr & 0xf;
                cpu.Mmio.Data[clockConfig.CLKPR] = (byte)index;
                // "From the time the CLKPS values are written, it takes between T1 + T2 and T1 + 2*T2 before the new clock
                // frequency is active. In this interval, 2 active clock edges are produced": the write's cycle ends and one
                // more cycle runs at the old period T1, the next at T2, the shortest the range allows; the new division is
                // active from the end of the cycle after the write
                ApplySwitch();
                _switchPrescaler = Prescalers[index];
                _switchAt = cpu.Cycles + 2;
                _switchPending = true;
                _switchAction ??= ApplySwitch;
                _switchEvent = cpu.ScheduleClockEvent(_switchAction, 2);
            }

            return true;
        });

        cpu.OnPeripheralReset += () =>
        {
            _clockEnabledCycles = 0;
            // The CKDIV8 value loaded at reset is active from the release: a switch in progress is dropped
            _switchPending = false;
            cpu.CancelClockEvent(_switchEvent);
            // "During reset, this byte is automatically written into the OSCCAL Register": the oscillator is
            // back on its frequency, which SetFrequency has to hear of with the prescaler
            if (clockConfig.OscillatorCurve != null && clockConfig.Osccal != 0)
                cpu.Mmio.Data[clockConfig.Osccal] = _oscillatorCalibration;
            ResetPrescaler(1);
            RcOscillatorChanged?.Invoke();
        };
    }

    /// <summary>
    /// The frequency of the calibrated RC oscillator relative to its nominal one, which it has at the calibration byte:
    /// what OSCCAL selects, whether or not the oscillator is the clock. 1 where OSCCAL moves nothing (the megas). The
    /// ATtinies time their EEPROM and flash writes with this oscillator.
    /// </summary>
    public double RcOscillatorFactor
    {
        get
        {
            var curve = _config.OscillatorCurve;
            if (curve == null || _config.Osccal == 0) return 1;
            return CurveAt(curve, _cpu.Mmio.Data[_config.Osccal] & _config.OsccalMask) / CurveAt(curve, _oscillatorCalibration & _config.OsccalMask);
        }
    }

    // The frequency OSCCAL selects, relative to the one at the calibration value
    void UpdateOscillator()
    {
        var curve = _config.OscillatorCurve;
        if (curve == null || _config.Osccal == 0) return;
        var factor = _internalOscillator ? RcOscillatorFactor : 1;
        SetFrequency(_baseFreqHz, _prescalerValue, factor);
        RcOscillatorChanged?.Invoke();
    }

    // Between two points of the figure the frequency grows by a constant ratio per step, as the curves do
    static double CurveAt((byte Value, double MHz)[] curve, int value)
    {
        for (var i = 1; i < curve.Length; i++)
        {
            var (low, lowMHz) = curve[i - 1];
            var (high, highMHz) = curve[i];
            if (value >= low && value <= high) return lowMHz * Math.Pow(highMHz / lowMHz, (double)(value - low) / (high - low));
        }
        return curve[^1].MHz;
    }

    // CLKPS resets to 0000, or to 0011 with CKDIV8 programmed
    void ResetPrescaler() => ResetPrescaler(_oscillatorFactor);

    void ResetPrescaler(double oscillatorFactor)
    {
        _cpu.Mmio.Data[_config.CLKPR] = (byte)(_ckdiv8 ? Ckdiv8Index : 0);
        SetFrequency(_baseFreqHz, Prescalers[_ckdiv8 ? Ckdiv8Index : 0], oscillatorFactor);
    }

    void SetFrequency(uint baseFreqHz, int prescaler) => SetFrequency(baseFreqHz, prescaler, _oscillatorFactor);

    void SetFrequency(uint baseFreqHz, int prescaler, double oscillatorFactor) =>
        // From the landing of the write that changes it (OSCCAL), by the rule; a host's change and a reset's at once
        SetFrequency(baseFreqHz, prescaler, oscillatorFactor, _cpu.EventCycle);

    // The division a CLKPS write selected becomes active at the cycle it was due, also when the event runs later (at the
    // end of a multi-cycle instruction) or a second write comes first
    void ApplySwitch()
    {
        if (!_switchPending) return;
        _switchPending = false;
        _cpu.CancelClockEvent(_switchEvent);
        SetFrequency(_baseFreqHz, _switchPrescaler, _oscillatorFactor, Math.Min(_switchAt, _cpu.Cycles));
    }

    /// <summary>
    /// The CPU cycle from which the frequency last raised by <see cref="FrequencyChanged"/> counts: a CLKPS write's new
    /// division is active from the end of the cycle after the write, which a listener told later than that can use.
    /// </summary>
    public ulong FrequencyChangedAt { get; private set; }

    /// <summary>The cycle from which a CLKPS write not yet active takes effect, or null when none is pending.</summary>
    public ulong? PendingSwitchAt => _switchPending ? _switchAt : null;

    void SetFrequency(uint baseFreqHz, int prescaler, double oscillatorFactor, ulong at)
    {
        if (_prescalerDisabled) prescaler = 1;
        var oldFrequency = Frequency;
        _baseFreqHz = baseFreqHz;
        _prescalerValue = prescaler;
        _oscillatorFactor = oscillatorFactor;
        var newFrequency = Frequency;
        if (newFrequency == oldFrequency) return;
        // Keep the elapsed time continuous: the cycles counted up to the change ran at the old frequency
        _cyclesDelta = ((double)at + _cyclesDelta) * ((double)newFrequency / oldFrequency) - at;
        FrequencyChangedAt = at;
        FrequencyChanged?.Invoke(newFrequency);
    }
}

public class ClockConfig(byte clkpr)
{
    public readonly byte CLKPR = clkpr;

    /// <summary>OSCCAL address, 0 where the clock model has none.</summary>
    public ushort Osccal { get; init; }

    /// <summary>The bits of OSCCAL that exist: all eight, or seven on the ATtiny13A.</summary>
    public byte OsccalMask { get; init; } = 0xff;

    /// <summary>The calibration byte a <see cref="ClockPeripheral"/> starts with: see <see cref="ClockPeripheral.OscillatorCalibration"/>.</summary>
    public byte Calibration { get; init; } = 0x80;

    /// <summary>
    /// The typical frequency of the calibrated RC oscillator, in MHz, at some OSCCAL values in rising
    /// order; values in between are interpolated. Only its shape is used: the frequency at a value
    /// relative to the one at the calibration value. Null: OSCCAL does not move the clock.
    /// </summary>
    public (byte Value, double MHz)[]? OscillatorCurve { get; init; }

    /// <summary>
    /// The chip runs from its calibrated RC oscillator until a low fuse says otherwise, so that OSCCAL moves the system
    /// clock (<see cref="ClockPeripheral.InternalOscillator"/>): true for the ATtinies, whose factory fuses select it;
    /// false for the megas, which start as on a crystal, as the presets are. True by default.
    /// </summary>
    public bool StartsOnRcOscillator { get; init; } = true;
}