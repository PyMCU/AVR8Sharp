using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P (DS40002061B) chapter 27 against the model of time: the SPMCSR command bits, the SPM window and the LPM
/// window, each counted from the cycle in which the instruction writes SPMCSR, written by OUT and by STS (whose write
/// is in its second cycle), read by IN and by LDS (whose read is in its second cycle). In every program below the
/// write to SPMCSR is made in cycle C and the next instruction starts in cycle C + 1.
/// </summary>
[TestFixture]
public class Mega328Audit5BootSpmcsrWindowTests
{
	private const ushort Break = 0x9598;
	private AvrCpu _cpu = null!;
	private SelfProgrammingPeripheral _spm = null!;

	[SetUp]
	public void Build ()
	{
		_cpu = new AvrCpu (new ushort[0x4000], 2048);
		_spm = new SelfProgrammingPeripheral (_cpu, SelfProgrammingPeripheral.Atmega328PConfig);
		for (var i = 0; i < 0x3f00; i++) _cpu.ProgramMemory[i] = 0xffff;
	}

	private void Run (string source)
	{
		new AsmProgram (source).Compile ().Program.CopyTo (_cpu.ProgBytes[0x7e00..]);
		_cpu.Pc = 0x3f00;
		_cpu.SleepLimit = ulong.MaxValue;
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 2_000_000; i++) {
			if (_cpu.ProgramMemory[_cpu.Pc] == Break) return;
			decoder.Decode (_cpu);
			_cpu.Tick ();
		}
		Assert.Fail ("no BREAK");
	}

	private static string Nops (int n) => string.Concat (Enumerable.Repeat ("\n\t\t\tnop", n));

	// The write of r16 to SPMCSR, made in its last cycle
	private static string Write (bool sts) => sts ? "sts 0x57, r16" : "out 0x37, r16";

	// A read of SPMCSR into r20 made in cycle C + k, the write being in cycle C
	private static string ReadAt (int k, bool lds) => lds ? Nops (k - 2) + "\n\t\t\tlds r20, 0x57" : Nops (k - 1) + "\n\t\t\tin r20, 0x37";

	// Re-enables the RWW section, whose words read 0xFFFF while it is blocked
	private const string Reenable = @"
			ldi r16, 0x11
			out 0x37, r16
			spm";

	private const string WaitSpmen = @"
		wait:
			in r17, 0x37
			sbrc r17, 0
			rjmp wait";

	public static IEnumerable<TestCaseData> CommandBits ()
	{
		// The last cycle in which the bits read one: the fourth after the write, the third for SIGRD
		foreach (var (command, last, name) in new[] {
			(0x01, 4, "SPMEN"), (0x03, 4, "PGERS"), (0x05, 4, "PGWRT"), (0x09, 4, "BLBSET"), (0x11, 4, "RWWSRE"), (0x21, 3, "SIGRD") })
		foreach (var sts in new[] { false, true })
		foreach (var lds in new[] { false, true })
		for (var k = last; k <= last + 2; k++)
			yield return new TestCaseData (command, sts, lds, k, k <= last ? command : 0)
				.SetName ($"{name}, written by {(sts ? "STS" : "OUT")}, read by {(lds ? "LDS" : "IN")} in cycle C+{k}: 0x{(k <= last ? command : 0):X2}");
	}

	[TestCaseSource (nameof (CommandBits))]
	[Description ("27.9.1 SPMEN: \"This bit enables the SPM instruction for the next four clock cycles\" and \"will auto-clear upon completion of an SPM instruction, or if no SPM instruction is executed within four clock cycles\"; PGERS, PGWRT, BLBSET: \"will auto-clear ... if no SPM instruction is executed within four clock cycles\"; 27.8.10: \"The SIGRD and SPMEN bits will auto-clear ... if no LPM instruction is executed within three CPU cycles\". Written in cycle C, the bits read one through cycle C + 4 (C + 3 for SIGRD) and zero from the next")]
	public void The_Command_Bits_Stand_For_Their_Window (int command, bool sts, bool lds, int k, int expected)
	{
		Run ($@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x{command:X2}
			{Write (sts)}{ReadAt (k, lds)}
			break");
		Assert.That (_cpu.Mmio.Data[20], Is.EqualTo (expected));
	}

	public static IEnumerable<TestCaseData> SpmWindow ()
	{
		foreach (var (command, name) in new[] { (0x01, "page load"), (0x03, "page erase"), (0x05, "page write"), (0x09, "lock bit write"), (0x11, "RWW re-enable") })
		foreach (var sts in new[] { false, true })
		foreach (var k in new[] { 1, 4, 5 })
			yield return new TestCaseData (command, sts, k, k <= 4)
				.SetName ($"{name}, written by {(sts ? "STS" : "OUT")}, SPM in cycle C+{k}: {(k <= 4 ? "taken" : "not taken")}");
	}

	[TestCaseSource (nameof (SpmWindow))]
	[Description ("27.8.1, 27.8.2, 27.8.3, 27.8.7: write the command to SPMCSR \"and execute SPM within four clock cycles after writing SPMCSR\"; 27.9.1 RWWSRE: \"the next SPM instruction within four clock cycles re-enables the RWW section\". An SPM starting in cycle C + 4 after the write in cycle C takes the command, one in C + 5 does not")]
	public void The_Spm_Window_Ends_With_The_Fourth_Cycle (int command, bool sts, int k, bool taken)
	{
		for (var i = 0; i < 64; i++) _cpu.ProgramMemory[0x80 + i] = 0x1234;
		var spm = $@"
			ldi r16, 0x{command:X2}
			{Write (sts)}{Nops (k - 1)}
			spm{WaitSpmen}";
		switch (command) {
		case 0x01:
			// Load word 0 with 0x0000 in the window, erase and write the page: 0x0000 if loaded, else the erased 0xFFFF
			Run ($@"
			ldi r30, 0x00
			ldi r31, 0x01
			clr r0
			clr r1{spm}
			ldi r16, 0x03
			out 0x37, r16
			spm
		w1:	in r17, 0x37
			sbrc r17, 0
			rjmp w1
			ldi r16, 0x05
			out 0x37, r16
			spm
		w2:	in r17, 0x37
			sbrc r17, 0
			rjmp w2{Reenable}
			break");
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (taken ? 0x0000 : 0xffff));
			break;
		case 0x03:
			Run ($@"
			ldi r30, 0x00
			ldi r31, 0x01{spm}{Reenable}
			break");
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (taken ? 0xffff : 0x1234));
			break;
		case 0x05:
			// Word 0 of the buffer loaded with 0x0000 first: the write clears the bits of 0x1234
			Run ($@"
			ldi r30, 0x00
			ldi r31, 0x01
			clr r0
			clr r1
			ldi r16, 0x01
			out 0x37, r16
			spm{spm}{Reenable}
			break");
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (taken ? 0x0000 : 0x1234));
			break;
		case 0x09:
			// R0 = 0xFE programs LB1
			Run ($@"
			ldi r16, 0xfe
			mov r0, r16{spm}
			break");
			Assert.That (_spm.LockBits, Is.EqualTo (taken ? 0xfe : 0xff));
			break;
		case 0x11:
			// An RWW erase blocks the section; RWWSB reads zero after the re-enable is taken
			Run ($@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			out 0x37, r16
			spm
		w0:	in r17, 0x37
			sbrc r17, 0
			rjmp w0{spm}
			in r20, 0x37
			break");
			Assert.That (_cpu.Mmio.Data[20] & 0x40, Is.EqualTo (taken ? 0 : 0x40));
			break;
		}
	}

	public static IEnumerable<TestCaseData> LpmWindow ()
	{
		foreach (var (command, z, config, name) in new[] { (0x09, 1, 0xff, "BLBSET, lock bits"), (0x21, 0, 0x1e, "SIGRD, signature byte 1") })
		foreach (var sts in new[] { false, true })
		foreach (var k in new[] { 1, 3, 4 })
			yield return new TestCaseData (command, z, sts, k, k <= 3 ? config : 0x22)
				.SetName ($"{name}, written by {(sts ? "STS" : "OUT")}, LPM in cycle C+{k}: {(k <= 3 ? "configuration byte" : "flash")}");
	}

	[TestCaseSource (nameof (LpmWindow))]
	[Description ("27.8.9: \"When an LPM instruction is executed within three CPU cycles after the BLBSET and SPMEN bits are set in SPMCSR, the value of the Lock bits will be loaded in the destination register\"; 27.8.10: \"When an LPM instruction is executed within three CPU cycles after the SIGRD and SPMEN bits are set in SPMCSR, the signature byte value will be loaded\"; then \"LPM will work as described in the Instruction set Manual\". An LPM starting in cycle C + 3 after the write in cycle C reads the configuration byte, one in C + 4 the flash")]
	public void The_Lpm_Window_Ends_With_The_Third_Cycle (int command, int z, bool sts, int k, int expected)
	{
		_cpu.ProgramMemory[0] = 0x2222;
		Run ($@"
			ldi r30, 0x{z:X2}
			ldi r31, 0x00
			ldi r16, 0x{command:X2}
			{Write (sts)}{Nops (k - 1)}
			lpm r20, Z
			break");
		Assert.That (_cpu.Mmio.Data[20], Is.EqualTo (expected));
	}

	[TestCase (0x00, TestName = "0x00 after PGERS: the erase stays armed")]
	[TestCase (0x80, TestName = "SPMIE alone after PGERS: the erase stays armed")]
	[TestCase (0x07, TestName = "0x07 after PGERS: the erase stays armed")]
	[Description ("27.9.1 SPMEN: \"Writing any other combination than 10001, 01001, 00101, 00011 or 00001 in the lower five bits will have no effect\": after PGERS | SPMEN in cycle C, a write of another combination in C + 1 leaves SPMCSR as it was, an SPM in C + 4 erases and the bits clear after it")]
	public void Another_Combination_Leaves_The_Armed_Command (int other)
	{
		for (var i = 0; i < 64; i++) _cpu.ProgramMemory[0x80 + i] = 0x1234;
		Run ($@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			ldi r18, 0x{other:X2}
			out 0x37, r16
			out 0x37, r18
			in r20, 0x37
			nop
			spm{WaitSpmen}{Reenable}
			break");
		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[20] & 0x1f, Is.EqualTo (0x03), "PGERS and SPMEN still set in C + 2");
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xffff), "the SPM in C + 4 erased the page");
		});
	}

	[TestCase (false, TestName = "Another combination does not extend the window: SPM in C+5 after OUT")]
	[TestCase (true, TestName = "Another combination does not extend the window: SPM in C+5 after STS")]
	[Description ("27.9.1 SPMEN: \"Writing any other combination ... will have no effect\" and PGERS: \"The PGERS bit will auto-clear ... if no SPM instruction is executed within four clock cycles\": a write of 0x00 in C + 1 does not restart the four cycles of the PGERS write in C")]
	public void Another_Combination_Does_Not_Extend_The_Window (bool sts)
	{
		for (var i = 0; i < 64; i++) _cpu.ProgramMemory[0x80 + i] = 0x1234;
		Run ($@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			ldi r18, 0x00
			{Write (sts)}
			out 0x37, r18
			nop
			nop
			nop
			spm{Reenable}
			break");
		Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0x1234));
	}
}
