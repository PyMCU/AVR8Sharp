using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Statements of the Timer/Counter2 chapter (ATmega328P 18, ATmega2560 20, word for word the same in what is tested here)
/// that the ledger had pinned only on Timer/Counter0, pinned on Timer/Counter2 itself on both chips (fixture false:
/// ATmega328P, OC2A PB3, OC2B PD3; true: ATmega2560, OC2A PB4, OC2B PH6). Where a statement gives a clock cycle the test
/// is firmware: TCCR2A, TCCR2B, TCNT2, OCR2A, OCR2B and TIMSK2 are written by STS and read by LDS (their access in the
/// second cycle), TIFR2 is read by IN. The level statements are stepped from the host, a cycle at a time.
/// </summary>
[TestFixture (false)]
[TestFixture (true)]
public class Timer2StatementsPinnedOnTimer0 (bool mega)
{
	const int TIFR2 = 0x37, TIMSK2 = 0x70, TCCR2A = 0xb0, TCCR2B = 0xb1, TCNT2 = 0xb2, OCR2A = 0xb3, OCR2B = 0xb4, ASSR = 0xb6;
	const int TOV2 = 1, OCF2A = 2, OCF2B = 4, WGM22 = 8;

	private AvrCpu _cpu = null!;
	private GpioPort _portB = null!, _portOc2b = null!;

	private (GpioPort Port, int Pin, int Ddr, int PortReg) Oc (char channel) => channel == 'A'
		? (_portB, mega ? 4 : 3, 0x24, 0x25)
		: (_portOc2b, mega ? 6 : 3, mega ? 0x101 : 0x2a, mega ? 0x102 : 0x2b);

	private static (int Shift, int Ocr, int Flag) Channel (char channel) => channel == 'A' ? (6, OCR2A, OCF2A) : (4, OCR2B, OCF2B);

	private AvrCpu Chip (string body = "")
	{
		var source = "        rjmp main\n" + Vectors + ".org 0x200\nmain:\n" + body + "hang:   rjmp hang\n";
		_cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 8192);
		_portB = new GpioPort (_cpu, mega ? GpioPort.Mega2560PortBConfig : GpioPort.PortBConfig);
		var portD = new GpioPort (_cpu, mega ? GpioPort.Mega2560PortDConfig : GpioPort.PortDConfig);
		_portOc2b = mega ? new GpioPort (_cpu, GpioPort.Mega2560PortHConfig) : portD;
		_ = new TimerPeripheral (_cpu, mega ? TimerPeripheral.Mega2560Timer2Config : TimerPeripheral.Timer2Config);
		return _cpu;
	}

	// TIMER2 COMPA, COMPB and OVF: words 0x0E, 0x10, 0x12 on the ATmega328P, 0x1A, 0x1C, 0x1E on the ATmega2560 (.org is
	// in bytes). Each routine reads TIFR2 by IN as its first instruction, into r20, r21 and r22, and counts in r23 (its order in r28, r29 and r30)
	private string Vectors => mega
		? ".org 0x34\n        rjmp isra\n.org 0x38\n        rjmp isrb\n.org 0x3c\n        rjmp isro\n" + Isrs
		: ".org 0x1c\n        rjmp isra\n.org 0x20\n        rjmp isrb\n.org 0x24\n        rjmp isro\n" + Isrs;

	private const string Isrs = ".org 0x100\nisra:   in r20, 0x17\n        inc r23\n        mov r28, r23\n        reti\n" +
	                            "isrb:   in r21, 0x17\n        inc r23\n        mov r29, r23\n        reti\n" +
	                            "isro:   in r22, 0x17\n        inc r23\n        mov r30, r23\n        reti\n";

	[SetUp]
	public void SetUp () => Chip ();

	private void Write (int address, int value) => _cpu.WriteData ((ushort)address, (byte)value);
	private int Read (int address) => _cpu.ReadData ((ushort)address);
	private int Tifr2 => _cpu.Mmio.Data[TIFR2];

	private void Step (int n = 1)
	{
		for (var i = 0; i < n; i++) {
			_cpu.Cycles++;
			_cpu.Tick ();
		}
	}

	private bool High (char channel)
	{
		var (port, pin, _, _) = Oc (channel);
		return port.GetPinState ((byte)pin) == PinState.High;
	}

	private void Output (char channel) => Write (Oc (channel).Ddr, 1 << Oc (channel).Pin);

	// ── Firmware with every access logged at the cycle it is made ────────────────────────────────────────────────

	private sealed record Access (ulong Cycle, bool Write, int Address, int Value);

	private List<Access> Trace (string body, ulong cycles)
	{
		var cpu = Chip (body);
		var decoder = new NativeLutDecoder ();
		var log = new List<Access> ();
		while (cpu.Cycles < cycles) {
			var pc = cpu.Pc;
			var start = cpu.Cycles;
			var op = cpu.ProgramMemory[pc];
			var next = pc + 1 < cpu.ProgramMemory.Length ? cpu.ProgramMemory[pc + 1] : 0;
			decoder.Decode (cpu);
			cpu.Tick ();
			var d = (op >> 4) & 31;
			var io = (op & 0xf) | ((op >> 5) & 0x30);
			if ((op & 0xfe0f) == 0x9000) log.Add (new Access (start + 1, false, next, cpu.Mmio.Data[d]));
			else if ((op & 0xfe0f) == 0x9200) log.Add (new Access (start + 1, true, next, cpu.Mmio.Data[d]));
			else if ((op & 0xf800) == 0xb000) log.Add (new Access (start, false, io + 0x20, cpu.Mmio.Data[d]));
			else if ((op & 0xf800) == 0xb800) log.Add (new Access (start, true, io + 0x20, cpu.Mmio.Data[d]));
		}
		return log;
	}

	private static string Nops (int n) => string.Concat (Enumerable.Repeat ("        nop\n", n));

	private static int _label;

	private static string Delay (int n)
	{
		if (n == 0) return "";
		var label = $"d{System.Threading.Interlocked.Increment (ref _label)}";
		return $"        ldi r24, {n & 0xff}\n{label}:  dec r24\n        brne {label}\n";
	}

	// Exactly "cycles" cycles
	private static string Wait (int cycles)
	{
		var body = "";
		for (; cycles > 770; cycles -= 768) body += Delay (256);
		return body + Delay (cycles / 3) + Nops (cycles % 3);
	}

	private static string Sts (int address, int value) => $"        ldi r16, 0x{value:x2}\n        sts 0x{address:x2}, r16\n";

	private static string Reads (string instruction, int count) => string.Concat (Enumerable.Repeat (instruction + "\n", count));

	private static Dictionary<ulong, int> ReadsOf (IEnumerable<List<Access>> traces, int address, ulong after)
	{
		var reads = new Dictionary<ulong, int> ();
		foreach (var trace in traces)
			foreach (var a in trace.Where (a => !a.Write && a.Address == address && a.Cycle > after)) {
				if (reads.TryGetValue (a.Cycle, out var seen)) Assert.That (a.Value, Is.EqualTo (seen), $"two programs read 0x{address:x2} differently in cycle {a.Cycle}");
				reads[a.Cycle] = a.Value;
			}
		return reads;
	}

	private static ulong WriteCycle (List<Access> trace, int address, int nth = 0) =>
		trace.Where (a => a.Write && a.Address == address).Skip (nth).First ().Cycle;

	// ── Figure 18-7 / 20-5: the two transitions without compare match ─────────────────────────────────────────────

	// Mode 1, COM2x = 2 or 3 on the channel, OCR2x as given, clk/1
	private void StartPhaseCorrect (char channel, bool inverted, int ocr)
	{
		var (shift, ocrAddress, _) = Channel (channel);
		Output (channel);
		Write (ocrAddress, ocr);
		Write (TCCR2A, (inverted ? 3 : 2) << shift | 1);
		Write (TCCR2B, 1);
	}

	// Runs until TCNT2 leaves TOP (0xFF -> 0xFE): the clock that starts a period of Figure 18-7
	private void RunToTop ()
	{
		var previous = Read (TCNT2);
		for (var i = 0; i < 2000; i++) {
			Step ();
			var tcnt = Read (TCNT2);
			if (previous == 0xff && tcnt == 0xfe) return;
			previous = tcnt;
		}
		Assert.Fail ("TCNT2 never left TOP");
	}

	[TestCase ('A', false, TestName = "Oc2aOcrFromMaxFallsAtTop")]
	[TestCase ('A', true, TestName = "Oc2aOcrFromMaxRisesAtTopWhenInverted")]
	[TestCase ('B', false, TestName = "Oc2bOcrFromMaxFallsAtTop")]
	[TestCase ('B', true, TestName = "Oc2bOcrFromMaxRisesAtTopWhenInverted")]
	[Description ("18.7.4 / 20.4.4: \"At the very start of period 2 in Figure 18-7 OCnx has a transition from high to low even though " +
	              "there is no Compare Match ... OCR2A changes its value from MAX, like in Figure 18-7. When the OCR2A value is MAX the " +
	              "OCn pin value is the same as the result of a down-counting compare match. To ensure symmetry around BOTTOM the OCn " +
	              "value at MAX must correspond to the result of an up-counting Compare Match\". Mode 1, OCR2x = MAX holds the level " +
	              "of a down-counting match; OCR2x then written 0x40 (buffered, taken at TOP): the level of an up-counting match on " +
	              "the clock that leaves TOP, then exactly the two matches 128 clocks apart around BOTTOM")]
	public void OcrChangedFromMaxTakesTheUpCountingLevelAtTop (char channel, bool inverted)
	{
		StartPhaseCorrect (channel, inverted, 0xff);
		RunToTop ();
		RunToTop ();
		Assert.That (High (channel), Is.EqualTo (!inverted), "OCR2x = MAX: the level of a down-counting match");
		Write (Channel (channel).Ocr, 0x40);
		var before = new List<bool> ();
		while (Read (TCNT2) != 0xff) { Step (); before.Add (High (channel)); }
		Assert.That (before, Is.All.EqualTo (!inverted), "up to TOP");
		Step ();
		Assert.That (Read (TCNT2), Is.EqualTo (0xfe));
		Assert.That (High (channel), Is.EqualTo (inverted), "on the clock that leaves TOP: the level of an up-counting match");
		var edges = new List<int> ();
		var level = High (channel);
		for (var clock = 0; clock < 510; clock++) {
			Step ();
			if (High (channel) != level) { edges.Add (clock); level = High (channel); }
		}
		Assert.That (edges, Has.Count.EqualTo (2), "the down-counting match and the up-counting one, and none at the next TOP");
		Assert.That (edges[1] - edges[0], Is.EqualTo (128));
	}

	[TestCase ('A', false, TestName = "Oc2aMissedUpCountMatchFallsAtTop")]
	[TestCase ('A', true, TestName = "Oc2aMissedUpCountMatchRisesAtTopWhenInverted")]
	[TestCase ('B', false, TestName = "Oc2bMissedUpCountMatchFallsAtTop")]
	[TestCase ('B', true, TestName = "Oc2bMissedUpCountMatchRisesAtTopWhenInverted")]
	[Description ("18.7.4 / 20.4.4: \"The timer starts counting from a value higher than the one in OCR2A, and for that reason misses " +
	              "the Compare Match and hence the OCn change that would have happened on the way up\". Mode 1, OCR2x = 0x40, counting " +
	              "up at 0x10 with the level of the down-counting match; TCNT2 written 0x80: the level holds to TOP and changes to " +
	              "the up-counting one on the clock that leaves TOP")]
	public void TcntWrittenAboveOcrTakesTheUpCountingLevelAtTop (char channel, bool inverted)
	{
		StartPhaseCorrect (channel, inverted, 0x40);
		RunToTop ();
		for (var i = 0; i < 600 && Read (TCNT2) != 0; i++) Step ();
		for (var i = 0; i < 600 && Read (TCNT2) != 0x10; i++) Step ();
		Assert.That (Read (TCNT2), Is.EqualTo (0x10));
		Assert.That (High (channel), Is.EqualTo (!inverted), "counting up below OCR2x: the down-counting level");
		Write (TCNT2, 0x80);
		var before = new List<bool> ();
		while (Read (TCNT2) != 0xff) { Step (); before.Add (High (channel)); }
		Assert.That (before, Is.All.EqualTo (!inverted), "the match on the way up was missed");
		Step ();
		Assert.That (Read (TCNT2), Is.EqualTo (0xfe));
		Assert.That (High (channel), Is.EqualTo (inverted), "on the clock that leaves TOP: the level of an up-counting match");
	}

	// ── 18.5.3 / 20.5.3: TCNT2 written in the dual-slope modes, by firmware ──────────────────────────────────────

	[TestCase (1, 0xFF, 0x80, 0x00, true, 0x01, 0x02, TestName = "Mode1_Bottom_Up")]
	[TestCase (1, 0xFF, 0x80, 0x00, false, 0x01, 0x02, TestName = "Mode1_Bottom_Down")]
	[TestCase (1, 0xFF, 0x80, 0x60, true, 0x61, 0x62, TestName = "Mode1_BelowOcr_Up")]
	[TestCase (1, 0xFF, 0x80, 0x60, false, 0x5F, 0x5E, TestName = "Mode1_BelowOcr_Down")]
	[TestCase (1, 0xFF, 0x80, 0x80, true, 0x81, 0x82, TestName = "Mode1_AtOcr_Up")]
	[TestCase (1, 0xFF, 0x80, 0x80, false, 0x7F, 0x7E, TestName = "Mode1_AtOcr_Down")]
	[TestCase (1, 0xFF, 0x80, 0xA0, true, 0xA1, 0xA2, TestName = "Mode1_AboveOcr_Up")]
	[TestCase (1, 0xFF, 0x80, 0xA0, false, 0x9F, 0x9E, TestName = "Mode1_AboveOcr_Down")]
	[TestCase (1, 0xFF, 0x80, 0xFF, true, 0xFE, 0xFD, TestName = "Mode1_FixedTop_Up")]
	[TestCase (1, 0xFF, 0x80, 0xFF, false, 0xFE, 0xFD, TestName = "Mode1_FixedTop_Down")]
	[TestCase (5, 0xC0, 0x40, 0x00, true, 0x01, 0x02, TestName = "Mode5_Bottom_Up")]
	[TestCase (5, 0xC0, 0x40, 0x00, false, 0x01, 0x02, TestName = "Mode5_Bottom_Down")]
	[TestCase (5, 0xC0, 0x40, 0x20, true, 0x21, 0x22, TestName = "Mode5_BelowOcr_Up")]
	[TestCase (5, 0xC0, 0x40, 0x20, false, 0x1F, 0x1E, TestName = "Mode5_BelowOcr_Down")]
	[TestCase (5, 0xC0, 0x40, 0x40, true, 0x41, 0x42, TestName = "Mode5_AtOcr_Up")]
	[TestCase (5, 0xC0, 0x40, 0x40, false, 0x3F, 0x3E, TestName = "Mode5_AtOcr_Down")]
	[TestCase (5, 0xC0, 0x40, 0x60, true, 0x61, 0x62, TestName = "Mode5_AboveOcr_Up")]
	[TestCase (5, 0xC0, 0x40, 0x60, false, 0x5F, 0x5E, TestName = "Mode5_AboveOcr_Down")]
	[TestCase (5, 0xC0, 0x40, 0xC0, true, 0xC1, 0xC2, TestName = "Mode5_VariableTop_Up")]
	[TestCase (5, 0xC0, 0x40, 0xC0, false, 0xC1, 0xC2, TestName = "Mode5_VariableTop_Down")]
	[TestCase (5, 0xC0, 0x40, 0xD0, true, 0xD1, 0xD2, TestName = "Mode5_AboveTop_Up")]
	[TestCase (5, 0xC0, 0x40, 0xD0, false, 0xCF, 0xCE, TestName = "Mode5_AboveTop_Down")]
	[TestCase (5, 0xC0, 0x40, 0xFF, true, 0x00, 0x01, TestName = "Mode5_Max_Up")]
	[TestCase (5, 0xC0, 0x40, 0xFF, false, 0xFE, 0xFD, TestName = "Mode5_Max_Down")]
	[Description ("18.5.3 / 20.5.3: \"If the value written to TCNT2 equals the OCR2x value, the compare match will be missed ... " +
	              "Similarly, do not write the TCNT2 value equal to BOTTOM when the counter is downcounting\", and 18.4: \"A CPU write " +
	              "overrides (has priority over) all counter clear or count operations\". Mode 1 (TOP 0xFF, channel OCR2A) or 5 (TOP " +
	              "OCR2A, channel OCR2B) at clk/1, TCNT2 written by STS in cycle C while counting up or down. LDS reads the next two " +
	              "counts in C + 2 and C + 3 (the written value holds through C + 1). The direction is kept, except at BOTTOM (up, " +
	              "the project's measured rule), at a variable TOP and above it (up, on to MAX) and at the fixed TOP (down). Written " +
	              "equal to OCR2x, no OCF2x reads set by IN in C + 2 to C + 4: the match is missed")]
	public void Tcnt2WrittenInTheDualSlopeModes (int mode, int top, int ocr, int written, bool up, int first, int second)
	{
		var setup = mode == 5
			? Sts (OCR2A, top) + Sts (OCR2B, ocr) + Sts (TCCR2A, 0x01) + Sts (TCCR2B, WGM22 | 1)
			: Sts (OCR2A, ocr) + Sts (TCCR2A, 0x01) + Sts (TCCR2B, 1);
		string Body (int wait, int pad, string reads) => setup + Wait (wait) + "        ldi r18, 0xff\n        out 0x17, r18\n" +
		                                                 $"        ldi r17, 0x{written:x2}\n        sts 0xb2, r17\n" + Nops (pad) + reads;
		// The counter at cycle t is the phase correct sequence k = t - W - 1 steps from 0 (W the TCCR2B write)
		var probe = Trace (Body (0, 0, ""), 400);
		var w = WriteCycle (probe, TCCR2B);
		var c0 = WriteCycle (probe, TCNT2);
		var target = up ? 8 : top + 3;           // k at the write: counting up at 8, or down at TOP - 3
		var wait = target - (int)(c0 - w - 1);
		Assert.That (wait, Is.GreaterThanOrEqualTo (0), "the set-up is short enough");
		var lds = "        lds r20, 0xb2\n        lds r21, 0xb2\n";
		var tifr = Reads ("        in r22, 0x17", 3);
		var traces = new[] { Trace (Body (wait, 0, lds), 2000), Trace (Body (wait, 1, lds), 2000), Trace (Body (wait, 1, tifr), 2000) };
		var c = WriteCycle (traces[0], TCNT2);
		var k = (int)(c - w - 1) % (2 * top);
		var before = k <= top ? k : 2 * top - k;
		Assert.That ((before, k < top), Is.EqualTo ((up ? 8 : top - 3, up)), "the counter and its direction in the cycle of the write");
		var tcnt = ReadsOf (traces.Take (2), TCNT2, c);
		Assert.That (tcnt.Keys, Is.SupersetOf (new[] { c + 2, c + 3 }), "the reads");
		Assert.That (new[] { tcnt[c + 2], tcnt[c + 3] }, Is.EqualTo (new[] { first, second }), "TCNT2 in C + 2 and C + 3");
		if (written == ocr) {
			var flag = mode == 5 ? OCF2B : OCF2A;
			var flags = ReadsOf (traces.Skip (2), TIFR2, c);
			Assert.That (flags.Keys, Is.SupersetOf (new[] { c + 2, c + 3, c + 4 }), "the TIFR2 reads");
			Assert.That (new[] { flags[c + 2], flags[c + 3], flags[c + 4] }.Select (f => f & flag), Is.All.Zero, "the match on the written value is missed");
		}
	}

	// ── 18.7.1 / 20.4.1: "a new counter value can be written anytime" ─────────────────────────────────────────────

	[TestCase (1, 0x10)]
	[TestCase (1, 0xFF)]
	[TestCase (2, 0x10)]
	[TestCase (2, 0xFF)]
	[TestCase (4, 0x10)]
	[TestCase (4, 0xFF)]
	[Description ("18.7.1 / 20.4.1: \"There are no special cases to consider in the Normal mode, a new counter value can be written " +
	              "anytime\", with 18.7.1 \"the Timer/Counter Overflow Flag (TOV2) will be set in the same timer clock cycle as the " +
	              "TCNT2 becomes zero\". Normal mode at clk/1, clk/8 or clk/64, TCNT2 written by STS in cycle C at every phase of the " +
	              "prescaler: the counter reads the written value up to the first timer clock T at or after C + 2 (the prescaler is " +
	              "not reset by the write, and a clock on C + 1 meets the written value, which holds through that cycle) and counts " +
	              "on from there at the prescaled rate; written 0xFF, TOV2 reads clear by IN in T - 1 and set in T")]
	public void Tcnt2WrittenAtEveryPhaseOfTheTimerClock (int cs, int value)
	{
		var n = cs switch { 1 => 1, 2 => 8, _ => 64 };
		var setup = Sts (TCCR2B, cs) + Wait (50) + "        ldi r18, 0xff\n        out 0x17, r18\n" + $"        ldi r17, 0x{value:x2}\n";
		for (var phase = 0; phase < n; phase++) {
			// The control writes the same value to SRAM: the timer clocks without the write
			var control = Trace (setup + Wait (phase) + "        sts 0x300, r17\n" + Reads ("        lds r20, 0xb2", 80), 600);
			var c = WriteCycle (control, 0x300);
			var ticks = new List<ulong> ();
			var reads = ReadsOf ([control], TCNT2, c);
			Assert.That (reads.Values.Distinct ().Count (), Is.GreaterThan (n == 64 ? 2 : 4), "the control counts");
			var traces = new List<List<Access>> ();
			for (var pad = 0; pad < 2; pad++)
				traces.Add (Trace (setup + Wait (phase) + "        sts 0xb2, r17\n" + Nops (pad) + Reads ("        lds r20, 0xb2", 80), 600));
			traces.Add (Trace (setup + Wait (phase) + "        sts 0xb2, r17\n" + Reads ("        in r21, 0x17", 160), 600));
			Assert.That (WriteCycle (traces[0], TCNT2), Is.EqualTo (c), "the write in the control's cycle");
			// The timer clocks: the cycles at which the control's count changes, from two control programs
			var control2 = Trace (setup + Wait (phase) + "        sts 0x300, r17\n        nop\n" + Reads ("        lds r20, 0xb2", 80), 600);
			var all = ReadsOf ([control, control2], TCNT2, c);
			var cycles = all.Keys.Order ().ToList ();
			for (var i = 1; i < cycles.Count; i++)
				if (cycles[i] == cycles[i - 1] + 1 && all[cycles[i]] != all[cycles[i - 1]]) ticks.Add (cycles[i]);
			// The timer clocks fall every N cycles from any one seen; the first at or after C + 2
			Assert.That (ticks, Is.Not.Empty, "a timer clock seen in the control");
			var t = c + 2 + (ulong)(((long)ticks[0] - (long)(c + 2)) % n + n) % (ulong)n;
			var tcnt = ReadsOf (traces.Take (2), TCNT2, c);
			var tifr = ReadsOf (traces.Skip (2), TIFR2, c);
			var last = Math.Min (t + (ulong)(2 * n), cycles.Last () + 1);
			Assert.Multiple (() => {
				foreach (var (cycle, read) in tcnt.Where (r => r.Key < last)) {
					var expected = cycle < t ? value : cycle < t + (ulong)n ? (value + 1) & 0xff : (value + 2) & 0xff;
					Assert.That (read, Is.EqualTo (expected), $"clk/{n}, phase {phase}: TCNT2 in cycle {cycle} (C {c}, first clock {t})");
				}
				if (value == 0xff) {
					Assert.That (tifr[t - 1] & TOV2, Is.Zero, $"clk/{n}, phase {phase}: TOV2 before the clock that wraps");
					Assert.That (tifr[t] & TOV2, Is.EqualTo (TOV2), $"clk/{n}, phase {phase}: TOV2 on the clock that wraps");
				}
			});
		}
	}

	// ── 18.4 / 20.3: counting in multi-clock steps ────────────────────────────────────────────────────────────────

	[TestCase (0)]
	[TestCase (1)]
	[TestCase (2)]
	[TestCase (3)]
	[TestCase (5)]
	[TestCase (7)]
	[Description ("18.4 / 20.3: \"Depending on the mode of operation used, the counter is cleared, incremented, or decremented at each " +
	              "timer clock (clkT2)\": the state after a step of many cycles is the one the clocks give one at a time. Each mode " +
	              "at clk/8 and clk/64 with both compare outputs connected, stepped one cycle at a time and in steps of 3, 13, 100 " +
	              "and 777 cycles: TCNT2, TIFR2 and the OC2A and OC2B pins agree at every step's end")]
	public void MultiClockStepsGiveTheSameCount (int mode)
	{
		foreach (var cs in new[] { 2, 4 })
			foreach (var stride in new[] { 3, 13, 100, 777 }) {
				var one = Sample (mode, cs, 1, stride);
				var many = Sample (mode, cs, stride, stride);
				Assert.That (many, Is.EqualTo (one), $"mode {mode}, CS {cs}, steps of {stride}");
			}
	}

	// Mode, clock select; steps of "step" cycles, sampled every "every" cycles over 4 phase correct periods at clk/64
	private List<(int, int, bool, bool)> Sample (int mode, int cs, int step, int every)
	{
		Chip ();
		Output ('A');
		Output ('B');
		Write (OCR2A, 0xa0);
		Write (OCR2B, 0x30);
		var comA = mode is 2 or 5 or 7 ? 1 : 2;
		Write (TCCR2A, comA << 6 | 2 << 4 | mode & 3);
		Write (TCCR2B, (mode & 4) << 1 | cs);
		Step ();                                 // the host's writes land with the first cycle in both runs
		var samples = new List<(int, int, bool, bool)> ();
		for (ulong cycle = 0; cycle + (ulong)step <= 4 * 510 * 64; cycle += (ulong)step) {
			_cpu.Cycles += (ulong)step;
			_cpu.Tick ();
			if ((_cpu.Cycles - 1) % (ulong)every == 0) samples.Add ((Read (TCNT2), Tifr2, High ('A'), High ('B')));
		}
		return samples;
	}

	// ── 18.5, 18.7.1, 18.11.7 / 20.5, 20.4.1, 20.10.7: each flag cleared by its own vector ─────────────────────────

	[Test (Description = "18.11.7 / 20.10.7: \"OCF2B is cleared by hardware when executing the corresponding interrupt handling vector\", " +
	                     "the same for OCF2A and TOV2; 18.5 / 20.5: \"The Output Compare Flag is automatically cleared when the interrupt " +
	                     "is executed\". Normal mode at clk/8, OCR2A = OCR2B = 0xFF, TIMSK2 = 7: the clock that takes TCNT2 from 0xFF to 0 " +
	                     "raises all three flags. The routines run in vector order, none of them writes TIFR2, and IN of TIFR2 as each " +
	                     "routine's first instruction reads its own flag cleared and the later ones still set: 0b101 in TIMER2 COMPA, " +
	                     "0b001 in TIMER2 COMPB, 0 in TIMER2 OVF")]
	public void EachFlagIsClearedByItsOwnVector ()
	{
		var body = "        ldi r20, 0xee\n        ldi r21, 0xee\n        ldi r22, 0xee\n        clr r23\n" +
		           Sts (OCR2A, 0xff) + Sts (OCR2B, 0xff) + Sts (TIMSK2, 7) + Sts (TCNT2, 0xfe) + Sts (TCCR2B, 2) +
		           "        sei\n" + Wait (60) + "        lds r27, 0xb2\n";
		var cpu = Chip (body);
		var decoder = new NativeLutDecoder ();
		while (cpu.Cycles < 200) { decoder.Decode (cpu); cpu.Tick (); }
		var r = cpu.Mmio.Data;
		Assert.Multiple (() => {
			Assert.That ((r[28], r[29], r[30]), Is.EqualTo (((byte)1, (byte)2, (byte)3)), "COMPA, COMPB, OVF in that order");
			Assert.That (r[20], Is.EqualTo (OCF2B | TOV2), "in TIMER2 COMPA");
			Assert.That (r[21], Is.EqualTo (TOV2), "in TIMER2 COMPB");
			Assert.That (r[22], Is.Zero, "in TIMER2 OVF");
			Assert.That (r[27], Is.InRange (1, 0xf0), "the timer runs on: no second round of flags yet");
		});
	}

	// ── OC2x and the registers after a reset in mid-run ───────────────────────────────────────────────────────────

	[Test (Description = "18.11.1 to 18.11.8 / 20.10.1 to 20.10.6: the initial value of TCCR2A, TCCR2B, TCNT2, OCR2A, OCR2B, TIMSK2, " +
	                     "TIFR2 and ASSR is 0. The Timer/Counter2 chapters do not have the sentence of 15.6 and 16.8 (\"If a system reset " +
	                     "occur, the OC0x Register is reset to 0\"); the emulator does the same for OC2x. Timer/Counter2 running in " +
	                     "inverting fast PWM with OC2A and OC2B set and its flags raised is reset: every register reads 0, the counter " +
	                     "stands still, and OC2A and OC2B connected again with COM2x = 1 in normal mode show their registers' 0")]
	public void ResetReturnsEveryTimer2RegisterAndOc2xToZero ()
	{
		Output ('A');
		Output ('B');
		Write (OCR2A, 0x40);
		Write (OCR2B, 0x50);
		Write (TCCR2A, 0xf3);
		Write (TIMSK2, 7);
		Write (TCCR2B, 1);
		Step (360);
		Assert.Multiple (() => {
			Assert.That (Tifr2 & 7, Is.EqualTo (7), "flags raised before the reset");
			Assert.That (High ('A') && High ('B'), Is.True, "OC2A and OC2B set before the reset");
		});
		_cpu.Reset ();
		Step (50);
		Assert.Multiple (() => {
			foreach (var register in new[] { TCCR2A, TCCR2B, TCNT2, OCR2A, OCR2B, TIMSK2, TIFR2, ASSR })
				Assert.That (Read (register), Is.Zero, $"0x{register:x2} after the reset");
		});
		Output ('A');
		Output ('B');
		Write (TCCR2A, 0x50);
		Step (2);
		Assert.Multiple (() => {
			Assert.That (High ('A'), Is.False, "OC2A register 0 after the reset");
			Assert.That (High ('B'), Is.False, "OC2B register 0 after the reset");
		});
	}

	// ── Table 18-8 / 20-8: the reserved modes 4 and 6 ─────────────────────────────────────────────────────────────

	[TestCase (4)]
	[TestCase (6)]
	[Description ("Table 18-8 / 20-8: modes 4 and 6 \"Reserved\", with \"-\" for TOP, the update of OCRx and the TOV flag. What the " +
	              "emulator does (docs/compat/index.md: \"a reserved timer mode counts as normal mode\"): TCNT2 counts to 0xFF and " +
	              "wraps to 0 with TOV2 there; OCR2A and OCR2B are written directly (read back at once, matched at the written value " +
	              "with the timer running); OCF2A and OCF2B are set by their matches; and the OC2x registers do not move, neither on " +
	              "a match nor by FOC2x, so the pins show the register's 0 with COM2x = 01, 10 or 11")]
	public void ReservedModeCountsAsNormalWithStillOc2x (int mode)
	{
		Output ('A');
		Output ('B');
		Write (TCCR2B, WGM22);                   // mode 4 or 6 selected with the timer stopped
		Write (TCCR2A, mode & 3);
		Write (OCR2A, 0x20);
		Write (OCR2B, 0x30);
		Assert.That ((Read (OCR2A), Read (OCR2B)), Is.EqualTo ((0x20, 0x30)), "OCR2x read back at once");
		foreach (var com in new[] { 1, 2, 3 }) {
			Write (TCCR2A, com << 6 | com << 4 | mode & 3);
			Write (TCCR2B, WGM22 | 0xc0);         // FOC2A and FOC2B
			Step ();
			Assert.That ((High ('A'), High ('B')), Is.EqualTo ((false, false)), $"COM2x = {com}: FOC2x leaves OC2x at 0");
		}
		Write (TCNT2, 0);
		Write (TIFR2, 7);
		Write (TCCR2B, WGM22 | 1);
		var values = new List<int> ();
		var levels = new HashSet<(bool, bool)> ();
		var flagAt = new Dictionary<int, int> ();
		for (var i = 0; i < 600; i++) {
			Step ();
			var tcnt = Read (TCNT2);
			values.Add (tcnt);
			levels.Add ((High ('A'), High ('B')));
			foreach (var f in new[] { OCF2A, OCF2B, TOV2 })
				if ((Tifr2 & f) != 0 && !flagAt.ContainsKey (f)) flagAt[f] = tcnt;
		}
		Assert.Multiple (() => {
			Assert.That (values.Max (), Is.EqualTo (0xff), "TOP 0xFF");
			Assert.That (values.Zip (values.Skip (1), (a, b) => b == ((a + 1) & 0xff)).All (x => x), Is.True, "counting up by one, wrapping at 0xFF");
			Assert.That (flagAt, Is.EquivalentTo (new Dictionary<int, int> { [OCF2A] = 0x21, [OCF2B] = 0x31, [TOV2] = 0 }), "flags on the clock that leaves 0x20, 0x30 and 0xFF");
			Assert.That (levels, Is.EquivalentTo (new[] { (false, false) }), "OC2A and OC2B never move");
		});
	}
}
