using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The EEPROM while the CPU writes the flash, on the megas, whose CPU runs on during a page operation of the RWW
/// section. ATmega328P 8.6.3 EECR: "The EEPROM can not be programmed during a CPU write to the Flash memory" (the
/// ATmega2560 9.2.1.3 has the same sentence).
/// </summary>
[TestFixture]
public class EepromSelfProgrammingTests
{
	private const ushort Break = 0x9598;
	private const int EECR = 0x3f, EEPE = 2, EERIE = 8;

	private AvrCpu _cpu = null!;
	private SelfProgrammingPeripheral _spm = null!;
	private EepromMemoryBackend _eeprom = null!;

	private void Build (bool mega2560 = false)
	{
		_cpu = new AvrCpu (new ushort[mega2560 ? 0x20000 : 0x4000], 8192);
		_ = new ClockPeripheral (_cpu, 16_000_000, ClockPeripheral.ClockConfig);
		_eeprom = new EepromMemoryBackend (mega2560 ? 4096u : 1024u);
		_ = new EepromPeripheral (_cpu, _eeprom, mega2560 ? EepromPeripheral.Mega2560EepromConfig : EepromPeripheral.EepromConfig);
		_spm = new SelfProgrammingPeripheral (_cpu, mega2560 ? SelfProgrammingPeripheral.Atmega2560Config : SelfProgrammingPeripheral.Atmega328PConfig);
	}

	private void Load (string source)
	{
		new AsmProgram (source).Compile ().Program.CopyTo (_cpu.ProgBytes[((int)_spm.BootStart * 2)..]);
		_cpu.Pc = _spm.BootStart;
	}

	private void Run (int instructions)
	{
		var decoder = new SwitchDecoder ();
		_cpu.SleepLimit = ulong.MaxValue;
		for (var i = 0; i < instructions && _cpu.ProgramMemory[_cpu.Pc] != Break; i++) {
			decoder.Decode (_cpu);
			_cpu.Tick ();
		}
	}

	// A boot section routine starts a page erase in the RWW section, during which the CPU runs on
	private const string StartRwwErase = @"
		cli
		ldi r30, 0x00
		ldi r31, 0x01
		ldi r16, 0x03
		out 0x37, r16
		spm
	";

	private const string WaitForTheErase = @"
	wait:
		in r17, 0x37
		sbrc r17, 0
		rjmp wait
		break
	";

	[TestCase (false, TestName = "EepromIsNotProgrammedDuringAFlashWrite(ATmega328P)")]
	[TestCase (true, TestName = "EepromIsNotProgrammedDuringAFlashWrite(ATmega2560)")]
	[Description ("\"The EEPROM can not be programmed during a CPU write to the Flash memory\": the EEMPE/EEPE sequence during an RWW page erase programs nothing, and EEPE reads zero, as when EEPE is set with EEMPE zero")]
	public void EepromIsNotProgrammedDuringAFlashWrite (bool mega2560)
	{
		Build (mega2560);
		Load (StartRwwErase + @"
		ldi r16, 5
		out 0x21, r16
		ldi r16, 0x42
		out 0x20, r16
		sbi 0x1f, 2
		sbi 0x1f, 1
		in r18, 0x1f
		" + WaitForTheErase);
		Run (200_000);
		Assert.That (_cpu.ProgramMemory[_cpu.Pc], Is.EqualTo (Break), "the erase finished");
		_cpu.Cycles += 200_000;
		_cpu.Tick ();
		Assert.Multiple (() => {
			Assert.That (_eeprom.ReadMemory (5), Is.EqualTo (0xff), "nothing programmed");
			Assert.That (_cpu.Mmio.Data[18] & EEPE, Is.Zero, "EEPE after the refused write");
		});
	}

	[Test (Description = "Once the flash write is over, the same sequence programs the EEPROM")]
	public void EepromIsProgrammedAfterTheFlashWrite ()
	{
		Build ();
		Load (StartRwwErase + @"
	wait:
		in r17, 0x37
		sbrc r17, 0
		rjmp wait
		ldi r16, 5
		out 0x21, r16
		ldi r16, 0x42
		out 0x20, r16
		sbi 0x1f, 2
		sbi 0x1f, 1
		break
		");
		Run (200_000);
		_cpu.Cycles += 200_000;
		_cpu.Tick ();
		Assert.That (_eeprom.ReadMemory (5), Is.EqualTo (0x42));
	}
}
