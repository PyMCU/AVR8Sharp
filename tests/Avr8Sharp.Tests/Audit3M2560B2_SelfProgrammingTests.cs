using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega2560 (2549Q-AVR-02/2014) chapter 29, Boot Loader Support, and chapter 30 as software reads it: the statements
/// of the third audit that no test pinned. The routines run from the boot section (BOOTSZ 00, word 0x1F000).
/// </summary>
[TestFixture]
public class Audit3M2560B2_SelfProgrammingTests
{
	private const int SPMCSR = 0x57;
	private const ushort Break = 0x9598;
	private const int FlashWords = 0x20000;

	private AvrCpu _cpu = null!;
	private SelfProgrammingPeripheral _spm = null!;

	private void Build (bool eeprom = false)
	{
		_cpu = new AvrCpu (new ushort[FlashWords], 8192);
		if (eeprom) _ = new EepromPeripheral (_cpu, new EepromMemoryBackend (4096), EepromPeripheral.Mega2560EepromConfig);
		_spm = new SelfProgrammingPeripheral (_cpu, SelfProgrammingPeripheral.Atmega2560Config);
	}

	private void Load (uint word, string source)
	{
		new AsmProgram (source).Compile ().Program.CopyTo (_cpu.ProgBytes[((int)word * 2)..]);
		_cpu.Pc = word;
	}

	private void LoadBoot (string source) => Load (_spm.BootStart, source);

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

	private static string Wait (string label) => $@"
	{label}:
		in r17, 0x37
		sbrc r17, 0
		rjmp {label}
	";

	// Z = r31:r30 (byte address), with r16 the SPMCSR value
	private static string Spm (int spmcsr) => $@"
		ldi r16, 0x{spmcsr:X2}
		out 0x37, r16
		spm
	";

	private static string Z (int byteAddress) => $@"
		ldi r30, 0x{byteAddress & 0xff:X2}
		ldi r31, 0x{byteAddress >> 8 & 0xff:X2}
	";

	private static string Rwwsre => Spm (0x11);

	private static string Erase (int byteAddress, string label) => Z (byteAddress) + Spm (0x03) + Wait (label);

	private static string WritePage (int byteAddress, string label) => Z (byteAddress) + Spm (0x05) + Wait (label);

	// Loads R1:R0 = value into the buffer at Z = byteAddress
	private static string LoadWord (int byteAddress, int value) => Z (byteAddress) + $@"
		ldi r16, 0x{value & 0xff:X2}
		mov r0, r16
		ldi r16, 0x{value >> 8:X2}
		mov r1, r16
	" + Spm (0x01);

	private void FillFlash (int word, int count, ushort value)
	{
		for (var i = 0; i < count; i++) _cpu.SetProgramWord (word + i, value);
	}

	[TestCase (0x1EF80, false, TestName = "RwwNrwwLimit(last RWW page 0x1EF80: the CPU runs on)")]
	[TestCase (0x1F000, true, TestName = "RwwNrwwLimit(first NRWW page 0x1F000: the CPU is halted)")]
	[Description ("29.3 / Table 29-14: \"Read-While-Write section (RWW) 0x00000 - 0x1EFFF, No Read-While-Write section (NRWW) 0x1F000 - 0x1FFFF\"; " +
		"\"When erasing or writing a page located inside the RWW section, the NRWW section can be read during the operation\"; " +
		"\"When erasing or writing a page located inside the NRWW section, the CPU is halted during the entire operation\"")]
	public void RwwNrwwLimit (int pageWord, bool halted)
	{
		Build ();
		FillFlash (pageWord, 128, 0x1234);
		var z = pageWord * 2;
		Load (0x1F800, $@"
			ldi r16, 0x{z >> 16:X2}
			out 0x3b, r16
		" + Z (z & 0xffff) + Spm (0x03) + @"
			in r21, 0x37
			break
		");
		Run ();
		Assert.Multiple (() => {
			Assert.That (R (21), Is.EqualTo (halted ? 0x00 : 0x43), "SPMCSR after the SPM: RWWSB, PGERS and SPMEN while the CPU runs on");
			Assert.That (_cpu.Cycles < 60000, Is.EqualTo (!halted), "the CPU ran on, or waited for the erase");
		});
	}

	[TestCase (0xDE, 0x1FE00)]
	[TestCase (0xDC, 0x1FC00)]
	[TestCase (0xDA, 0x1F800)]
	[TestCase (0xD8, 0x1F000)]
	[Description ("Table 29-13: BOOTSZ 11/10/01/00, Boot Reset Address 0x1FE00/0x1FC00/0x1F800/0x1F000, End Application Section the word " +
		"before; 29.3.1 \"The Boot Loader section is always located in the NRWW section\"; 29.2.1 \"the SPM instruction is disabled when " +
		"executed from the Application section\"")]
	public void BootSizeConfiguration (int highFuse, int bootStart)
	{
		Build ();
		_spm.HighFuse = (byte)highFuse;
		_cpu.Reset ();
		Assert.That (_cpu.Pc, Is.EqualTo ((uint)bootStart), "reset address");
		Assert.That (_spm.BootStart, Is.GreaterThanOrEqualTo (0x1F000u), "inside the NRWW section");

		// The same erase of an RWW page from the last application word's neighbourhood and from the boot section's first word
		var program = Erase (0x0100, "w") + Rwwsre + "break";
		foreach (var (start, erases) in new[] { ((uint)bootStart - 0x20, false), ((uint)bootStart, true) }) {
			FillFlash (0x80, 128, 0x1234);
			_cpu.Cycles = 0;
			Load (start, program);
			Run ();
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (erases ? 0xffff : 0x1234), $"SPM from word 0x{start:X}");
		}
	}

	[Test (Description = "29.4 \"The Boot Lock bits can be set in software ..., but they can be cleared by a Chip Erase command only\"; 29.6.7 " +
		"\"If bits 5:0 in R0 are cleared (zero), the corresponding Lock bit will be programmed\", \"The Z-pointer is don't care\", bits 7:6 " +
		"\"recommended to set\"; 29.4.1 \"the fuses cannot be changed by the MCU itself\"")]
	public void LockBitsAreOnlyProgrammedBySpm ()
	{
		Build ();
		_spm.LockBits = 0xEF;   // BLB11 programmed
		LoadBoot (@"
			ldi r16, 0x3b
			mov r0, r16
			clr r1
			ldi r30, 0x34
			ldi r31, 0x12
		" + Spm (0x09) + Wait ("w") + "break");
		Run ();
		Assert.Multiple (() => {
			Assert.That (_spm.LockBits, Is.EqualTo (0xEB), "BLB01 programmed, BLB11 stays programmed, bits 7:6 stay one");
			Assert.That ((_spm.LowFuse, _spm.HighFuse, _spm.ExtendedFuse), Is.EqualTo (((byte)0xFF, (byte)0xD9, (byte)0xFD)), "fuses unchanged");
		});
	}

	[Test (Description = "29.4 \"The general Write Lock (Lock Bit mode 2) does not control the programming of the Flash memory by SPM " +
		"instruction. Similarly, the general Read/Write Lock (Lock Bit mode 1) does not control reading nor writing by (E)LPM/SPM\"")]
	public void GeneralLockBitsLeaveSpmAndLpmAlone ()
	{
		Build ();
		_spm.LockBits = 0xFC;   // LB2 and LB1 programmed: LB mode 3
		_cpu.SetProgramWord (0x40, 0xA55A);
		LoadBoot (Z (0x0080) + "lpm r22, Z" + LoadWord (0x0100, 0x0000) + Erase (0x0100, "e") + WritePage (0x0100, "p") + Rwwsre + "break");
		Run ();
		Assert.Multiple (() => {
			Assert.That (R (22), Is.EqualTo (0x5A), "LPM from the boot section reads the application section");
			Assert.That (_cpu.ProgramMemory[0x80], Is.Zero, "the page was written");
			Assert.That (_cpu.ProgramMemory[0x81], Is.EqualTo (0xffff));
		});
	}

	[Test (Description = "Table 29-2, BLB0 mode 2 (BLB01 programmed): \"SPM is not allowed to write to the Application section\"; the " +
		"Boot Loader section is still written")]
	public void Blb01RefusesTheApplicationSection ()
	{
		Build ();
		_spm.LockBits = 0xFB;
		FillFlash (0x80, 128, 0x1234);
		FillFlash (0x1FF80, 128, 0x1234);
		LoadBoot (Erase (0x0100, "a") + "in r21, 0x37" + @"
			ldi r16, 0x03
			out 0x3b, r16
		" + Erase (0xFF00, "b") + "break");
		Run ();
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0x1234), "the application page is not erased");
			Assert.That (R (21), Is.Zero, "SPMEN cleared, no RWWSB");
			Assert.That (_cpu.ProgramMemory[0x1FF80], Is.EqualTo (0xffff), "the boot page is erased");
		});
	}

	[Test (Description = "29.5 / Table 29-15: \"PCWORD PC[6:0] Z7:Z1 ... Word select, for filling temporary buffer\"; note 1 \"Z0: should be " +
		"zero for all SPM commands\" (SPMEN: \"The LSB of the Z-pointer is ignored\"); 29.6 \"The temporary page buffer can be accessed in " +
		"a random sequence\"; 29.6.2 \"it is not possible to write more than one time to each address without erasing the temporary buffer\"")]
	public void PcwordAddressesTheBuffer ()
	{
		Build ();
		LoadBoot (Erase (0x0100, "e") + LoadWord (0x0007, 0x3333) + LoadWord (0x0002, 0x1111) + LoadWord (0x0006, 0x4444) +
			WritePage (0x0100, "p") + Rwwsre + "break");
		Run ();
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0x81], Is.EqualTo (0x1111), "word 1");
			Assert.That (_cpu.ProgramMemory[0x83], Is.EqualTo (0x3333), "word 3, Z0 ignored, written once");
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xffff));
			Assert.That (_cpu.ProgramMemory[0x84], Is.EqualTo (0xffff));
		});
	}

	[Test (Description = "29.6.3 \"The page address must be written to PCPAGE. Other bits in the Z-pointer must be written to zero during " +
		"this operation\": not determinate; the emulator ignores PCWORD and Z0 in a page write (choice)")]
	public void PageWriteIgnoresPcword ()
	{
		Build ();
		LoadBoot (Erase (0x0100, "e") + LoadWord (0x0000, 0x2222) + WritePage (0x01FF, "p") + Rwwsre + "break");
		Run ();
		Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0x2222));
	}

	[Test (Description = "29.6 \"Alternative 1, fill the buffer before a Page Erase: Fill temporary page buffer, Perform a Page Erase, " +
		"Perform a Page Write\": the erase leaves the buffer")]
	public void BufferFilledBeforeTheErase ()
	{
		Build ();
		FillFlash (0x80, 128, 0x1234);
		LoadBoot (LoadWord (0x0000, 0x0F0F) + Erase (0x0100, "e") + WritePage (0x0100, "p") + Rwwsre + "break");
		Run ();
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0x0F0F));
			Assert.That (_cpu.ProgramMemory[0x81], Is.EqualTo (0xffff));
		});
	}

	[TestCase ("write", TestName = "BufferAutoErases(after a page write)")]
	[TestCase ("rwwsre", TestName = "BufferAutoErases(by an RWWSRE write with SPM)")]
	[TestCase ("rwwsreOnly", TestName = "BufferAutoErases(by writing RWWSRE while loading)")]
	[Description ("29.6.2 \"The temporary buffer will auto-erase after a Page Write operation or by writing the RWWSRE bit in SPMCSR\"; 29.7.1 " +
		"RWWSRE \"If the RWWSRE bit is written while the Flash is being loaded, the Flash load operation will abort and the data loaded will be lost\"")]
	public void BufferAutoErases (string how)
	{
		Build ();
		var between = how switch {
			"write" => Erase (0x0100, "e1") + WritePage (0x0100, "p1"),
			"rwwsre" => Rwwsre,
			_ => "ldi r16, 0x11\nout 0x37, r16\n",
		};
		LoadBoot (LoadWord (0x0000, 0x0000) + between + Erase (0x0200, "e2") + WritePage (0x0200, "p2") + Rwwsre + "break");
		Run ();
		Assert.That (_cpu.ProgramMemory[0x100], Is.EqualTo (0xffff), "nothing left in the buffer for the second page");
	}

	[Test (Description = "29.6.2 the temporary buffer \"is also erased after a system reset\"")]
	public void BufferErasedByReset ()
	{
		Build ();
		LoadBoot (LoadWord (0x0000, 0x0000) + "break");
		Run ();
		_cpu.Reset ();
		Load (0x1F100, Erase (0x0100, "e") + WritePage (0x0100, "p") + Rwwsre + "break");
		Run ();
		Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xffff));
	}

	[Test (Description = "29.5 \"Once a programming operation is initiated, the address is latched and the Z-pointer can be used for other operations\"")]
	public void AddressIsLatched ()
	{
		Build ();
		FillFlash (0x80, 0x100, 0x1234);
		LoadBoot (Z (0x0100) + Spm (0x03) + Z (0x0200) + Wait ("w") + Rwwsre + "break");
		Run ();
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xffff), "the page addressed at the SPM");
			Assert.That (_cpu.ProgramMemory[0x100], Is.EqualTo (0x1234), "not the one Z points to later");
		});
	}

	[Test (Description = "29.7.1 SPMEN \"During Page Erase and Page Write, the SPMEN bit remains high until the operation is completed\"; RWWSB " +
		"\"cleared if the RWWSRE bit is written to one after a Self-Programming operation is completed\"; RWWSRE \"The RWW section cannot be " +
		"re-enabled while the Flash is busy\"")]
	public void SpmenAndRwwsbThroughAnErase ()
	{
		Build ();
		LoadBoot (Z (0x0100) + Spm (0x03) + "in r21, 0x37" + Rwwsre + "in r22, 0x37" + Wait ("w") + "in r23, 0x37" + Rwwsre + "in r24, 0x37\nbreak");
		Run ();
		Assert.That ((R (21), R (22), R (23), R (24)), Is.EqualTo (((byte)0x43, (byte)0x43, (byte)0x40, (byte)0x00)));
	}

	[Test (Description = "29.7.1 RWWSB \"Alternatively the RWWSB bit will automatically be cleared if a page load operation is initiated\"")]
	public void PageLoadClearsRwwsb ()
	{
		Build ();
		LoadBoot (Erase (0x0100, "w") + "in r21, 0x37" + LoadWord (0x0000, 0x0000) + "in r22, 0x37\nbreak");
		Run ();
		Assert.That ((R (21), R (22)), Is.EqualTo (((byte)0x40, (byte)0x00)));
	}

	[Test (Description = "29.7.1 SPMCSR: \"SPMIE R/W, RWWSB R, ... Initial Value 0\"")]
	public void SpmcsrAccess ()
	{
		Build ();
		_cpu.WriteData (SPMCSR, 0xC0);
		Assert.That (_cpu.ReadData (SPMCSR), Is.EqualTo (0x80), "SPMIE written, RWWSB read only");
		_cpu.Reset ();
		Assert.That (_cpu.ReadData (SPMCSR), Is.Zero);
	}

	[Test (Description = "29.7.1 SIGRD \"An SPM instruction within four cycles after SIGRD and SPMEN are set will have no effect\"")]
	public void SpmAfterSigrdDoesNothing ()
	{
		Build ();
		LoadBoot (Erase (0x0100, "e") + Z (0x0000) + "clr r0\nclr r1" + Spm (0x21) + WritePage (0x0100, "p") + Rwwsre + "break");
		Run ();
		Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xffff), "no word loaded");
	}

	[Test (Description = "29.6.7 \"When programming the Lock bits the entire Flash can be read during the operation\"")]
	public void FlashReadableDuringALockBitWrite ()
	{
		Build ();
		_cpu.SetProgramWord (0x40, 0x00A5);
		LoadBoot (@"
			ser r16
			mov r0, r16
		" + Spm (0x09) + "in r21, 0x37" + Z (0x0080) + "lpm r22, Z" + Wait ("w") + "break");
		Run ();
		Assert.Multiple (() => {
			Assert.That (R (21), Is.EqualTo (0x09), "BLBSET and SPMEN stay set, no RWWSB");
			Assert.That (R (22), Is.EqualTo (0xA5), "the RWW section reads");
		});
	}

	[Test (Description = "29.6.8 \"an EEPROM write operation will block all software programming to Flash. Reading the Fuses and Lock bits " +
		"from software will also be prevented during the EEPROM write operation\"")]
	public void EepromWriteBlocksSpm ()
	{
		Build (eeprom: true);
		FillFlash (0x80, 128, 0x1234);
		_cpu.SetProgramWord (0x01, 0x7777);
		LoadBoot (@"
			ldi r16, 0x04
			out 0x1f, r16
			ldi r16, 0x06
			out 0x1f, r16
		" + Z (0x0100) + Spm (0x03) + "in r21, 0x37" + Z (0x0003) + "ldi r16, 0x09\nout 0x37, r16\nlpm r22, Z\nbreak");
		Run ();
		Assert.Multiple (() => {
			Assert.That (R (21), Is.Zero, "the SPMCSR write is ignored");
			Assert.That (_spm.Busy, Is.False);
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0x1234));
			Assert.That (R (22), Is.EqualTo (0x77), "LPM reads flash, not the high fuse");
		});
	}

	[Test (Description = "29.6.11 \"If a reset occurs while a write operation is in progress, the write operation will be completed\"")]
	public void ResetCompletesTheErase ()
	{
		Build ();
		FillFlash (0x80, 128, 0x1234);
		LoadBoot (Z (0x0100) + Spm (0x03) + "break");
		Run ();
		Assert.That (_spm.Busy, Is.True);
		_cpu.Reset ();
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xffff));
			Assert.That (_cpu.ProgramMemory[0xff], Is.EqualTo (0xffff));
		});
	}

	[Test (Description = "Table 29-6 \"Flash write (Page Erase, Page Write, and write Lock bits by SPM) Min 3.7ms Max 4.5ms\", at 16 MHz")]
	public void ProgrammingTime ()
	{
		Build ();
		LoadBoot (Z (0x0100) + Spm (0x03) + Wait ("w") + "break");
		Run ();
		Assert.That (_cpu.Cycles, Is.InRange (59200UL, 72000UL));
	}

	[Test (Description = "29.6.9 \"Fuse and Lock bits that are programmed, will be read as zero\"; 29.6.9 \"When an (E)LPM instruction is executed " +
		"within three cycles\": ELPM reads the high fuse at Z = 0x0003 whatever RAMPZ holds")]
	public void ElpmReadsAProgrammedFuse ()
	{
		Build ();
		_spm.HighFuse = 0x98;
		LoadBoot (@"
			ldi r16, 0x03
			out 0x3b, r16
		" + Z (0x0003) + "ldi r16, 0x09\nout 0x37, r16\nelpm r22, Z\nbreak");
		Run ();
		Assert.That (R (22), Is.EqualTo (0x98));
	}

	[TestCase (0x0000u, TestName = "SignatureReadWhenLocked(from the application section)")]
	[TestCase (0x1F000u, TestName = "SignatureReadWhenLocked(from the boot section)")]
	[Description ("30.3 the signature \"can be read ... also when the device is locked\"; Table 30-6 ATmega2560 0x1E 0x98 0x01")]
	public void SignatureReadWhenLocked (uint start)
	{
		Build ();
		_spm.LockBits = 0xC0;
		Load (start, @"
			ldi r16, 0x21
			clr r31
			clr r30
			out 0x37, r16
			lpm r2, Z
			ldi r30, 2
			out 0x37, r16
			lpm r3, Z
			ldi r30, 4
			out 0x37, r16
			lpm r4, Z
			break
		");
		Run ();
		Assert.That ((R (2), R (3), R (4)), Is.EqualTo (((byte)0x1E, (byte)0x98, (byte)0x01)));
	}

	// 29.7.1 SPMEN: "Writing any other combination than "10001", "01001", "00101", "00011" or "00001" in the lower five bits will
	// have no effect", with RWWSRE: "If the RWWSRE bit is written while the Flash is being loaded, the Flash load operation will
	// abort", and SIGRD: "If this bit is written to one at the same time as SPMEN, the next LPM instruction within three clock
	// cycles will read a byte from the signature row". A write of another combination empties the buffer if RWWSRE is set and
	// leaves the command armed before it; SIGRD with SPMEN arms the signature read whatever else is written.
	[Test (Description = "29.7.1: SPMCSR writes of combinations the text calls without effect, and SIGRD written with another bit")]
	public void OtherCombinations ()
	{
		Build ();
		LoadBoot (
			// SPMEN armed, then RWWSRE alone: the word loaded before is lost, the armed page load stays and loads R1:R0
			LoadWord (0x0002, 0x0000) + Z (0x0000) + "ldi r16, 0x01\nout 0x37, r16\nldi r16, 0x10\nout 0x37, r16\nin r21, 0x37\nspm" +
			// RWWSRE | PGERS | SPMEN: no erase, and the buffer emptied
			Spm (0x13) + "in r22, 0x37" +
			Erase (0x0100, "e") + WritePage (0x0100, "p") + "in r23, 0x37" +
			// SIGRD | RWWSRE | SPMEN arms the signature read and does not re-enable the RWW section
			Spm (0x31) + "in r24, 0x37" + Rwwsre + "break");
		FillFlash (0x00, 2, 0x1234);
		Run ();
		Assert.Multiple (() => {
			Assert.That (R (21), Is.EqualTo (0x01), "SPMEN still armed after the RWWSRE write");
			Assert.That (R (22), Is.Zero, "no erase started");
			Assert.That (_cpu.ProgramMemory[0x81], Is.EqualTo (0xffff), "the loaded word was lost");
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xffff), "the word the armed SPM loaded, emptied again by the RWWSRE of 0x13");
			Assert.That (R (23), Is.EqualTo (0x40));
			Assert.That (R (24), Is.EqualTo (0x61), "the signature read armed, the RWW section still blocked");
		});
	}
}
