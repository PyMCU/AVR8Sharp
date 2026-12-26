#nullable enable
namespace AVR8Sharp.Core;

/// <summary>Which of the chip's clocks a peripheral runs on, and so which sleep modes stop it (datasheet, "Sleep Modes").</summary>
public enum ClockKind : byte
{
	/// <summary>clkI/O: timers, USART, SPI, TWI, USI. Runs in idle mode only.</summary>
	Io,
	/// <summary>clkADC: the ADC. Runs in idle and ADC noise reduction.</summary>
	Adc,
	/// <summary>clkASY: the asynchronous timer. Stops in power-down and standby only.</summary>
	Asynchronous,
	/// <summary>
	/// clkI/O as Timer/Counter2 keeps it while it is not on its crystal. "The Timer/Counter2 can be clocked both
	/// synchronously and asynchronously in Power-save mode ... even if the synchronous clock is running in
	/// Power-save, this clock is only available for Timer/Counter2": it runs in idle, power-save and extended
	/// standby, and not in ADC noise reduction, where that timer "will only keep running in asynchronous mode".
	/// </summary>
	Timer2Synchronous,
}

/// <summary>
/// The clock of one peripheral. A sleep mode stops it according to its <see cref="Kind"/> and the power
/// reduction register stops it on its own. While it is stopped its <see cref="Cycles"/> stand still and
/// the clock events scheduled on it wait, so a peripheral that counts in these cycles and schedules on
/// this clock freezes and carries on without knowing why.
/// </summary>
public sealed class ClockGate
{
	private readonly Cpu _cpu;
	// Cycles lost to stops that have ended
	private ulong _stoppedCycles;
	private ulong _stopStart;
	private bool _powerReduced;
	internal bool StoppedBySleep;

	internal ClockGate (Cpu cpu, ClockKind kind)
	{
		_cpu = cpu;
		Kind = kind;
	}

	/// <summary>Which clock this is. A peripheral that can change its clock source (Timer/Counter2 with AS2) sets it while awake.</summary>
	public ClockKind Kind {
		get => _kind;
		set {
			var wasRunning = Running;
			_kind = value;
			Changed (wasRunning);
		}
	}
	private ClockKind _kind;

	// "PRTIM2: Writing a logic one to this bit shuts down the Timer/Counter2 module in synchronous mode (AS2 is 0)"
	// (ATmega328P and ATmega2560, PRR): on its crystal the power reduction bit leaves the timer running
	public bool Running => !StoppedBySleep && !(_powerReduced && _kind != ClockKind.Asynchronous);

	/// <summary>The cycles this clock has run: the CPU's cycles less the time the clock was stopped.</summary>
	public ulong Cycles => Running ? _cpu.Cycles - _stoppedCycles : _stopStart - _stoppedCycles;

	/// <summary>The peripheral's bit in the power reduction register is set: its clock is off until it is cleared.</summary>
	public bool PowerReduced {
		get => _powerReduced;
		set {
			var wasRunning = Running;
			_powerReduced = value;
			Changed (wasRunning);
		}
	}

	internal void SetStoppedBySleep (bool stopped)
	{
		var wasRunning = Running;
		StoppedBySleep = stopped;
		Changed (wasRunning);
	}

	private void Changed (bool wasRunning)
	{
		if (wasRunning == Running) return;
		// At the landing of the write that stops or starts the clock (a PRR bit), by the rule: the clock runs through the
		// cycle that writes, and an event of its own due at the start of the next comes after the stop
		var at = _cpu.EventCycle;
		if (wasRunning) {
			_stopStart = at;
			_cpu.SuspendClockEvents (this, at);
		} else {
			_stoppedCycles += at - _stopStart;
			_cpu.ResumeClockEvents (this, at);
			Resumed?.Invoke ();
		}
	}

	// The clock runs again: for a peripheral whose phase is kept by a clock this one does not stop
	internal Action? Resumed;

	// A CPU reset dropped every clock event; the clock itself keeps its count
	internal void Reset ()
	{
		if (!Running) _stoppedCycles += _cpu.Cycles - _stopStart;
		StoppedBySleep = false;
		_powerReduced = false;
	}
}

public unsafe partial class Cpu
{
	private readonly List<ClockGate> _clockGates = [];
	// Events of stopped clocks, in the order they were due; Cycles holds what each still had to wait
	private readonly List<ClockEventEntry> _suspendedEvents = [];

	/// <summary>Gives a peripheral a clock of its own that sleep modes and the power reduction register can stop.</summary>
	public ClockGate CreateClockGate (ClockKind kind)
	{
		var gate = new ClockGate (this, kind);
		_clockGates.Add (gate);
		if (_sleeping && StopsInSleep (kind, SleepMode)) gate.SetStoppedBySleep (true);
		return gate;
	}

	/// <summary>
	/// As <see cref="ScheduleClockEvent(Action, int)"/>, counted in cycles of <paramref name="clock"/>: while
	/// that clock is stopped the occurrence waits and keeps the cycles it had left.
	/// </summary>
	public ClockEventHandle ScheduleClockEvent (Action callback, int cycles, ClockGate clock)
	{
		if (clock.Running) return InsertClockEvent (callback, Cycles + (ulong)Math.Max (1, cycles), ++_lastClockEventId, clock);

		var id = ++_lastClockEventId;
		_suspendedEvents.Add (new ClockEventEntry { Callback = callback, Cycles = (ulong)Math.Max (1, cycles), Id = id, Clock = clock });
		return new ClockEventHandle (id);
	}

	/// <summary>
	/// At a cycle of its own counted in cycles of the CPU, which may have passed, on <paramref name="clock"/>: served with the
	/// others that are due, in the order of their cycles, with <see cref="EventCycle"/> that cycle while it runs. While the
	/// clock is stopped the occurrence waits with the cycles it had left.
	/// </summary>
	internal ClockEventHandle ScheduleClockEventAt (Action callback, ulong cycle, ClockGate clock)
	{
		if (clock.Running) return InsertClockEvent (callback, cycle, ++_lastClockEventId, clock);

		var id = ++_lastClockEventId;
		_suspendedEvents.Add (new ClockEventEntry { Callback = callback, Cycles = (ulong)Math.Max (1L, (long)cycle - (long)Cycles), Id = id, Clock = clock });
		return new ClockEventHandle (id);
	}

	internal void SuspendClockEvents (ClockGate clock, ulong at)
	{
		for (var li = 0; li < _clockEventCount;) {
			var entry = _clockEvents[(_clockHead + li) & (_clockEvents.Length - 1)];
			if (entry.Clock != clock) {
				li++;
				continue;
			}
			entry.Cycles = entry.Cycles > at ? entry.Cycles - at : 0;
			_suspendedEvents.Add (entry);
			RemoveClockEventAt (li);
		}
	}

	internal void ResumeClockEvents (ClockGate clock, ulong at)
	{
		for (var i = 0; i < _suspendedEvents.Count;) {
			var entry = _suspendedEvents[i];
			if (entry.Clock != clock) {
				i++;
				continue;
			}
			_suspendedEvents.RemoveAt (i);
			InsertClockEvent (entry.Callback, Math.Max (Cycles + 1, at + entry.Cycles), entry.Id, clock);
		}
	}

	private int FindSuspendedEvent (ClockEventHandle handle)
	{
		for (var i = 0; i < _suspendedEvents.Count; i++) {
			if (_suspendedEvents[i].Id == handle.Id) return i;
		}
		return -1;
	}

	// The clocks each sleep mode stops, from the table of active clock domains
	private static bool StopsInSleep (ClockKind kind, SleepMode mode) => mode switch {
		SleepMode.Idle => false,
		SleepMode.AdcNoiseReduction => kind is ClockKind.Io or ClockKind.Timer2Synchronous,
		SleepMode.PowerSave or SleepMode.ExtendedStandby => kind is not (ClockKind.Asynchronous or ClockKind.Timer2Synchronous),
		_ => true,
	};

	private void StopClocksForSleep ()
	{
		foreach (var gate in _clockGates) {
			if (StopsInSleep (gate.Kind, SleepMode)) gate.SetStoppedBySleep (true);
		}
	}

	/// <summary>Raised as a sleep ends, once the clocks are back, with <see cref="SleepMode"/> still the mode it was in.</summary>
	internal event Action? Woken;

	private void StartClocksAfterSleep ()
	{
		foreach (var gate in _clockGates) {
			if (gate.StoppedBySleep) gate.SetStoppedBySleep (false);
		}
		Woken?.Invoke ();
	}

	private void ResetClocks ()
	{
		_suspendedEvents.Clear ();
		foreach (var gate in _clockGates) gate.Reset ();
	}
}
