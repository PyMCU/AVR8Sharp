using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Every mnemonic and operand form the assembler takes, assembled with random operands and at both ends of every operand
/// range, decoded again by the emulator's own decode table (which handler runs) and by the bit pattern the AVR Instruction
/// Set Manual (DS40002198B, chapter 6) prints for the form (which operand values that handler reads). One past each end
/// of a range is an error.
/// </summary>
[TestFixture]
public class AssemblerEncodingRoundTripTests
{
	// One operand: the letter of the manual's pattern, its range, how it is spelt in source, and the value its field holds
	private sealed record Operand (char Letter, int Min, int Max, Func<int, string> Text, Func<int, int> Field, int Step = 1);

	// One form: the source with {0}, {1} for the operands, the handler the decode table must reach, the manual's pattern
	private sealed record Form (string Source, string Handler, string Pattern, string Section, params Operand[] Operands);

	private static Operand Rd (char letter = 'd', int min = 0, int max = 31, Func<int, int>? field = null, int step = 1) =>
		new (letter, min, max, v => $"r{v}", field ?? (v => v), step);

	private static Operand Imm (char letter, int min, int max) => new (letter, min, max, v => (v & 1) == 0 ? $"0x{v:X}" : $"{v}", v => v);

	private static readonly Operand D = Rd ();
	private static readonly Operand R = Rd ('r');
	private static readonly Operand DHigh = Rd ('d', 16, 31, v => v - 16);
	private static readonly Operand K8 = Imm ('K', 0, 255);
	private static readonly Operand Io5 = Imm ('A', 0, 31);
	private static readonly Operand Io6 = Imm ('A', 0, 63);
	private static readonly Operand Bit = Imm ('b', 0, 7);
	private static readonly Operand Bit3s = Imm ('s', 0, 7);
	private static readonly Operand Word = Rd ('d', 24, 30, v => (v - 24) / 2, step: 2);
	private static readonly Operand K6 = Imm ('K', 0, 63);
	private static readonly Operand Q = Imm ('q', 0, 63);
	private static readonly Operand Addr16 = Imm ('k', 0, 65535);

	// A relative operand in words, spelt as avr-objdump prints it: '.' is the address after the instruction
	private static Operand Rel (int min, int max) => new ('k', min, max, v => v >= 0 ? $".+{2 * v}" : $".-{-2 * v}", v => v);

	// CALL and JMP take a byte address; the field is the word address (22 bits across both words). The manual's top end,
	// 4M - 1, is checked in AssemblerFindingTests: here the range stops at 2M - 1, which the assembler takes
	private static readonly Operand Abs22 = new ('k', 0, (1 << 21) - 1, v => $"0x{2L * v:X}", v => v);

	private static readonly Form[] Forms = [
		new ("adc {0}, {1}", "ADC", "0001 11rd dddd rrrr", "6.1", D, R),
		new ("add {0}, {1}", "ADD", "0000 11rd dddd rrrr", "6.2", D, R),
		new ("adiw {0}, {1}", "ADIW", "1001 0110 KKdd KKKK", "6.3", Word, K6),
		new ("and {0}, {1}", "AND", "0010 00rd dddd rrrr", "6.4", D, R),
		new ("andi {0}, {1}", "ANDI", "0111 KKKK dddd KKKK", "6.5", DHigh, K8),
		new ("asr {0}", "ASR", "1001 010d dddd 0101", "6.6", D),
		new ("bclr {0}", "BCLR", "1001 0100 1sss 1000", "6.7", Bit3s),
		new ("bld {0}, {1}", "BLD", "1111 100d dddd 0bbb", "6.8", D, Bit),
		new ("brbc {0}, {1}", "BRBC", "1111 01kk kkkk ksss", "6.9", Bit3s, Rel (-64, 63)),
		new ("brbs {0}, {1}", "BRBS", "1111 00kk kkkk ksss", "6.10", Bit3s, Rel (-64, 63)),
		new ("break", "BREAK", "1001 0101 1001 1000", "6.13"),
		new ("bset {0}", "BSET", "1001 0100 0sss 1000", "6.30", Bit3s),
		new ("bst {0}, {1}", "BST", "1111 101d dddd 0bbb", "6.31", D, Bit),
		new ("call {0}", "CALL", "1001 010k kkkk 111k", "6.32", Abs22),
		new ("cbi {0}, {1}", "CBI", "1001 1000 AAAA Abbb", "6.33", Io5, Bit),
		new ("com {0}", "COM", "1001 010d dddd 0000", "6.44", D),
		new ("cp {0}, {1}", "CP", "0001 01rd dddd rrrr", "6.45", D, R),
		new ("cpc {0}, {1}", "CPC", "0000 01rd dddd rrrr", "6.46", D, R),
		new ("cpi {0}, {1}", "CPI", "0011 KKKK dddd KKKK", "6.47", DHigh, K8),
		new ("cpse {0}, {1}", "CPSE", "0001 00rd dddd rrrr", "6.48", D, R),
		new ("dec {0}", "DEC", "1001 010d dddd 1010", "6.49", D),
		new ("des {0}", "NOP", "1001 0100 KKKK 1011", "6.50 (run as NOP on these chips)", Imm ('K', 0, 15)),
		new ("eicall", "EICALL", "1001 0101 0001 1001", "6.51"),
		new ("eijmp", "EIJMP", "1001 0100 0001 1001", "6.52"),
		new ("elpm", "ELPM", "1001 0101 1101 1000", "6.53 (i)"),
		new ("elpm {0}, Z", "ELPM_REG", "1001 000d dddd 0110", "6.53 (ii)", D),
		new ("elpm {0}, Z+", "ELPM_INC", "1001 000d dddd 0111", "6.53 (iii)", D),
		new ("eor {0}, {1}", "EOR", "0010 01rd dddd rrrr", "6.54", D, R),
		new ("fmul {0}, {1}", "FMUL", "0000 0011 0ddd 1rrr", "6.55", Rd ('d', 16, 23, v => v - 16), Rd ('r', 16, 23, v => v - 16)),
		new ("fmuls {0}, {1}", "FMULS", "0000 0011 1ddd 0rrr", "6.56", Rd ('d', 16, 23, v => v - 16), Rd ('r', 16, 23, v => v - 16)),
		new ("fmulsu {0}, {1}", "FMULSU", "0000 0011 1ddd 1rrr", "6.57", Rd ('d', 16, 23, v => v - 16), Rd ('r', 16, 23, v => v - 16)),
		new ("icall", "ICALL", "1001 0101 0000 1001", "6.58"),
		new ("ijmp", "IJMP", "1001 0100 0000 1001", "6.59"),
		new ("in {0}, {1}", "IN", "1011 0AAd dddd AAAA", "6.60", D, Io6),
		new ("inc {0}", "INC", "1001 010d dddd 0011", "6.61", D),
		new ("jmp {0}", "JMP", "1001 010k kkkk 110k", "6.62", Abs22),
		new ("lac Z, {0}", "LAC", "1001 001r rrrr 0110", "6.63", R),
		new ("las Z, {0}", "LAS", "1001 001r rrrr 0101", "6.64", R),
		new ("lat Z, {0}", "LAT", "1001 001r rrrr 0111", "6.65", R),
		new ("ld {0}, X", "LDX", "1001 000d dddd 1100", "6.66 (i)", D),
		new ("ld {0}, X+", "LDX_INC", "1001 000d dddd 1101", "6.66 (ii)", D),
		new ("ld {0}, -X", "LDX_DEC", "1001 000d dddd 1110", "6.66 (iii)", D),
		new ("ld {0}, Y", "LDY", "1000 000d dddd 1000", "6.67 (i)", D),
		new ("ld {0}, Y+", "LDY_INC", "1001 000d dddd 1001", "6.67 (ii)", D),
		new ("ld {0}, -Y", "LDY_DEC", "1001 000d dddd 1010", "6.67 (iii)", D),
		new ("ldd {0}, Y+{1}", "LDDY", "10q0 qq0d dddd 1qqq", "6.67 (iv)", D, Q with { Min = 1 }),
		new ("ld {0}, Z", "LDZ", "1000 000d dddd 0000", "6.68 (i)", D),
		new ("ld {0}, Z+", "LDZ_INC", "1001 000d dddd 0001", "6.68 (ii)", D),
		new ("ld {0}, -Z", "LDZ_DEC", "1001 000d dddd 0010", "6.68 (iii)", D),
		new ("ldd {0}, Z+{1}", "LDDZ", "10q0 qq0d dddd 0qqq", "6.68 (iv)", D, Q with { Min = 1 }),
		new ("ldi {0}, {1}", "LDI", "1110 KKKK dddd KKKK", "6.69", DHigh, K8),
		new ("lds {0}, {1}", "LDS", "1001 000d dddd 0000", "6.70", D, Addr16),
		new ("lpm", "LPM", "1001 0101 1100 1000", "6.72 (i)"),
		new ("lpm {0}, Z", "LPM_REG", "1001 000d dddd 0100", "6.72 (ii)", D),
		new ("lpm {0}, Z+", "LPM_INC", "1001 000d dddd 0101", "6.72 (iii)", D),
		new ("lsr {0}", "LSR", "1001 010d dddd 0110", "6.74", D),
		new ("mov {0}, {1}", "MOV", "0010 11rd dddd rrrr", "6.75", D, R),
		new ("movw {0}, {1}", "MOVW", "0000 0001 dddd rrrr", "6.76", Rd ('d', 0, 30, v => v / 2, 2), Rd ('r', 0, 30, v => v / 2, 2)),
		new ("mul {0}, {1}", "MUL", "1001 11rd dddd rrrr", "6.77", D, R),
		new ("muls {0}, {1}", "MULS", "0000 0010 dddd rrrr", "6.78", DHigh, Rd ('r', 16, 31, v => v - 16)),
		new ("mulsu {0}, {1}", "MULSU", "0000 0011 0ddd 0rrr", "6.79", Rd ('d', 16, 23, v => v - 16), Rd ('r', 16, 23, v => v - 16)),
		new ("neg {0}", "NEG", "1001 010d dddd 0001", "6.80", D),
		new ("nop", "NOP", "0000 0000 0000 0000", "6.81"),
		new ("or {0}, {1}", "OR", "0010 10rd dddd rrrr", "6.82", D, R),
		new ("ori {0}, {1}", "SBR", "0110 KKKK dddd KKKK", "6.83", DHigh, K8),
		new ("out {1}, {0}", "OUT", "1011 1AAr rrrr AAAA", "6.84", R, Io6),
		new ("pop {0}", "POP", "1001 000d dddd 1111", "6.85", D),
		new ("push {0}", "PUSH", "1001 001d dddd 1111", "6.86", D),
		new ("rcall {0}", "RCALL", "1101 kkkk kkkk kkkk", "6.87", Rel (-2048, 2047)),
		new ("ret", "RET", "1001 0101 0000 1000", "6.88"),
		new ("reti", "RETI", "1001 0101 0001 1000", "6.89"),
		new ("rjmp {0}", "RJMP", "1100 kkkk kkkk kkkk", "6.90", Rel (-2048, 2047)),
		new ("ror {0}", "ROR", "1001 010d dddd 0111", "6.92", D),
		new ("sbc {0}, {1}", "SBC", "0000 10rd dddd rrrr", "6.93", D, R),
		new ("sbci {0}, {1}", "SBCI", "0100 KKKK dddd KKKK", "6.94", DHigh, K8),
		new ("sbi {0}, {1}", "SBI", "1001 1010 AAAA Abbb", "6.95", Io5, Bit),
		new ("sbic {0}, {1}", "SBIC", "1001 1001 AAAA Abbb", "6.96", Io5, Bit),
		new ("sbis {0}, {1}", "SBIS", "1001 1011 AAAA Abbb", "6.97", Io5, Bit),
		new ("sbiw {0}, {1}", "SBIW", "1001 0111 KKdd KKKK", "6.98", Word, K6),
		new ("sbr {0}, {1}", "SBR", "0110 KKKK dddd KKKK", "6.99", DHigh, K8),
		new ("sbrc {0}, {1}", "SBRC", "1111 110r rrrr 0bbb", "6.100", R, Bit),
		new ("sbrs {0}, {1}", "SBRS", "1111 111r rrrr 0bbb", "6.101", R, Bit),
		new ("sleep", "SLEEP", "1001 0101 1000 1000", "6.111"),
		new ("spm", "SPM", "1001 0101 1110 1000", "6.112"),
		new ("spm Z+", "SPM", "1001 0101 1111 1000", "6.113 (v)"),
		new ("st X, {0}", "STX", "1001 001r rrrr 1100", "6.114 (i)", R),
		new ("st X+, {0}", "STX_INC", "1001 001r rrrr 1101", "6.114 (ii)", R),
		new ("st -X, {0}", "STX_DEC", "1001 001r rrrr 1110", "6.114 (iii)", R),
		new ("st Y, {0}", "STY", "1000 001r rrrr 1000", "6.115 (i)", R),
		new ("st Y+, {0}", "STY_INC", "1001 001r rrrr 1001", "6.115 (ii)", R),
		new ("st -Y, {0}", "STY_DEC", "1001 001r rrrr 1010", "6.115 (iii)", R),
		new ("std Y+{1}, {0}", "STDY", "10q0 qq1r rrrr 1qqq", "6.115 (iv)", R, Q with { Min = 1 }),
		new ("st Z, {0}", "STZ", "1000 001r rrrr 0000", "6.116 (i)", R),
		new ("st Z+, {0}", "STZ_INC", "1001 001r rrrr 0001", "6.116 (ii)", R),
		new ("st -Z, {0}", "STZ_DEC", "1001 001r rrrr 0010", "6.116 (iii)", R),
		new ("std Z+{1}, {0}", "STDZ", "10q0 qq1r rrrr 0qqq", "6.116 (iv)", R, Q with { Min = 1 }),
		new ("sts {1}, {0}", "STS", "1001 001d dddd 0000", "6.117", D, Addr16),
		new ("sub {0}, {1}", "SUB", "0001 10rd dddd rrrr", "6.119", D, R),
		new ("subi {0}, {1}", "SUBI", "0101 KKKK dddd KKKK", "6.120", DHigh, K8),
		new ("swap {0}", "SWAP", "1001 010d dddd 0010", "6.121", D),
		new ("wdr", "WDR", "1001 0101 1010 1000", "6.123"),
		new ("xch Z, {0}", "XCH", "1001 001r rrrr 0100", "6.124", R),
	];

	// Aliases: the source, and the source of the instruction the manual says it is
	private static readonly (string Alias, string Same, string Section)[] Aliases = [
		.. new[] { ("brcc", 'c', 0), ("brcs", 's', 0), ("brsh", 'c', 0), ("brlo", 's', 0), ("brne", 'c', 1), ("breq", 's', 1),
			("brpl", 'c', 2), ("brmi", 's', 2), ("brvc", 'c', 3), ("brvs", 's', 3), ("brge", 'c', 4), ("brlt", 's', 4),
			("brhc", 'c', 5), ("brhs", 's', 5), ("brtc", 'c', 6), ("brts", 's', 6), ("brid", 'c', 7), ("brie", 's', 7) }
			.SelectMany (b => new[] { -64, -1, 0, 1, 63 }.Select (k => ($"{b.Item1} {Rel (-64, 63).Text (k)}",
				$"brb{b.Item2} {b.Item3}, {Rel (-64, 63).Text (k)}", "6.11 to 6.29"))),
		.. new[] { "c", "z", "n", "v", "s", "h", "t", "i" }.SelectMany ((f, s) => new[] {
			($"se{f}", $"bset {s}", "6.102 to 6.110"), ($"cl{f}", $"bclr {s}", "6.36 to 6.43") }),
		.. new[] { 0, 7, 16, 31 }.SelectMany (d => new[] {
			($"clr r{d}", $"eor r{d}, r{d}", "6.37"), ($"lsl r{d}", $"add r{d}, r{d}", "6.73"),
			($"rol r{d}", $"adc r{d}, r{d}", "6.91"), ($"tst r{d}", $"and r{d}, r{d}", "6.122") }),
		.. new[] { 16, 23, 31 }.Select (d => ($"ser r{d}", $"ldi r{d}, 0xFF", "6.103")),
		("ldd r5, Y+0", "ld r5, Y", "6.67 (iv) with q = 0"),
		("std Z+0, r5", "st Z, r5", "6.116 (iv) with q = 0"),
	];

	private static ushort[] Words (string source)
	{
		var assembler = new AvrAssembler ();
		var bytes = assembler.Assemble (source);
		Assert.That (assembler.Errors, Is.Empty, $"{source}: {string.Join ("; ", assembler.Errors)}");
		return Enumerable.Range (0, bytes.Length / 2).Select (i => (ushort)(bytes[2 * i] | bytes[2 * i + 1] << 8)).ToArray ();
	}

	private static bool Fails (string source)
	{
		var assembler = new AvrAssembler ();
		assembler.Assemble (source);
		return assembler.Errors.Count > 0;
	}

	// The bits of one letter of the pattern, most significant first
	private static int FieldOf (string pattern, char letter, ushort word)
	{
		var bits = pattern.Replace (" ", "");
		var value = 0;
		for (var i = 0; i < 16; i++)
			if (bits[i] == letter) value = value << 1 | (word >> (15 - i) & 1);
		return value;
	}

	private static bool FixedBitsMatch (string pattern, ushort word)
	{
		var bits = pattern.Replace (" ", "");
		for (var i = 0; i < 16; i++)
			if (bits[i] is '0' or '1' && (word >> (15 - i) & 1) != bits[i] - '0') return false;
		return true;
	}

	// Checks one assembled form; returns the problems found
	private static IEnumerable<string> Check (Form form, int[] values)
	{
		var source = string.Format (form.Source, values.Select ((v, i) => (object)form.Operands[i].Text (v)).ToArray ());
		var words = Words (source);
		var handler = LutDecoder.Table[words[0]].Method.Name;
		if (handler != form.Handler) yield return $"{source} ({form.Section}): 0x{words[0]:X4} runs {handler}, not {form.Handler}";
		if (!FixedBitsMatch (form.Pattern, words[0])) yield return $"{source} ({form.Section}): 0x{words[0]:X4} does not match {form.Pattern}";
		for (var i = 0; i < values.Length; i++) {
			var op = form.Operands[i];
			var expected = op.Field (values[i]);
			int actual;
			if (form.Handler is "LDS" or "STS" && op.Letter == 'k') actual = words[1];
			else if (form.Handler is "CALL" or "JMP") actual = FieldOf (form.Pattern, 'k', words[0]) << 16 | words[1];
			else {
				actual = FieldOf (form.Pattern, op.Letter, words[0]);
				var width = form.Pattern.Count (c => c == op.Letter);
				if (op.Letter == 'k' && actual >= 1 << (width - 1)) actual -= 1 << width; // relative: two's complement
			}
			if (actual != expected) yield return $"{source} ({form.Section}): field {op.Letter} is {actual}, wrote {expected}";
		}
	}

	private static IEnumerable<int[]> Cases (Form form, Random random)
	{
		if (form.Operands.Length == 0) {
			yield return [];
			yield break;
		}
		int Pick (Operand op) => op.Min + random.Next ((op.Max - op.Min) / op.Step + 1) * op.Step;
		// Both ends of every range against the others' ends, then random values
		var ends = form.Operands.Select (op => new[] { op.Min, op.Max }).ToArray ();
		foreach (var a in ends[0])
			if (ends.Length == 1) yield return [a];
			else foreach (var b in ends[1]) yield return [a, b];
		for (var n = 0; n < 200; n++) yield return form.Operands.Select (Pick).ToArray ();
	}

	[Test (Description = "Chapter 6 of the AVR Instruction Set Manual: every operand form, 200 random operand sets and every pair of range ends, " +
	                     "reaches the handler of its instruction in the emulator's decode table, and the fields of the manual's pattern hold the " +
	                     "operands written")]
	public void EveryForm_DecodesToTheOperandsWritten ()
	{
		var random = new Random (6);
		var problems = Forms.SelectMany (f => Cases (f, random).SelectMany (v => Check (f, v))).Distinct ().ToList ();
		Assert.That (problems, Is.Empty, $"{problems.Count} problems");
	}

	[Test (Description = "Each alias of chapter 6 (BRCC to BRIE, SEC to CLI, CLR, LSL, ROL, TST, SER, LD/ST with q = 0) assembles to the " +
	                     "instruction the manual says it is")]
	public void EveryAlias_IsTheInstructionTheManualNames ()
	{
		var problems = Aliases.Where (a => !Words (a.Alias).SequenceEqual (Words (a.Same)))
			.Select (a => $"{a.Alias} ({a.Section}) is not {a.Same}").ToList ();
		Assert.That (problems, Is.Empty);
	}

	[Test (Description = "Chapter 6 operand columns: one past each end of every range (and each odd register where the manual lists only " +
	                     "even ones) is an error, never a wrapped encoding")]
	public void OnePastEachEnd_IsAnError ()
	{
		var problems = new List<string> ();
		foreach (var form in Forms) {
			for (var i = 0; i < form.Operands.Length; i++) {
				var op = form.Operands[i];
				var others = form.Operands.Select (o => o.Min).ToArray ();
				var outside = new List<int> { op.Max + 1 };
				// The low end: below a register range, or a negative number; Y+0 and Z+0 are LD/ST (checked as aliases)
				if (op.Letter != 'q') outside.Add (op.Min - 1);
				if (op.Step == 2) outside.Add (op.Min + 1);
				foreach (var v in outside) {
					if (op.Text (0) == "r0" && v is < 0 or > 31) continue; // not a register at all: covered by "r32" below
					if (op == Abs22 && v > op.Max) continue; // the top of CALL and JMP: AssemblerFindingTests
					if (op.Letter == 'K' && op.Max == 255 && v == -1) continue; // the signed spelling -128..-1, a written choice
					var values = (int[])others.Clone ();
					values[i] = v;
					var source = string.Format (form.Source, values.Select ((x, j) => (object)form.Operands[j].Text (x)).ToArray ());
					if (!Fails (source)) problems.Add ($"{source} ({form.Section}) assembled");
				}
			}
		}
		foreach (var source in new[] { "mov r32, r0", "mov r0, r32", "ldi r16, -129", "ldi r16, 256" })
			if (!Fails (source)) problems.Add ($"{source} assembled");
		Assert.That (problems, Is.Empty);
	}

	[Test (Description = "6.9/6.90: a branch to a label reaches PC + k + 1 at both ends of k, backwards and forwards (-64..63, -2K..2K-1), " +
	                     "and one past either end is an error")]
	public void LabelBranchesAtTheirLimits ()
	{
		static string Program (string mnemonic, int k) => k >= 0
			? $"{mnemonic} t\n.org {2 * (k + 1)}\nt: nop"
			: $"t:\n.org {-2 * k - 2}\n{mnemonic} t";
		var problems = new List<string> ();
		foreach (var (mnemonic, min, max, pattern) in new[] {
			("brne", -64, 63, "1111 01kk kkkk ksss"), ("rjmp", -2048, 2047, "1100 kkkk kkkk kkkk"), ("rcall", -2048, 2047, "1101 kkkk kkkk kkkk") }) {
			foreach (var k in new[] { min, min + 1, -1, 0, 1, max - 1, max }) {
				var words = Words (Program (mnemonic, k));
				var at = k >= 0 ? 0 : -k - 1;
				var width = pattern.Count (c => c == 'k');
				var field = FieldOf (pattern, 'k', words[at]);
				if (field >= 1 << (width - 1)) field -= 1 << width;
				if (field != k) problems.Add ($"{mnemonic} with k = {k}: field {field}");
			}
			foreach (var k in new[] { min - 1, max + 1 })
				if (!Fails (Program (mnemonic, k))) problems.Add ($"{mnemonic} with k = {k} assembled");
		}
		Assert.That (problems, Is.Empty);
	}

	[Test (Description = "Labels, a forward reference, .org, .equ, .db and .dw: CALL and JMP to a label hold its word address in both words, a " +
	                     "label after .org is that byte address, and data lands little-endian where the location counter says")]
	public void LabelsOrgAndData ()
	{
		var words = Words ("jmp far\ncall far\nlds r1, var\n.equ N = 0x1234\n.dw N, far\n.db 1, 2\n.org 0x200\nfar: nop\n.dseg\nvar: .byte 1");
		Assert.That (words, Is.EqualTo (new ushort[] { 0x940C, 0x0100, 0x940E, 0x0100, 0x9010, 0x0100, 0x1234, 0x0200, 0x0201 }
			.Concat (Enumerable.Repeat ((ushort)0, (0x200 - 18) / 2)).Append ((ushort)0)));
	}

	[TestCase ("ATtiny85", 0x60)]
	[TestCase ("ATmega328P", 0x100)]
	[TestCase ("ATmega2560", 0x200)]
	[Description ("The data segment starts at the chip's first SRAM address (each datasheet's data memory map): .dseg labels count from there")]
	public void DataSegmentStartsAtTheFirstSramAddress (string device, int start)
	{
		var assembler = new AvrAssembler (null, device);
		var bytes = assembler.Assemble ("lds r1, b\n.dseg\na: .byte 1, 2, 3\nb: .byte 1");
		Assert.That (assembler.Errors, Is.Empty, string.Join ("; ", assembler.Errors));
		Assert.That (bytes[2] | bytes[3] << 8, Is.EqualTo (start + 3));
	}
}
