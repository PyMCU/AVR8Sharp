using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// SPM, SPMCSR, the configuration memory read by LPM, the boot reset vector and IVSEL
/// (ATmega328P datasheet "Boot Loader Support - Read-While-Write Self-Programming",
/// ATtiny85 datasheet "Self-Programming the Flash").
/// </summary>
[TestFixture]
public class SelfProgramming
{
	private const int SPMCSR = 0x57;
	private const ushort Break = 0x9598;
	// One page erase or write at 16 MHz: 4.1 ms
	private const int OperationCycles = 65600;

	private static readonly IInstructionDecoder[] Decoders = [new SwitchDecoder (), new LutDecoder (), new NativeLutDecoder ()];

	private AvrCpu _cpu = null!;
	private SelfProgrammingPeripheral _spm = null!;

	private void Build (SelfProgrammingConfig config, int flashWords, uint frequencyHz = 16_000_000)
	{
		_cpu = new AvrCpu (new ushort[flashWords], 2048);
		_spm = new SelfProgrammingPeripheral (_cpu, config, frequencyHz);
	}

	private void Load (int byteAddress, string source)
	{
		var bytes = new AsmProgram (source).Compile ().Program;
		bytes.CopyTo (_cpu.ProgBytes[byteAddress..]);
	}

	private void RunToBreak (IInstructionDecoder decoder, int maxInstructions = 2_000_000)
	{
		// A CPU halted in a page operation passes it in one step, as the run loops with no target do
		_cpu.SleepLimit = ulong.MaxValue;
		for (var i = 0; i < maxInstructions; i++) {
			if (_cpu.ProgramMemory[_cpu.Pc] == Break) return;
			decoder.Decode (_cpu);
			_cpu.Tick ();
		}
		Assert.Fail ($"no BREAK reached, PC 0x{_cpu.Pc:X}");
	}

	// Erases the page at byte 0x0100, fills it with 0x5A00 | i, writes it and re-enables the RWW section.
	// r21: SPMCSR during the erase, r22: byte 0 read during the erase, r23: byte 0 and r24: byte 0x0102 at the end.
	private const string WritePage0x100 = @"
		ldi r30, 0x00
		ldi r31, 0x01
		ldi r16, 0x03
		out 0x37, r16
		spm
		in r21, 0x37
		clr r30
		clr r31
		lpm r22, Z
	wait_erase:
		in r17, 0x37
		sbrc r17, 0
		rjmp wait_erase
		ldi r30, 0x00
		ldi r31, 0x01
		ldi r18, 64
		clr r20
	fill:
		mov r0, r20
		ldi r16, 0x5a
		mov r1, r16
		ldi r16, 0x01
		out 0x37, r16
		spm
		adiw r30, 2
		inc r20
		dec r18
		brne fill
		ldi r30, 0x00
		ldi r31, 0x01
		ldi r16, 0x05
		out 0x37, r16
		spm
	wait_write:
		in r17, 0x37
		sbrc r17, 0
		rjmp wait_write
		ldi r16, 0x11
		out 0x37, r16
		spm
		clr r30
		clr r31
		lpm r23, Z
		ldi r30, 0x02
		ldi r31, 0x01
		lpm r24, Z
		break
	";

	[TestCaseSource (nameof (Decoders))]
	[Description ("A boot section routine erases and writes an RWW page while the CPU runs on; the RWW section reads blocked until RWWSRE")]
	public void Boot_Section_Writes_A_Page_Of_The_Rww_Section (IInstructionDecoder decoder)
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		_cpu.SetProgramByte (0, 0xab);
		for (var i = 0; i < 64; i++) _cpu.SetProgramWord (0x80 + i, 0x1111);
		Load (0x7e00, WritePage0x100);
		_cpu.Pc = _spm.BootStart;

		RunToBreak (decoder);

		Assert.Multiple (() => {
			Assert.That (_spm.BootStart, Is.EqualTo (0x3f00));
			for (var i = 0; i < 64; i++) Assert.That (_cpu.ProgramMemory[0x80 + i], Is.EqualTo (0x5a00 | i), $"word {i}");
			Assert.That (_cpu.Mmio.Data[21], Is.EqualTo (0x43), "SPMCSR during the erase: RWWSB, PGERS, SPMEN");
			Assert.That (_cpu.Mmio.Data[22], Is.EqualTo (0xff), "the RWW section is not readable while it is busy");
			Assert.That (_cpu.Mmio.Data[23], Is.EqualTo (0xab));
			Assert.That (_cpu.Mmio.Data[24], Is.EqualTo (0x01));
			Assert.That (_cpu.Cycles, Is.GreaterThan (2UL * OperationCycles), "SPMEN stays set for the whole erase and write");
			Assert.That (_cpu.Mmio.Data[SPMCSR], Is.Zero);
			Assert.That (_spm.Busy, Is.False);
		});
	}

	// Loads 0x1234 into the page buffer, optionally writes the EEPROM, then erases and writes the page at byte 0x0100
	private const string LoadThenWritePage = @"
		ldi r30, 0x00
		ldi r31, 0x01
		ldi r16, 0x34
		mov r0, r16
		ldi r16, 0x12
		mov r1, r16
		ldi r16, 0x01
		out 0x37, r16
		spm
		sbrs r25, 0
		rjmp erase
		ldi r16, 0x55
		out 0x20, r16
		sbi 0x1f, 2
		sbi 0x1f, 1
	wait_eeprom:
		sbic 0x1f, 1
		rjmp wait_eeprom
	erase:
		ldi r16, 0x03
		out 0x37, r16
		spm
	wait_erase:
		in r17, 0x37
		sbrc r17, 0
		rjmp wait_erase
		ldi r16, 0x05
		out 0x37, r16
		spm
	wait_write:
		in r17, 0x37
		sbrc r17, 0
		rjmp wait_write
		ldi r16, 0x11
		out 0x37, r16
		spm
		break
	";

	// Erases the page at byte 0x0100 and jumps to the application at 0, re-enabling the RWW section first when r24 is 1.
	// r25 counts the passes through the boot section; the second one stops.
	private const string EraseThenJumpToTheApplication = @"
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
	";

	[TestCase (true, 0x77, 1)]
	[TestCase (false, 0x00, 2)]
	[Description ("\"When the RWWSB bit is set, the RWW section cannot be accessed\": code fetched there reads as an LPM does, 0xFF, until RWWSRE")]
	public void Code_In_A_Blocked_Rww_Section_Is_Not_Fetched (bool reenable, int r20, int passes)
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		Load (0, "ldi r20, 0x77\n break");
		Load (0x7e00, EraseThenJumpToTheApplication);
		_cpu.Pc = _spm.BootStart;
		_cpu.Mmio.Data[24] = (byte)(reenable ? 1 : 0);

		RunToBreak (new NativeLutDecoder ());

		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[20], Is.EqualTo (r20), "the application ran");
			Assert.That (_cpu.Mmio.Data[25], Is.EqualTo (passes), "passes through the boot section");
			Assert.That (_cpu.Pc >= _spm.BootStart, Is.EqualTo (!reenable));
		});

		// A reset ends the block: the application is there again, the erased page too
		_cpu.Reset ();
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0], Is.EqualTo (0xe747), "ldi r20, 0x77");
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xffff));
			Assert.That (_cpu.Mmio.Data[SPMCSR], Is.Zero);
		});
	}

	[Test (Description = "A host that writes the flash while the RWW section is blocked finds its contents there, as a programmer would")]
	public void Host_Write_Ends_The_Rww_Block ()
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		Load (0, "ldi r20, 0x77\n break");
		Load (0x7e00, EraseThenJumpToTheApplication);
		_cpu.Pc = _spm.BootStart;
		// Stop after the erase, before the jump: the section is blocked
		_cpu.SleepLimit = ulong.MaxValue;
		var decoder = new SwitchDecoder ();
		while (_cpu.ProgramMemory[_cpu.Pc] != 0x9409) {
			decoder.Decode (_cpu);
			_cpu.Tick ();
		}
		Assert.That (_cpu.ProgramMemory[0], Is.EqualTo (0xffff), "blocked: the section reads blank");

		_cpu.SetProgramWord (0x200, 0x1234);

		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0], Is.EqualTo (0xe747), "the application is back");
			Assert.That (_cpu.ProgramMemory[0x200], Is.EqualTo (0x1234));
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xffff), "the page that was erased");
			Assert.That (_cpu.Mmio.Data[SPMCSR] & 0x40, Is.Zero, "RWWSB");
		});
	}

	[TestCase (false, 0x1234)]
	[TestCase (true, 0xffff)]
	[Description ("\"If the EEPROM is written in the middle of an SPM Page Load operation, all data loaded will be lost.\"")]
	public void Eeprom_Write_Loses_The_Loaded_Page (bool writeEeprom, int expected)
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		_ = new EepromPeripheral (_cpu, new EepromMemoryBackend (1024));
		Load (0x7e00, LoadThenWritePage);
		_cpu.Pc = _spm.BootStart;
		_cpu.Mmio.Data[25] = (byte)(writeEeprom ? 1 : 0);

		RunToBreak (new SwitchDecoder ());

		Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (expected));
	}

	[TestCase (false)]
	[TestCase (true)]
	[Description ("ATmega2560 29.6.2 Filling the Temporary Buffer (Page Loading): \"If the EEPROM is written in the middle of an SPM Page Load operation, all data loaded is still buffered.\"")]
	public void Atmega2560_Eeprom_Write_Keeps_The_Loaded_Page (bool writeEeprom)
	{
		Build (SelfProgrammingPeripheral.Atmega2560Config, 0x20000);
		_ = new EepromPeripheral (_cpu, new EepromMemoryBackend (4096), EepromPeripheral.Mega2560EepromConfig);
		Load ((int)_spm.BootStart * 2, LoadThenWritePage);
		_cpu.Pc = _spm.BootStart;
		_cpu.Mmio.Data[25] = (byte)(writeEeprom ? 1 : 0);

		RunToBreak (new SwitchDecoder ());

		Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0x1234));
	}

	[Test (Description = "SPM executed from the application section changes nothing")]
	public void Spm_Outside_The_Boot_Section_Changes_Nothing ()
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		_cpu.SetProgramByte (0, 0xab);
		for (var i = 0; i < 64; i++) _cpu.SetProgramWord (0x80 + i, 0x1111);
		Load (0x0200, WritePage0x100);
		_cpu.Pc = 0x100;

		RunToBreak (new NativeLutDecoder ());

		Assert.Multiple (() => {
			for (var i = 0; i < 64; i++) Assert.That (_cpu.ProgramMemory[0x80 + i], Is.EqualTo (0x1111), $"word {i}");
			Assert.That (_cpu.Mmio.Data[22], Is.EqualTo (0xab), "no RWW block");
			Assert.That (_cpu.Mmio.Data[SPMCSR], Is.Zero, "SPMEN auto-clears after four cycles");
			Assert.That (_spm.Busy, Is.False);
		});
	}

	[Test (Description = "Erasing a page of the NRWW section halts the CPU for the whole operation")]
	public void Nrww_Page_Erase_Halts_The_Cpu ()
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		for (var i = 0; i < 64; i++) _cpu.SetProgramWord (0x3800 + i, 0x1234);
		Load (0x7e00, @"
			ldi r30, 0x00
			ldi r31, 0x70
			ldi r16, 0x03
			out 0x37, r16
			spm
			in r21, 0x37
			break
		");
		_cpu.Pc = 0x3f00;

		RunToBreak (new NativeLutDecoder (), 20);

		Assert.Multiple (() => {
			for (var i = 0; i < 64; i++) Assert.That (_cpu.ProgramMemory[0x3800 + i], Is.EqualTo (0xffff), $"word {i}");
			Assert.That (_cpu.Mmio.Data[21], Is.Zero, "the erase is over when the next instruction runs");
			Assert.That (_cpu.Cycles, Is.GreaterThanOrEqualTo ((ulong)OperationCycles));
		});
	}

	[Test (Description = "The halt of a page operation passes in time: clock events in it run on their cycle, a run stops on its target, no interrupt is served")]
	public void Nrww_Page_Erase_Halt_Passes_In_Time ()
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		_cpu.SetProgramWord (0x3800, 0x1234);
		Load (0x7e00, @"
			ldi r30, 0x00
			ldi r31, 0x70
			ldi r16, 0x03
			sei
			out 0x37, r16
			spm
			break
		");
		_cpu.Pc = 0x3f00;
		var decoder = new NativeLutDecoder ();
		var ticks = new List<ulong> ();
		Action? tick = null;
		tick = () => {
			ticks.Add (_cpu.Cycles);
			_cpu.ScheduleClockEvent (tick!, 10_000);
		};
		_cpu.ScheduleClockEvent (tick, 10_000);
		// An interrupt a host raises during the operation: vector at word 0x10, which holds no code here
		var request = new InterruptConfig (0x10, 0x6e, 1, 0x35, 1);
		_cpu.Mmio.Data[0x6e] = 1;

		decoder.RunUntil (_cpu, 30_000);
		_cpu.SetInterruptFlag (request);
		decoder.RunUntil (_cpu, 30_100);

		Assert.Multiple (() => {
			Assert.That (_cpu.Cycles, Is.EqualTo (30_100UL), "the run stopped on its target, in the middle of the operation");
			Assert.That (ticks, Is.EqualTo (new ulong[] { 10_000, 20_000, 30_000 }), "each event on its cycle");
			Assert.That (_cpu.Pc, Is.EqualTo (0x3f05), "still on the SPM: the request is not served while the CPU is halted");
			Assert.That (_cpu.ProgramMemory[0x3800], Is.EqualTo (0x1234), "the page is erased when the operation ends");
		});

		_cpu.ClearInterrupt (request);
		RunToBreak (decoder, 10);
		Assert.Multiple (() => {
			Assert.That (_cpu.Cycles, Is.InRange ((ulong)OperationCycles, (ulong)OperationCycles + 20));
			Assert.That (_cpu.ProgramMemory[0x3800], Is.EqualTo (0xffff));
		});
	}

	[Test (Description = "A host that moves the program counter off a halted SPM ends the halt: the page operation is over and interrupts are served again")]
	public void Moving_The_Program_Counter_Ends_The_Halt ()
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		_cpu.SetProgramWord (0x3800, 0x1234);
		Load (0x7e00, @"
			ldi r30, 0x00
			ldi r31, 0x70
			ldi r16, 0x03
			out 0x37, r16
			spm
			break
		");
		_cpu.Pc = 0x3f00;
		var decoder = new NativeLutDecoder ();
		decoder.RunUntil (_cpu, 1000);
		Assert.That (_cpu._haltedUntil, Is.Not.Zero, "halted in the erase");

		_cpu.Pc = 0x100;   // erased flash: a slide of instructions that do nothing
		decoder.RunUntil (_cpu, 1100);

		Assert.Multiple (() => {
			Assert.That (_cpu._haltedUntil, Is.Zero);
			Assert.That (_cpu.ProgramMemory[0x3800], Is.EqualTo (0xffff), "the operation was completed");
			Assert.That (_cpu.Mmio.Data[0x57] & 0x01, Is.Zero, "SPMEN is clear");
		});
	}

	// LPM at word `from` reads the byte at `target`, which holds 0x5A
	[TestCase (0xff, 0x0100, 0x7e10, 0x5a, TestName = "Lock bits unprogrammed: the application reads the boot section")]
	[TestCase (0xcf, 0x0100, 0x7e10, 0xff, TestName = "BLB12 programmed: LPM in the application section does not read the boot section")]
	[TestCase (0xcf, 0x0100, 0x0400, 0x5a, TestName = "BLB12 programmed: the application still reads itself")]
	[TestCase (0xcf, 0x3f00, 0x7e10, 0x5a, TestName = "BLB12 programmed: the boot section still reads itself")]
	[TestCase (0xcf, 0x3f00, 0x0400, 0x5a, TestName = "BLB12 programmed: the boot section still reads the application")]
	[TestCase (0xf7, 0x3f00, 0x0400, 0xff, TestName = "BLB02 programmed: LPM in the boot section does not read the application section")]
	[TestCase (0xf7, 0x0100, 0x7e10, 0x5a, TestName = "BLB02 programmed: the application still reads the boot section")]
	public void Boot_Lock_Bits_Restrict_Lpm (int lockBits, int from, int target, int expected)
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		_spm.LockBits = (byte)lockBits;
		_cpu.SetProgramByte (target, 0x5a);
		_cpu.SetProgramWord (from, 0x9104);       // lpm r16, Z
		_cpu.Mmio.Data[30] = (byte)target;
		_cpu.Mmio.Data[31] = (byte)(target >> 8);
		_cpu.Pc = (uint)from;

		new NativeLutDecoder ().Decode (_cpu);

		Assert.That (_cpu.Mmio.Data[16], Is.EqualTo (expected));
	}

	// "The start-up time is defined by the SUT and CKSEL Fuses": the tables of each datasheet's clock chapter
	[TestCase ("m328", 0xff, 16384, TestName = "ATmega328P, crystal, slowly rising power (the Uno): 16K CK")]
	[TestCase ("m328", 0xf7, 16384, TestName = "ATmega328P, full swing crystal: 16K CK")]
	[TestCase ("m328", 0xce, 258, TestName = "ATmega328P, ceramic resonator, fast rising power: 258 CK")]
	[TestCase ("m328", 0xee, 1024, TestName = "ATmega328P, ceramic resonator, BOD enabled: 1K CK")]
	[TestCase ("m328", 0xcf, 1024, TestName = "ATmega328P, ceramic resonator, slowly rising power: 1K CK")]
	[TestCase ("m328", 0x62, 6, TestName = "ATmega328P, internal RC as shipped: 6 CK")]
	[TestCase ("m328", 0xe0, 6, TestName = "ATmega328P, external clock: 6 CK")]
	[TestCase ("m328", 0xe4, 1024, TestName = "ATmega328P, 32 kHz crystal: 1K CK")]
	[TestCase ("m328", 0xe5, 32768, TestName = "ATmega328P, 32 kHz crystal, stable at start-up: 32K CK")]
	[TestCase ("t85", 0xe2, 6, TestName = "ATtiny85, internal RC: 6 CK")]
	[TestCase ("t85", 0xff, 16384, TestName = "ATtiny85, crystal: 16K CK")]
	[TestCase ("t85", 0xe6, 32768, TestName = "ATtiny85, 32 kHz crystal with SUT = 10: 32K CK")]
	[TestCase ("t85", 0xc6, 1024, TestName = "ATtiny85, 32 kHz crystal with SUT = 00: 1K CK")]
	[TestCase ("t85", 0xc1, 14 + 1024 + 64000, TestName = "ATtiny85, PLL clock at 16 MHz: 14CK + 1K CK + 4 ms")]
	[TestCase ("t85", 0xf1, 14 + 16384 + 1024000, TestName = "ATtiny85, PLL clock with SUT = 11: 14CK + 16K CK + 64 ms")]
	[TestCase ("t13", 0x7a, 6, TestName = "ATtiny13A: 6 CK")]
	public void Clock_Fuses_Set_The_StartUp_Time (string chip, int lowFuse, int cycles)
	{
		var config = chip switch {
			"m328" => SelfProgrammingPeripheral.Atmega328PConfig,
			"t85" => SelfProgrammingPeripheral.Attiny85Config,
			_ => SelfProgrammingPeripheral.Attiny13Config,
		};
		Build (config, chip == "m328" ? 0x4000 : 0x1000);

		_spm.LowFuse = (byte)lowFuse;

		Assert.That (_cpu.OscillatorStartUpCycles, Is.EqualTo (cycles));
	}

	[Test (Description = "While the RWW section is busy an LPM of it reads 0xFF whatever the unused bits of Z are: the address wraps before the section is looked at")]
	public void Rww_Busy_Lpm_With_A_Wrapped_Address ()
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		_cpu.SetProgramByte (0x20, 0x5a);
		Load (0x7e00, @"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			out 0x37, r16
			spm               ; erases the page at 0x0100: the RWW section is busy and the CPU runs on
			ldi r30, 0x20
			ldi r31, 0x80     ; Z = 0x8020: byte 0x20, with Z15 set
			lpm r20, Z
			ldi r31, 0x00
			lpm r21, Z
			break
		");
		_cpu.Pc = 0x3f00;

		RunToBreak (new NativeLutDecoder (), 20);

		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[21], Is.EqualTo (0xff), "Z = 0x0020");
			Assert.That (_cpu.Mmio.Data[20], Is.EqualTo (0xff), "Z = 0x8020 is the same byte");
		});
	}

	[Test (Description = "The megas' lock bits start unprogrammed, as on a chip programmed without its boot loader: nothing is restricted until the host programs them")]
	public void Lock_Bits_Start_Unprogrammed ()
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		Assert.Multiple (() => {
			Assert.That (_spm.LockBits, Is.EqualTo (0xff));
			Assert.That (_spm.InterruptsDisabledAt (0x3f00), Is.False);
			Assert.That (_cpu._lpmRedirect, Is.False, "LPM stays on its short path");
		});
	}

	[Test (Description = "BLBSET with SPM programs the lock bits cleared in R0; BLB11 programmed blocks writes to the boot section")]
	public void Boot_Lock_Bits_Are_Set_By_Spm_And_Protect_The_Boot_Section ()
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		_spm.LockBits = 0xff;
		for (var i = 0; i < 64; i++) _cpu.SetProgramWord (0x3fc0 + i, 0x1234);
		Load (0x7e00, @"
			ldi r16, 0xef
			mov r0, r16
			ldi r16, 0x09
			out 0x37, r16
			spm
		wait_lock:
			in r17, 0x37
			sbrc r17, 0
			rjmp wait_lock
			ldi r30, 0x80
			ldi r31, 0x7f
			ldi r16, 0x03
			out 0x37, r16
			spm
			ldi r30, 0x01
			ldi r31, 0x00
			ldi r16, 0x09
			out 0x37, r16
			lpm r24, Z
			break
		");
		_cpu.Pc = 0x3f00;

		RunToBreak (new NativeLutDecoder ());

		Assert.Multiple (() => {
			Assert.That (_spm.LockBits, Is.EqualTo (0xef));
			Assert.That (_cpu.Mmio.Data[24], Is.EqualTo (0xef));
			Assert.That (_cpu.Cycles, Is.GreaterThan ((ulong)OperationCycles), "the lock bit write takes the programming time");
			for (var i = 0; i < 64; i++) Assert.That (_cpu.ProgramMemory[0x3fc0 + i], Is.EqualTo (0x1234), $"word {i}");
		});
	}

	private const string ReadConfiguration = @"
		ldi r16, 0x21
		ldi r31, 0
		ldi r30, 0
		out 0x37, r16
		lpm r2, Z
		ldi r30, 1
		out 0x37, r16
		lpm r3, Z
		ldi r30, 2
		out 0x37, r16
		lpm r4, Z
		ldi r30, 4
		out 0x37, r16
		lpm r5, Z
		ldi r16, 0x09
		ldi r30, 0
		out 0x37, r16
		lpm r6, Z
		ldi r30, 1
		out 0x37, r16
		lpm r7, Z
		ldi r30, 2
		out 0x37, r16
		lpm r8, Z
		ldi r30, 3
		out 0x37, r16
		lpm r9, Z
		ldi r30, 0
		out 0x37, r16
		nop
		nop
		nop
		lpm r10, Z
		break
	";

	private static IEnumerable<TestCaseData> Chips ()
	{
		yield return new TestCaseData (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000,
			new byte[] { 0x1e, 0x80, 0x95, 0x0f, 0xff, 0xff, 0xfd, 0xdf }).SetArgDisplayNames ("ATmega328P");
		yield return new TestCaseData (SelfProgrammingPeripheral.Atmega2560Config, 0x20000,
			new byte[] { 0x1e, 0x80, 0x98, 0x01, 0xff, 0xff, 0xfd, 0xd9 }).SetArgDisplayNames ("ATmega2560");
		yield return new TestCaseData (SelfProgrammingPeripheral.Attiny85Config, 0x1000,
			new byte[] { 0x1e, 0x80, 0x93, 0x0b, 0xe2, 0xff, 0xff, 0xdf }).SetArgDisplayNames ("ATtiny85");
		yield return new TestCaseData (SelfProgrammingPeripheral.Attiny24Config, 0x400,
			new byte[] { 0x1e, 0x80, 0x91, 0x0b, 0xe2, 0xff, 0xff, 0xdf }).SetArgDisplayNames ("ATtiny24");
		yield return new TestCaseData (SelfProgrammingPeripheral.Attiny44Config, 0x800,
			new byte[] { 0x1e, 0x80, 0x92, 0x07, 0xe2, 0xff, 0xff, 0xdf }).SetArgDisplayNames ("ATtiny44");
		yield return new TestCaseData (SelfProgrammingPeripheral.Attiny84Config, 0x1000,
			new byte[] { 0x1e, 0x80, 0x93, 0x0c, 0xe2, 0xff, 0xff, 0xdf }).SetArgDisplayNames ("ATtiny84");
	}

	[TestCaseSource (nameof (Chips))]
	[Description ("LPM within three cycles of SIGRD|SPMEN reads the signature row, of BLBSET|SPMEN the fuses and lock bits; later it reads flash")]
	public void Lpm_Reads_The_Signature_Fuses_And_Lock_Bits (SelfProgrammingConfig config, int flashWords, byte[] expected)
	{
		Build (config, flashWords);
		Load (0, ReadConfiguration);

		RunToBreak (new NativeLutDecoder (), 100);

		var read = Enumerable.Range (2, 8).Select (r => _cpu.Mmio.Data[r]).ToArray ();
		Assert.Multiple (() => {
			Assert.That (read, Is.EqualTo (expected), "sig 1, calibration, sig 2, sig 3, low fuse, lock bits, extended fuse, high fuse");
			Assert.That (_cpu.Mmio.Data[10], Is.EqualTo (_cpu.ProgBytes[0]), "an LPM four cycles after the write reads flash");
			Assert.That (_cpu._lpmRedirect, Is.False);
		});
	}

	[Test (Description = "Fuses and the signature row are host settable")]
	public void Host_Sets_The_Configuration_Memory ()
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		_spm.LowFuse = 0xf7;
		_spm.HighFuse = 0xde;
		_spm.SignatureRow[1] = 0x9c;
		Load (0, ReadConfiguration);
		_cpu.Pc = 0;

		RunToBreak (new NativeLutDecoder (), 100);

		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[3], Is.EqualTo (0x9c));
			Assert.That (_cpu.Mmio.Data[6], Is.EqualTo (0xf7));
			Assert.That (_cpu.Mmio.Data[9], Is.EqualTo (0xde));
			Assert.That (SelfProgrammingPeripheral.Atmega328PConfig.SignatureRow[1], Is.EqualTo (0x80), "the shared config is not changed");
		});
	}

	[TestCase (0xdf, 0x0000)]
	[TestCase (0xde, 0x3f00)]
	[TestCase (0xdc, 0x3e00)]
	[TestCase (0xda, 0x3c00)]
	[TestCase (0xd8, 0x3800)]
	[Description ("BOOTRST programmed makes a reset start at the boot section, whose size BOOTSZ1:0 selects")]
	public void Reset_Starts_At_The_Boot_Section_When_Bootrst_Is_Programmed (int highFuse, int resetAddress)
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		_spm.HighFuse = (byte)highFuse;
		_cpu.Pc = 0x123;

		_cpu.Reset ();

		Assert.That (_cpu.Pc, Is.EqualTo ((uint)resetAddress));
	}

	[Test (Description = "ATmega2560 with BOOTSZ = 00 and BOOTRST programmed resets to word 0x1F000")]
	public void Mega2560_Boot_Reset_Address ()
	{
		Build (SelfProgrammingPeripheral.Atmega2560Config, 0x20000);
		_spm.HighFuse = 0xd8;

		_cpu.Reset ();

		Assert.That (_cpu.Pc, Is.EqualTo (0x1f000u));
	}

	// SPM ready is pending as soon as SPMIE is set (SPMEN is clear); its vector is word 0x32,
	// or 0x3F32 with IVSEL. Each vector leaves its mark in r20.
	private void LoadVectors ()
	{
		Load (0x0064, "ldi r20, 0xa0\nbreak");
		Load (0x7e64, "ldi r20, 0xb0\nbreak");
	}

	[Test (Description = "IVCE then IVSEL within four cycles moves the vectors to the boot section, and no interrupt runs in between")]
	public void Ivsel_Moves_The_Vectors_To_The_Boot_Section ()
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		LoadVectors ();
		Load (0, @"
			sei
			ldi r16, 0x80
			ldi r17, 0x01
			ldi r18, 0x02
			out 0x35, r17
			out 0x37, r16
			out 0x35, r18
			nop
			nop
			break
		");

		RunToBreak (new NativeLutDecoder (), 100);

		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[20], Is.EqualTo (0xb0));
			Assert.That (_cpu.Mmio.Data[0x55], Is.EqualTo (0x02), "IVSEL set, IVCE cleared");
		});
	}

	[TestCase ("out 0x35, r17\nnop\nnop\nnop\nnop\nout 0x35, r18", TestName = "IVSEL written five cycles after IVCE is ignored")]
	[TestCase ("out 0x35, r18", TestName = "IVSEL written without IVCE is ignored")]
	public void Ivsel_Needs_The_Timed_Sequence (string sequence)
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		LoadVectors ();
		Load (0, $"ldi r16, 0x80\nldi r17, 0x01\nldi r18, 0x02\n{sequence}\nsei\nout 0x37, r16\nnop\nnop\nbreak");

		RunToBreak (new NativeLutDecoder (), 100);

		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[20], Is.EqualTo (0xa0));
			Assert.That (_cpu.Mmio.Data[0x55], Is.Zero);
		});
	}

	[Test (Description = "A reset moves the vectors back to the application section")]
	public void Reset_Clears_Ivsel ()
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		_cpu.WriteData (0x55, 0x01);
		_cpu.WriteData (0x55, 0x02);
		Assert.That (_cpu._vectorBase, Is.EqualTo (0x3f00u));

		_cpu.Reset ();

		Assert.That (_cpu._vectorBase, Is.Zero);
	}

	private const string TinyWritePage0x100 = @"
		ldi r30, 0x00
		ldi r31, 0x01
		ldi r16, 0x03
		out 0x37, r16
		spm
		ldi r18, 32
		clr r20
	fill:
		mov r0, r20
		ldi r16, 0x5a
		mov r1, r16
		ldi r16, 0x01
		out 0x37, r16
		spm
		adiw r30, 2
		inc r20
		dec r18
		brne fill
		ldi r30, 0x00
		ldi r31, 0x01
		ldi r16, 0x05
		out 0x37, r16
		spm
		break
	";

	[TestCase (0xfe, true, TestName = "ATtiny85 with SELFPRGEN programmed writes a 64-byte page from anywhere, halting the CPU")]
	[TestCase (0xff, false, TestName = "ATtiny85 with SELFPRGEN unprogrammed ignores SPM")]
	public void Attiny85_Self_Programming (int extendedFuse, bool writes)
	{
		Build (SelfProgrammingPeripheral.Attiny85Config, 0x1000, 8_000_000);
		_spm.ExtendedFuse = (byte)extendedFuse;
		for (var i = 0; i < 32; i++) _cpu.SetProgramWord (0x80 + i, 0x1111);
		_cpu.SetProgramWord (0xa0, 0x2222);
		Load (0x0400, TinyWritePage0x100);
		_cpu.Pc = 0x200;

		RunToBreak (new NativeLutDecoder (), 1000);

		Assert.Multiple (() => {
			for (var i = 0; i < 32; i++)
				Assert.That (_cpu.ProgramMemory[0x80 + i], Is.EqualTo (writes ? 0x5a00 | i : 0x1111), $"word {i}");
			Assert.That (_cpu.ProgramMemory[0xa0], Is.EqualTo (0x2222), "the next page is untouched");
			if (writes) Assert.That (_cpu.Cycles, Is.GreaterThan (2UL * 32800), "halted for both operations");
			else Assert.That (_cpu.Cycles, Is.LessThan (1000UL));
		});
	}

	[Test (Description = "ATmega2560: RAMPZ:Z addresses a 256-byte page above 128 KB")]
	public void Mega2560_Writes_A_Page_Through_Rampz ()
	{
		Build (SelfProgrammingPeripheral.Atmega2560Config, 0x20000);
		Load (0x3e000, @"
			ldi r16, 0x02
			out 0x3b, r16
			clr r30
			clr r31
			ldi r16, 0x03
			out 0x37, r16
			spm
		wait_erase:
			in r17, 0x37
			sbrc r17, 0
			rjmp wait_erase
			ldi r18, 128
			clr r20
		fill:
			mov r0, r20
			mov r1, r20
			com r1
			ldi r16, 0x01
			out 0x37, r16
			spm
			adiw r30, 2
			inc r20
			dec r18
			brne fill
			clr r30
			clr r31
			ldi r16, 0x05
			out 0x37, r16
			spm
		wait_write:
			in r17, 0x37
			sbrc r17, 0
			rjmp wait_write
			ldi r16, 0x11
			out 0x37, r16
			spm
			break
		");
		_cpu.Pc = _spm.BootStart;

		RunToBreak (new NativeLutDecoder ());

		Assert.Multiple (() => {
			Assert.That (_spm.BootStart, Is.EqualTo (0x1f000u));
			for (var i = 0; i < 128; i++)
				Assert.That (_cpu.ProgramMemory[0x10000 + i], Is.EqualTo ((~i & 0xff) << 8 | i), $"word {i}");
			Assert.That (_cpu.ProgramMemory[0x10080], Is.Zero, "the next page is untouched");
		});
	}

	[Test (Description = "The SPM ready interrupt is a level: it is pending while SPMIE is set and SPMEN is clear")]
	public void Spm_Ready_Interrupt_Follows_Spmen ()
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		_cpu.WriteData (SPMCSR, 0x81);
		Assert.That (_cpu._nextInterrupt, Is.EqualTo (-1), "SPMEN set: not pending");

		_cpu.Cycles += 10;
		_cpu.Tick ();

		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[SPMCSR], Is.EqualTo (0x80), "SPMEN cleared four cycles after the write");
			Assert.That (_cpu._nextInterrupt, Is.EqualTo (0x32));
		});
	}

	[TestCaseSource (nameof (Decoders))]
	[Description ("SPM Z+ is an AVRxm/AVRxt instruction: a classic core refuses it")]
	public void Classic_Core_Refuses_Spm_Z_Plus (IInstructionDecoder decoder)
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		_cpu.SetProgramWord (0, 0x95f8);

		Assert.Throws<AvrUnsupportedInstructionException> (() => decoder.Decode (_cpu));
	}

	[Test (Description = "ATtiny13A: SPMCSR bits 7:5 are reserved, so 0x21 arms no signature read and LPM reads flash; RFLB reads the fuses")]
	public void Attiny13_Reads_Fuses_But_Not_The_Signature_Row ()
	{
		Build (SelfProgrammingPeripheral.Attiny13Config, 0x200, 9_600_000);
		Load (0, ReadConfiguration);

		RunToBreak (new NativeLutDecoder (), 100);

		Assert.Multiple (() => {
			Assert.That (Enumerable.Range (2, 4).Select (r => _cpu.Mmio.Data[r]),
				Is.EqualTo (new[] { 0, 1, 2, 4 }.Select (z => _cpu.ProgBytes[z])), "flash bytes at Z = 0, 1, 2, 4");
			Assert.That (Enumerable.Range (6, 4).Select (r => _cpu.Mmio.Data[r]),
				Is.EqualTo (new byte[] { 0x7a, 0xff, 0xff, 0xff }), "low fuse, lock bits, (no extended fuse), high fuse");
		});
	}

	[TestCase (0xef, true, TestName = "ATtiny13 with SELFPRGEN (high fuse bit 4) programmed writes a 32-byte page")]
	[TestCase (0xfe, false, TestName = "ATtiny13 ignores SPM with SELFPRGEN unprogrammed, whatever the other fuses")]
	public void Attiny13_Self_Programming (int highFuse, bool writes)
	{
		Build (SelfProgrammingPeripheral.Attiny13Config, 0x1000, 9_600_000);
		_spm.HighFuse = (byte)highFuse;
		for (var i = 0; i < 32; i++) _cpu.SetProgramWord (0x80 + i, 0x1111);
		Load (0x0400, TinyWritePage0x100);
		_cpu.Pc = 0x200;

		RunToBreak (new NativeLutDecoder (), 1000);

		Assert.Multiple (() => {
			for (var i = 0; i < 16; i++)
				Assert.That (_cpu.ProgramMemory[0x80 + i], Is.EqualTo (writes ? 0x5a00 | i : 0x1111), $"word {i}");
			Assert.That (_cpu.ProgramMemory[0x90], Is.EqualTo (0x1111), "a page is 16 words: the next one is untouched");
		});
	}

	private static IEnumerable<TestCaseData> Calibrated ()
	{
		yield return new TestCaseData (SelfProgrammingPeripheral.Atmega328PConfig, 0x66).SetArgDisplayNames ("ATmega328P");
		yield return new TestCaseData (SelfProgrammingPeripheral.Atmega2560Config, 0x66).SetArgDisplayNames ("ATmega2560");
		yield return new TestCaseData (SelfProgrammingPeripheral.Attiny85Config, 0x51).SetArgDisplayNames ("ATtiny85");
		yield return new TestCaseData (SelfProgrammingPeripheral.Attiny13Config, 0x51).SetArgDisplayNames ("ATtiny13");
		yield return new TestCaseData (SelfProgrammingPeripheral.Attiny84Config, 0x51).SetArgDisplayNames ("ATtiny84");
	}

	[TestCaseSource (nameof (Calibrated))]
	[Description ("\"During reset, this byte is automatically written into the OSCCAL Register\": the calibration byte of the signature row")]
	public void Reset_Loads_Osccal_From_The_Calibration_Byte (SelfProgrammingConfig config, int osccal)
	{
		_cpu = new AvrCpu (new ushort[0x20000], 8192) { RamStart = 0x200 };
		_spm = new SelfProgrammingPeripheral (_cpu, config);
		Assert.That (_cpu.Mmio.Data[osccal], Is.EqualTo (config.SignatureRow[1]), "at power-on");

		_spm.SignatureRow[1] = 0x9c;
		_cpu.Mmio.Data[osccal] = 0x12;
		_cpu.Reset ();

		Assert.That (_cpu.Mmio.Data[osccal], Is.EqualTo (0x9c));
	}

	[TestCase ("ATtiny85", 0x62, 8)]
	[TestCase ("ATtiny85", 0xe2, 1)]
	[TestCase ("ATmega328P", 0x7f, 8)]
	[TestCase ("ATtiny13", 0x6a, 8)]
	[TestCase ("ATtiny13", 0xfa, 1)]
	[Description ("\"The CKDIV8 Fuse determines the initial value of the CLKPS bits ... If CKDIV8 is programmed, CLKPS bits are reset to 0011\"")]
	public void Ckdiv8_Fuse_Sets_The_Reset_Value_Of_Clkpr (string chip, int lowFuse, int factor)
	{
		var (config, clkpr) = chip switch {
			"ATtiny85" => (SelfProgrammingPeripheral.Attiny85Config, ClockPeripheral.AttinyClockConfig),
			"ATtiny13" => (SelfProgrammingPeripheral.Attiny13Config, ClockPeripheral.AttinyClockConfig),
			_ => (SelfProgrammingPeripheral.Atmega328PConfig, ClockPeripheral.ClockConfig),
		};
		_cpu = new AvrCpu (new ushort[0x4000], 2048) { RamStart = 0x100 };
		var clock = new ClockPeripheral (_cpu, 8_000_000, clkpr);
		_spm = new SelfProgrammingPeripheral (_cpu, config);
		Assert.That (clock.Prescaler, Is.EqualTo (1), "the preset fuses leave CKDIV8 unprogrammed");

		_spm.LowFuse = (byte)lowFuse;
		Assert.That (clock.Prescaler, Is.EqualTo (factor), "a new fuse value applies as at power-on");

		_cpu.Mmio.Data[clkpr.CLKPR] = 0;
		_cpu.WriteData (clkpr.CLKPR, 0x80);
		_cpu.WriteData (clkpr.CLKPR, 0x01);
		_cpu.Reset ();

		Assert.Multiple (() => {
			Assert.That (clock.Prescaler, Is.EqualTo (factor));
			Assert.That (_cpu.Mmio.Data[clkpr.CLKPR], Is.EqualTo (factor == 8 ? 3 : 0));
			Assert.That (clock.Frequency, Is.EqualTo (8_000_000 / factor));
		});
	}

	[Test (Description = "A config whose low fuse programs CKDIV8 starts the clock divided by 8")]
	public void Ckdiv8_Programmed_At_Power_On ()
	{
		_cpu = new AvrCpu (new ushort[0x1000], 512) { RamStart = 0x60 };
		var clock = new ClockPeripheral (_cpu, 8_000_000, ClockPeripheral.AttinyClockConfig);
		var factory = new SelfProgrammingConfig {
			Spmcsr = 0x57, Eecr = 0x3c, PageBytes = 64, LowFuse = 0x62, HighFuse = 0xdf, ExtendedFuse = 0xff,
			LockBits = 0xff, SignatureRow = [0x1e, 0x80, 0x93, 0x80, 0x0b],
		};

		_spm = new SelfProgrammingPeripheral (_cpu, factory);

		Assert.That (clock.Frequency, Is.EqualTo (1_000_000));
	}

	// Tries to turn the watchdog off with the timed sequence and to select interrupt mode, then waits
	private const string DisableWatchdog = @"
		ldi r16, 0x18
		sts 0x60, r16
		ldi r16, 0x40
		sts 0x60, r16
		lds r20, 0x60
		break
	";

	[TestCase (0xcf, true, TestName = "WDTON programmed: the watchdog runs from power-on in system reset mode and cannot be turned off")]
	[TestCase (0xdf, false, TestName = "WDTON unprogrammed: the timed sequence turns the watchdog off")]
	public void Wdton_Forces_The_Watchdog_On_In_System_Reset_Mode (int highFuse, bool alwaysOn)
	{
		_cpu = new AvrCpu (new ushort[0x4000], 2048) { RamStart = 0x100 };
		var clock = new ClockPeripheral (_cpu, 16_000_000, ClockPeripheral.ClockConfig);
		var watchdog = new WatchdogPeripheral (_cpu, WatchdogPeripheral.WatchdogConfig, clock);
		_spm = new SelfProgrammingPeripheral (_cpu, SelfProgrammingPeripheral.Atmega328PConfig);
		_spm.HighFuse = (byte)highFuse;
		Assert.That (watchdog.Enabled, Is.EqualTo (alwaysOn), "WDT initial state");
		Load (0, DisableWatchdog);
		_cpu.Mmio.Data[0x54] = 0;

		RunToBreak (new NativeLutDecoder (), 100);
		Assert.That (_cpu.Mmio.Data[20], Is.EqualTo (alwaysOn ? 0x08 : 0x40), "WDE and WDIE are locked to 1 and 0");

		_cpu.SetProgramWord ((int)_cpu.Pc, 0xcfff);
		_cpu.Cycles += 300_000;
		_cpu.Tick ();

		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[0x54] & 0x08, Is.EqualTo (alwaysOn ? 0x08 : 0), "WDRF: the 16 ms time-out reset the chip");
			if (alwaysOn) Assert.That (watchdog.Enabled, Is.True, "still on after its own reset");
		});
	}

	[Test (Description = "ATtiny13: WDTON is low fuse bit 5")]
	public void Attiny13_Wdton_Is_In_The_Low_Fuse ()
	{
		_cpu = new AvrCpu (new ushort[0x200], 64) { RamStart = 0x60 };
		var clock = new ClockPeripheral (_cpu, 9_600_000, ClockPeripheral.AttinyClockConfig);
		var watchdog = new WatchdogPeripheral (_cpu, WatchdogPeripheral.Tiny13WatchdogConfig, clock);
		_spm = new SelfProgrammingPeripheral (_cpu, SelfProgrammingPeripheral.Attiny13Config);

		_spm.HighFuse = 0xef;
		Assert.That (watchdog.Enabled, Is.False, "high fuse bit 4 is SELFPRGEN here");
		_spm.LowFuse = 0x5a;
		Assert.Multiple (() => {
			Assert.That (watchdog.Enabled, Is.True);
			Assert.That (_cpu.Mmio.Data[0x41], Is.EqualTo (0x08));
		});
	}

	[TestCase (0xff, false, 0x3f00, false)]
	[TestCase (0xcf, false, 0x3f00, true)]
	[TestCase (0xdf, false, 0x3f00, true)]
	[TestCase (0xef, false, 0x3f00, false)]
	[TestCase (0xcf, false, 0x0100, false)]
	[TestCase (0xcf, true, 0x3f00, false)]
	[TestCase (0xf3, true, 0x0100, true)]
	[TestCase (0xf7, true, 0x0100, true)]
	[TestCase (0xfb, true, 0x0100, false)]
	[TestCase (0xf3, true, 0x3f00, false)]
	[TestCase (0xf3, false, 0x0100, false)]
	[Description ("BLB0/BLB1 modes 3 and 4: interrupts are disabled while executing from the section the vectors are not in")]
	public void Boot_Lock_Bits_Disable_Interrupts (int lockBits, bool ivsel, int pc, bool disabled)
	{
		Build (SelfProgrammingPeripheral.Atmega328PConfig, 0x4000);
		_spm.LockBits = (byte)lockBits;
		if (ivsel) {
			_cpu.WriteData (0x55, 0x01);
			_cpu.WriteData (0x55, 0x02);
		}

		Assert.That (_spm.InterruptsDisabledAt ((uint)pc), Is.EqualTo (disabled));
	}

	[Test (Description = "A part without a boot section has no boot lock bits")]
	public void Attiny_Boot_Lock_Bits_Never_Disable_Interrupts ()
	{
		Build (SelfProgrammingPeripheral.Attiny85Config, 0x1000);
		_spm.LockBits = 0xc0;

		Assert.That (_spm.InterruptsDisabledAt (0), Is.False);
	}
}
