using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega2560 (2549Q-AVR-02/2014) chapter 29: the SPM window of four cycles and the (E)LPM window of three after an
/// SPMCSR write, by firmware running in the boot section (BOOTSZ 00, word 0x1F000). SPMCSR is at I/O 0x37, so OUT
/// reaches it; STS (data 0x57) writes in its second cycle. With the write in cycle C, the SPM or LPM of the
/// test starts in cycle C + 1 + n, n being the number of NOPs between them, and a read by IN is in its cycle, one by
/// LDS in its second. The project reads "within four clock cycles" as up to the fourth cycle after the write
/// (docs/compat/index.md), and "within three" the same way.
/// </summary>
[TestFixture]
public class Audit5M2560C_SpmWindowsByInstructionTests
{
	private const ushort Break = 0x9598;

	private AvrCpu _cpu = null!;
	private SelfProgrammingPeripheral _spm = null!;

	private void Run (string source)
	{
		_cpu = new AvrCpu (new ushort[0x20000], 8192);
		_spm = new SelfProgrammingPeripheral (_cpu, SelfProgrammingPeripheral.Atmega2560Config);
		Assert.That (_spm.BootStart, Is.EqualTo (0x1F000u), "precondition: BOOTSZ 00");
		new AsmProgram (source).Compile ().Program.CopyTo (_cpu.ProgBytes[((int)_spm.BootStart * 2)..]);
		_cpu.Pc = _spm.BootStart;
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 1_000_000; i++) {
			if (_cpu.ProgramMemory[_cpu.Pc] == Break) return;
			decoder.Decode (_cpu);
			_cpu.Tick ();
		}
		Assert.Fail ($"no BREAK reached, PC 0x{_cpu.Pc:X}");
	}

	private byte R (int register) => _cpu.Mmio.Data[register];

	private static string Write (bool sts, int value) => $"ldi r16, 0x{value:X2}\n" + (sts ? "sts 0x57, r16" : "out 0x37, r16");

	private static string Nops (int n) => string.Concat (Enumerable.Repeat ("nop\n", n));

	[TestCase (false, 0x03, 2, true, TestName = "PGERS by OUT, SPM in the third cycle after: erases")]
	[TestCase (false, 0x03, 3, true, TestName = "PGERS by OUT, SPM in the fourth cycle after: erases")]
	[TestCase (false, 0x03, 4, false, TestName = "PGERS by OUT, SPM in the fifth cycle after: no effect")]
	[TestCase (true, 0x03, 2, true, TestName = "PGERS by STS, SPM in the third cycle after: erases")]
	[TestCase (true, 0x03, 3, true, TestName = "PGERS by STS, SPM in the fourth cycle after: erases")]
	[TestCase (true, 0x03, 4, false, TestName = "PGERS by STS, SPM in the fifth cycle after: no effect")]
	[TestCase (false, 0x05, 3, true, TestName = "PGWRT by OUT, SPM in the fourth cycle after: writes")]
	[TestCase (false, 0x05, 4, false, TestName = "PGWRT by OUT, SPM in the fifth cycle after: no effect")]
	[TestCase (true, 0x05, 3, true, TestName = "PGWRT by STS, SPM in the fourth cycle after: writes")]
	[TestCase (true, 0x05, 4, false, TestName = "PGWRT by STS, SPM in the fifth cycle after: no effect")]
	[Description ("29.6.1 and 29.6.3: \"write \"X0000011\" (\"X0000101\") to SPMCSR and execute SPM within four clock cycles after writing " +
		"SPMCSR\"; 29.7.1 PGERS and PGWRT: \"the next SPM instruction within four clock cycles executes Page Erase\" (\"Page Write\"). An RWW " +
		"page: SPMCSR reads RWWSB with the command bits while the operation runs")]
	public void PageOperationWindow (bool sts, int command, int nops, bool taken)
	{
		Run ("ldi r30, 0x00\nldi r31, 0x01\n" + Write (sts, command) + "\n" + Nops (nops) + "spm\nin r21, 0x37\nbreak");
		Assert.That (R (21), Is.EqualTo (taken ? 0x40 | command : 0x00));
	}

	[TestCase (false, 0x11, 3, true, TestName = "RWWSRE by OUT, SPM in the fourth cycle after: RWW section re-enabled")]
	[TestCase (false, 0x11, 4, false, TestName = "RWWSRE by OUT, SPM in the fifth cycle after: still blocked")]
	[TestCase (true, 0x11, 3, true, TestName = "RWWSRE by STS, SPM in the fourth cycle after: RWW section re-enabled")]
	[TestCase (true, 0x11, 4, false, TestName = "RWWSRE by STS, SPM in the fifth cycle after: still blocked")]
	[TestCase (false, 0x01, 3, true, TestName = "Page load by OUT, SPM in the fourth cycle after: RWWSB cleared")]
	[TestCase (false, 0x01, 4, false, TestName = "Page load by OUT, SPM in the fifth cycle after: RWWSB stays")]
	[TestCase (true, 0x01, 3, true, TestName = "Page load by STS, SPM in the fourth cycle after: RWWSB cleared")]
	[TestCase (true, 0x01, 4, false, TestName = "Page load by STS, SPM in the fifth cycle after: RWWSB stays")]
	[Description ("29.7.1 RWWSRE: \"if the RWWSRE bit is written to one at the same time as SPMEN, the next SPM instruction within four clock " +
		"cycles re-enables the RWW section\"; 29.6.2: \"write \"00000001\" to SPMCSR and execute SPM within four clock cycles\"; RWWSB: \"the " +
		"RWWSB bit will automatically be cleared if a page load operation is initiated\". After an RWW page erase has completed")]
	public void RwwsreAndPageLoadWindow (bool sts, int command, int nops, bool taken)
	{
		Run (@"ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			out 0x37, r16
			spm
		wait:
			in r17, 0x37
			sbrc r17, 0
			rjmp wait
		" + Write (sts, command) + "\n" + Nops (nops) + "spm\nnop\nnop\nnop\nnop\nin r21, 0x37\nbreak");
		Assert.That (R (21), Is.EqualTo (taken ? 0x00 : 0x40));
	}

	[TestCase (false, 3, true, TestName = "BLBSET by OUT, SPM in the fourth cycle after: LB1 programmed")]
	[TestCase (false, 4, false, TestName = "BLBSET by OUT, SPM in the fifth cycle after: lock bits unchanged")]
	[TestCase (true, 3, true, TestName = "BLBSET by STS, SPM in the fourth cycle after: LB1 programmed")]
	[TestCase (true, 4, false, TestName = "BLBSET by STS, SPM in the fifth cycle after: lock bits unchanged")]
	[Description ("29.6.7: \"If bits 5:0 in R0 are cleared (zero), the corresponding Lock bit will be programmed if an SPM instruction is " +
		"executed within four cycles after BLBSET and SPMEN are set in SPMCSR\"")]
	public void LockBitWriteWindow (bool sts, int nops, bool taken)
	{
		Run ("ldi r16, 0xFE\nmov r0, r16\n" + Write (sts, 0x09) + "\n" + Nops (nops) + @"spm
		wait:
			in r17, 0x37
			sbrc r17, 0
			rjmp wait
			break");
		Assert.That (_spm.LockBits, Is.EqualTo (taken ? 0xFE : 0xFF));
	}

	[TestCase (false, false, 2, 0x01, TestName = "SPMEN by OUT, read by IN in the third cycle after: one")]
	[TestCase (false, false, 3, 0x01, TestName = "SPMEN by OUT, read by IN in the fourth cycle after: one")]
	[TestCase (false, false, 4, 0x00, TestName = "SPMEN by OUT, read by IN in the fifth cycle after: cleared")]
	[TestCase (true, false, 3, 0x01, TestName = "SPMEN by STS, read by IN in the fourth cycle after: one")]
	[TestCase (true, false, 4, 0x00, TestName = "SPMEN by STS, read by IN in the fifth cycle after: cleared")]
	[TestCase (false, true, 2, 0x01, TestName = "SPMEN by OUT, read by LDS in the fourth cycle after: one")]
	[TestCase (false, true, 3, 0x00, TestName = "SPMEN by OUT, read by LDS in the fifth cycle after: cleared")]
	[TestCase (true, true, 2, 0x01, TestName = "SPMEN by STS, read by LDS in the fourth cycle after: one")]
	[TestCase (true, true, 3, 0x00, TestName = "SPMEN by STS, read by LDS in the fifth cycle after: cleared")]
	[Description ("29.7.1 SPMEN: \"This bit enables the SPM instruction for the next four clock cycles ... The SPMEN bit will auto-clear upon " +
		"completion of an SPM instruction, or if no SPM instruction is executed within four clock cycles\"")]
	public void SpmenReadBack (bool sts, bool lds, int nops, int expected)
	{
		Run (Write (sts, 0x01) + "\n" + Nops (nops) + (lds ? "lds r20, 0x57" : "in r20, 0x37") + "\nbreak");
		Assert.That (R (20), Is.EqualTo (expected));
	}

	[TestCase (false, 0x21, 0, 1, 0x1E, TestName = "SIGRD by OUT, LPM in the second cycle after: signature byte 1")]
	[TestCase (false, 0x21, 0, 2, 0x1E, TestName = "SIGRD by OUT, LPM in the third cycle after: signature byte 1")]
	[TestCase (false, 0x21, 0, 3, 0x00, TestName = "SIGRD by OUT, LPM in the fourth cycle after: the flash")]
	[TestCase (true, 0x21, 0, 2, 0x1E, TestName = "SIGRD by STS, LPM in the third cycle after: signature byte 1")]
	[TestCase (true, 0x21, 0, 3, 0x00, TestName = "SIGRD by STS, LPM in the fourth cycle after: the flash")]
	[TestCase (false, 0x09, 1, 2, 0xFF, TestName = "BLBSET by OUT, LPM in the third cycle after: the lock bits")]
	[TestCase (false, 0x09, 1, 3, 0x00, TestName = "BLBSET by OUT, LPM in the fourth cycle after: the flash")]
	[TestCase (true, 0x09, 1, 2, 0xFF, TestName = "BLBSET by STS, LPM in the third cycle after: the lock bits")]
	[TestCase (true, 0x09, 1, 3, 0x00, TestName = "BLBSET by STS, LPM in the fourth cycle after: the flash")]
	[Description ("29.6.10: \"When an LPM instruction is executed within three CPU cycles after the SIGRD and SPMEN bits are set in SPMCSR, " +
		"the signature byte value will be loaded\"; 29.6.9: \"When an (E)LPM instruction is executed within three CPU cycles after the " +
		"BLBSET and SPMEN bits are set in SPMCSR, the value of the Lock bits will be loaded\". Flash bytes 0 and 1 are 0x00 here")]
	public void LpmWindow (bool sts, int command, int z, int nops, int expected)
	{
		Run ($"ldi r30, {z}\nldi r31, 0\n" + Write (sts, command) + "\n" + Nops (nops) + "lpm r20, Z\nbreak");
		Assert.That (R (20), Is.EqualTo (expected));
	}

	[TestCase (false, 2, 0x21, TestName = "SIGRD by OUT, read by IN in the third cycle after: set")]
	[TestCase (false, 3, 0x00, TestName = "SIGRD by OUT, read by IN in the fourth cycle after: cleared")]
	[TestCase (true, 1, 0x21, TestName = "SIGRD by STS, read by LDS in the third cycle after: set")]
	[TestCase (true, 2, 0x00, TestName = "SIGRD by STS, read by LDS in the fourth cycle after: cleared")]
	[Description ("29.6.10: \"The SIGRD and SPMEN bits will auto-clear upon completion of reading the Signature Row Lock bits or if no LPM " +
		"instruction is executed within three CPU cycles\"")]
	public void SigrdReadBack (bool sts, int nops, int expected)
	{
		Run (Write (sts, 0x21) + "\n" + Nops (nops) + (sts ? "lds r20, 0x57" : "in r20, 0x37") + "\nbreak");
		Assert.That (R (20), Is.EqualTo (expected));
	}

	[TestCase (2, true, TestName = "Another combination one cycle after PGERS, SPM in the fourth cycle after PGERS: erases")]
	[TestCase (3, false, TestName = "Another combination one cycle after PGERS, SPM in the fifth cycle after PGERS: no effect")]
	[Description ("29.7.1: \"Writing any other combination than \"10001\", \"01001\", \"00101\", \"00011\" or \"00001\" in the lower five bits will " +
		"have no effect\": a write of 00111 in the cycle after PGERS | SPMEN neither disarms the erase nor restarts its four cycles")]
	public void OtherCombinationKeepsTheWindowOfTheArmedCommand (int nops, bool taken)
	{
		Run ("ldi r30, 0x00\nldi r31, 0x01\nldi r16, 0x03\nldi r17, 0x07\nout 0x37, r16\nout 0x37, r17\n" + Nops (nops) + "spm\nin r21, 0x37\nbreak");
		Assert.That (R (21), Is.EqualTo (taken ? 0x43 : 0x00));
	}
}
