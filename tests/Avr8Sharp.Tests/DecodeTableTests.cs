using System.Numerics;
using System.Reflection;
using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The decode tables against an independent table of encodings copied from the AVR Instruction
/// Set Manual (DS40002198C, chapter 6). DecoderEquivalenceTests proves that SwitchDecoder behaves
/// as the two table decoders do, so this pins the dispatch of all three.
/// </summary>
[TestFixture]
public unsafe class DecodeTableTests
{
	// One row per opcode form, bits as the manual prints them: 0 and 1 are fixed, a letter is an
	// operand. Aliases (BREQ, CLC, LSL, TST, ...) are left out: their encodings are rows below.
	// LDS and STS of the reduced core (AVRrc, 6.71 and 6.118) reuse the LDD/STD encodings on parts
	// that have no LDD/STD; the emulator models the classic and XMEGA cores, so they are left out too.
	private static readonly (string Encoding, string Handler, string Section)[] Manual = [
		("0001 11rd dddd rrrr", "ADC", "6.1"),
		("0000 11rd dddd rrrr", "ADD", "6.2"),
		("1001 0110 KKdd KKKK", "ADIW", "6.3"),
		("0010 00rd dddd rrrr", "AND", "6.4"),
		("0111 KKKK dddd KKKK", "ANDI", "6.5"),
		("1001 010d dddd 0101", "ASR", "6.6"),
		("1001 0100 1sss 1000", "BCLR", "6.7"),
		("1111 100d dddd 0bbb", "BLD", "6.8"),
		("1111 01kk kkkk ksss", "BRBC", "6.9"),
		("1111 00kk kkkk ksss", "BRBS", "6.10"),
		("1001 0101 1001 1000", "BREAK", "6.13"),
		("1001 0100 0sss 1000", "BSET", "6.30"),
		("1111 101d dddd 0bbb", "BST", "6.31"),
		("1001 010k kkkk 111k", "CALL", "6.32"),
		("1001 1000 AAAA Abbb", "CBI", "6.33"),
		("1001 010d dddd 0000", "COM", "6.44"),
		("0001 01rd dddd rrrr", "CP", "6.45"),
		("0000 01rd dddd rrrr", "CPC", "6.46"),
		("0011 KKKK dddd KKKK", "CPI", "6.47"),
		("0001 00rd dddd rrrr", "CPSE", "6.48"),
		("1001 010d dddd 1010", "DEC", "6.49"),
		("1001 0100 KKKK 1011", "DES", "6.50"),
		("1001 0101 0001 1001", "EICALL", "6.51"),
		("1001 0100 0001 1001", "EIJMP", "6.52"),
		("1001 0101 1101 1000", "ELPM", "6.53 (i)"),
		("1001 000d dddd 0110", "ELPM_REG", "6.53 (ii)"),
		("1001 000d dddd 0111", "ELPM_INC", "6.53 (iii)"),
		("0010 01rd dddd rrrr", "EOR", "6.54"),
		("0000 0011 0ddd 1rrr", "FMUL", "6.55"),
		("0000 0011 1ddd 0rrr", "FMULS", "6.56"),
		("0000 0011 1ddd 1rrr", "FMULSU", "6.57"),
		("1001 0101 0000 1001", "ICALL", "6.58"),
		("1001 0100 0000 1001", "IJMP", "6.59"),
		("1011 0AAd dddd AAAA", "IN", "6.60"),
		("1001 010d dddd 0011", "INC", "6.61"),
		("1001 010k kkkk 110k", "JMP", "6.62"),
		("1001 001r rrrr 0110", "LAC", "6.63"),
		("1001 001r rrrr 0101", "LAS", "6.64"),
		("1001 001r rrrr 0111", "LAT", "6.65"),
		("1001 000d dddd 1100", "LDX", "6.66 (i)"),
		("1001 000d dddd 1101", "LDX_INC", "6.66 (ii)"),
		("1001 000d dddd 1110", "LDX_DEC", "6.66 (iii)"),
		("1000 000d dddd 1000", "LDY", "6.67 (i)"),
		("1001 000d dddd 1001", "LDY_INC", "6.67 (ii)"),
		("1001 000d dddd 1010", "LDY_DEC", "6.67 (iii)"),
		("10q0 qq0d dddd 1qqq", "LDDY", "6.67 (iv)"),
		("1000 000d dddd 0000", "LDZ", "6.68 (i)"),
		("1001 000d dddd 0001", "LDZ_INC", "6.68 (ii)"),
		("1001 000d dddd 0010", "LDZ_DEC", "6.68 (iii)"),
		("10q0 qq0d dddd 0qqq", "LDDZ", "6.68 (iv)"),
		("1110 KKKK dddd KKKK", "LDI", "6.69"),
		("1001 000d dddd 0000", "LDS", "6.70"),
		("1001 0101 1100 1000", "LPM", "6.72 (i)"),
		("1001 000d dddd 0100", "LPM_REG", "6.72 (ii)"),
		("1001 000d dddd 0101", "LPM_INC", "6.72 (iii)"),
		("1001 010d dddd 0110", "LSR", "6.74"),
		("0010 11rd dddd rrrr", "MOV", "6.75"),
		("0000 0001 dddd rrrr", "MOVW", "6.76"),
		("1001 11rd dddd rrrr", "MUL", "6.77"),
		("0000 0010 dddd rrrr", "MULS", "6.78"),
		("0000 0011 0ddd 0rrr", "MULSU", "6.79"),
		("1001 010d dddd 0001", "NEG", "6.80"),
		("0000 0000 0000 0000", "NOP", "6.81"),
		("0010 10rd dddd rrrr", "OR", "6.82"),
		("0110 KKKK dddd KKKK", "SBR", "6.83 ORI, 6.99 SBR"),
		("1011 1AAr rrrr AAAA", "OUT", "6.84"),
		("1001 000d dddd 1111", "POP", "6.85"),
		("1001 001d dddd 1111", "PUSH", "6.86"),
		("1101 kkkk kkkk kkkk", "RCALL", "6.87"),
		("1001 0101 0000 1000", "RET", "6.88"),
		("1001 0101 0001 1000", "RETI", "6.89"),
		("1100 kkkk kkkk kkkk", "RJMP", "6.90"),
		("1001 010d dddd 0111", "ROR", "6.92"),
		("0000 10rd dddd rrrr", "SBC", "6.93"),
		("0100 KKKK dddd KKKK", "SBCI", "6.94"),
		("1001 1010 AAAA Abbb", "SBI", "6.95"),
		("1001 1001 AAAA Abbb", "SBIC", "6.96"),
		("1001 1011 AAAA Abbb", "SBIS", "6.97"),
		("1001 0111 KKdd KKKK", "SBIW", "6.98"),
		("1111 110r rrrr 0bbb", "SBRC", "6.100"),
		("1111 111r rrrr 0bbb", "SBRS", "6.101"),
		("1001 0101 1000 1000", "SLEEP", "6.111"),
		("1001 0101 1110 1000", "SPM", "6.112, 6.113 (i)-(iv)"),
		("1001 0101 1111 1000", "SPM", "6.113 (v)-(viii)"),
		("1001 001r rrrr 1100", "STX", "6.114 (i)"),
		("1001 001r rrrr 1101", "STX_INC", "6.114 (ii)"),
		("1001 001r rrrr 1110", "STX_DEC", "6.114 (iii)"),
		("1000 001r rrrr 1000", "STY", "6.115 (i)"),
		("1001 001r rrrr 1001", "STY_INC", "6.115 (ii)"),
		("1001 001r rrrr 1010", "STY_DEC", "6.115 (iii)"),
		("10q0 qq1r rrrr 1qqq", "STDY", "6.115 (iv)"),
		("1000 001r rrrr 0000", "STZ", "6.116 (i)"),
		("1001 001r rrrr 0001", "STZ_INC", "6.116 (ii)"),
		("1001 001r rrrr 0010", "STZ_DEC", "6.116 (iii)"),
		("10q0 qq1r rrrr 0qqq", "STDZ", "6.116 (iv)"),
		("1001 001d dddd 0000", "STS", "6.117"),
		("0001 10rd dddd rrrr", "SUB", "6.119"),
		("0101 KKKK dddd KKKK", "SUBI", "6.120"),
		("1001 010d dddd 0010", "SWAP", "6.121"),
		("1001 0101 1010 1000", "WDR", "6.123"),
		("1001 001r rrrr 0100", "XCH", "6.124"),
	];

	// What the decoders run today where the manual names an instruction the emulator does not implement
	private static readonly Dictionary<string, string> RunInstead = new () {
		["DES"] = "NOP",
	};

	// Opcodes that match no row of the manual: today they all run as NOP
	private const int UndefinedOpcodes = 1554;

	private static readonly OpcodeAction[] LutTable = (OpcodeAction[])typeof (LutDecoder)
		.GetField ("Table", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue (null)!;

	private static readonly nint* NativeTable = (nint*)Pointer.Unbox (typeof (NativeLutDecoder)
		.GetField ("LookupTable", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue (null)!);

	private static readonly Dictionary<nint, string> HandlerAt = typeof (Opcodes)
		.GetMethods (BindingFlags.Public | BindingFlags.Static)
		.Where (m => m.GetParameters ().Select (p => p.ParameterType).SequenceEqual ([typeof (AvrCpu), typeof (ushort)]))
		.ToDictionary (m => m.MethodHandle.GetFunctionPointer (), m => m.Name);

	private static (ushort Mask, ushort Bits) Parse (string encoding)
	{
		var bits = encoding.Replace (" ", "");
		ushort mask = 0, value = 0;
		for (var i = 0; i < 16; i++) {
			if (bits[i] is not ('0' or '1')) continue;
			mask |= (ushort)(0x8000 >> i);
			if (bits[i] == '1') value |= (ushort)(0x8000 >> i);
		}
		return (mask, value);
	}

	private static readonly (ushort Mask, ushort Bits, string Handler, string Section)[] Rows =
		Manual.Select (r => Parse (r.Encoding) is var (m, b) ? (m, b, r.Handler, r.Section) : default).ToArray ();

	// The manual's instruction for an opcode, or null if no row matches. LD Rd,Y is LDD Rd,Y+q with
	// q = 0 (and so on for Z and for ST): where rows overlap, the one with more fixed bits is the form
	// the manual lists for that opcode.
	private static (string Handler, string Section)? ManualFor (int opcode)
	{
		(string, string)? best = null;
		var bestFixed = -1;
		foreach (var row in Rows) {
			if ((opcode & row.Mask) != row.Bits) continue;
			var fixedBits = BitOperations.PopCount (row.Mask);
			if (fixedBits > bestFixed) (best, bestFixed) = ((row.Handler, row.Section), fixedBits);
		}
		return best;
	}

	private static string LutHandler (int opcode) => LutTable[opcode].Method.Name;

	private static string NativeHandler (int opcode) =>
		HandlerAt.TryGetValue (NativeTable[opcode], out var name) ? name : $"an unknown function at 0x{NativeTable[opcode]:X}";

	[Test (Description = "Rows that overlap are always a short form and its general one, and every handler named exists")]
	public void Manual_Table_Is_Consistent ()
	{
		Assert.That (HandlerAt.Values, Does.Contain ("NOP").And.Contain ("ADC"), "handler entry points found");
		var problems = new List<string> ();
		foreach (var row in Manual) {
			if (!RunInstead.ContainsKey (row.Handler) && typeof (Opcodes).GetMethod (row.Handler) == null)
				problems.Add ($"{row.Section}: no handler Opcodes.{row.Handler}");
		}
		for (var i = 0; i < Rows.Length; i++) {
			for (var j = i + 1; j < Rows.Length; j++) {
				var (a, b) = (Rows[i], Rows[j]);
				var common = a.Mask & b.Mask;
				if ((a.Bits & common) != (b.Bits & common)) continue;
				if (BitOperations.PopCount (a.Mask) == BitOperations.PopCount (b.Mask) && a.Handler != b.Handler)
					problems.Add ($"{a.Section} {a.Handler} and {b.Section} {b.Handler} overlap with as many fixed bits");
			}
		}
		Assert.That (problems, Is.Empty);
	}

	[Test (Description = "Every opcode reaches the handler of the manual's instruction; one the manual does not define reaches NOP")]
	public void Every_Opcode_Reaches_The_Handler_The_Manual_Names ()
	{
		var mismatches = new List<string> ();
		for (var opcode = 0; opcode <= 0xffff; opcode++) {
			var manual = ManualFor (opcode);
			var expected = manual?.Handler ?? "NOP";
			expected = RunInstead.GetValueOrDefault (expected, expected);
			var (lut, native) = (LutHandler (opcode), NativeHandler (opcode));
			if (lut != expected || native != expected)
				mismatches.Add ($"0x{opcode:X4} ({(manual is { } m ? $"{m.Handler}, {m.Section}" : "undefined")}): " +
				                $"expected {expected}, LutDecoder runs {lut}, NativeLutDecoder runs {native}");
		}
		Assert.That (mismatches, Is.Empty, $"{mismatches.Count} opcodes");
	}

	[Test (Description = "The opcodes the manual does not define are counted, and run as NOP")]
	public void Undefined_Opcodes_Run_As_NOP ()
	{
		var undefined = Enumerable.Range (0, 0x10000).Where (op => ManualFor (op) == null).ToList ();
		Assert.Multiple (() => {
			Assert.That (undefined, Has.Count.EqualTo (UndefinedOpcodes));
			// Erased flash reads 0xFFFF: SBRS with bit 3 set, which the manual does not define
			Assert.That (undefined, Does.Contain (0xffff));
			Assert.That (undefined.Where (op => LutHandler (op) != "NOP" || NativeHandler (op) != "NOP").Select (op => $"0x{op:X4}"),
				Is.Empty);
		});
	}

	[Test (Description = "Every instruction of the manual has a handler but DES, which the manual has for the XMEGA core (\"This instruction is not " +
	                     "available in all devices. Refer to the device specific instruction set summary\") and no supported chip's Instruction Set " +
	                     "Summary lists: its opcodes, 0x940B to 0x94FB, are reserved on these chips and run as a no-op, as the other reserved opcodes do")]
	public void Instructions_The_Manual_Defines_Are_Not_NOP_Except_Des ()
	{
		var silent = Enumerable.Range (0, 0x10000)
			.Where (op => ManualFor (op) is { } m && m.Handler != "NOP" && LutHandler (op) == "NOP")
			.ToList ();
		Assert.Multiple (() => {
			Assert.That (silent.Select (op => ManualFor (op)!.Value.Handler).Distinct (), Is.EqualTo (new[] { "DES" }));
			Assert.That (silent, Is.EqualTo (Enumerable.Range (0, 16).Select (k => 0x940b | k << 4)));
		});
	}
}
