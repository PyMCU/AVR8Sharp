using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The three decode trees are written by hand. Every opcode, from identical pseudo-random states,
/// must leave the CPU in the same place whichever decoder ran it, and the production run loop must
/// do what Decode followed by Tick does.
/// </summary>
[TestFixture]
public class DecoderEquivalenceTests
{
	// A small data space keeps the per-state copy and compare cheap; 0x100 of it is registers and I/O
	private const int SramBytes = 256;
	private const int StatesPerOpcode = 6;

	private static readonly ushort[] TwoWordBases = [0x9000, 0x9200, 0x940c, 0x940e]; // LDS, STS, JMP, CALL
	private static readonly ushort[] TwoWordOperandBits = [0x01f0, 0x01f0, 0x01f1, 0x01f1];

	private static readonly InterruptConfig Irq = new (6, 0xfe, 1, 0xff, 1);

	[TestCase (64, AvrCore.Classic, Description = "16-bit PC, no RAMPZ, no EIND")]
	[TestCase (128, AvrCore.Classic, Description = "16-bit PC, RAMPZ, the PC wraps at 0xffff")]
	[TestCase (256, AvrCore.Classic, Description = "22-bit PC: three-byte return addresses, EIND")]
	[TestCase (128, AvrCore.Xmega, Description = "XCH, LAC, LAS and LAT execute")]
	public void All_Decoders_Agree_On_Every_Opcode (int flashKb, AvrCore core)
	{
		var flash = Flash (flashKb);
		Rig[] rigs = [new (flash, core), new (flash, core), new (flash, core)];
		var data = new byte[rigs[0].Cpu.Mmio.Data.Length];
		var compared = 0;
		var thrown = new Dictionary<string, int> ();

		for (var opcode = 0; opcode <= 0xffff; opcode++) {
			for (var s = 0; s < StatesPerOpcode; s++) {
				var seed = (ulong)flashKb << 40 | (ulong)core << 36 | (ulong)s << 16 | (uint)opcode;
				// State 0 runs the opcode from the last flash word: two-word instructions and skips read past
				// the end, and the PC wraps
				var state = State.Create (seed, (ushort)opcode, data, flash.Length, lastWord: s == 0);

				rigs[0].Run<SwitchDecoder> (state, data);
				rigs[1].Run<LutDecoder> (state, data);
				rigs[2].Run<NativeLutDecoder> (state, data);

				var diff = Rig.FirstDifference (rigs[0], rigs[1]) is { } d1 ? ("LutDecoder", d1)
					: Rig.FirstDifference (rigs[0], rigs[2]) is { } d2 ? ("NativeLutDecoder", d2) : default;
				if (diff != default)
					Assert.Fail ($"Opcode 0x{opcode:X4} (next word 0x{state.Next:X4}, PC 0x{state.Pc:X}), state seed 0x{seed:X}: " +
					             $"SwitchDecoder and {diff.Item1} differ first in {diff.Item2}");
				compared++;
				if (rigs[0].Thrown is { } e) thrown[e.GetType ().Name] = thrown.GetValueOrDefault (e.GetType ().Name) + 1;
			}
		}
		TestContext.Out.WriteLine ($"{compared} states, of which threw: {string.Join (", ", thrown.Select (t => $"{t.Key} {t.Value}"))}");
		Assert.That (compared, Is.EqualTo (0x10000 * StatesPerOpcode));
	}

	[TestCase (64)]
	[TestCase (256)]
	[Description ("RunUntil over one instruction equals Decode then Tick, with nothing due, a clock event due or an interrupt pending")]
	public void Run_Loop_Equals_Decode_Then_Tick_On_Every_Opcode (int flashKb)
	{
		var flash = Flash (flashKb);
		var stepped = new Rig (flash, AvrCore.Classic);
		var looped = new Rig (flash, AvrCore.Classic);
		var data = new byte[stepped.Cpu.Mmio.Data.Length];
		var ticks = new int[3];

		for (var opcode = 0; opcode <= 0xffff; opcode++) {
			var seed = 0xf00dUL << 40 | (ulong)flashKb << 20 | (uint)opcode;
			var state = State.Create (seed, (ushort)opcode, data, flash.Length, lastWord: (opcode & 7) == 0);
			var pending = (int)(seed * 0x9e3779b97f4a7c15UL >> 62) % 3;
			ticks[pending]++;

			stepped.Run<NativeLutDecoder> (state, data, pending, tick: true);
			looped.RunLoop (state, data, pending);

			if (Rig.FirstDifference (stepped, looped) is { } diff)
				Assert.Fail ($"Opcode 0x{opcode:X4} (next word 0x{state.Next:X4}, PC 0x{state.Pc:X}), state seed 0x{seed:X}, " +
				             $"{(pending == 0 ? "nothing due" : pending == 1 ? "clock event due" : "interrupt pending")}: " +
				             $"Decode + Tick and RunUntil differ first in {diff}");
		}
		Assert.That (ticks, Has.All.GreaterThan (10_000));
	}

	[Test]
	[Description ("On Mono the native table is rewritten with the compiled code of each handler. The same rewrite here must leave every opcode on its handler")]
	public void Native_Table_Rewritten_With_Compiled_Code_Still_Agrees ()
	{
		NativeLutDecoder.UseCompiledCode ();
		All_Decoders_Agree_On_Every_Opcode (64, AvrCore.Classic);
	}

	// Flash filled with a fixed pattern so LPM and ELPM read something other than zero
	private static ushort[] Flash (int flashKb)
	{
		var flash = new ushort[flashKb * 512];
		var rng = new SplitMix (0x5eed);
		for (var i = 0; i < flash.Length; i++) flash[i] = (ushort)rng.Next ();
		return flash;
	}

	private readonly record struct State (uint Pc, ushort Opcode, ushort Next, ulong Cycles, int StackLowLimit, bool LastWord)
	{
		public static State Create (ulong seed, ushort opcode, byte[] data, int flashWords, bool lastWord)
		{
			var rng = new SplitMix (seed);
			rng.Fill (data);
			// SP and X, Y, Z point into the data space most of the time, anywhere the rest; SP is
			// sometimes at the top, where the stack is empty
			foreach (var at in (ReadOnlySpan<int>)[26, 28, 30, 93]) {
				var choice = rng.Below (8);
				if (choice == 0) continue;
				var value = at == 93 && choice == 1 ? data.Length - 1 : 0x100 + rng.Below (data.Length - 0x100);
				data[at] = (byte)value;
				data[at + 1] = (byte)(value >> 8);
			}
			var sp = data[93] | data[94] << 8;
			// RAMPZ and EIND within the flash most of the time
			var flashPages = Math.Max (1, flashWords * 2 >> 16);
			if (rng.Below (4) != 0) data[0x5b] = (byte)rng.Below (flashPages);
			if (rng.Below (4) != 0) data[0x5c] = (byte)rng.Below (Math.Max (1, flashWords >> 16));

			var pc = lastWord ? (uint)flashWords - 1 : (uint)rng.Below (flashWords - 1);
			var r = (ushort)rng.Next ();
			var next = rng.Below (4) switch {
				0 => (ushort)rng.Below (data.Length), // an address LDS/STS can reach, and a one-word opcode (NOP, MOVW)
				1 => (ushort)(TwoWordBases[r & 3] | r & TwoWordOperandBits[r & 3]),
				_ => r,
			};
			return new State (pc, opcode, next, rng.Next () >> 24, rng.Below (4) switch {
				0 => 0x100,
				1 => sp - rng.Below (4), // a push of one, two or three bytes lands right on the limit
				_ => 0,
			}, lastWord);
		}
	}

	private sealed class Rig
	{
		public readonly AvrCpu Cpu;
		private readonly ushort[] _flash;
		private readonly Action _clockEvent;
		private AVR8Sharp.Core.ClockEventHandle _clockEventHandle;
		private Exception? _thrown;
		public Exception? Thrown => _thrown;
		private int _breaks, _sleeps, _watchdogs, _clockEvents, _dispatches;

		public Rig (ushort[] flash, AvrCore core)
		{
			Cpu = new AvrCpu (flash, SramBytes) { Core = core };
			_flash = flash;
			Cpu.OnBreakpoint += _ => _breaks++;
			Cpu.OnSleep += _ => _sleeps++;
			Cpu.OnWatchdogReset = () => _watchdogs++;
			Cpu.OnInterruptDispatch += (_, _) => _dispatches++;
			_clockEvent = () => _clockEvents++;
		}

		private void Load (State state, byte[] data, int pending)
		{
			data.AsSpan ().CopyTo (Cpu.Mmio.Data);
			Cpu._sregArith = (byte)(data[95] & 0x3f);
			Cpu.Pc = state.Pc;
			Cpu.Cycles = state.Cycles;
			Cpu.StackLowLimit = state.StackLowLimit;
			Cpu._nextEventCycle = ulong.MaxValue;
			Cpu.SetProgramWord ((int)state.Pc, state.Opcode);
			if (!state.LastWord) Cpu.SetProgramWord ((int)state.Pc + 1, state.Next);
			_thrown = null;
			_breaks = _sleeps = _watchdogs = _clockEvents = _dispatches = 0;
			if (pending == 1) _clockEventHandle = Cpu.ScheduleClockEvent (_clockEvent, 1);
			if (pending == 2) Cpu.QueueInterrupt (Irq);
		}

		public void Run<TDecoder> (State state, byte[] data, int pending = 0, bool tick = false)
			where TDecoder : struct, IInstructionDecoder
		{
			Load (state, data, pending);
			try {
				default (TDecoder).Decode (Cpu);
				if (tick) Cpu.Tick ();
			}
			catch (Exception e) {
				_thrown = e;
			}
			Restore (state);
		}

		public void RunLoop (State state, byte[] data, int pending)
		{
			Load (state, data, pending);
			try {
				var executed = new NativeLutDecoder ().RunUntil (Cpu, Cpu.Cycles + 1);
				if (executed != 1) throw new InvalidOperationException ($"RunUntil ran {executed} instructions");
			}
			catch (Exception e) {
				_thrown = e;
			}
			Restore (state);
		}

		// Puts back the two flash words and drops what is still queued, so every state starts from the same flash
		private void Restore (State state)
		{
			Cpu.SetProgramWord ((int)state.Pc, _flash[state.Pc]);
			if (!state.LastWord) Cpu.SetProgramWord ((int)state.Pc + 1, _flash[state.Pc + 1]);
			Cpu.CancelClockEvent (_clockEventHandle);
			Cpu.ClearInterrupt (Irq, false);
		}

		public static string? FirstDifference (Rig a, Rig b)
		{
			if (a._thrown?.GetType () != b._thrown?.GetType ())
				return $"the exception: {a._thrown?.GetType ().Name ?? "none"} vs {b._thrown?.GetType ().Name ?? "none"}";
			if (a._thrown?.Message != b._thrown?.Message)
				return $"the exception message: \"{a._thrown?.Message}\" vs \"{b._thrown?.Message}\"";
			var (x, y) = (a.Cpu, b.Cpu);
			if (x.Pc != y.Pc) return $"PC: 0x{x.Pc:X} vs 0x{y.Pc:X}";
			if (x.Cycles != y.Cycles) return $"Cycles: {x.Cycles} vs {y.Cycles}";
			var (sx, sy) = ((x.Mmio.Data[95] & 0xc0) | x._sregArith, (y.Mmio.Data[95] & 0xc0) | y._sregArith);
			if (sx != sy) return $"SREG: 0x{sx:X2} vs 0x{sy:X2}";
			var (px, py) = (x.Mmio.Data[93] | x.Mmio.Data[94] << 8, y.Mmio.Data[93] | y.Mmio.Data[94] << 8);
			if (px != py) return $"SP: 0x{px:X4} vs 0x{py:X4}";
			var common = x.Mmio.Data.AsSpan ().CommonPrefixLength (y.Mmio.Data);
			if (common != x.Mmio.Data.Length)
				return $"data[0x{common:X}]: 0x{x.Mmio.Data[common]:X2} vs 0x{y.Mmio.Data[common]:X2}";
			if (x._nextEventCycle != y._nextEventCycle)
				return $"the next event cycle (interrupt hold): {x._nextEventCycle} vs {y._nextEventCycle}";
			if (x._nextInterrupt != y._nextInterrupt) return $"the next interrupt: {x._nextInterrupt} vs {y._nextInterrupt}";
			if ((a._breaks, a._sleeps, a._watchdogs) != (b._breaks, b._sleeps, b._watchdogs))
				return $"BREAK/SLEEP/WDR hooks: {(a._breaks, a._sleeps, a._watchdogs)} vs {(b._breaks, b._sleeps, b._watchdogs)}";
			if ((a._clockEvents, a._dispatches) != (b._clockEvents, b._dispatches))
				return $"clock events/interrupt dispatches: {(a._clockEvents, a._dispatches)} vs {(b._clockEvents, b._dispatches)}";
			return null;
		}
	}

	private struct SplitMix (ulong seed)
	{
		private ulong _state = seed;

		public ulong Next ()
		{
			var z = _state += 0x9e3779b97f4a7c15UL;
			z = (z ^ z >> 30) * 0xbf58476d1ce4e5b9UL;
			z = (z ^ z >> 27) * 0x94d049bb133111ebUL;
			return z ^ z >> 31;
		}

		public int Below (int bound) => (int)(Next () % (uint)bound);

		public void Fill (Span<byte> bytes)
		{
			for (var i = 0; i < bytes.Length; i += 8) {
				var v = Next ();
				for (var j = i; j < Math.Min (i + 8, bytes.Length); j++, v >>= 8) bytes[j] = (byte)v;
			}
		}
	}
}
