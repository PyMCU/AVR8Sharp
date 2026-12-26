using AVR8Sharp.Core;

namespace AVR8Sharp.Core.Peripherals;

public class UsiPeripheral
{
    // USISR bits
    const int USICNT_MASK = 0x0f;
    const int USIDC = 1 << 4;
    const int USIPF = 1 << 5;
    const int USIOIF = 1 << 6;
    const int USISIF = 1 << 7;
    const int WriteOneToClear = USISIF | USIOIF | USIPF;

    // USICR bits
    const int USITC = 1 << 0;
    const int USICLK = 1 << 1;
    const int USICS0 = 1 << 2;
    const int USICS1 = 1 << 3;
    const int USIWM0 = 1 << 4;
    const int USIWM1 = 1 << 5;
    const int USIOIE = 1 << 6;
    const int USISIE = 1 << 7;

    /// <summary>ATtiny25/45/85: port B with DI/SDA on PB0, DO on PB1 and USCK/SCL on PB2; USI_START vector 13, USI_OVF vector 14.</summary>
    public static readonly UsiConfig Attiny85UsiConfig = new UsiConfig(
        usicr: 0x2d, usisr: 0x2e, usidr: 0x2f, usibr: 0x30,
        startInterrupt: 0x0d, overflowInterrupt: 0x0e,
        port: 0x38, dataInputPin: 0, dataOutputPin: 1, clockPin: 2
    );

    /// <summary>ATtiny24/44/84: port A with DI/SDA on PA6, DO on PA5 and USCK/SCL on PA4; USI_STR vector 15, USI_OVF vector 16.</summary>
    public static readonly UsiConfig AttinyX4UsiConfig = new UsiConfig(
        usicr: 0x2d, usisr: 0x2e, usidr: 0x2f, usibr: 0x30,
        startInterrupt: 0x0f, overflowInterrupt: 0x10,
        port: 0x3b, dataInputPin: 6, dataOutputPin: 5, clockPin: 4
    );

    private readonly InterruptConfig _start;
    private readonly InterruptConfig _overflow;

    private readonly Cpu _cpu;
    private readonly ClockGate _clock;

    /// <summary>The USI's clock, for the power reduction register (PRUSI). The start detector needs no clock and works in every sleep mode.</summary>
    public ClockGate ClockGate => _clock;
    private readonly UsiConfig _config;
    private readonly GpioPort _port;
    private readonly ushort _pin;
    private readonly byte _dataMask;
    private readonly byte _clockMask;

    // USICLK reads as zero but, with an external clock, selects the USITC strobe as the counter clock
    private int _clockSelect;
    private bool _latch;
    private bool _startHold;
    private PinOverrideMode _doMode;
    private PinOverrideMode _sdaMode;
    private PinOverrideMode _sclMode;
    private bool _updating;
    private bool _outputsDirty;

    /// <summary>Called when a TWI start condition is detected (SCL high, SDA falling).</summary>
    public Action? OnStartCondition { get; set; }

    /// <summary>Called when a TWI stop condition is detected (SCL high, SDA rising).</summary>
    public Action? OnStopCondition { get; set; }

    /// <summary>
    /// Creates the USI described by <paramref name="config"/> on the port already created at
    /// <see cref="UsiConfig.PORT"/>. Give <paramref name="timer0"/> for the Timer/Counter0 Compare Match clock source.
    /// </summary>
    public UsiPeripheral(Cpu cpu, UsiConfig config, TimerPeripheral? timer0 = null)
        : this(cpu, config, cpu.GpioByPort.TryGetValue(config.PORT, out var port)
            ? port
            : throw new ArgumentException($"No GPIO port at 0x{config.PORT:X2}: create it before the USI.", nameof(config)), timer0)
    {
    }

    /// <summary>
    /// ATtiny25/45/85 registers and vectors, with DI/SDA on <paramref name="dataPin"/>, DO on the pin
    /// above it and USCK/SCL on <paramref name="clockPin"/> of <paramref name="port"/>.
    /// </summary>
    public UsiPeripheral(Cpu cpu, GpioPort port, int portPin, int dataPin, int clockPin)
        : this(cpu, new UsiConfig(
            usicr: Attiny85UsiConfig.USICR, usisr: Attiny85UsiConfig.USISR,
            usidr: Attiny85UsiConfig.USIDR, usibr: Attiny85UsiConfig.USIBR,
            startInterrupt: Attiny85UsiConfig.StartInterrupt, overflowInterrupt: Attiny85UsiConfig.OverflowInterrupt,
            port: (ushort)(portPin + 2), dataInputPin: (byte)dataPin, dataOutputPin: (byte)(dataPin + 1),
            clockPin: (byte)clockPin), port, null)
    {
    }

    private UsiPeripheral(Cpu cpu, UsiConfig config, GpioPort port, TimerPeripheral? timer0)
    {
        _cpu = cpu;
        _clock = cpu.CreateClockGate(ClockKind.Io);
        _config = config;
        _port = port;
        _pin = (ushort)(config.PORT - 2);
        _dataMask = (byte)(1 << config.DataInputPin);
        _clockMask = (byte)(1 << config.ClockPin);

        // Taking the vector leaves the flags set: only writing a one clears them
        _start = new InterruptConfig(
            address: config.StartInterrupt,
            flagRegister: config.USISR,
            flagMask: USISIF,
            enableRegister: config.USICR,
            enableMask: USISIE,
            constant: true
        );
        _overflow = new InterruptConfig(
            address: config.OverflowInterrupt,
            flagRegister: config.USISR,
            flagMask: USIOIF,
            enableRegister: config.USICR,
            enableMask: USIOIE,
            constant: true
        )
        {
            // Of the USI only the start condition is a wake-up source of power-down and ADC noise reduction
            // ("only ... USI start condition interrupt ... can wake up the MCU"): the overflow wakes from idle
            WakesFromIdleOnly = true
        };

        port.AddPeripheralInput(config.ClockPin, ClockPinChanged);
        port.AddPeripheralInput(config.DataInputPin, DataPinChanged);

        _cpu.Mmio.RegisterWrite(config.USICR, DelegateWriteHookUsicr);
        _cpu.Mmio.RegisterWrite(config.USISR, DelegateWriteHookUsisr);
        _cpu.Mmio.RegisterWrite(config.USIDR, DelegateWriteHookUsidr);
        _cpu.Mmio.RegisterWrite(config.USIBR, (_, _, _, _) => true);
        _cpu.Mmio.RegisterRead(config.USISR, DelegateReadHookUsisr);

        if (timer0 != null)
        {
            timer0.OnTimerEvent += Timer0Event;
        }

        _cpu.OnPeripheralReset += ResetState;
    }

    private void ResetState()
    {
        // The port has already released every override and the registers read zero
        _clockSelect = 0;
        _latch = false;
        _startHold = false;
        _doMode = _sdaMode = _sclMode = PinOverrideMode.None;
        _port.OpenCollector &= (byte)~(_dataMask | _clockMask);
    }

    private bool DataInput => (_cpu.Mmio.Data[_pin] & _dataMask) != 0;

    private bool ClockLevel => (_cpu.Mmio.Data[_pin] & _clockMask) != 0;

    private void DataPinChanged(bool high)
    {
        if (_clock.PowerReduced || (_cpu.Mmio.Data[_config.USICR] & USIWM1) == 0 || !ClockLevel) return;
        if (!high)
        {
            _cpu.SetInterruptFlag(_start);
            OnStartCondition?.Invoke();
        }
        else
        {
            _cpu.Mmio.Data[_config.USISR] |= USIPF;
            OnStopCondition?.Invoke();
        }
    }

    private void ClockPinChanged(bool high)
    {
        if (_clock.PowerReduced) return;
        var control = _cpu.Mmio.Data[_config.USICR];
        if ((control & USIWM1) == 0)
        {
            // Three-wire and output disable modes: any USCK edge sets USISIF
            _cpu.SetInterruptFlag(_start);
        }
        else if (!high && (_cpu.Mmio.Data[_config.USISR] & USISIF) != 0)
        {
            _startHold = true;
        }

        if ((control & USICS1) != 0)
        {
            if (high == ((control & USICS0) == 0))
            {
                Shift(DataInput);
            }

            if ((_clockSelect & USICLK) == 0)
            {
                Count();
            }
        }

        UpdateOutputs();
    }

    private void Timer0Event(TimerEvent timerEvent)
    {
        if (timerEvent != TimerEvent.CompareA || _clock.PowerReduced || (_cpu.Mmio.Data[_config.USICR] & (USICS1 | USICS0)) != USICS0) return;
        Shift(DataInput);
        Count();
        UpdateOutputs();
    }

    private byte DelegateReadHookUsisr(ushort address)
    {
        var value = _cpu.Mmio.Data[address] & ~USIDC;
        if (((_cpu.Mmio.Data[_config.USIDR] & 0x80) != 0) != DataInput)
        {
            value |= USIDC;
        }

        return (byte)value;
    }

    private bool DelegateWriteHookUsisr(byte value, byte oldValue, ushort address, byte mask)
    {
        var written = value & mask;
        var status = _cpu.Mmio.Data[address];
        _cpu.Mmio.Data[address] = (byte)((status & WriteOneToClear & ~written) | (((status & ~mask) | written) & USICNT_MASK));
        if ((written & USISIF) != 0)
        {
            _startHold = false;
        }

        _cpu.ClearInterruptByFlag(_start, (byte)written);
        _cpu.ClearInterruptByFlag(_overflow, (byte)written);
        UpdateOutputs();
        return true;
    }

    private bool DelegateWriteHookUsidr(byte value, byte oldValue, ushort address, byte mask)
    {
        _cpu.Mmio.Data[address] = (byte)((oldValue & ~mask) | (value & mask));
        UpdateOutputs();
        return true;
    }

    private bool DelegateWriteHookUsicr(byte value, byte oldValue, ushort address, byte mask)
    {
        // DI is sampled before the strobe moves USCK
        var input = DataInput;
        var strobes = value & mask & (USICLK | USITC);
        var control = (byte)(((oldValue | _clockSelect) & ~mask) | (value & mask));
        _clockSelect = control & USICLK;
        control &= unchecked((byte)~(USICLK | USITC));
        _cpu.Mmio.Data[address] = control;
        _cpu.UpdateInterruptEnable(_start, control);
        _cpu.UpdateInterruptEnable(_overflow, control);
        UpdateOutputs();

        if ((strobes & USITC) != 0)
        {
            var port = _config.PORT;
            _cpu.Mmio.WriteData(port, (byte)(_cpu.Mmio.Data[port] ^ _clockMask));
        }

        var clockSource = control & (USICS1 | USICS0);
        if ((strobes & USICLK) != 0 && clockSource == 0)
        {
            Shift(input);
            Count();
            UpdateOutputs();
        }
        else if ((strobes & USITC) != 0 && (clockSource & USICS1) != 0 && _clockSelect != 0)
        {
            Count();
            UpdateOutputs();
        }

        return true;
    }

    private void Shift(bool input)
    {
        _cpu.Mmio.Data[_config.USIDR] = (byte)((_cpu.Mmio.Data[_config.USIDR] << 1) | (input ? 1 : 0));
    }

    private void Count()
    {
        var status = _cpu.Mmio.Data[_config.USISR];
        var counter = (status + 1) & USICNT_MASK;
        _cpu.Mmio.Data[_config.USISR] = (byte)((status & ~USICNT_MASK) | counter);
        if (counter == 0)
        {
            _cpu.Mmio.Data[_config.USIBR] = _cpu.Mmio.Data[_config.USIDR];
            _cpu.SetInterruptFlag(_overflow);
        }
    }

    private void UpdateOutputs()
    {
        // A pin override reaches the pin listeners, which come back here: they only mark the outputs dirty
        if (_updating)
        {
            _outputsDirty = true;
            return;
        }

        _updating = true;
        do
        {
            _outputsDirty = false;
            ApplyOutputs();
        } while (_outputsDirty);

        _updating = false;
    }

    private void ApplyOutputs()
    {
        var control = _cpu.Mmio.Data[_config.USICR];
        // The latch is transparent with an internal clock, and with an external one until the sampling edge
        if ((control & USICS1) == 0 || ClockLevel == ((control & USICS0) != 0))
        {
            _latch = (_cpu.Mmio.Data[_config.USIDR] & 0x80) != 0;
        }

        var mode = (control >> 4) & 3;
        var twoWire = mode >= 2;
        var pins = (byte)(_dataMask | _clockMask);
        _port.OpenCollector = (byte)(twoWire ? _port.OpenCollector | pins : _port.OpenCollector & ~pins);

        var dataOutput = mode == 1 ? (_latch ? PinOverrideMode.Set : PinOverrideMode.Clear) : PinOverrideMode.None;
        SetPin(_config.DataOutputPin, ref _doMode, dataOutput);
        SetPin(_config.DataInputPin, ref _sdaMode, twoWire && !_latch ? PinOverrideMode.Clear : PinOverrideMode.None);
        var hold = twoWire && (_startHold || (mode == 3 && (_cpu.Mmio.Data[_config.USISR] & USIOIF) != 0));
        SetPin(_config.ClockPin, ref _sclMode, hold ? PinOverrideMode.Clear : PinOverrideMode.None);
    }

    private void SetPin(byte pin, ref PinOverrideMode current, PinOverrideMode mode)
    {
        if (current == mode) return;
        current = mode;
        _port.TimerOverridePin(pin, mode);
    }
}

/// <summary>Registers, vectors (word addresses) and pins of a USI. <c>port</c> is the data address of the PORTx register.</summary>
public class UsiConfig(ushort usicr, ushort usisr, ushort usidr, ushort usibr, byte startInterrupt, byte overflowInterrupt,
    ushort port, byte dataInputPin, byte dataOutputPin, byte clockPin)
{
    public readonly ushort USICR = usicr;
    public readonly ushort USISR = usisr;
    public readonly ushort USIDR = usidr;
    public readonly ushort USIBR = usibr;
    public readonly byte StartInterrupt = startInterrupt;
    public readonly byte OverflowInterrupt = overflowInterrupt;
    public readonly ushort PORT = port;

    /// <summary>DI in three-wire mode, SDA in two-wire mode.</summary>
    public readonly byte DataInputPin = dataInputPin;

    /// <summary>DO, the three-wire output.</summary>
    public readonly byte DataOutputPin = dataOutputPin;

    /// <summary>USCK in three-wire mode, SCL in two-wire mode.</summary>
    public readonly byte ClockPin = clockPin;
}
