using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P (DS40002061B) chapter 27, statements the older tests cited by the ledger pinned only in part: the exact
/// LPM and SPM windows, the unused bits of the lock byte written by SPM, the flash read during a lock bit write, every
/// command combination SPMCSR does not list, LPM's byte select, and the interrupts the boot lock bits disable, by
/// firmware.
/// </summary>
[TestFixture]
public class M328SpmWindowsLockByteAndCommandSweepTests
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

	private void Load (int wordAddress, string source) =>
		new AsmProgram (source).Compile ().Program.CopyTo (_cpu.ProgBytes[(wordAddress * 2)..]);

	private void Run (string source, int at = 0x3f00, int max = 2_000_000)
	{
		Load (at, source);
		_cpu.Pc = (uint)at;
		_cpu.SleepLimit = ulong.MaxValue;
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < max; i++) {
			if (_cpu.ProgramMemory[_cpu.Pc] == Break) return;
			decoder.Decode (_cpu);
			_cpu.Tick ();
		}
		Assert.Fail ("no BREAK");
	}

	private static string Nops (int n) => string.Concat (Enumerable.Repeat ("\n\t\tnop", n));

	[TestCase (0x09, 1, 2, 0xff, TestName = "BLBSET: an LPM in the third cycle reads the lock bits")]
	[TestCase (0x09, 1, 3, 0x22, TestName = "BLBSET: an LPM in the fourth cycle reads flash")]
	[TestCase (0x21, 0, 2, 0x1e, TestName = "SIGRD: an LPM in the third cycle reads signature byte 1")]
	[TestCase (0x21, 0, 3, 0x11, TestName = "SIGRD: an LPM in the fourth cycle reads flash")]
	[Description ("27.8.9: \"When an LPM instruction is executed within three CPU cycles after the BLBSET and SPMEN bits are set in SPMCSR, the value of the Lock bits will be loaded\"; 27.8.10: \"When an LPM instruction is executed within three CPU cycles after the SIGRD and SPMEN bits are set in SPMCSR, the signature byte value will be loaded\": the cycles after the OUT that sets them, the LPM starting in the third")]
	public void The_Lpm_Window_Is_Three_Cycles (int command, int z, int nops, int expected)
	{
		_cpu.ProgramMemory[0] = 0x2211;
		Run ($@"
			ldi r30, 0x{z:X2}
			ldi r31, 0x00
			ldi r16, 0x{command:X2}
			out 0x37, r16{Nops (nops)}
			lpm r20, Z
			break");
		Assert.That (_cpu.Mmio.Data[20], Is.EqualTo (expected));
	}

	[TestCase (3, true, TestName = "SPM in the fourth cycle after the OUT erases")]
	[TestCase (4, false, TestName = "SPM in the fifth cycle erases nothing")]
	[Description ("27.8.1: \"Write X0000011 to SPMCSR\" and \"execute SPM within four clock cycles after writing SPMCSR\"; 27.9.1 PGERS: \"the next SPM instruction within four clock cycles executes Page Erase\"")]
	public void The_Spm_Window_Is_Four_Cycles (int nops, bool erased)
	{
		for (var i = 0; i < 64; i++) _cpu.ProgramMemory[0x80 + i] = 0x1234;
		Run ($@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			out 0x37, r16{Nops (nops)}
			spm
		wait:
			in r17, 0x37
			sbrc r17, 0
			rjmp wait
			break");
		Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (erased ? 0xffff : 0x1234));
	}

	[Test (Description = "27.8.7: \"If bits 5...0 in R0 are cleared (zero), the corresponding Lock bit will be programmed\" (bits 7 and 6 of R0 program nothing); Table 28-1: lock byte bits 7 and 6, \"1 (unprogrammed)\"; 27.8.9: \"Fuse and Lock bits that are unprogrammed, will be read as one\": R0 = 0x00 programs the six lock bits and the lock byte reads 0xC0")]
	public void A_Lock_Write_Of_Zero_Leaves_Bits_7_And_6_Unprogrammed ()
	{
		Run (@"
			clr r0
			ldi r16, 0x09
			out 0x37, r16
			spm
		wait:
			in r17, 0x37
			sbrc r17, 0
			rjmp wait
			ldi r30, 0x01
			ldi r31, 0x00
			ldi r16, 0x09
			out 0x37, r16
			lpm r20, Z
			break");
		Assert.That (_cpu.Mmio.Data[20], Is.EqualTo (0xc0));
	}

	[Test (Description = "27.8.7: \"When programming the Lock bits the entire Flash can be read during the operation\": an LPM of the RWW section and of the boot section while BLBSET and SPMEN are still set read the flash")]
	public void The_Flash_Reads_During_A_Lock_Bit_Write ()
	{
		_cpu.ProgramMemory[0x100] = 0x5a5a;
		Run (@"
			ldi r16, 0xff
			mov r0, r16
			ldi r16, 0x09
			out 0x37, r16
			spm
			ldi r30, 0x00
			ldi r31, 0x02
			lpm r20, Z
			in r21, 0x37
			ldi r30, 0x00
			ldi r31, 0x7e
			lpm r22, Z
			break");
		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[21], Is.EqualTo (0x09), "the lock bit write is in progress");
			Assert.That (_cpu.Mmio.Data[20], Is.EqualTo (0x5a), "RWW section");
			Assert.That (_cpu.Mmio.Data[22], Is.EqualTo (_cpu.ProgBytes[0x7e00]), "boot section");
		});
	}

	private static IEnumerable<int> Unlisted () =>
		Enumerable.Range (1, 31).Where (v => v is not (0x11 or 0x09 or 0x05 or 0x03 or 0x01));

	[TestCaseSource (nameof (Unlisted))]
	[Description ("27.9.1: \"Writing any other combination than 10001, 01001, 00101, 00011 or 00001 in the lower five bits will have no effect\": no erase, no write, no buffer load, no lock bit, no RWW block, and the bits do not stay set")]
	public void Every_Unlisted_Combination_Has_No_Effect (int command)
	{
		for (var i = 0; i < 64; i++) _cpu.ProgramMemory[0x80 + i] = 0x1234;
		// Then, with listed commands: erase, write and re-enable the page; a word loaded by the unlisted one would show
		Run ($@"
			ldi r30, 0x00
			ldi r31, 0x01
			clr r0
			clr r1
			ldi r16, 0x{command:X2}
			out 0x37, r16
			spm
			in r20, 0x37
			lpm r21, Z
			nop
			nop
			nop
			nop
			in r22, 0x37
			ldi r16, 0x03
			out 0x37, r16
			spm
		wait1:
			in r17, 0x37
			sbrc r17, 0
			rjmp wait1
			ldi r16, 0x05
			out 0x37, r16
			spm
		wait2:
			in r17, 0x37
			sbrc r17, 0
			rjmp wait2
			ldi r16, 0x11
			out 0x37, r16
			spm
			break");
		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[20] & 0x40, Is.Zero, "no RWW block");
			Assert.That (_cpu.Mmio.Data[21], Is.EqualTo (0x34), "the page was not erased or written by it");
			Assert.That (_cpu.Mmio.Data[22], Is.Zero, "nothing stays set");
			Assert.That (_spm.LockBits, Is.EqualTo (0xff), "no lock bit programmed");
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xffff), "nothing was loaded into the buffer");
		});
	}

	[Test (Description = "27.7: \"Since this instruction addresses the Flash byte-by-byte, also the LSB (bit Z0) of the Z-pointer is used\": LPM with Z0 = 0 reads the low byte of the word, with Z0 = 1 the high byte")]
	public void Lpm_Uses_Z0_As_Byte_Select ()
	{
		_cpu.ProgramMemory[0x100] = 0xa55a;
		Run (@"
			ldi r30, 0x00
			ldi r31, 0x02
			lpm r20, Z+
			lpm r21, Z
			break");
		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[20], Is.EqualTo (0x5a));
			Assert.That (_cpu.Mmio.Data[21], Is.EqualTo (0xa5));
		});
	}

	[TestCase (0xcf, 0x77, 1, TestName = "BLB1 mode 3, vectors in the application: no interrupt in the boot section, served in the application")]
	[TestCase (0xdf, 0x77, 1, TestName = "BLB1 mode 4, vectors in the application: no interrupt in the boot section, served in the application")]
	[TestCase (0xff, 0x77, 0, TestName = "BLB1 mode 1: served in the boot section")]
	[Description ("Table 27-3, BLB1 modes 3 and 4: \"If Interrupt Vectors are placed in the Application section, interrupts are disabled while executing from the Boot Loader section\": the SPM ready interrupt, pending with SPMIE and the I bit set, waits until the code leaves the boot section")]
	public void The_Boot_Lock_Bits_Hold_An_Interrupt_In_The_Boot_Section (int lockBits, int r20, int r21)
	{
		_spm.LockBits = (byte)lockBits;
		Load (0x32, "ldi r20, 0x77\nbreak");
		Load (0x100, "nop\nnop\nbreak");
		Run (@"
			ldi r16, 0x80
			out 0x37, r16
			sei
			nop
			nop
			nop
			nop
			ldi r21, 1
			jmp 0x0200");
		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[20], Is.EqualTo (r20), "the vector ran");
			Assert.That (_cpu.Mmio.Data[21], Is.EqualTo (r21), "the boot section code ran to its end first");
		});
	}
}
