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

    /// <summary>
    /// The USI's clock, for the power reduction register (PRUSI). The start detector needs no clock and works in every sleep
    /// mode, but PRUSI shuts it down with the rest of the USI: "Writing a logic one to this bit shuts down the USI", and
    /// "The current state of the peripheral is frozen" (Power Reduction Register), so no start condition sets USISIF then.
    /// </summary>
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
    // The modes whose outputs the USI has taken from the port: DO in three-wire mode, SDA and SCL in two-wire mode
    private bool _doTaken;
    private bool _twoWireTaken;
    private bool _updating;
    private bool _outputsDirty;
    // The edge the last USIDR write landed on. A clock edge served after the write and dated up to it came in the
    // write's instruction, before the write landed or with it: the value written wins either way.
    private long _usidrWriteEdge = -1;
    // A USITC strobe is moving USCK
    private bool _strobing;
    // DI before its last change, and the cycle PINx shows that change from: it reached the pin the cycle before
    private bool _dataBefore;
    private ulong _dataChangeFrom;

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
        // The port dates a change for this kind of listener only (ListenerSyncedCycle); DI is no Tn or ICPn pin
        port.ExternalClockListeners[config.DataInputPin] += DataPinDated;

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
        _usidrWriteEdge = -1;
        _dataChangeFrom = 0;
        _latch = false;
        _startHold = false;
        _doTaken = _twoWireTaken = false;
        var all = (byte)(_dataMask | _clockMask | (1 << _config.DataOutputPin));
        _port.SetUsiPins(all, 0, 0, 0);
    }

    private bool DataInput => (_cpu.Mmio.Data[_pin] & _dataMask) != 0;

    private bool ClockLevel => (_cpu.Mmio.Data[_pin] & _clockMask) != 0;

    private void DataPinDated(bool high)
    {
        _dataBefore = !high;
        _dataChangeFrom = _port.ListenerSyncedCycle;
    }

    // Table 10-5 (ATtiny85 PB0 and PB2; ATtiny84 Tables 10-4 and 10-5 for PA6 and PA4): "DIEOE = PCINTn • PCIE + ... +
    // USISIE": in the sleep modes that clamp the inputs the USI hears its pins only while USISIE or their pin change
    // interrupt keeps them. The clamp's own edges are not a start or a stop condition: going on it would need SDA to fall
    // before SCL and coming off SCL to rise before SDA, and the datasheet gives no order, so neither is assumed.
    private bool Clamped(byte pin) => (_cpu.Mmio.Data[_config.USICR] & USISIE) == 0 && _port.SleepClamps(pin);

    private void DataPinChanged(bool high)
    {
        if (Clamped(_config.DataInputPin)) return;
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
        if (Clamped(_config.ClockPin)) return;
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

        // The data register and the counter run on the USI's clock: "In all other sleep modes, the clock is already
        // stopped" and "The current state of the peripheral is frozen" (7.3); ADC noise reduction "halts clkI/O", power-down
        // "halts all generated clocks, allowing operation of asynchronous modules only" (7.1.2, 7.1.3). Only the start
        // condition detector, above, is asynchronous ("The start condition detector is working asynchronously")
        if ((control & USICS1) != 0 && _clock.Running)
        {
            if (high == ((control & USICS0) == 0))
            {
                // An edge the chip makes itself, through PORTx or USITC, comes from another instruction than a
                // USIDR write; one from outside reaches a pin the chip does not drive
                var state = _port.GetPinState(_config.ClockPin);
                if (_strobing || state is PinState.High or PinState.Low) Shift(DataInput);
                else ShiftUnlessWritten(DataInput);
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
        ShiftUnlessWritten(DataInput);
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
        // "The current state of the peripheral is frozen and the I/O registers can not be read or written" (Power
        // Reduction Register): with PRUSI set a write changes nothing, not even the flags a one would clear
        if (_clock.PowerReduced) return true;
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
        if (_clock.PowerReduced) return true;
        _cpu.Mmio.Data[address] = (byte)((oldValue & ~mask) | (value & mask));
        _usidrWriteEdge = WriteEdge();
        UpdateOutputs();
        return true;
    }

    private bool DelegateWriteHookUsicr(byte value, byte oldValue, ushort address, byte mask)
    {
        if (_clock.PowerReduced) return true;
        // USICLK: "The value shifted into the USI Data Register is sampled the previous instruction cycle", the cycle
        // before the write's own (Cpu.Cycles, whatever instruction wrote: OUT's only cycle, SBI's second)
        var sampled = _cpu.Cycles - 1;
        var input = sampled + 1 >= _dataChangeFrom ? DataInput : _dataBefore;
        var strobes = value & mask & (USICLK | USITC);
        var control = (byte)(((oldValue | _clockSelect) & ~mask) | (value & mask));
        _clockSelect = control & USICLK;
        control &= unchecked((byte)~(USICLK | USITC));
        _cpu.Mmio.Data[address] = control;
        // USISIE is a term of the digital input enable of the USI's pins ("+ USISIE" in DIEOE)
        if (((control ^ oldValue) & USISIE) != 0) _port.RefreshInputs();
        _cpu.UpdateInterruptEnable(_start, control);
        _cpu.UpdateInterruptEnable(_overflow, control);
        UpdateOutputs();

        if ((strobes & USITC) != 0)
        {
            var port = _config.PORT;
            _strobing = true;
            _cpu.Mmio.WriteData(port, (byte)(_cpu.Mmio.Data[port] ^ _clockMask));
            _strobing = false;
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

    // "If a serial clock occurs at the same cycle the register is written, the register will contain the value
    // written and no shift is performed" (USIDR): an external edge or a compare match. A software strobe is a
    // write of USICR and cannot coincide with one of USIDR.
    private void ShiftUnlessWritten(bool input)
    {
        if ((long)_cpu.EventCycle > _usidrWriteEdge) Shift(input);
    }

    // The edge a write lands on: the end of the cycle that writes, for an instruction (OUT in its only cycle, SBI,
    // CBI, ST, STD and STS in their second: Figure 8-4). A write by the host between two instructions lands at once,
    // before any edge that comes after it, so no edge falls within it (-1). An edge from outside is dated by the
    // cycle it reaches the pin, a clock event by the cycle it was due on (Cpu.EventCycle).
    private long WriteEdge() => _cpu.InInstructionWrite ? (long)_cpu.Cycles + 1 : -1;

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
        var doMask = (byte)(1 << _config.DataOutputPin);

        // The outputs go through the port's alternate value, which it combines with the timers' outputs as the chip's
        // table says (ATtiny85 PB1: "PVOV = OC0B + OC1A + DO"; ATtiny84 PA5: DO wins in three-wire mode). In two-wire mode
        // SDA and SCL are open drain and their alternate value is the USI's own pull, SDA low when the latch is 0 and SCL
        // low while the clock is held: "the SDA line will be forced low if the output of the USI Data Register or the
        // corresponding bit in the PORTB register is zero"; and "Pull-ups on the SDA and SCL port pin are disabled in
        // Two-wire mode" (Table 15-1). The levels are set first; a change of mode is then one change of the port, which
        // drives the outputs once (Table 10-5, PB2: DDOV = (USI_SCL_HOLD + not PORTB2) • DDB2 from the write on).
        var hold = twoWire && (_startHold || (mode == 3 && (_cpu.Mmio.Data[_config.USISR] & USIOIF) != 0));
        _port.SetAlternateValue(_config.DataOutputPin, _latch);
        _port.SetAlternateValue(_config.DataInputPin, _latch);
        _port.SetAlternateValue(_config.ClockPin, !hold);
        if ((mode == 1) != _doTaken || twoWire != _twoWireTaken)
        {
            _doTaken = mode == 1;
            _twoWireTaken = twoWire;
            var value = (byte)((_doTaken ? doMask : 0) | (twoWire ? pins : 0));
            _port.SetUsiPins((byte)(doMask | pins), value, twoWire ? pins : (byte)0, twoWire ? pins : (byte)0);
        }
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
