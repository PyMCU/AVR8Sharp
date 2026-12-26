using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P (DS40002061B) 27.8.12, Table 27-6, and 27.8.8, by firmware on a 16 MHz clock at the calibration byte:
/// how long a page erase, a page write and a lock bit write keep SPMEN set or the CPU halted, and an EEPROM write
/// started by firmware that blocks the SPM and the fuse read.
/// </summary>
[TestFixture]
public class Mega328Audit5BootProgrammingTimeTests
{
	private const ushort Break = 0x9598;
	// Table 27-6: 3.7 ms and 4.5 ms at 16 MHz
	private const long Min = 59_200, Max = 72_000;
	private AvrCpu _cpu = null!;
	private SelfProgrammingPeripheral _spm = null!;

	[SetUp]
	public void Build ()
	{
		_cpu = new AvrCpu (new ushort[0x4000], 2048);
		_ = new ClockPeripheral (_cpu, 16_000_000, ClockPeripheral.ClockConfig);
		_ = new EepromPeripheral (_cpu, new EepromMemoryBackend (1024), EepromPeripheral.EepromConfig);
		_spm = new SelfProgrammingPeripheral (_cpu, SelfProgrammingPeripheral.Atmega328PConfig);
		for (var i = 0; i < 0x3f00; i++) _cpu.ProgramMemory[i] = 0x1234;
	}

	// Runs to the BREAK; returns the cycle at which the instruction at word address `mark` started
	private ulong Run (string source, int mark = -1)
	{
		new AsmProgram (source).Compile ().Program.CopyTo (_cpu.ProgBytes[0x7e00..]);
		_cpu.Pc = 0x3f00;
		_cpu.SleepLimit = ulong.MaxValue;
		var decoder = new NativeLutDecoder ();
		ulong marked = 0;
		for (var i = 0; i < 2_000_000; i++) {
			if (_cpu.ProgramMemory[_cpu.Pc] == Break) return marked;
			if (_cpu.Pc == mark && marked == 0) marked = _cpu.Cycles;
			decoder.Decode (_cpu);
			_cpu.Tick ();
		}
		Assert.Fail ("no BREAK");
		return 0;
	}

	// The SPM is the fifth instruction (word 0x3F04); the loop after it reads SPMEN until it clears
	[TestCase (0x03, 0x01, TestName = "Page erase of the RWW section")]
	[TestCase (0x05, 0x01, TestName = "Page write of the RWW section")]
	[TestCase (0x03, 0x70, TestName = "Page erase of the NRWW section (CPU halted)")]
	[TestCase (0x09, 0x01, TestName = "Lock bit write")]
	[Description ("27.8.12: \"The calibrated RC Oscillator is used to time Flash accesses\"; Table 27-6, \"Flash write (Page Erase, Page Write, and write Lock bits by SPM)\": min 3.7 ms, max 4.5 ms, \"per individual operation\"; 27.9.1 SPMEN: \"During Page Erase and Page Write, the SPMEN bit remains high until the operation is completed\". From the SPM to the first IN that reads SPMEN cleared, between 59,200 and 72,000 cycles of 16 MHz")]
	public void A_Flash_Write_Lasts_Between_3_7_And_4_5_Ms (int command, int zh)
	{
		var spmAt = Run ($@"
			ldi r30, 0x00
			ldi r31, 0x{zh:X2}
			ldi r16, 0x{command:X2}
			out 0x37, r16
			spm
		wait:
			in r17, 0x37
			sbrc r17, 0
			rjmp wait
			break", 0x3f04);
		var elapsed = (long)(_cpu.Cycles - spmAt);
		Assert.That (elapsed, Is.InRange (Min, Max));
	}

	[Test (Description = "27.4: \"When erasing or writing a page located inside the NRWW section, the CPU is halted during the entire operation\"; Table 27-6: 3.7 ms to 4.5 ms. The instruction after an NRWW page write starts between 59,200 and 72,000 cycles after the SPM, and SPMEN reads zero there")]
	public void An_Nrww_Page_Write_Halts_For_The_Programming_Time ()
	{
		var spmAt = Run (@"
			ldi r30, 0x00
			ldi r31, 0x70
			ldi r16, 0x05
			out 0x37, r16
			spm
			in r20, 0x37
			break", 0x3f04);
		var resumed = _cpu.Cycles - 1;
		Assert.Multiple (() => {
			Assert.That ((long)(resumed - spmAt), Is.InRange (Min, Max), "the IN after the SPM starts after the write");
			Assert.That (_cpu.Mmio.Data[20] & 0x01, Is.Zero, "SPMEN cleared when the CPU runs again");
		});
	}

	[Test (Description = "27.8.8: \"Note that an EEPROM write operation will block all software programming to Flash. Reading the Fuses and Lock bits from software will also be prevented during the EEPROM write operation\": during an EEPROM write started by firmware (EEMPE, then EEPE), a page erase and a lock bit read are refused; after EEPE clears, both work")]
	public void A_Firmware_Eeprom_Write_Blocks_Spm_And_The_Lock_Bit_Read ()
	{
		_cpu.ProgramMemory[0] = 0x2222;
		Run (@"
			clr r16
			out 0x22, r16
			out 0x21, r16
			out 0x20, r16
			sbi 0x1f, 2
			sbi 0x1f, 1
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			out 0x37, r16
			spm
			in r20, 0x37
			ldi r30, 0x01
			ldi r31, 0x00
			ldi r16, 0x09
			out 0x37, r16
			lpm r21, Z
			in r22, 0x1f
		ee:
			sbic 0x1f, 1
			rjmp ee
			ldi r16, 0x09
			out 0x37, r16
			lpm r23, Z
			break");
		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[22] & 0x02, Is.EqualTo (0x02), "the EEPROM write was still in progress");
			Assert.That (_cpu.Mmio.Data[20], Is.Zero, "SPMCSR not written");
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0x1234), "no erase");
			Assert.That (_cpu.Mmio.Data[21], Is.EqualTo (0x22), "LPM read the flash, not the lock bits");
			Assert.That (_cpu.Mmio.Data[23], Is.EqualTo (0xff), "after the EEPROM write the lock bits read");
		});
	}
}
