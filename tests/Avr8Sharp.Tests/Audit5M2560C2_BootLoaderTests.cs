using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega2560 (2549Q-AVR-02/2014) chapter 29, Boot Loader Support: the statements whose ledger citations did not pin
/// them on this chip, by firmware. The boot section starts at word 0x1F000 (BOOTSZ 00); SPMCSR is I/O 0x37.
/// </summary>
[TestFixture]
public class Audit5M2560C2_BootLoaderTests
{
	private const ushort Break = 0x9598;

	private AvrCpu _cpu = null!;
	private SelfProgrammingPeripheral _spm = null!;

	private void Build (byte lockBits = 0xFF)
	{
		_cpu = new AvrCpu (new ushort[0x20000], 8192);
		_spm = new SelfProgrammingPeripheral (_cpu, SelfProgrammingPeripheral.Atmega2560Config) { LockBits = lockBits };
		Assert.That (_spm.BootStart, Is.EqualTo (0x1F000u), "precondition: BOOTSZ 00");
	}

	private void Load (uint word, string source, bool start = true)
	{
		new AsmProgram (source).Compile ().Program.CopyTo (_cpu.ProgBytes[((int)word * 2)..]);
		if (start) _cpu.Pc = word;
	}

	private void Run (int maxInstructions = 3_000_000)
	{
		var decoder = new NativeLutDecoder ();
		_cpu.SleepLimit = ulong.MaxValue;
		for (var i = 0; i < maxInstructions; i++) {
			if (_cpu.ProgramMemory[_cpu.Pc] == Break) return;
			decoder.Decode (_cpu);
			_cpu.Tick ();
		}
		Assert.Fail ($"no BREAK reached, PC 0x{_cpu.Pc:X}");
	}

	private byte R (int register) => _cpu.Mmio.Data[register];

	private void Fill (int word, int count, ushort value)
	{
		for (var i = 0; i < count; i++) _cpu.SetProgramWord (word + i, value);
	}

	// RAMPZ:Z = byteAddress, then SPMCSR = command by OUT, SPM, and a wait for SPMEN to clear
	private static string Spm (int byteAddress, int command, string label) => $@"
		ldi r16, 0x{byteAddress >> 16:X2}
		out 0x3b, r16
		ldi r30, 0x{byteAddress & 0xff:X2}
		ldi r31, 0x{byteAddress >> 8 & 0xff:X2}
		ldi r16, 0x{command:X2}
		out 0x37, r16
		spm
	{label}:
		in r17, 0x37
		sbrc r17, 0
		rjmp {label}
	";

	// Re-enables the RWW section, which reads 0xFFFF while RWWSB is set
	private const string Rwwsre = "ldi r16, 0x11\nout 0x37, r16\nspm\n";

	[Test (Description = "29 intro: \"the Boot Loader can ... write into the entire Flash, including the Boot Loader memory\": a boot routine " +
		"erases, fills and writes the last page of the boot section")]
	public void BootLoaderRewritesItsOwnSection ()
	{
		Build ();
		Fill (0x1FF80, 128, 0x1234);
		Load (0x1F000, Spm (0x3FF00, 0x03, "e") + @"
			clr r30
			ldi r18, 128
			ldi r16, 0x01
		fill:
			mov r0, r18
			mov r1, r18
			out 0x37, r16
			spm
			adiw r30, 2
			dec r18
			brne fill
		" + Spm (0x3FF00, 0x05, "w") + "break");
		Run ();
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0x1FF80], Is.EqualTo (0x8080), "word 0");
			Assert.That (_cpu.ProgramMemory[0x1FFFF], Is.EqualTo (0x0101), "word 127");
		});
	}

	[TestCase (0xF3, 0x00100, false, TestName = "BLB0 mode 3: SPM does not erase an application page")]
	[TestCase (0xF3, 0x3FF00, true, TestName = "BLB0 mode 3: SPM still erases a boot page")]
	[TestCase (0xCF, 0x3FF00, false, TestName = "BLB1 mode 3: SPM does not erase a boot page")]
	[TestCase (0xCF, 0x00100, true, TestName = "BLB1 mode 3: SPM still erases an application page")]
	[Description ("Table 29-2 BLB0 mode 3 (BLB02 and BLB01 programmed): \"SPM is not allowed to write to the Application section\"; Table 29-3 " +
		"BLB1 mode 3: \"SPM is not allowed to write to the Boot Loader section\"")]
	public void ModeThreeRefusesSpm (int lockBits, int page, bool erased)
	{
		Build ((byte)lockBits);
		Fill (page / 2, 128, 0x1234);
		Load (0x1F000, Spm (page, 0x03, "e") + Rwwsre + "break");
		Run ();
		Assert.That (_cpu.ProgramMemory[page / 2], Is.EqualTo (erased ? 0xFFFF : 0x1234));
	}

	[TestCase (0xF3, 0x1F000u, 0x00800, 0xFF, TestName = "BLB0 mode 3: ELPM from the boot section does not read the application")]
	[TestCase (0xF3, 0x1F000u, 0x3E020, 0x5A, TestName = "BLB0 mode 3: ELPM from the boot section reads itself")]
	[TestCase (0xDF, 0x00100u, 0x3E020, 0xFF, TestName = "BLB1 mode 4: ELPM from the application does not read the boot section")]
	[TestCase (0xDF, 0x1F000u, 0x3E020, 0x5A, TestName = "BLB1 mode 4: ELPM from the boot section reads itself")]
	[Description ("Table 29-2 BLB0 mode 3: \"(E)LPM executing from the Boot Loader section is not allowed to read from the Application " +
		"section\"; Table 29-3 BLB1 mode 4: \"(E)LPM executing from the Application section is not allowed to read from the Boot Loader section\"")]
	public void LpmRefusedInTheOtherModes (int lockBits, uint from, int target, int expected)
	{
		Build ((byte)lockBits);
		_cpu.SetProgramByte (target, 0x5A);
		Load (from, $@"
			ldi r16, 0x{target >> 16:X2}
			out 0x3b, r16
			ldi r30, 0x{target & 0xff:X2}
			ldi r31, 0x{target >> 8 & 0xff:X2}
			elpm r22, Z
			break
		");
		Run ();
		Assert.That (R (22), Is.EqualTo (expected));
	}

	[TestCase (0xCF, false, 0x1F000u, false, TestName = "BLB1 mode 3, vectors in the application: no interrupt in the boot section")]
	[TestCase (0xDF, false, 0x1F000u, false, TestName = "BLB1 mode 4, vectors in the application: no interrupt in the boot section")]
	[TestCase (0xCF, false, 0x01000u, true, TestName = "BLB1 mode 3, vectors in the application: interrupt in the application")]
	[TestCase (0xEF, false, 0x1F000u, true, TestName = "BLB1 mode 2, vectors in the application: interrupt in the boot section")]
	[TestCase (0xF3, true, 0x01000u, false, TestName = "BLB0 mode 3, vectors in the boot section: no interrupt in the application")]
	[TestCase (0xF7, true, 0x01000u, false, TestName = "BLB0 mode 4, vectors in the boot section: no interrupt in the application")]
	[TestCase (0xF3, true, 0x1F100u, true, TestName = "BLB0 mode 3, vectors in the boot section: interrupt in the boot section")]
	[TestCase (0xFB, true, 0x01000u, true, TestName = "BLB0 mode 2, vectors in the boot section: interrupt in the application")]
	[Description ("Table 29-2, BLB0 modes 3 and 4: \"If Interrupt Vectors are placed in the Boot Loader section, interrupts are disabled while " +
		"executing from the Application section\"; Table 29-3, BLB1 modes 3 and 4: \"If Interrupt Vectors are placed in the Application section, " +
		"interrupts are disabled while executing from the Boot Loader section\". The SPM ready interrupt (vector 0x0050) is pending from the OUT " +
		"that sets SPMIE; IVSEL by the timed IVCE sequence")]
	public void LockedInterruptsByFirmware (int lockBits, bool ivsel, uint code, bool taken)
	{
		Build ((byte)lockBits);
		Load ((ivsel ? 0x1F000u : 0u) + 0x50, "ldi r20, 0xAA\nbreak", start: false);
		Load (code, @"
			ldi r16, 0x10
			out 0x3e, r16
			ldi r16, 0x00
			out 0x3d, r16
		" + (ivsel ? "ldi r16, 0x01\nldi r17, 0x02\nout 0x35, r16\nout 0x35, r17\n" : "") + @"
			sei
			ldi r16, 0x80
			out 0x37, r16
			nop
			nop
			nop
			nop
			nop
			nop
			ldi r20, 0x55
			break
		");
		Run (1000);
		Assert.That (R (20), Is.EqualTo (taken ? 0xAA : 0x55));
	}

	[TestCase (0xD9, 0x00000u, TestName = "BOOTRST unprogrammed: reset at 0x0000")]
	[TestCase (0xD8, 0x1F000u, TestName = "BOOTRST programmed: reset at the boot section")]
	[Description ("Table 29-4: BOOTRST \"1 Reset Vector = Application Reset (address 0x0000)\", \"0 Reset Vector = Boot Loader Reset\"")]
	public void BootrstSelectsTheResetVector (int highFuse, uint pc)
	{
		Build ();
		_spm.HighFuse = (byte)highFuse;
		_cpu.Pc = 0x123;
		_cpu.Reset ();
		Assert.That (_cpu.Pc, Is.EqualTo (pc));
	}

	[Test (Description = "29.6.1: \"Fill the Z-pointer with the page address ... R1 and R0 are ignored\", \"Other bits in the Z-pointer will be " +
		"ignored during this operation\": Z = 0x01FF (PCWORD and Z0 all ones), R1:R0 = 0x3412, the page at word 0x80 is erased and no other")]
	public void PageEraseIgnoresR1R0AndTheLowZBits ()
	{
		Build ();
		Fill (0x80, 256, 0x1234);
		Load (0x1F000, "ldi r16, 0x12\nmov r0, r16\nldi r16, 0x34\nmov r1, r16\n" + Spm (0x01FF, 0x03, "e") + Rwwsre + "break");
		Run ();
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xFFFF));
			Assert.That (_cpu.ProgramMemory[0xFF], Is.EqualTo (0xFFFF));
			Assert.That (_cpu.ProgramMemory[0x100], Is.EqualTo (0x1234), "the next page");
		});
	}

	[TestCase (0x3DF00, false, TestName = "Page write of an RWW page: the CPU runs on, SPMCSR reads RWWSB, PGWRT, SPMEN")]
	[TestCase (0x3FF00, true, TestName = "Page write of an NRWW page: the CPU is halted for the write")]
	[Description ("29.6.3: \"If the PCPAGE addresses the RWW section, the NRWW section can be read during the Page Write\", \"If the PCPAGE " +
		"points to the NRWW section, the CPU is halted during the operation\"; 29.7.1 PGWRT: \"The CPU is halted during the entire Page Write " +
		"operation if the NRWW section is addressed\"")]
	public void PageWriteHaltsForTheNrwwSection (int page, bool halted)
	{
		Build ();
		Load (0x1F000, $@"
			ldi r16, 0x{page >> 16:X2}
			out 0x3b, r16
			ldi r30, 0x{page & 0xff:X2}
			ldi r31, 0x{page >> 8 & 0xff:X2}
			ldi r16, 0x05
			out 0x37, r16
			spm
			in r21, 0x37
			break
		");
		Run ();
		Assert.Multiple (() => {
			Assert.That (R (21), Is.EqualTo (halted ? 0x00 : 0x45));
			Assert.That (_cpu.Cycles >= 59_200, Is.EqualTo (halted), "the write's 3.7 ms passed before the IN");
		});
	}

	[Test (Description = "29.7.1 SPMIE: \"When the SPMIE bit is written to one, and the I-bit in the Status Register is set (one), the SPM ready " +
		"interrupt will be enabled. The SPM ready Interrupt will be executed as long as the SPMEN bit in the SPMCSR Register is cleared\"; " +
		"29.6.4 \"the SPM interrupt will generate a constant interrupt when the SPMEN bit in SPMCSR is cleared\". SPMIE | SPMEN by OUT: the " +
		"vector 0x0050 runs once SPMEN has cleared, and again after each RETI")]
	public void SpmReadyInterruptIsALevelByFirmware ()
	{
		Build ();
		Load (0x50, @"
			in r23, 0x3f
			cpi r20, 0
			brne counted
			in r22, 0x37
		counted:
			inc r20
			out 0x3f, r23
			reti
		", start: false);
		Load (0x1F000, @"
			ldi r16, 0x10
			out 0x3e, r16
			ldi r16, 0x00
			out 0x3d, r16
			clr r20
			sei
			ldi r16, 0x81
			out 0x37, r16
		loop:
			cpi r20, 3
			brlo loop
			break
		");
		Run (1000);
		Assert.Multiple (() => {
			Assert.That (R (20), Is.GreaterThanOrEqualTo (3), "served again and again (one main instruction after each RETI)");
			Assert.That (R (22), Is.EqualTo (0x80), "first served with SPMEN clear");
		});
	}

	[TestCase (false, TestName = "BLBSET by OUT: LPM at once, then SPM in the fourth cycle after the write: no lock bit programmed")]
	[TestCase (true, TestName = "BLBSET by STS: LPM at once, then SPM in the fourth cycle after the write: no lock bit programmed")]
	[Description ("29.6.9: \"The BLBSET and SPMEN bits will auto-clear upon completion of reading the Lock bits\": the LPM in the three cycles " +
		"after the write reads the lock bits and takes the command, so an SPM in the fourth cycle, which would set lock bits from R0 had the bits " +
		"stood (LockBitWriteWindow), does nothing")]
	public void LockBitReadEndsTheCommand (bool sts)
	{
		Build ();
		Load (0x1F000, "ldi r16, 0xFE\nmov r0, r16\nldi r30, 1\nclr r31\nldi r16, 0x09\n" + (sts ? "sts 0x57, r16" : "out 0x37, r16") +
			"\nlpm r20, Z\nspm\nin r21, 0x37\nbreak");
		Run ();
		Assert.Multiple (() => {
			Assert.That (R (20), Is.EqualTo (0xFF), "the LPM read the lock bits");
			Assert.That (R (21), Is.Zero);
			Assert.That (_spm.LockBits, Is.EqualTo (0xFF));
		});
	}

	[TestCase (0, TestName = "SIGRD | SPMEN, SPM in the first cycle after: no word loaded")]
	[TestCase (3, TestName = "SIGRD | SPMEN, SPM in the fourth cycle after: no word loaded")]
	[Description ("29.7.1 SIGRD: \"An SPM instruction within four cycles after SIGRD and SPMEN are set will have no effect\"")]
	public void SpmAfterSigrdDoesNothingInTheFourCycles (int nops)
	{
		Build ();
		Load (0x1F000, Spm (0x0100, 0x03, "e") + "clr r30\nclr r31\nclr r0\nclr r1\nldi r16, 0x21\nout 0x37, r16\n" +
			string.Concat (Enumerable.Repeat ("nop\n", nops)) + "spm\n" + Spm (0x0100, 0x05, "w") + Rwwsre + "break");
		Run ();
		Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xFFFF), "no word loaded");
	}

	[Test (Description = "29.7.1 BLBSET: \"the next SPM instruction within four clock cycles sets Boot Lock bits and general Lock bits, according " +
		"to the data in R0. The data in R1 and the address in the Z-pointer are ignored\": R1 = 0xC3, Z = 0xFFFF, R0 = 0xFE programs LB1 only")]
	public void LockBitWriteIgnoresR1AndZ ()
	{
		Build ();
		Load (0x1F000, "ldi r16, 0xFE\nmov r0, r16\nldi r16, 0xC3\nmov r1, r16\n" + Spm (0xFFFF, 0x09, "w") + "break");
		Run ();
		Assert.That (_spm.LockBits, Is.EqualTo (0xFE));
	}

	[TestCase (0x03, TestName = "Page erase takes 3.7 ms to 4.5 ms")]
	[TestCase (0x05, TestName = "Page write takes 3.7 ms to 4.5 ms")]
	[TestCase (0x09, TestName = "Lock bit write takes 3.7 ms to 4.5 ms")]
	[Description ("Table 29-6: \"Flash write (Page Erase, Page Write, and write Lock bits by SPM) Min Programming Time 3.7ms, Max 4.5ms\", at " +
		"16 MHz 59,200 to 72,000 cycles from the SPM to SPMEN read cleared")]
	public void ProgrammingTimeOfEachOperation (int command)
	{
		Build ();
		Load (0x1F000, "ser r16\nmov r0, r16\n" + Spm (0x0100, command, "w") + "break");
		Run ();
		Assert.That (_cpu.Cycles, Is.InRange (59_200UL, 72_000UL));
	}
}
