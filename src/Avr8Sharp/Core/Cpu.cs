#nullable enable
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AVR8Sharp.Core.Memory;
using AVR8Sharp.Core.Peripherals;

namespace AVR8Sharp.Core;

public unsafe partial class Cpu
{
	#region Constants
	private const int RegisterSpace = 0x100;
	private const int MaxInterrupts = 256;
	#endregion

	#region Private Properties
	readonly InterruptConfig?[] _pendingInterrupts = new InterruptConfig?[MaxInterrupts];
	// Ring buffer; its length stays a power of two (64, then doubling) so indices wrap with a mask.
	private ClockEventEntry[] _clockEvents = new ClockEventEntry[64];
	private int _clockEventCount = 0;
	private int _clockHead = 0;
	// Never reused, so a handle to an occurrence that ran, was cancelled or was dropped stays dead
	private ulong _lastClockEventId;
	internal readonly byte[] _ram;
	// Declared before _data and _flash to keep it out of the slot next to Cycles (fields of one size are
	// laid out in declaration order). The arm64 JIT merges loads of adjacent fields into an ldp, and an
	// ldp that covers the Cycles just stored by the run loop is not store-forwarded: about 7 host cycles
	// instead of 2 on an Apple M5, once per emulated instruction.
	internal ulong _nextEventCycle = ulong.MaxValue;
	// See SleepLimit
	internal ulong _sleepLimit;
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
	internal short _nextInterrupt = -1;
	private short _maxInterrupt = 0;
	// Set by SEI/RETI/anything that raises I: the next Tick must not dispatch an interrupt
	// (the instruction after it always runs first). It is paired with _nextEventCycle = 0
	// so the next Tick takes the existing slow path and consumes it; the hot path pays nothing.
	private bool _interruptHold;
	private bool _sleeping;
	// The cycle at which the wake-up in progress ends (the oscillator has started), 0 while fast asleep
	private ulong _wakeAt;
	// The sleep in progress began with BODS active: the brown-out detector is off, and the wake-up lasts longer
	private bool _bodOffInSleep;
    #endregion

	#region Public Properties
	public Action OnWatchdogReset { get; set; } = () => { };
	/// <summary>
	/// Raised by <see cref="Reset"/> for every peripheral to return to its reset state. With a reset time-out
	/// (<see cref="ResetDelayCycles"/>) it is raised twice for one reset, when the reset is asserted and again when
	/// it is released, so that every time base starts at the release: a handler has to give the same state both
	/// times. <see cref="InReset"/> does not tell the two calls apart: the hold begins after the first and is
	/// over at the second.
	/// </summary>
	public event Action? OnPeripheralReset;
	/// <summary>
	/// Raised when this CPU dispatches an interrupt. Arguments: vector address, PC that was
	/// pushed. Instance-level replacement for the process-global <c>Interrupt.OnInterruptDispatch</c>.
	/// </summary>
	public event Action<int, uint>? OnInterruptDispatch;
	/// <summary>
	/// Raised when this CPU executes a BREAK instruction (0x9598). The argument is the word
	/// address of the BREAK. Instance-level replacement for <c>Interrupt.OnBreakpoint</c>.
	/// </summary>
	public event Action<uint>? OnBreakpoint;
	/// <summary>
	/// Raised when this CPU goes to sleep: a SLEEP instruction (0x9588) executed with the sleep enable
	/// bit set. The argument is the value of the sleep mode bits (SM2:SM1:SM0 of SMCR on the megas).
	/// Instance-level replacement for <c>Interrupt.OnSleep</c>.
	/// </summary>
	public event Action<byte>? OnSleep;
	/// <summary>Where this chip keeps SE and the sleep mode bits. Boards for the ATtinies set it.</summary>
	public SleepConfig SleepConfig {
		get => _sleepConfig;
		set {
			// SLEEP reads the register through the unchecked pointer: it must lie inside the data array
			ArgumentNullException.ThrowIfNull (value);
			ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual (value.Register, Mmio.Data.Length, nameof (value));
			_sleepConfig = value;
		}
	}
	private SleepConfig _sleepConfig = SleepConfig.Smcr;
	// The cycle up to which an instruction that is still executing halts the CPU (SPM in a page operation),
	// 0 when none does. No interrupt is served meanwhile.
	internal ulong _haltedUntil;

	/// <summary>
	/// For an instruction that halts the CPU: true while the halt lasts, having put the program counter back
	/// on the instruction, so that it runs again, and passed the time as a sleep does; false once it is over.
	/// </summary>
	internal bool StayHalted ()
	{
		if (Cycles >= _haltedUntil) {
			_haltedUntil = 0;
			return false;
		}
		Pc--;
		var until = Math.Min (Math.Min (_nextEventCycle, _sleepLimit), _haltedUntil);
		if (until > Cycles + 1) Cycles = until - 1;
		return true;
	}

	/// <summary>
	/// A sleep and a halt last as long as the CPU stays on the SLEEP or SPM that began them. A host that
	/// moves the program counter, or loads another program, takes it off that instruction: the sleep or
	/// the halt ends there, where it would otherwise never end. Looked at when a run begins and when an
	/// interrupt is to be served, not on every instruction.
	/// </summary>
	[MethodImpl (MethodImplOptions.NoInlining)]
	internal void LeaveStopIfMoved ()
	{
		var opcode = Pc < _flashWords ? _flash[Pc] : (ushort)0;
		if (_sleeping && opcode != 0x9588) {
			_sleeping = false;
			_wakeAt = 0;
			StartClocksAfterSleep ();
		}
		// SPM and SPM Z+
		if (_haltedUntil != 0 && (opcode & 0xffef) != 0x95e8) {
			_haltedUntil = 0;
			_selfProgramming?.EndHalt ();
		}
	}

	// The cycle the clock event being served was due on, ulong.MaxValue outside of one
	private ulong _eventCycle = ulong.MaxValue;

	/// <summary>
	/// The cycle from whose start what is happening now is in effect. In the callback of a clock event, and
	/// in what it calls (a pin listener, a flag notification), that is the cycle the event was due on: the
	/// cycle counter may be past it by up to an instruction, because events are served between instructions
	/// (and, inside a load, a store, SBI or CBI, before the register access of its second cycle). In a
	/// register write made by an instruction, and in what its hooks call, it is the cycle after the one the
	/// instruction writes in: a write lands at the end of its cycle, which is the start of the next.
	/// Anywhere else it is <see cref="Cycles"/>. A host that measures or forwards pin edges dates them
	/// with this.
	/// </summary>
	public ulong EventCycle => _eventCycle != ulong.MaxValue ? _eventCycle : _instructionWrite ? Cycles + 1 : Cycles;

	/// <summary>The cycle of the clock event being served, <see cref="ulong.MaxValue"/> outside one.</summary>
	internal ulong ServedEventCycle => _eventCycle;

	/// <summary>True in the hooks of a register write made by an instruction, false in those of a write by the host or by a clock event.</summary>
	internal bool InInstructionWrite => _instructionWrite;

	// A bool of its own and not a date in _eventCycle: two byte stores around every register write of an instruction
	private bool _instructionWrite;

	/// <summary>
	/// True from a SLEEP instruction until the CPU runs again: an enabled interrupt starts the wake-up,
	/// which lasts the start-up time of the mode, and a reset ends the sleep at once.
	/// </summary>
	public bool IsSleeping => _sleeping;
	/// <summary>
	/// How far a sleeping CPU may pass time in one step. A run loop that knows where it stops sets this
	/// to that cycle before it runs, so that a sleep is passed without running past the target;
	/// <see cref="ulong.MaxValue"/> lets a sleep pass to the next clock event whatever the distance,
	/// for loops that count instructions and have no target. At 0, the default, a sleeping CPU advances
	/// one cycle per executed instruction, which is safe for any loop. Setting it is also how a loop says
	/// that a run begins: a sleep ends there if the host has moved the program counter off its SLEEP.
	/// </summary>
	public ulong SleepLimit
	{
		get => _sleepLimit;
		set {
			_sleepLimit = value;
			// A loop sets 0 when its run is over: a hold the run did not finish waits for the next one
			if (_resetHoldUntil != 0) {
				if (value != 0) PassResetHold ();
			} else if (_sleeping || _haltedUntil != 0) LeaveStopIfMoved ();
		}
	}

	/// <summary>
	/// CPU cycles a reset holds the chip after it is released, before the first instruction: "the device issues an
	/// internal reset with a time-out delay (tTOUT) after the device reset is released by all other reset sources",
	/// and "The start-up sequence for the clock includes both the time-out delay and the start-up time when the device
	/// starts up from reset" (System Clock and Clock Options). <see cref="SelfProgrammingPeripheral"/> sets it from
	/// the clock fuses. Default 0: a reset restarts the CPU at once. The power-on at construction has no hold.
	/// </summary>
	public int ResetDelayCycles { get; set; }

	// The cycle at which the reset in progress is released, 0 when none is held
	private ulong _resetHoldUntil;

	/// <summary>
	/// True while a reset holds the chip (see <see cref="ResetDelayCycles"/>): no instruction runs and no peripheral
	/// counts. A loop that sets <see cref="SleepLimit"/> to the end of its slice passes the hold up to there and no
	/// further, as it passes a sleep; with the limit at 0 or <see cref="ulong.MaxValue"/> the whole hold passes in
	/// <see cref="Reset"/>, and <see cref="Cycles"/> jumps by it.
	/// </summary>
	public bool InReset => _resetHoldUntil != 0;

	/// <summary>True while the reset sequence runs a second time, at the release of a held reset.</summary>
	internal bool ReleasingReset { get; private set; }

	// Passes the hold up to the limit of the run, and releases the reset at its end
	internal void PassResetHold ()
	{
		var until = _sleepLimit is 0 or ulong.MaxValue ? _resetHoldUntil : Math.Min (_resetHoldUntil, _sleepLimit);
		if (until > Cycles) Cycles = until;
		if (Cycles < _resetHoldUntil) return;
		_resetHoldUntil = 0;
		// The state went to its reset values when the reset was asserted; the time bases (the prescalers, the watchdog,
		// the clock events) start now, so the reset sequence runs again. The peripherals' handlers are idempotent,
		// and the watchdog does not add the reset cause a second time.
		_eventCycle = ulong.MaxValue;
		ReleasingReset = true;
		try { ResetState (); }
		finally { ReleasingReset = false; }
	}
	/// <summary>The mode of the current sleep, or of the last one.</summary>
	public SleepMode SleepMode { get; private set; }
	/// <summary>
	/// Cycles of the clock source (CK) the oscillator takes to start when the chip wakes from power-down or
	/// power-save: the start-up time its clock fuses select (16,384 for the crystal of an Arduino Uno or Mega, 6 for
	/// the internal RC oscillator of an ATtiny85). Default 0. The CPU waits that many CPU cycles while CLKPR divides
	/// by 1; with a clock peripheral mounted and CLKPR dividing by n it waits a 1/n of them, rounded up, since "An
	/// internal ripple counter monitors the oscillator output clock" and the prescaler divides the CPU clock.
	/// </summary>
	public int OscillatorStartUpCycles { get; set; }
	public MmioController Mmio { get; }
	public ushort[] ProgramMemory { get; }
	// A byte view of ProgramMemory, the only copy of flash; byte 2n is the low byte of word n on a little-endian host.
	public Span<byte> ProgBytes => MemoryMarshal.AsBytes(ProgramMemory.AsSpan());
	public bool Pc22Bits { get; }
	public ushort Sp {
		get { var sp = GetReg16(93); GC.KeepAlive(this); return sp; }
		private set => SetReg16(93, value);
	}
	/// <summary>
	/// Lowest data address the stack may occupy (a chip's RAMSTART). A PUSH/CALL that
	/// would write below it has overflowed the stack into the I/O/register space and
	/// throws <see cref="AvrStackOverflowException"/>. With the default, 0, no address is
	/// below the limit, so raw cores and unit tests that park SP low are unaffected (a call
	/// or an interrupt entry whose return address would not fit above address 0 still
	/// throws); a board/simulation sets it to the chip's SRAM start to catch overflow.
	/// </summary>
	public int StackLowLimit { get; set; } = 0;

	private int _ramStart = -1;
	// The address the data array places the SRAM at: RegisterSpace, or the first SRAM address given to the constructor
	private readonly int _sramBase = RegisterSpace;
	/// <summary>
	/// The chip's first SRAM address, i.e. the end of the register/I/O space that
	/// <see cref="Reset"/> returns to reset values. When not set it is 0x200 for cores
	/// with a 22-bit PC (ATmega2560/2561) and 0x100 otherwise, never above the data size.
	/// Independent of <see cref="StackLowLimit"/>. Boards set it explicitly (ATtiny: 0x60).
	/// Setting it before the CPU has run also moves the reset stack pointer to <see cref="RamEnd"/>.
	/// </summary>
	public int RamStart {
		get => Math.Min (_ramStart >= 0 ? _ramStart : (Pc22Bits ? 0x200 : RegisterSpace), Mmio.Data.Length);
		set {
			_ramStart = value;
			// A board sets this after the constructor has reset the CPU with the default layout
			if (Cycles == 0) Sp = (ushort)RamEnd;
		}
	}

	/// <summary>
	/// The chip's last SRAM address (RAMEND), where the stack pointer points after a reset. Built with its first SRAM
	/// address, the data space ends here: 0x9F for the 64 bytes of an ATtiny13. Built without it, the data space is
	/// sized for SRAM that starts at 0x100, and a chip whose SRAM starts lower ends that much lower than the array.
	/// </summary>
	public int RamEnd => Mmio.Data.Length - 1 - Math.Max (0, _sramBase - RamStart);
	/// <summary>
	/// The core variant this CPU models. Instructions the variant does not have throw
	/// <see cref="AvrUnsupportedInstructionException"/> instead of executing. Every instruction
	/// is charged the cycles of the classic core: the XMEGA timings are not modelled.
	/// Defaults to <see cref="AvrCore.Classic"/>, the ATmega328P / ATmega2560 / ATtiny core.
	/// </summary>
	public AvrCore Core { get; set; } = AvrCore.Classic;

	/// <summary>
	/// Whether the core has the hardware multiplier (AVRe+ in the instruction set manual): true for the ATmegas,
	/// which is the default. On a core without it (AVRe: the ATtiny13, ATtiny25/45/85 and ATtiny24/44/84) the manual
	/// lists MUL, MULS, MULSU, FMUL, FMULS and FMULSU as not available and says no more; measured on the chips,
	/// "on ATtinys, these opcodes are simply no-ops" (B. Nebel, experiments with a debugWIRE debugger, 2021), so the
	/// emulator executes them as NOP there. The same experiments found that the two-word JMP and CALL, which the
	/// manual also denies those chips, do work on them, as they do here.
	/// </summary>
	public bool HasMultiplier { get; set; } = true;

	private int _stackPointerBits = 16;
	/// <summary>
	/// The width of the chip's stack pointer. "The AVR Stack Pointer is implemented as two 8-bit registers in the I/O
	/// space. The number of bits actually used is implementation dependent" (datasheet, Stack Pointer): the register
	/// summaries of the ATtiny25/45/85 and ATtiny24/44/84 show SP9 and SP8 in SPH and nothing above, and the ATtiny13
	/// has no SPH. A bit the chip does not have reads as zero whatever is written to it. Default 16: the ATmega2560
	/// has them all, and the summary of the ATmega328P (SP10 the highest) contradicts its own RAMEND of 0x08FF.
	/// </summary>
	public int StackPointerBits {
		get => _stackPointerBits;
		set {
			if (value is < 8 or > 16) throw new ArgumentOutOfRangeException (nameof (value));
			// Only a write to SPH needs looking at, and only once a chip has fewer bits than the register
			if (_stackPointerBits == 16 && value < 16) {
				Mmio.RegisterWrite (94, (written, oldValue, address, mask) => {
					Mmio.Data[address] = (byte)(((oldValue & ~mask) | (written & mask)) & (0xff >> (16 - _stackPointerBits)));
					return true;
				});
			}
			_stackPointerBits = value;
			Mmio.Data[94] &= (byte)(0xff >> (16 - value));
		}
	}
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

	public List<GpioPort> GpioPorts { get; } = [];
	public Dictionary<uint, GpioPort> GpioByPort { get; } = [];
	#endregion

	/// <param name="program">The flash, one word per element.</param>
	/// <param name="sramBytes">The internal SRAM in bytes.</param>
	/// <param name="ramStart">
	/// The first SRAM address, as <see cref="RamStart"/>. Given, the data space ends at the last SRAM byte, so an
	/// access beyond it stops the run as one beyond the array does; at least 0x60, the end of the 64 I/O registers,
	/// which the core reads without a bounds check. Left out, the SRAM is placed at 0x100 (0x200 on the ATmega2560's
	/// array, which also starts there).
	/// </param>
	public Cpu (ushort[] program, int sramBytes = 8192, int ramStart = -1)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(sramBytes); // _data relies on a full register space
		if (ramStart >= 0) ArgumentOutOfRangeException.ThrowIfLessThan(ramStart, 0x60);
		_sramBase = ramStart >= 0 ? ramStart : RegisterSpace;
		_ramStart = ramStart;
		Mmio = new MmioController (sramBytes + _sramBase);
		_ram = Mmio.Data;
		_data = Mmio.DataPtr;
		_stackLimit = _ram.Length;

		ProgramMemory = GC.AllocateArray<ushort>(program.Length, pinned: true);
		fixed (ushort* p = ProgramMemory) _flash = p;
		_flashWords = (uint)ProgramMemory.Length;

		LoadProgram(program);

		Pc22Bits = (program.Length * 2) > 0x20000;

		RegisterSregHooks();
		Reset ();
	}

	/// <inheritdoc cref="Cpu(ushort[], int, int)"/>
	public Cpu (byte[] program, int sramBytes = 8192, int ramStart = -1)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(sramBytes); // _data relies on a full register space
		if (ramStart >= 0) ArgumentOutOfRangeException.ThrowIfLessThan(ramStart, 0x60);
		_sramBase = ramStart >= 0 ? ramStart : RegisterSpace;
		_ramStart = ramStart;
		Mmio = new MmioController (sramBytes + _sramBase);
		_ram = Mmio.Data;
		_data = Mmio.DataPtr;
		_stackLimit = _ram.Length;

		ProgramMemory = GC.AllocateArray<ushort>((program.Length + 1) / 2, pinned: true);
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
	
	#region Instance hooks
	// Instance handlers run first, then the obsolete process-global ones.
	#pragma warning disable CS0618
	internal void RaiseInterruptDispatch (int address, uint pc)
	{
		OnInterruptDispatch?.Invoke (address, pc);
		Interrupt.OnInterruptDispatch?.Invoke (address, pc);
	}

	internal void RaiseBreakpoint ()
	{
		OnBreakpoint?.Invoke (Pc);
		Interrupt.OnBreakpoint?.Invoke (Pc);
	}

	#pragma warning restore CS0618
	#endregion

	/// <summary>
	/// The SLEEP instruction. With SE set the CPU stops here: the program counter stays on the SLEEP,
	/// so every decoder and run loop runs it again as the next instruction, and each run passes the
	/// time to the next clock event instead of executing code. A request that may wake the CPU starts
	/// the wake-up in <see cref="Tick"/>; the SLEEP that runs once the oscillator has started ends it.
	/// </summary>
	internal void Sleep ()
	{
		if (_sleeping && _wakeAt != 0 && Cycles >= _wakeAt) {
			// "The MCU is then halted for four cycles in addition to the start-up time": this cycle and three
			// more, with the clocks back. Tick then serves the interrupt, if its request is still there.
			_sleeping = false;
			_wakeAt = 0;
			StartClocksAfterSleep ();
			Cycles += 3;
			return;
		}
		if (!_sleeping) {
			var config = SleepConfig;
			var register = _data[config.Register];
			if ((register & config.EnableMask) == 0) return;
			var modeBits = (byte)((register >> config.ModeShift) & (config.Modes.Length - 1));
			// A reserved value: the datasheets do not say what it selects, idle stops the least
			SleepMode = config.Modes[modeBits] ?? SleepMode.Idle;
			// "A sleep instruction must be executed while BODS is active in order to turn off the BOD for the actual sleep mode"
			_bodOffInSleep = _selfProgramming?.BodOffInSleep (SleepMode) == true;
			_sleeping = true;
			_wakeAt = 0;
			StopClocksForSleep ();
			OnSleep?.Invoke (modeBits);
			#pragma warning disable CS0618 // the obsolete process-global hook still fires, as before
			Interrupt.OnSleep?.Invoke (modeBits);
			#pragma warning restore CS0618
			// The SLEEP that enters the sleep takes its own cycle and no more, so that a loop which looks at
			// the CPU between instructions sees it asleep at once; the ones after it pass the time
			Pc--;
			return;
		}
		// The decoder adds one to Pc after this handler, which puts it back on the SLEEP
		Pc--;
		// A request that may wake the CPU starts the wake-up in the Tick that follows
		if (_wakeAt == 0 && WakeRequested ()) return;
		// Pass the time to the next clock event, the end of the run or the end of the start-up time
		var until = Math.Min (_nextEventCycle, _sleepLimit);
		if (_wakeAt != 0) until = Math.Min (until, _wakeAt);
		if (until != ulong.MaxValue && until > Cycles + 1) Cycles = until - 1;
	}

	// A source whose wake-up starts before its flag is set (the asynchronous Timer/Counter2): the oscillator starts on
	// the event's cycle, if the interrupts are enabled; the request is served once it is there
	internal void StartWakeUp ()
	{
		if (_sleeping && _wakeAt == 0 && (_data[95] & 0x80) != 0) _wakeAt = EventCycle + StartUpCycles ();
	}

	// "If an enabled interrupt occurs while the MCU is in a sleep mode, the MCU wakes up" (Sleep Modes).
	// With I clear nothing is served, so nothing wakes it. SPM and EEPROM ready wake it from idle and
	// ADC noise reduction only, the USI counter overflow from idle only (the table of wake-up sources);
	// the other sources that a mode does not allow stand on a stopped clock and raise no request at all.
	private bool WakeRequested ()
	{
		if (_nextInterrupt < 0 || (_data[95] & 0x80) == 0) return false;
		var mode = SleepMode;
		var deep = mode is not (SleepMode.Idle or SleepMode.AdcNoiseReduction);
		for (var i = (int)_nextInterrupt; i <= _maxInterrupt; i++) {
			var pending = _pendingInterrupts[i];
			if (pending == null) continue;
			if (pending.WakesFromIdleOnly ? mode == SleepMode.Idle : !(deep && pending.WakesFromIdleAndAdcOnly)) return true;
		}
		return false;
	}

	// The time the oscillator takes before the clocks are back, none where it never stopped: CK of the clock source
	// ("From Standby mode, the device wakes up in six clock cycles"), counted in CPU cycles through the CLKPR
	// division in force, which a sleep leaves as it is
	private ulong StartUpCycles ()
	{
		var ck = SleepMode switch {
			SleepMode.PowerDown or SleepMode.PowerSave => (ulong)OscillatorStartUpCycles,
			SleepMode.Standby or SleepMode.ExtendedStandby => 6UL,
			_ => 0UL,
		};
		var divider = (ulong)Math.Max (1, _clock?.Prescaler ?? 1);
		var cycles = (ck + divider - 1) / divider;
		return _bodOffInSleep ? _selfProgramming!.BodOffWakeUp (cycles) : cycles;
	}

	/// <summary>
	/// Makes the next <see cref="Tick"/> skip interrupt dispatch, so the instruction after
	/// SEI / RETI / a write that sets I always runs before a pending interrupt is served.
	/// </summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal void HoldInterrupts ()
	{
		_interruptHold = true;
		_nextEventCycle = 0;
	}

	/// <summary>
	/// Data write issued by an instruction. Identical to <see cref="WriteData"/> except that a
	/// write to SREG (0x5F) that sets I from 0 holds interrupts for one instruction.
	/// </summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal void WriteDataSreg (ushort address, byte value)
	{
		if (address != 95) {
			// In effect from the end of this cycle: see EventCycle
			_instructionWrite = true;
			Mmio.WriteData (address, value);
			_instructionWrite = false;
			return;
		}
		var wasEnabled = (_ram[95] & 0x80) != 0;
		Mmio.WriteData (address, value);
		if (!wasEnabled && (value & 0x80) != 0) HoldInterrupts ();
	}

	/// <summary>The write of SBI and CBI, made in their second cycle, which the handler has counted.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal void WriteBit (ushort address, byte value, byte mask)
	{
		if (EventsCutBeforeAccess ()) return;
		_instructionWrite = true;
		Mmio.WriteData (address, value, mask);
		_instructionWrite = false;
	}

	/// <summary>
	/// The read of a load (LD, LDD, LDS), made in the second cycle of the instruction, which the handler has
	/// counted: "The internal data SRAM access is performed in two clkCPU cycles" (Data Memory Access Times).
	/// Below the highest hooked address, the clock events due by that cycle come first.
	/// </summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal byte LoadData (ushort address)
	{
		var mmio = Mmio;
		if (address >= mmio.HookLimit) return mmio.Data[address];
		if (Cycles >= _nextEventCycle) return LoadAfterEvents (address);
		return mmio.ReadHooked (address);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private byte LoadAfterEvents (ushort address)
	{
		var cut = ServeEventsBeforeAccess ();
		// Cut short: the register the load names keeps its value
		if (cut >= 0) return _data[(cut & 0x1f0) >> 4];
		return Mmio.ReadData (address);
	}

	/// <summary>The write of a store (ST, STD, STS), made in the second cycle like the read of <see cref="LoadData"/>.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal void StoreData (ushort address, byte value)
	{
		var mmio = Mmio;
		if (address >= mmio.HookLimit) {
			mmio.Data[address] = value;
			return;
		}
		if (EventsCutBeforeAccess ()) return;
		if (address != 95) {
			_instructionWrite = true;
			mmio.WriteHooked (address, value, 0xff);
			_instructionWrite = false;
			return;
		}
		StoreSreg (value);
	}

	// A store to SREG, which compilers write with OUT: see WriteDataSreg
	[MethodImpl(MethodImplOptions.NoInlining)]
	private void StoreSreg (byte value) => WriteDataSreg (95, value);

	/// <summary>
	/// For a register access in the second cycle of an instruction, which the handler has counted: serves the
	/// clock events due by that cycle, and says whether one of them cut the instruction short, which then does
	/// not make its access.
	/// </summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal bool EventsCutBeforeAccess () => Cycles >= _nextEventCycle && ServeEventsBeforeAccess () >= 0;

	// Counts the resets, for ServeEventsBeforeAccess to see one
	private uint _resets;

	/// <summary>
	/// True in a clock event that is served inside a load, a store, SBI or CBI, before its register access: the
	/// instruction at the program counter makes that access in the cycle the counter is on.
	/// </summary>
	internal bool ServingBeforeAccess { get; private set; }

	// For the external memory: its bus cycle follows figures of its own, not the landing of a register write, and
	// its write hook dates what it does by the cycle counter, which it moves along the figure
	internal void DateByCycleCounter () => _instructionWrite = false;

	// Clock events are served between instructions, with one exception, which is here: an event due by the second
	// cycle of an instruction comes before the register access the instruction makes in that cycle, as it comes
	// before an instruction of one cycle (IN, OUT) that runs in that cycle. Returns -1, or, when an event moved the
	// program counter (a reset, the host), the opcode of the instruction, which ends there without its access.
	[MethodImpl(MethodImplOptions.NoInlining)]
	private int ServeEventsBeforeAccess ()
	{
		// Nothing is due while SEI, RETI or a write that sets I only hold the interrupts for the next Tick
		if (_clockEventCount == 0 || _clockEvents[_clockHead].Cycles > Cycles) return -1;
		var pc = Pc;
		var resets = _resets;
		ServingBeforeAccess = true;
		// A callback of the host may throw (a test's assertion): the flag must not outlive it
		try { RunDueClockEvents (); }
		finally { ServingBeforeAccess = false; }
		if (!_interruptHold) _nextEventCycle = _clockEventCount > 0 ? _clockEvents[_clockHead].Cycles : ulong.MaxValue;
		if (Pc == pc && _resets == resets) return -1;
		var opcode = pc < _flashWords ? _flash[pc] : (ushort)0;
		// What is left of the instruction adds its words to the program counter (LDS and STS have two) and a cycle
		// to the count: both are taken off here
		Pc -= (opcode & 0xfc0f) == 0x9000 ? 2u : 1u;
		Cycles--;
		return opcode;
	}

	private readonly List<int> _preservedOnReset = [];

	/// <summary>
	/// Registers a data address that <see cref="Reset"/> must not zero (a register that
	/// survives a reset on silicon, such as MCUSR which holds the reset-cause flags).
	/// </summary>
	public void PreserveOnReset (int address)
	{
		if (!_preservedOnReset.Contains (address)) _preservedOnReset.Add (address);
	}

	/// <summary>
	/// Resets the CPU and every peripheral, as the RESET pin would. The I/O register space
	/// (0x20 up to <see cref="RamStart"/>)
	/// returns to its reset value: zero here, then each peripheral subscribed to
	/// <see cref="OnPeripheralReset"/> resets its internal state and writes its non-zero
	/// reset values. SRAM and the general registers r0-r31 are kept, as on silicon. The
	/// zeroing writes the data array directly, so no MMIO write hook runs.
	/// With <see cref="ResetDelayCycles"/> set, the chip is then held in reset for that many cycles (see
	/// <see cref="InReset"/>); a reset during the hold starts it again.
	/// </summary>
	public void Reset () => Reset (0);

	// pulseCycles: a reset whose time-out starts after a pulse of its own, the watchdog's ("a short reset pulse of one CK
	// cycle duration. On the falling edge of this pulse, the delay timer starts counting the Time-out period tTOUT")
	internal void Reset (int pulseCycles)
	{
		// The hold counts from the reset's own instant: the cycle of the clock event that resets (the watchdog's time-out,
		// served up to an instruction later) or, between two instructions, the cycle counter
		var from = EventCycle;
		ResetState ();
		var delay = ResetDelayCycles;
		// Only where the time-out is modelled: without it the release comes at once, as it always did
		if (delay > 0) delay += pulseCycles;
		if (delay <= 0) {
			_resetHoldUntil = 0;
			return;
		}
		_resetHoldUntil = from + (ulong)delay;
		// Nothing runs while the reset is held: what the reset handlers scheduled is scheduled again at the release
		DropClockEvents ();
		PassResetHold ();
	}

	private void DropClockEvents ()
	{
		_suspendedEvents.Clear ();
		_clockHead = 0;
		_clockEventCount = 0;
		_nextEventCycle = ulong.MaxValue;
		Array.Clear (_clockEvents, 0, _clockEvents.Length);
	}

	private void ResetState ()
	{
		var ioEnd = RamStart;
		if (ioEnd > 0x20) {
			// On the stack: a watchdog in reset mode resets the CPU over and over, and that must not allocate
			Span<byte> preserved = stackalloc byte[_preservedOnReset.Count];
			for (var i = 0; i < preserved.Length; i++) preserved[i] = Mmio.Data[_preservedOnReset[i]];
			Array.Clear (Mmio.Data, 0x20, ioEnd - 0x20);
			for (var i = 0; i < preserved.Length; i++) Mmio.Data[_preservedOnReset[i]] = preserved[i];
		}
		Sp = (ushort)RamEnd;
		Mmio.Data[95] = 0;
		_sregArith = 0;
		Pc = 0;
		_resets++;
		_instructionWrite = false;
		for (var i = 0; i < _pendingInterrupts.Length; i++) {
			_pendingInterrupts[i] = null;
		}
		_nextInterrupt = -1;
		_interruptHold = false;
		_sleeping = false;
		_wakeAt = 0;
		_haltedUntil = 0;
		ResetClocks ();
		DropClockEvents ();
		OnPeripheralReset?.Invoke();
	}
	
	public void LoadProgram (ushort[] program)
	{
		_selfProgramming?.HostWritesFlash ();
		Array.Copy(program, ProgramMemory, program.Length);
	}
	public void LoadProgram (byte[] program)
	{
		_selfProgramming?.HostWritesFlash ();
		program.CopyTo(ProgBytes);
	}
	
	public void SetProgramByte (int address, byte value)
	{
		_selfProgramming?.HostWritesFlash ();
		ProgBytes[address] = value;
	}
	
	public void SetProgramWord (int address, ushort value)
	{
		_selfProgramming?.HostWritesFlash ();
		ProgramMemory[address] = value;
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

	// The address has as many bits as the flash needs, and the rest of Z is not looked at: "Z15: always
	// ignored" on the ATmega328P, "Z15:Z13" on the ATmega88 (Addressing the Flash During Self-Programming,
	// which LPM follows: it "does also use the Z-pointer"). So LPM and ELPM past the end of flash read from
	// its start again, as the program counter does.
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal byte ReadProgramByte (uint address)
	{
		var size = _flashWords * 2;
		if (address >= size) address %= size;
		return ((byte*)_flash)[address];
	}

	public byte ReadData (ushort address)
	{
		return Mmio.ReadData(address);
	}
	
	public void WriteData (ushort address, byte value, byte mask = 0xff)
	{
		Mmio.WriteData(address, value, mask);
	}
	
	/// <summary>
	/// Raised when <see cref="SetInterruptFlag"/> sets a flag that was clear, whether or not its interrupt
	/// is enabled. The ADC starts its auto-triggered conversions from it.
	/// </summary>
	public Action<InterruptConfig>? InterruptFlagRaised;

	public void SetInterruptFlag (InterruptConfig interrupt)
	{
		var before = Mmio.Data[interrupt.FlagRegister];
		if (interrupt.InverseFlag) {
			Mmio.Data[interrupt.FlagRegister] = (byte)(before & ~interrupt.FlagMask);
		}
		else {
			Mmio.Data[interrupt.FlagRegister] = (byte)(before | interrupt.FlagMask);
		}
		if ((Mmio.Data[interrupt.EnableRegister] & interrupt.EnableMask) != 0) {
			QueueInterrupt (interrupt);
		}
		var raised = InterruptFlagRaised;
		if (raised != null && ((before & interrupt.FlagMask) != 0) == interrupt.InverseFlag) {
			raised (interrupt);
		}
	}
	
	public void UpdateInterruptEnable (InterruptConfig interrupt, byte registerValue)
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
	
	public void QueueInterrupt (InterruptConfig interrupt)
	{
		_pendingInterrupts[interrupt.Address] = interrupt;
		if (_nextInterrupt == -1 || _nextInterrupt > interrupt.Address) {
			_nextInterrupt = interrupt.Address;
		}
		if (interrupt.Address > _maxInterrupt) {
			_maxInterrupt = interrupt.Address;
		}
	}
	
	public void ClearInterrupt (InterruptConfig interrupt, bool clearFlag = true)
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
	
	public void ClearInterruptByFlag (InterruptConfig interrupt, byte registerValue)
	{
		if ((registerValue & interrupt.FlagMask) == 0) return;
		Mmio.Data[interrupt.FlagRegister] &= (byte)~interrupt.FlagMask;
		ClearInterrupt (interrupt);
	}
	
	/// <summary>Queues <paramref name="callback"/> to run <paramref name="cycles"/> cycles from now (at least one).</summary>
	[Obsolete("Use ScheduleClockEvent, which returns a handle that names this occurrence.")]
	public Action AddClockEvent(Action callback, int cycles)
	{
		ScheduleClockEvent(callback, cycles);
		return callback;
	}

	/// <summary>Removes the first queued occurrence of <paramref name="callback"/>, then queues it again.</summary>
	[Obsolete("Use CancelClockEvent with the handle of the occurrence, then ScheduleClockEvent.")]
	public void UpdateClockEvent(Action callback, int cycles)
	{
		ClearClockEvent(callback);
		ScheduleClockEvent(callback, cycles);
	}

	/// <summary>Removes the first queued occurrence of <paramref name="callback"/>; true if there was one.</summary>
	[Obsolete("Use CancelClockEvent with the handle ScheduleClockEvent returned.")]
	public bool ClearClockEvent(Action callback)
	{
		for (var li = 0; li < _clockEventCount; li++)
		{
			if (_clockEvents[(_clockHead + li) & (_clockEvents.Length - 1)].Callback != callback) continue;
			RemoveClockEventAt(li);
			return true;
		}
		return false;
	}

	/// <summary>
	/// Queues <paramref name="callback"/> to run <paramref name="cycles"/> cycles from now (at least one).
	/// Occurrences due on the same cycle run in the order they were scheduled.
	/// </summary>
	public ClockEventHandle ScheduleClockEvent(Action callback, int cycles)
		=> InsertClockEvent(callback, Cycles + (ulong)Math.Max(1, cycles), ++_lastClockEventId, null);

	// At a cycle of its own, which may have passed: the occurrence is then served with the others that are due, in
	// the order of their cycles, and Cpu.EventCycle is that cycle while it runs
	internal ClockEventHandle ScheduleClockEventAt (Action callback, ulong cycle)
		=> InsertClockEvent (callback, cycle, ++_lastClockEventId, null);

	private ClockEventHandle InsertClockEvent(Action callback, ulong targetCycles, ulong id, ClockGate? clock)
	{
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

		_clockEvents[(_clockHead + i + 1) & (_clockEvents.Length - 1)] = new ClockEventEntry { Callback = callback, Cycles = targetCycles, Id = id, Clock = clock };
		_clockEventCount++;

		_nextEventCycle = _clockEvents[_clockHead].Cycles;
		return new ClockEventHandle(id);
	}

	/// <summary>Removes the occurrence <paramref name="handle"/> names; true if it was still pending.</summary>
	public bool CancelClockEvent(ClockEventHandle handle)
	{
		var li = FindClockEvent(handle);
		if (li >= 0) {
			RemoveClockEventAt(li);
			return true;
		}
		// Waiting on a stopped clock
		var si = _suspendedEvents.Count == 0 ? -1 : FindSuspendedEvent(handle);
		if (si < 0) return false;
		_suspendedEvents.RemoveAt(si);
		return true;
	}

	/// <summary>False once the occurrence has started running, was cancelled, or a reset dropped it.</summary>
	public bool IsClockEventPending(ClockEventHandle handle)
		=> FindClockEvent(handle) >= 0 || (_suspendedEvents.Count != 0 && FindSuspendedEvent(handle) >= 0);

	private int FindClockEvent(ClockEventHandle handle)
	{
		for (var li = 0; li < _clockEventCount; li++)
		{
			if (_clockEvents[(_clockHead + li) & (_clockEvents.Length - 1)].Id == handle.Id) return li;
		}
		return -1;
	}

	private void RemoveClockEventAt(int li)
	{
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
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Tick()
	{
		if (Cycles >= _nextEventCycle)
		{
			ProcessClockEvents();
			if (_interruptHold) {
				_interruptHold = false;
				return;
			}
		}

		if (_nextInterrupt < 0 || !InterruptsEnabled) return;

		// Off the hot path: the instruction loops pay nothing for it while no request is pending
		if (_sleeping || _haltedUntil != 0) LeaveStopIfMoved ();
		if (_haltedUntil != 0) return;
    
		if (_sleeping) {
			// Asleep nothing is served. The request starts the oscillator; the SLEEP instruction ends the
			// sleep once it has started, and the request is served then if it is still there ("if the level
			// disappears before the end of the start-up time, the MCU will still wake up, but no interrupt
			// will be generated", External Interrupts).
			if (_wakeAt == 0 && WakeRequested ()) _wakeAt = Cycles + StartUpCycles ();
			return;
		}

		var interrupt = _pendingInterrupts[_nextInterrupt];
		if (interrupt == null) return;
		// The boot lock bits can disable interrupts in the section that does not hold the vectors
		if (_selfProgramming != null && _selfProgramming.InterruptsDisabledAt (Pc)) return;
    
		Interrupt.DoInterrupt(this, interrupt.Address);
		if (!interrupt.Constant) {
			ClearInterrupt(interrupt);
		}
		// The clock events that fell due in the cycles of the entry run before the routine's first instruction,
		// and before a host looks at the registers between two instructions
		if (Cycles >= _nextEventCycle) ProcessClockEvents ();
	}
	
	private void ProcessClockEvents()
	{
		// Often nothing is due: SEI, RETI and a write that sets I come here only to end their hold
		if (_clockEventCount > 0 && _clockEvents[_clockHead].Cycles <= Cycles) RunDueClockEvents ();
		_nextEventCycle = _clockEventCount > 0 ? _clockEvents[_clockHead].Cycles : ulong.MaxValue;
	}

	// Apart from ProcessClockEvents, whose common path then needs no frame for the loop's registers
	[MethodImpl(MethodImplOptions.NoInlining)]
	private void RunDueClockEvents ()
	{
		// No instruction is writing a register here; if a hook threw out of one, its mark ends now
		_instructionWrite = false;
		do
		{
			var callback = _clockEvents[_clockHead].Callback;
			_eventCycle = _clockEvents[_clockHead].Cycles;
			_clockEvents[_clockHead] = default;
			_clockHead = (_clockHead + 1) & (_clockEvents.Length - 1);
			_clockEventCount--;
			callback();
		} while (_clockEventCount > 0 && _clockEvents[_clockHead].Cycles <= Cycles);

		_eventCycle = ulong.MaxValue;
	}
}

public class InterruptConfig (byte address, ushort enableRegister, int enableMask, ushort flagRegister, int flagMask, bool constant = false, bool inverseFlag = false)
{
	public readonly byte Address = address;
	public readonly ushort EnableRegister = enableRegister;
	public readonly int EnableMask = enableMask;
	public readonly ushort FlagRegister = flagRegister;
	public readonly int FlagMask = flagMask;
	public readonly bool InverseFlag = inverseFlag;
	public bool Constant = constant;
	/// <summary>
	/// The request wakes a sleeping CPU from idle and ADC noise reduction only, as the SPM and EEPROM
	/// ready interrupts do. In the deeper modes it stays pending and is served once something else
	/// has woken the CPU.
	/// </summary>
	public bool WakesFromIdleAndAdcOnly;
	/// <summary>
	/// The request wakes a sleeping CPU from idle only, although its source needs no clock of the chip
	/// and can raise it in any mode: the counter overflow of the USI on an external clock.
	/// </summary>
	public bool WakesFromIdleOnly;
}

public struct ClockEventEntry
{
	public Action Callback;
	public ulong Cycles;
	public ulong Id;
	/// <summary>The clock the occurrence was scheduled on, null for the CPU's own cycles.</summary>
	public ClockGate? Clock;
}

/// <summary>Names one scheduled occurrence of a clock event. The default value names none.</summary>
public readonly struct ClockEventHandle : IEquatable<ClockEventHandle>
{
	internal readonly ulong Id;

	internal ClockEventHandle(ulong id) => Id = id;

	/// <summary>True if both name the same occurrence.</summary>
	public bool Equals(ClockEventHandle other) => Id == other.Id;
	/// <inheritdoc/>
	public override bool Equals(object? obj) => obj is ClockEventHandle other && Equals(other);
	/// <inheritdoc/>
	public override int GetHashCode() => Id.GetHashCode();
	/// <summary>True if both name the same occurrence.</summary>
	public static bool operator ==(ClockEventHandle left, ClockEventHandle right) => left.Id == right.Id;
	/// <summary>True if they name different occurrences.</summary>
	public static bool operator !=(ClockEventHandle left, ClockEventHandle right) => left.Id != right.Id;
}
