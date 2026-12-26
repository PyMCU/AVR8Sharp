using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Timer/Counter2 of the ATmega328P (18) and of the ATmega2560 (20, word for word the same in what is tested here, the
/// fixture with true) driven by firmware, cycle by cycle. Its registers TCCR2A, TCCR2B, TCNT2,
/// OCR2A, OCR2B and ASSR (0xB0 to 0xB6) and TIMSK2 (0x70) are outside the reach of OUT and IN: firmware writes them
/// by STS and reads them by LDS, which access in their second cycle ("The internal data SRAM access is performed in
/// two clkCPU cycles", Figure 8-4). TIFR2 (I/O 0x17) and GTCCR (I/O 0x23) are reached both ways. Every access the
/// firmware makes is logged with the cycle in which it is made; several programs that differ only by NOPs placed
/// after the set-up read the same timer at every cycle around the event a figure or a sentence dates.
/// On TOSC1 the phase of the crystal is the emulator's to choose ("The phase of the TOSC clock ... is essentially
/// unpredictable"): it puts TOSC1 edge k on the first CPU cycle at or after k * 488.28125 counted from the cycle of
/// the STS that sets AS2, and <see cref="EdgesAreWhereTheCounterMoves"/> checks that against the counter itself.
/// </summary>
[TestFixture (false)]
[TestFixture (true)]
public class Timer2FirmwareCycle (bool mega)
{
	const int TIFR2 = 0x37, GTCCR = 0x43, TCCR2A = 0xb0, TCCR2B = 0xb1, TCNT2 = 0xb2, OCR2A = 0xb3, ASSR = 0xb6;
	const int TCNT0 = 0x46, PINB = 0x23;

	private sealed record Access (ulong Cycle, bool Write, int Address, int Value);

	// Runs the program for the given cycles and returns every LDS, STS, IN and OUT with the cycle of its access
	private List<Access> Trace (string body, ulong cycles)
	{
		var source = "        rjmp main\n.org 0x68\nmain:\n" + body + "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 2048);
		_ = new GpioPort (cpu, mega ? GpioPort.Mega2560PortBConfig : GpioPort.PortBConfig);
		_ = new GpioPort (cpu, mega ? GpioPort.Mega2560PortDConfig : GpioPort.PortDConfig);
		_ = new TimerPeripheral (cpu, mega ? TimerPeripheral.Mega2560Timer0Config : TimerPeripheral.Timer0Config);
		_ = new TimerPeripheral (cpu, mega ? TimerPeripheral.Mega2560Timer2Config : TimerPeripheral.Timer2Config);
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

	// 3 n cycles, n up to 256 (0 is none)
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

	private static string Reads (string instruction, int count) => string.Concat (Enumerable.Repeat (instruction + "\n", count));

	// The reads of one address over several programs, by the cycle of the read; each cycle read must give one value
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

	// ── Synchronous: the timing diagrams, Figures 18-8 to 18-11 ───────────────────────────────────────────────────

	// The setup, then a pad of 0 to padMax NOPs, then reads: LDS TCNT2 back to back, and IN and LDS of TIFR2
	private List<List<Access>> Around (string setup, int wait, int padMax, int reads)
	{
		var traces = new List<List<Access>> ();
		for (var pad = 0; pad <= padMax; pad++) {
			traces.Add (Trace (setup + Wait (wait + pad) + Reads ("        lds r20, 0xb2", reads), 6000));
			traces.Add (Trace (setup + Wait (wait + pad) + Reads ("        in r21, 0x17", reads), 6000));
			traces.Add (Trace (setup + Wait (wait + pad) + Reads ("        lds r22, 0x37", reads), 6000));
		}
		return traces;
	}

	[Test (Description = "Figure 18-8 (no prescaling) and 18.7.1: \"the Timer/Counter Overflow Flag (TOV2) will be set in the same " +
	                     "timer clock cycle as the TCNT2 becomes zero\". TCCR2B = 1 written by STS in cycle W: the counter reads 0 in " +
	                     "W + 1 (the clock of the landing goes with what was selected before), 1 in W + 2, MAX in W + 256 and BOTTOM in " +
	                     "W + 257; TOV2 reads clear by IN and by LDS in W + 256 and set in W + 257")]
	public void OverflowWithoutPrescalingFigure18_8 ()
	{
		const string setup = "        ldi r16, 1\n        sts 0xb1, r16\n";
		var traces = Around (setup, 240, 3, 12);
		var w = WriteCycle (traces[0], TCCR2B);
		var tcnt = ReadsOf (traces, TCNT2, w);
		var tifr = ReadsOf (traces, TIFR2, w);
		Assert.That (tcnt.Keys.Concat (tifr.Keys), Has.Member (w + 256).And.Member (w + 257), "reads around the overflow");
		Assert.Multiple (() => {
			foreach (var (cycle, value) in tcnt) Assert.That (value, Is.EqualTo ((int)((cycle - w - 1) % 256)), $"TCNT2 in cycle {cycle}");
			foreach (var (cycle, value) in tifr) Assert.That (value & 1, Is.EqualTo (cycle >= w + 257 ? 1 : 0), $"TOV2 in cycle {cycle}");
		});
	}

	[TestCase (0, 0, 0, TestName = "Figure18_9OverflowAtClk8")]
	[TestCase (0, 20, 1, TestName = "Figure18_10CompareFlagAtClk8")]
	[TestCase (2, 20, 1, TestName = "Figure18_11CtcAtClk8")]
	[Description ("Figures 18-9, 18-10 and 18-11 (clk_I/O/8): TCNT2 holds each value for eight cycles; TOV2 rises on the clock " +
	              "edge that takes TCNT2 from MAX to BOTTOM, OCF2A on the edge from OCR2A to OCR2A + 1, and in CTC on the edge that " +
	              "clears TCNT2 from TOP to BOTTOM. Read by LDS TCNT2 and by IN and LDS of TIFR2 at every cycle around it")]
	public void PrescaledTimingDiagrams (int wgm, int ocr2a, int flag)
	{
		var setup = $"        ldi r16, {ocr2a}\n        sts 0xb3, r16\n        ldi r16, {wgm}\n        sts 0xb0, r16\n" +
		            "        ldi r16, 2\n        sts 0xb1, r16\n";
		var top = wgm == 2 ? ocr2a : 255;
		var at = flag == 0 ? 255 : ocr2a;
		// The event: the clock that takes TCNT2 from "at" to the next value, after about 8 * (at + 1) cycles
		var traces = Around (setup, 8 * at + 8 - 24, 12, 14);
		var w = WriteCycle (traces[0], TCCR2B);
		var tcnt = ReadsOf (traces, TCNT2, w);
		var tifr = ReadsOf (traces, TIFR2, w);
		var next = at == top ? 0 : at + 1;
		var t = tcnt.Keys.Order ().First (c => tcnt[c] == next && tcnt.TryGetValue (c - 1, out var before) && before == at);
		var bit = 1 << flag;
		Assert.That (Enumerable.Range (-9, 18).All (i => tcnt.ContainsKey ((ulong)((long)t + i))), Is.True, "TCNT2 read at every cycle around the event");
		Assert.That (Enumerable.Range (-2, 4).All (i => tifr.ContainsKey ((ulong)((long)t + i))), Is.True, "TIFR2 read at every cycle around the event");
		Assert.Multiple (() => {
			for (var i = 1; i <= 8; i++) Assert.That (tcnt[t - (ulong)i], Is.EqualTo (at), $"TCNT2 {i} cycles before the edge");
			Assert.That (tcnt[t - 9], Is.EqualTo (at - 1), "the value before");
			for (var i = 0; i < 8; i++) Assert.That (tcnt[t + (ulong)i], Is.EqualTo (next), $"TCNT2 {i} cycles after the edge");
			Assert.That (tifr[t - 2] & bit, Is.Zero);
			Assert.That (tifr[t - 1] & bit, Is.Zero, "the cycle before the edge");
			Assert.That (tifr[t] & bit, Is.EqualTo (bit), "the cycle of the edge");
			Assert.That (tifr[t + 1] & bit, Is.EqualTo (bit));
		});
	}

	// ── Synchronous: TCNT2 written, 18.4 and 18.5.2 ───────────────────────────────────────────────────────────────

	[Test (Description = "18.4: \"A CPU write overrides (has priority over) all counter clear or count operations\", by the landing " +
	                     "rule: TCNT2 = 0x40 written by STS in cycle C at clk/1 reads 0x40 in C + 1 and counts from there; LDS right " +
	                     "after the STS reads in C + 2 and C + 4: 0x41 and 0x43. A NOP between them moves the reads to C + 3 and C + 5")]
	public void Tcnt2WriteByStsIsTheCountFromTheLanding ()
	{
		const string setup = "        ldi r16, 1\n        sts 0xb1, r16\n        ldi r16, 0x40\n        sts 0xb2, r16\n";
		var traces = new[] {
			Trace (setup + "        lds r20, 0xb2\n        lds r21, 0xb2\n", 200),
			Trace (setup + "        nop\n        lds r20, 0xb2\n        lds r21, 0xb2\n", 200),
		};
		var c = WriteCycle (traces[0], TCNT2);
		var reads = ReadsOf (traces, TCNT2, c);
		Assert.That (reads, Is.EqualTo (new Dictionary<ulong, int> { [c + 2] = 0x41, [c + 3] = 0x42, [c + 4] = 0x43, [c + 5] = 0x44 }));
	}

	// OCR2A = 0x40, clk/1; TCNT2 written by STS in cycle C, then INs of TIFR2 in C + 1 to C + 6
	private List<int> CompareAfterTcnt2Write (int value, int cs = 1)
	{
		var trace = Trace ($"        ldi r16, 0x40\n        sts 0xb3, r16\n        ldi r16, {cs}\n        sts 0xb1, r16\n        ldi r16, {value}\n" +
		                   "        sts 0xb2, r16\n" + Reads ("        in r20, 0x17", 6) + "        ldi r16, 1\n        sts 0xb1, r16\n" +
		                   Reads ("        in r20, 0x17", 300), 1000);
		var c = WriteCycle (trace, TCNT2);
		var ins = trace.Where (a => !a.Write && a.Address == TIFR2).ToList ();
		Assert.That (ins.Take (6).Select (a => a.Cycle), Is.EqualTo (Enumerable.Range (1, 6).Select (i => c + (ulong)i)), "the reads");
		return ins.Select (a => a.Value & 2).ToList ();
	}

	[Test (Description = "18.5.2: \"All CPU write operations to the TCNT2 Register will block any compare match that occurs in the next " +
	                     "timer clock cycle\": TCNT2 written equal to OCR2A by STS at clk/1 holds the value through the landing and leaves " +
	                     "it on the next clock with no OCF2A; written one below, the match on the second clock sets OCF2A in C + 3")]
	public void Tcnt2WriteBlocksTheMatchOfTheNextTimerClock ()
	{
		var equal = CompareAfterTcnt2Write (0x40);
		var below = CompareAfterTcnt2Write (0x3f);
		Assert.Multiple (() => {
			Assert.That (equal.Take (6), Is.All.Zero, "written equal: the match is blocked");
			Assert.That (below.Take (6), Is.EqualTo (new[] { 0, 0, 2, 2, 2, 2 }), "written one below: OCF2A in C + 3");
		});
	}

	[Test (Description = "18.5.2: \"... even when the timer is stopped. This feature allows OCR2x to be initialized to the same value as " +
	                     "TCNT2 without triggering an interrupt when the Timer/Counter clock is enabled\": TCNT2 = OCR2A written by STS " +
	                     "with the timer stopped, then clk/1 started: no OCF2A while TCNT2 leaves the value")]
	public void Tcnt2WriteBlocksTheMatchWhenStopped ()
	{
		var flags = CompareAfterTcnt2Write (0x40, cs: 0);
		Assert.That (flags.Take (200), Is.All.Zero);
	}

	// ── PSRASY on the I/O clock, 18.10 and 18.11.9 ────────────────────────────────────────────────────────────────

	// Timer/Counter2 at clk/N counting, PSRASY written by OUT in cycle C or by STS (its access in C), then LDS of TCNT2
	// in C + N, C + 1 + N, ... (LDS starting in C + N - 1)
	[TestCase (false, 2, 8)]
	[TestCase (true, 2, 8)]
	[TestCase (false, 3, 32)]
	[TestCase (true, 3, 32)]
	[TestCase (false, 4, 64)]
	[TestCase (true, 4, 64)]
	[Description ("18.10: \"Setting the PSRASY bit in GTCCR resets the prescaler\", and 18.11.9 PSRASY \"is normally cleared " +
	              "immediately by hardware\". By the landing rule, as for PSRSYNC: the prescaler holds zero through C + 1 and the " +
	              "next count of TCNT2 is on the clock of C + 1 + N; LDS reads it in C + 1 + N, not in C + N. GTCCR reads zero by " +
	              "IN in C + 1")]
	public void PsrasyRestartsTheTimer2PrescalerAtTheLanding (bool sts, int cs, int n)
	{
		var write = sts ? "        sts 0x43, r17\n" : "        nop\n        out 0x23, r17\n";
		var program = $"        ldi r16, {cs}\n        sts 0xb1, r16\n" + Delay (40) + "        ldi r17, 2\n" + write + "        in r18, 0x23\n";
		var traces = new[] {
			Trace (program + Nops (n - 3) + "        lds r20, 0xb2\n        lds r21, 0xb2\n", 600),
			Trace (program + Nops (n - 2) + "        lds r20, 0xb2\n        lds r21, 0xb2\n", 600),
		};
		var c = WriteCycle (traces[0], GTCCR);
		var tcnt = ReadsOf (traces, TCNT2, c);
		var gtccr = ReadsOf (traces, GTCCR, c);
		Assert.That (tcnt.Keys, Is.SupersetOf (new[] { c + (ulong)n, c + 1 + (ulong)n }), "the reads");
		Assert.Multiple (() => {
			Assert.That (gtccr[c + 1], Is.Zero, "PSRASY cleared at once");
			Assert.That (tcnt[c + 1 + (ulong)n], Is.EqualTo (tcnt[c + (ulong)n] + 1), "the count on C + 1 + N");
			Assert.That (tcnt[c + 2 + (ulong)n], Is.EqualTo (tcnt[c + 1 + (ulong)n]), "none on C + 2 + N");
		});
	}

	[Test (Description = "17.4.1 TSM: \"the value that is written to the PSRASY and PSRSYNC bits is kept, hence keeping the " +
	                     "corresponding prescaler reset signals asserted. This ensures that the corresponding Timer/Counters are halted " +
	                     "... When the TSM bit is written to zero, the PSRASY and PSRSYNC bits are cleared by hardware, and the " +
	                     "Timer/Counters start counting simultaneously\", with 18.11.9 \"The bit will not be cleared by hardware if the " +
	                     "TSM bit is set\": Timer/Counter0 and Timer/Counter2 at clk/8 under TSM, PSRASY and PSRSYNC read one and the " +
	                     "counters stand; released by OUT in cycle C, both count first on the clock of C + 9")]
	public void TsmHoldsPsrasyAndReleasesTimer2WithTimer0 ()
	{
		var setup = "        ldi r16, 0x83\n        out 0x23, r16\n        ldi r16, 2\n        out 0x25, r16\n        sts 0xb1, r16\n" +
		            Delay (30) + "        in r18, 0x23\n        lds r19, 0xb2\n        in r19, 0x26\n        ldi r16, 0\n        out 0x23, r16\n";
		// After the release by OUT in C: LDS TCNT2 in C + 8 then IN TCNT0 in C + 9; IN TCNT0 in C + 8; LDS TCNT2 in C + 9
		var traces = new[] {
			Trace (setup + Nops (6) + "        lds r21, 0xb2\n        in r20, 0x26\n", 400),
			Trace (setup + Nops (7) + "        in r20, 0x26\n", 400),
			Trace (setup + Nops (7) + "        lds r21, 0xb2\n", 400),
		};
		var c = WriteCycle (traces[0], GTCCR, 1);
		var held = traces[0].Where (a => !a.Write && a.Cycle < c).Select (a => (a.Address, a.Value));
		Assert.That (held, Is.EqualTo (new[] { (GTCCR, 0x83), (TCNT2, 0), (TCNT0, 0) }), "halted under TSM, PSRASY and PSRSYNC kept");
		var tcnt2 = ReadsOf (traces, TCNT2, c);
		var tcnt0 = ReadsOf (traces, TCNT0, c);
		Assert.Multiple (() => {
			Assert.That (tcnt2, Is.EqualTo (new Dictionary<ulong, int> { [c + 8] = 0, [c + 9] = 1 }), "TCNT2");
			Assert.That (tcnt0, Is.EqualTo (new Dictionary<ulong, int> { [c + 8] = 0, [c + 9] = 1 }), "TCNT0");
		});
	}

	// ── Asynchronous: 18.9, 18.11.8, 18.11.9 ─────────────────────────────────────────────────────────────────────

	private static ulong Edge (ulong c0, ulong k) => c0 + (k * 15625 + 31) / 32;

	private const string Async = "        ldi r16, 0x20\n        sts 0xb6, r16\n";

	[Test (Description = "The phase the emulator gives TOSC1, checked against the counter: with AS2 set by STS in cycle C0 and " +
	                     "TCCR2B = 1 latched, LDS of TCNT2 reads a new value from the cycle of each edge C0 + ceil(k * 488.28125) on")]
	public void EdgesAreWhereTheCounterMoves ()
	{
		var traces = new List<List<Access>> ();
		for (var pad = 0; pad < 2; pad++)
			traces.Add (Trace (Async + "        ldi r16, 1\n        sts 0xb1, r16\n" + Nops (pad) + Reads ("        lds r20, 0xb2", 1400), 3000));
		var c0 = WriteCycle (traces[0], ASSR);
		var reads = ReadsOf (traces, TCNT2, c0 + 10);
		Assert.Multiple (() => {
			for (ulong k = 3; k <= 5; k++) {
				Assert.That (reads[Edge (c0, k) - 1], Is.EqualTo ((int)k - 3), $"the cycle before edge {k}");
				Assert.That (reads[Edge (c0, k)], Is.EqualTo ((int)k - 2), $"the cycle of edge {k}");
			}
		});
	}

	// AS2 set, then a TCNT2 write by STS whose access is "offset" cycles from TOSC1 edge 4, then LDS of TCNT2 or of
	// ASSR back to back, with and without a NOP before them; returns the reads of TCNT2 and ASSR and C0
	private (Dictionary<ulong, int> Tcnt, Dictionary<ulong, int> Assr, ulong C0) LatchAround (int offset)
	{
		string Body (int pad) => Async + "        ldi r17, 0x5a\n" + Wait (pad) + "        sts 0xb2, r17\n" + Delay (150);
		var probe = Trace (Body (300), 2000);
		var c0 = WriteCycle (probe, ASSR);
		var pad = 300 + (int)((long)Edge (c0, 4) + offset - (long)WriteCycle (probe, TCNT2));
		var tcnt = new List<List<Access>> ();
		var assr = new List<List<Access>> ();
		for (var p = 0; p < 2; p++) {
			tcnt.Add (Trace (Body (pad) + Nops (p) + Reads ("        lds r20, 0xb2", 700), 5000));
			assr.Add (Trace (Body (pad) + Nops (p) + Reads ("        lds r21, 0xb6", 700), 5000));
		}
		Assert.That (WriteCycle (tcnt[0], TCNT2), Is.EqualTo ((ulong)((long)Edge (c0, 4) + offset)), "the write");
		return (ReadsOf (tcnt, TCNT2, c0), ReadsOf (assr, ASSR, c0), c0);
	}

	[TestCase (-2, 5UL, TestName = "WrittenTwoCyclesBeforeAnEdgeLatchesOnTheSecondEdgeAfterIt")]
	[TestCase (-1, 5UL, TestName = "WrittenInTheCycleBeforeAnEdgeLatchesOnTheEdgeAfterIt")]
	[TestCase (0, 6UL, TestName = "WrittenInTheCycleOfAnEdgeLatchesOnTheSecondEdgeAfterIt")]
	[Description ("18.9: \"When writing to one of the registers TCNT2, OCR2x, or TCCR2x, the value is transferred to a temporary " +
	              "register, and latched after two positive edges on TOSC1\"; 18.11.8 TCN2UB: \"When TCNT2 has been updated from the " +
	              "temporary storage register, this bit is cleared by hardware\", and \"When reading TCNT2, the actual timer value " +
	              "is read\". TCNT2 written by STS with the timer stopped. Written two cycles or one cycle before edge 4 (the " +
	              "latter lands at the edge's instant, before it) it counts edges 4 and 5 and latches on edge 5; written in the " +
	              "cycle of edge 4 it comes after that edge and latches on edge 6. LDS of TCNT2 reads " +
	              "0 and LDS of ASSR reads AS2 | TCN2UB up to the cycle before the latching edge, 0x5A and AS2 from its cycle on")]
	public void Tcnt2WriteLatchesOnTheSecondToscEdgeAfterItsLanding (int offset, ulong latchEdge)
	{
		var (tcnt, assr, c0) = LatchAround (offset);
		var e = Edge (c0, latchEdge);
		Assert.That (tcnt.Keys, Is.SupersetOf (new[] { e - 1, e, e + 1 }), "TCNT2 read around the latch");
		Assert.That (assr.Keys, Is.SupersetOf (new[] { e - 1, e, e + 1 }), "ASSR read around the latch");
		var written = (ulong)((long)Edge (c0, 4) + offset);
		Assert.Multiple (() => {
			foreach (var (cycle, value) in tcnt.Where (r => r.Key > written)) Assert.That (value, Is.EqualTo (cycle >= e ? 0x5a : 0), $"TCNT2 in cycle {cycle}");
			foreach (var (cycle, value) in assr.Where (r => r.Key > written)) Assert.That (value, Is.EqualTo (cycle >= e ? 0x20 : 0x30), $"ASSR in cycle {cycle}");
		});
	}

	// AS2, OCR2A = 10 and TCCR2B = 1 written; TCNT2 leaves 10 on TOSC1 edge 13; reads of TIFR2 by IN or LDS around it
	[Test (Description = "18.9: \"During asynchronous operation, the synchronization of the Interrupt Flags for the asynchronous timer " +
	                     "takes 3 processor cycles plus one timer cycle. The timer is therefore advanced by at least one before the " +
	                     "processor can read the timer value causing the setting of the Interrupt Flag\": the match of TCNT2 = OCR2A = 10 " +
	                     "acts on the timer clock that takes TCNT2 to 11, TOSC1 edge 13 in cycle E; OCF2A reads clear by IN and by LDS in " +
	                     "E + 2 and set in E + 3. TOV2 is set three cycles after the timer clock that follows the one taking TCNT2 to " +
	                     "zero: clear in E259 + 2, set in E259 + 3")]
	public void AsynchronousFlagsReachTifr2ThreeCyclesAfterTheTimerClock ()
	{
		const string setup = Async + "        ldi r16, 10\n        sts 0xb3, r16\n        ldi r16, 1\n        sts 0xb1, r16\n";
		var probe = Trace (setup, 50);
		var c0 = WriteCycle (probe, ASSR);
		var setupEnd = probe.Last ().Cycle + 1;
		var traces = new List<List<Access>> ();
		foreach (var (edge, until) in new[] { (13UL, 7000UL), (259UL, 127000UL) }) {
			var startAt = (int)(Edge (c0, edge) - setupEnd) - 6;
			for (var pad = 0; pad < 2; pad++) {
				traces.Add (TraceFrom (setup, startAt + pad, "        in r20, 0x17", until));
				traces.Add (TraceFrom (setup, startAt + pad, "        lds r20, 0x37", until));
			}
		}
		var tifr = ReadsOf (traces, TIFR2, c0);
		var e13 = Edge (c0, 13);
		var e259 = Edge (c0, 259);
		Assert.That (tifr.Keys, Is.SupersetOf (new[] { e13 + 2, e13 + 3, e259 + 2, e259 + 3 }), "the reads");
		Assert.Multiple (() => {
			Assert.That (tifr[e13 + 1] & 2, Is.Zero);
			Assert.That (tifr[e13 + 2] & 2, Is.Zero, "OCF2A two cycles after the edge");
			Assert.That (tifr[e13 + 3] & 2, Is.EqualTo (2), "OCF2A three cycles after the edge");
			Assert.That (tifr[e259 + 2] & 1, Is.Zero, "TOV2 two cycles after the edge");
			Assert.That (tifr[e259 + 3] & 1, Is.EqualTo (1), "TOV2 three cycles after the edge");
		});
	}

	// The setup, a wait of "cycles" cycles, then reads
	private List<Access> TraceFrom (string setup, int cycles, string read, ulong until)
	{
		var body = setup;
		var loops = Math.Max (0, (cycles - 2) / 768);
		var left = cycles;
		for (var i = 0; i < loops; i++) { body += Delay (256); left -= 768; }
		body += Delay (left / 3) + Nops (left % 3);
		return Trace (body + Reads (read, 40), until);
	}

	[TestCase (false, TestName = "PsrasyByOutReadsOneUntilTheNextToscEdge")]
	[TestCase (true, TestName = "PsrasyByStsReadsOneUntilTheNextToscEdge")]
	[Description ("18.11.9 PSRASY: \"If the bit is written when Timer/Counter2 is operating in asynchronous mode, the bit will remain " +
	              "one until the prescaler has been reset\", on the next TOSC1 edge. Written in the cycle before edge 6 (it lands at " +
	              "the edge's instant, before it) the reset is that edge: IN of GTCCR reads one in E6 - 1 and zero in E6. Written in " +
	              "the cycle of edge 6 it waits for edge 7: one in E7 - 1, zero in E7")]
	public void PsrasyAsynchronousReadsOneUntilTheNextToscEdge (bool sts)
	{
		foreach (var offset in new[] { -1, 0 }) {
			var write = sts ? "        sts 0x43, r17\n" : "        out 0x23, r17\n";
			string Body (int pad) => Async + "        ldi r16, 4\n        sts 0xb1, r16\n        ldi r17, 2\n" + Wait (pad) + write;
			var probe = Trace (Body (300), 2000);
			var c0 = WriteCycle (probe, ASSR);
			var pad = 300 + (int)((long)Edge (c0, 6) + offset - (long)WriteCycle (probe, GTCCR));
			var trace = Trace (Body (pad) + Reads ("        in r20, 0x23", 600), 4000);
			var c = WriteCycle (trace, GTCCR);
			Assert.That (c, Is.EqualTo ((ulong)((long)Edge (c0, 6) + offset)), "the write");
			var reset = Edge (c0, offset < 0 ? 6UL : 7UL);
			var reads = ReadsOf ([trace], GTCCR, c);
			Assert.Multiple (() => {
				foreach (var (cycle, value) in reads) Assert.That (value, Is.EqualTo (cycle >= reset ? 0 : 2), $"GTCCR in cycle {cycle}, offset {offset}");
			});
		}
	}

	[Test (Description = "18.9: \"The Output Compare pin is changed on the timer clock and is not synchronized to the processor clock\": " +
	                     "OC2A (PB3 on the ATmega328P, PB4 on the ATmega2560) toggled in CTC by the match on TOSC1 edge 13 (cycle E) moves at the start of E; through the pin " +
	                     "synchroniser (Figure 14-4) IN PINB reads it from E + 1")]
	public void Oc2aMovesOnTheToscEdge ()
	{
		var oc2a = mega ? 0x10 : 0x08;
		var setup = $"        ldi r16, {oc2a}\n        out 0x04, r16\n" + Async + "        ldi r16, 10\n        sts 0xb3, r16\n" +
		                     "        ldi r16, 0x42\n        sts 0xb0, r16\n        ldi r16, 1\n        sts 0xb1, r16\n";
		var probe = Trace (setup, 50);
		var c0 = WriteCycle (probe, ASSR);
		var setupEnd = probe.Last ().Cycle + 1;
		var e13 = Edge (c0, 13);
		var trace = TraceFrom (setup, (int)(e13 - setupEnd) - 4, "        in r20, 0x03", 7000);
		var pinb = ReadsOf ([trace], PINB, c0);
		Assert.That (pinb.Keys, Is.SupersetOf (new[] { e13 - 1, e13, e13 + 1 }));
		Assert.Multiple (() => {
			Assert.That (pinb[e13 - 1] & oc2a, Is.Zero);
			Assert.That (pinb[e13] & oc2a, Is.Zero, "the cycle of the edge: the synchroniser");
			Assert.That (pinb[e13 + 1] & oc2a, Is.EqualTo (oc2a), "the cycle after");
		});
	}
}
