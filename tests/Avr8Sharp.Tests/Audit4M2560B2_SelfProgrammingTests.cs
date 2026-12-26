using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega2560 (2549Q-AVR-02/2014) chapter 29, Boot Loader Support: statements the ledger had pinned only on the
/// ATmega328P, run again on this chip's addresses (boot section at word 0x1F000 with BOOTSZ 00), and the EEPROM write
/// that refuses an SPM armed before it (29.6.8).
/// </summary>
[TestFixture]
public class Audit4M2560B2_SelfProgrammingTests
{
	private const int SPMCSR = 0x57;
	private const ushort Break = 0x9598;
	private const int FlashWords = 0x20000;

	private AvrCpu _cpu = null!;
	private SelfProgrammingPeripheral _spm = null!;
	private EepromMemoryBackend _eeprom = null!;

	private void Build (bool eeprom = false)
	{
		_cpu = new AvrCpu (new ushort[FlashWords], 8192);
		if (eeprom) {
			_ = new ClockPeripheral (_cpu, 16_000_000, ClockPeripheral.ClockConfig);
			_eeprom = new EepromMemoryBackend (4096);
			_ = new EepromPeripheral (_cpu, _eeprom, EepromPeripheral.Mega2560EepromConfig);
		}
		_spm = new SelfProgrammingPeripheral (_cpu, SelfProgrammingPeripheral.Atmega2560Config);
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

	[TestCase (true, 0x77, 1, TestName = "RwwCodeNotFetchedWhileBlocked(RWWSRE first: the application runs)")]
	[TestCase (false, 0x00, 2, TestName = "RwwCodeNotFetchedWhileBlocked(no RWWSRE: the application is not fetched)")]
	[Description ("29.3 \"the user software can never read any code that is located inside the RWW section during a Boot Loader software " +
		"operation\"; 29.7.1 RWWSB \"When the RWWSB bit is set, the RWW section cannot be accessed\"")]
	public void RwwCodeNotFetchedWhileBlocked (bool reenable, int r20, int passes)
	{
		Build ();
		Load (0, "ldi r20, 0x77\nbreak", start: false);
		Load (_spm.BootStart, @"
			inc r25
			sbrc r25, 1
			break
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			out 0x37, r16
			spm
		wait_erase:
			in r17, 0x37
			sbrc r17, 0
			rjmp wait_erase
			sbrs r24, 0
			rjmp leave
			ldi r16, 0x11
			out 0x37, r16
			spm
		leave:
			clr r30
			clr r31
			ijmp
		");
		_cpu.Mmio.Data[24] = (byte)(reenable ? 1 : 0);
		Run ();
		Assert.Multiple (() => {
			Assert.That (R (20), Is.EqualTo (r20), "the application ran");
			Assert.That (R (25), Is.EqualTo (passes), "passes through the boot section");
		});
	}

	[TestCase (0xFF, 0x00100u, 0x3E020, 0x5A, TestName = "LockedLpm(unprogrammed: the application reads the boot section)")]
	[TestCase (0xCF, 0x00100u, 0x3E020, 0xFF, TestName = "LockedLpm(BLB12 programmed: the application does not read the boot section)")]
	[TestCase (0xCF, 0x00100u, 0x00800, 0x5A, TestName = "LockedLpm(BLB12 programmed: the application reads itself)")]
	[TestCase (0xCF, 0x1F000u, 0x00800, 0x5A, TestName = "LockedLpm(BLB12 programmed: the boot section reads the application)")]
	[TestCase (0xF7, 0x1F000u, 0x00800, 0xFF, TestName = "LockedLpm(BLB02 programmed: the boot section does not read the application)")]
	[TestCase (0xF7, 0x1F000u, 0x3E020, 0x5A, TestName = "LockedLpm(BLB02 programmed: the boot section reads itself)")]
	[TestCase (0xF7, 0x00100u, 0x3E020, 0x5A, TestName = "LockedLpm(BLB02 programmed: the application reads the boot section)")]
	[Description ("Table 29-2 BLB0 mode 3: \"SPM is not allowed to write to the Application section, and (E)LPM executing from the Boot Loader " +
		"section is not allowed to read from the Application section\"; Table 29-3 BLB1 mode 3: \"(E)LPM executing from the Application " +
		"section is not allowed to read from the Boot Loader section\" (the value read is the ledger's choice, 0xFF)")]
	public void LockedLpm (int lockBits, uint from, int target, int expected)
	{
		Build ();
		_spm.LockBits = (byte)lockBits;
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

	[TestCase (0xCF, false, 0x1F000u, true, TestName = "LockedInterrupts(BLB1 mode 3, vectors in the application: off in the boot section)")]
	[TestCase (0xCF, false, 0x1EFFFu, false, TestName = "LockedInterrupts(BLB1 mode 3, vectors in the application: on in the application)")]
	[TestCase (0xDF, false, 0x1F000u, true, TestName = "LockedInterrupts(BLB1 mode 4, vectors in the application: off in the boot section)")]
	[TestCase (0xEF, false, 0x1F000u, false, TestName = "LockedInterrupts(BLB1 mode 2: on in the boot section)")]
	[TestCase (0xF3, true, 0x1EFFFu, true, TestName = "LockedInterrupts(BLB0 mode 3, vectors in the boot section: off in the application)")]
	[TestCase (0xF7, true, 0x00000u, true, TestName = "LockedInterrupts(BLB0 mode 4, vectors in the boot section: off in the application)")]
	[TestCase (0xFB, true, 0x00000u, false, TestName = "LockedInterrupts(BLB0 mode 2: on in the application)")]
	[TestCase (0xF3, false, 0x00000u, false, TestName = "LockedInterrupts(BLB0 mode 3, vectors in the application: on in the application)")]
	[Description ("Tables 29-2 and 29-3, modes 3 and 4: \"If Interrupt Vectors are placed in the Boot Loader section, interrupts are disabled " +
		"while executing from the Application section\" / \"If Interrupt Vectors are placed in the Application section, interrupts are " +
		"disabled while executing from the Boot Loader section\", at the ATmega2560's boundary (BOOTSZ 00, 0x1F000)")]
	public void LockedInterrupts (int lockBits, bool ivsel, uint pc, bool disabled)
	{
		Build ();
		_spm.LockBits = (byte)lockBits;
		if (ivsel) {
			_cpu.WriteData (0x55, 0x01);
			_cpu.WriteData (0x55, 0x02);
		}
		Assert.That (_spm.InterruptsDisabledAt (pc), Is.EqualTo (disabled));
	}

	[Test (Description = "29.6.7 \"If bits 5:0 in R0 are cleared (zero), the corresponding Lock bit will be programmed\"; Table 29-3 BLB1 mode 2 " +
		"\"SPM is not allowed to write to the Boot Loader section\"; 29.6.9 the lock bits read back at Z = 0x0001")]
	public void Blb11SetBySpmProtectsTheBootSection ()
	{
		Build ();
		for (var i = 0; i < 128; i++) _cpu.SetProgramWord (0x1FF80 + i, 0x1234);
		Load (_spm.BootStart, @"
			ldi r16, 0xef
			mov r0, r16
			ldi r16, 0x09
			out 0x37, r16
			spm
		wait_lock:
			in r17, 0x37
			sbrc r17, 0
			rjmp wait_lock
			ldi r16, 0x03
			out 0x3b, r16
			ldi r30, 0x00
			ldi r31, 0xff
			ldi r16, 0x03
			out 0x37, r16
			spm
			in r23, 0x37
			ldi r30, 0x01
			ldi r31, 0x00
			ldi r16, 0x09
			out 0x37, r16
			lpm r24, Z
			break
		");
		Run ();
		Assert.Multiple (() => {
			Assert.That (R (24), Is.EqualTo (0xEF), "lock bits read back");
			Assert.That (R (23), Is.Zero, "the boot page erase did not start");
			Assert.That (_cpu.Cycles, Is.GreaterThan (59_000UL), "the lock bit write took the programming time");
			for (var i = 0; i < 128; i++) Assert.That (_cpu.ProgramMemory[0x1FF80 + i], Is.EqualTo (0x1234), $"word {i}");
		});
	}

	[Test (Description = "29.7.1 SPMIE: \"The SPM ready Interrupt will be executed as long as the SPMEN bit in the SPMCSR Register is cleared\"; " +
		"Table 14-1 vector 41 at 0x0050, SPM READY")]
	public void SpmReadyIsALevelAtItsVector ()
	{
		Build ();
		_cpu.WriteData (SPMCSR, 0x81);
		Assert.That (_cpu._nextInterrupt, Is.EqualTo (-1), "SPMEN set: not pending");
		_cpu.Cycles += 10;
		_cpu.Tick ();
		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[SPMCSR], Is.EqualTo (0x80), "SPMEN cleared after four cycles");
			Assert.That (_cpu._nextInterrupt, Is.EqualTo (0x50));
		});
	}

	// EEMPE, then SPMCSR, then EEPE, then SPM: the SPMCSR write comes before the EEPROM write and is taken
	private string ArmThenEeprom (int spmcsr) => $@"
		ldi r16, 5
		out 0x21, r16
		ldi r16, 0x42
		out 0x20, r16
		ldi r17, 0x{spmcsr:X2}
		ldi r18, 0x04
		ldi r19, 0x02
		out 0x1f, r18
		out 0x37, r17
		out 0x1f, r19
		spm
	wait_ee:
		sbic 0x1f, 1
		rjmp wait_ee
	";

	[Test (Description = "29.6.8 \"an EEPROM write operation will block all software programming to Flash\": a lock bit write armed just before " +
		"the EEPROM write starts programs no lock bit")]
	public void EepromWriteRefusesTheLockBitWrite ()
	{
		Build (eeprom: true);
		Load (_spm.BootStart, "clr r0\n" + ArmThenEeprom (0x09) + "in r21, 0x37\nbreak");
		Run ();
		Assert.Multiple (() => {
			Assert.That (_spm.LockBits, Is.EqualTo (0xFF), "no lock bit programmed");
			Assert.That (R (21), Is.Zero, "BLBSET and SPMEN cleared");
			Assert.That (_eeprom.ReadMemory (5), Is.EqualTo (0x42), "the EEPROM was written");
		});
	}

	[Test (Description = "29.6.2 \"If the EEPROM is written in the middle of an SPM Page Load operation, all data loaded is still buffered\": a page " +
		"load armed just before the EEPROM write starts programs nothing in the flash and still loads its word")]
	public void EepromWriteLetsThePageLoadThrough ()
	{
		Build (eeprom: true);
		Load (_spm.BootStart, @"
			ldi r16, 0x34
			mov r0, r16
			ldi r16, 0x12
			mov r1, r16
			ldi r30, 0x02
			ldi r31, 0x01
		" + ArmThenEeprom (0x01) + @"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			out 0x37, r16
			spm
		w1:
			in r17, 0x37
			sbrc r17, 0
			rjmp w1
			ldi r16, 0x05
			out 0x37, r16
			spm
		w2:
			in r17, 0x37
			sbrc r17, 0
			rjmp w2
			ldi r16, 0x11
			out 0x37, r16
			spm
			break
		");
		Run ();
		Assert.That (_cpu.ProgramMemory[0x81], Is.EqualTo (0x1234));
	}
}
