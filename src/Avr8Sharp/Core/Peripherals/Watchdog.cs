using AVR8Sharp.Core;

namespace AVR8Sharp.Core.Peripherals;

public class WatchdogPeripheral
{
    // Register Bits
    const int MCUSR_PORF = 0x1; // Power-on Reset Flag
    const int MCUSR_EXTRF = 0x2; // External Reset Flag
    const int MCUSR_BORF = 0x4; // Brown-out Reset Flag
    const int MCUSR_WDRF = 0x8; // Watchdog System Reset Flag
    const int MCUSR_FLAGS_MASK = 0x0f; // PORF | EXTRF | BORF | WDRF; bits 7:4 are reserved

    const int WDTCSR_WDIF = 0x80; // Watchdog Interrupt Flag
    const int WDTCSR_WDIE = 0x40; // Watchdog Interrupt Enable
    const int WDTCSR_WDP3 = 0x20; // Watchdog Timer Prescaler
    const int WDTCSR_WDCE = 0x10; // Watchdog Change Enable
    const int WDTCSR_WDE = 0x08; // Watchdog System Reset Enable
    const int WDTCSR_WDP2 = 0x04; // Watchdog Timer Prescaler
    const int WDTCSR_WDP1 = 0x02; // Watchdog Timer Prescaler
    const int WDTCSR_WDP0 = 0x01; // Watchdog Timer Prescaler
    const int WDTCSR_WDP210 = WDTCSR_WDP2 | WDTCSR_WDP1 | WDTCSR_WDP0;

    const int WDTCSR_PROTECT_MASK = WDTCSR_WDE | WDTCSR_WDP3 | WDTCSR_WDP210;

    public static readonly WatchdogConfig WatchdogConfig = new WatchdogConfig
    {
        WatchdogInterrupt = 0x0c,

        MCUSR = 0x54,
        WDTCSR = 0x60
    };

    /// <summary>ATmega2560 watchdog: MCUSR 0x54 and WDTCSR 0x60 as on the ATmega328P; WDT is vector 12 -> word 0x18.</summary>
    public static readonly WatchdogConfig Mega2560WatchdogConfig = new WatchdogConfig
    {
        WatchdogInterrupt = 0x18,

        MCUSR = 0x54,
        WDTCSR = 0x60
    };

    /// <summary>ATtiny25/45/85: WDTCR is I/O 0x21 (data 0x41), MCUSR I/O 0x34; WDT is vector 12, one word per vector.</summary>
    public static readonly WatchdogConfig Tiny85WatchdogConfig = new WatchdogConfig
    {
        WatchdogInterrupt = 0x0c,
        ClearsWdieAtTimeout = true,
        ReservedPrescalerIsValid = true,
        TimeoutFreeAtSafetyLevel1 = true,
        // WDTON: "In this mode, the Watchdog Timer is always enabled, and the WDE bit will always read as one", nothing on WDIE
        WdtonLocksWdie = false,

        MCUSR = 0x54,
        WDTCSR = 0x41
    };

    /// <summary>ATtiny13: WDTCR is I/O 0x21 (data 0x41), MCUSR I/O 0x34; WDT is vector 8.</summary>
    public static readonly WatchdogConfig Tiny13WatchdogConfig = new WatchdogConfig
    {
        WatchdogInterrupt = 0x08,

        MCUSR = 0x54,
        WDTCSR = 0x41
    };

    /// <summary>ATtiny24/44/84: WDTCSR is I/O 0x21 (data 0x41), MCUSR I/O 0x34; WDT is vector 4.</summary>
    public static readonly WatchdogConfig TinyX4WatchdogConfig = new WatchdogConfig
    {
        WatchdogInterrupt = 0x04,
        ClearsWdieAtTimeout = true,
        ReservedPrescalerIsValid = true,
        TimeoutFreeAtSafetyLevel1 = true,

        MCUSR = 0x54,
        WDTCSR = 0x41
    };

    readonly long _clockFrequency = 128_000;

    private readonly Cpu _cpu;
    private readonly WatchdogConfig _config;
    private readonly ClockPeripheral _clock;

    private ulong _changeEnabledCycles = 0;
    private ulong _watchdogTimeout = 0;
    private bool _enabledValue = false;
    private bool _watchdogReset = false;
    private bool _brownOutReset;
    private bool _alwaysOn;
    // A time-out in interrupt and system reset mode set WDIF: the vector that clears WDIF clears WDIE too
    private bool _wdieFollowsWdif;
    // CPU frequency _watchdogTimeout was computed at
    private uint _timeoutFrequency;

    private readonly InterruptConfig _watchdog;
    private readonly Action _checkWatchdogAction;
    private readonly Action _closeWindowAction;
    private ClockEventHandle _closeWindowEvent;
    private ClockEventHandle _checkWatchdogEvent;

    /// <summary>
    /// Models a board whose bootloader runs first after every reset, clears MCUSR and turns the
    /// watchdog off before it starts the sketch, as Optiboot on an Arduino Uno and the stk500v2
    /// bootloader of a Mega 2560 do. The sketch then finds MCUSR at 0 and the watchdog off, so a
    /// sketch that resets itself through the watchdog restarts once instead of for ever. Off by
    /// default, which is the chip on its own.
    /// </summary>
    public bool BootloaderClearsReset { get; set; }

    /// <summary>
    /// The WDTON fuse is programmed: "will force the Watchdog Timer to System Reset mode. With the fuse programmed
    /// the System Reset mode bit (WDE) and Interrupt mode bit (WDIE) are locked to 1 and 0 respectively"
    /// (ATmega328P, Watchdog Timer). On the ATtiny85, whose text only says "the Watchdog Timer is always enabled, and
    /// the WDE bit will always read as one", WDIE stays free (<see cref="WatchdogConfig.WdtonLocksWdie"/>).
    /// The prescaler still changes through the timed sequence. Off by default.
    /// Setting it starts the watchdog at once, as a power-on with the fuse programmed would.
    /// </summary>
    public bool AlwaysOn
    {
        get { return _alwaysOn; }
        set
        {
            _alwaysOn = value;
            if (!value) return;
            _cpu.Mmio.Data[_config.WDTCSR] = (byte)((_cpu.Mmio.Data[_config.WDTCSR] | WDTCSR_WDE) & ~(_config.WdtonLocksWdie ? WDTCSR_WDIE : 0));
            if (_enabledValue) return;
            _enabledValue = true;
            ResetWatchdog();
            _checkWatchdogEvent = _cpu.ScheduleClockEvent(_checkWatchdogAction, (int)(_watchdogTimeout - _cpu.Cycles));
        }
    }

    public bool Enabled
    {
        get { return _enabledValue; }
    }

    /// <summary>
    /// The base clock frequency is 128KHz. Thus, a prescaler of 2048 gives 16ms timeout.
    /// </summary>
    public double Prescaler
    {
        get
        {
            var wdtcsr = _cpu.Mmio.Data[_config.WDTCSR];
            var value = ((wdtcsr & WDTCSR_WDP3) >> 2) | (wdtcsr & WDTCSR_WDP210);
            // ATtiny25/45/85, ATtiny24/44/84: "If selected, one of the valid settings below 0b1010 will be used". Which one
            // is not said; the longest, 1001, is a choice
            if (value > 9 && _config.ReservedPrescalerIsValid) value = 9;
            return 2048 << value;
        }
    }

    public WatchdogPeripheral(Cpu cpu, WatchdogConfig config, ClockPeripheral clock)
    {
        _cpu = cpu;
        _clock = clock;
        _config = config;
        cpu._watchdog = this;

        _watchdog = new InterruptConfig(
            address: config.WatchdogInterrupt,
            flagRegister: config.WDTCSR,
            flagMask: WDTCSR_WDIF,
            enableRegister: config.WDTCSR,
            enableMask: WDTCSR_WDIE
        );

        _cpu.OnWatchdogReset = ResetWatchdog;
        _checkWatchdogAction = CheckWatchdog;
        _closeWindowAction = () => _cpu.Mmio.Data[config.WDTCSR] &= ~WDTCSR_WDCE & 0xff;
        _clock.FrequencyChanged += RescaleTimeout;

        // MCUSR is owned here because the watchdog is the peripheral that reports reset causes.
        // Constructing the peripheral models the power-on of the chip, so PORF starts set.
        PowerOnReset();

        // A flag is cleared by writing a logic zero to it; writing a one never sets it.
        _cpu.Mmio.RegisterWrite(config.MCUSR, (value, oldValue, _, _) =>
        {
            _cpu.Mmio.Data[config.MCUSR] = (byte)(oldValue & value & MCUSR_FLAGS_MASK);
            return true;
        });

        // Any CPU reset that is not the watchdog's own is seen by the chip as an external
        // reset (RESET pin), which sets EXTRF. MCUSR itself survives the reset, as on silicon.
        _cpu.PreserveOnReset(config.MCUSR);
        _cpu.OnPeripheralReset += () =>
        {
            // WDTCSR was zeroed by Cpu.Reset; a clock reset handler may have rescheduled the check already
            _cpu.CancelClockEvent(_checkWatchdogEvent);
            _wdieFollowsWdif = false;
            // At the release of a held reset the cause is already in MCUSR
            if (!_cpu.ReleasingReset)
                _cpu.Mmio.Data[config.MCUSR] |= (byte)(_watchdogReset ? MCUSR_WDRF : _brownOutReset ? MCUSR_BORF : MCUSR_EXTRF);
            // The bootloader ran before the sketch: it cleared MCUSR, which lets it turn the watchdog off
            if (BootloaderClearsReset) _cpu.Mmio.Data[config.MCUSR] = 0;
            // WDE is always set while WDRF is set (datasheet, WDTCSR), with the prescaler at its reset value
            _enabledValue = (_cpu.Mmio.Data[config.MCUSR] & MCUSR_WDRF) != 0 || _alwaysOn;
            if (!_enabledValue) return;
            _cpu.Mmio.Data[config.WDTCSR] = WDTCSR_WDE;
            ResetWatchdog();
            _checkWatchdogEvent = _cpu.ScheduleClockEvent(_checkWatchdogAction, (int)(_watchdogTimeout - _cpu.Cycles));
        };

        _cpu.Mmio.RegisterRead(config.WDTCSR, _ =>
        {
            SettleWdie();
            return _cpu.Mmio.Data[config.WDTCSR];
        });

        _cpu.Mmio.RegisterWrite(config.WDTCSR, (value, oldValue, _, _) =>
        {
            SettleWdie();
            oldValue = _cpu.Mmio.Data[config.WDTCSR];
            var wasRunning = _enabledValue;
            var oldPeriod = Period();
            // WDIF is cleared by writing a one (at the end of this hook); writing zero keeps it.
            var written = value;
            value = (byte)((value & ~WDTCSR_WDIF) | (oldValue & WDTCSR_WDIF));
            var opensWindow = (value & WDTCSR_WDCE) != 0 && (value & WDTCSR_WDE) != 0;
            // Clearing WDE or changing WDP needs the timed sequence; setting WDE does not (datasheet, WDCE)
            if (opensWindow || _cpu.Cycles >= _changeEnabledCycles)
            {
                // ATtiny85, ATtiny24/44/84 Table 8-1: at safety level 1 (WDTON unprogrammed) the time-out changes with
                // "No limitations"; only disabling the watchdog needs the sequence
                var protect = _config.TimeoutFreeAtSafetyLevel1 && !_alwaysOn ? WDTCSR_WDE : WDTCSR_PROTECT_MASK;
                value = (byte)((value & ~protect) | (oldValue & protect) | (value & WDTCSR_WDE));
            }
            if (opensWindow)
            {
                // "Within the next four clock cycles": a write in the fourth cycle after this one is taken, and WDCE
                // reads one through it; the bit is cleared at the end of that cycle
                _changeEnabledCycles = _cpu.Cycles + 5;
                _cpu.CancelClockEvent(_closeWindowEvent);
                _closeWindowEvent = _cpu.ScheduleClockEvent(_closeWindowAction, 5);
            }
            // "Once written to one, hardware will clear this bit after four clock cycles": it reads one while the window is open
            value = (byte)(_cpu.Cycles < _changeEnabledCycles ? value | WDTCSR_WDCE : value & ~WDTCSR_WDCE);
            if ((_cpu.Mmio.Data[config.MCUSR] & MCUSR_WDRF) != 0) value |= WDTCSR_WDE;
            if (_alwaysOn) value = (byte)((value | WDTCSR_WDE) & ~(config.WdtonLocksWdie ? WDTCSR_WDIE : 0));

            _enabledValue = (value & WDTCSR_WDE) != 0 || (value & WDTCSR_WDIE) != 0;
            _cpu.Mmio.Data[config.WDTCSR] = value;
            // Cleared by software, WDIF no longer stands for an interrupt still to be executed
            if ((written & WDTCSR_WDIF) != 0) _wdieFollowsWdif = false;

            _cpu.CancelClockEvent(_checkWatchdogEvent);
            if (Enabled)
            {
                // Only WDR restarts the counter ("the system uses the WDR - Watchdog Timer Reset - instruction to restart
                // the counter"): a write starts it if it was stopped, and otherwise moves the time-out to the prescaler now
                // selected, which "can result in a time-out when switching to a shorter time-out period"
                if (!wasRunning) ResetWatchdog();
                else _watchdogTimeout = (ulong)Math.Max((long)_watchdogTimeout - (long)oldPeriod + (long)Period(), (long)_cpu.Cycles);
                _checkWatchdogEvent = _cpu.ScheduleClockEvent(_checkWatchdogAction, (int)(_watchdogTimeout - _cpu.Cycles));
            }

            _cpu.ClearInterruptByFlag(_watchdog, written);
            return true;
        });
    }

    /// <summary>
    /// Puts MCUSR in its power-on state: only PORF set. Does not reset the CPU. The constructor
    /// already does this; call it again to rewind a restored machine to a fresh power-on.
    /// </summary>
    public void PowerOnReset()
    {
        _cpu.Mmio.Data[_config.MCUSR] = MCUSR_PORF;
    }

    /// <summary>
    /// A brown-out reset: "The MCU is reset when the supply voltage VCC is below the Brown-out Reset threshold (VBOT)
    /// and the Brown-out Detector is enabled." The emulator has no supply voltage, so the host says when the supply
    /// fell: this resets the CPU with BORF set in MCUSR where any other reset by the host sets EXTRF.
    /// </summary>
    public void BrownOutReset()
    {
        _brownOutReset = true;
        try { _cpu.Reset(); }
        finally { _brownOutReset = false; }
    }

    // The vector has run since the time-out (it cleared WDIF): it cleared WDIE as well
    private void SettleWdie()
    {
        if (!_wdieFollowsWdif || (_cpu.Mmio.Data[_config.WDTCSR] & WDTCSR_WDIF) != 0) return;
        _wdieFollowsWdif = false;
        _cpu.Mmio.Data[_config.WDTCSR] &= ~WDTCSR_WDIE & 0xff;
    }

    private void ResetWatchdog()
    {
        // The timeout is counted on the 128 kHz oscillator, whatever the CPU clock
        _timeoutFrequency = _clock.Frequency;
        // From the landing of the write or of WDR that restarts the count, or the cycle of the time-out that does
        _watchdogTimeout = _cpu.EventCycle + Period();
    }

    // The time-out of the prescaler selected, in CPU cycles at the frequency the count is kept at
    private ulong Period() => (ulong)Prescaler * _timeoutFrequency / (ulong)_clockFrequency;

    private void RescaleTimeout(uint frequency)
    {
        if (!Enabled || _timeoutFrequency == 0) return;
        // From the cycle the new frequency counts from, which a CLKPS switch puts a cycle after its write
        var at = Math.Min(_clock.FrequencyChangedAt, _cpu.Cycles);
        var left = _watchdogTimeout > at ? _watchdogTimeout - at : 0;
        _watchdogTimeout = at + left * frequency / _timeoutFrequency;
        _timeoutFrequency = frequency;
        _cpu.CancelClockEvent(_checkWatchdogEvent);
        _checkWatchdogEvent = _cpu.ScheduleClockEvent(_checkWatchdogAction, (int)(_watchdogTimeout - _cpu.Cycles));
    }

    private void CheckWatchdog()
    {
        if (Enabled && _cpu.Cycles >= _watchdogTimeout)
        {
            // Watchdog timed out!
            SettleWdie();
            var wdtcsr = _cpu.Mmio.Data[_config.WDTCSR];
            var interruptAndReset = (wdtcsr & (WDTCSR_WDE | WDTCSR_WDIE)) == (WDTCSR_WDE | WDTCSR_WDIE);
            // "If the interrupt is not executed before the next time-out, a System Reset will be applied"
            var notExecuted = interruptAndReset && !_config.ClearsWdieAtTimeout && (wdtcsr & WDTCSR_WDIF) != 0;
            if ((wdtcsr & WDTCSR_WDIE) != 0 && !notExecuted)
            {
                _cpu.SetInterruptFlag(_watchdog);
            }

            if ((wdtcsr & WDTCSR_WDE) != 0)
            {
                if (interruptAndReset && !notExecuted)
                {
                    if (_config.ClearsWdieAtTimeout) _cpu.Mmio.Data[_config.WDTCSR] &= ~WDTCSR_WDIE & 0xff;
                    else _wdieFollowsWdif = true;
                }
                else
                {
                    _watchdogReset = true;
                    // "it will generate a short reset pulse of one CK cycle duration. On the falling edge of this pulse,
                    // the delay timer starts counting the Time-out period tTOUT"
                    try { _cpu.Reset(1); }
                    finally { _watchdogReset = false; }
                    return;
                }
            }

            ResetWatchdog();
        }

        if (Enabled)
        {
            _checkWatchdogEvent = _cpu.ScheduleClockEvent(_checkWatchdogAction, (int)(_watchdogTimeout - _cpu.Cycles));
        }
    }
}

public class WatchdogConfig
{
    public byte WatchdogInterrupt { get; set; }

    public byte MCUSR { get; set; }
    public byte WDTCSR { get; set; }

    /// <summary>
    /// In interrupt and system reset mode, the time-out itself clears WDIE: "If WDE is set, WDIE is automatically
    /// cleared by hardware when a time-out occurs" (ATtiny25/45/85, ATtiny24/44/84). False, the default, for the
    /// ATmega328P, ATmega2560 and ATtiny13A: "Executing the corresponding interrupt vector will clear WDIE and WDIF".
    /// </summary>
    public bool ClearsWdieAtTimeout { get; set; }

    /// <summary>
    /// WDP3:0 = 1010 to 1111 select a valid prescaler: "If selected, one of the valid settings below 0b1010 will be used"
    /// (ATtiny25/45/85 and ATtiny24/44/84, Table 8-3, note 1). The note does not say which; the emulator takes the longest,
    /// 1001 (1024K cycles). False, the default, for the ATmega328P, ATmega2560 and ATtiny13A, whose tables only mark the
    /// values "Reserved": there the time-out goes on doubling, 2048 &lt;&lt; WDP3:0.
    /// </summary>
    public bool ReservedPrescalerIsValid { get; set; }

    /// <summary>
    /// A programmed WDTON locks WDIE to 0 as well as WDE to 1: "With the fuse programmed the System Reset mode bit (WDE)
    /// and Interrupt mode bit (WDIE) are locked to 1 and 0 respectively" (ATmega328P, ATmega2560, ATtiny13A with WDTIE),
    /// "Programming this fuse will disable the Watchdog Timer Interrupt" (ATtiny24/44/84 and ATtiny13A, fuse tables).
    /// False for the ATtiny25/45/85, whose safety level 2 only keeps the watchdog enabled and WDE at one: WDIE can be
    /// set, and the first time-out gives the interrupt and clears WDIE, the next one resets. True by default.
    /// </summary>
    public bool WdtonLocksWdie { get; set; } = true;

    /// <summary>
    /// With WDTON unprogrammed (safety level 1) the prescaler bits are written freely: Table 8-1 of the ATtiny25/45/85
    /// and ATtiny24/44/84 gives "How to Change Time-out: No limitations" at level 1 and "Timed sequence" at level 2.
    /// Clearing WDE needs the timed sequence at level 1 and is impossible at level 2. False, the default, for the
    /// ATmega328P, ATmega2560 and ATtiny13A: "The sequence for clearing WDE and changing time-out configuration is as
    /// follows", whatever the fuse.
    /// </summary>
    public bool TimeoutFreeAtSafetyLevel1 { get; set; }
}