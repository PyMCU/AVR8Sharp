using AVR8Sharp.Core;

namespace AVR8Sharp.Core.Peripherals;

/// <summary>
/// Register map and wiring of the ATtiny25/45/85 Timer/Counter1. The defaults describe the
/// ATtiny85 (data-space addresses, that is I/O address + 0x20).
/// </summary>
public class AttinyTimer1Config(
    ushort tccr1 = 0x50,
    ushort gtccr = 0x4c,
    ushort tcnt1 = 0x4f,
    ushort ocr1a = 0x4e,
    ushort ocr1b = 0x4b,
    ushort ocr1c = 0x4d,
    ushort tifr = 0x58,
    ushort timsk = 0x59,
    byte overflowInterrupt = 0x04,
    byte comparatorAInterrupt = 0x03,
    byte comparatorBInterrupt = 0x09,
    byte tov1 = 1 << 2,
    byte ocf1a = 1 << 6,
    byte ocf1b = 1 << 5,
    byte toie1 = 1 << 2,
    byte ocie1a = 1 << 6,
    byte ocie1b = 1 << 5,
    ushort comparatorPort = 0x38,
    byte comparatorPinA = 1,
    byte comparatorPinB = 4,
    int[]? dividers = null,
    ushort pllcsr = 0x47,
    byte comparatorPinAInverted = 0,
    byte comparatorPinBInverted = 3,
    ushort dtps1 = 0x43,
    ushort dt1a = 0x45,
    ushort dt1b = 0x44)
{
    public readonly ushort TCCR1 = tccr1;
    public readonly ushort GTCCR = gtccr;
    public readonly ushort TCNT1 = tcnt1;
    public readonly ushort OCR1A = ocr1a;
    public readonly ushort OCR1B = ocr1b;
    public readonly ushort OCR1C = ocr1c;
    public readonly ushort TIFR = tifr;
    public readonly ushort TIMSK = timsk;

    /// <summary>PLLCSR, whose PCKE bit clocks TC1 from the 64 MHz PLL; 0 leaves the register alone.</summary>
    public readonly ushort PLLCSR = pllcsr;

    /// <summary>Dead time prescaler and values (DTPS1, DT1A, DT1B); 0 means no dead time.</summary>
    public readonly ushort DTPS1 = dtps1;
    public readonly ushort DT1A = dt1a;
    public readonly ushort DT1B = dt1b;

    public readonly byte OverflowInterrupt = overflowInterrupt;
    public readonly byte ComparatorAInterrupt = comparatorAInterrupt;
    public readonly byte ComparatorBInterrupt = comparatorBInterrupt;

    // TIFR bits
    public readonly byte TOV1 = tov1;
    public readonly byte OCF1A = ocf1a;
    public readonly byte OCF1B = ocf1b;

    // TIMSK bits
    public readonly byte TOIE1 = toie1;
    public readonly byte OCIE1A = ocie1a;
    public readonly byte OCIE1B = ocie1b;

    /// <summary>PORT register of the port that carries OC1A / OC1B (PORTB on the ATtiny85).</summary>
    public readonly ushort ComparatorPort = comparatorPort;
    public readonly byte ComparatorPinA = comparatorPinA;
    public readonly byte ComparatorPinB = comparatorPinB;

    /// <summary>Pins of the inverted outputs that PWM mode with COM1x = 01 drives (PB0 and PB3 on the ATtiny85).</summary>
    public readonly byte ComparatorPinAInverted = comparatorPinAInverted;
    public readonly byte ComparatorPinBInverted = comparatorPinBInverted;

    /// <summary>CS13:CS10 to prescaler: 0 stops the timer, n selects 2^(n-1).</summary>
    public readonly int[] Dividers = dividers ?? DefaultDividers;

    public static readonly int[] DefaultDividers =
    [
        0, 1, 2, 4, 8, 16, 32, 64, 128, 256, 512, 1024, 2048, 4096, 8192, 16384,
    ];
}

/// <summary>
/// ATtiny25/45/85 Timer/Counter1 (8-bit, with OCR1C as programmable TOP).
/// <para>
/// This chip's TC1 is not the ATmega timer: a single TCCR1 (CTC1, PWM1A, COM1A, CS13:0),
/// a GTCCR holding PWM1B and COM1B, a third compare register OCR1C, and prescalers up to
/// /16384. Ported from avr8js <c>timer-attiny.ts</c> (commit 82f9fa5). Differences from the
/// upstream port:
/// <list type="bullet">
/// <item>PWM mode is single slope (count 0..OCR1C, reset after the OCR1C match), as in the
/// datasheet, instead of phase correct.</item>
/// <item>OCR1C resets to 0xFF.</item>
/// <item>A TCNT1 above TOP counts up to 0xFF before wrapping, like the hardware does.</item>
/// <item>TIFR writes only touch the TC1 flags, so the register can be shared with Timer0.</item>
/// <item>In PWM mode OCR1A/B writes are latched when the counter reaches OCR1C, and
/// OCR1x = OCR1C holds the output (Table 12-2).</item>
/// <item>PLLCSR is modelled here: PLOCK 100 us after PLLE, and PCKE clocks the timer from the
/// 64 (or 32) MHz PCK, several counts per CPU cycle if need be.</item>
/// <item>COM1x = 01 in PWM mode drives the inverted outputs, through the dead time generator.</item>
/// <item>The count event is scheduled only for clocks that set a flag or move a pin.</item>
/// <item>Writes reach the counter, and TCNT1 and the flags come back, through the synchronisation registers of
/// Figure 12-2.</item>
/// </list>
/// </para>
/// </summary>
public class AttinyTimer1Peripheral
{
    // TCCR1 bits
    private const int CTC1 = 1 << 7;
    private const int PWM1A = 1 << 6;
    private const int CS_MASK = 0x0f;

    // GTCCR bits
    private const int PWM1B = 1 << 6;
    private const int FOC1B = 1 << 3;
    private const int FOC1A = 1 << 2;
    private const int PSR1 = 1 << 1;
    private const int PSR0 = 1 << 0;
    private const int TSM = 1 << 7;

    // PLLCSR bits
    private const int LSM = 1 << 7;
    private const int PCKE = 1 << 2;
    private const int PLLE = 1 << 1;
    private const int PLOCK = 1 << 0;

    private readonly Cpu _cpu;
    private readonly AttinyTimer1Config _config;
    private readonly Action _countAction;
    private ClockEventHandle _countEvent;

    // Time is counted in units that divide both a CPU cycle and a timer clock evenly.
    private ulong _lastUnit;
    // The prescaler runs free from this cycle of the timer's clock (reset, or PSR1), whatever CS13:0 select
    private ulong _prescalerEpoch;
    private ulong _cycleUnits = 1;
    private ulong _clockUnits;
    private int _tcnt;
    private int _tcntNext;
    private bool _tcntUpdated;
    private byte _ocrA;
    private byte _ocrB;
    // In PWM mode OCR1A and OCR1B writes wait here until the counter reaches OCR1C
    private byte _ocrANext;
    private byte _ocrBNext;
    private byte _ocrC = 0xff;
    // TCNT1 and OCR1C are equal because a write made them so, not the counter counting: "A compare match does only occur
    // if Timer/Counter1 counts to the OCR1C value. A software write that sets TCNT1 and OCR1C to the same value does not
    // generate a compare match", so a counter left at OCR1C that way is not cleared on its next clock (nor sets TOV1 in
    // PWM mode) and runs on to 0xFF, as from above TOP. A count clears it; an OCR1C write of the value in force changes
    // neither register and leaves it as it is
    private bool _writtenToTop;
    private bool _updateDivider;
    private ulong _tckUnits = 1;
    private uint _clockFrequency;
    // The cycle of _pllClock on which the PLL is locked
    private ulong _pllLockCycle;
    private ClockGate? _pllClock;

    /// <summary>Schedules the count event on every timer clock, as it was before lazy scheduling.</summary>
    internal bool EagerScheduling;

    // Per channel (0 = A, 1 = B): the PWM generator output ahead of the dead time generator, and
    // the rising edge it holds back (of OC1x, or of the inverted output) until the dead time is over.
    private readonly bool[] _wave = new bool[2];
    private readonly ulong[] _riseUnit = [ulong.MaxValue, ulong.MaxValue];
    private readonly bool[] _riseInverted = new bool[2];
    // ATtiny15 mode, OC1A in PWM: the compare match level, which comes in the last PCK of the timer clock of the match
    // (13.2.1), and its unit; ulong.MaxValue for none
    private ulong _matchWaveUnit = ulong.MaxValue;
    private bool _matchWaveHigh;
    // OC1A, OC1B, inverted OC1A, inverted OC1B: whether the timer holds the pin
    private readonly bool[] _connected = new bool[4];
    // The same four outputs as the timer drives them, bit n for output n: the port shows "OC1A" from the timer, not
    // PORTB1, while "OC1A Enable" is set (Table 10-5, PVOV), so a pin handed to the timer takes this level. Low after a
    // reset; only the actions COM1x selects move it, so it keeps its level while COM1x is 0
    private byte _oc;

    private readonly InterruptConfig _ovf;
    private readonly InterruptConfig _ocfa;
    private readonly InterruptConfig _ocfb;
    // Counted on this clock, so the timer stands still in the sleep modes that stop clkI/O
    private readonly ClockGate _clock;

    /// <summary>The timer's clock, for the power reduction register (PRTIM1).</summary>
    public ClockGate ClockGate => _clock;

    // PRTIM1 set: "The current state of the peripheral is frozen and the I/O registers can not be read or
    // written" (power reduction, as on the megas): a write changes nothing, a read moves nothing
    private bool Frozen => _clock.PowerReduced;

    // GTCCR bits of this timer; TSM and PSR0 belong to the prescaler of Timer/Counter0
    private const int GtccrMine = PWM1B | 0x30 | FOC1B | FOC1A | PSR1;

    /// <param name="cpu">The CPU</param>
    /// <param name="config">The register map, the ATtiny85 one by default</param>
    /// <param name="clockFrequency">The CPU clock in Hz, which sets how many PLL clocks a CPU cycle lasts</param>
    public AttinyTimer1Peripheral(Cpu cpu, AttinyTimer1Config? config = null, uint clockFrequency = 8_000_000)
    {
        _cpu = cpu;
        _clock = cpu.CreateClockGate(ClockKind.Io);
        _config = config ?? new AttinyTimer1Config();
        _clockFrequency = clockFrequency;
        _countAction = () => Count(true);
        _arrivalAction = ArrivalEvent;
        _clearAction = ClearEvent;
        _inputAction = ServeInputs;

        _ovf = new InterruptConfig(
            address: _config.OverflowInterrupt,
            enableRegister: _config.TIMSK,
            enableMask: _config.TOIE1,
            flagRegister: _config.TIFR,
            flagMask: _config.TOV1);
        _ocfa = new InterruptConfig(
            address: _config.ComparatorAInterrupt,
            enableRegister: _config.TIMSK,
            enableMask: _config.OCIE1A,
            flagRegister: _config.TIFR,
            flagMask: _config.OCF1A);
        _ocfb = new InterruptConfig(
            address: _config.ComparatorBInterrupt,
            enableRegister: _config.TIMSK,
            enableMask: _config.OCIE1B,
            flagRegister: _config.TIFR,
            flagMask: _config.OCF1B);

        _flagActions = [() => FlagEvent(0), () => FlagEvent(1), () => FlagEvent(2), () => FlagEvent(3), () => FlagEvent(4), () => FlagEvent(5)];
        cpu.Mmio.Data[_config.OCR1C] = 0xff;
        cpu.OnPeripheralReset += Reset;

        cpu.Mmio.RegisterRead(_config.TCNT1, _ =>
        {
            Count(false);
            var tcnt = SynchronisedTcnt();
            if (Frozen) return tcnt;
            return _cpu.Mmio.Data[_config.TCNT1] = tcnt;
        });

        // "The registers TCCR1, GTCCR, OCR1A, OCR1B, and OCR1C can be read back right after writing the register":
        // the register takes the value at once, the counter through the input synchronisation, see Synchronise
        cpu.Mmio.RegisterWrite(_config.TCNT1, (value, _, _, _) => Frozen || Synchronise(TCNT1Input, value, false));
        cpu.Mmio.RegisterWrite(_config.OCR1A, (value, _, _, _) => Frozen || Synchronise(OCR1AInput, value, false));
        cpu.Mmio.RegisterWrite(_config.OCR1B, (value, _, _, _) => Frozen || Synchronise(OCR1BInput, value, false));
        cpu.Mmio.RegisterWrite(_config.OCR1C, (value, _, _, _) => Frozen || Synchronise(OCR1CInput, value, false));
        cpu.Mmio.RegisterWrite(_config.TCCR1, (value, _, _, _) => Frozen || Synchronise(TCCR1Input, value, false));

        cpu.Mmio.RegisterWrite(_config.GTCCR, (value, oldValue, _, _) =>
        {
            if (Frozen)
            {
                // Timer/Counter0's TSM and PSR0 still take the write, as that timer's hook stores them
                var psr0 = (value & TSM) != 0 ? PSR0 : 0;
                _cpu.Mmio.Data[_config.GTCCR] = (byte)((value & (TSM | psr0)) | (oldValue & GtccrMine));
                return true;
            }
            // FOC1x and PSRx are strobes and always read as zero, but TSM keeps PSR0 set for Timer0.
            var strobes = FOC1A | FOC1B | PSR1 | ((value & TSM) != 0 ? 0 : PSR0);
            _cpu.Mmio.Data[_config.GTCCR] = (byte)(value & ~strobes);
            return Synchronise(GTCCRInput, value, true);
        });

        if (_config.PLLCSR != 0)
        {
            // "Both internal RC oscillator and PLL are switched off in power down and stand-by sleep modes"
            // (Internal PLL for Fast Peripheral Clock Generation): this clock stands still in those modes, and
            // a PLL that was locked has to lock again once the chip is awake
            _pllClock = cpu.CreateClockGate(ClockKind.Adc);
            cpu.OnSleep += _ =>
            {
                if (!_pllClock.Running) _pllLockCycle = _pllClock.Cycles + _clockFrequency / 10_000;
            };

            cpu.Mmio.RegisterWrite(_config.PLLCSR, (value, oldValue, _, _) =>
            {
                // PCKE and PLLE always set, and "low speed mode is not implemented in ATtiny15 compatibility mode"
                if (_attiny15) return true;
                var plle = (value & PLLE) != 0 || _pllSystemClock;
                if (plle && (oldValue & PLLE) == 0)
                {
                    // "The steady state is obtained within 100 us" (PLLCSR, PLOCK), counted from the landing of the
                    // write: the text gives no cycle, so by the rule
                    _pllLockCycle = _pllClock.Cycles + (_cpu.EventCycle - _cpu.Cycles) + _clockFrequency / 10_000;
                }

                // PCKE "can only be set, if the PLL has been enabled earlier"
                var pcke = plle && (value & PCKE) != 0 && (oldValue & PLLE) != 0;
                // "Note, that LSM can not be set if PLLCLK is used as system clock"
                var lsm = _pllSystemClock ? 0 : value & LSM;
                var newValue = (byte)(lsm | (pcke ? PCKE : 0) | (plle ? PLLE : 0));
                var clockChanged = (newValue & (PCKE | LSM)) != (oldValue & (PCKE | LSM)) && (pcke || (oldValue & PCKE) != 0);
                if (clockChanged) Count(false);
                _cpu.Mmio.Data[_config.PLLCSR] = newValue;
                if (clockChanged) UpdateDivider();
                return true;
            });

            cpu.Mmio.RegisterRead(_config.PLLCSR, _ =>
            {
                var value = (byte)(_cpu.Mmio.Data[_config.PLLCSR] & ~PLOCK);
                return (value & PLLE) != 0 && (_pllSystemClock || _pllClock!.Cycles >= _pllLockCycle) ? (byte)(value | PLOCK) : value;
            });
        }

        // The dead time generator is part of this timer: frozen with it
        foreach (var deadTime in new[] { _config.DTPS1, _config.DT1A, _config.DT1B })
        {
            if (deadTime != 0) cpu.Mmio.RegisterWrite(deadTime, (_, _, _, _) => Frozen);
        }

        // TIFR as read: the flags that have come through the output synchronisation by now
        cpu.Mmio.RegisterRead(_config.TIFR, address =>
        {
            SettleFlags();
            return _cpu.Mmio.Data[address];
        });

        // TIFR and TIMSK are shared with Timer0: only touch the TC1 bits.
        cpu.Mmio.RegisterWrite(_config.TIFR, (value, oldValue, _, mask) =>
        {
            // A hook that ran before this one may have overwritten the whole register. The flags that have come
            // through the output synchronisation by now count as set before the write, those whose clear has come
            // through as clear
            var mine = _config.TOV1 | _config.OCF1A | _config.OCF1B;
            var arrived = SettleFlags(out var cleared);
            _cpu.Mmio.Data[_config.TIFR] =
                (byte)((_cpu.Mmio.Data[_config.TIFR] & ~mine) | ((oldValue | arrived) & ~cleared & mine));
            if (Frozen) return true;
            var written = value & mask & mine;
            if (written != 0) ClearFlags(written);
            return true;
        });

        cpu.Mmio.RegisterWrite(_config.TIMSK, (value, oldValue, address, _) =>
        {
            if (Frozen)
            {
                // Shared with Timer/Counter0: the others' bits take the write. shortcut: as in TimerPeripheral, a
                // write the hooks before this one left equal to the old value is taken as not yet stored
                var mine = _config.TOIE1 | _config.OCIE1A | _config.OCIE1B;
                var data = _cpu.Mmio.Data[address];
                var written = data == oldValue ? value : data;
                _cpu.Mmio.Data[address] = (byte)((written & ~mine) | (oldValue & mine));
                return true;
            }
            _cpu.UpdateInterruptEnable(_ovf, value);
            _cpu.UpdateInterruptEnable(_ocfa, value);
            _cpu.UpdateInterruptEnable(_ocfb, value);
            // RaiseFlag arranged no request for a flag whose interrupt was off: one enabled now while the flag is still
            // in the output synchronisation requests on the cycle it would have, a cycle after the flag reaches TIFR
            for (var flag = 0; flag < 3; flag++)
            {
                if ((value & ~oldValue & Flag(flag).EnableMask) == 0) continue;
                // A flag set while its clear is on its way requests until the clear comes through, as it reads set
                // until then (SettleFlags withdraws the request with it)
                if (_tifrFirst[flag] != ulong.MaxValue) Arrange(3 + flag, _tifrFirst[flag] + 1);
            }
            return false;
        });
    }

    // The ATtiny15 compatibility mode (CKSEL = 0011), chapter 13 "8-bit Timer/Counter1 in ATtiny15 Mode"
    private bool _attiny15;
    private const ulong Attiny15PckPerCk = 16;

    /// <summary>
    /// The ATtiny15 compatibility mode, which the low fuse selects (CKSEL = 0011): "When selected the ATtiny15
    /// compatibility mode provides an ATtiny15 backward compatible prescaler and Timer/Counter". The clock select
    /// table becomes the ATtiny15's, with the fast clock at sixteen times the CPU clock; PCKE and PLLE are always set,
    /// there is no low speed mode and no channel B. Set by <see cref="SelfProgrammingPeripheral"/>, through the board.
    /// </summary>
    public bool Attiny15Mode
    {
        get => _attiny15;
        set
        {
            if (value == _attiny15) return;
            Count(false);
            _attiny15 = value;
            if (_config.PLLCSR != 0)
            {
                // "The bit PCKE is always set in the ATtiny15 compatibility mode", "The PLL is always enabled": it starts
                // with the mode and locks within 100 us. Leaving the mode is a new fuse setting: PLLCSR at its reset value
                _cpu.Mmio.Data[_config.PLLCSR] = value ? (byte)(PCKE | PLLE) : (byte)0;
                if (value && _pllClock != null) _pllLockCycle = _pllClock.Cycles + _clockFrequency / 10_000;
            }
            UpdateDivider();
            UpdateCompConfig();
        }
    }

    private bool _pllSystemClock;

    /// <summary>
    /// The PLL is the system clock (CKSEL = 0001): "If PLL is selected as a system clock source the value for this bit
    /// [PLLE] is always 1". The PLL runs before the CPU does, so PLOCK reads one too: the start-up from reset with this
    /// clock is 4 ms or more (Table 6-5), past the "steady state ... within 100 us". Set by
    /// <see cref="SelfProgrammingPeripheral"/>, through the board.
    /// </summary>
    public bool PllSystemClock
    {
        get => _pllSystemClock;
        set
        {
            if (value == _pllSystemClock) return;
            Count(false);
            _pllSystemClock = value;
            // A new fuse setting: PLLCSR at its reset value, PLLE one with the PLL as the system clock
            if (_config.PLLCSR != 0 && !_attiny15) _cpu.Mmio.Data[_config.PLLCSR] = value ? (byte)PLLE : (byte)0;
            UpdateDivider();
        }
    }

    // TCCR1 and GTCCR as the counter sees them, through the input synchronisation registers
    private byte _tccr1;
    private byte _gtccr;
    private byte Tccr1 => _tccr1;
    private byte Gtccr => _gtccr;

    // Figure 12-2, "Timer/Counter 1 Synchronization Register Block Diagram": the I/O registers reach the counter
    // through the input synchronisation registers, and TCNT1, OCF1A, OCF1B and TOV1 come back through the output
    // ones. Synchronous mode: "1/2 CK Delay, 1 CK Delay" in, "1 CK Delay, 1/2 CK Delay" out; asynchronous (PCK)
    // mode: "1..2 PCK Delay, 1 PCK Delay" in, "~1 CK Delay, No Delay" out. Counted with the rule of the port: a write
    // lands on the clock edge that ends its cycle W, and a read sees what its cycle's last edge left (half way
    // through the cycle included), as OUT, NOP, IN shows on PINx.
    // CK, in: on the input register at W + 1/2 past that edge, in the counter on the first edge 1 CK later, the
    // edge that starts W + 3: the counter clocks from W + 3 use it. Out: the count of the edge that starts T is
    // in the output register on the next edge and readable 1/2 CK later, mid T + 1: an IN in T + 1 sees it, the
    // count one cycle old. The round trip is three clocks: OUT TCNT1 in W, then IN in W + 4. A flag is in TIFR
    // for a read in T + 1 too; an interrupt request is taken on a clock edge, the one that starts T + 2.
    // PCK, in: two to three PCK periods after W + 1, inside that cycle ("the system clock frequency must be lower
    // than one third of the PCK frequency"): from W + 2, rounded up to a whole cycle. Out: about one CK, which a
    // read at the end of the cycle the counter moved in covers: no whole cycle for TCNT1 and TIFR, one for the
    // interrupt request.
    // "The clocking system of the Timer/Counter1 is always synchronous in the ATtiny15 compatibility mode" and its
    // Figure 13-2 gives the PCK delays for both rows: the PCK numbers whatever the clock select
    private bool Pck => _attiny15 || (Pllcsr & PCKE) != 0;
    private int InputDelay => Pck ? 1 : 2;
    private int ReadDelay => Pck ? 0 : 1;
    private int RequestDelay => Pck ? 1 : 2;

    private const byte TCNT1Input = 0, OCR1AInput = 1, OCR1BInput = 2, OCR1CInput = 3, TCCR1Input = 4, GTCCRInput = 5;
    private const int InputCapacity = 8;
    private readonly byte[] _inputRegister = new byte[InputCapacity];
    private readonly byte[] _inputValue = new byte[InputCapacity];
    private readonly ulong[] _inputDue = new ulong[InputCapacity];
    private int _inputHead;
    private int _inputCount;
    private ClockEventHandle _inputEvent;
    private readonly Action _inputAction;

    // Queues a write for the counter; returns what the write hook returns (true: the hook stored the register)
    private bool Synchronise(byte register, byte value, bool stored)
    {
        // shortcut: more writes on their way than any program makes; the oldest reaches the counter early
        if (_inputCount == InputCapacity) ApplyInput();
        var tail = (_inputHead + _inputCount) & (InputCapacity - 1);
        _inputRegister[tail] = register;
        _inputValue[tail] = value;
        // A write never overtakes the one before it, even across a change of clock that shortens the delay
        var due = Now + (ulong)InputDelay;
        if (_inputCount > 0) due = Math.Max(due, _inputDue[(tail - 1) & (InputCapacity - 1)]);
        _inputDue[tail] = due;
        if (++_inputCount == 1) _inputEvent = At(_inputAction, due);
        if (register == TCCR1Input) _cpu.Mmio.Data[_config.TCCR1] = value;
        return stored || register == TCCR1Input;
    }

    private void ServeInputs()
    {
        var now = Now;
        while (_inputCount > 0 && _inputDue[_inputHead] <= now) ApplyInput();
        if (_inputCount > 0) _inputEvent = At(_inputAction, _inputDue[_inputHead]);
    }

    // The write as the counter takes it, what the register hooks did at once before the synchronisation was modelled
    private void ApplyInput()
    {
        var register = _inputRegister[_inputHead];
        var value = _inputValue[_inputHead];
        _inputHead = (_inputHead + 1) & (InputCapacity - 1);
        _inputCount--;
        switch (register)
        {
            case TCNT1Input:
                // The counter runs on with its old count up to now: a write that reaches it late must not lose
                // the matches of the clocks before it
                Count(false);
                _tcntNext = value;
                _tcntUpdated = true;
                // In the counter on the clock edge after the input synchronisation: the next cycle
                _tcntLandsAt = (Now + 1) * _cycleUnits;
                _cpu.CancelClockEvent(_countEvent);
                _countEvent = At(_countAction, Now + 1);
                break;
            case OCR1AInput:
                Count(false);
                _ocrANext = value;
                if (!PwmA) _ocrA = value;
                Reschedule();
                break;
            case OCR1BInput:
                Count(false);
                _ocrBNext = value;
                if (!PwmB) _ocrB = value;
                Reschedule();
                break;
            case OCR1CInput:
                Count(false);
                if (value != _ocrC) _writtenToTop = _tcnt == value;
                _ocrC = value;
                Reschedule();
                break;
            case TCCR1Input:
                // Bring the counter up to date with the old mode before the new one applies.
                Count(false);
                _tccr1 = value;
                UpdateDivider();
                UpdateCompConfig();
                break;
            default:
                Count(false);
                if ((value & PSR1) != 0)
                {
                    // Through the input synchronisation, PSR1 reaches the prescaler where a written TCNT1 reaches the
                    // counter, on the next clock edge, and the prescaler holds zero through that cycle as a written
                    // counter holds its value ("A CPU write overrides (has priority over) all counter clear or count
                    // operations"): its first tick is N clocks after that edge. On PCK the first edge after it counts
                    _prescalerEpoch = Now + 1;
                    _lastUnit = _prescalerEpoch * _cycleUnits;
                }
                _gtccr = (byte)(value & ~(FOC1A | FOC1B | PSR1));
                UpdateCompConfig();
                if ((value & FOC1A) != 0) ForceCompare(true);
                if ((value & FOC1B) != 0) ForceCompare(false);
                Reschedule();
                break;
        }
    }

    // TCNT1 as the output synchronisation register holds it: on CK the count of the cycle before, which differs from
    // the counter's only in a cycle with a clock (or a TCNT1 write reaching the counter) of its own; on PCK the count
    private int _beforeNow;
    // The last wrap to BOTTOM: from which count, on which unit
    private int _wrapFrom;
    private ulong _wrapUnit = ulong.MaxValue;
    // The unit from which a TCNT1 write that reached the input synchronisation is the count
    private ulong _tcntLandsAt;
    private ulong _beforeNowUnit = ulong.MaxValue;

    private byte SynchronisedTcnt()
    {
        if (ReadDelay == 0 || _beforeNowUnit != Now * _cycleUnits) return (byte)_tcnt;
        return (byte)_beforeNow;
    }

    // The counter some clocks later, with its wraps at TOP (or at 0xFF from above TOP)
    private int Forward(int t, long clocks)
    {
        var top = Top;
        if (t > top || t == top && _writtenToTop && clocks > 0)
        {
            var toWrap = 0xff - t;
            if (clocks <= toWrap) return t + (int)clocks;
            clocks -= toWrap + 1;
            t = 0;
        }
        return (int)((t + clocks) % (top + 1));
    }

    // The flags come out through the output synchronisation too: in TIFR ReadDelay cycles after the counter clock
    // that sets them, as an interrupt request RequestDelay cycles after it. One clock event per flag and phase serves
    // every raise: it fires on the first, and again on the latest if a later one came meanwhile
    private readonly ClockEventHandle[] _flagEvents = new ClockEventHandle[6];
    private readonly ulong[] _flagDue = new ulong[6];
    private readonly Action[] _flagActions;

    private void RaiseFlag(int flag, ulong unit)
    {
        var cycle = (unit + _cycleUnits - 1) / _cycleUnits;
        ArriveInTifr(flag, cycle + (ulong)ReadDelay);
        // A request only matters while its interrupt is enabled: a TIMSK write that enables it later finds the
        // flag set and requests then (Cpu.UpdateInterruptEnable), so a disabled one needs no event
        var config = Flag(flag);
        if ((_cpu.Mmio.Data[config.EnableRegister] & config.EnableMask) != 0) Arrange(3 + flag, cycle + (ulong)RequestDelay);
    }

    // Whether the event of a slot is pending, kept here: a PWM at PCK raises flags several times per CPU cycle
    private readonly bool[] _flagPending = new bool[6];

    // A flag on its way to TIFR needs no event: nobody sees TIFR but through a read or a write of it, or the request
    // of an enabled interrupt, and each of those settles what has arrived by then. First and last cycle a flag of
    // those still on their way arrives; ulong.MaxValue for none
    private readonly ulong[] _tifrFirst = [ulong.MaxValue, ulong.MaxValue, ulong.MaxValue];
    private readonly ulong[] _tifrLast = new ulong[3];
    // The first of _tifrFirst
    private ulong _tifrNext = ulong.MaxValue;

    private void ArriveInTifr(int flag, ulong cycle)
    {
        // Counted late, a flag that would have arrived before a clear that has already come through: cleared
        if (cycle < _lastLanding && cycle < _clearedBefore[flag]) return;
        if (cycle <= Now)
        {
            SetTifrBit(flag);
            return;
        }
        if (_tifrFirst[flag] == ulong.MaxValue) _tifrFirst[flag] = cycle;
        _tifrLast[flag] = cycle;
        if (cycle < _tifrNext) _tifrNext = cycle;
        // Already set, the arrival changes nothing in the array; already pending, the event is there
        if (_arrivalPending || (_cpu.Mmio.Data[_config.TIFR] & Flag(flag).FlagMask) != 0) return;
        ArrangeArrival();
    }

    // A host reads TIFR from the data array, not through the hook: a flag that goes from clear to set has to be put
    // there on its cycle. One clock event serves that, and only when such a flag is on its way: a flag already set
    // in TIFR changes nothing when another of its kind arrives, so a PWM whose flags nobody clears needs one event
    // per flag and no more
    private bool _arrivalPending;
    private ClockEventHandle _arrivalEvent;
    private readonly Action _arrivalAction;

    private void ArrangeArrival()
    {
        if (_arrivalPending || _tifrNext == ulong.MaxValue) return;
        var tifr = _cpu.Mmio.Data[_config.TIFR];
        var due = ulong.MaxValue;
        for (var flag = 0; flag < 3; flag++)
        {
            if ((tifr & Flag(flag).FlagMask) == 0 && _tifrFirst[flag] < due) due = _tifrFirst[flag];
        }
        if (due == ulong.MaxValue) return;
        _arrivalPending = true;
        _arrivalEvent = At(_arrivalAction, Math.Max(due, Now + 1));
    }

    private void ArrivalEvent()
    {
        _arrivalPending = false;
        SettleFlags();
        ArrangeArrival();
    }

    // A one written to a flag reaches the counter through the input synchronisation registers and comes back through
    // the output ones (Figure 12-2: OCF1A_SI, OCF1B_SI, TOV1_SI, then OCF1A_SO, OCF1B_SO, TOV1_SO): "The read back values
    // are delayed for the Timer/Counter1 (TCNT1) register and flags (OCF1A, OCF1B, and TOV1), because of the input and
    // output synchronization" (12.2), and a flag "is cleared, after synchronization clock cycle, by writing a logic one"
    // (12.3.8). The clear is in the counter when a TCNT1 written in the same cycle would be, and TIFR reads it as late
    // as TCNT1 reads that write back: on CK from the fourth cycle after the hook, on PCK from the second. A flag the
    // counter sets from the cycle the clear reaches it on stays set. Clears on their way, in order
    private const int ClearCapacity = 8;
    private readonly byte[] _clearMask = new byte[ClearCapacity];
    private readonly ulong[] _clearAt = new ulong[ClearCapacity];
    private int _clearHead;
    private int _clearCount;
    // Per flag, the cycle TIFR reads the last clear to have come through from: an arrival before it was cleared by it
    private readonly ulong[] _clearedBefore = new ulong[3];
    // The latest cycle a clear on its way reads from, so that a flag set later than every clear needs no look at them
    private ulong _lastLanding;
    private bool _clearPending;
    private ClockEventHandle _clearEvent;
    private readonly Action _clearAction;

    private void ClearFlags(int written)
    {
        var now = Now;
        var landing = now + (ulong)InputDelay + 1;
        var at = landing + (ulong)ReadDelay;
        // A clear never overtakes the one before it, even across a change of clock that shortens the delay
        if (_clearCount > 0) at = Math.Max(at, _clearAt[(_clearHead + _clearCount - 1) & (ClearCapacity - 1)]);
        // shortcut: more clears on their way than any program makes; the oldest comes through early
        if (_clearCount == ClearCapacity)
        {
            _clearAt[_clearHead] = now;
            SettleFlags();
        }
        var tail = (_clearHead + _clearCount) & (ClearCapacity - 1);
        _clearMask[tail] = (byte)written;
        _clearAt[tail] = at;
        _clearCount++;
        // The request stays until the clear comes through: "When the I-bit in SREG, OCIE1A, and OCF1A are set (one), the
        // Timer/Counter1 A compare match interrupt is executed" (12.3.8), and the flag is set until then
        _lastLanding = at;
        if (!_clearPending)
        {
            _clearPending = true;
            _clearEvent = At(_clearAction, _clearAt[_clearHead]);
        }
    }


    // A host reads TIFR from the data array: the clear is put there on its cycle
    private void ClearEvent()
    {
        _clearPending = false;
        SettleFlags();
        ArrangeArrival();
        if (_clearCount == 0) return;
        _clearPending = true;
        _clearEvent = At(_clearAction, Math.Max(_clearAt[_clearHead], Now + 1));
    }

    private void SetTifrBit(int flag)
    {
        var config = Flag(flag);
        _cpu.Mmio.Data[config.FlagRegister] |= (byte)config.FlagMask;
    }

    // With no clear on its way, only the arrivals: the case on every count of a PWM
    private int SettleFlags() => _clearCount == 0 ? SettleArrivals(Now) : SettleFlags(out _);

    // Puts in TIFR the flags whose cycle has come, and takes out those whose clear has; returns the bits set, and in
    // cleared those cleared and not set again since
    private int SettleFlags(out int cleared)
    {
        cleared = 0;
        var arrived = 0;
        while (_clearCount > 0 && _clearAt[_clearHead] <= Now)
        {
            var at = _clearAt[_clearHead];
            var mask = _clearMask[_clearHead];
            _clearHead = (_clearHead + 1) & (ClearCapacity - 1);
            _clearCount--;
            // What arrived before the clear came through, then the clear, then what arrives with it or after
            arrived |= SettleArrivals(at - 1);
            _cpu.Mmio.Data[_config.TIFR] &= (byte)~mask;
            arrived &= ~mask;
            cleared |= mask;
            for (var flag = 0; flag < 3; flag++)
            {
                if ((mask & Flag(flag).FlagMask) == 0) continue;
                _clearedBefore[flag] = at;
                // The flag reads clear from here, and its request goes with it
                _cpu.ClearInterrupt(Flag(flag), false);
            }
        }
        var later = SettleArrivals(Now);
        cleared &= ~later;
        return arrived | later;
    }

    private int SettleArrivals(ulong now)
    {
        // Nothing on its way has arrived yet: the case on every count of a PWM
        if (_tifrNext > now) return 0;
        var arrived = 0;
        for (var flag = 0; flag < 3; flag++)
        {
            if (_tifrFirst[flag] > now) continue;
            SetTifrBit(flag);
            arrived |= Flag(flag).FlagMask;
            // shortcut: of several on their way only the first and the last are kept; one cleared in between and
            // set again by a middle one is seen set again only from the last
            _tifrFirst[flag] = _tifrLast[flag] > now ? _tifrLast[flag] : ulong.MaxValue;
        }
        _tifrNext = Math.Min(_tifrFirst[0], Math.Min(_tifrFirst[1], _tifrFirst[2]));
        return arrived;
    }

    private void Arrange(int slot, ulong due)
    {
        if (_flagPending[slot])
        {
            if (due > _flagDue[slot]) _flagDue[slot] = due;
            return;
        }
        if (due <= Now)
        {
            Perform(slot);
            return;
        }
        _flagDue[slot] = due;
        _flagPending[slot] = true;
        _flagEvents[slot] = At(_flagActions[slot], due);
    }

    private void FlagEvent(int slot)
    {
        _flagPending[slot] = false;
        Perform(slot);
        if (_flagDue[slot] <= Now) return;
        _flagPending[slot] = true;
        _flagEvents[slot] = At(_flagActions[slot], _flagDue[slot]);
    }

    private InterruptConfig Flag(int flag) => flag == 0 ? _ovf : flag == 1 ? _ocfa : _ocfb;

    // The cycle of this timer's clock that what runs now belongs to: in a clock event the event's own cycle, which the
    // instruction it fell due in has passed when a two-cycle or longer instruction ran (Cpu.EventCycle); in a register
    // hook and for the host the cycle in progress, from which the synchronisation and the clears are counted
    private ulong Now
    {
        get
        {
            var served = _cpu.ServedEventCycle;
            return served == ulong.MaxValue ? _clock.Cycles : _clock.Cycles - (_cpu.Cycles - served);
        }
    }

    // A clock event of this timer at a cycle of its clock, which may have passed by the time a late event schedules it:
    // it is then served with the others that are due, at its own cycle
    private ClockEventHandle At(Action action, ulong due)
    {
        var ahead = (long)due - (long)_clock.Cycles;
        return ahead >= 1
            ? _cpu.ScheduleClockEvent(action, (int)Math.Min(ahead, int.MaxValue), _clock)
            : _cpu.ScheduleClockEventAt(action, (ulong)((long)_cpu.Cycles + ahead), _clock);
    }

    private void Perform(int slot)
    {
        // The request of an enabled interrupt (slots 3 to 5); a one written to TIFR in between cleared it: no request
        SettleFlags();
        var flag = Flag(slot % 3);
        if ((_cpu.Mmio.Data[flag.FlagRegister] & flag.FlagMask) != 0) _cpu.SetInterruptFlag(flag);
    }

    private int Pllcsr => _config.PLLCSR != 0 ? _cpu.Mmio.Data[_config.PLLCSR] : 0;
    private int CS => Tccr1 & CS_MASK;
    private bool CtcMode => (Tccr1 & CTC1) != 0;
    private bool PwmA => (Tccr1 & PWM1A) != 0;
    // In the ATtiny15 compatibility mode "the Output Compare functions are operational with OCR1A only": no channel B.
    // And in its PWM mode COM1A = 01 leaves OC1A "not connected" (Table 13-1), with no inverted output
    private bool PwmB => !_attiny15 && (Gtccr & PWM1B) != 0;
    private int ComA => _attiny15 && PwmA && (Tccr1 & 0x30) == 0x10 ? 0 : (Tccr1 >> 4) & 0x3;
    private int ComB => _attiny15 ? 0 : (Gtccr >> 4) & 0x3;

    /// <summary>TOP is OCR1C in CTC and PWM modes, 0xFF otherwise.</summary>
    private int Top => CtcMode || PwmA || PwmB ? _ocrC : 0xff;

    /// <summary>
    /// The CPU clock in Hz (8 MHz by default). The PLL runs from the 8 MHz RC oscillator whatever
    /// the system clock is, so with PCKE set this sets how many timer clocks a CPU cycle lasts.
    /// </summary>
    public uint ClockFrequency
    {
        get => _clockFrequency;
        set
        {
            if (value == _clockFrequency) return;
            Count(false);
            _clockFrequency = value;
            if ((Pllcsr & PCKE) != 0) UpdateDivider();
        }
    }

    private uint _rcOscillatorFrequency = 8_000_000;

    /// <summary>
    /// The RC oscillator the PLL is locked on, in Hz (8 MHz by default): "adjusting the RC oscillator via OSCCAL register
    /// will adjust the fast peripheral clock at the same time" (6.1.5). PCK is eight times it, four times with LSM
    /// (Figure 6-2). shortcut: "the fast peripheral clock frequency saturates at 85 MHz (worst case)" above an 8 MHz
    /// oscillator is not modelled; the PLL is taken as locked at any OSCCAL.
    /// </summary>
    public uint RcOscillatorFrequency
    {
        get => _rcOscillatorFrequency;
        set
        {
            if (value == _rcOscillatorFrequency) return;
            Count(false);
            _rcOscillatorFrequency = value;
            if ((Pllcsr & PCKE) != 0) UpdateDivider();
        }
    }

    public int DebugTCNT
    {
        get
        {
            Count(false);
            return _tcnt;
        }
    }

    public void Reset()
    {
        _clockUnits = 0;
        _lastUnit = 0;
        _prescalerEpoch = Now;
        _tcnt = 0;
        _tcntNext = 0;
        _tcntUpdated = false;
        _writtenToTop = false;
        _updateDivider = true;
        _ocrA = 0;
        _ocrB = 0;
        _ocrANext = 0;
        _ocrBNext = 0;
        _ocrC = 0xff;
        Array.Clear(_wave);
        Array.Clear(_connected);
        Array.Clear(_outputConfig);
        _oc = 0;
        _riseUnit[0] = _riseUnit[1] = ulong.MaxValue;
        _matchWaveUnit = ulong.MaxValue;
        _cpu.Mmio.Data[_config.TCCR1] = 0;
        _cpu.Mmio.Data[_config.GTCCR] = 0;
        _tccr1 = 0;
        _gtccr = 0;
        // The reset dropped the events that served them
        _inputCount = 0;
        _beforeNowUnit = ulong.MaxValue;
        Array.Clear(_flagPending);
        _clearCount = 0;
        _clearPending = false;
        Array.Clear(_clearedBefore);
        _lastLanding = 0;
        Array.Fill(_tifrFirst, ulong.MaxValue);
        _tifrNext = ulong.MaxValue;
        _arrivalPending = false;
        _cpu.Mmio.Data[_config.TCNT1] = 0;
        _cpu.Mmio.Data[_config.OCR1A] = 0;
        _cpu.Mmio.Data[_config.OCR1B] = 0;
        _cpu.Mmio.Data[_config.OCR1C] = 0xff;
        // "Initial value ... 0/1": PLLE resets to one with the PLL as the system clock
        if (_config.PLLCSR != 0) _cpu.Mmio.Data[_config.PLLCSR] = _attiny15 ? (byte)(PCKE | PLLE) : _pllSystemClock ? (byte)PLLE : (byte)0;
    }

    public void Count(bool reschedule)
    {
        // A host that looks at Mmio.Data sees the flags that have arrived by the timer's last event
        SettleFlags();
        var now = Now * _cycleUnits;
        var clockNow = false;
        ulong pending = 0;
        var landing = _tcntUpdated && now >= _tcntLandsAt;

        if (_clockUnits != 0 && now >= _lastUnit + _clockUnits)
        {
            var clocks = (now - _lastUnit) / _clockUnits;
            var from = _lastUnit;
            _lastUnit += clocks * _clockUnits;
            clockNow = _lastUnit == now;
            pending = clocks;

            // A CPU write to TCNT1 has priority over the counts that go by until it lands
            if (!landing)
            {
                Advance(clocks, from);
                // The count before the clock of this cycle, what TCNT1 reads in it on CK (see SynchronisedTcnt): on CK
                // that clock moved the counter by one, or wrapped it to BOTTOM
                if (clockNow) _beforeNow = _tcnt == 0 && _wrapUnit == now ? _wrapFrom : _tcnt - 1;
            }
        }

        if (landing)
        {
            // The old count, had it run on to the clock before this cycle's, is what TCNT1 reads in this cycle
            _beforeNow = Forward(_tcnt, (long)(clockNow ? pending - 1 : pending));
            clockNow = true;
            _tcnt = _tcntNext;
            _tcntUpdated = false;
            // A write of $00 is no wrap: Bottom does not run, so OC1x keeps its level. Tables 12-1 and 13-1 say "Set when
            // TCNT1 = $00", which names the count, not how it got there, but no sentence says a write moves OC1x, and a
            // write to a compare value "does not generate a compare match": the model leaves the output alone
            // Also a TCNT1 write of the count it stands at: the write, not a count, makes it equal to OCR1C
            _writtenToTop = _tcnt == _ocrC;
        }

        if (clockNow) _beforeNowUnit = now;

        if (_updateDivider)
        {
            var divider = _config.Dividers.Length > CS ? _config.Dividers[CS] : 0;
            ulong clockUnits = 1;
            var oldCycleUnits = _cycleUnits;
            var oldTckUnits = _tckUnits;
            _cycleUnits = 1;
            if (_attiny15)
            {
                Attiny15Clock(out clockUnits, out divider);
            }
            else if ((Pllcsr & PCKE) != 0 && _clockFrequency != 0)
            {
                // "fast 64 MHz (or 32 MHz in Low Speed Mode) PCK clock is used as Timer/Counter1 clock source": eight
                // times the RC oscillator, or eight times half of it with LSM
                var pck = (ulong)_rcOscillatorFrequency * ((Pllcsr & LSM) != 0 ? 4UL : 8UL);
                var gcd = Gcd(pck, _clockFrequency);
                _cycleUnits = pck / gcd;
                clockUnits = _clockFrequency / gcd;
            }

            _tckUnits = clockUnits;
            _clockUnits = clockUnits * (ulong)divider;
            // The dead time generator counts the Timer/Counter1 clock itself, "PCK or CK" ahead of CS13:0 (14.1.1), so a new
            // clock select leaves an edge it holds back to come on time. shortcut: when PCKE, LSM or the ATtiny15 mode change
            // the clock itself, an edge still held back by the dead time or the match lands at once
            if (_cycleUnits != oldCycleUnits || _tckUnits != oldTckUnits)
            {
                ApplyMatchWave(ulong.MaxValue - 1);
                ApplyRise(0, ulong.MaxValue - 1);
                ApplyRise(1, ulong.MaxValue - 1);
            }
            // The prescaler is one free-running counter and CS13:0 pick a tap of it: a write to TCCR1 does not
            // restart it, so the next count comes on the next edge of the tap, counted from the last reset
            var epoch = _prescalerEpoch * _cycleUnits;
            _lastUnit = divider != 0 ? epoch + (Now * _cycleUnits - epoch) / _clockUnits * _clockUnits : 0;
            _updateDivider = false;
            // The TCCR1 write that asked for the new divider queued a count of its own: keep one
            _cpu.CancelClockEvent(_countEvent);
            Schedule();
            return;
        }

        ApplyMatchWave(now);
        ApplyRise(0, now);
        ApplyRise(1, now);
        if (reschedule)
        {
            Schedule();
        }
    }

    /// <summary>
    /// Moves the counter over <paramref name="clocks"/> timer clocks, the first of which follows
    /// the clock at <paramref name="unit"/>, with every compare match and wrap on the way.
    /// </summary>
    private void Advance(ulong clocks, ulong unit)
    {
        var top = Top;
        var period = (ulong)(top + 1);
        while (clocks > 0)
        {
            var t = _tcnt;
            // Past TOP (TCNT1 written above OCR1C), or written to it, the counter only wraps at 0xFF.
            var wrapAt = t > top || t == top && _writtenToTop ? 0xff : top;
            _writtenToTop = false;
            var toWrap = (ulong)(wrapAt - t);
            if (clocks <= toWrap)
            {
                _tcnt = t + (int)clocks;
                Up(t, _tcnt, top, unit);
                return;
            }

            _tcnt = wrapAt;
            Up(t, wrapAt, top, unit);
            clocks -= toWrap + 1;
            unit += (toWrap + 1) * _clockUnits;
            _tcnt = 0;
            _wrapFrom = wrapAt;
            _wrapUnit = unit;
            Wrap(unit, wrapAt == 0xff);
            // With OCR1C = $00 the counter reaches OCR1C by going back to $00, on every clock: the new value counts
            // from the next one, as it does from the clock after TOP otherwise
            if (top == 0) Latch();

            // Two whole periods from BOTTOM change nothing: skip pairs, but walk the last two
            var periods = clocks / period;
            if (periods >= 4)
            {
                var skip = ((periods - 2) & ~1UL) * period;
                clocks -= skip;
                unit += skip * _clockUnits;
            }
        }
    }

    /// <summary>The counts from <paramref name="from"/> (at <paramref name="unit"/>) up to <paramref name="to"/>, without a wrap.</summary>
    private void Up(int from, int to, int top, ulong unit)
    {
        // "A compare match does only occur if Timer/Counter1 counts to the OCR1A value"
        if (from < _ocrA && _ocrA <= to) Match(true, unit + (ulong)(_ocrA - from) * _clockUnits);
        if (from < _ocrB && _ocrB <= to) Match(false, unit + (ulong)(_ocrB - from) * _clockUnits);

        // "The value is latched into OCR1A or OCR1B when the Timer/Counter reaches OCR1C"
        if (from < top && top <= to) Latch();
    }

    private void Latch()
    {
        if (PwmA) _ocrA = _ocrANext;
        if (PwmB) _ocrB = _ocrBNext;
    }

    /// <summary>The clock on which the counter goes back to BOTTOM.</summary>
    private void Wrap(ulong unit, bool overflow)
    {
        // TOV1 is set "when Timer/Counter1 counts from $FF to $00" in normal mode, and at the compare
        // match with OCR1C in PWM mode: the clear of CTC1 below 0xFF is not an overflow
        if (overflow || PwmA || PwmB) RaiseFlag(0, unit);

        Bottom(true, unit);
        if (!_attiny15) Bottom(false, unit);
    }

    private void Bottom(bool channelA, ulong unit)
    {
        if ((channelA ? _ocrA : _ocrB) == 0)
        {
            Match(channelA, unit);
            return;
        }

        var com = channelA ? ComA : ComB;
        if (com != 0 && (channelA ? PwmA : PwmB))
        {
            // Single slope PWM: the output takes its "bottom" level when the counter restarts
            SetWave(channelA, com != 3, unit);
        }
    }

    private void Match(bool channelA, ulong unit)
    {
        // No channel B in the ATtiny15 compatibility mode
        if (!channelA && _attiny15) return;
        RaiseFlag(channelA ? 1 : 2, unit);
        var com = channelA ? ComA : ComB;
        if (com == 0) return;

        if (channelA ? PwmA : PwmB)
        {
            // OCR1x = OCR1C holds the output at its BOTTOM level (Table 12-2). With OCR1x and OCR1C both $00 the table's
            // $00 row and its OCR1C row both apply and disagree; nothing in the text chooses, and the model takes the $00
            // row (here and in ApplyPwmLevel)
            var ocr = channelA ? _ocrA : _ocrB;
            if (ocr == Top && ocr != 0) return;
            // COM1x1:0 = 11 is the inverting mode
            if (_attiny15 && ocr != 0)
            {
                // "D = ((OCR1A + 1) x TTCK1 - TPCK) / ((OCR1C + 1) x TTCK1)": from BOTTOM, the level of the match
                // comes one PCK before the end of the timer clock in which the counter reaches OCR1A. OCR1A = $00
                // holds the output at its match level (Table 13-2), as in the normal mode
                _matchWaveUnit = unit + _clockUnits - 1;
                _matchWaveHigh = com == 3;
                return;
            }
            SetWave(channelA, com == 3, unit);
        }
        else
        {
            DriveCompareMatch(channelA, com);
        }
    }

    /// <summary>Schedules the count event for the next timer clock that sets a flag or moves a pin.</summary>
    private void Schedule()
    {
        var unit = Math.Min(Math.Min(_riseUnit[0], _riseUnit[1]), _matchWaveUnit);
        if (_clockUnits != 0)
        {
            var t = _tcnt;
            var top = Top;
            var wrapAt = t > top || t == top && _writtenToTop ? 0xff : top;
            var next = EagerScheduling ? t + 1 : wrapAt + 1;
            if (_ocrA > t && _ocrA < next) next = _ocrA;
            if (_ocrB > t && _ocrB < next) next = _ocrB;
            unit = Math.Min(unit, _lastUnit + (ulong)(next - t) * _clockUnits);
        }

        if (unit == ulong.MaxValue) return;
        _countEvent = At(_countAction, Math.Max((unit + _cycleUnits - 1) / _cycleUnits, Now + 1));
    }

    /// <summary>Applies a new clock source or prescaler tap on the next cycle.</summary>
    private void UpdateDivider()
    {
        _updateDivider = true;
        _cpu.CancelClockEvent(_countEvent);
        _countEvent = At(_countAction, Now + 1);
    }

    // Table 13-5: PCK, PCK/2, PCK/4, PCK/8 from the 3-bit prescaler, then CK, CK/2 ... CK/1024 from the 10-bit one. PCK
    // is 25.6 MHz and CK 1.6 MHz, the 6.4 MHz oscillator times four and divided by four: sixteen PCK periods to a CPU
    // cycle, whatever frequency the board gives the CPU
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private void Attiny15Clock(out ulong clockUnits, out int divider)
    {
        var cs = CS;
        _cycleUnits = Attiny15PckPerCk;
        clockUnits = cs <= 4 ? 1UL : Attiny15PckPerCk;
        divider = cs == 0 ? 0 : 1 << (cs <= 4 ? cs - 1 : cs - 5);
    }

    private static ulong Gcd(ulong a, ulong b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }

    /// <summary>Moves the count event after a write changed which clock comes next.</summary>
    private void Reschedule()
    {
        // A TCNT1 or TCCR1 write already queued a count for the next cycle, which schedules the rest
        if (_updateDivider || _tcntUpdated) return;
        _cpu.CancelClockEvent(_countEvent);
        Schedule();
    }

    private void ForceCompare(bool channelA)
    {
        var com = channelA ? ComA : ComB;
        var pwm = channelA ? PwmA : PwmB;
        if (!pwm && com != 0)
        {
            DriveCompareMatch(channelA, com);
        }
    }

    private void DriveCompareMatch(bool channelA, int com)
    {
        var mode = com switch
        {
            1 => PinOverrideMode.Toggle,
            2 => PinOverrideMode.Clear,
            3 => PinOverrideMode.Set,
            _ => PinOverrideMode.None,
        };
        if (mode == PinOverrideMode.None) return;
        var ch = channelA ? 0 : 1;
        var high = mode == PinOverrideMode.Set || mode == PinOverrideMode.Toggle && (_oc & (1 << ch)) == 0;
        SetOutput(ch, false, high);
    }

    private void SetOutput(int channel, bool inverted, bool high)
    {
        var bit = 1 << (inverted ? 2 + channel : channel);
        _oc = (byte)(high ? _oc | bit : _oc & ~bit);
        if (!_cpu.GpioByPort.TryGetValue(_config.ComparatorPort, out var port)) return;
        var pin = inverted
            ? channel == 0 ? _config.ComparatorPinAInverted : _config.ComparatorPinBInverted
            : channel == 0 ? _config.ComparatorPinA : _config.ComparatorPinB;
        // Timer/Counter0 drives PB0 and PB1 too: the port keeps this timer's override apart and ORs them
        port.SecondTimer = true;
        port.TimerOverridePin(pin, high ? PinOverrideMode.Set : PinOverrideMode.Clear);
        port.SecondTimer = false;
    }

    /// <summary>
    /// A new level of the PWM generator output at <paramref name="unit"/>. The dead time generator
    /// passes falling edges at once and holds back the rising edge of OC1x by DT1xH, and that of
    /// the inverted output by DT1xL, prescaled TC1 clocks.
    /// </summary>
    private void SetWave(bool channelA, bool high, ulong unit)
    {
        if (channelA) ApplyMatchWave(unit);
        var ch = channelA ? 0 : 1;
        ApplyRise(ch, unit);
        if (_wave[ch] == high) return;
        _wave[ch] = high;
        _riseUnit[ch] = ulong.MaxValue;
        var inverted = _connected[2 + ch];
        if (high)
        {
            if (inverted) SetOutput(ch, true, false);
        }
        else
        {
            SetOutput(ch, false, false);
            if (!inverted) return;
        }

        var deadTimeRegister = channelA ? _config.DT1A : _config.DT1B;
        var deadTime = deadTimeRegister != 0 ? _cpu.Mmio.Data[deadTimeRegister] : 0;
        var ticks = high ? deadTime >> 4 : deadTime & 0xf;
        if (ticks == 0)
        {
            SetOutput(ch, !high, true);
            return;
        }

        var prescaler = _config.DTPS1 != 0 ? 1 << (_cpu.Mmio.Data[_config.DTPS1] & 0x3) : 1;
        _riseUnit[ch] = unit + (ulong)(ticks * prescaler) * _tckUnits;
        _riseInverted[ch] = !high;
    }

    private void ApplyMatchWave(ulong unit)
    {
        if (_matchWaveUnit > unit) return;
        var at = _matchWaveUnit;
        _matchWaveUnit = ulong.MaxValue;
        SetWave(true, _matchWaveHigh, at);
    }

    private void ApplyRise(int channel, ulong unit)
    {
        if (_riseUnit[channel] > unit) return;
        _riseUnit[channel] = ulong.MaxValue;
        SetOutput(channel, _riseInverted[channel], true);
    }

    private void UpdateCompConfig()
    {
        // A channel that leaves PWM mode takes the value written last
        if (!PwmA) _ocrA = _ocrANext;
        if (!PwmB) _ocrB = _ocrBNext;
        if (!_cpu.GpioByPort.TryGetValue(_config.ComparatorPort, out var port)) return;
        Connect(port, 0, _config.ComparatorPinA, ComA != 0);
        Connect(port, 1, _config.ComparatorPinB, ComB != 0);
        Connect(port, 2, _config.ComparatorPinAInverted, PwmA && ComA == 1);
        Connect(port, 3, _config.ComparatorPinBInverted, PwmB && ComB == 1);
        // Only a channel whose PWM1x or COM1x changed takes the waveform's level anew: a write that leaves both as they
        // were leaves an edge the dead time generator holds back to come when "the counter has counted to zero" (14)
        var a = (PwmA ? 4 : 0) | ComA;
        var b = (PwmB ? 4 : 0) | ComB;
        if (a != _outputConfig[0]) ApplyPwmLevel(true);
        if (b != _outputConfig[1]) ApplyPwmLevel(false);
        _outputConfig[0] = a;
        _outputConfig[1] = b;
    }

    // PWM1x and COM1x of each channel as UpdateCompConfig last applied them
    private readonly int[] _outputConfig = new int[2];

    /// <summary>Hands a pin to the timer or back to PORTB, only when that changes, so the output level survives other writes.</summary>
    private void Connect(GpioPort port, int output, byte pin, bool connected)
    {
        if (_connected[output] == connected) return;
        _connected[output] = connected;
        port.SecondTimer = true;
        port.TimerOverridePin(pin, !connected ? PinOverrideMode.None
            : (_oc & (1 << output)) != 0 ? PinOverrideMode.Set : PinOverrideMode.Clear);
        port.SecondTimer = false;
    }

    /// <summary>Puts a freshly enabled PWM output at the level the waveform has at the current count.</summary>
    private void ApplyPwmLevel(bool channelA)
    {
        var ch = channelA ? 0 : 1;
        _riseUnit[ch] = ulong.MaxValue;
        // shortcut: a match level still to come lands with the new configuration's level at once
        if (channelA) _matchWaveUnit = ulong.MaxValue;
        var com = channelA ? ComA : ComB;
        if (com == 0 || !(channelA ? PwmA : PwmB)) return;
        var ocr = channelA ? _ocrA : _ocrB;
        var matched = ocr == 0 || ocr < Top && _tcnt >= ocr;
        var high = matched == (com == 3);
        _wave[ch] = high;
        SetOutput(ch, false, high);
        if (_connected[2 + ch]) SetOutput(ch, true, !high);
    }
}
