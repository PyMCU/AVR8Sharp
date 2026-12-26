using AVR8Sharp.Core;

namespace AVR8Sharp.Core.Peripherals;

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
        TWAMR = 0xbd
    };

    /// <summary>ATmega2560 TWI: same registers as the ATmega328P; TWI is vector 39 -> word 0x4E.</summary>
    public static readonly TwiConfig Mega2560TwiConfig = new()
    {
        TwiInterrupt = 0x4e,

        TWBR = 0xb8,
        TWSR = 0xb9,
        TWAR = 0xba,
        TWDR = 0xbb,
        TWCR = 0xbc,
        TWAMR = 0xbd
    };

    private readonly Cpu _cpu;
    // Bus events take their time on this clock, which the sleep modes that stop clkI/O hold
    private readonly ClockGate _clock;

    /// <summary>The TWI's clock, for the power reduction register (PRTWI).</summary>
    public ClockGate ClockGate => _clock;
    private readonly TwiConfig _config;
    private readonly uint _freqHz;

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

    public ITwiEventHandler EventHandler { get; set; }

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

    public long SclFrequency => _freqHz / (16 + 2 * _cpu.Mmio.Data[_config.TWBR] * Prescaler);

    public int Status => _cpu.Mmio.Data[_config.TWSR] & TWSR_TWS_MASK;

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
        _freqHz = freqHz;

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
            // Cpu.Reset already dropped the pending clock events
            EndTransfers();
            _eventWireCycles = 0;
            // Register reset values: TWSR 0xF8, TWAR 0xFE, TWDR 0xFF
            _cpu.Mmio.Data[_config.TWSR] = STATUS_TWI_IDLE;
            _cpu.Mmio.Data[_config.TWAR] = 0xfe;
            _cpu.Mmio.Data[_config.TWDR] = 0xff;
            SlaveAddressChanged?.Invoke(0x7f);
        };

        cpu.Mmio.RegisterWrite(_config.TWAR, (value, _, _, _) =>
        {
            _cpu.Mmio.Data[_config.TWAR] = value;
            SlaveAddressChanged?.Invoke((byte)((value & TWAR_TWA_MASK) >> 1));
            return true;
        });

        // Only the prescaler bits are writable: "TWS[7:3]" are read-only (TWSR)
        cpu.Mmio.RegisterWrite(_config.TWSR, (value, oldValue, _, _) =>
        {
            _cpu.Mmio.Data[_config.TWSR] = (byte)((oldValue & ~TWSR_TWPS_MASK) | (value & TWSR_TWPS_MASK));
            return true;
        });

        cpu.Mmio.RegisterWrite(_config.TWDR, (value, _, _, _) =>
        {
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
            // TWINT is cleared by writing a one; writing zero must not drop a pending flag. TWWC is read-only.
            const int kept = TWCR_TWINT | TWCR_TWWC;
            _cpu.Mmio.Data[_config.TWCR] = (byte)((value & ~kept) | (_cpu.Mmio.Data[_config.TWCR] & kept));
            var clearInt = (value & TWCR_TWINT) != 0;
            if (clearInt)
            {
                // These statuses end a slave transfer. With the flag cleared the TWI is back in the not
                // addressed slave mode, where TWSR reads 0xF8 ("no relevant state information", which
                // "occurs between other states, and when the TWI is not involved in a serial transfer",
                // datasheet, Miscellaneous States), so the next START of this device is a plain START.
                // 0x38 too: "2-wire Serial Bus will be released and not addressed Slave mode entered".
                if (Status is STATUS_SLAVE_DATA_RX_NACK or STATUS_SLAVE_GCALL_DATA_RX_NACK or STATUS_SLAVE_STOP
                    or STATUS_SLAVE_DATA_TX_NACK or STATUS_SLAVE_LAST_DATA_ACK or STATUS_DATA_LOST_ARBITRATION)
                    _cpu.Mmio.Data[_config.TWSR] = (byte)((_cpu.Mmio.Data[_config.TWSR] & ~TWSR_TWS_MASK) | STATUS_TWI_IDLE);
            }
            // "If this bit is written to zero, the TWI is switched off and all TWI transmissions are
            // terminated" (datasheet, TWEN): no transfer is left, and no status for the firmware to answer
            if ((value & TWCR_TWEN) == 0)
            {
                EndTransfers();
                // 0xF8 is "No relevant state information available; TWINT = 0" (Miscellaneous States)
                _cpu.ClearInterrupt(_twi);
                _cpu.Mmio.Data[_config.TWSR] = (byte)((_cpu.Mmio.Data[_config.TWSR] & ~TWSR_TWS_MASK) | STATUS_TWI_IDLE);
            }
            _cpu.ClearInterruptByFlag(_twi, value);
            _cpu.UpdateInterruptEnable(_twi, value);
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

        var master = IsMasterStatus(Status);
        if ((value & TWCR_TWSTO) != 0 && master)
        {
            // TWSTA as well: "STOP condition followed by a START condition will be transmitted"
            _startAfterStop = (value & TWCR_TWSTA) != 0;
            BeginEvent(STOP_SCL_PERIODS);
            EventHandler.Stop();
        }
        else if ((value & TWCR_TWSTO) != 0)
        {
            // Slave mode or bus error: "This will not generate a STOP condition, but the TWI returns to a
            // well-defined unaddressed Slave mode" (TWCR, TWSTO)
            _slaveRole = SlaveRole.None;
            _cpu.Mmio.Data[_config.TWCR] &= ~TWCR_TWSTO & 0xff;
            UpdateStatus(STATUS_TWI_IDLE);
        }
        else if ((value & TWCR_TWSTA) != 0)
        {
            BeginEvent(START_SCL_PERIODS);
            EventHandler.Start(master);
        }
        else if (Status == STATUS_START || Status == STATUS_REPEATED_START)
        {
            BeginEvent(BYTE_SCL_PERIODS);
            EventHandler.ConnectToSlave((byte)(twdrValue >> 1), (twdrValue & 0x1) == 0);
        }
        else if (Status is STATUS_SLAW_ACK or STATUS_SLAW_NACK or STATUS_DATA_SENT_ACK or STATUS_DATA_SENT_NACK)
        {
            BeginEvent(BYTE_SCL_PERIODS);
            EventHandler.WriteByte(twdrValue);
        }
        else if (Status == STATUS_SLAR_ACK || Status == STATUS_DATA_RECEIVED_ACK)
        {
            BeginEvent(BYTE_SCL_PERIODS);
            var ack = (value & TWCR_TWEA) != 0;
            EventHandler.ReadByte(ack);
        }
    }

    private Action CaptureDispatch(byte value, byte twdrValue) => () => Dispatch(value, twdrValue);

    private void BeginEvent(int sclPeriods)
    {
        _busy = true;
        _awaitingCompletion = true;
        _eventStartCycle = _clock.Cycles;
        _eventWireCycles = EmulateBusTiming ? (ulong)sclPeriods * (ulong)SclPeriodCycles : 0;
    }

    /// <summary>
    /// Runs <paramref name="apply"/> now if the wire time of the current event has elapsed
    /// (or the bus is not busy with a dispatched event), otherwise at the end of the wire time.
    /// </summary>
    private void Finish(Action apply)
    {
        var remaining = _busy ? (long)(_eventStartCycle + _eventWireCycles) - (long)_clock.Cycles : 0;
        if (remaining <= 0)
        {
            _deferred = null;
            _busy = false;
            apply();
            return;
        }

        _deferred = apply;
        _cpu.CancelClockEvent(_completeDeferredEvent);
        _completeDeferredEvent = _cpu.ScheduleClockEvent(_completeDeferred ??= () =>
        {
            if (_deferred == null) return;
            var action = _deferred;
            _deferred = null;
            _busy = false;
            action();
        }, (int)remaining, _clock);
    }

    // Ends every transfer, as clearing TWEN does: nothing in flight or queued is applied later
    private void EndTransfers()
    {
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
        Finish(_applyStart ??= () => UpdateStatus(IsMasterStatus(Status) ? STATUS_REPEATED_START : STATUS_START));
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
            BeginEvent(START_SCL_PERIODS);
            EventHandler.Start(false);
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
            var ack = (_cpu.Mmio.Data[_config.TWCR] & TWCR_TWEA) != 0;
            _cpu.Mmio.Data[_config.TWDR] = _completionData;
            UpdateStatus(ack ? STATUS_DATA_RECEIVED_ACK : STATUS_DATA_RECEIVED_NACK);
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
        var role = addressedByWinner && Status is STATUS_START or STATUS_REPEATED_START
            ? MatchAddress(address, isWrite) : SlaveRole.None;
        _completionRole = role;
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
            // "TWDR always contains the last byte present on the bus" (TWDR)
            if (_completionRole != SlaveRole.None) _cpu.Mmio.Data[_config.TWDR] = _completionData;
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
        // The address watch works in every sleep mode, but not with the TWI switched off in PRR
        if (IsClockStretched || _clock.PowerReduced)
            return false;
        if (_slaveRole != SlaveRole.None)
        {
            SimulateIncomingStop ();
            return false;
        }

        _slaveRole = MatchAddress (address, isWrite);
        if (_slaveRole == SlaveRole.None)
            return false;

        UpdateStatus (_slaveRole == SlaveRole.GeneralCallReceiver ? STATUS_SLAVE_GCALL_ACK
                    : _slaveRole == SlaveRole.Receiver            ? STATUS_SLAVE_SLAW_ACK
                                                                  : STATUS_SLAVE_SLAR_ACK);
        return true;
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

        // "the address '0000 000' is reserved for a general call": a write answered only with TWGCE set.
        // Address 0 with the read bit is the START byte, which no device answers.
        if (address == 0)
            return isWrite && (_cpu.Mmio.Data[_config.TWAR] & TWAR_TWGCE) != 0 ? SlaveRole.GeneralCallReceiver : SlaveRole.None;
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
    /// a receiver or still holds SCL (<see cref="IsClockStretched"/>), in which cases nothing changes.</returns>
    public bool SimulateIncomingData (byte data)
    {
        if (IsClockStretched || _slaveRole is not (SlaveRole.Receiver or SlaveRole.GeneralCallReceiver))
            return false;

        _cpu.Mmio.Data[_config.TWDR] = data;
        var ack = (_cpu.Mmio.Data[_config.TWCR] & TWCR_TWEA) != 0;
        var status = _slaveRole == SlaveRole.GeneralCallReceiver
            ? (ack ? STATUS_SLAVE_GCALL_DATA_RX_ACK : STATUS_SLAVE_GCALL_DATA_RX_NACK)
            : (ack ? STATUS_SLAVE_DATA_RX_ACK : STATUS_SLAVE_DATA_RX_NACK);
        if (!ack) _slaveRole = SlaveRole.None;
        UpdateStatus (status);
        return ack;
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
        if (IsClockStretched)
            return;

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
    /// Transmitter mode). Does nothing unless the device is addressed as a slave transmitter and has
    /// released SCL (<see cref="IsClockStretched"/>).
    /// </summary>
    public void SimulateIncomingAck (bool ack)
    {
        if (IsClockStretched || _slaveRole != SlaveRole.Transmitter)
            return;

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

    private void UpdateStatus(int value)
    {
        _cpu.Mmio.Data[_config.TWSR] = (byte)((_cpu.Mmio.Data[_config.TWSR] & ~TWSR_TWS_MASK) | value);
        // 0xF8 is "No relevant state information available; TWINT = 0" (Miscellaneous States)
        if (value != STATUS_TWI_IDLE)
            _cpu.SetInterruptFlag(_twi);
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
}

public interface ITwiEventHandler
{
    void Start(bool repeated);
    void Stop();
    void ConnectToSlave(byte address, bool write);
    void WriteByte(byte data);
    void ReadByte(bool ack);
}