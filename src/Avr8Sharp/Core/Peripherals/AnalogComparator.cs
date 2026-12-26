using AVR8Sharp.Core;

namespace AVR8Sharp.Core.Peripherals;

/// <summary>
/// The analog comparator: ACSR, the positive input (AIN0 or the band gap with ACBG), the negative
/// input (AIN1, or with ACME set and ADEN clear the ADC multiplexer input), the output ACO with its
/// synchronisation delay, the interrupt on toggle, falling or rising edge, and ACIC, which makes the
/// output the input capture source of Timer/Counter1.
/// <para>
/// The comparator does not poll its inputs. The comparison is made again when the host sets
/// <see cref="Ain0Volts"/>, <see cref="Ain1Volts"/> or <see cref="BandgapVolts"/>, when it calls
/// <see cref="Update"/> (after changing <see cref="AdcPeripheral.ChannelValues"/>, or when what
/// <see cref="ReadAin0Volts"/>, <see cref="ReadAin1Volts"/> or <see cref="AdcPeripheral.ReadChannelVolts"/>
/// would return has changed), and on every write to ACSR, ADCSRA, ADCSRB or ADMUX, the registers that
/// choose the inputs, and to PRR, whose PRADC takes the multiplexer away (the megas) or stops the
/// comparator (the ATtinies). A new result reaches ACO, ACI and the input capture two CPU cycles later.
/// </para>
/// </summary>
public class AnalogComparatorPeripheral
{
    const int ACD = 1 << 7;
    const int ACBG = 1 << 6;
    const int ACO = 1 << 5;
    const int ACI = 1 << 4;
    const int ACIE = 1 << 3;
    const int ACIS = 3;
    const int ADEN = 1 << 7;

    // "The synchronization introduces a delay of 1 - 2 clock cycles": a change seen on a cycle boundary takes both
    const int SyncCycles = 2;

    /// <summary>ATmega328P: ACSR 0x50, ACME in ADCSRB, MUX2:0 select ADC0..ADC7, ACIC for Timer1, vector 23.</summary>
    public static readonly AnalogComparatorConfig Atmega328Config = new(
        acsr: 0x50, adcsra: 0x7a, adcsrb: 0x7b, admux: 0x7c, interrupt: 0x2e,
        acmeMask: 0x40, acicMask: 0x04, muxMask: 0x07, mux5Mask: 0, channels: 8)
    {
        Prr = 0x64,
    };

    /// <summary>ATmega2560: as the ATmega328P, with MUX5 in ADCSRB selecting ADC8..ADC15, vector 28.</summary>
    public static readonly AnalogComparatorConfig Mega2560Config = new(
        acsr: 0x50, adcsra: 0x7a, adcsrb: 0x7b, admux: 0x7c, interrupt: 0x38,
        acmeMask: 0x40, acicMask: 0x04, muxMask: 0x07, mux5Mask: 0x08, channels: 16)
    {
        Prr = 0x64,   // PRR0
    };

    /// <summary>ATtiny25/45/85: ACSR 0x28, MUX1:0 select ADC0..ADC3, no ACIC, vector 7.</summary>
    public static readonly AnalogComparatorConfig Attiny85Config = new(
        acsr: 0x28, adcsra: 0x26, adcsrb: 0x23, admux: 0x27, interrupt: 7,
        acmeMask: 0x40, acicMask: 0, muxMask: 0x03, mux5Mask: 0, channels: 4)
    {
        // "The analog comparator cannot be used when the ADC is shut down" (PRADC)
        StoppedByPradc = true,
        Prr = 0x40,
    };

    /// <summary>ATtiny13: ACSR 0x28, MUX1:0 select ADC0..ADC3, no ACIC, vector 5.</summary>
    public static readonly AnalogComparatorConfig Attiny13Config = new(
        acsr: 0x28, adcsra: 0x26, adcsrb: 0x23, admux: 0x27, interrupt: 5,
        acmeMask: 0x40, acicMask: 0, muxMask: 0x03, mux5Mask: 0, channels: 4)
    {
        // "The analog comparator cannot be used when the ADC is shut down" (PRADC)
        StoppedByPradc = true,
        Prr = 0x45,
    };

    /// <summary>ATtiny24/44/84: ACSR 0x28, MUX4:0 = 0..7 select ADC0..ADC7, ACIC for the 16-bit Timer1, vector 12.</summary>
    public static readonly AnalogComparatorConfig AttinyX4Config = new(
        acsr: 0x28, adcsra: 0x26, adcsrb: 0x23, admux: 0x27, interrupt: 12,
        acmeMask: 0x40, acicMask: 0x04, muxMask: 0x1f, mux5Mask: 0, channels: 8)
    {
        // "The analog comparator cannot be used when the ADC is shut down" (PRADC)
        StoppedByPradc = true,
        Prr = 0x20,
    };

    private readonly Cpu _cpu;
    // The output is synchronised with the I/O clock: where a sleep mode stops it, ACO and ACI stand still
    private readonly ClockGate _clock;
    private readonly AnalogComparatorConfig _config;
    private readonly AdcPeripheral? _adc;
    private readonly TimerPeripheral? _timer;
    private readonly InterruptConfig _aci;
    private readonly Action _syncAction;
    private ClockEventHandle _syncEvent;
    // The changes in the synchroniser, oldest first: each with the count of the I/O clock it reaches ACO on
    private const int Line = 8;
    private readonly ulong[] _syncDue = new ulong[Line];
    private readonly bool[] _syncLevel = new bool[Line];
    private int _syncHead;
    private int _syncCount;
    // The comparison entering the synchroniser, and the synchronised output (ACO)
    private bool _output;
    private bool _aco;
    private double _ain0;
    private double _ain1;
    private double _bandgap = 1.1;
    // A register write in progress, compared with before the write stores it
    private ushort _writeAddress;
    private byte _writeValue;

    /// <summary>When set, asked for the voltage on AIN0 at each comparison; when null, <see cref="Ain0Volts"/> is used.</summary>
    public Func<double>? ReadAin0Volts;

    /// <summary>When set, asked for the voltage on AIN1 at each comparison; when null, <see cref="Ain1Volts"/> is used.</summary>
    public Func<double>? ReadAin1Volts;

    /// <summary>The voltage on AIN0, the positive input unless ACBG selects the band gap. Setting it compares again.</summary>
    public double Ain0Volts
    {
        get => _ain0;
        set { _ain0 = value; Update(); }
    }

    /// <summary>The voltage on AIN1, the negative input unless ACME selects the ADC multiplexer. Setting it compares again.</summary>
    public double Ain1Volts
    {
        get => _ain1;
        set { _ain1 = value; Update(); }
    }

    /// <summary>The band gap reference that ACBG puts on the positive input, 1.1 V nominal. Setting it compares again.</summary>
    public double BandgapVolts
    {
        get => _bandgap;
        set { _bandgap = value; Update(); }
    }

    /// <summary>The synchronised comparator output, as ACO reads.</summary>
    public bool Output => _aco;

    /// <param name="cpu">The CPU</param>
    /// <param name="config">Register addresses and vector of the chip</param>
    /// <param name="adc">Supplies the channel voltages of the multiplexed negative input; without it they read 0 V</param>
    /// <param name="timer">Timer/Counter1, whose input capture ACIC connects to the comparator output</param>
    public AnalogComparatorPeripheral(Cpu cpu, AnalogComparatorConfig config, AdcPeripheral? adc = null, TimerPeripheral? timer = null)
    {
        _cpu = cpu;
        _clock = cpu.CreateClockGate(ClockKind.Io);
        _config = config;
        _adc = adc;
        _timer = timer;
        _aci = new InterruptConfig(
            address: config.Interrupt,
            enableRegister: config.Acsr,
            enableMask: ACIE,
            flagRegister: config.Acsr,
            flagMask: ACI
        );
        _syncAction = Serve;

        cpu.Mmio.RegisterWrite(config.Acsr, WriteAcsr);
        cpu.Mmio.RegisterWrite(config.Adcsra, WriteInputSelect);
        cpu.Mmio.RegisterWrite(config.Adcsrb, WriteInputSelect);
        cpu.Mmio.RegisterWrite(config.Admux, WriteInputSelect);
        if (config.Prr != 0) cpu.Mmio.RegisterWrite(config.Prr, WritePrr);
        cpu.OnPeripheralReset += Reset;
        Reset();
    }

    /// <summary>
    /// Compares the inputs again. The host calls it after changing a voltage it supplies through
    /// <see cref="AdcPeripheral.ChannelValues"/> or one of the callbacks. Nothing happens while ACD
    /// has the comparator switched off.
    /// </summary>
    public void Update()
    {
        if ((Reg(_config.Acsr) & ACD) != 0 || Stopped || MuxNegativeOff) return;
        var output = Compare();
        if (output == _output) return;
        _output = output;
        // Two cycles from the change of the inputs: from the landing of the register write that chose them (the end of
        // its cycle), from the clock event or the host's call that moved a voltage (Cpu.EventCycle). "The synchronization
        // introduces a delay of 1 - 2 clock cycles": a delay, so a change undone a cycle or more later still passes, on its
        // own cycle; only two changes on the same cycle, which no clock edge can tell apart, are no change at all
        var due = Now + SyncCycles;
        if (_syncCount > 0 && _syncDue[(_syncHead + _syncCount - 1) & (Line - 1)] == due)
        {
            if (--_syncCount == 0) _cpu.CancelClockEvent(_syncEvent);
            return;
        }

        // shortcut: changes far closer than a cycle apart; the oldest arrives early to make room
        if (_syncCount == Line) Arrive();
        var tail = (_syncHead + _syncCount) & (Line - 1);
        _syncDue[tail] = due;
        _syncLevel[tail] = output;
        if (++_syncCount == 1) _syncEvent = ScheduleAt(due);
    }

    // The synchroniser lets go of everything in it (ACD set, PRADC on the ATtinies, a reset)
    private void ClearSynchroniser()
    {
        _cpu.CancelClockEvent(_syncEvent);
        _syncCount = 0;
        _output = _aco;
    }

    private void Serve()
    {
        var now = Now;
        while (_syncCount > 0 && _syncDue[_syncHead] <= now) Arrive();
        if (_syncCount > 0) _syncEvent = ScheduleAt(_syncDue[_syncHead]);
    }

    // The present moment on the comparator's clock: the cycle of the clock event being served (which may be served
    // up to an instruction late), the landing of an instruction's write, the cycle in progress for the host
    private ulong Now => _clock.Cycles + _cpu.EventCycle - _cpu.Cycles;

    // A change dated by a late clock event may be due on a cycle that has passed: it is served in the same round, on
    // its own cycle
    private ClockEventHandle ScheduleAt(ulong due)
    {
        var wait = (long)due - (long)_clock.Cycles;
        return wait >= 1 ? _cpu.ScheduleClockEvent(_syncAction, (int)wait, _clock) : _cpu.ScheduleClockEventAt(_syncAction, (ulong)((long)_cpu.Cycles + wait));
    }

    private void Arrive()
    {
        var level = _syncLevel[_syncHead];
        _syncHead = (_syncHead + 1) & (Line - 1);
        _syncCount--;
        Synchronised(level);
    }

    // ACO has no reset value ("N/A"): it is the comparison of the inputs, without an event
    private void Reset()
    {
        _writeAddress = 0;
        _syncCount = 0;
        _output = _aco = Compare();
        var acsr = _cpu.Mmio.Data[_config.Acsr];
        _cpu.Mmio.Data[_config.Acsr] = (byte)(_aco ? acsr | ACO : acsr & ~ACO);
        _timer?.ComparatorOutputChanged(_aco);
    }

    private bool WriteAcsr(byte value, byte old, ushort _, byte mask)
    {
        // SBI and CBI change only their bit; ACO is read-only and ACI is cleared by writing a one
        var merged = (old & ~mask) | (value & mask);
        var writable = ACD | ACBG | ACIE | ACIS | _config.AcicMask;
        var acsr = (byte)((merged & writable) | (old & (ACO | ACI)));
        _cpu.Mmio.Data[_config.Acsr] = acsr;
        _cpu.ClearInterruptByFlag(_aci, (byte)(value & mask));
        _cpu.UpdateInterruptEnable(_aci, acsr);
        if ((acsr & ACD) != 0 && (old & ACD) == 0)
        {
            // Switched off: whatever was being synchronised is lost
            ClearSynchroniser();
        }

        if (_config.AcicMask != 0) _timer?.SelectComparatorCapture((acsr & _config.AcicMask) != 0);
        Update();
        return true;
    }

    private bool WriteInputSelect(byte value, byte old, ushort address, byte mask)
    {
        _writeAddress = address;
        var merged = (byte)((old & ~mask) | (value & mask));
        // With PRADC set the ADC's registers keep their value, all but ACME in ADCSRB
        if (AdcShutDown)
            merged = address == _config.Adcsrb ? (byte)((old & ~_config.AcmeMask) | (merged & _config.AcmeMask)) : old;
        _writeValue = merged;
        Update();
        _writeAddress = 0;
        return false;
    }

    // PRADC set or cleared: on the megas the negative input moves between the multiplexer and AIN1, on the ATtinies the
    // comparator stops or starts again; either way it compares again, as after a write of the registers that choose its inputs
    private bool WritePrr(byte value, byte old, ushort address, byte mask)
    {
        _writeAddress = address;
        _writeValue = (byte)((old & ~mask) | (value & mask));
        Update();
        _writeAddress = 0;
        return false;
    }

    // PRADC is bit 0 of PRR (PRR0) on all five chips; during a write of PRR its new value, whichever hook stores it first
    private bool AdcShutDown => _adc != null &&
        (_writeAddress == _config.Prr && _config.Prr != 0 ? (_writeValue & 1) != 0 : _adc.ClockGate.PowerReduced);

    private void Synchronised(bool level)
    {
        if (Stopped)
        {
            // A comparator that "cannot be used" moves nothing: ACO keeps its value, ACI is not set
            ClearSynchroniser();
            return;
        }

        if (level == _aco) return;
        _aco = level;
        var acsr = _cpu.Mmio.Data[_config.Acsr];
        _cpu.Mmio.Data[_config.Acsr] = (byte)(_aco ? acsr | ACO : acsr & ~ACO);
        // ACIS1:0 = 00 toggle, 01 reserved, 10 falling edge, 11 rising edge
        var acis = acsr & ACIS;
        if (acis == 0 || acis == 2 && !_aco || acis == 3 && _aco) _cpu.SetInterruptFlag(_aci);
        _timer?.ComparatorOutputChanged(_aco);
    }

    private byte Reg(ushort address) => address == _writeAddress ? _writeValue : _cpu.Mmio.Data[address];

    private bool Compare()
    {
        var positive = (Reg(_config.Acsr) & ACBG) != 0 ? _bandgap : ReadAin0Volts?.Invoke() ?? _ain0;
        return positive > Negative();
    }

    private double Negative()
    {
        var adcsrb = Reg(_config.Adcsrb);
        if ((adcsrb & _config.AcmeMask) == 0 || (Reg(_config.Adcsra) & ADEN) != 0) return Ain1();
        // "The analog comparator cannot use the ADC input MUX when the ADC is shut down" (PRADC, ATmega328P and
        // ATmega2560): the text excludes the multiplexer and names no other input, so AIN1, the input ACME clear gives
        if (AdcShutDown) return Ain1();
        var channel = Reg(_config.Admux) & _config.MuxMask;
        if ((adcsrb & _config.Mux5Mask) != 0) channel |= 8;
        // MUX values the table does not list (MUX4:0 above 7 on the ATtiny24/44/84) are taken as AIN1
        if (channel >= _config.Channels) return Ain1();
        if (_adc == null || channel >= _adc.ChannelValues.Length) return 0;
        return _adc.ReadChannelVolts?.Invoke(channel) ?? _adc.ChannelValues[channel];
    }

    private double Ain1() => ReadAin1Volts?.Invoke() ?? _ain1;

    // The ATmega328P's erratum 2.4.1: with ACME set while MUX3 was 1 "all MUXs are turned off until the ACME bit is
    // cleared", so the multiplexed negative input is connected to nothing. The erratum gives no level for it: the
    // comparator makes no new comparison and ACO keeps its value (a choice, the least change). AIN1, which ADEN puts on
    // the negative input instead, is not a multiplexer channel and stays
    private bool MuxNegativeOff => _adc is { MuxesOff: true } && (Reg(_config.Adcsrb) & _config.AcmeMask) != 0 && (Reg(_config.Adcsra) & ADEN) == 0;

    // The ATtinies' comparator with PRADC set. The write of PRR that clears PRADC makes it compare again.
    private bool Stopped => _config.StoppedByPradc && AdcShutDown;
}

/// <summary>Where a chip keeps the analog comparator and the ADC registers that choose its inputs.</summary>
public class AnalogComparatorConfig(
    ushort acsr,
    ushort adcsra,
    ushort adcsrb,
    ushort admux,
    byte interrupt,
    byte acmeMask,
    byte acicMask,
    byte muxMask,
    byte mux5Mask,
    byte channels)
{
    public readonly ushort Acsr = acsr;
    public readonly ushort Adcsra = adcsra;
    public readonly ushort Adcsrb = adcsrb;
    public readonly ushort Admux = admux;

    /// <summary>The vector address (word index, as in <see cref="InterruptConfig"/>).</summary>
    public readonly byte Interrupt = interrupt;

    /// <summary>ACME in ADCSRB.</summary>
    public readonly byte AcmeMask = acmeMask;

    /// <summary>ACIC in ACSR, 0 on chips without it (ATtiny25/45/85, ATtiny13).</summary>
    public readonly byte AcicMask = acicMask;

    /// <summary>The ADMUX bits that select the multiplexed negative input.</summary>
    public readonly byte MuxMask = muxMask;

    /// <summary>MUX5 in ADCSRB, which adds 8 to the channel (ATmega2560); 0 where there is none.</summary>
    public readonly byte Mux5Mask = mux5Mask;

    /// <summary>How many ADC pins the multiplexer can put on the negative input.</summary>
    public readonly byte Channels = channels;

    /// <summary>
    /// PRADC stops the comparator (ATtiny25/45/85: "the ADC clock is also used by some parts of the analog comparator,
    /// which means that the analogue comparator can not be used when this bit is high"); on the megas it only takes the
    /// multiplexer away.
    /// </summary>
    public bool StoppedByPradc { get; init; }

    /// <summary>The data address of PRR (PRR0 on the ATmega2560), whose writes make the comparator compare again; 0 for none.</summary>
    public ushort Prr { get; init; }
}
