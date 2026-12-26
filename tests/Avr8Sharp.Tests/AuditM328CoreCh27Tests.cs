using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>Audit of ATmega328P chapter 27 (Boot Loader Support): SPMCSR rules no other test pins.</summary>
[TestFixture]
public class AuditM328CoreCh27Tests
{
	private const int SPMCSR = 0x57;
	private const ushort Break = 0x9598;
	private AvrCpu _cpu = null!;
	private SelfProgrammingPeripheral _spm = null!;

	[SetUp]
	public void Build ()
	{
		_cpu = new AvrCpu (new ushort[0x4000], 2048);
		_spm = new SelfProgrammingPeripheral (_cpu, SelfProgrammingPeripheral.Atmega328PConfig);
		// Programmed pages read 0xFFFF before a write, as erased flash does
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

	private const string WaitSpm = @"
	wait{0}:
		in r17, 0x37
		sbrc r17, 0
		rjmp wait{0}
	";

	[Test (Description = "27.8.8: \"an EEPROM write operation will block all software programming to Flash. Reading the Fuses and Lock bits from software will also be prevented\"")]
	public void Eeprom_Write_Blocks_Spm_And_Fuse_Reads ()
	{
		for (var i = 0; i < 64; i++) _cpu.ProgramMemory[0x80 + i] = 0x1234;
		_cpu.Mmio.Data[0x3f] |= 0x02; // EEPE
		Run (@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			out 0x37, r16
			spm
			in r21, 0x37
			ldi r30, 0x01
			ldi r31, 0x00
			ldi r16, 0x09
			out 0x37, r16
			lpm r22, Z
			break");
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0x1234), "no erase");
			Assert.That (_cpu.Mmio.Data[21], Is.Zero, "SPMCSR not written");
			Assert.That (_cpu.Mmio.Data[22], Is.EqualTo (_cpu.ProgBytes[1]), "LPM reads flash, not the lock bits");
		});
	}

	[Test (Description = "27.9.1 RWWSRE: \"The RWW section cannot be re-enabled while the Flash is busy with a Page Erase or a Page Write (SPMEN is set)\"")]
	public void Rwwsre_While_Busy_Does_Not_Reenable ()
	{
		Run (@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			out 0x37, r16
			spm
			ldi r16, 0x11
			out 0x37, r16
			spm
			in r21, 0x37
			" + string.Format (WaitSpm, 1) + @"
			in r22, 0x37
			break");
		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[21], Is.EqualTo (0x43), "RWWSB, PGERS and SPMEN while busy");
			Assert.That (_cpu.Mmio.Data[22], Is.EqualTo (0x40), "RWWSB still set after the erase");
		});
	}

	[Test (Description = "27.5: Boot Lock bits \"can be cleared by a Chip Erase command only\"; 27.8.7 \"When programming the Lock bits the entire Flash can be read\"")]
	public void Spm_Cannot_Unprogram_Lock_Bits_And_Does_Not_Halt ()
	{
		_spm.LockBits = 0xcf;
		Run (@"
			ldi r16, 0xff
			mov r0, r16
			ldi r16, 0x09
			out 0x37, r16
			spm
			in r21, 0x37
			" + string.Format (WaitSpm, 1) + @"
			break");
		Assert.Multiple (() => {
			Assert.That (_spm.LockBits, Is.EqualTo (0xcf));
			Assert.That (_cpu.Mmio.Data[21], Is.EqualTo (0x09), "BLBSET and SPMEN set while the lock bits are written, CPU running");
		});
	}

	[Test (Description = "27.9.1: \"If the RWWSRE bit is written while the Flash is being loaded, the Flash load operation will abort and the data loaded will be lost\"")]
	public void Rwwsre_Written_During_Load_Loses_The_Buffer ()
	{
		Run (@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x34
			mov r0, r16
			ldi r16, 0x12
			mov r1, r16
			ldi r16, 0x01
			out 0x37, r16
			spm
			ldi r16, 0x10
			out 0x37, r16
			ldi r16, 0x05
			out 0x37, r16
			spm
			" + string.Format (WaitSpm, 1) + @"
			ldi r16, 0x11
			out 0x37, r16
			spm
			break");
		Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xffff));
	}

	[Test (Description = "27.8.2: \"The temporary buffer will auto-erase after a Page Write operation\"")]
	public void Buffer_Erased_After_Page_Write ()
	{
		Run (@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x34
			mov r0, r16
			ldi r16, 0x12
			mov r1, r16
			ldi r16, 0x01
			out 0x37, r16
			spm
			ldi r16, 0x05
			out 0x37, r16
			spm
			" + string.Format (WaitSpm, 1) + @"
			ldi r30, 0x80
			ldi r31, 0x01
			ldi r16, 0x05
			out 0x37, r16
			spm
			" + string.Format (WaitSpm, 2) + @"
			ldi r16, 0x11
			out 0x37, r16
			spm
			break");
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0x1234));
			Assert.That (_cpu.ProgramMemory[0xc0], Is.EqualTo (0xffff));
		});
	}

	[Test (Description = "27.9.1: \"Writing any other combination than 10001, 01001, 00101, 00011 or 00001 in the lower five bits will have no effect\"")]
	public void Other_Combination_Has_No_Effect ()
	{
		for (var i = 0; i < 64; i++) _cpu.ProgramMemory[0x80 + i] = 0x1234;
		Run (@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x07
			out 0x37, r16
			spm
			in r21, 0x37
			break");
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0x1234));
			Assert.That (_spm.Busy, Is.False);
		});
	}

	[Test (Description = "27.9.1 SIGRD: \"An SPM instruction within four cycles after SIGRD and SPMEN are set will have no effect\"")]
	public void Spm_After_Sigrd_Has_No_Effect ()
	{
		Run (@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x34
			mov r0, r16
			ldi r16, 0x12
			mov r1, r16
			ldi r16, 0x21
			out 0x37, r16
			spm
			ldi r16, 0x05
			out 0x37, r16
			spm
			" + string.Format (WaitSpm, 1) + @"
			ldi r16, 0x11
			out 0x37, r16
			spm
			break");
		Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xffff), "nothing was loaded into the buffer");
	}

	[Test (Description = "27.8.2: the temporary buffer \"is also erased after a system reset\"")]
	public void Reset_Erases_The_Buffer ()
	{
		Run (@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x34
			mov r0, r16
			ldi r16, 0x12
			mov r1, r16
			ldi r16, 0x01
			out 0x37, r16
			spm
			break");
		_cpu.Reset ();
		Run (@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x05
			out 0x37, r16
			spm
		wait1:
			in r17, 0x37
			sbrc r17, 0
			rjmp wait1
			ldi r16, 0x11
			out 0x37, r16
			spm
			break");
		Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xffff));
	}

	[Test (Description = "Table 27-2 BLB0 mode 2: \"SPM is not allowed to write to the Application section\"")]
	public void Blb01_Blocks_Erase_Of_The_Application ()
	{
		_spm.LockBits = 0xfb;
		for (var i = 0; i < 64; i++) _cpu.ProgramMemory[0x80 + i] = 0x1234;
		Run (@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			out 0x37, r16
			spm
			in r21, 0x37
			break");
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0x1234));
			Assert.That (_cpu.Mmio.Data[21] & 0x40, Is.Zero, "no RWW block");
		});
	}

	[Test (Description = "27.9.1 RWWSB: \"the RWWSB bit will automatically be cleared if a page load operation is initiated\"")]
	public void Page_Load_Clears_Rwwsb ()
	{
		Run (@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			out 0x37, r16
			spm
			" + string.Format (WaitSpm, 1) + @"
			in r21, 0x37
			ldi r16, 0x01
			out 0x37, r16
			spm
			in r22, 0x37
			break");
		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[21], Is.EqualTo (0x40));
			Assert.That (_cpu.Mmio.Data[22], Is.Zero);
		});
	}

	[Test (Description = "27.8.11: \"If a reset occurs while a write operation is in progress, the write operation will be completed\"")]
	public void Reset_Completes_The_Erase ()
	{
		for (var i = 0; i < 64; i++) _cpu.ProgramMemory[0x80 + i] = 0x1234;
		Run (@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			out 0x37, r16
			spm
			break");
		_cpu.Reset ();
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xffff));
			Assert.That (_cpu.Mmio.Data[SPMCSR], Is.Zero);
		});
	}
}
