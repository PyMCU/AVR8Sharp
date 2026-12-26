using AVR8Sharp.Core.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Operands take the assembler's number syntax everywhere, and an operand outside the range its encoding holds is an error
/// with the line number, never a wrapped encoding.
/// </summary>
[TestFixture]
public class AssemblerOperandRangeTests
{
	private static ushort Word (string source)
	{
		var assembler = new AvrAssembler ();
		var bytes = assembler.Assemble (source);
		Assert.That (assembler.Errors, Is.Empty, string.Join ("; ", assembler.Errors));
		return (ushort)(bytes[0] | bytes[1] << 8);
	}

	private static string Error (string source)
	{
		var assembler = new AvrAssembler ();
		assembler.Assemble (source);
		Assert.That (assembler.Errors, Has.Count.EqualTo (1), "one error");
		return assembler.Errors[0];
	}

	// LDD Rd, Y+q: 10q0 qq0d dddd 1qqq; STD Y+q, Rr: 10q0 qq1r rrrr 1qqq (Z: bit 3 clear)
	[TestCase ("ldd r16, Y+0x33", 0xA90B)]
	[TestCase ("ldd r16, Y+51", 0xA90B)]
	[TestCase ("ldd r16, Y+0b110011", 0xA90B)]
	[TestCase ("std Y+0x33, r16", 0xAB0B)]
	[TestCase ("ldd r16, Z+63", 0xAD07)]
	[TestCase ("std Z+0x3F, r16", 0xAF07)]
	[TestCase (".equ OFF = 33\nldd r16, Y+OFF", 0xA109)]
	[Description ("A displacement takes hexadecimal, binary, decimal and symbols, as the other operands do")]
	public void DisplacementTakesTheNumberSyntax (string source, int expected)
	{
		Assert.That (Word (source), Is.EqualTo (expected));
	}

	[TestCase ("ldd r16, Y+64")]
	[TestCase ("std Z+0x40, r16")]
	[Description ("The displacement has six bits: 64 is an error, not a wrapped 0")]
	public void DisplacementPastSixBitsIsAnError (string source)
	{
		Assert.That (Error (source), Does.StartWith ("Line 1:"));
	}

	[Test (Description = "MOVW takes even register pairs: an odd register is an error, not the pair below it")]
	public void MovwOddRegisterIsAnError ()
	{
		Assert.Multiple (() => {
			Assert.That (Word ("movw r2, r30"), Is.EqualTo (0x011F));
			Assert.That (Error ("movw r3, r30"), Does.StartWith ("Line 1:"));
			Assert.That (Error ("movw r2, r31"), Does.StartWith ("Line 1:"));
		});
	}

	// FMUL Rd, Rr: 0000 0011 0ddd 1rrr, Rd and Rr in r16 to r23
	[Test (Description = "FMUL takes r16 to r23 and encodes them in three bits each")]
	public void FmulRangeAndEncoding ()
	{
		Assert.Multiple (() => {
			Assert.That (Word ("fmul r16, r17"), Is.EqualTo (0x0309));
			Assert.That (Word ("fmul r23, r23"), Is.EqualTo (0x037F));
			Assert.That (Error ("fmul r24, r17"), Does.StartWith ("Line 1:"));
			Assert.That (Error ("fmul r16, r15"), Does.StartWith ("Line 1:"));
		});
	}

	[TestCase ("sbi 32, 0")]
	[TestCase ("sbi 0, 8")]
	[TestCase ("cbi 0x20, 1")]
	[TestCase ("in r0, 64")]
	[TestCase ("out 0x40, r0")]
	[TestCase ("adiw r24, 64")]
	[TestCase ("ldi r15, 1")]
	[TestCase ("ldi r16, 256")]
	[TestCase ("bld r0, 8")]
	[TestCase ("sbrc r0, 8")]
	[TestCase ("brne .+128")]
	[TestCase ("rjmp .+4096")]
	[TestCase ("mov r32, r0")]
	[Description ("Every other operand outside its encoding's range is an error with the line number")]
	public void OperandOutOfRangeIsAnError (string source)
	{
		Assert.That (Error (source), Does.StartWith ("Line 1:"));
	}
}
