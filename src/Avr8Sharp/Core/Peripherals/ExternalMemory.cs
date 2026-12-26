namespace AVR8Sharp.Core.Peripherals;

/// <summary>
/// The external memory interface (XMEM) of the ATmega640/1280/2560: XMCRA and XMCRB, the data addresses
/// above the internal SRAM, their split into a lower and an upper sector with wait states of their own,
/// the high address pins that XMM releases to port C, the bus cycle on AD7:0, A15:8, ALE, RD and WR, and
/// the bus keeper on AD7:0.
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
/// The bus cycle follows Figures 9-3 to 9-6 at the resolution of whole CPU cycles, T1 being the first cycle of
/// the instruction: the address on A15:8 and AD7:0 with ALE high in T2, then ALE low with the data and the
/// strobe from T3. An edge the figures draw inside a cycle is placed at the nearest cycle start, an edge in the
/// middle of a cycle at the later one; edges of the same cycle reach the listeners in the order of the figure.
/// A listener dates each with <see cref="Cpu.EventCycle"/>. A read takes the level of AD7:0 at the rising edge
/// of RD where a host drives the pins (with <see cref="GpioPort.SetPinValue(byte, bool)"/> from a listener of
/// the falling edge, or before the access), and the byte of <see cref="ReadExternal"/> or <see cref="Memory"/>
/// on the other pins, which that device drives during the strobe. Without a listener on ports A, C and G the
/// intermediate edges are skipped: the pins end at the same levels.
/// </para>
/// <para>
/// Internal accesses by LD, LDS, LDD, ST, STS and STD to the internal SRAM put the address on the bus and pulse
/// ALE, without RD and WR, and so do the bytes PUSH, POP, the calls, the returns and the interrupt entry move on
/// a stack there (one byte a cycle, in the last cycles of the instruction). Not modelled: accesses to the
/// registers and the I/O space. A host that calls
/// <see cref="Cpu.ReadData"/> or <see cref="Cpu.WriteData"/> at an external address is charged the extra
/// cycles as an instruction would be.
/// </para>
/// </summary>
public sealed class ExternalMemoryPeripheral
{
    const int SRE = 1 << 7;
    const int XMBK = 1 << 7;
    const int XMM = 7;
    // Port G: WR, RD and ALE
    const byte WR = 0, RD = 1, ALE = 2;

    /// <summary>ATmega640/1280/2560: XMCRA 0x74, XMCRB 0x75, internal SRAM 0x200 to 0x21FF, AD7:0 on port A, A15:8 on port C, WR, RD and ALE on PG0, PG1 and PG2.</summary>
    public static readonly ExternalMemoryConfig Atmega2560Config = new(
        xmcra: 0x74, xmcrb: 0x75, internalEnd: 0x21ff, portA: 0x22, portC: 0x28, portG: 0x34);

    private readonly Cpu _cpu;
    private readonly ExternalMemoryConfig _config;
    private readonly Func<ushort, byte> _read;
    private readonly Func<byte, byte, ushort, byte, bool> _write;
    private readonly Func<ushort, byte> _readInternal;
    private readonly Func<byte, byte, ushort, byte, bool> _writeInternal;
    private bool _installed;
    private bool _enabled;
    // First address of the upper sector, and the wait-state setting SRWn1:0 of each sector
    private int _upperStart;
    private int _lowerWait;
    private int _upperWait;
    // The bus address bits that come from the released port C pins instead of the CPU's address
    private int _released;
    private GpioPort? _portA, _portC, _portG;
    // The cycle after the last bus cycle, the program counter and the cycle counter it left: a byte that comes
    // with both unchanged belongs to the same call, return or interrupt entry and starts its cycle there
    private ulong _busFree;
    private uint _busPc;
    private ulong _busLeft = ulong.MaxValue;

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
        _readInternal = ReadInternal;
        _writeInternal = WriteInternal;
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
        _portA = _cpu.GpioByPort.GetValueOrDefault(_config.PortA);
        _portC = _cpu.GpioByPort.GetValueOrDefault(_config.PortC);
        _portG = _cpu.GpioByPort.GetValueOrDefault(_config.PortG);
        var xmcra = _cpu.Mmio.Data[_config.Xmcra];
        var enabled = (xmcra & SRE) != 0;
        // Installed the first time SRE is set, so that a chip that never enables the interface pays nothing
        if (enabled && !_installed) Install();
        if (enabled != _enabled && _installed) HookInternalReads(enabled);
        _enabled = enabled;
        // The stack instructions take their slow path from the start of the internal SRAM while SRE is set, so
        // that StackByte sees their bytes; from the end of the data array otherwise, as on a chip without it
        _cpu._stackLimit = enabled ? _config.SramStart : _cpu._ram.Length;
        // Table 9-2: SRL2:0 = 00x make the whole external space the upper sector, n >= 2 puts the limit at n * 0x2000
        var srl = (xmcra >> 4) & 7;
        _upperStart = srl < 2 ? _config.InternalEnd + 1 : srl * 0x2000;
        _lowerWait = xmcra & 3;
        _upperWait = (xmcra >> 2) & 3;
        // Table 9-4: XMM = 1..6 release PC7 down to PC(8 - XMM), XMM = 7 the full port
        var xmcrb = _cpu.Mmio.Data[_config.Xmcrb];
        var xmm = xmcrb & XMM;
        _released = (xmm == 7 ? 0xff : (0xff00 >> xmm) & 0xff) << 8;
        // "XMBK is not qualified with SRE, so even if the XMEM interface is disabled, the bus keepers are still
        // activated as long as XMBK is one"
        var keeper = (xmcrb & XMBK) != 0 ? (byte)0xff : (byte)0;
        if (_portA != null && _portA.Keeper != keeper) _portA.Keeper = keeper;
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
        // The write hooks cannot be taken off again: with SRE clear they return at once and leave the store to the array
        for (var address = _config.SramStart; address <= _config.InternalEnd; address++) {
            _cpu.Mmio.RegisterWrite((ushort)address, _writeInternal);
        }
    }

    // The internal SRAM shows on the bus only while SRE is set; without it a load there is plain memory again
    private void HookInternalReads(bool on)
    {
        var hook = on ? _readInternal : null;
        for (var address = _config.SramStart; address <= _config.InternalEnd; address++) {
            _cpu.Mmio.RegisterRead((ushort)address, hook!);
        }
    }

    // "Accessing external SRAM takes one additional clock cycle per byte", and "two, three, or four additional
    // clock cycles for one, two, and three wait-states"
    private int WaitOf(ushort address) => address < _upperStart ? _lowerWait : _upperWait;

    private byte Read(ushort address)
    {
        // As without the interface: "when the XMEM interface is disabled, the address space above the
        // internal SRAM boundary is not mapped into the internal SRAM"
        if (!_enabled) return _cpu.Mmio.Data[address];
        var wait = WaitOf(address);
        var now = _cpu.Cycles;
        var value = BusCycle(BusAddress(address), wait, Access.Read, 0);
        _busLeft = _cpu.Cycles = now + 1 + (ulong)wait;
        return value;
    }

    // The mask of SBI and CBI never reaches here: they address the I/O space only
    private bool Write(byte value, byte old, ushort address, byte mask)
    {
        // Not vetoed: the data array takes the write as it would without the interface
        if (!_enabled) return false;
        var wait = WaitOf(address);
        var now = _cpu.Cycles;
        BusCycle(BusAddress(address), wait, Access.Write, value);
        _busLeft = _cpu.Cycles = now + 1 + (ulong)wait;
        return true;
    }

    // "When the XMEM interface is enabled, also an internal access will cause activity on address, data and ALE
    // ports, but the RD and WR strobes will not toggle during internal access"
    private byte ReadInternal(ushort address)
    {
        if (_enabled) BusCycle(address, 0, Access.Internal, 0);
        return _cpu.Mmio.Data[address];
    }

    private bool WriteInternal(byte value, byte old, ushort address, byte mask)
    {
        if (_enabled) BusCycle(address, 0, Access.Internal, 0);
        return false;
    }

    /// <summary>
    /// A byte a stack instruction pushes to or pops from the internal SRAM, with SRE set: an internal access whose
    /// address goes out in cycle <paramref name="t2"/>. The datasheet gives no timing for the bytes of a call, a
    /// return or the interrupt entry; they take the last cycles of the instruction, one each.
    /// </summary>
    internal void StackByte(int address, ulong t2)
    {
        if (address >= _config.SramStart) BusCycle((ushort)address, 0, Access.Internal, 0, t2 - 1);
    }

    private enum Access { Internal, Read, Write }

    /// <summary>
    /// Figures 9-3 to 9-6 on the pins, for an access at bus address <paramref name="bus"/> with the wait-state
    /// setting <paramref name="wait"/> (SRWn1:0). Restores the cycle counter it moves to date the edges.
    /// </summary>
    private unsafe byte BusCycle(ushort bus, int wait, Access access, byte data, ulong at = ulong.MaxValue)
    {
        var portA = _portA;
        var keeper = portA != null && portA.Keeper != 0;
        _cpu.DateByCycleCounter();
        var now = _cpu.Cycles;
        // T1 is the first cycle of the instruction; the loads and stores access in their second, after counting it
        var pc = _cpu.Pc;
        var flash = _cpu._flash;
        var words = _cpu._flashWords;
        var opcode = pc < words ? flash[pc] : (ushort)0;
        var t1 = now;
        // (PUSH, which IsStore takes in as well, writes before it counts)
        if (IsLoad(opcode) || IsStore(opcode) && (opcode & 0xfe0f) != 0x920f) t1--;
        // The instruction after a load or store that reads PINA, PINC or PING in its first cycle, the cycle the
        // access ends on, sees the pins as they were in the cycle before: the edges from then on are armed for it
        // below, and need the full sequence to be told apart
        _readers = 0;
        var next = pc + ((opcode & 0xfc0f) == 0x9000 ? 2u : 1u);
        var nextOpcode = flash[next < words ? next : 0];
        // IN, SBIC or SBIS after POP, PUSH or a load or store; a call, a return or an interrupt goes elsewhere
        // and arms nothing
        if (((nextOpcode & 0xf800) == 0xb000 || (nextOpcode & 0xfd00) == 0x9900) &&
            (IsLoad(opcode) || IsStore(opcode) || (opcode & 0xfe0f) == 0x900f)) {
            if (_portA?.ReadsPinInFirstCycle(next) == true) _readers |= 1;
            if (_portC?.ReadsPinInFirstCycle(next) == true) _readers |= 2;
            if (_portG?.ReadsPinInFirstCycle(next) == true) _readers |= 4;
        }
        var full = _readers != 0 || (portA?.HasListeners ?? false) || (_portC?.HasListeners ?? false) || (_portG?.HasListeners ?? false);
        // The bytes of a call or a return follow each other
        if (at != ulong.MaxValue) t1 = at;
        else if (pc == _busPc && now == _busLeft && t1 < _busFree) t1 = _busFree;
        _busPc = pc;
        _busLeft = now;
        // Table 9-3: SRWn1:0 = 11 waits two cycles during the strobe and one before the next address
        var strobeEnd = t1 + 3 + (ulong)(wait == 3 ? 2 : wait);
        _busFree = access == Access.Internal ? t1 + 2 : t1 + 3 + (ulong)wait;
        _snapped = false;

        // T2: "When ALE goes from high-to-low, there is a valid address on AD7:0"; ALE rises in the middle of T1
        // and falls in the middle of T2, both placed at the later cycle
        if (full) At(t1 + 1);
        _portC?.SetAlternateValues(0xff, (byte)(bus >> 8));
        if (full || (access == Access.Internal && keeper)) DriveAd(portA, (byte)bus);
        if (full) {
            _portG?.SetAlternateValue(ALE, true);
            At(t1 + 2);
            _portG?.SetAlternateValue(ALE, false);
        }
        byte value = 0;
        switch (access) {
            case Access.Internal:
                // The internal access ends with T2; the next address comes with the next access
                if (full || keeper) ReleaseAd(portA);
                break;
            case Access.Write:
                // T3: the data on AD7:0 and WR low, for one cycle more per wait state
                if (full || keeper) DriveAd(portA, data);
                if (full) {
                    _portG?.SetAlternateValue(WR, false);
                    At(strobeEnd);
                    _portG?.SetAlternateValue(WR, true);
                }
                if (WriteExternal != null) WriteExternal(bus, data);
                else Memory[bus] = data;
                // The data stays one cycle after the instruction (the cycle of the next one's ALE pulse)
                if (full) At(_busFree + 1);
                if (full || keeper) ReleaseAd(portA);
                break;
            case Access.Read:
                // T3: AD7:0 released, RD low, and the device answers
                if (full) {
                    ReleaseAd(portA);
                    _portG?.SetAlternateValue(RD, false);
                }
                var host = portA?.DrivenPins ?? 0;
                var answer = host == 0xff ? (byte)0 : ReadExternal != null ? ReadExternal(bus) : Memory[bus];
                var device = (byte)~host;
                if (portA != null && device != 0 && (full || keeper)) portA.DriveInputs(device, answer);
                if (full) At(strobeEnd);
                // The data is taken at the rising edge of RD ("tDVRH": data valid before RD high)
                var pins = portA != null ? _cpu.Mmio.Data[_config.PinA] : (byte)0;
                value = (byte)((pins & host) | (answer & device));
                _portG?.SetAlternateValue(RD, true);
                if (portA != null && device != 0 && (full || keeper)) portA.ReleaseInputs(device);
                break;
        }
        _cpu.Cycles = now;
        if (_snapped) {
            Arm(_portA, 1, _snapA, _config.PinA);
            Arm(_portC, 2, _snapC, _config.PinC);
            Arm(_portG, 4, _snapG, _config.PinG);
        }
        return value;
    }

    // The ports whose PINx the next instruction reads in its first cycle (bits 0, 1, 2 for A, C, G), and their pins
    // as that instruction sees them: before the first edge dated on or after the cycle it starts on
    private int _readers;
    private bool _snapped;
    private byte _snapA, _snapC, _snapG;
    private ulong _snapFrom;

    // Dates the edges that follow at cycle t
    private void At(ulong t)
    {
        if (_readers != 0 && !_snapped && t >= _busFree) {
            _snapped = true;
            var data = _cpu.Mmio.Data;
            _snapA = data[_config.PinA];
            _snapC = data[_config.PinC];
            _snapG = data[_config.PinG];
            // "a level on the pin at cycle t reads in PINx from t + 1"
            _snapFrom = t + 1;
        }
        _cpu.Cycles = t;
    }

    private void Arm(GpioPort? port, int reader, byte before, ushort pin)
    {
        if (port != null && (_readers & reader) != 0 && _cpu.Mmio.Data[pin] != before) port.ArmRead(before, _snapFrom);
    }

    private static bool IsStore(ushort opcode) =>
        (opcode & 0xd200) == 0x8200 || ((opcode & 0xfe00) == 0x9200 && (opcode & 0xf) is 0 or 1 or 2 or 9 or 10 or 12 or 13 or 14 or 15);

    // LD, LDD and LDS read in their second cycle, after counting the first; POP, RET and RETI read before counting
    private static bool IsLoad(ushort opcode) =>
        (opcode & 0xd200) == 0x8000 || ((opcode & 0xfe00) == 0x9000 && (opcode & 0xf) is 0 or 1 or 2 or 9 or 10 or 12 or 13 or 14);

    // Tables 13-4 and 13-5: DDOV = WR | ADA, PVOV = A • ADA | D OUTPUT • WR
    private static void DriveAd(GpioPort? port, byte levels)
    {
        if (port == null) return;
        port.SetAlternateValues(0xff, levels);
        port.OverridePins(0xff, 0xff, 0xff, 0xff);
    }

    // "the bus-keeper will keep the previous value on the AD7:0 bus while these lines are tri-stated by the XMEM interface"
    private static void ReleaseAd(GpioPort? port) => port?.OverridePins(0xff, 0xff, 0, 0);

    // "The SRE bit overrides any pin direction settings": Tables 13-4, 13-5, 13-10, 13-11 and 13-23, between accesses
    private void UpdatePins()
    {
        var on = _enabled ? 0xff : 0;
        // AD7:0: DDOV = WR | ADA, an input between accesses, with the pull-up of PORTA (PUOV)
        _portA?.OverridePins(0xff, (byte)on, 0, 0);
        // A15:8 driven, except the pins XMM releases, with the last address (low until the first access)
        var high = (byte)(on & ~(_released >> 8));
        _portC?.OverridePins(0xff, high, high, high);
        var portG = _portG;
        if (portG == null) return;
        // WR and RD are strobes active low, ALE "is low during a data transfer"
        portG.SetAlternateValue(WR, true);
        portG.SetAlternateValue(RD, true);
        portG.SetAlternateValue(ALE, false);
        portG.OverridePins(0x07, (byte)(on & 0x07), 0x07, (byte)(on & 0x07));
    }
}

/// <summary>Where a chip keeps the external memory interface.</summary>
public class ExternalMemoryConfig(ushort xmcra, ushort xmcrb, ushort internalEnd, ushort portA, ushort portC, ushort portG, ushort sramStart = 0x200)
{
    public readonly ushort Xmcra = xmcra;
    public readonly ushort Xmcrb = xmcrb;

    /// <summary>The last internal data address; the external memory starts after it.</summary>
    public readonly ushort InternalEnd = internalEnd;

    /// <summary>The first address of the internal SRAM, whose accesses also show on the bus.</summary>
    public readonly ushort SramStart = sramStart;

    /// <summary>PORT address of the port with AD7:0, the multiplexed low address and data.</summary>
    public readonly ushort PortA = portA;

    /// <summary>PORT address of the port with A15:8, the high address.</summary>
    public readonly ushort PortC = portC;

    /// <summary>PORT address of the port with WR, RD and ALE on its pins 0, 1 and 2.</summary>
    public readonly ushort PortG = portG;

    // PINx, DDRx and PORTx are consecutive on every AVR
    internal ushort PinA => (ushort)(PortA - 2);
    internal ushort PinC => (ushort)(PortC - 2);
    internal ushort PinG => (ushort)(PortG - 2);
}
