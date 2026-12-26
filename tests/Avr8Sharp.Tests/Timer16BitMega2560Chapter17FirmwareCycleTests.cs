using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega2560 (2549Q) chapter 17, 16-bit Timer/Counter1, 3, 4 and 5: every statement that gives a clock cycle or a
/// clock edge, and every statement about the 16-bit access through TEMP, pinned with firmware on each of the four timers
/// and, where the statement is about a compare channel, on each of A, B and C. TCNTn, OCRnx, ICRn and TCCRnx lie in the
/// extended I/O space (0x80 to 0x12D): only STS and LDS reach them, and both access in their second cycle. TIFR1, 3, 4
/// and 5 (I/O 0x16, 0x18, 0x19, 0x1A), PORTB/PINB, PORTD and PORTE/PINE are reached by OUT and IN as well; PORTH/PINH and
/// PORTL/PINL only by STS and LDS. A write in cycle C lands at the end of C; "C + k" below is the cycle a read is made in.
/// </summary>
[TestFixture]
public class Timer16BitMega2560Chapter17FirmwareCycle
{
	// Timer/Countern: TCCRnA address, TIFRn I/O address, the port of its OCnA/B/C pins (PORT, PIN, DDR, bit of OCnA), the
	// port of ICPn and of Tn (PORT, DDR, bit)
	public sealed record T (int N, int B, int TifrIo, int Port, int Pin, int Ddr, int OcBit, int IcpPort, int IcpDdr, int IcpBit,
		int TPort, int TDdr, int TBit)
	{
		public int Tccra => B;
		public int Tccrb => B + 1;
		public int Tccrc => B + 2;
		public int Tcnt => B + 4;
		public int Icr => B + 6;
		public int Ocr (int ch) => B + 8 + 2 * ch;
		public bool PinByIn => Pin < 0x40;
		public override string ToString () => $"Timer{N}";
	}

	public static readonly T[] Timers =
	[
		new (1, 0x80, 0x16, 0x25, 0x23, 0x24, 5, 0x2b, 0x2a, 4, 0x2b, 0x2a, 6),          // OC1A/B/C PB5/6/7, ICP1 PD4, T1 PD6
		new (3, 0x90, 0x18, 0x2e, 0x2c, 0x2d, 3, 0x2e, 0x2d, 7, 0x2e, 0x2d, 6),          // OC3A/B/C PE3/4/5, ICP3 PE7, T3 PE6
		new (4, 0xa0, 0x19, 0x102, 0x100, 0x101, 3, 0x10b, 0x10a, 0, 0x102, 0x101, 7),   // OC4A/B/C PH3/4/5, ICP4 PL0, T4 PH7
		new (5, 0x120, 0x1a, 0x10b, 0x109, 0x10a, 3, 0x10b, 0x10a, 1, 0x10b, 0x10a, 2),  // OC5A/B/C PL3/4/5, ICP5 PL1, T5 PL2
	];

	private static readonly string[] Ch = ["A", "B", "C"];

	// Runs the program on the ATmega2560 configs of ports B, D, E, H, L and Timer/Counter0, 1, 3, 4, 5; returns r16 to r31
	private static byte[] Run (string body, int steps = 500)
	{
		var source = "        rjmp main\n.org 0x100\nmain:\n" + body + "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 8192);
		_ = new GpioPort (cpu, GpioPort.Mega2560PortBConfig);
		_ = new GpioPort (cpu, GpioPort.Mega2560PortDConfig);
		_ = new GpioPort (cpu, GpioPort.Mega2560PortEConfig);
		_ = new GpioPort (cpu, GpioPort.Mega2560PortHConfig);
		_ = new GpioPort (cpu, GpioPort.Mega2560PortLConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer0Config);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer1Config);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer3Config);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer4Config);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer5Config);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < steps; i++) { decoder.Decode (cpu); cpu.Tick (); }
		return cpu.Mmio.Data[16..32];
	}

	private static string Nops (int n) => string.Concat (Enumerable.Repeat ("        nop\n", n));
	private static string Sts (int address, string reg) => $"        sts 0x{address:x3}, {reg}\n";
	private static string Lds (string reg, int address) => $"        lds {reg}, 0x{address:x3}\n";
	private static string Ldi (string reg, int value) => $"        ldi {reg}, 0x{value & 0xff:x2}\n";
	private static string W (int address, int value) => Ldi ("r16", value) + Sts (address, "r16");

	// A 16-bit write, high byte then low byte; the low byte's STS has its second cycle last
	private static string W16 (int low, int value) => Ldi ("r17", value >> 8) + Ldi ("r16", value) + Sts (low + 1, "r17") + Sts (low, "r16");

	// A write whose access is in the second cycle of a two-cycle slot: STS, or NOP and OUT where OUT reaches
	private static string Store (int address, string reg, bool byOut) =>
		byOut ? $"        nop\n        out 0x{address - 0x20:x2}, {reg}\n" : Sts (address, reg);

	// A read k cycles after the cycle C of the last write (k >= 1 for IN, k >= 2 for LDS)
	private static string ReadAt (int k, string reg, int address, bool byIn)
	{
		if (byIn) return Nops (k - 1) + $"        in {reg}, 0x{address - 0x20:x2}\n";
		Assert.That (k, Is.GreaterThanOrEqualTo (2), "an LDS reads two cycles after the instruction before it");
		return Nops (k - 2) + Lds (reg, address);
	}

	// IN of TIFRn into r20..r23 in C + 1 .. C + 4
	private static string FourTifrIns (T t) => string.Concat (Enumerable.Range (20, 4).Select (r => $"        in r{r}, 0x{t.TifrIo:x2}\n"));
	private static string ClearTifr (T t) => Ldi ("r16", 0xff) + $"        out 0x{t.TifrIo:x2}, r16\n";
	private static int Tifr (T t) => t.TifrIo + 0x20;
	private static string Mode (T t, int mode, int cs) => W (t.Tccra, mode & 3) + W (t.Tccrb, (mode & 0xc) << 1 | cs);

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

	// ── 17.3 Accessing 16-bit Registers, 17.5 Counter Unit ─────────────────────

	private static IEnumerable<TestCaseData> WholeCases () => PerTimer ([0, 0x12ff], [1, 0x1300], [2, 0x1301]);

	[TestCaseSource (nameof (WholeCases))]
	[Description ("17.3: \"When the low byte of a 16-bit register is written by the CPU, the high byte stored in the Temporary " +
	              "Register, and the low byte written are both copied into the 16-bit register in the same clock cycle. When the " +
	              "low byte of a 16-bit register is read by the CPU, the high byte of the 16-bit register is copied into the " +
	              "Temporary Register in the same clock cycle as the low byte is read\"; 17.5: \"This allows the CPU to read or " +
	              "write the entire 16-bit counter value within one clock cycle\", \"A CPU write overrides (has priority over) all " +
	              "counter clear or count operations\". TCNTn = 0x12FE by STS TCNTnL in C at clk/1 reads 0x12FF + k by LDS in " +
	              "C + 2 + k; the LDS of TCNTnH two cycles later gives the high byte latched with the low (0x12 at k = 0)")]
	public void TcntWrittenAndReadWholeInOneCycle (T t, int k, int expected)
	{
		var r = Run (Mode (t, 0, 1) + W16 (t.Tcnt, 0x12fe) + Nops (k) + Lds ("r20", t.Tcnt) + Lds ("r21", t.Tcnt + 1));
		Assert.That (r[4] | r[5] << 8, Is.EqualTo (expected));
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("17.3: \"Reading the OCRnA/B/C 16-bit registers does not involve using the Temporary Register\"; 17.5: \"When " +
	              "the CPU does an access to the TCNTnH I/O location, the CPU accesses the high byte temporary register (TEMP)\"; " +
	              "17.6: \"When the CPU reads the ICRnH I/O location it will access the TEMP Register\"; 17.3: the low byte read " +
	              "copies the high byte into TEMP, which every 16-bit register of the timer shares. With OCRnA/B/C = 0xAB01, " +
	              "0xAC02, 0xAD03 and TEMP = 0x77 (a TCNTnH write): TCNTnH and ICRnH read 0x77, OCRnxH their own high bytes; after " +
	              "an ICRnL read (ICRn = 0) TCNTnH reads 0")]
	public void HighByteReadsGoThroughTempExceptOcrnx (T t)
	{
		var r = Run (W16 (t.Ocr (0), 0xab01) + W16 (t.Ocr (1), 0xac02) + W16 (t.Ocr (2), 0xad03) + W (t.Tcnt + 1, 0x77) +
		             Lds ("r20", t.Tcnt + 1) + Lds ("r21", t.Icr + 1) + Lds ("r22", t.Ocr (0) + 1) + Lds ("r23", t.Ocr (1) + 1) +
		             Lds ("r24", t.Ocr (2) + 1) + Lds ("r25", t.Icr) + Lds ("r26", t.Tcnt + 1));
		Assert.That (r[4..11], Is.EqualTo (new byte[] { 0x77, 0x77, 0xab, 0xac, 0xad, 0, 0 }));
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("17.3: \"The same Temporary Register is shared between all 16-bit registers within each 16-bit timer\" and \"If " +
	              "an interrupt occurs between the two instructions accessing the 16-bit register, and the interrupt code updates " +
	              "the temporary register by accessing the same or any other of the 16-bit Timer Registers, then the result of the " +
	              "access outside the interrupt will be corrupted\": TCNTnH = 0x12, then OCRnBH = 0x34, then TCNTnL = 0x56 gives " +
	              "TCNTn = 0x3456 (timer stopped)")]
	public void AnAccessBetweenTheTwoBytesCorruptsTheWrite (T t)
	{
		var r = Run (W (t.Tcnt + 1, 0x12) + W (t.Ocr (1) + 1, 0x34) + W (t.Tcnt, 0x56) + Lds ("r20", t.Tcnt) + Lds ("r21", t.Tcnt + 1));
		Assert.That (r[4] | r[5] << 8, Is.EqualTo (0x3456));
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("17.3.1: \"If writing to more than one 16-bit register where the high byte is the same for all registers " +
	              "written, then the high byte only needs to be written once\": OCRnAH = 0x12 written once, then the low bytes of " +
	              "OCRnA, OCRnB, OCRnC, TCNTn and ICRn (mode 12, where ICRn is TOP and can be written; timer stopped)")]
	public void HighByteWrittenOnceServesSeveralRegisters (T t)
	{
		var r = Run (Mode (t, 12, 0) + W (t.Ocr (0) + 1, 0x12) + W (t.Ocr (0), 1) + W (t.Ocr (1), 2) + W (t.Ocr (2), 3) +
		             W (t.Tcnt, 4) + W (t.Icr, 5) +
		             string.Concat (new[] { t.Ocr (0), t.Ocr (1), t.Ocr (2), t.Tcnt, t.Icr }.Select ((a, i) =>
			             Lds ($"r{20 + 2 * i}", a) + Lds ($"r{21 + 2 * i}", a + 1))));
		var values = Enumerable.Range (0, 5).Select (i => r[4 + 2 * i] | r[5 + 2 * i] << 8);
		Assert.That (values, Is.EqualTo (new[] { 0x1201, 0x1202, 0x1203, 0x1204, 0x1205 }));
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("17.3: \"To do a 16-bit write, the high byte must be written before the low byte\"; 17.7: \"When the high byte " +
	              "I/O location is written by the CPU, the TEMP Register will be updated by the value written. Then when the low " +
	              "byte (OCRnxL) is written to the lower eight bits, the high byte will be copied into the upper 8-bits\": OCRnBL " +
	              "= 0x34 then OCRnBH = 0x12 gives OCRnB = 0x0034, and the 0x12 waits in TEMP for the OCRnCL write (OCRnC = 0x1256)")]
	public void LowByteWrittenFirstIsNotASixteenBitWrite (T t)
	{
		var r = Run (W (t.Ocr (1), 0x34) + W (t.Ocr (1) + 1, 0x12) + W (t.Ocr (2), 0x56) +
		             Lds ("r20", t.Ocr (1)) + Lds ("r21", t.Ocr (1) + 1) + Lds ("r22", t.Ocr (2)) + Lds ("r23", t.Ocr (2) + 1));
		Assert.Multiple (() => {
			Assert.That (r[4] | r[5] << 8, Is.EqualTo (0x0034), "OCRnB");
			Assert.That (r[6] | r[7] << 8, Is.EqualTo (0x1256), "OCRnC");
		});
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("17.11 register descriptions, Initial Value 0 for TCCRnA, TCCRnB, TCCRnC, TCNTnH/L, OCRnAH/L, OCRnBH/L, " +
	              "OCRnCH/L, ICRnH/L, TIMSKn and TIFRn, read by firmware after reset")]
	public void RegistersStartAtZero (T t)
	{
		var regs = new[] { t.Tccra, t.Tccrb, t.Tccrc, t.Tcnt, t.Tcnt + 1, t.Icr, t.Icr + 1, t.Ocr (0), t.Ocr (0) + 1, t.Ocr (1),
			t.Ocr (1) + 1, t.Ocr (2), t.Ocr (2) + 1, Tifr (t) };
		var r = Run (string.Concat (regs.Select ((a, i) => Lds ($"r{16 + i}", a))) + Lds ("r30", t.N == 1 ? 0x6f : 0x70 + t.N - 2));
		Assert.That (r[..14].Append (r[14]), Is.All.Zero);
	}

	// ── 17.7 Output Compare Units, Figure 17-10 ─────────────────────────────

	private static string OcrAt0x100AndTcnt (T t, int ch, int tcnt) =>
		W16 (t.Ocr (ch), 0x100) + W (t.Tccrb, 1) + ClearTifr (t) + W16 (t.Tcnt, tcnt);

	private static IEnumerable<TestCaseData> OcfCases () => PerChannel ([0xfe, 4], [0xff, 3], [0x100, 0]);

	[TestCaseSource (nameof (OcfCases))]
	[Description ("17.7: \"A match will set the Output Compare Flag (OCFnx) at the next timer clock cycle\"; 17.11.40: OCFnA, " +
	              "OCFnB and OCFnC are each \"set in the timer clock cycle after the counter (TCNTn) value matches the Output " +
	              "Compare Register\"; Figure 17-10: OCFnx rises on the clock that takes TCNTn from OCRnx to OCRnx + 1; 17.7.2: " +
	              "\"All CPU writes to the TCNTn Register will block any compare match that occurs in the next timer clock cycle\". " +
	              "OCRnx = 0x100 at clk/1, TCNTn written by STS in C: 0xFF sets OCFnx by IN from C + 3, 0xFE from C + 4, 0x100 never")]
	public void OcfnxOnTheClockThatLeavesItsOcrAndTheBlockOfTheWrite (T t, int ch, int tcnt, int firstSet)
	{
		var r = Run (OcrAt0x100AndTcnt (t, ch, tcnt) + FourTifrIns (t));
		var bit = 2 << ch;
		var expected = Enumerable.Range (1, 4).Select (k => firstSet != 0 && k >= firstSet ? bit : 0).ToArray ();
		Assert.That (r[4..8].Select (b => b & 0x0e), Is.EqualTo (expected), $"OCFn{Ch[ch]} alone, by IN in C + 1 .. C + 4");
	}

	private static IEnumerable<TestCaseData> OcfLdsCases () => PerChannel ([2, false], [3, true]);

	[TestCaseSource (nameof (OcfLdsCases))]
	[Description ("Figure 17-10 read by LDS: TCNTn = 0xFF written in C with OCRnx = 0x100, OCFnx is set by the clock of C + 3; an " +
	              "LDS of TIFRn reading in C + 2 finds it clear, one reading in C + 3 set")]
	public void OcfnxReadByLds (T t, int ch, int k, bool set)
	{
		var r = Run (OcrAt0x100AndTcnt (t, ch, 0xff) + ReadAt (k, "r20", Tifr (t), false));
		Assert.That (r[4] & (2 << ch), Is.EqualTo (set ? 2 << ch : 0));
	}

	private static IEnumerable<TestCaseData> ClearCases () =>
		PerChannel ([false, 0, true], [false, 1, false], [true, 0, true], [true, 1, false]);

	[TestCaseSource (nameof (ClearCases))]
	[Description ("17.7 and 17.11.40: \"the OCFnx Flag can be cleared by software by writing a logical one to its I/O bit " +
	              "location\". The match of TCNTn = 0xFF written in C with OCRnx = 0x100 sets OCFnx on the clock of C + 3. A one " +
	              "written by OUT TIFRn in C + 2 (or by STS whose second cycle is C + 2) lands at the instant of that clock and " +
	              "comes first, by the rule for a write and a clock event at the same instant: the flag reads set in C + 3. A " +
	              "cycle later the write clears it")]
	public void OcfnxClearedByWritingOneAgainstItsMatch (T t, int ch, bool sts, int later, bool set)
	{
		var r = Run (Ldi ("r18", 2 << ch) + OcrAt0x100AndTcnt (t, ch, 0xff) + Nops (later) + Store (Tifr (t), "r18", !sts) +
		             $"        in r20, 0x{t.TifrIo:x2}\n");
		Assert.That (r[4] & (2 << ch), Is.EqualTo (set ? 2 << ch : 0));
	}

	private static IEnumerable<TestCaseData> OcrWriteCases () => PerChannel ([0x81, 1], [0x82, 2], [0x83, 3]);

	[TestCaseSource (nameof (OcrWriteCases))]
	[Description ("17.7: \"For the Normal and Clear Timer on Compare (CTC) modes of operation, the double buffering is disabled\" " +
	              "and \"when the low byte (OCRnxL) is written ... the high byte will be copied into the upper 8-bits of either " +
	              "the OCRnx buffer or OCRnx Compare Register in the same system clock cycle\". OCRnxL written by STS in C (high " +
	              "byte 0 from TEMP), TCNTn = 0x81 in C, 0x82 in C + 1, 0x83 in C + 2: written equal to the count of C + 1 the " +
	              "flag comes with the clock of C + 2, of C + 2 with C + 3, of C (at the instant of the landing, by the rule) " +
	              "with C + 1. IN TIFRn in C + 1 .. C + 3")]
	public void OcrnxWrittenAroundTheCountItMatches (T t, int ch, int ocr, int firstSet)
	{
		var r = Run (W (t.Tccrb, 1) + ClearTifr (t) + Ldi ("r18", ocr) + W16 (t.Tcnt, 0x80) + Sts (t.Ocr (ch), "r18") +
		             string.Concat (Enumerable.Range (20, 3).Select (i => $"        in r{i}, 0x{t.TifrIo:x2}\n")));
		var expected = Enumerable.Range (1, 3).Select (k => k >= firstSet ? 2 << ch : 0).ToArray ();
		Assert.That (r[4..7].Select (b => b & (2 << ch)), Is.EqualTo (expected));
	}

	private static IEnumerable<TestCaseData> PinCases ()
	{
		foreach (var t in Timers)
			for (var ch = 0; ch < 3; ch++) {
				yield return new TestCaseData (t, ch, false);
				if (t.PinByIn) yield return new TestCaseData (t, ch, true);
			}
	}

	[TestCaseSource (nameof (PinCases))]
	[Description ("17.8 and Table 17-3: COMnx1:0 = 1 \"Toggle OCnA/OCnB/OCnC on compare match\"; the OCnx register moves on the clock " +
	              "that sets OCFnx (C + 3 for TCNTn = 0xFF written in C with OCRnx = 0x100), and PINx shows the pin a cycle " +
	              "later, as for a PORTx write (Figure 13-4): PINx reads the OCnx pin high from C + 4, by IN (PINB, PINE) in " +
	              "C + 1 .. C + 4 and by LDS (every port) in C + 2 .. C + 4. OC1C on PB7 with OC0A disconnected is OC1C alone (19.1)")]
	public void OcnxToggleReadsInPinxTheCycleAfterTheMatch (T t, int ch, bool byIn)
	{
		var bit = 1 << (t.OcBit + ch);
		string Setup () => W (t.Ddr, bit) + W (t.Tccra, 0x40 >> (2 * ch)) + OcrAt0x100AndTcnt (t, ch, 0xff);
		int[] got;
		if (byIn) got = Run (Setup () + string.Concat (Enumerable.Range (20, 4).Select (i => $"        in r{i}, 0x{t.Pin - 0x20:x2}\n")))[4..8]
			.Select (b => b & bit).ToArray ();
		else got = Enumerable.Range (2, 3).Select (k => Run (Setup () + ReadAt (k, "r20", t.Pin, false))[4] & bit).ToArray ();
		Assert.That (got, Is.EqualTo (byIn ? new[] { 0, 0, 0, bit } : new[] { 0, 0, bit }));
	}

	[TestCaseSource (nameof (PinCases))]
	[Description ("17.7.1 and 17.11.9: \"When writing a logical one to the FOCnA/FOCnB/FOCnC bit, an immediate compare match is " +
	              "forced on the waveform generation unit. The OCnA/OCnB/OCnC output is changed according to its COMnx1:0 bits " +
	              "setting\": FOCnx with COMnx1:0 = 3 written by STS TCCRnC in C sets OCnx at the landing; PINx reads it from C + 2 " +
	              "(IN of PINB or PINE: 0 in C + 1, 1 in C + 2; LDS: 0 before the write, 1 in C + 2)")]
	public void FocnxSetsOcnxAtTheLanding (T t, int ch, bool byIn)
	{
		var bit = 1 << (t.OcBit + ch);
		var setup = W (t.Ddr, bit) + W (t.Tccra, 0xc0 >> (2 * ch)) + Ldi ("r18", 0x80 >> ch) + Lds ("r22", t.Pin) + Sts (t.Tccrc, "r18");
		var r = byIn ? Run (setup + $"        in r20, 0x{t.Pin - 0x20:x2}\n        in r21, 0x{t.Pin - 0x20:x2}\n")
		             : Run (setup + Lds ("r21", t.Pin));
		Assert.Multiple (() => {
			Assert.That (r[6] & bit, Is.Zero, "before the write");
			if (byIn) Assert.That (r[4] & bit, Is.Zero, "IN in C + 1");
			Assert.That (r[5] & bit, Is.EqualTo (bit), "C + 2");
		});
	}

	// ── 17.6 Input Capture Unit ─────────────────────────────────────────────

	private static IEnumerable<TestCaseData> CaptureCases ()
	{
		foreach (var t in Timers)
			foreach (var icnc in new[] { false, true })
				foreach (var byIn in new[] { true, false })
					foreach (var byOut in t.N is 1 or 3 ? new[] { false, true } : new[] { false })
						yield return new TestCaseData (t, byOut, icnc, byIn);
	}

	[TestCaseSource (nameof (CaptureCases))]
	[Description ("17.6.1: \"An input capture can be triggered by software by controlling the port of the ICPn pin\", sampled " +
	              "\"using the same technique as for the Tn pin\" (Figure 18-1, \"2.5 to 3.5 system clock cycles\", taken as 3), " +
	              "and the noise canceler \"increases the delay by four system clock cycles\"; 17.6: \"When a capture is " +
	              "triggered, the 16-bit value of the counter (TCNTn) is written to the Input Capture Register (ICRn). The Input " +
	              "Capture Flag (ICFn) is set at the same system clock as the TCNTn value is copied into ICRn\". TCNTn = 0 written " +
	              "in C0 at clk/1, the ICPn pin raised by OUT (PORTD, PORTE) or STS in C = C0 + 3: the capture is on C + 4 (C + 8 " +
	              "with ICNCn); ICFn reads clear in the cycle before and set in that cycle, by IN and by LDS; ICRn = 6 (10)")]
	public void IcpnCaptureFromTheFirmwaresPortWrite (T t, bool byOut, bool icnc, bool byIn)
	{
		var at = icnc ? 8 : 4;
		string Body (string reads) =>
			W (t.IcpDdr, 1 << t.IcpBit) + W (t.Tccrb, icnc ? 0xc1 : 0x41) + Nops (10) + Ldi ("r18", 1 << t.IcpBit) + Ldi ("r19", 0xff) +
			W16 (t.Tcnt, 0) + $"        out 0x{t.TifrIo:x2}, r19\n" + Store (t.IcpPort, "r18", byOut) + reads;
		var icr = Run (Body (Nops (12) + Lds ("r24", t.Icr) + Lds ("r25", t.Icr + 1)));
		int before, atCycle;
		if (byIn) {
			var r = Run (Body (Nops (at - 4) + FourTifrIns (t)));
			before = r[6] & 0x20;
			atCycle = r[7] & 0x20;
			Assert.That (r[4] & 0x20, Is.Zero, "two cycles before");
		} else {
			before = Run (Body (ReadAt (at - 1, "r20", Tifr (t), false)))[4] & 0x20;
			atCycle = Run (Body (ReadAt (at, "r20", Tifr (t), false)))[4] & 0x20;
		}
		Assert.Multiple (() => {
			Assert.That (before, Is.Zero, $"ICFn in C + {at - 1}");
			Assert.That (atCycle, Is.EqualTo (0x20), $"ICFn in C + {at}");
			Assert.That (icr[8] | icr[9] << 8, Is.EqualTo (icnc ? 10 : 6), "ICRn");
		});
	}

	private static IEnumerable<TestCaseData> FilterCases () => PerTimer ([3, false], [4, true]);

	[TestCaseSource (nameof (FilterCases))]
	[Description ("17.6.2: \"The noise canceler input is monitored over four samples, and all four must be equal for changing the " +
	              "output that in turn is used by the edge detector\"; 17.11.5 ICNCn: \"The filter function requires four " +
	              "successive equal valued samples of the ICPn pin for changing its output\". With ICNCn and ICESn, a high pulse " +
	              "of three cycles made by two STS of the ICPn port captures nothing, one of four captures")]
	public void NoiseCancelerNeedsFourEqualSamples (T t, int width, bool captures)
	{
		var r = Run (W (t.IcpDdr, 1 << t.IcpBit) + W (t.Tccrb, 0xc1) + Nops (10) + ClearTifr (t) + Ldi ("r18", 1 << t.IcpBit) +
		             Ldi ("r19", 0) + Sts (t.IcpPort, "r18") + Nops (width - 2) + Sts (t.IcpPort, "r19") + Nops (20) +
		             $"        in r20, 0x{t.TifrIo:x2}\n");
		Assert.That (r[4] & 0x20, Is.EqualTo (captures ? 0x20 : 0));
	}

	private static IEnumerable<TestCaseData> PrescaledFilterCases () => PerTimer ([false], [true]);

	[TestCaseSource (nameof (PrescaledFilterCases))]
	[Description ("17.6.2: \"The noise canceler uses the system clock and is therefore not affected by the prescaler\": at clk/8 " +
	              "the ICPn pin raised by STS in C captures in C + 8 with ICNCn and C + 4 without, as at clk/1 (IN of TIFRn " +
	              "in the cycle before and the cycle of the capture)")]
	public void NoiseCancelerIsNotPrescaled (T t, bool icnc)
	{
		var at = icnc ? 8 : 4;
		var r = Run (W (t.IcpDdr, 1 << t.IcpBit) + W (t.Tccrb, icnc ? 0xc2 : 0x42) + Nops (10) + Ldi ("r18", 1 << t.IcpBit) + ClearTifr (t) +
		             Sts (t.IcpPort, "r18") + Nops (at - 2) + $"        in r20, 0x{t.TifrIo:x2}\n        in r21, 0x{t.TifrIo:x2}\n");
		Assert.That (new[] { r[4] & 0x20, r[5] & 0x20 }, Is.EqualTo (new[] { 0, 0x20 }));
	}

	// ── Table 17-6, external clock on Tn ────────────────────────────────────

	private static IEnumerable<TestCaseData> TnCases ()
	{
		foreach (var t in Timers)
			foreach (var falling in new[] { false, true })
				foreach (var byOut in t.N is 1 or 3 ? new[] { false, true } : new[] { false })
					foreach (var (k, n) in new[] { (3, 0), (4, 1) })
						yield return new TestCaseData (t, falling, byOut, k, n);
	}

	[TestCaseSource (nameof (TnCases))]
	[Description ("Table 17-6: CSn2:0 = 6 \"External clock source on Tn pin. Clock on falling edge\", 7 \"Clock on rising edge\"; " +
	              "17.11.5: \"transitions on the Tn pin will clock the counter even if the pin is configured as an output. This " +
	              "feature allows software control of the counting\". The Tn pin moved by OUT (PORTD, PORTE) or STS in C counts " +
	              "on C + 4 (Figure 18-1, taken as 3 cycles from the pin): LDS TCNTnL reading in C + 3 finds 0, in C + 4 finds 1")]
	public void TnEdgeFromTheFirmwaresPortWrite (T t, bool falling, bool byOut, int k, int expected)
	{
		var bit = 1 << t.TBit;
		var r = Run (W (t.TDdr, bit) + (falling ? W (t.TPort, bit) : "") + W (t.Tccrb, falling ? 6 : 7) + Nops (8) +
		             Ldi ("r18", falling ? 0 : bit) + W16 (t.Tcnt, 0) + Nops (8) + Store (t.TPort, "r18", byOut) +
		             ReadAt (k, "r20", t.Tcnt, false));
		Assert.That (r[4], Is.EqualTo (expected));
	}

	// ── 17.9 Modes of Operation, Figure 17-12 ───────────────────────────────

	// Mode set with the timer stopped, TOP (OCRnA or ICRn) = top written where it can be, TCNTn = start, then clk/cs
	private static string Prepare (T t, int mode, int top, int start, int cs = 1)
	{
		var s = W16 (t.Ocr (0), mode is 4 or 9 or 11 or 15 ? top : 0x80) + Mode (t, mode, 0);
		if (mode is 8 or 10 or 12 or 14) s += W16 (t.Icr, top);
		return s + W16 (t.Tcnt, start) + W (t.Tccrb, (mode & 0xc) << 1 | cs) + ClearTifr (t);
	}

	private static IEnumerable<TestCaseData> WrapCases ()
	{
		foreach (var t in Timers)
			foreach (var mode in new[] { 0, 4, 12 })
				yield return new TestCaseData (t, mode);
	}

	[TestCaseSource (nameof (WrapCases))]
	[Description ("17.9.1: \"In normal operation the Timer/Counter Overflow Flag (TOVn) will be set in the same timer clock cycle as " +
	              "the TCNTn becomes zero\"; 17.9.2: \"As for the Normal mode of operation, the TOVn Flag is set in the same timer " +
	              "clock cycle that the counter counts from MAX to 0x0000\" (modes 4 and 12, TOP = 0x10 below the count); 17.11.40: " +
	              "\"In Normal and CTC modes, the TOVn Flag is set when the timer overflows\". TCNTn = 0xFFFE written in C holds " +
	              "0xFFFF in C + 2 and 0 in C + 3: TOVn by IN 0, 0, 1, 1 in C + 1 .. C + 4, by LDS 0 in C + 2 and 1 in C + 3")]
	public void TovnWhenTheCounterWrapsToZero (T t, int mode)
	{
		var setup = Prepare (t, mode, 0x10, 0) + W16 (t.Tcnt, 0xfffe);
		var ins = Run (setup + FourTifrIns (t));
		var lds = new[] { 2, 3 }.Select (k => Run (setup + ReadAt (k, "r20", Tifr (t), false))[4] & 1).ToArray ();
		Assert.Multiple (() => {
			Assert.That (ins[4..8].Select (b => b & 1), Is.EqualTo (new[] { 0, 0, 1, 1 }), "IN");
			Assert.That (lds, Is.EqualTo (new[] { 0, 1 }), "LDS");
		});
	}

	private static IEnumerable<TestCaseData> SingleSlopeCases ()
	{
		foreach (var t in Timers) {
			yield return new TestCaseData (t, 4, 0x10, 0x02).SetName ($"{t}CtcOcrnaTop");
			yield return new TestCaseData (t, 12, 0x10, 0x20).SetName ($"{t}CtcIcrnTop");
			yield return new TestCaseData (t, 14, 0x10, 0x21).SetName ($"{t}FastPwmIcrnTop");
			yield return new TestCaseData (t, 15, 0x10, 0x03).SetName ($"{t}FastPwmOcrnaTop");
			yield return new TestCaseData (t, 5, 0xff, 0x01).SetName ($"{t}FastPwm8Bit");
			yield return new TestCaseData (t, 6, 0x1ff, 0x01).SetName ($"{t}FastPwm9Bit");
			yield return new TestCaseData (t, 7, 0x3ff, 0x01).SetName ($"{t}FastPwm10Bit");
		}
	}

	[TestCaseSource (nameof (SingleSlopeCases))]
	[Description ("17.9.3: \"The counter is then cleared at the following timer clock cycle\"; \"The Timer/Counter Overflow Flag " +
	              "(TOVn) is set each time the counter reaches TOP. In addition the OCnA or ICFn Flag is set at the same timer " +
	              "clock cycle as TOVn is set when either OCRnA or ICRn is used for defining the TOP value\"; 17.9.2 and Figure " +
	              "17-6: in CTC the counter is cleared after the match with OCRnA or ICRn, which sets OCFnA or ICFn; Figure 17-12 " +
	              "(CTC and FPWM): TOP - 1, TOP, BOTTOM, BOTTOM + 1 and the flags on the clock from TOP to BOTTOM. TCNTn = TOP - 1 " +
	              "written in C: TCNTn by LDS TOP, 0, 1 in C + 2 .. C + 4; the flags by IN 0, 0, set, set in C + 1 .. C + 4 and by " +
	              "LDS clear in C + 2, set in C + 3")]
	public void SingleSlopeTopFigure17_12 (T t, int mode, int top, int flags)
	{
		var setup = Prepare (t, mode, top, 0) + W16 (t.Tcnt, top - 1);
		var ins = Run (setup + FourTifrIns (t));
		var lds = new[] { 2, 3 }.Select (k => Run (setup + ReadAt (k, "r20", Tifr (t), false))[4] & 0x23).ToArray ();
		var counts = Enumerable.Range (2, 3).Select (k => {
			var r = Run (setup + ReadAt (k, "r20", t.Tcnt, false) + Lds ("r21", t.Tcnt + 1));
			return r[4] | r[5] << 8;
		}).ToArray ();
		Assert.Multiple (() => {
			Assert.That (ins[4..8].Select (b => b & 0x23), Is.EqualTo (new[] { 0, 0, flags, flags }), "flags by IN");
			Assert.That (lds, Is.EqualTo (new[] { 0, flags }), "flags by LDS");
			Assert.That (counts, Is.EqualTo (new[] { top, 0, 1 }), "TCNTn by LDS");
		});
	}

	private static IEnumerable<TestCaseData> DualSlopeCases ()
	{
		foreach (var t in Timers) {
			yield return new TestCaseData (t, 10, 0x20).SetName ($"{t}PhaseCorrectIcrnTop");
			yield return new TestCaseData (t, 11, 0x02).SetName ($"{t}PhaseCorrectOcrnaTop");
			yield return new TestCaseData (t, 8, 0x20).SetName ($"{t}PhaseFrequencyCorrectIcrnTop");
			yield return new TestCaseData (t, 9, 0x02).SetName ($"{t}PhaseFrequencyCorrectOcrnaTop");
		}
	}

	[TestCaseSource (nameof (DualSlopeCases))]
	[Description ("17.9.4 and 17.9.5: \"The counter has then reached the TOP and changes the count direction. The TCNTn value will " +
	              "be equal to TOP for one timer clock cycle\"; the OCnA or ICFn flag is set at TOP and \"The Timer/Counter " +
	              "Overflow Flag (TOVn) is set each time the counter reaches BOTTOM\"; Figure 17-12 (PC and PFC PWM): TOP - 1, TOP, " +
	              "TOP - 1, TOP - 2, and its renaming for BOTTOM. TOP = 0x10, TCNTn = 0x0F written in C counting up: TCNTn by LDS " +
	              "0x10, 0x0F, 0x0E in C + 2 .. C + 4; the TOP flag by IN 0, 0, set, set in C + 1 .. C + 4 and by LDS clear in " +
	              "C + 2, set in C + 3; down to 0 in C + 18, TOVn with the clock of C + 19 (IN and LDS in C + 18 and C + 19)")]
	public void DualSlopeTopAndBottomFigure17_12 (T t, int mode, int flag)
	{
		var setup = Prepare (t, mode, 0x10, 0) + W16 (t.Tcnt, 0x0f);
		var ins = Run (setup + FourTifrIns (t) + Nops (13) + "        in r24, 0x" + $"{t.TifrIo:x2}\n        in r25, 0x{t.TifrIo:x2}\n");
		var topLds = new[] { 2, 3 }.Select (k => Run (setup + ReadAt (k, "r20", Tifr (t), false))[4] & 0x23).ToArray ();
		var tovLds = new[] { 18, 19 }.Select (k => Run (setup + ReadAt (k, "r20", Tifr (t), false))[4] & 1).ToArray ();
		var counts = Enumerable.Range (2, 3).Select (k => (int)Run (setup + ReadAt (k, "r20", t.Tcnt, false))[4]).ToArray ();
		Assert.Multiple (() => {
			Assert.That (ins[4..8].Select (b => b & 0x23), Is.EqualTo (new[] { 0, 0, flag, flag }), "TOP flag by IN in C + 1 .. C + 4");
			Assert.That (topLds, Is.EqualTo (new[] { 0, flag }), "TOP flag by LDS in C + 2, C + 3");
			Assert.That (ins[8..10].Select (b => b & 1), Is.EqualTo (new[] { 0, 1 }), "TOVn by IN in C + 18, C + 19");
			Assert.That (tovLds, Is.EqualTo (new[] { 0, 1 }), "TOVn by LDS in C + 18, C + 19");
			Assert.That (counts, Is.EqualTo (new[] { 0x10, 0x0f, 0x0e }), "TCNTn by LDS in C + 2 .. C + 4");
		});
	}

	private static IEnumerable<TestCaseData> UpdateCases ()
	{
		foreach (var t in Timers)
			for (var ch = 0; ch < 3; ch++) {
				yield return new TestCaseData (t, ch, 14, 0, 3, 4).SetName ($"{t}FastPwmOcrn{Ch[ch]}UpdatedOnTheClockFromTop");
				yield return new TestCaseData (t, ch, 10, 0x0f, 3, 4).SetName ($"{t}PhaseCorrectOcrn{Ch[ch]}UpdatedAtTop");
				yield return new TestCaseData (t, ch, 8, 1, 19, 20).SetName ($"{t}PfcOcrn{Ch[ch]}UpdatedAtBottom");
				yield return new TestCaseData (t, ch, 8, 0, 19, 0).SetName ($"{t}PfcOcrn{Ch[ch]}OfZeroNotMatchedAtTheBottomItIsTakenOn");
			}
	}

	[TestCaseSource (nameof (UpdateCases))]
	[Description ("17.9.3: \"The OCRnA Compare Register will then be updated with the value in the Buffer Register at the next " +
	              "timer clock cycle the TCNTn matches TOP. The update is done at the same timer clock cycle as the TCNTn is " +
	              "cleared and the TOVn Flag is set\"; 17.9.4: the flag is set \"at the same timer clock cycle as the OCRnx " +
	              "Registers are updated with the double buffer value (at TOP)\"; 17.9.5: \"TOVn is set at the same timer clock " +
	              "cycle as the OCRnx Registers are updated with the double buffer value (at BOTTOM)\"; Figure 17-12 \"OCRnx " +
	              "(Update at TOP)\". ICRn = 0x10 as TOP, OCRnx = 0x30 (above TOP, never matching), the new value in the buffer, " +
	              "TCNTn = 0x0F written in C: fast PWM takes 0 on the clock of C + 3 (TOP to BOTTOM) and matches it, OCFnx by IN " +
	              "from C + 4; phase correct takes 0x0F on C + 3 (TOP to TOP - 1), OCFnx from C + 4; phase and frequency correct " +
	              "takes 1 on C + 19 (BOTTOM to BOTTOM + 1), OCFnx from C + 20; taking 0 on that clock it has missed the BOTTOM of " +
	              "C + 18, which was compared with the old value: no OCFnx in C + 19 or C + 20")]
	public void BufferedOcrnxTakesItsValueOnTheUpdateClock (T t, int ch, int mode, int value, int clear, int set)
	{
		var setup = W16 (t.Ocr (ch), 0x30) + Mode (t, mode, 0) + W16 (t.Icr, 0x10) + W16 (t.Tcnt, 0x08) + W16 (t.Ocr (ch), value) +
		            ClearTifr (t) + W (t.Tccrb, (mode & 0xc) << 1 | 1) + W16 (t.Tcnt, 0x0f);
		var r = Run (setup + Nops (clear - 1) + $"        in r20, 0x{t.TifrIo:x2}\n        in r21, 0x{t.TifrIo:x2}\n");
		Assert.That (new[] { r[4] & (2 << ch), r[5] & (2 << ch) }, Is.EqualTo (new[] { 0, set == 0 ? 0 : 2 << ch }), $"IN in C + {clear}, C + {clear + 1}");
	}

	[TestCaseSource (nameof (PinCases))]
	[Description ("17.9.3: \"The PWM waveform is generated by setting (or clearing) the OCnx Register at the compare match between " +
	              "OCRnx and TCNTn, and clearing (or setting) the OCnx Register at the timer clock cycle the counter is cleared " +
	              "(changes from TOP to BOTTOM)\"; Table 17-4 COMnx1:0 = 2 \"set OCnA/OCnB/OCnC at BOTTOM\". Mode 14, ICRn = 0x10, " +
	              "OCRnx = 0x30, OCnx at its reset value 0, TCNTn = 0x0F written in C: OCnx set on the clock of C + 3, PINx reads it " +
	              "from C + 4 (IN of PINB, PINE in C + 3, C + 4; LDS in C + 3, C + 4)")]
	public void FastPwmOcnxSetOnTheClockThatClearsTheCounter (T t, int ch, bool byIn)
	{
		var bit = 1 << (t.OcBit + ch);
		var setup = W (t.Ddr, bit) + W16 (t.Ocr (ch), 0x30) + W (t.Tccra, 0x82 >> (2 * ch) | 2) + W (t.Tccrb, 0x18) + W16 (t.Icr, 0x10) +
		            W16 (t.Tcnt, 0x08) + W (t.Tccrb, 0x19) + W16 (t.Tcnt, 0x0f);
		var got = new[] { 3, 4 }.Select (k => Run (setup + ReadAt (k, "r20", t.Pin, byIn))[4] & bit).ToArray ();
		Assert.That (got, Is.EqualTo (new[] { 0, bit }));
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("17.5: \"A CPU write overrides (has priority over) all counter clear or count operations\". Mode 4, OCRnA = 0x10, " +
	              "TCNTn = 0x0E written in C holds it in C + 1 and counts to 0x10 in C + 3, to be cleared on C + 4; TCNTnL = 0x50 " +
	              "written in C + 3 lands at the instant of that clear and wins: LDS in C + 5 reads 0x51 (the written value held " +
	              "through C + 4, then counted), not 1")]
	public void CpuWriteOverridesTheClearInCtc (T t)
	{
		var setup = Prepare (t, 4, 0x10, 0) + W16 (t.Tcnt, 0x0e);
		var with = Run (setup + Ldi ("r18", 0x50) + Sts (t.Tcnt, "r18") + Lds ("r20", t.Tcnt));
		var without = Run (setup + Ldi ("r18", 0x50) + Nops (2) + Lds ("r20", t.Tcnt));
		Assert.Multiple (() => {
			Assert.That (with[4], Is.EqualTo (0x51), "with the write");
			Assert.That (without[4], Is.EqualTo (1), "without it the counter is cleared on C + 4");
		});
	}

	// ── Figures 17-11 and 17-13, clk_I/O/8 ──────────────────────────────────

	// TCNTn and TIFRn & mask in C + 2 .. C + 1 + cycles after the setup, whose last write is in C
	private static (int[] Count, int[] Flag) Trace (T t, string setup, int mask, int cycles)
	{
		var count = new int[cycles];
		var flag = new int[cycles];
		for (var i = 0; i < cycles; i++) {
			count[i] = Run (setup + Nops (i) + Lds ("r20", t.Tcnt), 400)[4];
			flag[i] = Run (setup + Nops (i + 1) + $"        in r20, 0x{t.TifrIo:x2}\n", 400)[4] & mask;
		}
		return (count, flag);
	}

	private static void AssertFlagRisesWithTheCount (int[] count, int[] flag, int from, int to)
	{
		var f = Array.FindIndex (flag, v => v != 0);
		Assert.That (f, Is.GreaterThanOrEqualTo (8), "the flag rises inside the trace");
		Assert.Multiple (() => {
			Assert.That (count[f], Is.EqualTo (to), "the count in the cycle the flag rises");
			Assert.That (count[(f - 8)..f], Is.All.EqualTo (from), "the count held for one timer clock before it");
			Assert.That (flag[f..], Is.All.Not.Zero, "the flag stays set");
		});
	}

	private static IEnumerable<TestCaseData> PrescaledCompareCases () => PerChannel (Array.Empty<object> ());

	[TestCaseSource (nameof (PrescaledCompareCases))]
	[Description ("Figure 17-11 (clk_I/O/8): OCFnx rises in the cycle TCNTn goes from OCRnx, held for eight cycles, to OCRnx + 1. " +
	              "OCRnx = 0x100, TCNTn = 0xFF written by STS; TCNTnL by LDS and TIFRn by IN in each cycle")]
	public void PrescaledCompareFlagFigure17_11 (T t, int ch)
	{
		var setup = W16 (t.Ocr (ch), 0x100) + W (t.Tccrb, 2) + ClearTifr (t) + W16 (t.Tcnt, 0xff);
		var (count, flag) = Trace (t, setup, 2 << ch, 26);
		AssertFlagRisesWithTheCount (count, flag, 0x00, 0x01);
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("Figure 17-13 (clk_I/O/8), CTC and FPWM: TOVn and ICFn rise in the cycle TCNTn goes from TOP, held for eight " +
	              "cycles, to BOTTOM (mode 14, ICRn = 0x10, TCNTn = 0x0F written)")]
	public void PrescaledFastPwmTopFigure17_13 (T t)
	{
		var (count, flag) = Trace (t, Prepare (t, 14, 0x10, 0, 2) + W16 (t.Tcnt, 0x0f), 0x21, 26);
		AssertFlagRisesWithTheCount (count, flag, 0x10, 0);
		Assert.That (flag.Where (v => v != 0), Is.All.EqualTo (0x21), "TOVn with ICFn");
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("Figure 17-13 (clk_I/O/8), PC PWM: ICFn rises in the cycle TCNTn goes from TOP, held for eight cycles, to TOP - 1 " +
	              "(mode 10, ICRn = 0x10, TCNTn = 0x0F written)")]
	public void PrescaledPhaseCorrectTopFigure17_13 (T t)
	{
		var (count, flag) = Trace (t, Prepare (t, 10, 0x10, 0, 2) + W16 (t.Tcnt, 0x0f), 0x20, 26);
		AssertFlagRisesWithTheCount (count, flag, 0x10, 0x0f);
	}

	[TestCaseSource (nameof (Timers))]
	[Description ("17.10: \"When using phase and frequency correct PWM mode the OCRnx Register is updated at BOTTOM. The timing " +
	              "diagrams will be the same, but TOP should be replaced by BOTTOM, TOP-1 by BOTTOM+1 and so on. The same renaming " +
	              "applies for modes that set the TOVn Flag at BOTTOM\": mode 8 at clk/8 (ICRn = 3, TCNTn = 2 written, counting " +
	              "up), TOVn rises in the cycle TCNTn goes from BOTTOM, held for eight cycles, to BOTTOM + 1")]
	public void PrescaledPfcBottomFigure17_13 (T t)
	{
		var (count, flag) = Trace (t, Prepare (t, 8, 3, 0, 2) + W16 (t.Tcnt, 2), 1, 56);
		AssertFlagRisesWithTheCount (count, flag, 0, 1);
	}
}
