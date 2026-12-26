#nullable enable
using System.Numerics;
using System.Runtime.CompilerServices;
using Avr8Sharp.Core.Memory;

namespace AVR8Sharp.Core.Memory;

public unsafe class MmioController
{
    public byte[] Data { get; }

    // First byte of Data, which is allocated on the Pinned Object Heap and therefore never moves.
    // Only valid while this object (which holds Data) is reachable.
    internal readonly byte* DataPtr;

    public DataView DataView { get; }

    // Both hook tables cover addresses [0, Length) with Length >= _hookLimit; they grow as hooks are
    // registered (EnsureHookCapacity) instead of always spanning the whole 64K address space.
    private Func<ushort, byte>?[] _readHooks = [];

    // Each entry holds up to 4 write handlers inline — no closure allocation when chaining.
    private WriteHookChain[] _writeHookChains = [];

    // Highest hooked address + 1 (0 while no hook is registered). Addresses at or above it are plain
    // memory, so ReadData/WriteData skip the hook tables for them.
    private int _hookLimit;

    // SREG has a hook from the start, so the limit is never below the end of the I/O registers
    internal int HookLimit => _hookLimit;

    public MmioController(int memorySize)
    {
        Data = GC.AllocateArray<byte>(memorySize, pinned: true);
        fixed (byte* p = Data) DataPtr = p;
        DataView = new DataView(Data);
    }

    public void RegisterRead(ushort address, Func<ushort, byte> hook)
    {
        EnsureHookCapacity(address);
        _readHooks[address] = hook;
    }

    public void RegisterWrite(ushort address, Func<byte, byte, ushort, byte, bool> hook)
    {
        EnsureHookCapacity(address);
        ref var chain = ref _writeHookChains[address];
        switch (chain.Count)
        {
            case 0: chain.H0 = hook; break;
            case 1: chain.H1 = hook; break;
            case 2: chain.H2 = hook; break;
            case 3: chain.H3 = hook; break;
            default: throw new InvalidOperationException($"More than 4 write hooks registered for MMIO address 0x{address:X4}.");
        }
        chain.Count++;
    }

    /// <summary>
    /// Declares which bits of the I/O register at <paramref name="address"/> exist. The others read as zero
    /// and ignore writes, whoever handles the register: every write is masked before its hooks see it.
    /// The stored byte is masked at once.
    /// </summary>
    public void SetImplementedBits(ushort address, byte bits)
    {
        EnsureHookCapacity(address);
        _writeHookChains[address].Absent = (byte)~bits;
        UpdateReserved(address);
    }

    /// <summary>
    /// Declares the bits of the register at <paramref name="address"/> that the fuses take from it for now (a port pin
    /// that is the RESET or a clock pin): they read as zero and ignore writes as the bits it does not have do, on top
    /// of <see cref="SetImplementedBits"/>, whichever is called first. 0 gives them back.
    /// </summary>
    public void SetTakenBits(ushort address, byte bits)
    {
        EnsureHookCapacity(address);
        _writeHookChains[address].Taken = bits;
        UpdateReserved(address);
    }

    /// <summary>The bits of the register at <paramref name="address"/> that exist and are not taken.</summary>
    public byte ImplementedBits(ushort address) =>
        address < _writeHookChains.Length ? (byte)~_writeHookChains[address].Reserved : (byte)0xff;

    /// <summary>Raised with the address whose implemented or taken bits changed.</summary>
    public event Action<ushort>? ImplementedBitsChanged;

    private void UpdateReserved(ushort address)
    {
        ref var chain = ref _writeHookChains[address];
        chain.Reserved = (byte)(chain.Absent | chain.Taken);
        if (address < Data.Length) Data[address] &= (byte)~chain.Reserved;
        ImplementedBitsChanged?.Invoke(address);
    }

    // Raises _hookLimit to cover address, growing both tables first when it lies beyond them.
    private void EnsureHookCapacity(ushort address)
    {
        if (address < _hookLimit) return;
        if (address >= _readHooks.Length)
        {
            var size = Math.Max(0x100, (int)BitOperations.RoundUpToPowerOf2(address + 1u));
            Array.Resize(ref _writeHookChains, size);
            Array.Resize(ref _readHooks, size);
        }
        _hookLimit = address + 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte ReadData(ushort address)
    {
        if (address >= _hookLimit) return Data[address];
        var hook = _readHooks[address];
        return hook == null ? Data[address] : hook(address);
    }

    // For an address below HookLimit. Not what ReadData calls for one: nested there, it made every read slower.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal byte ReadHooked(ushort address)
    {
        var hook = _readHooks[address];
        return hook == null ? Data[address] : hook(address);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteData(ushort address, byte value, byte mask = 0xff)
    {
        if (address >= _hookLimit)
        {
            Data[address] = (byte)((Data[address] & ~mask) | (value & mask));
            return;
        }
        WriteHooked(address, value, mask);
    }

    // For an address below HookLimit
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal void WriteHooked(ushort address, byte value, byte mask)
    {
        ref var chain = ref _writeHookChains[address];
        // Bits the register does not have: neither the hooks nor the store below see them
        value = (byte)(value & ~chain.Reserved);
        // A hooked address beyond Data (external memory) has no old value; if no hook takes the write, the store below throws
        var data = Data;
        var oldValue = (uint)address < (uint)data.Length ? data[address] : (byte)0;

        if (chain.Count > 0)
        {
            // Run all registered handlers; the write is vetoed if any returns true.
            // The chain is looked up again after each call: a handler may register a hook,
            // which can replace the table.
            var vetoed = chain.H0!(value, oldValue, address, mask);
            chain = ref _writeHookChains[address];
            if (chain.Count > 1)
            {
                vetoed |= chain.H1!(value, oldValue, address, mask);
                chain = ref _writeHookChains[address];
                if (chain.Count > 2)
                {
                    vetoed |= chain.H2!(value, oldValue, address, mask);
                    chain = ref _writeHookChains[address];
                    if (chain.Count > 3)
                        vetoed |= chain.H3!(value, oldValue, address, mask);
                }
            }
            if (vetoed) return;
        }

        Data[address] = (byte)((oldValue & ~mask) | (value & mask));
    }
}

/// <summary>
/// Holds up to 4 write hooks for a single MMIO address without heap-allocating closures,
/// and the bits the register does not have.
/// </summary>
internal struct WriteHookChain
{
    public Func<byte, byte, ushort, byte, bool>? H0, H1, H2, H3;
    public int Count;
    // Kept here, beside the hooks, so a write loads it from a line it touches anyway: Absent | Taken
    public byte Reserved;
    // The bits the register does not have, and those the fuses take for now
    public byte Absent;
    public byte Taken;
}
