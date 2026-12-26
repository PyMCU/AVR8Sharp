namespace AVR8Sharp.Core.Peripherals;

/// <summary>
/// The external memory interface (XMEM) of the ATmega640/1280/2560: XMCRA and XMCRB, the data addresses
/// above the internal SRAM, their split into a lower and an upper sector with wait states of their own,
/// and the high address pins that XMM releases to port C.
/// <para>
/// With SRE set, a load or store above the internal SRAM reads or writes <see cref="Memory"/>, indexed by
/// the address on the external bus, or goes to <see cref="ReadExternal"/> and <see cref="WriteExternal"/>
/// for a host that models the device itself, and costs the extra cycles of its sector. With SRE clear the
/// address behaves as it does on a CPU without the interface. The memory keeps its contents across a reset:
/// it is a device outside the chip.
/// </para>
/// <para>
/// The stack may lie in external memory: PUSH, POP, the calls, the returns and the interrupt entry then pay
/// the same extra cycles per byte ("if the Stack is placed in external SRAM, interrupts, subroutine calls and
/// returns take three clock cycles extra because the three-byte program counter is pushed and popped").
/// </para>
/// <para>
/// Not modelled: the bus cycles on the pins (AD7:0, A15:8, ALE, RD and WR stay at their idle levels during
/// an access) and the bus keeper (XMBK is stored and does nothing). A host that calls
/// <see cref="Cpu.ReadData"/> or <see cref="Cpu.WriteData"/> at an external address is charged the extra
/// cycles as an instruction would be.
/// </para>
/// </summary>
public sealed class ExternalMemoryPeripheral
{
    const int SRE = 1 << 7;
    const int XMBK = 1 << 7;
    const int XMM = 7;

    /// <summary>ATmega640/1280/2560: XMCRA 0x74, XMCRB 0x75, internal SRAM up to 0x21FF, AD7:0 on port A, A15:8 on port C, WR, RD and ALE on PG0, PG1 and PG2.</summary>
    public static readonly ExternalMemoryConfig Atmega2560Config = new(
        xmcra: 0x74, xmcrb: 0x75, internalEnd: 0x21ff, portA: 0x22, portC: 0x28, portG: 0x34);

    private readonly Cpu _cpu;
    private readonly ExternalMemoryConfig _config;
    private readonly Func<ushort, byte> _read;
    private readonly Func<byte, byte, ushort, byte, bool> _write;
    private bool _installed;
    private bool _enabled;
    // First address of the upper sector, and the extra cycles of an access in each sector
    private int _upperStart;
    private int _lowerCycles;
    private int _upperCycles;
    // The bus address bits that come from the released port C pins instead of the CPU's address
    private int _released;

    /// <summary>The external memory, 64 KB indexed by the address on the external bus. A host may preload and inspect it.</summary>
    public byte[] Memory { get; } = new byte[0x10000];

    /// <summary>When set, asked for the byte at a bus address on each external read, instead of <see cref="Memory"/>.</summary>
    public Func<ushort, byte>? ReadExternal;

    /// <summary>When set, given the bus address and the byte of each external write, instead of <see cref="Memory"/>.</summary>
    public Action<ushort, byte>? WriteExternal;

    /// <summary>XMCRA SRE: the interface is enabled.</summary>
    public bool Enabled => _enabled;

    /// <param name="cpu">The CPU; its data array ends at <see cref="ExternalMemoryConfig.InternalEnd"/></param>
    /// <param name="config">Register addresses and ports of the chip</param>
    public ExternalMemoryPeripheral(Cpu cpu, ExternalMemoryConfig config)
    {
        _cpu = cpu;
        cpu._externalMemory = this;
        _config = config;
        _read = Read;
        _write = Write;
        cpu.Mmio.RegisterWrite(config.Xmcra, WriteXmcra);
        cpu.Mmio.RegisterWrite(config.Xmcrb, WriteXmcrb);
        cpu.OnPeripheralReset += Configure;
        Configure();
    }

    /// <summary>
    /// The address the external device sees for a data address: "When the External Memory is enabled, all
    /// Port C pins are default used for the high address byte"; the pins XMM releases are normal port pins,
    /// so those address lines carry the level on the pin, as PINC reads it.
    /// </summary>
    public ushort BusAddress(ushort address) =>
        (ushort)((address & ~_released) | ((_cpu.Mmio.Data[_config.PinC] << 8) & _released));

    private bool WriteXmcra(byte value, byte old, ushort address, byte mask)
    {
        _cpu.Mmio.Data[address] = (byte)((old & ~mask) | (value & mask));
        Configure();
        return true;
    }

    private bool WriteXmcrb(byte value, byte old, ushort address, byte mask)
    {
        // Bits 6:3 "are reserved and will always read as zero"
        _cpu.Mmio.Data[address] = (byte)(((old & ~mask) | (value & mask)) & (XMBK | XMM));
        Configure();
        return true;
    }

    private void Configure()
    {
        var xmcra = _cpu.Mmio.Data[_config.Xmcra];
        _enabled = (xmcra & SRE) != 0;
        // Installed the first time SRE is set, so that a chip that never enables the interface pays nothing
        if (_enabled && !_installed) Install();
        // Table 9-2: SRL2:0 = 00x make the whole external space the upper sector, n >= 2 puts the limit at n * 0x2000
        var srl = (xmcra >> 4) & 7;
        _upperStart = srl < 2 ? _config.InternalEnd + 1 : srl * 0x2000;
        // "one additional clock cycle per byte", and "two, three, or four additional clock cycles for one, two,
        // and three wait-states"; SRWn1:0 = 11 is two cycles during the strobe and one before the new address
        _lowerCycles = 1 + (xmcra & 3);
        _upperCycles = 1 + ((xmcra >> 2) & 3);
        // Table 9-4: XMM = 1..6 release PC7 down to PC(8 - XMM), XMM = 7 the full port
        var xmm = _cpu.Mmio.Data[_config.Xmcrb] & XMM;
        _released = (xmm == 7 ? 0xff : (0xff00 >> xmm) & 0xff) << 8;
        UpdatePins();
    }

    private void Install()
    {
        _installed = true;
        // From the top down, so that the hook tables grow once
        for (var address = 0xffff; address > _config.InternalEnd; address--) {
            _cpu.Mmio.RegisterRead((ushort)address, _read);
            _cpu.Mmio.RegisterWrite((ushort)address, _write);
        }
    }

    private byte Read(ushort address)
    {
        // As without the interface: "when the XMEM interface is disabled, the address space above the
        // internal SRAM boundary is not mapped into the internal SRAM"
        if (!_enabled) return _cpu.Mmio.Data[address];
        _cpu.Cycles += (ulong)(address < _upperStart ? _lowerCycles : _upperCycles);
        var bus = BusAddress(address);
        return ReadExternal != null ? ReadExternal(bus) : Memory[bus];
    }

    // The mask of SBI and CBI never reaches here: they address the I/O space only
    private bool Write(byte value, byte old, ushort address, byte mask)
    {
        // Not vetoed: the data array takes the write as it would without the interface
        if (!_enabled) return false;
        _cpu.Cycles += (ulong)(address < _upperStart ? _lowerCycles : _upperCycles);
        var bus = BusAddress(address);
        if (WriteExternal != null) WriteExternal(bus, value);
        else Memory[bus] = value;
        return true;
    }

    // "The SRE bit overrides any pin direction settings": Tables 13-4, 13-5, 13-10, 13-11 and 13-23, between accesses
    private void UpdatePins()
    {
        var on = _enabled ? 0xff : 0;
        // AD7:0: DDOV = WR | ADA, an input between accesses, with the pull-up of PORTA (PUOV)
        _cpu.GpioByPort.GetValueOrDefault(_config.PortA)?.OverridePins(0xff, (byte)on, 0, 0);
        // A15:8 driven, except the pins XMM releases; no access is put on them, so they stay low
        var high = (byte)(on & ~(_released >> 8));
        _cpu.GpioByPort.GetValueOrDefault(_config.PortC)?.OverridePins(0xff, high, high, high);
        var portG = _cpu.GpioByPort.GetValueOrDefault(_config.PortG);
        if (portG == null) return;
        // WR and RD are strobes active low, ALE "is low during a data transfer"
        portG.SetAlternateValue(0, true);
        portG.SetAlternateValue(1, true);
        portG.SetAlternateValue(2, false);
        portG.OverridePins(0x07, (byte)(on & 0x07), 0x07, (byte)(on & 0x07));
    }
}

/// <summary>Where a chip keeps the external memory interface.</summary>
public class ExternalMemoryConfig(ushort xmcra, ushort xmcrb, ushort internalEnd, ushort portA, ushort portC, ushort portG)
{
    public readonly ushort Xmcra = xmcra;
    public readonly ushort Xmcrb = xmcrb;

    /// <summary>The last internal data address; the external memory starts after it.</summary>
    public readonly ushort InternalEnd = internalEnd;

    /// <summary>PORT address of the port with AD7:0, the multiplexed low address and data.</summary>
    public readonly ushort PortA = portA;

    /// <summary>PORT address of the port with A15:8, the high address.</summary>
    public readonly ushort PortC = portC;

    /// <summary>PORT address of the port with WR, RD and ALE on its pins 0, 1 and 2.</summary>
    public readonly ushort PortG = portG;

    // PINx, DDRx and PORTx are consecutive on every AVR
    internal ushort PinC => (ushort)(PortC - 2);
}
