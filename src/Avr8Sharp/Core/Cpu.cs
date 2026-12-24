#nullable enable
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AVR8Sharp.Core.Memory;
using AVR8Sharp.Core.Peripherals;

namespace AVR8Sharp.Core;

public unsafe class Cpu
{
	#region Constants
	private const int RegisterSpace = 0x100;
	private const int MaxInterrupts = 256;
	#endregion

	#region Private Properties
	readonly AvrInterruptConfig?[] _pendingInterrupts = new AvrInterruptConfig?[MaxInterrupts];
	// Ring buffer; its length stays a power of two (64, then doubling) so indices wrap with a mask.
	private ClockEventEntry[] _clockEvents = new ClockEventEntry[64];
	private int _clockEventCount = 0;
	private int _clockHead = 0;
	internal readonly byte[] _ram;
	// Declared before _data and _flash to keep it out of the slot next to Cycles (fields of one size are
	// laid out in declaration order). The arm64 JIT merges loads of adjacent fields into an ldp, and an
	// ldp that covers the Cycles just stored by the run loop is not store-forwarded: about 7 host cycles
	// instead of 2 on an Apple M5, once per emulated instruction.
	private ulong _nextEventCycle = ulong.MaxValue;
	// Raw views of Mmio.Data and ProgramMemory. Both arrays are on the Pinned Object Heap (they never
	// move) and this object holds them, so the pointers stay valid for as long as the Cpu is reachable.
	// Handlers get the Cpu from a caller that still holds it, and the decoders and interrupt
	// entry use it again after each pointer access; the public getters that end on a pointer read
	// (Sp, InterruptsEnabled) call GC.KeepAlive(this) instead.
	// _data is not bounds-checked: index it only with values provably below RegisterSpace (register
	// numbers decoded from opcode bits, fixed I/O addresses). Anything the guest controls (SP, X/Y/Z,
	// absolute addresses) must go through _ram or ReadData/WriteData.
	internal readonly byte* _data;
	internal readonly ushort* _flash;
	internal readonly uint _flashWords;
	internal byte _sregArith;
	private short _nextInterrupt = -1;
	private short _maxInterrupt = 0;
    #endregion

	#region Public Properties
	public Action OnWatchdogReset { get; set; } = () => { };
	public event Action? OnPeripheralReset;
	public MmioController Mmio { get; }
	public ushort[] ProgramMemory { get; }
	public byte[] ProgBytes { get; }
	public bool Pc22Bits { get; }
	public ushort Sp {
		get { var sp = GetReg16(93); GC.KeepAlive(this); return sp; }
		private set => SetReg16(93, value);
	}
	/// <summary>
	/// Lowest data address the stack may occupy (a chip's RAMSTART). A PUSH/CALL that
	/// would write below it has overflowed the stack into the I/O/register space and
	/// throws <see cref="AvrStackOverflowException"/>. Default 0 disables the check (no
	/// address is below 0), so raw cores and unit tests that park SP low are unaffected;
	/// a board/simulation sets it to the chip's SRAM start to catch overflow.
	/// </summary>
	public int StackLowLimit { get; set; } = 0;
	/// <summary>
	/// The core variant this CPU models. Instructions the variant does not have throw
	/// <see cref="AvrUnsupportedInstructionException"/> instead of executing; instructions
	/// whose cost differs between variants are charged the modelled variant's cycles.
	/// Defaults to <see cref="AvrCore.Classic"/>, the ATmega328P / ATmega2560 / ATtiny core.
	/// </summary>
	public AvrCore Core { get; set; } = AvrCore.Classic;
	public byte Sreg
	{
		get
		{
			_ram[95] = (byte)((_ram[95] & 0xc0) | _sregArith);
			return _ram[95];
		}
	}
	public bool InterruptsEnabled { get { var sreg = _data[95]; GC.KeepAlive(this); return (sreg & 0x80) != 0; } }

	public uint Pc;
	public ulong Cycles;

	public List<AvrIoPort> GpioPorts { get; } = [];
	public Dictionary<uint, AvrIoPort> GpioByPort { get; } = [];
	#endregion

	public Cpu (ushort[] program, int sramBytes = 8192)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(sramBytes); // _data relies on a full register space
		Mmio = new MmioController (sramBytes + RegisterSpace);
		_ram = Mmio.Data;
		_data = Mmio.DataPtr;

		ProgramMemory = GC.AllocateArray<ushort>(program.Length, pinned: true);
		fixed (ushort* p = ProgramMemory) _flash = p;
		_flashWords = (uint)ProgramMemory.Length;
		ProgBytes = new byte[program.Length * 2];

		LoadProgram(program);

		Pc22Bits = (program.Length * 2) > 0x20000;

		RegisterSregHooks();
		Reset ();
	}

	public Cpu (byte[] program, int sramBytes = 8192)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(sramBytes); // _data relies on a full register space
		Mmio = new MmioController (sramBytes + RegisterSpace);
		_ram = Mmio.Data;
		_data = Mmio.DataPtr;

		ProgBytes = new byte[program.Length];
		ProgramMemory = GC.AllocateArray<ushort>(program.Length / 2, pinned: true);
		fixed (ushort* p = ProgramMemory) _flash = p;
		_flashWords = (uint)ProgramMemory.Length;

		LoadProgram(program);

		Pc22Bits = program.Length > 0x20000;

		RegisterSregHooks();
		Reset ();
	}

	private void RegisterSregHooks()
	{
		Mmio.RegisterRead(95, _ => {
			_ram[95] = (byte)((_ram[95] & 0xc0) | _sregArith);
			return _ram[95];
		});
		Mmio.RegisterWrite(95, (value, oldValue, _, mask) => {
			var masked = (byte)((oldValue & ~mask) | (value & mask));
			_sregArith = (byte)(masked & 0x3f);
			return false;
		});
	}
	
	public void Reset ()
	{
		// Reset the CPU
		Sp = (ushort)(Mmio.Data.Length - 1);
		Mmio.Data[95] = 0;
		_sregArith = 0;
		Pc = 0;
		for (var i = 0; i < _pendingInterrupts.Length; i++) {
			_pendingInterrupts[i] = null;
		}
		_nextInterrupt = -1;
		_clockHead = 0;
		_clockEventCount = 0;
		_nextEventCycle = ulong.MaxValue;
		Array.Clear(_clockEvents, 0, _clockEvents.Length);
		OnPeripheralReset?.Invoke();
	}
	
	public void LoadProgram (ushort[] program)
	{
		Array.Copy(program, ProgramMemory, program.Length);
		var spanBytes = MemoryMarshal.Cast<ushort, byte>(ProgramMemory.AsSpan());
		spanBytes.CopyTo(ProgBytes.AsSpan());
	}
	public void LoadProgram (byte[] program)
	{
		Buffer.BlockCopy(program, 0, ProgBytes, 0, program.Length);
		var spanUshorts = MemoryMarshal.Cast<byte, ushort>(ProgBytes.AsSpan());
		spanUshorts.CopyTo(ProgramMemory.AsSpan());
	}
	
	public void SetProgramByte (int address, byte value)
	{
		ProgBytes[address] = value;
		ProgramMemory[address / 2] = (ushort)(ProgBytes[address] | ProgBytes[address + 1] << 8);
	}
	
	public void SetProgramWord (int address, ushort value)
	{
		ProgramMemory[address] = value;
		ProgBytes[address * 2] = (byte)(value & 0xff);
		ProgBytes[address * 2 + 1] = (byte)(value >> 8);
	}
	
	// 16-bit little-endian access to the register file / SP without a bounds check: offset must be
	// a constant or a register-pair offset decoded from opcode bits, so offset + 1 < RegisterSpace.
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal ushort GetReg16 (int offset)
	{
		var value = Unsafe.ReadUnaligned<ushort>(_data + offset);
		return BitConverter.IsLittleEndian ? value : BinaryPrimitives.ReverseEndianness(value);
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal void SetReg16 (int offset, ushort value) =>
		Unsafe.WriteUnaligned(_data + offset, BitConverter.IsLittleEndian ? value : BinaryPrimitives.ReverseEndianness(value));

	// The opcode at Pc. Bounds-checked by hand so the pointer read is safe; out of flash it throws the
	// same IndexOutOfRangeException the array fetch did (TestKit reports it as "PC out of flash").
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal ushort FetchOpcode ()
	{
		var pc = Pc;
		if (pc >= _flashWords) throw new IndexOutOfRangeException();
		return _flash[pc];
	}

	public byte ReadData (ushort address)
	{
		return Mmio.ReadData(address);
	}
	
	public void WriteData (ushort address, byte value, byte mask = 0xff)
	{
		Mmio.WriteData(address, value, mask);
	}
	
	public void SetInterruptFlag (AvrInterruptConfig interrupt)
	{
		if (interrupt.InverseFlag) {
			Mmio.Data[interrupt.FlagRegister] &= (byte)~interrupt.FlagMask;
		}
		else {
			Mmio.Data[interrupt.FlagRegister] |= (byte)interrupt.FlagMask;
		}
		if ((Mmio.Data[interrupt.EnableRegister] & interrupt.EnableMask) != 0) {
			QueueInterrupt (interrupt);
		}
	}
	
	public void UpdateInterruptEnable (AvrInterruptConfig interrupt, byte registerValue)
	{
		if ((registerValue & interrupt.EnableMask) != 0) {
			var bitSet = (Mmio.Data[interrupt.FlagRegister] & interrupt.FlagMask) != 0;
			if (interrupt.InverseFlag ? !bitSet : bitSet) {
				QueueInterrupt (interrupt);
			}
		} else {
			ClearInterrupt (interrupt, false);
		}
	}
	
	public void QueueInterrupt (AvrInterruptConfig interrupt)
	{
		_pendingInterrupts[interrupt.Address] = interrupt;
		if (_nextInterrupt == -1 || _nextInterrupt > interrupt.Address) {
			_nextInterrupt = interrupt.Address;
		}
		if (interrupt.Address > _maxInterrupt) {
			_maxInterrupt = interrupt.Address;
		}
	}
	
	public void ClearInterrupt (AvrInterruptConfig interrupt, bool clearFlag = true)
	{
		if (clearFlag) {
			Mmio.Data[interrupt.FlagRegister] &= (byte)~interrupt.FlagMask;
		}
		if (_pendingInterrupts[interrupt.Address] == null) {
			return;
		}
		_pendingInterrupts[interrupt.Address] = null;
		if (_nextInterrupt != interrupt.Address) return;
		_nextInterrupt = -1;
		for (var i = interrupt.Address + 1; i <= _maxInterrupt; i++) {
			if (_pendingInterrupts[i] == null) continue;
			_nextInterrupt = (short)i;
			break;
		}
	}
	
	public void ClearInterruptByFlag (AvrInterruptConfig interrupt, byte registerValue)
	{
		if ((registerValue & interrupt.FlagMask) == 0) return;
		Mmio.Data[interrupt.FlagRegister] &= (byte)~interrupt.FlagMask;
		ClearInterrupt (interrupt);
	}
	
	public Action AddClockEvent(Action callback, int cycles)
	{
		var targetCycles = Cycles + (ulong)Math.Max(1, cycles);

		if (_clockEventCount == _clockEvents.Length)
		{
			// Compact circular buffer into a fresh linear array before growing
			var newArray = new ClockEventEntry[_clockEvents.Length * 2];
			for (int k = 0; k < _clockEventCount; k++)
				newArray[k] = _clockEvents[(_clockHead + k) & (_clockEvents.Length - 1)];
			_clockEvents = newArray;
			_clockHead = 0;
		}

		// Insertion sort: walk backward from tail toward head, shifting elements
		// toward the tail until we find the right slot for targetCycles.
		var i = _clockEventCount - 1;
		while (i >= 0)
		{
			var physIdx = (_clockHead + i) & (_clockEvents.Length - 1);
			if (_clockEvents[physIdx].Cycles <= targetCycles) break;
			_clockEvents[(_clockHead + i + 1) & (_clockEvents.Length - 1)] = _clockEvents[physIdx];
			i--;
		}

		_clockEvents[(_clockHead + i + 1) & (_clockEvents.Length - 1)] = new ClockEventEntry { Callback = callback, Cycles = targetCycles };
		_clockEventCount++;

		_nextEventCycle = _clockEvents[_clockHead].Cycles;
		return callback;
	}
	
	public void UpdateClockEvent(Action callback, int cycles)
	{
		ClearClockEvent(callback);
		AddClockEvent(callback, cycles);
	}
	
	public bool ClearClockEvent(Action callback)
	{
		for (var li = 0; li < _clockEventCount; li++)
		{
			var physIdx = (_clockHead + li) & (_clockEvents.Length - 1);
			if (_clockEvents[physIdx].Callback != callback) continue;

			// Shift elements after li one logical step toward head to fill the gap
			for (var lj = li; lj < _clockEventCount - 1; lj++)
			{
				var src = (_clockHead + lj + 1) & (_clockEvents.Length - 1);
				var dst = (_clockHead + lj) & (_clockEvents.Length - 1);
				_clockEvents[dst] = _clockEvents[src];
			}

			_clockEventCount--;
			_clockEvents[(_clockHead + _clockEventCount) & (_clockEvents.Length - 1)] = default;

			_nextEventCycle = _clockEventCount > 0 ? _clockEvents[_clockHead].Cycles : ulong.MaxValue;
			return true;
		}
		return false;
	}
	
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Tick()
	{
		if (Cycles >= _nextEventCycle)
		{
			ProcessClockEvents();
		}

		if (_nextInterrupt < 0 || !InterruptsEnabled) return;
    
		var interrupt = _pendingInterrupts[_nextInterrupt];
		if (interrupt == null) return;
    
		AvrInterrupt.DoAvrInterrupt(this, interrupt.Address);
		if (!interrupt.Constant) {
			ClearInterrupt(interrupt);
		}
	}
	
	private void ProcessClockEvents()
	{
		while (_clockEventCount > 0 && _clockEvents[_clockHead].Cycles <= Cycles)
		{
			var callback = _clockEvents[_clockHead].Callback;
			_clockEvents[_clockHead] = default;
			_clockHead = (_clockHead + 1) & (_clockEvents.Length - 1);
			_clockEventCount--;
			callback();
		}

		_nextEventCycle = _clockEventCount > 0 ? _clockEvents[_clockHead].Cycles : ulong.MaxValue;
	}
}

public class AvrInterruptConfig (byte address, ushort enableRegister, int enableMask, ushort flagRegister, int flagMask, bool constant = false, bool inverseFlag = false)
{
	public readonly byte Address = address;
	public readonly ushort EnableRegister = enableRegister;
	public readonly int EnableMask = enableMask;
	public readonly ushort FlagRegister = flagRegister;
	public readonly int FlagMask = flagMask;
	public readonly bool InverseFlag = inverseFlag;
	public bool Constant = constant;
}

public struct ClockEventEntry
{
	public Action Callback;
	public ulong Cycles;
}
