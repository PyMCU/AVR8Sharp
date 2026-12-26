#nullable enable
using System.Runtime.CompilerServices;
using AVR8Sharp.Core.Peripherals;

namespace AVR8Sharp.Core;

public partial class Cpu
{
	// Set while an LPM/ELPM must go through _selfProgramming: a fuse or signature read is armed, or the RWW section is busy.
	internal bool _lpmRedirect;
	internal SelfProgrammingPeripheral? _selfProgramming;
	// Added to every interrupt vector address: the boot section start while IVSEL is set, else 0.
	internal uint _vectorBase;
	// The clock and watchdog mounted on this CPU, which the CKDIV8 and WDTON fuses of _selfProgramming drive.
	internal ClockPeripheral? _clock;
	internal WatchdogPeripheral? _watchdog;

	// The external memory interface mounted on this CPU: with it enabled the stack may lie beyond the data array
	internal ExternalMemoryPeripheral? _externalMemory;

	/// <summary>
	/// Pushes <paramref name="bytes"/> bytes of <paramref name="value"/>, low byte first, from a stack pointer
	/// that lies beyond the data array: into the external memory when its interface is enabled, which charges
	/// each byte its extra cycles ("if the Stack is placed in external SRAM, interrupts, subroutine calls and
	/// returns take three clock cycles extra because the three-byte program counter is pushed and popped").
	/// Without it the write fails as it did when the array refused it.
	/// </summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	internal void PushBeyondData (int sp, uint value, int bytes)
	{
		// The same exception the data array gave, with what happened in it
		if (_externalMemory is not { Enabled: true }) {
			throw new IndexOutOfRangeException (
				$"The stack pointer 0x{sp:X4} is beyond the end of RAM (0x{_ram.Length - 1:X4}) and no external " +
				$"memory is enabled (PC=0x{Pc:X4} word). The program set the stack pointer wrongly.");
		}
		for (var i = 0; i < bytes; i++, value >>= 8) {
			var address = sp - i;
			if (address < _ram.Length) _ram[address] = (byte)value;
			else Mmio.WriteData ((ushort)address, (byte)value);
		}
	}

	/// <summary>
	/// The counterpart of <see cref="PushBeyondData"/>: reads <paramref name="bytes"/> bytes whose last one is at
	/// <paramref name="top"/>, the byte at the lowest address being the most significant. With no external
	/// memory enabled the stack has run past the end of RAM, which is what the exception says.
	/// </summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	internal uint PopBeyondData (int top, int bytes, string? mnemonic = null)
	{
		if (_externalMemory is not { Enabled: true }) {
			throw mnemonic == null
				? new AvrStackUnderflowException (Pc, top - bytes)
				: new AvrStackUnderflowException (Pc, top - bytes, mnemonic);
		}
		var value = 0u;
		for (var address = top - bytes + 1; address <= top; address++) {
			value = value << 8 | (address < _ram.Length ? _ram[address] : Mmio.ReadData ((ushort)address));
		}
		return value;
	}

	/// <summary>The self-programming unit attached to this CPU, or null when SPM runs as a NOP.</summary>
	public SelfProgrammingPeripheral? SelfProgramming => _selfProgramming;

	// The byte LPM/ELPM loads: flash, or the configuration memory right after SIGRD/BLBSET.
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal byte LoadProgramByte (uint address) =>
		_lpmRedirect ? _selfProgramming!.ReadProgramByte (address) : ReadProgramByte (address);
}
