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

    /// <summary>CPU frequency in Hz used to convert the configured times into cycles.</summary>
    public uint FrequencyHz { get; set; }

    private ulong _writeEnabledCycles = 0;
    private ulong _writeCompleteCycles = 0;
    // The write that _completeWriteAction will complete. _completionQueued is set while that
    // event is queued; Reset() clears it when Cpu.Reset() has dropped the event.
    private bool _pendingErase;
    private bool _pendingWrite;
    private ushort _pendingAddr;
    private byte _pendingData;
    private bool _completionQueued;
    private readonly Action _completeWriteAction;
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
        );
        cpu.OnPeripheralReset += Reset;
        _completeWriteAction = () =>
        {
            _completionQueued = false;
            CompleteWrite(_pendingErase, _pendingWrite, _pendingAddr, _pendingData);
        };
        cpu.Mmio.RegisterWrite(_config.EECR, (eecr, _, _, _) =>
        {
            var addr = (ushort)((cpu.Mmio.Data[_config.EEARH] << 8) | cpu.Mmio.Data[_config.EEARL]);

            // EEPE is set only by the write sequence below and cleared by hardware when the
            // programming finishes; writing zero to it (e.g. toggling EERIE) must not clear it.
            var keepEepe = (eecr & EEPE) == 0 ? cpu.Mmio.Data[_config.EECR] & EEPE : 0;
            cpu.Mmio.Data[_config.EECR] = (byte)((cpu.Mmio.Data[_config.EECR] & ~EECR_WRITE_MASK) | (eecr & EECR_WRITE_MASK) | keepEepe);
            cpu.UpdateInterruptEnable(_eer, eecr);

            if ((eecr & EERE) != 0)
            {
                cpu.ClearInterrupt(_eer);
            }

            if ((eecr & EEMPE) != 0)
            {
                var eempeCycles = 4;
                _writeEnabledCycles = cpu.Cycles + (ulong)eempeCycles;
                cpu.AddClockEvent(() => { cpu.Mmio.Data[_config.EECR] &= ~EEMPE & 0xFF; }, eempeCycles);
            }

            // Read
            if ((eecr & EERE) != 0)
            {
                cpu.Mmio.Data[_config.EEDR] = _backend.ReadMemory(addr);
                // When the EEPROM is read, the CPU is halted for four cycles before the
                // next instruction is executed.
                cpu.Cycles += 4;
                return true;
            }

            // Write
            if ((eecr & EEPE) != 0)
            {
                // If EEMPE is zero, setting EEPE will have no effect.
                if (cpu.Cycles >= _writeEnabledCycles)
                {
                    if (cpu.Cycles >= _writeCompleteCycles) cpu.Mmio.Data[_config.EECR] &= ~EEPE & 0xFF;
                    return true;
                }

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

                // Config cycles are at the 16 MHz reference; rescale to the actual CPU clock.
                if (FrequencyHz != ReferenceFrequencyHz)
                {
                    duration = (int)Math.Max(1L, (long)duration * FrequencyHz / ReferenceFrequencyHz);
                }

                _writeCompleteCycles = cpu.Cycles + (ulong)duration;
                cpu.Mmio.Data[_config.EECR] |= EEPE;

                if (_completionQueued)
                {
                    // A completion is still queued (the clock was not ticked since it came due, or
                    // Reset() was called): this write gets a closure of its own, so each keeps its data.
                    cpu.AddClockEvent(CaptureWrite(doErase, doWrite, capturedAddr, capturedData), duration);
                }
                else
                {
                    _pendingErase = doErase;
                    _pendingWrite = doWrite;
                    _pendingAddr = capturedAddr;
                    _pendingData = capturedData;
                    _completionQueued = true;
                    cpu.AddClockEvent(_completeWriteAction, duration);
                }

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

    private Action CaptureWrite(bool doErase, bool doWrite, ushort capturedAddr, byte capturedData) =>
        () => CompleteWrite(doErase, doWrite, capturedAddr, capturedData);

    /// <summary>
    /// Resets EEPROM state after a CPU reset. Clears the write-enable window and
    /// the write-in-progress flag so stale cycle values from before the reset cannot
    /// block or spuriously allow writes in the new execution context.
    /// </summary>
    public void Reset()
    {
        _writeEnabledCycles = 0;
        _writeCompleteCycles = 0;
        _cpu.Mmio.Data[_config.EECR] &= unchecked((byte)~(EEPE | EEMPE));
        // Left set, every later write would get a closure. Asked, not cleared: called directly, or after
        // a reset handler that wrote EECR, the completion is still queued.
        _completionQueued &= _cpu.HasClockEvent(_completeWriteAction);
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