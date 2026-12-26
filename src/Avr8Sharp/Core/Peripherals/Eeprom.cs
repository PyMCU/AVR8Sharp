using AVR8Sharp.Core;

namespace AVR8Sharp.Core.Peripherals;

public class EepromPeripheral
{
    public const byte EERE = 1 << 0;
    public const byte EEPE = 1 << 1;
    public const byte EEMPE = 1 << 2;
    public const byte EERIE = 1 << 3;
    public const byte EEPM0 = 1 << 4;
    public const byte EEPM1 = 1 << 5;
    public const byte EECR_WRITE_MASK = EEPE | EEMPE | EERIE | EEPM0 | EEPM1;

    public static readonly EepromConfig EepromConfig = new EepromConfig(
        eepromReadyInterrupt: 0x2c,
        eecr: 0x3f,
        eedr: 0x40,
        eearl: 0x41,
        eearh: 0x42,
        eraseCycles: 28800,   // 1.8 ms at 16 MHz (erase-only)
        writeCycles: 28800,   // 1.8 ms at 16 MHz (write-only)
        atomicCycles: 54400   // 3.4 ms at 16 MHz (atomic erase+write, datasheet Table 7-1)
    );

    /// <summary>ATmega2560 EEPROM: same registers as the ATmega328P; EE_READY is vector 30 -> word 0x3C.</summary>
    public static readonly EepromConfig Mega2560EepromConfig = new EepromConfig(
        eepromReadyInterrupt: 0x3c,
        eecr: 0x3f,
        eedr: 0x40,
        eearl: 0x41,
        eearh: 0x42,
        eraseCycles: 28800,
        writeCycles: 28800,
        atomicCycles: 54400
    );

    /// <summary>
    /// CPU frequency the cycle counts in <see cref="EepromConfig"/> are expressed at (16 MHz).
    /// The EEPROM programming time is fixed in wall-clock time (datasheet: 3.4 ms erase+write,
    /// 1.8 ms erase-only or write-only, self-timed), so the cycles scale with the CPU frequency.
    /// </summary>
    public const uint ReferenceFrequencyHz = 16_000_000;

    /// <summary>CPU frequency in Hz used to convert the configured times into cycles, unless <see cref="Clock"/> is set.</summary>
    public uint FrequencyHz { get; set; }

    /// <summary>
    /// When set, each write takes its programming time at the clock's frequency at the moment it
    /// starts, so it follows CLKPR. When null, <see cref="FrequencyHz"/> is used.
    /// </summary>
    public ClockPeripheral? Clock { get; set; }

    /// <summary>Where the EEPROM contents live: load, save or inspect them through it.</summary>
    public IEepromBackend Backend => _backend;

    private ulong _writeEnabledCycles = 0;
    private ulong _writeCompleteCycles = 0;
    // The write that _completeWriteAction will complete. _completionQueued is set while that
    // event is queued, or until Reset() completes the write if Cpu.Reset() dropped the event.
    private bool _pendingErase;
    private bool _pendingWrite;
    private ushort _pendingAddr;
    private byte _pendingData;
    private bool _completionQueued;
    private readonly Action _completeWriteAction;
    private ClockEventHandle _completeWriteEvent;
    readonly EepromConfig _config;
    readonly InterruptConfig _eer;
    readonly IEepromBackend _backend;
    readonly Cpu _cpu;

    public EepromPeripheral(Cpu cpu, IEepromBackend backend, EepromConfig? config = null,
        uint frequencyHz = ReferenceFrequencyHz)
    {
        _cpu = cpu;
        FrequencyHz = frequencyHz == 0 ? ReferenceFrequencyHz : frequencyHz;
        _backend = backend;
        _config = config ?? EepromConfig;
        _eer = new InterruptConfig(
            address: _config.EepromReadyInterrupt,
            flagRegister: _config.EECR,
            flagMask: EEPE,
            enableRegister: _config.EECR,
            enableMask: EERIE,
            constant: true,
            inverseFlag: true
        )
        {
            // "SPM/EEPROM Ready" is a wake-up source of idle and ADC noise reduction only (Sleep Modes)
            WakesFromIdleAndAdcOnly = true
        };
        cpu._eeprom = this;
        cpu.OnPeripheralReset += Reset;
        _completeWriteAction = () =>
        {
            _completionQueued = false;
            CompleteWrite(_pendingErase, _pendingWrite, _pendingAddr, _pendingData);
        };
        // "If a write operation is in progress, it is neither possible to read the EEPROM, nor to change the EEAR Register"
        Func<byte, byte, ushort, byte, bool> lockAddress = (_, _, _, _) => cpu.Cycles < _writeCompleteCycles;
        cpu.Mmio.RegisterWrite(_config.EEARL, lockAddress);
        if (_config.EEARH != 0) cpu.Mmio.RegisterWrite(_config.EEARH, lockAddress);
        cpu.Mmio.RegisterWrite(_config.EECR, (eecr, _, _, _) =>
        {
            var addr = (ushort)((cpu.Mmio.Data[_config.EEARH] << 8) | cpu.Mmio.Data[_config.EEARL]);
            // "The EEMPE bit must be written to one before a logical one is written to EEPE, otherwise no
            // EEPROM write takes place" (EECR): only a window opened by an earlier write counts.
            var writeEnabled = cpu.Cycles < _writeEnabledCycles;

            // EEPE is set only by the write sequence below and cleared by hardware when the programming finishes: the
            // bit written is never stored, so EEPE reads one only while a write is in progress
            // "While EEPE is set, any write to EEPMn will be ignored"
            var kept = EEPE | (cpu.Cycles < _writeCompleteCycles ? EEPM0 | EEPM1 : 0);
            cpu.Mmio.Data[_config.EECR] = (byte)((cpu.Mmio.Data[_config.EECR] & ~(EECR_WRITE_MASK & ~kept)) | (eecr & EECR_WRITE_MASK & ~kept));
            // A page operation holds the request back on the chips where it does (see SelfProgrammingStarted)
            if ((eecr & EERIE) == 0 || cpu._selfProgramming?.HoldsEepromReady != true) cpu.UpdateInterruptEnable(_eer, eecr);

            if ((eecr & EEMPE) != 0)
            {
                // "Within four clock cycles after setting EEMPE, write a logical one to EEPE": an EEPE write in the fourth
                // cycle after this one is taken, and EEMPE reads one through it; the bit is cleared at the end of that cycle
                var eempeCycles = 5;
                _writeEnabledCycles = cpu.Cycles + (ulong)eempeCycles;
                cpu.ScheduleClockEvent(() => { cpu.Mmio.Data[_config.EECR] &= ~EEMPE & 0xFF; }, eempeCycles);
            }

            // Read
            if ((eecr & EERE) != 0)
            {
                // "If a write operation is in progress, it is neither possible to read the EEPROM" (8.6.3)
                if (cpu.Cycles < _writeCompleteCycles) return true;
                cpu.Mmio.Data[_config.EEDR] = _backend.ReadMemory(addr);
                // When the EEPROM is read, the CPU is halted for four cycles before the
                // next instruction is executed.
                cpu.Cycles += 4;
                return true;
            }

            // Write
            if ((eecr & EEPE) != 0)
            {
                // If EEMPE is zero, setting EEPE will have no effect; nor does it while self-programming writes the flash:
                // "The EEPROM can not be programmed during a CPU write to the Flash memory" (megas; the ATtinies halt the CPU)
                if (!writeEnabled || cpu._selfProgramming?.Busy == true) return true;

                if (cpu.Cycles < _writeCompleteCycles)
                {
                    return true;
                }

                var capturedAddr = (ushort)((cpu.Mmio.Data[_config.EEARH] << 8) | cpu.Mmio.Data[_config.EEARL]);
                var capturedData = cpu.Mmio.Data[_config.EEDR];

                var doErase = (eecr & EEPM1) == 0;
                var doWrite = (eecr & EEPM0) == 0;

                // EEPM=11 is reserved/undefined per ATmega datasheet — treat as no-op
                if (!doErase && !doWrite)
                {
                    cpu.Mmio.Data[_config.EECR] &= ~EEPE & 0xFF;
                    return true;
                }

                int duration;
                if (doErase && doWrite && _config.AtomicCycles > 0)
                {
                    // Atomic erase+write completes faster than the two operations run back to
                    // back (3.4 ms vs 1.8 + 1.8 = 3.6 ms) because the hardware overlaps them.
                    duration = (int)_config.AtomicCycles;
                }
                else
                {
                    duration = 0;
                    if (doErase) duration += (int)_config.EraseCycles;
                    if (doWrite) duration += (int)_config.WriteCycles;
                }

                // Config cycles are at the 16 MHz reference; rescale to the CPU clock of this moment. The write is timed by
                // the calibrated RC oscillator ("this oscillator is used to time EEPROM and Flash write accesses, and these
                // write times will be affected accordingly"): it lasts longer as OSCCAL slows it, whatever the CPU runs on.
                var frequencyHz = Clock?.Frequency ?? FrequencyHz;
                var rcFactor = Clock?.RcOscillatorFactor ?? 1;
                if (frequencyHz != ReferenceFrequencyHz || rcFactor != 1)
                {
                    duration = (int)Math.Max(1L, Math.Round(duration * (double)frequencyHz / ReferenceFrequencyHz / rcFactor));
                }

                // The write before is done, only no Tick() has applied it yet: one write in flight at a time
                CompletePendingWrite();
                // The programming time counts from the landing of the EEPE write, by the rule (a write lands at the end of
                // its cycle): the write by an instruction in cycle C ends at C + 1 + duration
                var started = cpu.EventCycle;
                _writeCompleteCycles = started + (ulong)duration;
                cpu.Mmio.Data[_config.EECR] |= EEPE;
                cpu._selfProgramming?.EepromWriteStarted();
                // Queued above while EEPE was still clear: no EE READY during a write (8.6.3)
                cpu.ClearInterrupt(_eer, false);
                _pendingErase = doErase;
                _pendingWrite = doWrite;
                _pendingAddr = capturedAddr;
                _pendingData = capturedData;
                _completionQueued = true;
                _completeWriteEvent = cpu.ScheduleClockEvent(_completeWriteAction, (int)(_writeCompleteCycles - cpu.Cycles));

                cpu.Cycles += 2;
            }

            return true;
        });
    }

    private void CompleteWrite(bool doErase, bool doWrite, ushort capturedAddr, byte capturedData)
    {
        if (doErase) _backend.EraseMemory(capturedAddr);
        if (doWrite) _backend.WriteMemory(capturedAddr, capturedData);

        _cpu.Mmio.Data[_config.EECR] &= ~EEPE & 0xFF;

        _cpu.SetInterruptFlag(_eer);
    }

    /// <summary>
    /// "The interrupt will not be generated during EEPROM write or SPM" (ATmega328P, EERIE; on the ATtinies it comes
    /// "when Non-volatile memory is ready for programming"): a page operation takes the EE READY request back.
    /// </summary>
    internal void SelfProgrammingStarted() => _cpu.ClearInterrupt(_eer, false);

    /// <summary>The page operation is over: the request is back if EEPE is clear and EERIE set.</summary>
    internal void SelfProgrammingEnded() => _cpu.UpdateInterruptEnable(_eer, _cpu.Mmio.Data[_config.EECR]);

    private void CompletePendingWrite()
    {
        if (!_completionQueued) return;
        _cpu.CancelClockEvent(_completeWriteEvent);
        _completeWriteAction();
    }

    /// <summary>
    /// Resets EEPROM state after a CPU reset. "If a reset occurs while a write operation is in progress, the write
    /// operation will be completed" (Preventing EEPROM Corruption), and "During reset, the EEPMn bits will be reset
    /// to 0b00 unless the EEPROM is busy programming" (EECR): a write in progress goes on with EEPE and EEPM1:0 set
    /// and ends on its own time. A write whose time has passed is completed now. The write-enable window is closed.
    /// </summary>
    public void Reset()
    {
        _writeEnabledCycles = 0;
        var data = _cpu.Mmio.Data;
        if (_completionQueued && _cpu.Cycles < _writeCompleteCycles)
        {
            // Cpu.Reset dropped the completion; a direct call did not
            _cpu.CancelClockEvent(_completeWriteEvent);
            _completeWriteEvent = _cpu.ScheduleClockEvent(_completeWriteAction, (int)(_writeCompleteCycles - _cpu.Cycles));
            var mode = (_pendingErase ? 0 : EEPM1) | (_pendingWrite ? 0 : EEPM0);
            data[_config.EECR] = (byte)((data[_config.EECR] & ~(EEPM0 | EEPM1 | EEMPE)) | mode | EEPE);
            return;
        }
        CompletePendingWrite();
        _writeCompleteCycles = 0;
        data[_config.EECR] &= unchecked((byte)~(EEPE | EEMPE));
    }
}

public interface IEepromBackend
{
    byte ReadMemory(uint address);
    void WriteMemory(uint address, byte value);
    void EraseMemory(uint address);
}

public class EepromMemoryBackend : IEepromBackend
{
    private readonly byte[] _memory;

    public EepromMemoryBackend(uint size)
    {
        _memory = new byte[size];
        // Fill with 0xFF 
        for (var i = 0; i < size; i++)
        {
            _memory[i] = 0xFF;
        }
    }

    /// <summary>An EEPROM of <c>contents.Length</c> bytes holding a copy of <paramref name="contents"/>.</summary>
    public EepromMemoryBackend(byte[] contents)
    {
        if (contents.Length == 0) throw new ArgumentException("The EEPROM needs at least one byte.", nameof(contents));
        _memory = (byte[])contents.Clone();
    }

    /// <summary>A copy of the EEPROM contents.</summary>
    public byte[] ToArray() => (byte[])_memory.Clone();

    /// <summary>Copies <paramref name="contents"/> to the start of the EEPROM; the bytes after it keep their value.</summary>
    public void Load(ReadOnlySpan<byte> contents)
    {
        if (contents.Length > _memory.Length)
            throw new ArgumentException($"{contents.Length} bytes do not fit in a {_memory.Length}-byte EEPROM.", nameof(contents));
        contents.CopyTo(_memory);
    }

    // On silicon the address bits above the EEPROM size are ignored (the address registers
    // are wider than the array), so out-of-range addresses wrap instead of faulting.
    private int Index(uint address) => (int)(address % (uint)_memory.Length);

    public byte ReadMemory(uint address)
    {
        return _memory[Index(address)];
    }

    public void WriteMemory(uint address, byte value)
    {
        _memory[Index(address)] &= value;
    }

    public void EraseMemory(uint address)
    {
        _memory[Index(address)] = 0xFF;
    }
}

public class EepromConfig(
    byte eepromReadyInterrupt = 0,
    byte eecr = 0,
    byte eedr = 0,
    byte eearl = 0,
    byte eearh = 0,
    uint eraseCycles = 0,
    uint writeCycles = 0,
    uint atomicCycles = 0)
{
    public readonly byte EepromReadyInterrupt = eepromReadyInterrupt;

    public readonly byte EECR = eecr;
    public readonly byte EEDR = eedr;
    public readonly byte EEARL = eearl;
    public readonly byte EEARH = eearh;

    public readonly uint EraseCycles = eraseCycles;
    public readonly uint WriteCycles = writeCycles;

    /// <summary>
    /// Duration of an atomic erase+write (EEPM=00). When 0, the atomic time falls back to
    /// <see cref="EraseCycles"/> + <see cref="WriteCycles"/>.
    /// </summary>
    public readonly uint AtomicCycles = atomicCycles;
}