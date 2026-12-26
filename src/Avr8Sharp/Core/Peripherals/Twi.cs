using AVR8Sharp.Core;

namespace AVR8Sharp.Core.Peripherals;

/// <summary>
/// The 2-wire Serial Interface. With TWEN set it takes SDA and SCL as open-drain pins, as the chip does ("the
/// TWI takes control over the I/O pins connected to the SCL and SDA pins"); the PORT bits still switch the
/// pull-ups. The bus is on the pins until a host takes it over, by installing an <see cref="EventHandler"/> other
/// than <see cref="NoopTwiEventHandler"/> or by calling a SimulateIncoming method (<see cref="BusOnPins"/>):
/// <list type="bullet">
/// <item>While <see cref="BusOnPins"/> is true the master drives every START, bit, repeated START and STOP on the
/// pins at the bit rate and reads the bus from them: ACK, received data, clock stretching by a slave and lost
/// arbitration. <see cref="EmulateBusTiming"/> does not apply, the pins set the pace. The slave listens to the
/// pins: a START, the address, data in both directions, a repeated START and a STOP drive the same states as
/// the SimulateIncoming calls.</item>
/// <item>Once a host has the bus, its handler answers the master's events and its SimulateIncoming calls drive
/// the slave; the slave does not listen to the pins. While something watches the port the master still drives
/// its own side of each event on the pins, with the timing of <see cref="EmulateBusTiming"/>; with nothing
/// watching it the pins stay still and an event costs one clock event.</item>
/// </list>
/// </summary>
public class TwiPeripheral
{
    // Register bits
    const int TWCR_TWINT = 0x80; // TWI Interrupt Flag
    const int TWCR_TWEA = 0x40; // TWI Enable Acknowledge Bit
    const int TWCR_TWSTA = 0x20; // TWI START Condition Bit
    const int TWCR_TWSTO = 0x10; // TWI STOP Condition Bit
    const int TWCR_TWWC = 0x08; // TWI Write Collision Flag
    const int TWCR_TWEN = 0x04; // TWI Enable Bit
    const int TWCR_TWIE = 0x01; // TWI Interrupt Enable
    const int TWSR_TWS_MASK = 0xf8; // TWI Status
    const int TWSR_TWPS1 = 0x02; // TWI Prescaler
    const int TWSR_TWPS0 = 0x01; // TWI Prescaler
    const int TWSR_TWPS_MASK = TWSR_TWPS1 | TWSR_TWPS0; // TWI Prescaler Mask
    const int TWAR_TWA_MASK = 0xfe; // TWI (Slave) Address Mask
    const int TWAR_TWGCE = 0x01; // TWI General Call Recognition Enable Bit

    const int STATUS_BUS_ERROR = 0x00;

    const int STATUS_TWI_IDLE = 0xf8;

    // Master states
    const int STATUS_START = 0x08;
    const int STATUS_REPEATED_START = 0x10;
    const int STATUS_SLAW_ACK = 0x18;
    const int STATUS_SLAW_NACK = 0x20;
    const int STATUS_DATA_SENT_ACK = 0x28;
    const int STATUS_DATA_SENT_NACK = 0x30;
    const int STATUS_DATA_LOST_ARBITRATION = 0x38;
    const int STATUS_SLAR_ACK = 0x40;
    const int STATUS_SLAR_NACK = 0x48;
    const int STATUS_DATA_RECEIVED_ACK = 0x50;

    const int STATUS_DATA_RECEIVED_NACK = 0x58;
    // Slave receive states
    const int STATUS_SLAVE_SLAW_ACK = 0x60;      // SLA+W received, ACK returned
    const int STATUS_SLAVE_ARB_LOST_SLAW_ACK = 0x68;  // Arbitration lost as master, own SLA+W received, ACK returned
    const int STATUS_SLAVE_GCALL_ACK = 0x70;     // General call received, ACK returned
    const int STATUS_SLAVE_ARB_LOST_GCALL_ACK = 0x78; // Arbitration lost as master, general call received, ACK returned
    const int STATUS_SLAVE_DATA_RX_ACK = 0x80;   // Data byte received, ACK returned
    const int STATUS_SLAVE_DATA_RX_NACK = 0x88;  // Data byte received, NACK returned
    const int STATUS_SLAVE_GCALL_DATA_RX_ACK = 0x90;  // Data byte received after a general call, ACK returned
    const int STATUS_SLAVE_GCALL_DATA_RX_NACK = 0x98; // Data byte received after a general call, NACK returned
    const int STATUS_SLAVE_STOP = 0xA0;          // STOP or repeated START received while addressed as slave (TW_SR_STOP)
    // Slave transmit states
    const int STATUS_SLAVE_SLAR_ACK = 0xA8;      // SLA+R received, ACK returned
    const int STATUS_SLAVE_ARB_LOST_SLAR_ACK = 0xB0;  // Arbitration lost as master, own SLA+R received, ACK returned
    const int STATUS_SLAVE_DATA_TX_ACK = 0xB8;   // Data byte transmitted, ACK received
    const int STATUS_SLAVE_DATA_TX_NACK = 0xC0;  // Data byte transmitted, NACK received
    const int STATUS_SLAVE_LAST_DATA_ACK = 0xC8; // Last data byte transmitted (TWEA clear), ACK received

    public static readonly TwiConfig TwiConfig = new()
    {
        TwiInterrupt = 0x30,

        TWBR = 0xb8,
        TWSR = 0xb9,
        TWAR = 0xba,
        TWDR = 0xbb,
        TWCR = 0xbc,
        TWAMR = 0xbd,

        Port = 0x28, // PORTC
        SdaPin = 4,
        SclPin = 5
    };

    /// <summary>ATmega2560 TWI: same registers as the ATmega328P; TWI is vector 39 -> word 0x4E. SCL is PD0, SDA PD1.</summary>
    public static readonly TwiConfig Mega2560TwiConfig = new()
    {
        TwiInterrupt = 0x4e,

        TWBR = 0xb8,
        TWSR = 0xb9,
        TWAR = 0xba,
        TWDR = 0xbb,
        TWCR = 0xbc,
        TWAMR = 0xbd,

        Port = 0x2b, // PORTD
        SdaPin = 1,
        SclPin = 0,
        AbortsSleepAddressMatchOnOtherWake = true,
        SclLowTwoCyclesShort = true
    };

    private readonly Cpu _cpu;
    // Bus events take their time on this clock, which the sleep modes that stop clkI/O hold
    private readonly ClockGate _clock;

    /// <summary>The TWI's clock, for the power reduction register (PRTWI).</summary>
    public ClockGate ClockGate => _clock;
    private readonly TwiConfig _config;
    /// <summary>
    /// The CPU frequency <see cref="SclFrequency"/> is computed from: the constructor's value, which a board
    /// updates when CLKPR changes the clock. The bit timing is in cycles and does not depend on it.
    /// </summary>
    public uint FrequencyHz { get; set; }

    private readonly InterruptConfig _twi;

    private bool _busy = false;

    // What an external master has addressed this device as, if anything
    private enum SlaveRole : byte { None, Receiver, GeneralCallReceiver, Transmitter }
    private SlaveRole _slaveRole;
    // An event was handed to EventHandler and its Complete call has not come yet
    private bool _awaitingCompletion;
    // The event awaited was cut short by clearing TWEN: its late Complete call is dropped
    private bool _dropNextCompletion;
    // TWSTA and TWSTO written together: a START follows the STOP
    private bool _startAfterStop;

    // Wire timing of the event being processed. The event "starts" when it is dispatched
    // to the handler; TWINT is raised no earlier than _eventStartCycle + _eventWireCycles.
    private ulong _eventStartCycle;
    private ulong _eventWireCycles;
    private Action? _deferred;
    // Clock event that applies _deferred. Finish replaces the queued one instead of adding
    // another, so a stale clock event can never touch the state of a later event.
    private Action? _completeDeferred;
    private ClockEventHandle _completeDeferredEvent;
    // Completions handed to Finish, created on first use. Finishing an event supersedes whatever
    // was deferred before, so one ack/data argument is enough.
    private Action? _applyStart, _applyStop, _applyConnect, _applyWrite, _applyRead, _applyArbitrationLost;
    private bool _completionAck;
    private bool _completionInAddress;
    // The acknowledge a master receiver returns for the byte in flight
    private bool _readAck;
    private byte _completionData;
    private int _completionStatus;
    private SlaveRole _completionRole;
    // TWCR/TWDR of the bus event _dispatchEvent names
    private byte _dispatchTwcr;
    private byte _dispatchTwdr;
    private Action? _dispatchAction;
    private ClockEventHandle _dispatchEvent;

    // Bus time of each event, in SCL periods. START and STOP are one period each (the
    // setup/hold times of the datasheet SCL timing are about half a period apiece). An
    // address or data byte is 8 bits plus the ACK/NACK bit, so 9 SCL periods.
    const int START_SCL_PERIODS = 1;
    const int STOP_SCL_PERIODS = 1;
    const int BYTE_SCL_PERIODS = 9;

    // SDA and SCL: the port, found when TWEN is first set, and whether the TWI holds the pins now
    private GpioPort? _port;
    private byte _sdaMask;
    private byte _sclMask;
    private bool _pinsTaken;
    // The pins this TWI pulls low, as last handed to the port
    private byte _driveLow;
    private bool _applying;
    private bool _applyAgain;
    // The address being shifted in began with a START seen while sleep stopped the TWI's clock
    private bool _matchAsleep;
    // Between a START and a STOP seen on the pins, and the TWI clock cycle of that START
    private bool _busBusy;
    private ulong _busStartAt;

    // What the master drives on the pins for the event in flight
    private enum Wire : byte { None, Start, RepeatedStart, Stop, Address, Write, Read }
    private Wire _wire;
    // The bus is read from the pins; otherwise the pins only show this TWI's side of a handler's event
    private bool _wireSamples;
    // The event in flight is carried by the pins alone, and its Complete call comes from them
    private bool _onPins;
    // A START waits for the STOP of another master
    private bool _startPending;
    private int _wireStage;
    private int _bit;
    private int _half;
    private int _quarter;
    private byte _out;
    private int _in;
    private bool _sendAck;
    private bool _ackIn;
    private bool _waitSclHigh;
    private bool _masterSdaLow;
    private bool _masterSclLow;
    private Action? _wireStepAction;
    private ClockEventHandle _wireEvent;
    // The TWI clock cycle the next stage is due on: stages are timed from each other, not from when they ran
    private ulong _wireDue;

    // The slave's progress through a frame on the pins
    private enum SlavePins : byte { Idle, Address, AddressAck, Receive, ReceiveAck, Transmit, TransmitAck, Ignore }
    private SlavePins _slavePins;
    private int _slaveBits;
    private int _slaveShift;
    private byte _slaveOut;
    private bool _slaveAck;
    private SlaveRole _slaveMatch;
    // The address being shifted in is the one of the master that won arbitration against this one
    private bool _wonByOther;
    private bool _slaveSdaLow;
    private bool _slaveHold;

    /// <summary>
    /// The byte-level model of the rest of the bus. Installing one other than <see cref="NoopTwiEventHandler"/>
    /// hands the bus to the host (<see cref="BusOnPins"/> becomes false); installing the NoopTwiEventHandler
    /// gives it back to the pins.
    /// </summary>
    public ITwiEventHandler EventHandler
    {
        get => _eventHandler;
        set
        {
            _eventHandler = value;
            BusOnPins = value is NoopTwiEventHandler;
        }
    }
    private ITwiEventHandler _eventHandler = null!;

    /// <summary>
    /// True while the bus is on SDA and SCL: the master drives and reads it there and the slave listens to the
    /// pins. It becomes false when a host takes the bus over, by installing an <see cref="EventHandler"/> other
    /// than <see cref="NoopTwiEventHandler"/> or by calling a SimulateIncoming method; a host can also set it.
    /// While it is false the slave ignores the pins, and the master leaves them still unless the port is watched,
    /// where it shows its own side of each event.
    /// </summary>
    public bool BusOnPins
    {
        get => _busOnPins;
        set
        {
            _busOnPins = value;
            if (value) return;
            // What the slave was doing on the pins is over: it lets go of both lines
            _slavePins = SlavePins.Idle;
            _slaveSdaLow = _slaveHold = _wonByOther = false;
            ApplyPins();
        }
    }
    private bool _busOnPins = true;

    /// <summary>
    /// When true (default), each bus event (START, address, data byte, STOP) takes its wire
    /// time at <see cref="SclFrequency"/> before TWINT is raised, as on silicon. The time is
    /// counted from the moment the event is dispatched to <see cref="EventHandler"/>, so a
    /// handler that completes late (for example from an external circuit solver) is not
    /// delayed any further once the wire time has already elapsed. Set to false to complete
    /// every event as soon as the handler reports it.
    /// </summary>
    public bool EmulateBusTiming { get; set; } = true;

    /// <summary>
    /// CPU cycles of one SCL period: CPU clock / SCL frequency = 16 + 2 * TWBR * prescaler
    /// (ATmega328P datasheet, "Bit Rate Generator Unit").
    /// </summary>
    public int SclPeriodCycles => 16 + 2 * _cpu.Mmio.Data[_config.TWBR] * Prescaler;

    public int Prescaler
    {
        get
        {
            switch (_cpu.Mmio.Data[_config.TWSR] & TWSR_TWPS_MASK)
            {
                case 0:
                    return 1;
                case 1:
                    return 4;
                case 2:
                    return 16;
                case 3:
                    return 64;
                default:
                    return 0;
            }
        }
    }

    public long SclFrequency => FrequencyHz / (16 + 2 * _cpu.Mmio.Data[_config.TWBR] * Prescaler);

    /// <summary>
    /// The status bits of TWSR, as the firmware reads them: the status while TWINT is set, 0xF8 from the write of a
    /// one to TWINT until the next status ("The TWSR only contains relevant status information when the TWI Interrupt
    /// Flag is asserted", Control Unit).
    /// </summary>
    public int Status => _cpu.Mmio.Data[_config.TWSR] & TWSR_TWS_MASK;

    // The state the TWI is in: the last status raised, kept while TWSR reads 0xF8 between states
    private int _state = STATUS_TWI_IDLE;

    /// <summary>
    /// True from the moment a status is raised until the firmware writes a one to TWINT. In that time the TWI
    /// holds SCL low and the bus cannot advance ("While the TWINT Flag is set, the SCL low period is
    /// stretched", ATmega328P datasheet, TWCR). A model of the other end of the bus waits for this to be
    /// false before it reads <see cref="ReadSlaveTransmitByte"/> or delivers its next event: the
    /// SimulateIncoming methods ignore an event that arrives earlier, since no master can clock one.
    /// </summary>
    public bool IsClockStretched => (_cpu.Mmio.Data[_config.TWCR] & (TWCR_TWINT | TWCR_TWEN)) == (TWCR_TWINT | TWCR_TWEN);

    /// <summary>
    /// The 7-bit slave address currently written in TWAR by the firmware (i.e. the
    /// address passed to <c>Wire.begin(address)</c>). TWAR resets to 0xFE, so this is 0x7F
    /// until the firmware writes it. Whether the device answers depends on TWEN and TWEA.
    /// </summary>
    public byte SlaveAddress => (byte)((_cpu.Mmio.Data[_config.TWAR] & TWAR_TWA_MASK) >> 1);

    /// <summary>
    /// Raised whenever the firmware writes to TWAR, and on reset. The argument is the new 7-bit
    /// slave address (0x7F after reset).
    /// </summary>
    public event Action<byte>? SlaveAddressChanged;

    public TwiPeripheral(Cpu cpu, TwiConfig config, uint freqHz)
    {
        _cpu = cpu;
        _clock = cpu.CreateClockGate(ClockKind.Io);
        _config = config;
        FrequencyHz = freqHz;

        EventHandler = new NoopTwiEventHandler(this);

        _twi = new InterruptConfig(
            address: _config.TwiInterrupt,
            flagRegister: _config.TWCR,
            flagMask: TWCR_TWINT,
            enableRegister: _config.TWCR,
            enableMask: TWCR_TWIE,
            // "this flag is not automatically cleared by hardware when executing the interrupt routine" (TWCR)
            constant: true
        );

        UpdateStatus(STATUS_TWI_IDLE);
        _cpu.Mmio.Data[_config.TWAR] = 0xfe;
        _cpu.Mmio.Data[_config.TWDR] = 0xff;

        cpu.OnPeripheralReset += () =>
        {
            // Cpu.Reset already dropped the pending clock events, and the port took the pins back
            _pinsTaken = false;
            _driveLow = 0;
            _busBusy = false;
            EndTransfers();
            _eventWireCycles = 0;
            // Register reset values: TWSR 0xF8, TWAR 0xFE, TWDR 0xFF
            _cpu.Mmio.Data[_config.TWSR] = STATUS_TWI_IDLE;
            _state = STATUS_TWI_IDLE;
            _cpu.Mmio.Data[_config.TWAR] = 0xfe;
            _cpu.Mmio.Data[_config.TWDR] = 0xff;
            SlaveAddressChanged?.Invoke(0x7f);
        };

        // "The current state of the peripheral is frozen and the I/O registers can not be read or written" (Power
        // Reduction Register): with PRTWI set a write changes nothing. TWBR and TWAMR have no other hook.
        cpu.Mmio.RegisterWrite(_config.TWBR, (_, _, _, _) => _clock.PowerReduced);
        cpu.Mmio.RegisterWrite(_config.TWAMR, (value, _, _, _) =>
        {
            // Bit 0 "is an unused bit ... and will always read as zero" (TWAMR)
            if (!_clock.PowerReduced) _cpu.Mmio.Data[_config.TWAMR] = (byte)(value & TWAR_TWA_MASK);
            return true;
        });
        cpu.Mmio.RegisterWrite(_config.TWAR, (value, _, _, _) =>
        {
            if (_clock.PowerReduced) return true;
            _cpu.Mmio.Data[_config.TWAR] = value;
            SlaveAddressChanged?.Invoke((byte)((value & TWAR_TWA_MASK) >> 1));
            return true;
        });

        cpu.Mmio.RegisterRead(_config.TWSR, ReadTwsr);

        // Only the prescaler bits are writable: "TWS[7:3]" are read-only (TWSR)
        cpu.Mmio.RegisterWrite(_config.TWSR, (value, oldValue, _, _) =>
        {
            if (_clock.PowerReduced) return true;
            _cpu.Mmio.Data[_config.TWSR] = (byte)((oldValue & ~TWSR_TWPS_MASK) | (value & TWSR_TWPS_MASK));
            return true;
        });

        cpu.Mmio.RegisterWrite(_config.TWDR, (value, _, _, _) =>
        {
            if (_clock.PowerReduced) return true;
            // "The TWWC bit is set when attempting to write to ... TWDR when TWINT is low" (TWCR)
            if ((_cpu.Mmio.Data[_config.TWCR] & TWCR_TWINT) == 0)
            {
                _cpu.Mmio.Data[_config.TWCR] |= TWCR_TWWC;
                return true;
            }
            _cpu.Mmio.Data[_config.TWCR] &= ~TWCR_TWWC & 0xff;
            _cpu.Mmio.Data[_config.TWDR] = value;
            return true;
        });

        cpu.Mmio.RegisterWrite(_config.TWCR, (value, _, _, _) =>
        {
            if (_clock.PowerReduced) return true;
            // TWINT is cleared by writing a one; writing zero must not drop a pending flag. TWWC is read-only, and
            // bit 1 "is a reserved bit and will always read as zero" (TWCR).
            const int kept = TWCR_TWINT | TWCR_TWWC;
            _cpu.Mmio.Data[_config.TWCR] = (byte)((value & ~(kept | 0x02)) | (_cpu.Mmio.Data[_config.TWCR] & kept));
            var clearInt = (value & TWCR_TWINT) != 0;
            if (clearInt)
            {
                // These statuses end a slave transfer. With the flag cleared the TWI is back in the not
                // addressed slave mode, where TWSR reads 0xF8 ("no relevant state information", which
                // "occurs between other states, and when the TWI is not involved in a serial transfer",
                // datasheet, Miscellaneous States), so the next START of this device is a plain START.
                // 0x38 too: "2-wire Serial Bus will be released and not addressed Slave mode entered".
                if (_state is STATUS_SLAVE_DATA_RX_NACK or STATUS_SLAVE_GCALL_DATA_RX_NACK or STATUS_SLAVE_STOP
                    or STATUS_SLAVE_DATA_TX_NACK or STATUS_SLAVE_LAST_DATA_ACK or STATUS_DATA_LOST_ARBITRATION)
                    _state = STATUS_TWI_IDLE;
                // "The TWSR only contains relevant status information when the TWI Interrupt Flag is asserted. At all
                // other times, the TWSR contains a special status code indicating that no relevant status information
                // is available" (Control Unit): 0xF8, "TWINT = 0" (Miscellaneous States)
                _cpu.Mmio.Data[_config.TWSR] = (byte)((_cpu.Mmio.Data[_config.TWSR] & ~TWSR_TWS_MASK) | STATUS_TWI_IDLE);
            }
            // "If this bit is written to zero, the TWI is switched off and all TWI transmissions are
            // terminated" (datasheet, TWEN): no transfer is left, and no status for the firmware to answer
            if ((value & TWCR_TWEN) == 0)
            {
                EndTransfers();
                // 0xF8 is "No relevant state information available; TWINT = 0" (Miscellaneous States)
                _cpu.ClearInterrupt(_twi);
                _state = STATUS_TWI_IDLE;
                _cpu.Mmio.Data[_config.TWSR] = (byte)((_cpu.Mmio.Data[_config.TWSR] & ~TWSR_TWS_MASK) | STATUS_TWI_IDLE);
            }
            _cpu.ClearInterruptByFlag(_twi, value);
            _cpu.UpdateInterruptEnable(_twi, value);
            if (_config.Port != 0) TwcrPins(value, clearInt);
            if (clearInt && (value & TWCR_TWEN) != 0 && !_busy)
            {
                var twdrValue = _cpu.Mmio.Data[_config.TWDR];
                if (_cpu.IsClockEventPending(_dispatchEvent))
                {
                    // TWCR written again before the queued event was dispatched: this one gets a
                    // closure of its own, so each keeps its TWCR/TWDR values.
                    _cpu.ScheduleClockEvent(CaptureDispatch(value, twdrValue), 0, _clock);
                    return true;
                }

                _dispatchTwcr = value;
                _dispatchTwdr = twdrValue;
                _dispatchEvent = _cpu.ScheduleClockEvent(_dispatchAction ??= () => Dispatch(_dispatchTwcr, _dispatchTwdr), 0, _clock);
                return true;
            }

            return true;
        });
    }

    // Statuses of a device that owns the bus as a master; 0x38 hands the bus back
    private static bool IsMasterStatus(int status)
        => status is >= STATUS_START and <= STATUS_DATA_RECEIVED_NACK && status != STATUS_DATA_LOST_ARBITRATION;

    private void Dispatch(byte value, byte twdrValue)
    {
        // Disabled since this event was queued
        if ((_cpu.Mmio.Data[_config.TWCR] & TWCR_TWEN) == 0)
            return;

        var master = IsMasterStatus(_state);
        if ((value & TWCR_TWSTO) != 0 && master)
        {
            // TWSTA as well: "STOP condition followed by a START condition will be transmitted"
            _startAfterStop = (value & TWCR_TWSTA) != 0;
            if (!BeginEvent(STOP_SCL_PERIODS, Wire.Stop)) EventHandler.Stop();
        }
        else if ((value & TWCR_TWSTO) != 0)
        {
            // Slave mode or bus error: "This will not generate a STOP condition, but the TWI returns to a
            // well-defined unaddressed Slave mode and releases the SCL and SDA lines to a high impedance state"
            // (TWCR, TWSTO): on the pins it lets go and ignores the bus until the next START
            _slaveRole = SlaveRole.None;
            if (_slavePins != SlavePins.Idle) _slavePins = SlavePins.Ignore;
            _slaveSdaLow = _slaveHold = _wonByOther = false;
            ApplyPins();
            _cpu.Mmio.Data[_config.TWCR] &= ~TWCR_TWSTO & 0xff;
            UpdateStatus(STATUS_TWI_IDLE);
        }
        else if ((value & TWCR_TWSTA) != 0)
        {
            if (!BeginEvent(START_SCL_PERIODS, master ? Wire.RepeatedStart : Wire.Start)) EventHandler.Start(master);
        }
        else if (_state == STATUS_START || _state == STATUS_REPEATED_START)
        {
            if (!BeginEvent(BYTE_SCL_PERIODS, Wire.Address, twdrValue)) EventHandler.ConnectToSlave((byte)(twdrValue >> 1), (twdrValue & 0x1) == 0);
        }
        else if (_state is STATUS_SLAW_ACK or STATUS_SLAW_NACK or STATUS_DATA_SENT_ACK or STATUS_DATA_SENT_NACK)
        {
            if (!BeginEvent(BYTE_SCL_PERIODS, Wire.Write, twdrValue)) EventHandler.WriteByte(twdrValue);
        }
        else if (_state == STATUS_SLAR_ACK || _state == STATUS_DATA_RECEIVED_ACK)
        {
            var ack = (value & TWCR_TWEA) != 0;
            _readAck = ack;
            if (!BeginEvent(BYTE_SCL_PERIODS, Wire.Read, 0xff, ack)) EventHandler.ReadByte(ack);
        }
    }

    private Action CaptureDispatch(byte value, byte twdrValue) => () => Dispatch(value, twdrValue);

    // True when the pins carry the event alone and EventHandler is not called
    private bool BeginEvent(int sclPeriods, Wire wire, byte data = 0, bool ack = false)
    {
        _busy = true;
        _awaitingCompletion = true;
        _eventStartCycle = ClockNow;
        var onPins = _pinsTaken && BusOnPins;
        _onPins = onPins;
        // On the pins the Complete call comes when the last edge is done: no wire time to add
        _eventWireCycles = EmulateBusTiming && !onPins ? (ulong)sclPeriods * (ulong)SclPeriodCycles : 0;
        if (onPins || (_pinsTaken && EmulateBusTiming && _port!.HasListeners))
        {
            WireBegin(wire, data, ack, onPins);
        }
        else if (_wire != Wire.None || _masterSdaLow || _masterSclLow)
        {
            // The pins stopped showing the bus in the middle of a transaction: the master lets go of them
            _cpu.CancelClockEvent(_wireEvent);
            _wire = Wire.None;
            _waitSclHigh = false;
            _masterSdaLow = _masterSclLow = false;
            ApplyPins();
        }
        return onPins;
    }

    /// <summary>
    /// Runs <paramref name="apply"/> now if the wire time of the current event has elapsed
    /// (or the bus is not busy with a dispatched event), otherwise at the end of the wire time.
    /// </summary>
    private void Finish(Action apply)
    {
        // By the cycle the Complete call is made in (a clock event's own cycle, not the one it is served in)
        var due = _eventStartCycle + _eventWireCycles;
        if (!_busy || due <= ClockNow)
        {
            _deferred = null;
            _busy = false;
            apply();
            return;
        }

        _deferred = apply;
        _cpu.CancelClockEvent(_completeDeferredEvent);
        _completeDeferredEvent = At(_completeDeferred ??= () =>
        {
            if (_deferred == null) return;
            var action = _deferred;
            _deferred = null;
            _busy = false;
            action();
        }, due);
    }

    // Ends every transfer, as clearing TWEN does: nothing in flight or queued is applied later
    private void EndTransfers()
    {
        // An event on the pins is cancelled with its edges: no late Complete call to drop
        if (_onPins) _awaitingCompletion = false;
        _onPins = false;
        _cpu.CancelClockEvent(_wireEvent);
        _wire = Wire.None;
        _waitSclHigh = _startPending = false;
        _masterSdaLow = _masterSclLow = false;
        _slavePins = SlavePins.Idle;
        _slaveSdaLow = _slaveHold = _wonByOther = false;
        ApplyPins();
        _dropNextCompletion |= _awaitingCompletion;
        _awaitingCompletion = false;
        _busy = false;
        _deferred = null;
        _startAfterStop = false;
        _slaveRole = SlaveRole.None;
        _cpu.CancelClockEvent(_completeDeferredEvent);
        _cpu.CancelClockEvent(_dispatchEvent);
    }

    // False for the late Complete call of an event that clearing TWEN or a bus error cut short
    private bool TakeCompletion()
    {
        if (_dropNextCompletion)
        {
            _dropNextCompletion = false;
            return false;
        }
        _awaitingCompletion = false;
        return true;
    }

    public void CompleteStart()
    {
        if (!TakeCompletion()) return;
        Finish(_applyStart ??= () => UpdateStatus(IsMasterStatus(_state) ? STATUS_REPEATED_START : STATUS_START));
    }

    public void CompleteStop()
    {
        if (!TakeCompletion()) return;
        Finish(_applyStop ??= () =>
        {
            // "TWINT is not set after a STOP condition has been sent", and TWSTO "is cleared automatically"
            _cpu.Mmio.Data[_config.TWCR] &= ~TWCR_TWSTO & 0xff;
            UpdateStatus(STATUS_TWI_IDLE);
            if (!_startAfterStop) return;
            _startAfterStop = false;
            if (!BeginEvent(START_SCL_PERIODS, Wire.Start)) EventHandler.Start(false);
        });
    }

    /// <summary>
    /// Preloads TWDR with the address byte so that <see cref="CompleteConnect"/> can
    /// determine whether the transaction is Master Transmitter (R/W = 0) or Master
    /// Receiver (R/W = 1). In a real firmware flow the firmware writes this before
    /// triggering TWCR; call this from direct bridge code paths that bypass firmware.
    /// </summary>
    public void SetTwdr(byte value) => _cpu.Mmio.Data[_config.TWDR] = value;

    public void CompleteConnect(bool ack)
    {
        if (!TakeCompletion()) return;
        _completionAck = ack;
        Finish(_applyConnect ??= () =>
        {
            if ((_cpu.Mmio.Data[_config.TWDR] & 0x1) != 0)
            {
                UpdateStatus(_completionAck ? STATUS_SLAR_ACK : STATUS_SLAR_NACK);
            }
            else
            {
                UpdateStatus(_completionAck ? STATUS_SLAW_ACK : STATUS_SLAW_NACK);
            }
        });
    }

    public void CompleteWrite(bool ack)
    {
        if (!TakeCompletion()) return;
        _completionAck = ack;
        Finish(_applyWrite ??= () => UpdateStatus(_completionAck ? STATUS_DATA_SENT_ACK : STATUS_DATA_SENT_NACK));
    }

    public void CompleteRead(byte data)
    {
        if (!TakeCompletion()) return;
        _completionData = data;
        Finish(_applyRead ??= () =>
        {
            // 0x50 "Data byte has been received; ACK has been returned", 0x58 "NOT ACK has been returned": the status
            // tells what went on the bus, the ACK of the TWEA written with TWINT, whatever TWEA holds by now
            _cpu.Mmio.Data[_config.TWDR] = _completionData;
            UpdateStatus(_readAck ? STATUS_DATA_RECEIVED_ACK : STATUS_DATA_RECEIVED_NACK);
        });
    }

    /// <summary>
    /// Completes the address, data byte or acknowledge bit in flight with a lost arbitration: another
    /// master won the bus. Raises 0x38, after which the TWI is a slave that is not addressed (datasheet,
    /// status codes for Master Transmitter and Master Receiver mode). Call it from the
    /// <see cref="ITwiEventHandler"/> method instead of the matching Complete call.
    /// </summary>
    public void CompleteArbitrationLost() => CompleteArbitrationLost(0, false, addressedByWinner: false);

    /// <summary>
    /// Completes the address in flight with a lost arbitration, where <paramref name="address"/> and
    /// <paramref name="isWrite"/> are what the winning master sent. If that addresses this device as
    /// <see cref="SimulateIncomingAddress"/> would accept it, the TWI raises 0x68 (own SLA+W), 0x78
    /// (general call) or 0xB0 (own SLA+R) and continues as an addressed slave; otherwise 0x38.
    /// </summary>
    /// <returns>True when the device was addressed and acknowledged.</returns>
    public bool CompleteArbitrationLost(byte address, bool isWrite)
        => CompleteArbitrationLost(address, isWrite, addressedByWinner: true);

    private bool CompleteArbitrationLost(byte address, bool isWrite, bool addressedByWinner)
    {
        if (!TakeCompletion()) return false;
        // Only an address byte in flight (sent from 0x08 or 0x10) can lose to an address for this device
        var inAddress = addressedByWinner && _state is STATUS_START or STATUS_REPEATED_START;
        var role = inAddress ? MatchAddress(address, isWrite) : SlaveRole.None;
        _completionRole = role;
        _completionInAddress = inAddress;
        _completionData = (byte)((address << 1) | (isWrite ? 0 : 1));
        _completionStatus = role switch
        {
            SlaveRole.Receiver => STATUS_SLAVE_ARB_LOST_SLAW_ACK,
            SlaveRole.GeneralCallReceiver => STATUS_SLAVE_ARB_LOST_GCALL_ACK,
            SlaveRole.Transmitter => STATUS_SLAVE_ARB_LOST_SLAR_ACK,
            _ => STATUS_DATA_LOST_ARBITRATION
        };
        Finish(_applyArbitrationLost ??= () =>
        {
            _slaveRole = _completionRole;
            // "TWDR always contains the last byte present on the bus" (TWDR): the winner's address, whoever it calls
            if (_completionInAddress) _cpu.Mmio.Data[_config.TWDR] = _completionData;
            UpdateStatus(_completionStatus);
        });
        return role != SlaveRole.None;
    }

    /// <summary>
    /// Simulate a bus error: a START or STOP condition at an illegal position in the frame. Whatever the TWI
    /// was doing ends, TWSR reads 0x00 and TWINT is set. The firmware recovers by writing TWSTO and TWINT,
    /// which returns the TWI to the not addressed slave mode with no STOP sent on the bus (datasheet,
    /// Miscellaneous States). Ignored while TWEN is clear.
    /// </summary>
    public void SimulateBusError()
    {
        if ((_cpu.Mmio.Data[_config.TWCR] & TWCR_TWEN) == 0)
            return;
        EndTransfers();
        UpdateStatus(STATUS_BUS_ERROR);
    }

    /// <summary>
    /// Simulate an external I2C master addressing this device.
    /// Returns true when the device acknowledges: the TWI is enabled, TWEA is set, and the address matches
    /// TWAR (respecting the TWAMR mask) or is a general call the device accepts. On match, TWSR is set to
    /// 0x60 (write), 0x70 (general call) or 0xA8 (read) and TWINT is raised.
    /// An address for a device that is still addressed is a repeated START: it ends the transfer as
    /// <see cref="SimulateIncomingStop"/> does and returns false, because the address itself cannot be
    /// clocked until the firmware has handled that. Send it again once <see cref="IsClockStretched"/> is
    /// false.
    /// </summary>
    public bool SimulateIncomingAddress (byte address, bool isWrite)
    {
        BusOnPins = false;
        // The address watch works in every sleep mode, but not with the TWI switched off in PRR
        if (IsClockStretched || _clock.PowerReduced)
            return false;
        if (_slaveRole != SlaveRole.None)
        {
            SimulateIncomingStop ();
            return false;
        }

        var role = MatchAddress (address, isWrite);
        if (role == SlaveRole.None)
        {
            OtherDevicesAddress ((byte)((address << 1) | (isWrite ? 0 : 1)));
            return false;
        }

        Addressed (role, (byte)((address << 1) | (isWrite ? 0 : 1)));
        return true;
    }

    // "TWDR always contains the last byte present on the bus" (TWDR), and the Address Match unit "checks if received
    // address bytes match" (Address Match Unit): an enabled TWI that follows the bus (TWEA set; with it clear "the device
    // can be virtually disconnected") shifts every address byte into TWDR, its own or not, but not while TWINT is set
    // ("The data in TWDR remains stable as long as TWINT is set"). The data bytes of a transfer between other devices are
    // not taken: TWDR holds "the address or data bytes to be transmitted, or the address or data bytes received" (Bus
    // Interface Unit), and a device that is not addressed neither transmits nor receives them.
    private void OtherDevicesAddress (byte addressByte)
    {
        const int following = TWCR_TWEN | TWCR_TWEA;
        if ((_cpu.Mmio.Data[_config.TWCR] & (following | TWCR_TWINT)) == following)
            _cpu.Mmio.Data[_config.TWDR] = addressByte;
    }

    // The address was acknowledged: the TWI enters the role it gives
    private void Addressed (SlaveRole role, byte addressByte)
    {
        _slaveRole = role;
        // "TWDR always contains the last byte present on the bus" (TWDR): the SLA+R/W or general call just received.
        // The exception, "after a wake up from a sleep mode by the TWI interrupt ... the contents of TWDR is undefined",
        // gives nothing to model: the address is left there too.
        _cpu.Mmio.Data[_config.TWDR] = addressByte;
        UpdateStatus (role == SlaveRole.GeneralCallReceiver ? STATUS_SLAVE_GCALL_ACK
                    : role == SlaveRole.Receiver            ? STATUS_SLAVE_SLAW_ACK
                                                            : STATUS_SLAVE_SLAR_ACK);
    }

    // The role an address gives this device, or None when it does not acknowledge it
    private SlaveRole MatchAddress (byte address, bool isWrite)
    {
        // "By writing the TWEA bit to zero, the device can be virtually disconnected from the 2-wire Serial
        // Bus temporarily" (datasheet, TWCR): without TWEA, as without TWEN, no address is acknowledged.
        const int listening = TWCR_TWEN | TWCR_TWEA;
        if ((_cpu.Mmio.Data[_config.TWCR] & listening) != listening)
            return SlaveRole.None;

        var ownAddress = (_cpu.Mmio.Data[_config.TWAR] & TWAR_TWA_MASK) >> 1;
        var mask = (_cpu.Mmio.Data[_config.TWAMR] & TWAR_TWA_MASK) >> 1;

        // "If the TWI General Call Recognition Enable (TWGCE) bit in the TWAR is written to one, all incoming address bits
        // will also be compared against the General Call address" (Address Match Unit): 0000 000 with the write bit and
        // TWGCE set is a general call, 0x70, also where the masked own address matches it as well (a choice: both
        // comparators match, and the status the general call has of its own, "General call address has been received",
        // says what came). With the read bit it is answered too: "addressed by its own slave address (or the general
        // call address if enabled) followed by the data direction bit. If the direction bit is "1" (read), the TWI will
        // operate in ST mode" (Slave Transmitter Mode), and "transmitting the general call address followed by a Read bit
        // is meaningless, as this would cause contention if several slaves started transmitting different data" (Address
        // Packet Format) is slaves answering it. Two statements outweigh Table 22-5 having no row of its own for it: the
        // status is the one it has for an SLA+R received, 0xA8 (0xB0 after a lost arbitration).
        if (address == 0 && (_cpu.Mmio.Data[_config.TWAR] & TWAR_TWGCE) != 0)
            return isWrite ? SlaveRole.GeneralCallReceiver : SlaveRole.Transmitter;
        // The own address, bit by bit: "If the mask bit is set to one then the address match logic ignores the compare
        // between the incoming address bit and the corresponding bit in TWAR" (TWAMR), address 0 included
        if (((address ^ ownAddress) & ~mask) != 0)
            return SlaveRole.None;
        return isWrite ? SlaveRole.Receiver : SlaveRole.Transmitter;
    }

    /// <summary>
    /// Simulate a data byte delivered by the external master while this device is addressed as a slave
    /// receiver. Stores the byte in TWDR, sets TWSR per TWEA to 0x80 (ACK) or 0x88 (NACK), or to 0x90 or 0x98
    /// after a general call, and raises TWINT. After a NACK the device is no longer addressed.
    /// </summary>
    /// <returns>True when the device acknowledges the byte; false on a NACK, and when it is not addressed as
    /// a receiver, still holds SCL (<see cref="IsClockStretched"/>) or has its clock stopped (the bits of a data byte
    /// need clkI/O, which a sleep mode deeper than idle and PRTWI stop; only the address match runs without it), in
    /// which cases nothing changes.</returns>
    public bool SimulateIncomingData (byte data)
    {
        BusOnPins = false;
        if (IsClockStretched || !_clock.Running || _slaveRole is not (SlaveRole.Receiver or SlaveRole.GeneralCallReceiver))
            return false;

        var ack = (_cpu.Mmio.Data[_config.TWCR] & TWCR_TWEA) != 0;
        ReceiveData (data, ack);
        return ack;
    }

    // A data byte for the addressed receiver, acknowledged or not as TWEA said when the ACK bit was driven
    private void ReceiveData (byte data, bool ack)
    {
        _cpu.Mmio.Data[_config.TWDR] = data;
        var status = _slaveRole == SlaveRole.GeneralCallReceiver
            ? (ack ? STATUS_SLAVE_GCALL_DATA_RX_ACK : STATUS_SLAVE_GCALL_DATA_RX_NACK)
            : (ack ? STATUS_SLAVE_DATA_RX_ACK : STATUS_SLAVE_DATA_RX_NACK);
        if (!ack) _slaveRole = SlaveRole.None;
        UpdateStatus (status);
    }

    /// <summary>
    /// Simulate a STOP (or repeated START) condition from the external master. While this device is
    /// addressed as a slave receiver it sets TWSR to 0xA0 (TW_SR_STOP) and raises TWINT: the status on which
    /// the Arduino Wire library calls the user's onReceive. A slave transmitter leaves the addressed state
    /// on the master's NACK, before the STOP, so for it, as for a device that is not addressed, the
    /// condition raises nothing (datasheet, status codes for Slave Receiver and Slave Transmitter mode).
    /// Ignored while the device holds SCL (<see cref="IsClockStretched"/>).
    /// </summary>
    public void SimulateIncomingStop ()
    {
        BusOnPins = false;
        if (!IsClockStretched && !_clock.PowerReduced)
            BusStop ();
    }

    // A STOP or repeated START: 0xA0 for an addressed receiver, and nobody is addressed any more
    private void BusStop ()
    {
        var wasReceiver = _slaveRole is SlaveRole.Receiver or SlaveRole.GeneralCallReceiver;
        _slaveRole = SlaveRole.None;
        if (wasReceiver) UpdateStatus (STATUS_SLAVE_STOP);
    }

    /// <summary>
    /// The byte this device transmits as a slave: what the firmware loaded in TWDR. Read it once
    /// <see cref="IsClockStretched"/> is false, then answer with <see cref="SimulateIncomingAck"/>.
    /// A device that is not addressed as a slave transmitter leaves SDA released, so the master reads 0xFF.
    /// </summary>
    public byte ReadSlaveTransmitByte ()
        => _slaveRole == SlaveRole.Transmitter ? _cpu.Mmio.Data[_config.TWDR] : (byte)0xff;

    /// <summary>
    /// Simulate the acknowledge bit the external master returns after the byte this slave transmitted.
    /// ACK asks for another byte and sets TWSR to 0xB8. NACK ends the transfer with 0xC0. ACK after a byte
    /// the firmware sent with TWEA clear, its last one, gives 0xC8. After 0xC0 and 0xC8 the device is no
    /// longer addressed, and a master that keeps reading gets 0xFF (datasheet, status codes for Slave
    /// Transmitter mode). Does nothing unless the device is addressed as a slave transmitter, has
    /// released SCL (<see cref="IsClockStretched"/>) and has its clock running (a sleep mode deeper than idle and PRTWI
    /// stop it, and the bits of a data byte need it).
    /// </summary>
    public void SimulateIncomingAck (bool ack)
    {
        BusOnPins = false;
        if (!IsClockStretched && _clock.Running && _slaveRole == SlaveRole.Transmitter)
            TransmitAcked (ack);
    }

    private void TransmitAcked (bool ack)
    {
        // TWEA as the firmware left it when it released this byte: clear announces the last byte
        var moreToSend = (_cpu.Mmio.Data[_config.TWCR] & TWCR_TWEA) != 0;
        if (ack && moreToSend)
        {
            UpdateStatus (STATUS_SLAVE_DATA_TX_ACK);
            return;
        }

        _slaveRole = SlaveRole.None;
        UpdateStatus (ack ? STATUS_SLAVE_LAST_DATA_ACK : STATUS_SLAVE_DATA_TX_NACK);
    }

    // ── SDA and SCL ──────────────────────────────────────────────────────────

    private bool SdaLevel => _port!.ReadPin(_config.SdaPin);
    private bool SclLevel => _port!.ReadPin(_config.SclPin);

    // "While the TWINT Flag is set, the SCL low period is stretched" (TWCR); "As long as the TWINT Flag is set, the SCL
    // line is held low" (Control Unit): for the statuses of an addressed slave, and for 0x38 and 0x00, where the bus
    // "will be released" only once TWINT is written (Table 22-2; Table 22-6, with TWSTO). A master holds SCL low itself.
    private bool SlaveHoldsScl => IsClockStretched
        && _state is >= STATUS_SLAVE_SLAW_ACK and <= STATUS_SLAVE_LAST_DATA_ACK or STATUS_DATA_LOST_ARBITRATION or STATUS_BUS_ERROR;

    private void TwcrPins(byte value, bool clearInt)
    {
        // "TWSTA must be cleared by software when the START condition has been transmitted": written zero
        // before that, the START that waits for the bus is withdrawn
        if ((value & TWCR_TWSTA) == 0) _startPending = false;
        var enable = (value & TWCR_TWEN) != 0;
        if (enable != _pinsTaken)
        {
            if (_port == null)
            {
                _port = _cpu.GpioByPort.GetValueOrDefault(_config.Port);
                if (_port == null) return;
                _sdaMask = (byte)(1 << _config.SdaPin);
                _sclMask = (byte)(1 << _config.SclPin);
                _port.AddPeripheralInput(_config.SdaPin, SdaChanged);
                _port.AddPeripheralInput(_config.SclPin, SclChanged);
            }
            // Overriding signals of the SCL and SDA pins: the direction follows what the TWI pulls low, the
            // output value is 0 and the PORT bit still selects the pull-up (PUOE, DDOE, PVOE = TWEN; PVOV = 0)
            var pins = (byte)(_sdaMask | _sclMask);
            _driveLow = 0;
            _busBusy = false;
            _port.SetAlternateValue(_config.SdaPin, false);
            _port.SetAlternateValue(_config.SclPin, false);
            // Listening only while the TWI holds them: the levels the pins take now are no START or STOP
            _pinsTaken = false;
            _port.OverridePins(pins, enable ? pins : (byte)0, 0, enable ? pins : (byte)0);
            _pinsTaken = enable;
        }

        if (!clearInt || !_pinsTaken) return;
        // Writing TWINT ends the stretch; a slave transmitter puts the first bit of TWDR on SDA before SCL rises
        _slaveHold = false;
        if (_slavePins == SlavePins.Transmit && _slaveBits == 0 && _slaveRole == SlaveRole.Transmitter
            && ((value & TWCR_TWSTO) == 0 || IsMasterStatus(_state)))
        {
            _slaveOut = _cpu.Mmio.Data[_config.TWDR];
            _slaveSdaLow = (_slaveOut & 0x80) == 0;
        }
        ApplyPins();
    }

    private void ApplyPins()
    {
        if (!_pinsTaken) return;
        // Driving a pin calls the pin listeners, which come back here: they only ask for another pass
        if (_applying)
        {
            _applyAgain = true;
            return;
        }

        _applying = true;
        do
        {
            _applyAgain = false;
            var low = (byte)((_masterSdaLow || _slaveSdaLow ? _sdaMask : 0) | (_masterSclLow || _slaveHold ? _sclMask : 0));
            if (low == _driveLow) continue;
            var pins = (byte)(_sdaMask | _sclMask);
            // Outside a START or STOP, SDA moves only while SCL is low: SCL is let go after SDA has moved
            var first = (byte)((low & _sdaMask) | ((low | _driveLow) & _sclMask));
            if (first != _driveLow)
            {
                _driveLow = first;
                _port!.OverridePins(pins, pins, first, pins);
                if (_applyAgain) continue;
            }
            if (low == _driveLow) continue;
            _driveLow = low;
            _port!.OverridePins(pins, pins, low, pins);
        } while (_applyAgain);
        _applying = false;
    }

    // BusTimes: the times Table 29-14 (ATmega2560 Table 31-7) gives as minimums, "requirements for devices connected to the
    // 2-wire Serial Bus" which the TWI "meets or exceeds", are made of whole half periods of SCL, the unit the bit rate
    // generator works in: the smallest number that meets the minimum at every bit rate the table covers. A half period
    // lasts 1 / (2 fSCL) at any CPU clock, so the worst corners are 100 kHz and 400 kHz: 5 us and 1.25 us.
    //   tSU;STO 4.0 us (<= 100 kHz), 0.6 us (> 100 kHz): one half period
    //   tSU;STA 4.7 us, 0.6 us: one half period
    //   tHD;STA 4.0 us, 0.6 us: one half period (after a START and after a repeated START)
    //   tBUF 4.7 us, 1.3 us: two half periods (one is 1.25 us at 400 kHz)
    private ulong _lastStopAt;
    private bool _stopSeen;

    // ATmega2560 Table 31-7, notes 6 and 7: "The actual low period generated by the ATmega640/1280/1281/2560/2561 2-wire
    // Serial Interface is (1/fSCL - 2/fCK), thus fCK must be greater than 6MHz for the low time requirement to be strictly
    // met at fSCL = 100kHz" and "... will not be strictly met for fSCL > 308kHz when fCK = 8MHz". Both consequences come
    // out of a low period of half the SCL period less two CPU cycles (at 100 kHz, 5 us - 2/fCK >= 4.7 us needs fCK above
    // 6.67 MHz; at 8 MHz, TWBR 5 gives 307.7 kHz and a low period of 11 cycles, 1.375 us, TWBR 4 333 kHz and 10 cycles,
    // 1.25 us), the period staying the bit rate formula's, so the high period is two cycles longer. Chapter 24 does not
    // say which edge moves: here SCL is released two cycles early and pulled low a period after it fell. The ATmega328P's
    // table has no such notes, and its low and high periods are half the period each.
    private int LowShort => _config.SclLowTwoCyclesShort ? 2 : 0;

    // From SDA set up, DataHold cycles after SCL falls, to the release of SCL
    private int LowRest => Math.Max(0, _half - DataHold - LowShort);

    // tHD;DAT, the data hold time: Table 29-14 (ATmega2560 Table 31-7) gives 0 to 3.45 us for fSCL <= 100 kHz and 0 to 0.9 us
    // above, which the interface "meets or exceeds" at every bit rate, so the time is a number of CPU cycles after SCL falls,
    // not a fraction of the period. It has to meet the maximum at the slowest clock each range allows (fCK > max(16 fSCL,
    // 250 kHz)): just above 250 kHz one cycle is 4 us, over 3.45 us, and just above 1.6 MHz two cycles are 1.25 us, over
    // 0.9 us. Only no delay meets both, so the master moves SDA on the cycle SCL falls, after it, as the slave does on the
    // pins; the set-up time is then the whole low period. A choice inside the bound, by that rule.
    private const int DataHold = 0;

    // Timing of the master, from the bit rate generator: an SCL period of 16 + 2 * TWBR * prescaler cycles,
    // low for one half and high for the other. SDA changes DataHold cycles into the low half, where the data
    // is not sampled ("The level of the data line must be stable when the clock line is high", datasheet,
    // 2-wire Serial Interface Bus Definition). The SCL high half is counted from the moment SCL reads high, so
    // a slave that holds it low stretches the period ("slaves may prolong the SCL low period", Bit Rate
    // Generator Unit). START: SDA falls, SCL follows half a period later and TWINT a period after the START.
    // Repeated START and STOP take one period from SCL low, and a byte nine, as the event path's wire time.
    private void WireBegin(Wire wire, byte data, bool ack, bool sample)
    {
        _cpu.CancelClockEvent(_wireEvent);
        _wireSamples = sample;
        _out = data;
        _sendAck = ack;
        _in = 0;
        _ackIn = false;
        _bit = 0;
        _waitSclHigh = false;
        var period = SclPeriodCycles;
        _half = period / 2;
        _quarter = period / 4;
        _wireDue = ClockNow;
        _wire = wire;
        switch (wire)
        {
            case Wire.Start:
                // "if the bus is not free, the TWI waits until a STOP condition is detected" (TWCR, TWSTA). A START
                // on this very cycle is another master that initiated "a transmission at the same time" (Multi-master
                // Bus Systems): both go on and arbitration sorts them out
                if (sample && _busBusy && _busStartAt != ClockNow)
                {
                    // Nothing in flight meanwhile: the slave keeps answering, and a TWCR write may withdraw it
                    _wire = Wire.None;
                    _startPending = true;
                    _busy = _awaitingCompletion = _onPins = false;
                    return;
                }
                // tBUF, the bus free time between a STOP and a START: two half periods from the last STOP on the bus
                var free = _stopSeen ? _lastStopAt + (ulong)(2 * _half) : 0UL;
                if (sample && free > _wireDue)
                {
                    ScheduleWire(9, (int)(free - _wireDue));
                    break;
                }
                StartCondition();
                break;
            case Wire.RepeatedStart:
                ScheduleWire(20, DataHold);
                break;
            case Wire.Stop:
                ScheduleWire(30, DataHold);
                break;
            default:
                ScheduleWire(0, DataHold);
                break;
        }
    }

    private void StartCondition()
    {
        _wire = Wire.Start;
        _wireDue = ClockNow;
        _masterSdaLow = true;
        ApplyPins();
        ScheduleWire(10, _half);
    }

    private void ScheduleWire(int stage, int cycles)
    {
        _wireStage = stage;
        _wireDue += (ulong)cycles;
        _wireEvent = At(_wireStepAction ??= WireStep, _wireDue);
    }

    // The TWI clock's count on the cycle the event or edge being handled happened, which Cycles may have passed
    private ulong ClockNow
    {
        get
        {
            // Cpu.EventCycle is the cycle of the clock event being served, which Cycles may have passed, or the landing of an
            // instruction's register write, one cycle after Cycles: signed, so that the landing is not taken for lateness
            var shift = (long)_cpu.EventCycle - (long)_cpu.Cycles;
            var now = (long)_clock.Cycles + shift;
            return _clock.Running && now >= 0 ? (ulong)now : _clock.Cycles;
        }
    }

    // A clock event on the cycle of the TWI's clock it is due on. A callback served after the instruction that was running
    // when it fell due may find that cycle passed for the next event it schedules: that one is then served with the others
    // due, at once, with Cpu.EventCycle its own cycle, so what the TWI does does not follow the instructions.
    private ClockEventHandle At(Action action, ulong due)
    {
        var now = _clock.Cycles;
        if (due > now || !_clock.Running) return _cpu.ScheduleClockEvent(action, due > now ? (int)(due - now) : 1, _clock);
        return _cpu.ScheduleClockEventAt(action, _cpu.Cycles - (now - due));
    }

    private void WireStep()
    {
        switch (_wireStage)
        {
            case 0:
                // Bit 8 is the acknowledge: the receiver drives it, the master only for its own ACK when it reads
                _masterSdaLow = _bit < 8
                    ? _wire != Wire.Read && (_out & (0x80 >> _bit)) == 0
                    : _wire == Wire.Read && _sendAck;
                ApplyPins();
                ScheduleWire(1, LowRest);
                break;
            case 1:
                ReleaseScl();
                break;
            case 3:
                // SCL rose while the clock was stopped: it may have fallen again since
                if (SclLevel) MasterRise();
                else _waitSclHigh = true;
                break;
            case 2:
                _masterSclLow = true;
                ApplyPins();
                if (++_bit < 9) ScheduleWire(0, DataHold);
                else WireEnd();
                break;
            case 9:
                // The bus free time is over: unless another master has started meanwhile, the START goes out
                if (_busBusy)
                {
                    _wire = Wire.None;
                    _startPending = true;
                    _busy = _awaitingCompletion = _onPins = false;
                    break;
                }
                StartCondition();
                break;
            case 10:
                _masterSclLow = true;
                ApplyPins();
                ScheduleWire(11, _half);
                break;
            case 11:
                WireEnd();
                break;
            case 20:
            case 32:
                // SDA released: high for the repeated START to fall from, or the STOP itself
                _masterSdaLow = false;
                ApplyPins();
                ScheduleWire(_wireStage == 20 ? 1 : 33, _wireStage == 20 ? LowRest : _half - _quarter);
                break;
            case 22:
                // tHD;STA after a repeated START, as after a START: one half period before SCL falls
                _masterSdaLow = true;
                ApplyPins();
                ScheduleWire(23, _half);
                break;
            case 23:
                _masterSclLow = true;
                ApplyPins();
                WireEnd();
                break;
            case 30:
                _masterSdaLow = true;
                ApplyPins();
                ScheduleWire(1, LowRest);
                break;
            case 33:
                WireEnd();
                break;
        }
    }

    private void ReleaseScl()
    {
        _masterSclLow = false;
        if (!_wireSamples)
        {
            ApplyPins();
            MasterRise();
            return;
        }
        // SCL rises when every device has let go of it: SclChanged goes on from there
        _waitSclHigh = true;
        ApplyPins();
        if (!_waitSclHigh || !SclLevel) return;
        _waitSclHigh = false;
        MasterRise();
    }

    private void MasterRise()
    {
        if (_wireSamples && _wire is Wire.Address or Wire.Write or Wire.Read)
        {
            var sda = SdaLevel;
            if (_bit < 8)
            {
                // "The masters trying to output a '1' on SDA while another Master outputs a zero will lose the arbitration"
                if (_wire != Wire.Read && (_out & (0x80 >> _bit)) != 0 && !sda)
                {
                    LoseArbitration();
                    return;
                }
                _in = (_in << 1) | (sda ? 1 : 0);
            }
            else if (_wire == Wire.Read)
            {
                // 0x38 in Master Receiver mode: "Arbitration lost in SLA+R or NOT ACK bit"
                if (!_sendAck && !sda)
                {
                    LoseArbitration();
                    return;
                }
            }
            else
            {
                _ackIn = !sda;
            }
        }

        switch (_wire)
        {
            case Wire.RepeatedStart:
                // tSU;STA, the set-up time for a repeated START: one half period of SCL (see BusTimes)
                ScheduleWire(22, _half);
                break;
            case Wire.Stop:
                // tSU;STO, the set-up time for a STOP: one half period
                ScheduleWire(32, _half);
                break;
            default:
                ScheduleWire(2, _half + LowShort);
                break;
        }
    }

    // The master lets go of both lines. "Masters losing arbitration in SLA will switch to Slave mode to check if
    // they are being addressed by the winning Master" (datasheet, Multi-master Systems and Arbitration): in an
    // address it shifts in the rest as a slave; in a data byte or the NOT ACK bit 0x38 comes at once.
    private void LoseArbitration()
    {
        var inAddress = _wire == Wire.Address;
        _wire = Wire.None;
        _masterSdaLow = _masterSclLow = false;
        if (inAddress)
        {
            _slavePins = SlavePins.Address;
            _slaveBits = _bit + 1;
            _slaveShift = _in << 1;
            _wonByOther = true;
        }
        else
        {
            _slavePins = SlavePins.Ignore;
            CompleteArbitrationLost();
        }
        ApplyPins();
    }

    private void WireEnd()
    {
        var wire = _wire;
        _wire = Wire.None;
        if (!_wireSamples) return;
        switch (wire)
        {
            case Wire.Start:
            case Wire.RepeatedStart:
                CompleteStart();
                break;
            case Wire.Stop:
                CompleteStop();
                break;
            case Wire.Address:
                CompleteConnect(_ackIn);
                break;
            case Wire.Write:
                CompleteWrite(_ackIn);
                break;
            case Wire.Read:
                CompleteRead((byte)_in);
                break;
        }
    }

    // A frame that a START or STOP may not interrupt: "Examples of such illegal positions are during the serial
    // transfer of an address byte, a data byte, or an acknowledge bit" (datasheet, Miscellaneous States). The
    // first SCL high of a byte is where a repeated START or a STOP belongs, so a receiver has shifted one bit.
    // The address byte and its acknowledge count before anyone is addressed: the TWI follows them to recognise its
    // address, unless TWEA is clear ("the device can be virtually disconnected from the 2-wire Serial Bus", TWCR) and
    // it is not a master shifting in the address that beat its own.
    private bool InsideFrame
        => (_slavePins == SlavePins.Address && _slaveBits > 1
               && (_wonByOther || (_cpu.Mmio.Data[_config.TWCR] & TWCR_TWEA) != 0))
           || _slavePins == SlavePins.AddressAck
           || (_slaveRole != SlaveRole.None
               && (_slavePins is SlavePins.ReceiveAck or SlavePins.TransmitAck
                   || (_slavePins == SlavePins.Receive && _slaveBits > 1)
                   || (_slavePins == SlavePins.Transmit && _slaveBits > 0)));

    // The address match needs no clock: "the interface can still acknowledge its own slave address or the general
    // call address by using the 2-wire Serial Bus clock as a clock source. The part will then wake up from sleep
    // and the TWI will hold the SCL clock low during the wake up" (datasheet, Address Match Unit)
    private void SdaChanged(bool high)
    {
        // SDA moving while SCL is high is a START (falling) or a STOP (rising)
        if (!_pinsTaken || !BusOnPins || !SclLevel) return;
        // The START and STOP detectors need no clock (they wake the chip for the address match), so the state of the
        // bus is kept with PRTWI set too. Only a START on an idle bus dates a start "at the same time": a repeated
        // START leaves the bus busy.
        if (!high && !_busBusy) _busStartAt = ClockNow;
        if (high)
        {
            _lastStopAt = ClockNow;
            _stopSeen = true;
        }
        _busBusy = !high;
        // The master needs its clock: a START that waits for the bus goes out when the clock runs again, if the bus is
        // still free then. The event waits while the clock is stopped.
        if (high && _startPending && !_clock.Running && !_cpu.IsClockEventPending(_pendingStartEvent))
            _pendingStartEvent = _cpu.ScheduleClockEvent(_pendingStartAction ??= () => { if (!_busBusy) SendPendingStart(); }, 0, _clock);
        if (_clock.PowerReduced || _wire != Wire.None) return;
        if (InsideFrame && _clock.Running)
        {
            SimulateBusError();
            return;
        }

        BusStop();
        _slavePins = high ? SlavePins.Idle : SlavePins.Address;
        _matchAsleep = !high && _clock.StoppedBySleep;
        _slaveBits = 0;
        _slaveShift = 0;
        _slaveSdaLow = false;
        _wonByOther = false;
        // The waiting START goes out only while TWSTA is still set and TWINT is clear: "TWI operation" waits on
        // TWINT, and with 0xA0 raised here "a START condition will be transmitted when the bus becomes free" once
        // the firmware writes TWINT with TWSTA (Slave Receiver status codes)
        if (high && _startPending && _clock.Running) SendPendingStart();
        ApplyPins();
    }

    private ClockEventHandle _pendingStartEvent;
    private Action? _pendingStartAction;

    private void SendPendingStart()
    {
        if (!_startPending) return;
        _startPending = false;
        if ((_cpu.Mmio.Data[_config.TWCR] & (TWCR_TWSTA | TWCR_TWINT)) == TWCR_TWSTA && !BeginEvent(START_SCL_PERIODS, Wire.Start))
            EventHandler.Start(false);
    }

    private void SclChanged(bool high)
    {
        if (!_pinsTaken) return;
        if (high && _waitSclHigh)
        {
            // The high half counts from the rise, later than planned when a slave stretched the clock
            _waitSclHigh = false;
            var now = ClockNow;
            if (now > _wireDue) _wireDue = now;
            // "The current state of the peripheral is frozen" (Power Reduction Register), and a sleep that stops
            // clkI/O stops the master too: the rise is taken when the clock runs again
            if (_clock.Running) MasterRise();
            else ScheduleWire(3, 0);
            return;
        }
        // "all masters listen to the SCL line, effectively starting to count their SCL high and low time-out periods
        // when the combined SCL line goes high or low" (Multi-master Bus Systems): another master that pulls SCL low
        // in this one's high period starts its low period now
        if (!high && _wireSamples && !_masterSclLow && _wireStage is 2 or 10 && _wire != Wire.None && _clock.Running)
        {
            _cpu.CancelClockEvent(_wireEvent);
            _wireDue = ClockNow;
            WireStep();
            return;
        }
        if (_wire != Wire.None || !BusOnPins || _clock.PowerReduced) return;
        // ATmega2560: "If another interrupt (for example, INT0) occurs during TWI Power-down address match and wakes up
        // the CPU, the TWI aborts operation and return to it's idle state" (Address Match Unit). The clock running
        // again before this address was matched means something else woke the chip.
        if (_matchAsleep && _clock.Running)
        {
            _matchAsleep = false;
            if (_config.AbortsSleepAddressMatchOnOtherWake && _slavePins is SlavePins.Address or SlavePins.AddressAck)
            {
                _slavePins = SlavePins.Ignore;
                _slaveSdaLow = _wonByOther = false;
                ApplyPins();
                return;
            }
        }
        // Only the address match runs on the bus clock: the bits of a data byte need clkI/O, which sleep stops
        if (!_clock.Running && _slavePins is not (SlavePins.Address or SlavePins.AddressAck))
        {
            // A choice, as the datasheet does not decide it: the hold of SCL while TWINT is set ("As long as the TWINT
            // Flag is set, the SCL line is held low", Control Unit) takes the next SCL low period in every sleep mode, as
            // the address match does ("the TWI will hold the SCL clock low during the wake up", Address Match Unit): it
            // needs no clkI/O. So 0x38 and 0x00 stretch the bus asleep as awake.
            if (!high && SlaveHoldsScl)
            {
                _slaveHold = true;
                ApplyPins();
            }
            return;
        }

        if (high)
        {
            // Data is sampled while SCL is high
            if (_slavePins is SlavePins.Address or SlavePins.Receive && _slaveBits < 8)
            {
                _slaveShift = (_slaveShift << 1) | (SdaLevel ? 1 : 0);
                _slaveBits++;
            }
            else if (_slavePins == SlavePins.TransmitAck)
            {
                _slaveAck = !SdaLevel;
            }
            return;
        }

        // SCL low: the slave drives the next bit, its ACK or lets go of SDA
        switch (_slavePins)
        {
            case SlavePins.Address when _slaveBits == 8:
                _slaveMatch = MatchAddress((byte)(_slaveShift >> 1), (_slaveShift & 1) == 0);
                if (_slaveMatch == SlaveRole.None)
                {
                    _slavePins = SlavePins.Ignore;
                    if (_wonByOther) CompleteArbitrationLost((byte)(_slaveShift >> 1), (_slaveShift & 1) == 0);
                    else OtherDevicesAddress((byte)_slaveShift);
                }
                else
                {
                    _slaveSdaLow = true;
                    _slavePins = SlavePins.AddressAck;
                }
                break;
            case SlavePins.AddressAck:
                _slaveSdaLow = false;
                if (_wonByOther) CompleteArbitrationLost((byte)(_slaveShift >> 1), (_slaveShift & 1) == 0);
                else Addressed(_slaveMatch, (byte)_slaveShift);
                // Matched: the wake-up that follows is this TWI's own
                _matchAsleep = false;
                _slavePins = _slaveMatch == SlaveRole.Transmitter ? SlavePins.Transmit : SlavePins.Receive;
                _slaveBits = 0;
                _slaveShift = 0;
                break;
            case SlavePins.Receive when _slaveBits == 8:
                _slaveAck = (_cpu.Mmio.Data[_config.TWCR] & TWCR_TWEA) != 0;
                _slaveSdaLow = _slaveAck;
                _slavePins = SlavePins.ReceiveAck;
                break;
            case SlavePins.ReceiveAck:
                _slaveSdaLow = false;
                ReceiveData((byte)_slaveShift, _slaveAck);
                _slavePins = _slaveAck ? SlavePins.Receive : SlavePins.Ignore;
                _slaveBits = 0;
                _slaveShift = 0;
                break;
            case SlavePins.Transmit:
                if (++_slaveBits < 8)
                {
                    _slaveSdaLow = ((_slaveOut << _slaveBits) & 0x80) == 0;
                }
                else
                {
                    _slaveSdaLow = false;
                    _slavePins = SlavePins.TransmitAck;
                }
                break;
            case SlavePins.TransmitAck:
                TransmitAcked(_slaveAck);
                // After 0xC0 or 0xC8 SDA stays released: a master that reads on gets 0xFF
                _slavePins = _slaveRole == SlaveRole.Transmitter ? SlavePins.Transmit : SlavePins.Ignore;
                _slaveBits = 0;
                break;
        }

        if (SlaveHoldsScl) _slaveHold = true;
        ApplyPins();
    }

    private void UpdateStatus(int value)
    {
        _state = value;
        _cpu.Mmio.Data[_config.TWSR] = (byte)((_cpu.Mmio.Data[_config.TWSR] & ~TWSR_TWS_MASK) | value);
        // 0xF8 is "No relevant state information available; TWINT = 0" (Miscellaneous States)
        if (value != STATUS_TWI_IDLE)
        {
            _cpu.SetInterruptFlag(_twi);
            _statusCycle = _cpu.EventCycle;
        }
    }

    // The cycle TWINT last rose with a status: "TWINT is asserted. In the next clock cycle, the TWI Status Register
    // (TWSR) is updated with a status code identifying the event" (Control Unit). A read of TWSR by the CPU in that
    // cycle still sees 0xF8; TWSR in Mmio.Data, what a host reads, holds the new status at once.
    private ulong _statusCycle = ulong.MaxValue;

    private byte ReadTwsr(ushort address)
    {
        var value = _cpu.Mmio.Data[address];
        return _cpu.Cycles == _statusCycle ? (byte)(value | TWSR_TWS_MASK) : value;
    }
}

public class NoopTwiEventHandler(TwiPeripheral twi) : ITwiEventHandler
{
    public void Start(bool repeated)
    {
        twi.CompleteStart();
    }

    public void Stop()
    {
        twi.CompleteStop();
    }

    public void ConnectToSlave(byte address, bool write)
    {
        // No device connected — always NACK
        twi.CompleteConnect(false);
    }

    public void WriteByte(byte data)
    {
        twi.CompleteWrite(false);
    }

    public void ReadByte(bool ack)
    {
        twi.CompleteRead(0xff);
    }
}

public struct TwiConfig
{
    public byte TwiInterrupt { get; init; }

    public byte TWBR { get; init; }
    public byte TWCR { get; init; }
    public byte TWSR { get; init; }
    public byte TWDR { get; init; }
    public byte TWAR { get; init; }
    public byte TWAMR { get; init; }

    /// <summary>PORTx address of the port that holds SDA and SCL, or 0 when the pins are not modelled.</summary>
    public ushort Port { get; init; }
    public byte SdaPin { get; init; }
    public byte SclPin { get; init; }

    /// <summary>
    /// Another interrupt that wakes the CPU during an address match in sleep makes the TWI abort it and return to its
    /// idle state (ATmega2560 datasheet, Address Match Unit). The ATmega328P datasheet does not say so.
    /// </summary>
    public bool AbortsSleepAddressMatchOnOtherWake { get; init; }

    /// <summary>
    /// The master's SCL low period is two CPU cycles shorter than half the SCL period, and its high period two cycles longer
    /// (ATmega2560 datasheet, Table 31-7, notes 6 and 7). The ATmega328P datasheet does not say so.
    /// </summary>
    public bool SclLowTwoCyclesShort { get; init; }
}

public interface ITwiEventHandler
{
    void Start(bool repeated);
    void Stop();
    void ConnectToSlave(byte address, bool write);
    void WriteByte(byte data);
    void ReadByte(bool ack);
}