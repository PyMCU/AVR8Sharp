using AVR8Sharp.Core;

namespace AVR8Sharp.Core.Peripherals;

/// <summary>
/// Flash self-programming: SPMCSR and the SPM instruction (temporary page buffer, page erase,
/// page write, RWW section re-enable, boot lock bits), the configuration memory LPM reads after
/// SIGRD or BLBSET (fuses, lock bits, signature row) and, on the megas, the boot section: the
/// BOOTRST reset vector and the IVSEL/IVCE move of the interrupt vectors in MCUCR.
/// The fuses, lock bits and signature row start from the config and can be changed by the host.
/// </summary>
public class SelfProgrammingPeripheral
{
    public const byte SPMEN = 1 << 0;
    public const byte PGERS = 1 << 1;
    public const byte PGWRT = 1 << 2;
    /// <summary>BLBSET on the megas, RFLB on the ATtinies.</summary>
    public const byte BLBSET = 1 << 3;
    /// <summary>RWWSRE on the megas, CTPB on the ATtinies.</summary>
    public const byte RWWSRE = 1 << 4;
    /// <summary>SIGRD on the megas, RSIG on the ATtinies.</summary>
    public const byte SIGRD = 1 << 5;
    public const byte RWWSB = 1 << 6;
    public const byte SPMIE = 1 << 7;
    const byte IVCE = 1 << 0;
    const byte IVSEL = 1 << 1;
    const byte EEPE = 1 << 1;
    const byte Commands = SIGRD | RWWSRE | BLBSET | PGWRT | PGERS | SPMEN;
    const ushort Rampz = 0x5b;

    /// <summary>
    /// Page erase, page write and lock bit write time: the datasheets give 3.7 ms to 4.5 ms
    /// ("SPM Programming Time"); the middle is used. It is timed by the calibrated RC oscillator,
    /// so the cycles scale with the CPU clock.
    /// </summary>
    public const double ProgrammingTimeSeconds = 0.0041;

    /// <summary>
    /// ATmega328P: 128-byte pages, boot section of 256 to 2048 words (BOOTSZ), SPM READY at word 0x32.
    /// Fuses as on an Arduino Uno (low 0xFF, high 0xDE, extended 0xFD, lock 0x0F, which reads 0xCF),
    /// except BOOTRST, which starts unprogrammed (high 0xDF) so a reset starts at address 0.
    /// </summary>
    public static readonly SelfProgrammingConfig Atmega328PConfig = new SelfProgrammingConfig
    {
        SpmReadyInterrupt = 0x32,
        Spmcsr = 0x57,
        Mcucr = 0x55,
        Eecr = 0x3f,
        PageBytes = 128,
        BootSizeWords = [2048, 1024, 512, 256],
        LowFuse = 0xff,
        HighFuse = 0xdf,
        ExtendedFuse = 0xfd,
        LockBits = 0xcf,
        SignatureRow = [0x1e, 0x80, 0x95, 0xff, 0x0f],
    };

    /// <summary>
    /// ATmega2560: 256-byte pages, boot section of 512 to 4096 words (BOOTSZ), SPM READY at word 0x50,
    /// RAMPZ:Z addressing. Fuses as on an Arduino Mega 2560 (low 0xFF, high 0xD8, extended 0xFD,
    /// lock 0x0F, which reads 0xCF), except BOOTRST, which starts unprogrammed (high 0xD9).
    /// </summary>
    public static readonly SelfProgrammingConfig Atmega2560Config = new SelfProgrammingConfig
    {
        SpmReadyInterrupt = 0x50,
        Spmcsr = 0x57,
        Mcucr = 0x55,
        Eecr = 0x3f,
        PageBytes = 256,
        BootSizeWords = [4096, 2048, 1024, 512],
        LowFuse = 0xff,
        HighFuse = 0xd9,
        ExtendedFuse = 0xfd,
        LockBits = 0xcf,
        SignatureRow = [0x1e, 0x80, 0x98, 0xff, 0x01],
    };

    /// <summary>
    /// ATtiny85: 64-byte pages, no boot section and no SPM interrupt; SPM works from anywhere once
    /// SELFPRGEN (extended fuse bit 0) is programmed, and halts the CPU. Fuses of the 8 MHz internal
    /// oscillator setting (low 0xE2, high 0xDF, extended 0xFF: SELFPRGEN unprogrammed).
    /// </summary>
    public static readonly SelfProgrammingConfig Attiny85Config = new SelfProgrammingConfig
    {
        SpmReadyInterrupt = 0,
        Spmcsr = 0x57,
        Mcucr = 0,
        Eecr = 0x3c,
        PageBytes = 64,
        BootSizeWords = null,
        LowFuse = 0xe2,
        HighFuse = 0xdf,
        ExtendedFuse = 0xff,
        LockBits = 0xff,
        SignatureRow = [0x1e, 0x80, 0x93, 0x80, 0x0b],
    };

    private readonly Cpu _cpu;
    private readonly SelfProgrammingConfig _config;
    private readonly InterruptConfig? _spmReady;
    private readonly bool _boot;
    private readonly ushort[] _buffer;
    private readonly bool[] _loaded;
    private readonly Action _expireAction;
    private readonly Action _completeAction;
    private readonly Action _ivceAction;
    private ClockEventHandle _expireEvent;
    private ClockEventHandle _ivceEvent;
    // The SPMCSR command waiting for its SPM or LPM, and the cycle it was written in
    private byte _command;
    private ulong _armedAt;
    private ulong _ivceAt;
    // A page erase, page write or lock bit write in progress (SPMEN stays set until it is done)
    private bool _busy;
    private byte _busyCommand;
    private uint _busyPage;
    private byte _pendingLock;
    private byte _highFuse;

    public byte LowFuse { get; set; }
    public byte ExtendedFuse { get; set; }
    /// <summary>The lock bits, BLB12:BLB11:BLB02:BLB01:LB2:LB1 in bits 5:0 (0 = programmed).</summary>
    public byte LockBits { get; set; }
    /// <summary>The signature row as LPM reads it after SIGRD, indexed by Z; addresses past its end read 0xFF.</summary>
    public byte[] SignatureRow { get; set; }
    /// <summary>CPU frequency in Hz, used to convert <see cref="ProgrammingTimeSeconds"/> into cycles.</summary>
    public uint FrequencyHz { get; set; }

    /// <summary>The high fuse. On the megas BOOTRST is bit 0 and BOOTSZ1:0 bits 2:1; a new BOOTRST applies from the next reset.</summary>
    public byte HighFuse
    {
        get => _highFuse;
        set
        {
            _highFuse = value;
            if (_boot && (_cpu.Mmio.Data[_config.Mcucr] & IVSEL) != 0) _cpu._vectorBase = BootStart;
        }
    }

    /// <summary>Word address of the boot section (from BOOTSZ), or 0 on a part without one.</summary>
    public uint BootStart => _boot ? _cpu._flashWords - (uint)_config.BootSizeWords![(_highFuse >> 1) & 3] : 0;

    /// <summary>True when BOOTRST is programmed: a reset starts at <see cref="BootStart"/>.</summary>
    public bool BootReset => _boot && (_highFuse & 1) == 0;

    /// <summary>True while a page erase, page write or lock bit write is in progress.</summary>
    public bool Busy => _busy;

    // Word address where the NRWW section starts: it is the largest boot section
    private uint NrwwStart => _cpu._flashWords - (uint)_config.BootSizeWords![0];

    private int PageWords => _config.PageBytes / 2;

    public SelfProgrammingPeripheral(Cpu cpu, SelfProgrammingConfig config, uint frequencyHz = 16_000_000)
    {
        _cpu = cpu;
        _config = config;
        _boot = config.BootSizeWords != null;
        FrequencyHz = frequencyHz == 0 ? 16_000_000 : frequencyHz;
        LowFuse = config.LowFuse;
        _highFuse = config.HighFuse;
        ExtendedFuse = config.ExtendedFuse;
        LockBits = config.LockBits;
        SignatureRow = (byte[])config.SignatureRow.Clone();
        _buffer = new ushort[PageWords];
        _loaded = new bool[PageWords];
        ClearBuffer();
        if (config.SpmReadyInterrupt != 0)
        {
            // "The SPM ready Interrupt will be executed as long as the SPMEN bit in the SPMCSR Register is cleared."
            _spmReady = new InterruptConfig(
                address: config.SpmReadyInterrupt,
                enableRegister: config.Spmcsr,
                enableMask: SPMIE,
                flagRegister: config.Spmcsr,
                flagMask: SPMEN,
                constant: true,
                inverseFlag: true
            )
            {
                // "SPM/EEPROM Ready" is a wake-up source of idle and ADC noise reduction only (Sleep Modes)
                WakesFromIdleAndAdcOnly = true
            };
        }
        _expireAction = () =>
        {
            _command = 0;
            ClearCommandBits();
            UpdateRedirect();
        };
        _completeAction = Complete;
        _ivceAction = IvceTick;

        cpu._selfProgramming = this;
        cpu.OnPeripheralReset += Reset;
        // Constructing the peripheral models the power-on of the chip
        if (BootReset) cpu.Pc = BootStart;

        cpu.Mmio.RegisterWrite(config.Spmcsr, (value, oldValue, _, mask) =>
        {
            value = (byte)((oldValue & ~mask) | (value & mask));
            var data = cpu.Mmio.Data;
            var spmie = _spmReady != null ? value & SPMIE : 0;
            // "an EEPROM write operation will block all software programming to Flash"
            if (_busy || (data[config.Eecr] & EEPE) != 0)
            {
                data[config.Spmcsr] = (byte)((oldValue & ~SPMIE) | spmie);
            }
            else
            {
                // "If the RWWSRE bit is written while the Flash is being loaded, the Flash load operation will abort"
                if ((value & RWWSRE) != 0) ClearBuffer();
                var command = (byte)(value & Commands);
                // Only these combinations have an effect; any other is ignored
                if (command is not (SPMEN or PGERS | SPMEN or PGWRT | SPMEN or BLBSET | SPMEN or RWWSRE | SPMEN or SIGRD | SPMEN))
                    command = 0;
                data[config.Spmcsr] = (byte)((oldValue & RWWSB) | spmie | command);
                _command = command;
                cpu.CancelClockEvent(_expireEvent);
                if (command != 0)
                {
                    _armedAt = cpu.Cycles;
                    _expireEvent = cpu.ScheduleClockEvent(_expireAction, 5);
                }
                UpdateRedirect();
            }
            if (_spmReady != null)
            {
                if ((data[config.Spmcsr] & SPMEN) != 0) cpu.ClearInterrupt(_spmReady, false);
                else cpu.UpdateInterruptEnable(_spmReady, data[config.Spmcsr]);
            }
            return true;
        });

        if (_boot && config.Mcucr != 0)
        {
            cpu.Mmio.RegisterWrite(config.Mcucr, (value, oldValue, _, mask) =>
            {
                value = (byte)((oldValue & ~mask) | (value & mask));
                var ivsel = oldValue & IVSEL;
                if ((value & IVCE) != 0)
                {
                    // "Interrupts are disabled in the cycle IVCE is set"; IVSEL keeps its value
                    _ivceAt = cpu.Cycles;
                    cpu.CancelClockEvent(_ivceEvent);
                    cpu.HoldInterrupts();
                    _ivceEvent = cpu.ScheduleClockEvent(_ivceAction, 1);
                    cpu.Mmio.Data[config.Mcucr] = (byte)((value & ~IVSEL) | ivsel | IVCE);
                    return true;
                }
                if ((oldValue & IVCE) != 0 && cpu.Cycles <= _ivceAt + 4)
                {
                    // "they remain disabled until after the instruction following the write to IVSEL"
                    ivsel = value & IVSEL;
                    cpu.CancelClockEvent(_ivceEvent);
                    cpu.HoldInterrupts();
                    cpu._vectorBase = ivsel != 0 ? BootStart : 0;
                }
                cpu.Mmio.Data[config.Mcucr] = (byte)((value & ~(IVSEL | IVCE)) | ivsel);
                return true;
            });
        }
    }

    /// <summary>Runs the SPM instruction at <c>Cpu.Pc</c>.</summary>
    internal void Spm()
    {
        var command = _command;
        // No command written within the last four cycles, or SIGRD ("An SPM instruction ... will have no effect")
        if (command == 0 || command == (SIGRD | SPMEN) || _cpu.Cycles > _armedAt + 4) return;
        // Megas: "the SPM instruction can initiate a programming when executing from the BLS only".
        // ATtinies: "The SPM instruction is disabled by default but it can be enabled by programming the SELFPRGEN fuse".
        if (_boot ? _cpu.Pc < BootStart : (ExtendedFuse & 1) != 0) return;
        _cpu.CancelClockEvent(_expireEvent);
        _command = 0;
        var data = _cpu.Mmio.Data;
        var z = (uint)_cpu.GetReg16(30);
        if (_cpu._flashWords > 0x8000) z |= (uint)data[Rampz] << 16;
        var word = (z >> 1) % _cpu._flashWords;
        var page = word & ~(uint)(PageWords - 1);
        switch (command)
        {
            case SPMEN:
                // "it is not possible to write more than one time to each address without erasing the temporary buffer"
                var i = (int)(word & (uint)(PageWords - 1));
                if (!_loaded[i])
                {
                    _buffer[i] = _cpu.GetReg16(0);
                    _loaded[i] = true;
                }
                // "the RWWSB bit will automatically be cleared if a page load operation is initiated"
                data[_config.Spmcsr] &= unchecked((byte)~RWWSB);
                ClearCommandBits();
                break;
            case PGERS | SPMEN:
            case PGWRT | SPMEN:
                // BLB01 / BLB11 programmed: "SPM is not allowed to write to the Application / Boot Loader section"
                var bootPage = _boot && page >= BootStart;
                if (_boot && (LockBits & (bootPage ? 0x10 : 0x04)) == 0)
                {
                    ClearCommandBits();
                    break;
                }
                Start(command, page);
                break;
            case BLBSET | SPMEN:
                // ATtinies: RFLB only reads; there are no boot lock bits to set
                if (!_boot)
                {
                    ClearCommandBits();
                    break;
                }
                // "If bits 5...0 in R0 are cleared (zero), the corresponding Lock bit will be programmed"
                _pendingLock = (byte)(LockBits & (data[0] | 0xc0));
                Start(command, 0);
                break;
            case RWWSRE | SPMEN:
                // The buffer was cleared when RWWSRE (CTPB) was written
                data[_config.Spmcsr] &= unchecked((byte)~RWWSB);
                ClearCommandBits();
                break;
        }
        UpdateRedirect();
    }

    /// <summary>The byte LPM/ELPM loads while <c>Cpu._lpmRedirect</c> is set.</summary>
    internal byte ReadProgramByte(uint address)
    {
        var command = _command;
        if ((command == (SIGRD | SPMEN) || command == (BLBSET | SPMEN)) && _cpu.Cycles <= _armedAt + 3)
        {
            // "The SIGRD and SPMEN bits will auto-clear upon completion of reading"
            _cpu.CancelClockEvent(_expireEvent);
            _command = 0;
            ClearCommandBits();
            UpdateRedirect();
            var z = (int)(address & 0xffff);
            if (command == (SIGRD | SPMEN)) return z < SignatureRow.Length ? SignatureRow[z] : (byte)0xff;
            // Z = 0x0000 low fuse, 0x0001 lock bits, 0x0002 extended fuse, 0x0003 high fuse
            return (z & 3) switch { 0 => LowFuse, 1 => LockBits, 2 => ExtendedFuse, _ => _highFuse };
        }
        // "the RWW section cannot be accessed" while RWWSB is set: the datasheet leaves the result undefined
        if ((_cpu.Mmio.Data[_config.Spmcsr] & RWWSB) != 0 && address < _cpu._flashWords * 2 && address >> 1 < NrwwStart)
            return 0xff;
        return _cpu.ReadProgramByte(address);
    }

    private void Start(byte command, uint page)
    {
        _busy = true;
        _busyCommand = command;
        _busyPage = page;
        var duration = (int)Math.Max(1, Math.Round(FrequencyHz * ProgrammingTimeSeconds));
        // "When erasing or writing a page located inside the NRWW section, the CPU is halted during the entire operation"
        // (ATtinies: "The CPU is halted during the Page Erase operation"). Lock bits: "the entire Flash can be read".
        if (command != (BLBSET | SPMEN) && (!_boot || page >= NrwwStart))
        {
            _cpu.Cycles += (ulong)duration;
            Complete();
            return;
        }
        // SPMEN and the command bit stay set until the operation is done
        if (command != (BLBSET | SPMEN)) _cpu.Mmio.Data[_config.Spmcsr] |= RWWSB;
        _cpu.ScheduleClockEvent(_completeAction, duration);
    }

    private void Complete()
    {
        if (!_busy) return;
        _busy = false;
        var flash = _cpu.ProgramMemory;
        switch (_busyCommand)
        {
            case PGERS | SPMEN:
                Array.Fill(flash, (ushort)0xffff, (int)_busyPage, PageWords);
                break;
            case PGWRT | SPMEN:
                // Programming can only clear bits, so a page that was not erased gets the AND of both
                for (var i = 0; i < PageWords; i++) flash[_busyPage + i] &= _buffer[i];
                // "The temporary buffer will auto-erase after a Page Write operation"
                ClearBuffer();
                break;
            case BLBSET | SPMEN:
                LockBits = _pendingLock;
                break;
        }
        ClearCommandBits();
        UpdateRedirect();
    }

    // Clears SPMEN and the command bits (RWWSB and SPMIE stay), which raises the SPM ready interrupt if enabled
    private void ClearCommandBits()
    {
        _cpu.Mmio.Data[_config.Spmcsr] &= RWWSB | SPMIE;
        if (_spmReady != null) _cpu.SetInterruptFlag(_spmReady);
    }

    private void UpdateRedirect()
    {
        _cpu._lpmRedirect = _command is (SIGRD | SPMEN) or (BLBSET | SPMEN) ||
                            (_cpu.Mmio.Data[_config.Spmcsr] & RWWSB) != 0;
    }

    private void ClearBuffer()
    {
        Array.Fill(_buffer, (ushort)0xffff);
        Array.Clear(_loaded);
    }

    // Holds interrupts each cycle until IVCE clears: "If IVSEL is not written, interrupts remain disabled for four cycles"
    private void IvceTick()
    {
        if (_cpu.Cycles >= _ivceAt + 4)
        {
            _cpu.Mmio.Data[_config.Mcucr] &= unchecked((byte)~IVCE);
            return;
        }
        _cpu.HoldInterrupts();
        _ivceEvent = _cpu.ScheduleClockEvent(_ivceAction, 1);
    }

    private void Reset()
    {
        // "If a reset occurs while a write operation is in progress, the write operation will be completed"
        Complete();
        _command = 0;
        // The temporary buffer "is also erased after a system reset"
        ClearBuffer();
        _cpu._lpmRedirect = false;
        // MCUCR (IVSEL) and SPMCSR were zeroed by Cpu.Reset
        _cpu._vectorBase = 0;
        if (BootReset) _cpu.Pc = BootStart;
    }
}

public class SelfProgrammingConfig
{
    /// <summary>Word address of the SPM READY vector; 0 on a part without one.</summary>
    public byte SpmReadyInterrupt { get; set; }
    public ushort Spmcsr { get; set; }
    /// <summary>Data address of MCUCR, which holds IVSEL and IVCE; 0 on a part without a boot section.</summary>
    public ushort Mcucr { get; set; }
    /// <summary>Data address of EECR: SPMCSR writes are ignored while its EEPE is set.</summary>
    public ushort Eecr { get; set; }
    public int PageBytes { get; set; }
    /// <summary>Boot section size in words for BOOTSZ1:0 = 00, 01, 10, 11; null on a part without a boot section.</summary>
    public int[]? BootSizeWords { get; set; }
    public byte LowFuse { get; set; }
    public byte HighFuse { get; set; }
    public byte ExtendedFuse { get; set; }
    public byte LockBits { get; set; }
    public byte[] SignatureRow { get; set; } = [];
}
