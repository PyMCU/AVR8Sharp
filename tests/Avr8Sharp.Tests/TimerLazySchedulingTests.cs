using System.Diagnostics;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The timer schedules its count clock event for the next timer clock on which something
/// other than the counter changes, instead of for every clock. These tests hold that
/// schedule against the per-clock one, which <see cref="TimerPeripheral.EagerScheduling"/> keeps
/// available: two CPUs that differ in nothing else get the same random sequence of
/// instructions, register writes and reads, and have to stay equal after every step.
/// </summary>
[TestFixture]
public class TimerLazyScheduling
{
	private const ushort SREG = 95;
	private const ushort DDRB = 0x24;
	private const ushort PORTB = 0x25;
	private const ushort DDRD = 0x2a;
	private const ushort PORTD = 0x2b;

	// Every interrupt vector returns at once, the rest of the flash is a NOP sled
	private const ushort RETI = 0x9518;
	private const uint SledStart = 0x40;
	private const int FlashWords = 0x400;

	private const int Seeds = 25;
	private const int StepsPerSeed = 20_000;

	// Timer 1 with the third compare channel the ATmega2560 timers have
	private static readonly TimerConfig Timer1WithChannelC = TimerPeripheral.Timer1Config.CreateNew (
		ocrc: 0x8c,
		ocfc: 8,
		ociec: 8,
		comparatorCInterrupt: 0x22,
		comparatorPortC: GpioPort.PortBConfig.PORT,
		comparatorPinC: 3
	);

	private static readonly Dictionary<string, TimerConfig[]> Boards = new () {
		["Timer0"] = [TimerPeripheral.Timer0Config],
		["Timer2"] = [TimerPeripheral.Timer2Config],
		["Timer1"] = [TimerPeripheral.Timer1Config],
		["Timer1 with channel C"] = [Timer1WithChannelC],
		["Timer0 + Timer1 + Timer2"] = [TimerPeripheral.Timer0Config, TimerPeripheral.Timer1Config, TimerPeripheral.Timer2Config],
	};

	private static IEnumerable<TestCaseData> FuzzCases ()
	{
		foreach (var board in Boards.Keys) {
			yield return new TestCaseData (board, false).SetName ($"Lazy schedule equals per-clock schedule: {board}");
			yield return new TestCaseData (board, true).SetName ($"Lazy schedule equals per-clock schedule: {board}, TCNT read after every step");
		}
	}

	[TestCaseSource (nameof (FuzzCases))]
	public void LazyEqualsEager (string board, bool readEveryStep)
	{
		var configs = Boards[board];
		var coverage = new Coverage (configs);
		var watch = Stopwatch.StartNew ();

		for (var seed = 1; seed <= Seeds; seed++) {
			Fuzz (configs, seed, StepsPerSeed, readEveryStep, coverage);
		}

		TestContext.Out.WriteLine ($"{Seeds} seeds x {StepsPerSeed} steps = {Seeds * StepsPerSeed} steps in {watch.ElapsedMilliseconds} ms");
		TestContext.Out.WriteLine (coverage.Report ());
		coverage.AssertEverythingWasReached ();
	}

	[Test (Description = "Timer0 in fast PWM at prescaler 64 fires one clock event per 256 counts, where it fired 256")]
	public void FastPwmFiresOneClockEventPerPeriod ()
	{
		const int periods = 10;
		const int period = 256 * 64;

		var events = new int[2];
		var overflows = new int[2];
		for (var eager = 0; eager < 2; eager++) {
			var rig = new Rig ([TimerPeripheral.Timer0Config], eager == 1);
			var timer = rig.Timers[0];
			rig.Cpu.WriteData (TimerPeripheral.Timer0Config.TCCRA, 0x03); // Fast PWM, as the Arduino core sets it up
			rig.Cpu.WriteData (TimerPeripheral.Timer0Config.TCCRB, 0x03); // Prescaler 64
			rig.Step (0);

			var before = timer.CountEvents;
			for (var cycle = 0; cycle < periods * period; cycle++) {
				rig.Step (0);
				if ((rig.Cpu.Mmio.Data[TimerPeripheral.Timer0Config.TIFR] & TimerPeripheral.Timer0Config.TOV) == 0) continue;
				overflows[eager]++;
				rig.Cpu.WriteData (TimerPeripheral.Timer0Config.TIFR, TimerPeripheral.Timer0Config.TOV);
			}

			events[eager] = timer.CountEvents - before;
		}

		Assert.Multiple (() => {
			Assert.That (overflows, Is.EqualTo (new[] { periods, periods }), "overflows seen");
			Assert.That (events[1], Is.EqualTo (periods * 256), "clock events with the per-clock schedule");
			Assert.That (events[0], Is.EqualTo (periods), "clock events with the lazy schedule");
		});
	}

	// Reconfigures timer 0 through OUT and timer 1 through STS from a 16-bit LFSR, with
	// compare matches placed a few clocks ahead of the counter and every timer interrupt
	// on. Where the fuzz assumes how instructions reach the registers, this shows it.
	private const string Firmware = @"
        RJMP main
.org 0x28               ; TIMER1 CAPT, COMPA, COMPB, OVF and TIMER0 COMPA, COMPB, OVF
        RJMP isr
.org 0x2c
        RJMP isr
.org 0x30
        RJMP isr
.org 0x34
        RJMP isr
.org 0x38
        RJMP isr
.org 0x3c
        RJMP isr
.org 0x40
        RJMP isr
isr:    PUSH r16
        LDI r16, 0      ; No more timer interrupts until the main loop has run again
        STS 0x6e, r16
        STS 0x6f, r16
        IN r16, 0x26    ; OCR0B = TCNT0 + 3
        SUBI r16, 0xfd
        OUT 0x28, r16
        POP r16
        RETI
main:   LDI r20, 0x5a
        LDI r21, 0xa5
        LDI r22, 0xb4
        CLR r1
        SEI
loop:   LDI r16, 0x07   ; TIMSK0 = OCIE0B | OCIE0A | TOIE0
        STS 0x6e, r16
        LDI r16, 0x27   ; TIMSK1 = ICIE1 | OCIE1B | OCIE1A | TOIE1
        STS 0x6f, r16
        RCALL random
        OUT 0x24, r20   ; TCCR0A: any waveform generation and compare output mode
        RCALL random
        MOV r16, r20
        ANDI r16, 0x0a  ; WGM02 and CS01
        ORI r16, 0x01   ; Prescaler 1 or 64
        OUT 0x25, r16
        RCALL random
        OUT 0x27, r20   ; OCR0A
        RCALL random
        SBRC r20, 0
        OUT 0x26, r20   ; TCNT0, every other time
        IN r16, 0x26    ; OCR0B = TCNT0 + 2
        SUBI r16, 0xfe
        OUT 0x28, r16
        RCALL random
        STS 0x80, r20   ; TCCR1A
        RCALL random
        MOV r16, r20
        ANDI r16, 0x18  ; WGM13 and WGM12
        ORI r16, 0x01   ; Prescaler 1
        STS 0x81, r16
        RCALL random
        STS 0x87, r1    ; ICR1
        STS 0x86, r20
        LDS r24, 0x84   ; OCR1A = TCNT1 + 5
        LDS r25, 0x85
        ADIW r24, 5
        STS 0x89, r25
        STS 0x88, r24
        RCALL random
        SBRC r20, 1
        RJMP wait
        STS 0x85, r1    ; TCNT1, every other time
        STS 0x84, r20
wait:   RCALL random    ; Up to 192 cycles for the timers to run
        MOV r16, r20
        ANDI r16, 0x3f
        INC r16
spin:   DEC r16
        BRNE spin
        RJMP loop
random: LSR r21
        ROR r20
        BRCC done
        EOR r21, r22
done:   RET
";

	[Test (Description = "Lazy schedule equals per-clock schedule after every instruction of a firmware that keeps reconfiguring its timers")]
	public void LazyEqualsEagerForFirmware ()
	{
		var firmware = new AsmProgram (Firmware).Compile ().Program;
		var configs = new[] { TimerPeripheral.Timer0Config, TimerPeripheral.Timer1Config };
		var eager = new Rig (configs, true, firmware);
		var lazy = new Rig (configs, false, firmware);

		for (var instruction = 1; instruction <= 500_000; instruction++) {
			eager.Instruction ();
			lazy.Instruction ();
			var difference = eager.Difference (lazy);
			if (difference != null) Assert.Fail ($"After {instruction} instructions: lazy and per-clock schedule differ in {difference}.");
		}

		TestContext.Out.WriteLine ($"{eager.Cpu.Cycles} cycles, {eager.InterruptsTaken} interrupts, count events: " +
		                           $"{eager.Timers.Sum (t => t.CountEvents)} per-clock, {lazy.Timers.Sum (t => t.CountEvents)} lazy");
		Assert.Multiple (() => {
			Assert.That (eager.InterruptsTaken, Is.GreaterThan (1000), "interrupts taken");
			Assert.That (lazy.Timers.Sum (t => t.CountEvents), Is.LessThan (eager.Timers.Sum (t => t.CountEvents) / 4), "clock events");
		});
	}

	private static void Fuzz (TimerConfig[] configs, int seed, int steps, bool readEveryStep, Coverage coverage)
	{
		var rng = new Random (seed);
		var eager = new Rig (configs, true);
		var lazy = new Rig (configs, false);
		var generator = new Generator (rng, eager, seed % 3, seed % 4 == 0);
		var history = new Op[20];

		for (var step = 0; step < steps; step++) {
			var op = generator.Next ();
			history[step % history.Length] = op;

			var difference = eager.Apply (op) != lazy.Apply (op) ? "the value read" : null;
			for (var timer = 0; readEveryStep && difference == null && timer < configs.Length; timer++) {
				if (generator.PrescalerChangePending (timer)) continue;
				if (eager.ReadTcnt (timer) != lazy.ReadTcnt (timer)) difference = $"TCNT of timer {timer}";
			}

			difference ??= eager.Difference (lazy);
			coverage.Count (eager, op.Instructions);
			if (difference == null) continue;

			var recent = Enumerable.Range (0, Math.Min (step + 1, history.Length))
				.Select (i => $"  step {step - i}: {history[(step - i) % history.Length].Describe (configs)}")
				.Reverse ();
			Assert.Fail ($"Seed {seed}, step {step}: lazy and per-clock schedule differ in {difference}.\n" +
			             $"Last operations (oldest first):\n{string.Join ("\n", recent)}");
		}
	}

	private enum OpKind
	{
		Step,         // An instruction of A + 1 cycles
		Run,          // A of them, each B + 1 cycles
		ReadThenStep, // An instruction that reads TCNT A cycles in, then takes B + 1 more
		CaptureThenStep, // TriggerCapture() A cycles into an instruction that takes B + 1 more
		LateWrite8,   // WriteData(A, B) C cycles after the last Tick, then an instruction of D + 1 cycles
		LateWrite16,
		Write8,       // WriteData(A, B)
		Write16,      // WriteData(A + 1, B >> 8), WriteData(A, B)
		ReadTcnt,
		ReadTifr,
		DebugTcnt,
		Capture,
		ResetTimer,
		ResetCpu,
		Pin,          // Port D pin A driven to level B (T0 is PD4, T1 is PD5)
	}

	private readonly record struct Op (OpKind Kind, int Timer, int A, int B, int C = 0, int D = 0)
	{
		/// <summary>How many instructions, each with its Tick, the operation runs.</summary>
		public int Instructions => Kind switch {
			OpKind.Run => A,
			OpKind.Step or OpKind.ReadThenStep or OpKind.CaptureThenStep or OpKind.LateWrite8 or OpKind.LateWrite16 => 1,
			_ => 0,
		};

		public string Describe (TimerConfig[] configs)
		{
			var c = configs[Timer];
			return Kind switch {
				OpKind.Step => $"instruction of {A + 1} cycles",
				OpKind.Run => $"{A} instructions of {B + 1} cycles",
				OpKind.ReadThenStep => $"instruction reading TCNT of timer {Timer} after {A} cycles, {A + B + 1} cycles long",
				OpKind.CaptureThenStep => $"TriggerCapture() on timer {Timer} {A} cycles into an instruction of {A + B + 1} cycles",
				OpKind.LateWrite8 => $"{C} cycles pass, WriteData({Name (A, configs)}, 0x{B:x2}), instruction of {D + 1} cycles",
				OpKind.LateWrite16 => $"{C} cycles pass, WriteData({Name (A, configs)}, 0x{B:x4}) high byte first, instruction of {D + 1} cycles",
				OpKind.Write8 => $"WriteData({Name (A, configs)}, 0x{B:x2})",
				OpKind.Write16 => $"WriteData({Name (A, configs)}, 0x{B:x4}), high byte first",
				OpKind.ReadTcnt => $"ReadData(TCNT) of timer {Timer}",
				OpKind.ReadTifr => $"ReadData(0x{c.TIFR:x2}) of timer {Timer}",
				OpKind.DebugTcnt => $"DebugTCNT of timer {Timer}",
				OpKind.Capture => $"TriggerCapture() on timer {Timer}",
				OpKind.ResetTimer => $"Reset() of timer {Timer}",
				OpKind.ResetCpu => "Cpu.Reset()",
				OpKind.Pin => $"PD{A} driven {(B != 0 ? "high" : "low")}",
				_ => Kind.ToString (),
			};
		}

		private static string Name (int address, TimerConfig[] configs)
		{
			for (var i = 0; i < configs.Length; i++) {
				var c = configs[i];
				if (address == c.TCCRA) return $"TCCRA[{i}]";
				if (address == c.TCCRB) return $"TCCRB[{i}]";
				if (address == c.TCCRC && address != 0) return $"TCCRC[{i}]";
				if (address == c.OCRA) return $"OCRA[{i}]";
				if (address == c.OCRB) return $"OCRB[{i}]";
				if (address == c.OCRC && address != 0) return $"OCRC[{i}]";
				if (address == c.ICR && address != 0) return $"ICR[{i}]";
				if (address == c.TCNT) return $"TCNT[{i}]";
				if (address == c.TIMSK) return $"TIMSK[{i}]";
				if (address == c.TIFR) return $"TIFR[{i}]";
			}

			return address == SREG ? "SREG" : $"0x{address:x2}";
		}
	}

	/// <summary>
	/// Picks the next operation. Values come from the per-clock CPU, whose getters have no
	/// side effects, and are steered towards the places where things happen: BOTTOM, TOP,
	/// MAX and the current count.
	/// </summary>
	private sealed class Generator (Random rng, Rig reference, int churn, bool hostReads)
	{
		// Chances in 10000 that a step is this operation, for a board that is left alone,
		// one that is reconfigured now and then, and one that is reconfigured all the time
		private static readonly (int[] Chance, Func<Generator, int, Op> Make)[] Table = [
			([20, 100, 400], (g, t) => new Op (OpKind.Write8, t, g.Config (t).TCCRA, g.rng.Next (256))),
			([20, 100, 400], (g, t) => new Op (OpKind.Write8, t, g.Config (t).TCCRB, g.Tccrb (t))),
			([10, 30, 100], (g, t) => g.Config (t).TCCRC == 0 ? g.Step () : new Op (OpKind.Write8, t, g.Config (t).TCCRC, g.rng.Next (256))),
			([30, 100, 250], (g, t) => g.Write (t, g.Config (t).OCRA)),
			([30, 100, 250], (g, t) => g.Write (t, g.Config (t).OCRB)),
			([30, 100, 250], (g, t) => g.Config (t).OCRC == 0 ? g.Step () : g.Write (t, g.Config (t).OCRC)),
			([20, 60, 200], (g, t) => g.Config (t).ICR == 0 ? g.Step () : g.Write (t, g.Config (t).ICR)),
			([40, 120, 400], (g, t) => g.Write (t, g.Config (t).TCNT)),
			([30, 60, 150], (g, t) => new Op (OpKind.Write8, t, g.Config (t).TIMSK, g.rng.Next (256) & g.rng.Next (256))),
			([30, 60, 150], (g, t) => new Op (OpKind.Write8, t, g.Config (t).TIFR, g.rng.Next (256))),
			([30, 50, 100], (g, t) => new Op (OpKind.Write8, t, SREG, g.rng.Next (2) * 0x80)),
			// Long enough to cross a period of an 8-bit timer at the slow prescalers too
			([40, 40, 40], (g, _) => new Op (OpKind.Run, 0, g.rng.Next (20, 400), g.rng.Next (TimerPeripheral.MaxStep))),
			([200, 300, 400], (_, t) => new Op (OpKind.ReadTcnt, t, 0, 0)),
			([200, 200, 200], (g, t) => new Op (OpKind.ReadThenStep, t, g.rng.Next (1, 4), g.rng.Next (4))),
			([20, 50, 100], (g, t) => new Op (OpKind.CaptureThenStep, t, g.rng.Next (1, 4), g.rng.Next (4))),
			([100, 100, 100], (g, t) => g.LateWrite (t)),
			([50, 50, 50], (_, t) => new Op (OpKind.ReadTifr, t, 0, 0)),
			([50, 100, 100], (_, t) => new Op (OpKind.DebugTcnt, t, 0, 0)),
			([20, 50, 100], (_, t) => new Op (OpKind.Capture, t, 0, 0)),
			([50, 100, 200], (g, _) => g.Pin ()),
			([10, 20, 50], (g, t) => new Op (OpKind.Write8, t, g.rng.Next (2) == 0 ? DDRB : PORTB, g.rng.Next (256))),
			// T0 and T1 stay inputs, so that only Pin() clocks a timer
			([10, 20, 50], (g, t) => new Op (OpKind.Write8, t, g.rng.Next (2) == 0 ? DDRD : PORTD, g.rng.Next (256) & 0xcf)),
			([3, 10, 20], (_, t) => new Op (OpKind.ResetTimer, t, 0, 0)),
			([2, 5, 10], (_, t) => new Op (OpKind.ResetCpu, t, 0, 0)),
		];

		private readonly Random rng = rng;

		// A prescaler change is applied by the count event that follows it: the one a TCCRB
		// write queues for its Tick, or after Reset() the one of the next timer clock. A
		// TCNT read before that event applies the change itself and, with the per-clock
		// schedule, queues a second count event next to the pending one. Only a host can
		// read there, firmware cannot. From then on Reset() is applied by whichever of the
		// two events comes first, which the lazy schedule, with its one event, cannot
		// follow. So one seed in four reads there and leaves Reset() out once it has, and
		// the others do not read there.
		private readonly bool[] _tccrbWritten = new bool[reference.Timers.Length];
		private readonly ulong[] _resetApplied = new ulong[reference.Timers.Length];
		private readonly bool[] _twoCountEvents = new bool[reference.Timers.Length];

		public bool PrescalerChangePending (int timer) => _tccrbWritten[timer] || reference.Cpu.Cycles < _resetApplied[timer];

		public Op Next ()
		{
			var op = Pick ();
			if (op.Kind == OpKind.ResetTimer && _twoCountEvents[op.Timer]) op = Step ();
			var reads = op.Kind is OpKind.ReadTcnt or OpKind.ReadThenStep or OpKind.Capture or OpKind.CaptureThenStep;
			if (reads && PrescalerChangePending (op.Timer)) {
				if (hostReads) _twoCountEvents[op.Timer] = true;
				else op = Step ();
			}

			if (op.Instructions > 0 || op.Kind == OpKind.ResetCpu) Array.Clear (_tccrbWritten);
			if (op.Kind == OpKind.Write8 && op.A == Config (op.Timer).TCCRB) _tccrbWritten[op.Timer] = true;
			if (op.Kind == OpKind.ResetTimer) _resetApplied[op.Timer] = reference.Cpu.Cycles + 1024 + TimerPeripheral.MaxStep;
			if (op.Kind == OpKind.ResetCpu) {
				// Cpu.Reset() drops every clock event
				Array.Clear (_resetApplied);
				Array.Clear (_twoCountEvents);
			}

			return op;
		}

		private Op Pick ()
		{
			var roll = rng.Next (10000);
			var timer = rng.Next (reference.Timers.Length);
			foreach (var (chance, make) in Table) {
				if ((roll -= chance[churn]) < 0) return make (this, timer);
			}

			return Step ();
		}

		private TimerConfig Config (int timer) => reference.Configs[timer];

		// Mostly the 1 to 4 cycles of an instruction, now and then up to the longest step
		// the lazy schedule is specified for
		private Op Step ()
		{
			var roll = rng.Next (100);
			return new Op (OpKind.Step, 0, roll < 70 ? rng.Next (4) : roll < 93 ? rng.Next (16) : roll < 97 ? rng.Next (TimerPeripheral.MaxStep) : TimerPeripheral.MaxStep - 1, 0);
		}

		// The fast prescalers come up more often: they are the ones that count
		private int Tccrb (int timer)
		{
			var roll = rng.Next (100);
			var cs = roll < 30 ? 1 : roll < 50 ? 2 : roll < 62 ? 3 : roll < 72 ? 4 : roll < 80 ? 5 : roll < 87 ? 6 : roll < 94 ? 7 : 0;
			return (rng.Next (256) & ~7) | cs;
		}

		// A write that finds the counter behind by the cycles of an interrupt entry, as the
		// first instruction of an interrupt handler does. Only for the writes that do not
		// change what the clocks of those cycles do: TIMSK, TIFR, TCNT and the buffered OCR
		// registers of the PWM modes.
		private Op LateWrite (int timer)
		{
			var config = Config (timer);
			var mode = (config.Bits == 16 ? TimerPeripheral.WgmModes16Bits : TimerPeripheral.WgmModes8Bit)[reference.Timers[timer].WGM];
			var op = rng.Next (mode.OCRUpdateMode == OcrUpdateMode.Immediate ? 3 : 6) switch {
				0 => new Op (OpKind.Write8, timer, config.TIMSK, rng.Next (256) & rng.Next (256)),
				1 => new Op (OpKind.Write8, timer, config.TIFR, rng.Next (256)),
				2 => Write (timer, config.TCNT),
				3 => Write (timer, config.OCRA),
				4 => Write (timer, config.OCRB),
				_ => Write (timer, config.OCRC != 0 ? config.OCRC : config.OCRA),
			};
			return op with { Kind = op.Kind == OpKind.Write16 ? OpKind.LateWrite16 : OpKind.LateWrite8, C = rng.Next (1, 4), D = rng.Next (4) };
		}

		// An edge on T0 or T1. Not on T0 while timer 0 drives OC0A or OC0B: they share port D
		// with T0, and a count that changes them makes GpioPort.UpdatePinRegister call
		// the timer again for the same edge, whatever the schedule.
		private Op Pin ()
		{
			var pin = rng.Next (4, 6);
			for (var i = 0; i < reference.Configs.Length; i++) {
				var config = reference.Configs[i];
				if (config.ExternalClockPin == pin && config.ExternalClockPort == config.ComparatorPortA &&
				    (reference.Timers[i].TCCRA & 0xf0) != 0) {
					return Step ();
				}
			}

			return new Op (OpKind.Pin, 0, pin, rng.Next (2));
		}

		private Op Write (int timer, int address)
		{
			var wide = Config (timer).Bits == 16;
			var max = wide ? 0xffff : 0xff;
			var divider = Config (timer).Dividers![reference.Timers[timer].CS];
			var value = rng.Next (11) switch {
				0 => 0,
				1 => rng.Next (4),
				2 => max - rng.Next (3),
				3 => reference.Timers[timer].TOP + rng.Next (-2, 3),
				4 or 5 => reference.Timers[timer].DebugTCNT + rng.Next (-3, 7),
				// The shortest period that is scheduled lazily
				6 => TimerPeripheral.MaxStep / Math.Max (divider, 1) + rng.Next (-1, 2),
				7 or 8 or 9 => rng.Next (wide ? 0x240 : 0x100),
				_ => rng.Next (max + 1),
			};
			return new Op (wide ? OpKind.Write16 : OpKind.Write8, timer, address, value & max);
		}
	}

	/// <summary>
	/// A CPU with ports B and D, the timers under test and a program that makes taking
	/// their interrupts safe.
	/// </summary>
	private sealed class Rig
	{
		public readonly AvrCpu Cpu;
		public readonly TimerConfig[] Configs;
		public readonly TimerPeripheral[] Timers;
		public readonly GpioPort PortD;

		// Every compare output change with its cycle, one list per pin: PB0..PB7, PD0..PD7
		private readonly List<(ulong Cycle, PinOverrideMode Mode)>[] _pins = new List<(ulong, PinOverrideMode)>[16];
		private readonly List<(ulong Cycle, uint Vector)> _interrupts = [];
		// How much of each log Difference() has found equal already
		private readonly int[] _compared = new int[17];
		private SwitchDecoder _decoder;

		public int InterruptsTaken => _interrupts.Count;

		public Rig (TimerConfig[] configs, bool eager, byte[]? firmware = null)
		{
			var program = new ushort[FlashWords];
			Array.Fill (program, RETI, 0, (int)SledStart);
			Cpu = firmware != null ? new AvrCpu (firmware, 256) : new AvrCpu (program, 256) { Pc = SledStart };
			Configs = configs;

			Watch (new GpioPort (Cpu, GpioPort.PortBConfig), 0);
			PortD = Watch (new GpioPort (Cpu, GpioPort.PortDConfig), 8);
			// Compare outputs drive their pins. The external clock inputs T0 and T1 are
			// driven from outside, so they do not follow the pull-up PORTD sets.
			Cpu.WriteData (DDRB, 0xff);
			Cpu.WriteData (DDRD, 0xcf);
			PortD.SetPinValue (4, false);
			PortD.SetPinValue (5, false);
			Timers = configs.Select (config => new TimerPeripheral (Cpu, config) { EagerScheduling = eager }).ToArray ();
		}

		private GpioPort Watch (GpioPort port, int firstPin)
		{
			var apply = port.TimerOverridePin;
			for (var pin = 0; pin < 8; pin++) _pins[firstPin + pin] = [];
			port.TimerOverridePin = (pin, mode) => {
				_pins[firstPin + pin].Add ((Cpu.Cycles, mode));
				apply (pin, mode);
			};
			return port;
		}

		/// <summary>
		/// Runs one instruction that takes <paramref name="extraCycles"/> longer than the NOP
		/// it is, and its Tick. When that Tick takes an interrupt, the instruction at the
		/// vector runs too, as a store can only be the first instruction after an interrupt
		/// entry if it sits in the vector table.
		/// </summary>
		public void Step (int extraCycles)
		{
			Cpu.Cycles += (ulong)extraCycles;
			if (Cpu.Pc >= FlashWords - 1) Cpu.Pc = SledStart;
			_decoder.Decode (Cpu);

			for (var taken = 1; Tick (); taken++) {
				if (taken == 8) {
					// A flag that is raised on every clock would never let the sled run again
					foreach (var config in Configs) Cpu.WriteData (config.TIMSK, 0);
				}

				_decoder.Decode (Cpu);
			}
		}

		/// <summary>Runs the instruction at the program counter and its Tick.</summary>
		public void Instruction ()
		{
			_decoder.Decode (Cpu);
			Tick ();
		}

		private bool Tick ()
		{
			var pc = Cpu.Pc;
			Cpu.Tick ();
			if (Cpu.Pc == pc) return false;
			_interrupts.Add ((Cpu.Cycles, Cpu.Pc));
			return true;
		}

		public int ReadTcnt (int timer)
		{
			var config = Configs[timer];
			int value = Cpu.ReadData (config.TCNT);
			return config.Bits == 16 ? value | Cpu.ReadData ((ushort)(config.TCNT + 1)) << 8 : value;
		}

		/// <returns>What the operation read, for the caller to compare</returns>
		public int Apply (Op op)
		{
			switch (op.Kind) {
				case OpKind.Step:
					Step (op.A);
					return 0;
				case OpKind.Run:
					for (var i = 0; i < op.A; i++) Step (op.B);
					return 0;
				case OpKind.ReadThenStep:
					Cpu.Cycles += (ulong)op.A;
					var read = ReadTcnt (op.Timer);
					Step (op.B);
					return read;
				case OpKind.CaptureThenStep:
					Cpu.Cycles += (ulong)op.A;
					Timers[op.Timer].TriggerCapture ();
					Step (op.B);
					return 0;
				case OpKind.LateWrite8:
				case OpKind.LateWrite16:
					Cpu.Cycles += (ulong)op.C;
					if (op.Kind == OpKind.LateWrite16) Cpu.WriteData ((ushort)(op.A + 1), (byte)(op.B >> 8));
					Cpu.WriteData ((ushort)op.A, (byte)op.B);
					Step (op.D);
					return 0;
				case OpKind.Write8:
					Cpu.WriteData ((ushort)op.A, (byte)op.B);
					return 0;
				case OpKind.Write16:
					Cpu.WriteData ((ushort)(op.A + 1), (byte)(op.B >> 8));
					Cpu.WriteData ((ushort)op.A, (byte)op.B);
					return 0;
				case OpKind.ReadTcnt:
					return ReadTcnt (op.Timer);
				case OpKind.ReadTifr:
					return Cpu.ReadData (Configs[op.Timer].TIFR);
				case OpKind.DebugTcnt:
					return Timers[op.Timer].DebugTCNT;
				case OpKind.Capture:
					Timers[op.Timer].TriggerCapture ();
					return 0;
				case OpKind.ResetTimer:
					Timers[op.Timer].Reset ();
					return 0;
				case OpKind.ResetCpu:
					Cpu.Reset ();
					Cpu.Pc = SledStart;
					return 0;
				case OpKind.Pin:
					PortD.SetPinValue ((byte)op.A, op.B != 0);
					return 0;
				default:
					throw new ArgumentOutOfRangeException (nameof (op));
			}
		}

		/// <summary>
		/// Names the first thing that is not the same on <paramref name="other"/>: cycles, PC,
		/// SREG, SP, any byte of the data memory (the registers of the timers and of the
		/// ports, TIFR and the stack among them), a compare output change or an interrupt
		/// taken.
		/// </summary>
		public string? Difference (Rig other)
		{
			if (Cpu.Cycles != other.Cpu.Cycles) return $"Cycles: {Cpu.Cycles} and {other.Cpu.Cycles}";
			if (Cpu.Pc != other.Cpu.Pc) return $"PC: 0x{Cpu.Pc:x} and 0x{other.Cpu.Pc:x}";
			if (Cpu.Sreg != other.Cpu.Sreg) return $"SREG: 0x{Cpu.Sreg:x2} and 0x{other.Cpu.Sreg:x2}";
			if (Cpu.Sp != other.Cpu.Sp) return $"SP: 0x{Cpu.Sp:x} and 0x{other.Cpu.Sp:x}";

			var data = Cpu.Mmio.Data;
			var otherData = other.Cpu.Mmio.Data;
			if (!data.AsSpan ().SequenceEqual (otherData)) {
				var address = Enumerable.Range (0, data.Length).First (i => data[i] != otherData[i]);
				return $"data memory at 0x{address:x2}: 0x{data[address]:x2} and 0x{otherData[address]:x2} at cycle {Cpu.Cycles}";
			}

			for (var pin = 0; pin < _pins.Length; pin++) {
				if (Same (_pins[pin], other._pins[pin], ref _compared[pin])) continue;
				return $"the compare output on P{"BD"[pin / 8]}{pin % 8}: {Tail (_pins[pin])} and {Tail (other._pins[pin])}";
			}

			return Same (_interrupts, other._interrupts, ref _compared[16])
				? null
				: $"the interrupts taken: {Tail (_interrupts)} and {Tail (other._interrupts)}";
		}

		private static bool Same<T> (List<T> log, List<T> other, ref int compared) where T : IEquatable<T>
		{
			if (log.Count != other.Count) return false;
			while (compared < log.Count && log[compared].Equals (other[compared])) compared++;
			return compared == log.Count;
		}

		private static string Tail<T> (List<T> log) => $"[{log.Count} entries, last {string.Join (" ", log.TakeLast (3))}]";
	}

	/// <summary>
	/// Counts, per timer, the instructions that ran in each waveform generation mode, with
	/// each clock select and with each compare output mode.
	/// </summary>
	private sealed class Coverage (TimerConfig[] configs)
	{
		private const int Enough = 2000;

		private readonly long[,] _wgm = new long[configs.Length, 16];
		private readonly long[,] _cs = new long[configs.Length, 8];
		private readonly long[,,] _com = new long[configs.Length, 3, 4];

		public void Count (Rig rig, int instructions)
		{
			for (var i = 0; instructions > 0 && i < configs.Length; i++) {
				var timer = rig.Timers[i];
				_cs[i, timer.CS] += instructions;
				if (timer.CS == 0) continue;
				_wgm[i, timer.WGM] += instructions;
				for (var channel = 0; channel < 3; channel++) _com[i, channel, (timer.TCCRA >> (6 - 2 * channel)) & 3] += instructions;
			}
		}

		private int Modes (int timer) => configs[timer].Bits == 16 ? 16 : 8;

		private int Channels (int timer) => configs[timer].OCRC != 0 ? 3 : 2;

		public string Report ()
		{
			var lines = new List<string> ();
			for (var i = 0; i < configs.Length; i++) {
				lines.Add ($"timer {i}, instructions per WGM: {string.Join (" ", Enumerable.Range (0, Modes (i)).Select (m => _wgm[i, m]))}");
				lines.Add ($"timer {i}, instructions per CS: {string.Join (" ", Enumerable.Range (0, 8).Select (cs => _cs[i, cs]))}");
				for (var channel = 0; channel < Channels (i); channel++) {
					lines.Add ($"timer {i}, instructions per COM{"ABC"[channel]}: {string.Join (" ", Enumerable.Range (0, 4).Select (com => _com[i, channel, com]))}");
				}
			}

			return string.Join ("\n", lines);
		}

		public void AssertEverythingWasReached ()
		{
			Assert.Multiple (() => {
				for (var i = 0; i < configs.Length; i++) {
					for (var mode = 0; mode < Modes (i); mode++) Assert.That (_wgm[i, mode], Is.GreaterThan (Enough), $"timer {i}, WGM {mode}");
					for (var cs = 0; cs < 8; cs++) Assert.That (_cs[i, cs], Is.GreaterThan (Enough), $"timer {i}, CS {cs}");
					for (var channel = 0; channel < Channels (i); channel++) {
						for (var com = 0; com < 4; com++) Assert.That (_com[i, channel, com], Is.GreaterThan (Enough), $"timer {i}, COM{"ABC"[channel]} {com}");
					}
				}
			});
		}
	}
}
