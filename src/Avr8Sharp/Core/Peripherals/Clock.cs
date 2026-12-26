using AVR8Sharp.Core;

namespace AVR8Sharp.Core.Peripherals;

public class ClockPeripheral
{
    public const int CLKPCE = 128;

    public static readonly ClockConfig ClockConfig = new ClockConfig(0x61);

    /// <summary>ATtiny13, ATtiny25/45/85 and ATtiny24/44/84: CLKPR is I/O 0x26, data 0x46.</summary>
    public static readonly ClockConfig AttinyClockConfig = new ClockConfig(0x46);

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
    int _prescalerValue = 1;
    long _cyclesDelta = 0;
    uint _baseFreqHz = 0;
    bool _ckdiv8;
    readonly Cpu _cpu;
    readonly ClockConfig _config;

    /// <summary>Raised with the new <see cref="Frequency"/> whenever CLKPR, a reset or <see cref="BaseFrequency"/> changes it.</summary>
    public event Action<uint>? FrequencyChanged;

    /// <summary>Effective CPU clock: <see cref="BaseFrequency"/> divided by the CLKPR prescaler.</summary>
    public uint Frequency
    {
        get { return (uint)(_baseFreqHz / (_prescalerValue != 0 ? _prescalerValue : 1)); }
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

    public int Prescaler
    {
        get { return _prescalerValue; }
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
        cpu.Mmio.RegisterWrite(clockConfig.CLKPR, (clkpr, _, _, _) =>
        {
            if ((_clockEnabledCycles == 0 || _clockEnabledCycles < cpu.Cycles) && clkpr == CLKPCE)
            {
                _clockEnabledCycles = cpu.Cycles + 4;
            }
            else if (_clockEnabledCycles != 0 && _clockEnabledCycles >= cpu.Cycles)
            {
                _clockEnabledCycles = 0;
                var index = clkpr & 0xf;
                cpu.Mmio.Data[clockConfig.CLKPR] = (byte)index;
                SetFrequency(_baseFreqHz, Prescalers[index]);
            }

            return true;
        });

        cpu.OnPeripheralReset += () =>
        {
            _clockEnabledCycles = 0;
            ResetPrescaler();
        };
    }

    // CLKPS resets to 0000, or to 0011 with CKDIV8 programmed
    void ResetPrescaler()
    {
        _cpu.Mmio.Data[_config.CLKPR] = (byte)(_ckdiv8 ? Ckdiv8Index : 0);
        SetFrequency(_baseFreqHz, Prescalers[_ckdiv8 ? Ckdiv8Index : 0]);
    }

    void SetFrequency(uint baseFreqHz, int prescaler)
    {
        var oldFrequency = Frequency;
        _baseFreqHz = baseFreqHz;
        _prescalerValue = prescaler;
        var newFrequency = Frequency;
        if (newFrequency == oldFrequency) return;
        // Keep the elapsed time continuous: the cycles counted so far ran at the old frequency
        _cyclesDelta = (long)(((double)_cpu.Cycles + _cyclesDelta) * ((double)newFrequency / oldFrequency) - _cpu.Cycles);
        FrequencyChanged?.Invoke(newFrequency);
    }
}

public class ClockConfig(byte clkpr)
{
    public readonly byte CLKPR = clkpr;
}