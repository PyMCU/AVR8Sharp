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

	/// <summary>The self-programming unit attached to this CPU, or null when SPM runs as a NOP.</summary>
	public SelfProgrammingPeripheral? SelfProgramming => _selfProgramming;

	// The byte LPM/ELPM loads: flash, or the configuration memory right after SIGRD/BLBSET.
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal byte LoadProgramByte (uint address) =>
		_lpmRedirect ? _selfProgramming!.ReadProgramByte (address) : ReadProgramByte (address);
}
