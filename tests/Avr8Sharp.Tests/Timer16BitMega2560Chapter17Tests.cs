using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;
using T = Avr8Sharp.Tests.Timer16BitMega2560Chapter17FirmwareCycle.T;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega2560 (2549Q) chapter 17, 16-bit Timer/Counter1, 3, 4 and 5: the statements that give no clock cycle (the mode
/// table, the compare output tables, the waveforms, frequencies and extreme values, the flags, the capture unit, the
/// compare output unit and the OCnx pins with their override rows of chapter 13), each on the four timers and, where it
/// is about a compare channel, on each of A, B and C. The ATmega2560 configs of the core, written and stepped by the host.
/// </summary>
[TestFixture]
public class Timer16BitMega2560Chapter17
{
	private static readonly T[] Timers = Timer16BitMega2560Chapter17FirmwareCycle.Timers;

	private sealed class Rig
	{
		public readonly AvrCpu Cpu = new (new ushort[0x400], 8192);
		private readonly Dictionary<int, GpioPort> _ports = new ();

		public Rig ()
		{
			foreach (var c in new[] { GpioPort.Mega2560PortBConfig, GpioPort.Mega2560PortDConfig, GpioPort.Mega2560PortEConfig,
				         GpioPort.Mega2560PortHConfig, GpioPort.Mega2560PortLConfig })
				_ports[c.PORT] = new GpioPort (Cpu, c);
			foreach (var c in new[] { TimerPeripheral.Mega2560Timer0Config, TimerPeripheral.Mega2560Timer1Config,
				         TimerPeripheral.Mega2560Timer3Config, TimerPeripheral.Mega2560Timer4Config, TimerPeripheral.Mega2560Timer5Config })
				_ = new TimerPeripheral (Cpu, c);
		}

		public GpioPort Port (int portAddress) => _ports[portAddress];

		public void Step (int n = 1)
		{
			for (var i = 0; i < n; i++) {
				Cpu.Cycles++;
				Cpu.Tick ();
			}
		}

		public void W (int a, int v) => Cpu.WriteData ((ushort)a, (byte)v);
		public int R (int a) => Cpu.ReadData ((ushort)a);
		public void W16 (int low, int v) { W (low + 1, v >> 8); W (low, v); }
		public int R16 (int low) { var l = R (low); return R (low + 1) << 8 | l; }
	}

	private static int Tifr (T t) => t.TifrIo + 0x20;
	private static int Timsk (T t) => t.N == 1 ? 0x6f : 0x6e + t.N;
	private static int Bit (T t, int ch) => t.OcBit + ch;
	private static int ComBits (int ch, int com) => com << (6 - 2 * ch);
	private static PinState Pin (Rig rig, T t, int ch) => rig.Port (t.Port).GetPinState ((byte)Bit (t, ch));

	// The mode with ICRn = icr (written in mode 14, where it can be) and OCRnA = ocra (in mode 0, unbuffered); COM bits kept
	private static void Mode (Rig rig, T t, int mode, int icr = -1, int ocra = -1, int cs = 1)
	{
		var com = rig.Cpu.Mmio.Data[t.Tccra] & 0xfc;
		if (ocra >= 0) {
			rig.W (t.Tccra, com);
			rig.W (t.Tccrb, 0);
			rig.W16 (t.Ocr (0), ocra);
		}
		if (icr >= 0) {
			rig.W (t.Tccra, com | 2);
			rig.W (t.Tccrb, 0x18);
			rig.W16 (t.Icr, icr);
		}
		rig.W (t.Tccra, com | mode & 3);
		rig.W (t.Tccrb, (mode & 0xc) << 1 | cs);
	}

	private static IEnumerable<TestCaseData> PerTimer (params object[][] rows)
	{
		foreach (var t in Timers)
			foreach (var row in rows)
				yield return new TestCaseData (new object[] { t }.Concat (row).ToArray ());
	}

	private static IEnumerable<TestCaseData> PerChannel (params object[][] rows)
	{
		foreach (var t in Timers)
			for (var ch = 0; ch < 3; ch++)
				foreach (var row in rows)
					yield return new TestCaseData (new object[] { t, ch }.Concat (row).ToArray ());
	}

	private static readonly int[] PwmModes = [1, 2, 3, 5, 6, 7, 8, 9, 10, 11, 14, 15];
	private static bool OcrnaIsTop (int mode) => mode is 4 or 9 or 11 or 15;

	// ── Table 17-6, 17.4, 17.5 ──────────────────────────────────────────────

	private static IEnumerable<TestCaseData> ClockSelectCases () => PerTimer ([0, 0], [1, 1], [2, 8], [3, 64], [4, 256], [5, 1024]);

	[TestCaseSource (nameof (ClockSelectCases))]
	[Description ("Table 17-6, CSn2:0: 0 \"No clock source. (Timer/Counter stopped)\", 1 clk_I/O/1, 2 /8, 3 /64, 4 /256, 5 /1024; " +
	              "17.5: \"Depending on the mode of operation used, the counter is cleared, incremented, or decremented at each " +
	              "timer clock\", \"When no clock source is selected (CSn2:0 = 0) the timer is stopped\": TCNTn moves by one every " +
	              "N cycles, or never")]
	public void ClockSelectTable (T t, int cs, int n)
	{
		var rig = new Rig ();
		rig.W (t.Tccrb, cs);
		var changes = new List<ulong> ();
		var last = rig.R16 (t.Tcnt);
		for (var i = 0; i < 5 * Math.Max (n, 400); i++) {
			rig.Step ();
			var now = rig.R16 (t.Tcnt);
			if (now != last) {
				Assert.That (now, Is.EqualTo (last + 1), "one count per timer clock");
				changes.Add (rig.Cpu.Cycles);
			}
			last = now;
		}
		if (n == 0) Assert.That (changes, Is.Empty);
		else Assert.That (changes.Zip (changes.Skip (1), (a, b) => (int)(b - a)).ToList (), Has.Count.GreaterThan (2).And.All.EqualTo (n));
	}

	// ── Table 17-1, Table 17-2 ──────────────────────────────────────────────

	private static IEnumerable<TestCaseData> TopCases () => PerTimer ([0, 0xffff], [1, 0xff], [2, 0x1ff], [3, 0x3ff], [4, 300],
		[5, 0xff], [6, 0x1ff], [7, 0x3ff], [8, 200], [9, 300], [10, 200], [11, 300], [12, 200], [14, 200], [15, 300]);

	[TestCaseSource (nameof (TopCases))]
	[Description ("Table 17-1: BOTTOM 0x0000, MAX 0xFFFF, TOP \"one of the fixed values: 0x00FF, 0x01FF, or 0x03FF, or ... the value " +
	              "stored in the OCRnA or ICRn Register\"; Table 17-2, TOP column (OCRnA = 300, ICRn = 200); 17.9.1: in normal mode " +
	              "\"The counter simply overruns when it passes its maximum 16-bit value (MAX = 0xFFFF) and then restarts from the " +
	              "BOTTOM (0x0000)\": the counter runs between 0 and TOP")]
	public void ModeTableTopColumn (T t, int mode, int top)
	{
		var rig = new Rig ();
		Mode (rig, t, mode, icr: 200, ocra: 300);
		if (mode == 0) rig.W16 (t.Tcnt, 0xff00);
		int max = 0, min = 0xffff;
		for (var i = 0; i < 2300; i++) {
			rig.Step ();
			var v = rig.R16 (t.Tcnt);
			max = Math.Max (max, v);
			min = Math.Min (min, v);
		}
		Assert.That ((max, min), Is.EqualTo ((top, 0)));
	}

	private static IEnumerable<TestCaseData> TovCases () => PerTimer ([1, 1], [2, 1], [3, 1], [5, 0], [6, 0], [7, 0], [8, 1], [9, 1],
		[10, 1], [11, 1], [14, 0], [15, 0]);

	[TestCaseSource (nameof (TovCases))]
	[Description ("Table 17-2, TOVn Flag Set on: BOTTOM in modes 1-3 and 8-11, TOP in modes 5-7, 14 and 15 (17.9.3: \"set each time " +
	              "the counter reaches TOP\", 17.9.4: \"each time the counter reaches BOTTOM\"). The counter read on the cycle TOVn " +
	              "rises: 1 as it leaves BOTTOM, 0 after TOP")]
	public void ModeTableTovColumn (T t, int mode, int tcntAtTov)
	{
		var rig = new Rig ();
		Mode (rig, t, mode, icr: 200, ocra: 300);
		while ((rig.Cpu.Mmio.Data[Tifr (t)] & 1) == 0) rig.Step ();
		rig.W (Tifr (t), 1);
		while ((rig.Cpu.Mmio.Data[Tifr (t)] & 1) == 0) rig.Step ();
		Assert.That (rig.R16 (t.Tcnt), Is.EqualTo (tcntAtTov));
	}

	private static IEnumerable<TestCaseData> CtcTovCases () => PerTimer ([4], [12]);

	[TestCaseSource (nameof (CtcTovCases))]
	[Description ("Table 17-2, TOVn Flag Set on MAX in modes 4 and 12; 17.9.2: \"the TOVn Flag is set in the same timer clock cycle " +
	              "that the counter counts from MAX to 0x0000\", with TOP below the counter, and not at TOP")]
	public void CtcSetsTovnFromMaxOnly (T t, int mode)
	{
		var rig = new Rig ();
		Mode (rig, t, mode, icr: 200, ocra: 200);
		for (var i = 0; i < 1000; i++) rig.Step ();
		Assert.That (rig.Cpu.Mmio.Data[Tifr (t)] & 1, Is.Zero, "no TOVn at TOP");
		rig.W16 (t.Tcnt, 0xfff0);
		while (rig.R16 (t.Tcnt) != 0xffff) rig.Step ();
		Assert.That (rig.Cpu.Mmio.Data[Tifr (t)] & 1, Is.Zero);
		rig.Step ();
		Assert.Multiple (() => {
			Assert.That (rig.R16 (t.Tcnt), Is.Zero);
			Assert.That (rig.Cpu.Mmio.Data[Tifr (t)] & 1, Is.EqualTo (1));
		});
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("17.9.1: \"In this mode the counting direction is always up (incrementing), and no counter clear is performed\"; " +
	              "\"The TOVn Flag in this case behaves like a 17th bit, except that it is only set, not cleared\": after the wrap " +
	              "the counter counts on from 0 and TOVn stays set")]
	public void NormalModeTovnIsOnlySet (T t)
	{
		var rig = new Rig ();
		rig.W16 (t.Tcnt, 0xfff0);
		rig.W (t.Tccrb, 1);
		rig.Step (20);
		var after = rig.R16 (t.Tcnt);
		rig.Step (300);
		Assert.Multiple (() => {
			Assert.That (after, Is.InRange (1, 10));
			Assert.That (rig.R16 (t.Tcnt), Is.EqualTo (after + 300));
			Assert.That (rig.Cpu.Mmio.Data[Tifr (t)] & 1, Is.EqualTo (1));
		});
	}

	private static IEnumerable<TestCaseData> UpdateCases ()
	{
		foreach (var t in Timers)
			for (var ch = 0; ch < 3; ch++)
				foreach (var mode in new[] { 0, 4, 12, 1, 2, 3, 10, 11, 5, 6, 7, 14, 15, 8, 9 }) {
					if (ch == 0 && OcrnaIsTop (mode)) continue;
					var kind = mode is 0 or 4 or 12 ? "Immediate" : mode is 1 or 2 or 3 or 10 or 11 ? "Top" : "Bottom";
					yield return new TestCaseData (t, ch, mode, kind).SetName ($"{t}Mode{mode}Ocrn{Ch (ch)}Update{kind}");
				}
	}

	private static string Ch (int ch) => "ABC"[ch].ToString ();

	// Steps until OCFnx rises; returns the count on that cycle
	private static int CountAtNextFlag (Rig rig, T t, int ch)
	{
		rig.W (Tifr (t), 0x2f);
		for (var i = 0; i < 5000 && (rig.Cpu.Mmio.Data[Tifr (t)] & (2 << ch)) == 0; i++) rig.Step ();
		return rig.R16 (t.Tcnt);
	}

	[TestCaseSource (nameof (UpdateCases))]
	[Description ("Table 17-2, Update of OCRnx at: Immediate (0, 4, 12), TOP (1-3, 10, 11), BOTTOM (5-7, 8, 9, 14, 15); 17.7: \"The " +
	              "OCRnx Register is double buffered when using any of the twelve Pulse Width Modulation (PWM) modes. For the " +
	              "Normal and Clear Timer on Compare (CTC) modes of operation, the double buffering is disabled\"; \"When the " +
	              "double buffering is enabled, the CPU has access to the OCRnx Buffer Register, and if double buffering is " +
	              "disabled the CPU will access the OCRnx directly\". OCRnx = 150 changed to 100 at TCNTn = 50 counting up: it " +
	              "reads 100 at once; the next match is at 100 (immediate) or still at 150; then at 100 on the way down (TOP), or " +
	              "still at 150 on the way down and at 100 from BOTTOM on (phase and frequency correct), or at 100 after BOTTOM " +
	              "(fast PWM)")]
	public void ModeTableUpdateColumn (T t, int ch, int mode, string kind)
	{
		var rig = new Rig ();
		rig.W16 (t.Ocr (ch), 150);
		Mode (rig, t, mode, icr: 200, ocra: OcrnaIsTop (mode) ? 300 : -1);
		while (rig.R16 (t.Tcnt) != 50) rig.Step ();
		rig.W16 (t.Ocr (ch), 100);
		Assert.That (rig.R16 (t.Ocr (ch)), Is.EqualTo (100), "the CPU reads what it wrote");
		var first = CountAtNextFlag (rig, t, ch);
		if (kind == "Immediate") {
			Assert.That (first, Is.EqualTo (101));
			return;
		}
		Assert.That (first, Is.EqualTo (151), "the old value on the way up");
		var second = CountAtNextFlag (rig, t, ch);
		if (mode is 5 or 6 or 7 or 14 or 15) Assert.That (second, Is.EqualTo (101), "the new value after BOTTOM");
		else if (kind == "Top") Assert.That (second, Is.EqualTo (99), "the new value on the way down");
		else {
			Assert.That (second, Is.EqualTo (149), "the old value on the way down");
			Assert.That (CountAtNextFlag (rig, t, ch), Is.EqualTo (101), "the new value from BOTTOM");
		}
	}

	// ── Flags and vectors (17.6, 17.7, 17.11.33-40) ─────────────────────────

	private static IEnumerable<TestCaseData> FlagCases () => PerTimer ([0, "TOVn"], [1, "OCFnA"], [2, "OCFnB"], [3, "OCFnC"], [5, "ICFn"]);

	// All five flags set: OCRnA/B/C = 3, TCNTn from 0xFFF8 past the wrap and 3, an ICPn edge
	private static Rig AllFlagsSet (T t)
	{
		var rig = new Rig ();
		for (var ch = 0; ch < 3; ch++) rig.W16 (t.Ocr (ch), 3);
		rig.W16 (t.Tcnt, 0xfff8);
		rig.W (t.Tccrb, 0x41);
		rig.Step (20);
		rig.Port (t.IcpPort).SetPinValue ((byte)t.IcpBit, true);
		rig.Step (10);
		Assert.That (rig.Cpu.Mmio.Data[Tifr (t)], Is.EqualTo (0x2f), "TOVn, OCFnA, OCFnB, OCFnC and ICFn set");
		return rig;
	}

	[TestCaseSource (nameof (FlagCases))]
	[Description ("17.6, 17.7, 17.11.40: each of ICFn, OCFnC, OCFnB, OCFnA and TOVn \"can be cleared by writing a logic one to its " +
	              "bit location\": a zero written leaves all five, a one clears that flag and leaves the other four")]
	public void FlagClearedByWritingOneToIt (T t, int bit, string name)
	{
		var rig = AllFlagsSet (t);
		rig.W (Tifr (t), 0);
		Assert.That (rig.Cpu.Mmio.Data[Tifr (t)], Is.EqualTo (0x2f), "zero written");
		rig.W (Tifr (t), 1 << bit);
		Assert.That (rig.Cpu.Mmio.Data[Tifr (t)], Is.EqualTo (0x2f & ~(1 << bit)), name);
	}

	[TestCaseSource (nameof (FlagCases))]
	[Description ("17.11.36: \"When this bit is written to one, and the I-flag in the Status Register is set (interrupts globally " +
	              "enabled), the ... interrupt is enabled. The corresponding Interrupt Vector ... is executed when the ... Flag, " +
	              "located in TIFRn, is set\"; 17.11.40: the flag \"is automatically cleared when the ... Interrupt Vector is " +
	              "executed\". With only that TIMSKn bit set the CPU takes the vector of Table 14-1 and the flag is cleared, the " +
	              "other four stay; with the TIMSKn bit clear, or the I-flag clear, no vector is taken")]
	public void FlagRequestsItsVectorAndIsClearedByIt (T t, int bit, string name)
	{
		var vectors = new Dictionary<int, int[]> {
			[1] = [0x28, 0x22, 0x24, 0x26, 0, 0x20], [3] = [0x46, 0x40, 0x42, 0x44, 0, 0x3e],
			[4] = [0x5a, 0x54, 0x56, 0x58, 0, 0x52], [5] = [0x64, 0x5e, 0x60, 0x62, 0, 0x5c],
		};
		uint RunFor (Rig rig, int steps)
		{
			var pc = rig.Cpu.Pc;
			for (var i = 0; i < steps && rig.Cpu.Pc == pc; i++) rig.Step ();
			return rig.Cpu.Pc;
		}

		var masked = AllFlagsSet (t);
		masked.W (Timsk (t), 0x2f & ~(1 << bit));
		masked.W (t.Tccrb, 0);
		masked.W (Tifr (t), 0x2f & ~(1 << bit));
		masked.Cpu.Mmio.Data[0x5f] = 0x80;
		var noI = AllFlagsSet (t);
		noI.W (Timsk (t), 1 << bit);
		var taken = AllFlagsSet (t);
		taken.W (t.Tccrb, 0);
		taken.W (Timsk (t), 1 << bit);
		taken.Cpu.Mmio.Data[0x5f] = 0x80;
		var startMasked = masked.Cpu.Pc;
		var startNoI = noI.Cpu.Pc;
		Assert.Multiple (() => {
			Assert.That (RunFor (masked, 50), Is.EqualTo (startMasked), "TIMSKn bit clear");
			Assert.That (RunFor (noI, 50), Is.EqualTo (startNoI), "I-flag clear");
			Assert.That (RunFor (taken, 50), Is.EqualTo ((uint)vectors[t.N][bit]), "the vector");
			Assert.That (taken.Cpu.Mmio.Data[Tifr (t)], Is.EqualTo (0x2f & ~(1 << bit)), $"{name} cleared by the vector, the others kept");
		});
	}

	// ── 17.7.1, 17.11.9 Force Output Compare ────────────────────────────────

	private static IEnumerable<TestCaseData> ForceCases () => PerChannel ([0], [4], [12]);

	[TestCaseSource (nameof (ForceCases))]
	[Description ("17.7.1: \"In non-PWM Waveform Generation modes, the match output of the comparator can be forced by writing a one " +
	              "to the Force Output Compare (FOCnx) bit. Forcing compare match will not set the OCFnx Flag or reload/clear the " +
	              "timer, but the OCnx pin will be updated as if a real compare match had occurred\"; 17.11.9: \"it is the value " +
	              "present in the COMnx1:0 bits that determine the effect of the forced compare\", \"A FOCnA/FOCnB/FOCnC strobe " +
	              "will not generate any interrupt nor will it clear the timer in Clear Timer on Compare Match (CTC) mode using " +
	              "OCRnA as TOP\"; Table 17-3: 3 sets, 2 clears, 1 toggles. Modes 0, 4 and 12, the timer running at clk/1 with " +
	              "OCRnA = ICRn = 1000 and TCNTn at 50")]
	public void ForceFollowsTheCompareOutputTable (T t, int ch, int mode)
	{
		var rig = new Rig ();
		rig.W (t.Ddr, 1 << Bit (t, ch));
		Mode (rig, t, mode, icr: 1000, ocra: 1000);
		rig.W16 (t.Ocr (ch), 1000);
		while (rig.R16 (t.Tcnt) != 50) rig.Step ();
		rig.W (Tifr (t), 0x2f);
		var levels = new List<PinState> ();
		foreach (var com in new[] { 3, 2, 1, 1 }) {
			rig.W (t.Tccra, ComBits (ch, com) | mode & 3);
			rig.W (t.Tccrc, 0x80 >> ch);
			levels.Add (Pin (rig, t, ch));
		}
		rig.Step ();
		Assert.Multiple (() => {
			Assert.That (levels, Is.EqualTo (new[] { PinState.High, PinState.Low, PinState.High, PinState.Low }), "set, clear, toggle, toggle");
			Assert.That (rig.Cpu.Mmio.Data[Tifr (t)] & 0x2e, Is.Zero, "no flag");
			Assert.That (rig.R16 (t.Tcnt), Is.GreaterThan (50), "the counter is not cleared");
			Assert.That (rig.Cpu.Mmio.Data[t.Tccrc], Is.Zero, "the strobes read as zero");
		});
	}

	private static IEnumerable<TestCaseData> PwmForceCases () => PerTimer (PwmModes.Select (m => new object[] { m }).ToArray ());

	[TestCaseSource (nameof (PwmForceCases))]
	[Description ("17.11.9: \"The FOCnA/FOCnB/FOCnC bits are only active when the WGMn3:0 bits specifies a non-PWM mode\": in every " +
	              "PWM mode, with COMnA/B/C1:0 = 3 and the timer stopped, a strobe of all three leaves OCnA, OCnB and OCnC at 0, on " +
	              "the pins and in the OCnx registers (seen once the mode is normal again)")]
	public void ForceDoesNothingInThePwmModes (T t, int mode)
	{
		var rig = new Rig ();
		rig.W (t.Ddr, 7 << t.OcBit);
		rig.W (t.Tccra, 0xfc | mode & 3);
		rig.W (t.Tccrb, (mode & 0xc) << 1);
		rig.W (t.Tccrc, 0xe0);
		var pwm = Enumerable.Range (0, 3).Select (ch => Pin (rig, t, ch)).ToArray ();
		rig.W (t.Tccra, 0xfc);
		rig.W (t.Tccrb, 0);
		var normal = Enumerable.Range (0, 3).Select (ch => Pin (rig, t, ch)).ToArray ();
		Assert.That (pwm.Concat (normal), Is.All.EqualTo (PinState.Low));
	}

	// ── 17.7.2, 17.7.3 ──────────────────────────────────────────────────────

	private static IEnumerable<TestCaseData> BlockCases () => PerChannel ([5, false], [4, true]);

	[TestCaseSource (nameof (BlockCases))]
	[Description ("17.7.2: \"All CPU writes to the TCNTn Register will block any compare match that occurs in the next timer clock " +
	              "cycle, even when the timer is stopped. This feature allows OCRnx to be initialized to the same value as TCNTn " +
	              "without triggering an interrupt when the Timer/Counter clock is enabled\": OCRnx = 5, TCNTn = 5 written while " +
	              "stopped, then clk/1: no OCFnx; TCNTn = 4 written: OCFnx")]
	public void TcntWriteBlocksTheNextMatchEvenStopped (T t, int ch, int tcnt, bool flag)
	{
		var rig = new Rig ();
		rig.W16 (t.Ocr (ch), 5);
		rig.W16 (t.Tcnt, tcnt);
		rig.Step (5);
		rig.W (Tifr (t), 0x2f);
		rig.W (t.Tccrb, 1);
		rig.Step (10);
		Assert.That (rig.Cpu.Mmio.Data[Tifr (t)] & (2 << ch), Is.EqualTo (flag ? 2 << ch : 0));
	}

	private static IEnumerable<TestCaseData> VariableTopCases () => PerTimer ([8], [9], [10], [11], [14], [15]);

	[TestCaseSource (nameof (VariableTopCases))]
	[Description ("17.7.3: \"Do not write the TCNTn equal to TOP in PWM modes with variable TOP values. The compare match for the TOP " +
	              "will be ignored and the counter will continue to 0xFFFF\": TOP = 100 (ICRn or OCRnA), TCNTn = 100 written, the " +
	              "counter reaches 0xFFFF")]
	public void TcntWrittenEqualToVariableTopRunsToMax (T t, int mode)
	{
		var rig = new Rig ();
		Mode (rig, t, mode, icr: 100, ocra: 100);
		rig.Step (30);
		rig.W16 (t.Tcnt, 100);
		var max = 0;
		for (var i = 0; i < 65600 && max < 0xffff; i++) { rig.Step (); max = Math.Max (max, rig.R16 (t.Tcnt)); }
		Assert.That (max, Is.EqualTo (0xffff));
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("17.7.3: \"do not write the TCNTn value equal to BOTTOM when the counter is downcounting\"; the datasheet names no " +
	              "outcome; the project follows a measurement on an ATmega328P (docs/compat/index.md, \"What was measured on a chip " +
	              "stands\"): written 0 while counting down in mode 10, the counter counts up from BOTTOM")]
	public void TcntWrittenToBottomWhileDowncountingCountsUp (T t)
	{
		var rig = new Rig ();
		Mode (rig, t, 10, icr: 100);
		while (rig.R16 (t.Tcnt) != 100) rig.Step ();
		while (rig.R16 (t.Tcnt) != 50) rig.Step ();
		rig.W16 (t.Tcnt, 0);
		var seen = new List<int> ();
		for (var i = 0; i < 5; i++) { rig.Step (); seen.Add (rig.R16 (t.Tcnt)); }
		Assert.That (seen[^3..], Is.EqualTo (new[] { seen[^3], seen[^3] + 1, seen[^3] + 2 }).And.All.LessThan (10));
	}

	// ── 17.8 Compare Match Output Unit, OCnx pins (Tables 13-7, 13-16, 13-17, 13-25, 13-26, 13-34, 13-35) ──

	private static IEnumerable<TestCaseData> ChannelCases () => PerChannel (Array.Empty<object> ());

	[TestCaseSource (nameof (ChannelCases))]
	[Description ("17.7.3: \"The OCnx Register keeps its value even when changing between Waveform Generation modes\", \"Changing the " +
	              "COMnx1:0 bits will take effect immediately\"; 17.8.1: \"setting the COMnx1:0 = 0 tells the Waveform Generator " +
	              "that no action on the OCnx Register is to be performed on the next compare match\", \"A change of the COMnx1:0 " +
	              "bits state will have effect at the first compare match after the bits are written\". OCnx set by FOCnx; COMnx " +
	              "= 0 gives the pin to PORTx at once; modes 14 and 0 in turn; COMnx = 2 shows the kept 1 at once and clears it at " +
	              "the next match; set again, a match with COMnx = 0 leaves it, as a toggle connection then shows")]
	public void OcnxRegisterKeepsItsValueAndComActsAtOnce (T t, int ch)
	{
		var rig = new Rig ();
		rig.W (t.Ddr, 1 << Bit (t, ch));
		rig.W (t.Tccra, ComBits (ch, 3));
		rig.W (t.Tccrc, 0x80 >> ch);
		Assert.That (Pin (rig, t, ch), Is.EqualTo (PinState.High), "set by FOCnx");
		rig.W (t.Tccra, 0);
		Assert.That (Pin (rig, t, ch), Is.EqualTo (PinState.Low), "COMnx = 0: PORTx at once");
		Mode (rig, t, 14, cs: 0);
		Mode (rig, t, 0, cs: 0);
		rig.W (t.Tccra, ComBits (ch, 2));
		Assert.That (Pin (rig, t, ch), Is.EqualTo (PinState.High), "COMnx = 2: the kept OCnx at once");
		rig.W16 (t.Ocr (ch), 10);
		rig.W (t.Tccrb, 1);
		rig.Step (20);
		Assert.That (Pin (rig, t, ch), Is.EqualTo (PinState.Low), "cleared at the first match");
		rig.W (t.Tccra, ComBits (ch, 3));
		rig.W (t.Tccrc, 0x80 >> ch);
		rig.W (t.Tccra, 0);
		rig.W16 (t.Tcnt, 5);
		rig.Step (20);
		rig.W (t.Tccra, ComBits (ch, 1));
		Assert.That (Pin (rig, t, ch), Is.EqualTo (PinState.High), "the match with COMnx = 0 left OCnx at 1");
	}

	[TestCaseSource (nameof (ChannelCases))]
	[Description ("17.8: \"If a system reset occur, the OCnx Register is reset to '0'\": OCnx connected after reset shows 0, and " +
	              "again after a reset that followed OCnx = 1")]
	public void OcnxRegisterIsResetToZero (T t, int ch)
	{
		var rig = new Rig ();
		rig.W (t.Ddr, 1 << Bit (t, ch));
		rig.W (t.Tccra, ComBits (ch, 2));
		var first = Pin (rig, t, ch);
		rig.W (t.Tccra, ComBits (ch, 3));
		rig.W (t.Tccrc, 0x80 >> ch);
		var set = Pin (rig, t, ch);
		rig.Cpu.Reset ();
		rig.W (t.Ddr, 1 << Bit (t, ch));
		rig.W (t.Tccra, ComBits (ch, 2));
		Assert.That (new[] { first, set, Pin (rig, t, ch) }, Is.EqualTo (new[] { PinState.Low, PinState.High, PinState.Low }));
	}

	[TestCaseSource (nameof (ChannelCases))]
	[Description ("17.8: \"The general I/O port function is overridden by the Output Compare (OCnx) from the Waveform Generator if " +
	              "either of the COMnx1:0 bits are set. However, the OCnx pin direction (input or output) is still controlled by " +
	              "the Data Direction Register (DDR) for the port pin\", \"The design of the Output Compare pin logic allows " +
	              "initialization of the OCnx state before the output is enabled\"; 17.7.3: \"The setup of the OCnx should be " +
	              "performed before setting the Data Direction Register for the port pin to output\"; the override rows of the " +
	              "OCnx pins (PVOE = OCnx ENABLE, PVOV = OCnx, DDOE = 0, PUOE = 0): OCnx = 1 set by FOCnx while DDxn = 0 leaves the " +
	              "pin an input, with the pull-up of PORTxn, and shows on the pin when DDxn is set")]
	public void OcnxPinDirectionAndPullUpStayWithThePort (T t, int ch)
	{
		var rig = new Rig ();
		rig.W (t.Tccra, ComBits (ch, 3));
		rig.W (t.Tccrc, 0x80 >> ch);
		var input = Pin (rig, t, ch);
		rig.W (t.Port, 1 << Bit (t, ch));
		var pullUp = Pin (rig, t, ch);
		rig.W (t.Ddr, 1 << Bit (t, ch));
		Assert.That (new[] { input, pullUp, Pin (rig, t, ch) }, Is.EqualTo (new[] { PinState.Input, PinState.InputPullup, PinState.High }));
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("17.8: \"The COMnx1:0 bits have no effect on the Input Capture unit\": the same capture with OCnA, OCnB and OCnC " +
	              "connected (COMnx1:0 = 3) as without")]
	public void CompareOutputModeLeavesTheCapture (T t)
	{
		(int, int) Capture (bool com)
		{
			var rig = new Rig ();
			if (com) {
				rig.W (t.Ddr, 7 << t.OcBit);
				rig.W (t.Tccra, 0xfc);
			}
			rig.W (t.Tccrb, 0x41);
			rig.Step (100);
			rig.Port (t.IcpPort).SetPinValue ((byte)t.IcpBit, true);
			rig.Step (20);
			return (rig.Cpu.Mmio.Data[Tifr (t)] & 0x20, rig.R16 (t.Icr));
		}

		var without = Capture (false);
		Assert.That (without.Item1, Is.EqualTo (0x20));
		Assert.That (Capture (true), Is.EqualTo (without));
	}

	private static IEnumerable<TestCaseData> CountCases () => PerTimer ([1], [4], [5], [9], [11], [12], [14], [15]);

	[TestCaseSource (nameof (CountCases))]
	[Description ("17.9: \"The Compare Output mode bits do not affect the counting sequence, while the Waveform Generation mode bits " +
	              "do\": TCNTn over 1000 cycles is the same with COMnA/B/C1:0 = 0 and with all three set")]
	public void CompareOutputModeLeavesTheCount (T t, int mode)
	{
		int[] Trace (int com)
		{
			var rig = new Rig ();
			rig.W (t.Ddr, 7 << t.OcBit);
			rig.W (t.Tccra, com);
			for (var ch = 0; ch < 3; ch++) rig.W16 (t.Ocr (ch), 20 + 10 * ch);
			Mode (rig, t, mode, icr: 99, ocra: 99);
			var trace = new int[1000];
			for (var i = 0; i < trace.Length; i++) { rig.Step (); trace[i] = rig.R16 (t.Tcnt); }
			return trace;
		}

		Assert.That (Trace (0xfc), Is.EqualTo (Trace (0)));
	}

	// ── 17.6 Input Capture Unit ─────────────────────────────────────────────

	private static IEnumerable<TestCaseData> IcrTopCases () => PerTimer ([8], [10], [12], [14]);

	[TestCaseSource (nameof (IcrTopCases))]
	[Description ("17.6.1: \"the input of the noise canceler and edge detector is always enabled unless the Timer/Counter is set in a " +
	              "Waveform Generation mode that uses ICRn to define TOP\"; 17.11.5: \"When the ICRn is used as TOP value ... the " +
	              "ICPn is disconnected and consequently the input capture function is disabled\": an ICPn edge leaves ICRn = TOP")]
	public void CaptureIsDisabledWhereIcrnIsTop (T t, int mode)
	{
		var rig = new Rig ();
		Mode (rig, t, mode, icr: 1000, cs: 0);
		rig.W (t.Tccrb, (mode & 0xc) << 1 | 0x41);
		rig.Step (100);
		rig.Port (t.IcpPort).SetPinValue ((byte)t.IcpBit, true);
		rig.Step (20);
		Assert.That (rig.R16 (t.Icr), Is.EqualTo (1000));
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("17.6.1, input always enabled outside the ICRn-as-TOP modes, and 17.5: \"the TCNTn value can be accessed by the CPU, " +
	              "independent of whether clkTn is present or not\": with no clock selected an ICPn edge captures TCNTn = 1234 " +
	              "and sets ICFn")]
	public void CaptureWithTheTimerStopped (T t)
	{
		var rig = new Rig ();
		rig.W16 (t.Tcnt, 1234);
		rig.W (t.Tccrb, 0x40);
		rig.Step (5);
		rig.Port (t.IcpPort).SetPinValue ((byte)t.IcpBit, true);
		rig.Step (10);
		Assert.Multiple (() => {
			Assert.That (rig.Cpu.Mmio.Data[Tifr (t)] & 0x20, Is.EqualTo (0x20));
			Assert.That (rig.R16 (t.Icr), Is.EqualTo (1234));
		});
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("17.11.5 ICESn: \"When the ICESn bit is written to zero, a falling (negative) edge is used as trigger\"; 17.6.3: " +
	              "\"If the processor has not read the captured value in the ICRn Register before the next event occurs, the ICRn " +
	              "will be overwritten with a new value\": with ICESn = 0 a rising edge captures nothing, the falling edges after " +
	              "it each capture, the second over the first")]
	public void FallingEdgeCapturesAndTheNextOverwrites (T t)
	{
		var rig = new Rig ();
		var icp = rig.Port (t.IcpPort);
		rig.W (t.Tccrb, 1);
		rig.Step (100);
		icp.SetPinValue ((byte)t.IcpBit, true);
		rig.Step (20);
		var afterRise = rig.Cpu.Mmio.Data[Tifr (t)] & 0x20;
		icp.SetPinValue ((byte)t.IcpBit, false);
		rig.Step (20);
		var first = rig.R16 (t.Icr);
		var flag = rig.Cpu.Mmio.Data[Tifr (t)] & 0x20;
		icp.SetPinValue ((byte)t.IcpBit, true);
		rig.Step (40);
		icp.SetPinValue ((byte)t.IcpBit, false);
		rig.Step (20);
		var second = rig.R16 (t.Icr);
		Assert.Multiple (() => {
			Assert.That (afterRise, Is.Zero, "no capture on the rising edge");
			Assert.That (flag, Is.EqualTo (0x20), "ICFn on the falling edge");
			Assert.That (second - first, Is.EqualTo (60), "the second capture over the first");
		});
	}

	private static IEnumerable<TestCaseData> IcrWriteCases () =>
		PerTimer (Enumerable.Range (0, 16).Where (m => m != 13).Select (m => new object[] { m }).ToArray ());

	[TestCaseSource (nameof (IcrWriteCases))]
	[Description ("17.6: \"The ICRn Register can only be written when using a Waveform Generation mode that utilizes the ICRn Register " +
	              "for defining the counter's TOP value. In these cases the Waveform Generation mode (WGMn3:0) bits must be set " +
	              "before the TOP value can be written to the ICRn Register. When writing the ICRn Register the high byte must be " +
	              "written to the ICRnH I/O location before the low byte is written to ICRnL\": ICRn = 0x1234 written high byte " +
	              "first takes in modes 8, 10, 12, 14 only; written low byte first it takes the TEMP of before")]
	public void IcrnWrittenOnlyWhereItIsTop (T t, int mode)
	{
		var rig = new Rig ();
		Mode (rig, t, mode, cs: 0);
		rig.W16 (t.Icr, 0x1234);
		var top = mode is 8 or 10 or 12 or 14;
		Assert.That (rig.R16 (t.Icr), Is.EqualTo (top ? 0x1234 : 0));
		if (!top) return;
		rig.W (t.Icr, 0x78);
		rig.W (t.Icr + 1, 0x56);
		Assert.That (rig.R16 (t.Icr), Is.EqualTo (0x1278), "low byte first: the high byte of the earlier TEMP");
	}

	// ── 17.9.2 CTC, 17.9.3 fast PWM: TOP written below the counter ─────────

	private static IEnumerable<TestCaseData> MissedTopCases () => PerTimer ([4], [12], [14]);

	[TestCaseSource (nameof (MissedTopCases))]
	[Description ("17.9.2: \"If the new value written to OCRnA or ICRn is lower than the current value of TCNTn, the counter will miss " +
	              "the compare match. The counter will then have to count to its maximum value (0xFFFF) and wrap around starting at " +
	              "0x0000 before the compare match can occur\"; 17.9.3 the same for ICRn in fast PWM (\"The ICRn Register is not " +
	              "double buffered\"). TOP = 100 rewritten to 30 at TCNTn = 50: no TOP flag until the counter has passed 0xFFFF, " +
	              "then at 30")]
	public void TopWrittenBelowTheCounterRunsToMaxAndWraps (T t, int mode)
	{
		var rig = new Rig ();
		Mode (rig, t, mode, icr: 100, ocra: 100);
		var flag = mode == 4 ? 2 : 0x20;
		while (rig.R16 (t.Tcnt) != 50) rig.Step ();
		if (mode == 4) rig.W16 (t.Ocr (0), 30); else rig.W16 (t.Icr, 30);
		rig.W (Tifr (t), 0x2f);
		var max = 0;
		while ((rig.Cpu.Mmio.Data[Tifr (t)] & flag) == 0) { rig.Step (); max = Math.Max (max, rig.R16 (t.Tcnt)); }
		Assert.Multiple (() => {
			Assert.That (max, Is.EqualTo (0xffff), "through MAX");
			Assert.That (rig.R16 (t.Tcnt), Is.Zero, "the TOP flag on the clock that clears 30");
		});
	}

	private static IEnumerable<TestCaseData> AboveTopCases () => PerChannel ([14], [10], [8]);

	[TestCaseSource (nameof (AboveTopCases))]
	[Description ("17.9.3, 17.9.4, 17.9.5: \"If the TOP value is lower than any of the Compare Registers, a compare match will never " +
	              "occur between the TCNTn and the OCRnx\": ICRn = 100, OCRnx = 150, no OCFnx over five periods")]
	public void CompareAboveTopNeverMatches (T t, int ch, int mode)
	{
		var rig = new Rig ();
		rig.W16 (t.Ocr (ch), 150);
		Mode (rig, t, mode, icr: 100);
		rig.W (Tifr (t), 0x2f);
		rig.Step (1000);
		Assert.That (rig.Cpu.Mmio.Data[Tifr (t)] & (2 << ch), Is.Zero);
	}

	private static IEnumerable<TestCaseData> MaskCases () => PerChannel ([1, 0xff], [2, 0x1ff], [3, 0x3ff], [5, 0xff], [6, 0x1ff], [7, 0x3ff]);

	[TestCaseSource (nameof (MaskCases))]
	[Description ("17.9.3 and 17.9.4: \"Note that when using fixed TOP values the unused bits are masked to zero when any of the " +
	              "OCRnx Registers are written\": OCRnx = 0xFFFF written in modes 1-3 and 5-7 reads TOP")]
	public void FixedTopMasksOcrnx (T t, int ch, int mode, int top)
	{
		var rig = new Rig ();
		Mode (rig, t, mode, cs: 0);
		rig.W16 (t.Ocr (ch), 0xffff);
		Assert.That (rig.R16 (t.Ocr (ch)), Is.EqualTo (top));
	}

	// ── PWM outputs ─────────────────────────────────────────────────────────

	private static int HighCycles (Rig rig, T t, int ch, int cycles)
	{
		var high = 0;
		for (var i = 0; i < cycles; i++) { rig.Step (); if (Pin (rig, t, ch) == PinState.High) high++; }
		return high;
	}

	private static List<int> RisingEdgeGaps (Rig rig, T t, int ch, int cycles)
	{
		var gaps = new List<int> ();
		var level = Pin (rig, t, ch) == PinState.High;
		ulong last = 0;
		for (var i = 0; i < cycles; i++) {
			rig.Step ();
			var now = Pin (rig, t, ch) == PinState.High;
			if (now && !level) {
				if (last != 0) gaps.Add ((int)(rig.Cpu.Cycles - last));
				last = rig.Cpu.Cycles;
			}
			level = now;
		}
		return gaps;
	}

	private static Rig Pwm (T t, int ch, int mode, int com, int ocr, int icr, int cs = 1)
	{
		var rig = new Rig ();
		rig.W (t.Ddr, 1 << Bit (t, ch));
		rig.W16 (t.Ocr (ch), ocr);
		rig.W (t.Tccra, ComBits (ch, com));
		Mode (rig, t, mode, icr: icr, cs: cs);
		return rig;
	}

	private static IEnumerable<TestCaseData> LevelCases () =>
		PerChannel ([14, 2, 99, 31], [14, 3, 99, 69], [10, 2, 100, 30], [10, 3, 100, 70], [8, 2, 100, 30], [8, 3, 100, 70]);

	[TestCaseSource (nameof (LevelCases))]
	[Description ("17.9.3: \"In non-inverting Compare Output mode, the Output Compare (OCnx) is cleared on the compare match between " +
	              "TCNTn and OCRnx, and set at BOTTOM. In inverting Compare Output mode output is set on compare match and cleared " +
	              "at BOTTOM\" (Table 17-4, COMnx1:0 = 2, 3); 17.9.4 and 17.9.5: \"cleared on the compare match between TCNTn and " +
	              "OCRnx while upcounting, and set on the compare match while downcounting. In inverting Output Compare mode, the " +
	              "operation is inverted\" (Table 17-5). OCRnx = 30: fast PWM (ICRn = 99) high for 31 of every 100 cycles, 69 " +
	              "inverted; phase correct and phase and frequency correct (ICRn = 100) high for 60 of every 200, 140 inverted")]
	public void PwmOutputLevels (T t, int ch, int mode, int com, int icr, int highPerHundred)
	{
		var rig = Pwm (t, ch, mode, com, 30, icr);
		rig.Step (1000);
		var period = mode == 14 ? 100 : 200;
		var share = mode == 14 ? highPerHundred : 2 * highPerHundred;
		Assert.That (HighCycles (rig, t, ch, 5 * period), Is.EqualTo (5 * share));
	}

	private static IEnumerable<TestCaseData> FrequencyCases () =>
		PerChannel ([14, 99, 1, 100], [14, 99, 8, 800], [10, 100, 1, 200], [8, 100, 1, 200], [8, 100, 8, 1600]);

	[TestCaseSource (nameof (FrequencyCases))]
	[Description ("17.9.3: \"f_OCnxPWM = f_clk_I/O / (N (1 + TOP))\"; 17.9.4 and 17.9.5: \"f = f_clk_I/O / (2 N TOP)\"; \"The N " +
	              "variable represents the prescaler divider (1, 8, 64, 256, or 1024)\": the period of OCnx between rising edges")]
	public void PwmFrequency (T t, int ch, int mode, int icr, int n, int period)
	{
		var rig = Pwm (t, ch, mode, 2, 30, icr, n == 1 ? 1 : 2);
		var gaps = RisingEdgeGaps (rig, t, ch, period * 6);
		Assert.That (gaps, Has.Count.GreaterThan (3).And.All.EqualTo (period));
	}

	private static IEnumerable<TestCaseData> ExtremeCases () => PerChannel (
		[14, 2, 0, -1], [14, 2, 100, 1], [14, 3, 100, 0], [5, 2, 0xff, 1], [5, 3, 0xff, 0],
		[10, 2, 0, 0], [10, 2, 100, 1], [10, 3, 0, 1], [10, 3, 100, 0],
		[8, 2, 0, 0], [8, 2, 100, 1], [8, 3, 0, 1], [8, 3, 100, 0]);

	[TestCaseSource (nameof (ExtremeCases))]
	[Description ("17.9.3: \"If the OCRnx is set equal to BOTTOM (0x0000) the output will be a narrow spike for each TOP+1 timer clock " +
	              "cycle. Setting the OCRnx equal to TOP will result in a constant high or low output (depending on the polarity " +
	              "of the output set by the COMnx1:0 bits)\"; the note of Table 17-4: \"A special case occurs when OCRnA/OCRnB/OCRnC " +
	              "equals TOP and COMnA1/COMnB1/COMnC1 is set. In this case the compare match is ignored, but the set or clear is " +
	              "done at BOTTOM\"; 17.9.4, 17.9.5 and the note of Table 17-5: \"If the OCRnx is set equal to BOTTOM the output " +
	              "will be continuously low and if set equal to TOP the output will be continuously high for non-inverted PWM mode. " +
	              "For inverted PWM the output will have the opposite logic values\". ICRn = 100 (99 for the spike), mode 5 at 0xFF")]
	public void PwmExtremeValues (T t, int ch, int mode, int com, int ocr, int level)
	{
		var rig = Pwm (t, ch, mode, com, ocr, ocr == 0 && mode == 14 ? 99 : 100);
		rig.Step (1200);
		var period = mode == 14 ? (ocr == 0 ? 100 : 101) : mode == 5 ? 256 : 200;
		var high = HighCycles (rig, t, ch, 5 * period);
		Assert.That (high, Is.EqualTo (level switch { 1 => 5 * period, 0 => 0, _ => 5 }));
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("17.9.3: \"A frequency (with 50% duty cycle) waveform output in fast PWM mode can be achieved by setting OCnA to " +
	              "toggle its logical level on each compare match (COMnA1:0 = 1). This applies only if OCR1A is used to define the " +
	              "TOP value (WGM13:0 = 15). The waveform generated will have a maximum frequency of fOCnA = fclk_I/O/2 when OCRnA is " +
	              "set to zero\": mode 15, OCRnA = 99 gives 50% duty with a period of 200; OCRnA = 0 a period of 2")]
	public void FastPwmMode15Toggle (T t)
	{
		var rig = Pwm (t, 0, 15, 1, 99, -1);
		Mode (rig, t, 15, ocra: 99);
		rig.Step (500);
		var high = HighCycles (rig, t, 0, 2000);
		var fast = Pwm (t, 0, 15, 1, 0, -1);
		Mode (fast, t, 15, ocra: 0);
		var gaps = RisingEdgeGaps (fast, t, 0, 100);
		Assert.Multiple (() => {
			Assert.That (high, Is.EqualTo (1000));
			Assert.That (gaps, Has.Count.GreaterThan (10).And.All.EqualTo (2));
		});
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("Table 17-4, COMnx1:0 = 01: \"WGM13:0 = 14 or 15: Toggle OC1A on Compare Match\", read for every n (the header " +
	              "names COMnA1/COMnB1/COMnC1). The text of 17.9.3 names mode 15 only; the register description wins " +
	              "(docs/compat/index.md): mode 14 (ICRn = 99) toggles OCnA at OCRnA = 10, 50% duty")]
	public void FastPwmMode14TogglesOcna (T t)
	{
		var rig = Pwm (t, 0, 14, 1, 10, 99);
		rig.Step (500);
		Assert.That (HighCycles (rig, t, 0, 2000), Is.EqualTo (1000));
	}

	private static IEnumerable<TestCaseData> DualToggleCases () => PerTimer ([11], [9]);

	[TestCaseSource (nameof (DualToggleCases))]
	[Description ("17.9.4: \"If OCR1A is used to define the TOP value (WGM13:0 = 11) and COM1A1:0 = 1, the OC1A output will toggle " +
	              "with a 50% duty cycle\"; 17.9.5 the same for WGM13:0 = 9; Table 17-5 \"WGM13:0 = 9 or 11: Toggle OC1A on Compare " +
	              "Match\", read for every n")]
	public void DualSlopeToggleHasHalfDuty (T t, int mode)
	{
		var rig = Pwm (t, 0, mode, 1, 99, -1);
		Mode (rig, t, mode, ocra: 99);
		rig.Step (500);
		Assert.That (HighCycles (rig, t, 0, 4 * 99 * 5), Is.EqualTo (2 * 99 * 5));
	}

	private static IEnumerable<TestCaseData> CtcToggleCases () => PerTimer ([9, 8, 160], [0, 1, 2]);

	[TestCaseSource (nameof (CtcToggleCases))]
	[Description ("17.9.2: \"the OCnA output can be set to toggle its logical level on each compare match by setting the Compare " +
	              "Output mode bits to toggle mode (COMnA1:0 = 1)\", \"The waveform generated will have a maximum frequency of " +
	              "fOCnA = fclk_I/O/2 when OCRnA is set to zero (0x0000)\", \"fOCnA = fclk_I/O / (2 N (1 + OCRnA))\" and Figure " +
	              "17-6: mode 4 with OCRnA = 9 at clk/8 has a period of 160 cycles, OCRnA = 0 at clk/1 of 2")]
	public void CtcToggleFrequency (T t, int ocra, int n, int period)
	{
		var rig = Pwm (t, 0, 4, 1, ocra, -1, n == 1 ? 1 : 2);
		var gaps = RisingEdgeGaps (rig, t, 0, period * 8);
		Assert.That (gaps, Has.Count.GreaterThan (3).And.All.EqualTo (period));
	}

	private static IEnumerable<TestCaseData> Com01Cases ()
	{
		foreach (var t in Timers)
			for (var ch = 0; ch < 3; ch++)
				foreach (var mode in PwmModes)
					yield return new TestCaseData (t, ch, mode, ch == 0 && mode is 9 or 11 or 14 or 15)
						.SetName ($"{t}Mode{mode}Comn{Ch (ch)}01{(ch == 0 && mode is 9 or 11 or 14 or 15 ? "Toggles" : "LeavesThePort")}");
	}

	[TestCaseSource (nameof (Com01Cases))]
	[Description ("Table 17-4, COMnx1:0 = 01: \"WGM13:0 = 14 or 15: Toggle OC1A on Compare Match, OC1B and OC1C disconnected (normal " +
	              "port operation). For all other WGM1 settings, normal port operation, OC1A/OC1B/OC1C disconnected\"; Table 17-5: " +
	              "\"WGM13:0 = 9 or 11: Toggle OC1A ...\" with the same rest; read for every n. In every PWM mode with PORTxn = 1: " +
	              "OCnA toggles in modes 9, 11, 14 and 15, and otherwise, like OCnB and OCnC always, the pin stays high from PORTxn")]
	public void Com01InThePwmModes (T t, int ch, int mode, bool toggles)
	{
		var rig = new Rig ();
		rig.W (t.Ddr, 1 << Bit (t, ch));
		rig.W (t.Port, 1 << Bit (t, ch));
		rig.W16 (t.Ocr (ch), 10);
		rig.W (t.Tccra, ComBits (ch, 1));
		Mode (rig, t, mode, icr: 99, ocra: OcrnaIsTop (mode) ? 99 : 10);
		var low = 0;
		for (var i = 0; i < 3000; i++) { rig.Step (); if (Pin (rig, t, ch) != PinState.High) low++; }
		if (toggles) Assert.That (low, Is.InRange (1000, 2000)); else Assert.That (low, Is.Zero);
	}

	private static IEnumerable<TestCaseData> NonPwmCases ()
	{
		foreach (var t in Timers)
			for (var ch = 0; ch < 3; ch++)
				foreach (var mode in new[] { 0, 4, 12 })
					foreach (var com in new[] { 1, 2, 3 })
						yield return new TestCaseData (t, ch, mode, com);
	}

	[TestCaseSource (nameof (NonPwmCases))]
	[Description ("Table 17-3 (non-PWM, modes 0, 4 and 12): COMnx1:0 = 1 \"Toggle OCnA/OCnB/OCnC on compare match\", 2 \"Clear ... " +
	              "(set output to low level)\", 3 \"Set ... (set output to high level)\". OCRnx = 10 (OCRnA = 99 as TOP in mode 4), " +
	              "TOP 99 in CTC: ten periods (after 50 cycles) give ten toggles, one match in normal mode one; a clear from 1 or a set from 0 happens at the first match and stays")]
	public void NonPwmCompareOutputTable (T t, int ch, int mode, int com)
	{
		var rig = new Rig ();
		rig.W (t.Ddr, 1 << Bit (t, ch));
		var ocr = ch == 0 && mode == 4 ? 99 : 10;
		Mode (rig, t, mode, icr: 99, ocra: 99, cs: 0);
		rig.W16 (t.Ocr (ch), ocr);
		if (com == 2) {
			rig.W (t.Tccra, ComBits (ch, 3) | mode & 3);
			rig.W (t.Tccrc, 0x80 >> ch);
		}
		rig.W (t.Tccra, ComBits (ch, com) | mode & 3);
		var start = Pin (rig, t, ch);
		rig.W (t.Tccrb, (mode & 0xc) << 1 | 1);
		if (com == 1 && mode != 0) { rig.Step (50); start = Pin (rig, t, ch); }
		var edges = 0;
		var last = start;
		for (var i = 0; i < 1000; i++) {
			rig.Step ();
			var now = Pin (rig, t, ch);
			if (now != last) edges++;
			last = now;
		}
		Assert.Multiple (() => {
			switch (com) {
				case 1: Assert.That (edges, Is.EqualTo (mode == 0 ? 1 : 10), "toggles"); break;
				case 2: Assert.That ((start, edges, last), Is.EqualTo ((PinState.High, 1, PinState.Low)), "cleared once"); break;
				default: Assert.That ((start, edges, last), Is.EqualTo ((PinState.Low, 1, PinState.High)), "set once"); break;
			}
		});
	}

	// Values of TCNTn at each change of direction, from the write on
	private static List<int> TurnPoints (Rig rig, T t, int count)
	{
		var turns = new List<int> ();
		var prev = rig.R16 (t.Tcnt);
		var dir = 0;
		while (turns.Count < count) {
			rig.Step ();
			var now = rig.R16 (t.Tcnt);
			var d = Math.Sign (now - prev);
			if (d != 0 && dir != 0 && d != dir) turns.Add (prev);
			if (d != 0) dir = d;
			prev = now;
		}
		return turns;
	}

	private static IEnumerable<TestCaseData> TopChangeCases () => PerTimer ([11, new[] { 0, 100, 0, 50, 0 }], [9, new[] { 0, 50, 0, 50, 0 }]);

	[TestCaseSource (nameof (TopChangeCases))]
	[Description ("17.9.4: \"Since the OCRnx update occurs at TOP, the PWM period starts and ends at TOP. This implies that the length " +
	              "of the falling slope is determined by the previous TOP value, while the length of the rising slope is " +
	              "determined by the new TOP value\" (Figure 17-8, third period); 17.9.5: \"Since the OCRnx Registers are updated " +
	              "at BOTTOM, the length of the rising and the falling slopes will always be equal\" (Figure 17-9). OCRnA = 100 as " +
	              "TOP rewritten to 50 while counting down at 80: phase correct turns at 0, 100, 0, 50, 0; phase and frequency " +
	              "correct at 0, 50, 0, 50, 0")]
	public void TopChangedWhileRunning (T t, int mode, int[] turns)
	{
		var rig = new Rig ();
		Mode (rig, t, mode, ocra: 100);
		while (rig.R16 (t.Tcnt) != 100) rig.Step ();
		while (rig.R16 (t.Tcnt) != 80) rig.Step ();
		rig.W16 (t.Ocr (0), 50);
		Assert.That (TurnPoints (rig, t, 5), Is.EqualTo (turns));
	}
	private static IEnumerable<TestCaseData> ResolutionCases () => PerTimer ([14, 3], [15, 3], [10, 3], [11, 3], [8, 3], [9, 3],
		[14, 0xffff], [15, 0xffff], [10, 0xffff], [11, 0xffff], [8, 0xffff], [9, 0xffff]);

	[TestCaseSource (nameof (ResolutionCases))]
	[Description ("17.9.3, 17.9.4, 17.9.5: \"The minimum resolution allowed is 2-bit (ICRn or OCRnA set to 0x0003), and the maximum " +
	              "resolution is 16-bit (ICRn or OCRnA set to MAX)\", R = log(TOP + 1) / log(2): with TOP = 3 and TOP = 0xFFFF the " +
	              "counter reaches TOP and turns there, to BOTTOM in fast PWM and to TOP - 1 in the dual-slope modes")]
	public void TwoBitAndSixteenBitResolution (T t, int mode, int top)
	{
		var rig = new Rig ();
		Mode (rig, t, mode, icr: top, ocra: top);
		if (top == 0xffff) rig.W16 (t.Tcnt, 0xfff0);
		rig.Step (2);
		var prev = rig.R16 (t.Tcnt);
		var max = prev;
		var after = -1;
		for (var i = 0; i < 40 && after < 0; i++) {
			rig.Step ();
			var now = rig.R16 (t.Tcnt);
			max = Math.Max (max, now);
			if (prev == top && now != top) after = now;
			prev = now;
		}
		Assert.That ((max, after), Is.EqualTo ((top, mode is 14 or 15 ? 0 : top - 1)));
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("Table 17-2, mode 13 \"(Reserved)\" with no TOP, update or TOVn entry: the emulator counts it as normal mode " +
	              "(docs/compat/index.md: \"a reserved timer mode counts as normal mode\"): TCNTn passes 0xFFFF to 0 and sets TOVn, " +
	              "OCRnB is matched (OCFnB); OCnx is moved neither by the match nor by FOCnx")]
	public void ReservedMode13CountsAsNormalWithoutMovingOcnx (T t)
	{
		var rig = new Rig ();
		rig.W (t.Ddr, 7 << t.OcBit);
		rig.W16 (t.Ocr (1), 3);
		rig.W (t.Tccra, 0xfc | 1);
		rig.W (t.Tccrb, 0x18);
		rig.W (t.Tccrc, 0xe0);
		var forced = Enumerable.Range (0, 3).Select (ch => Pin (rig, t, ch)).ToArray ();
		rig.W16 (t.Tcnt, 0xfff0);
		rig.W (t.Tccrb, 0x19);
		rig.Step (40);
		Assert.Multiple (() => {
			Assert.That (forced, Is.All.EqualTo (PinState.Low), "FOCnx moves nothing");
			Assert.That (rig.R16 (t.Tcnt), Is.InRange (20, 30), "through 0xFFFF to 0");
			Assert.That (rig.Cpu.Mmio.Data[Tifr (t)] & 5, Is.EqualTo (5), "TOVn and OCFnB");
			Assert.That (Pin (rig, t, 1), Is.EqualTo (PinState.Low), "the match moves nothing");
		});
	}
}
