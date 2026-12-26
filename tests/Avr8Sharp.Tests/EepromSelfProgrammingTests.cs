using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The EEPROM while the CPU writes the flash, on the megas, whose CPU runs on during a page operation of the RWW
/// section. ATmega328P 8.6.3 EECR: "The EEPROM can not be programmed during a CPU write to the Flash memory" (the
/// ATmega2560 9.2.1.3 has the same sentence) and, of EERIE, "The interrupt will not be generated during EEPROM write
/// or SPM" (the ATmega2560's EERIE says only "The EEPROM Ready interrupt generates a constant interrupt when EEPE is
/// cleared").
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

	[Test (Description = "ATmega328P 8.6.3 EECR, EERIE: \"The interrupt will not be generated during EEPROM write or SPM\": with EERIE and I set during an RWW page erase, EE READY waits for the end of the erase")]
	public void EeReadyIsNotGeneratedDuringSpm ()
	{
		Build ();
		Load (StartRwwErase + @"
		sbi 0x1f, 3
		sei
		" + WaitForTheErase);
		var decoder = new SwitchDecoder ();
		_cpu.SleepLimit = ulong.MaxValue;
		ulong servedAt = 0;
		for (var i = 0; i < 200_000 && servedAt == 0; i++) {
			decoder.Decode (_cpu);
			_cpu.Tick ();
			if (_cpu.Pc == 0x2c) servedAt = _cpu.Cycles;
		}
		Assert.Multiple (() => {
			Assert.That (servedAt, Is.Not.Zero, "EE READY is served once the erase is over");
			Assert.That (_spm.Busy, Is.False, "not before");
		});
	}

	[Test (Description = "ATmega2560 9.2.1.3 EECR, EERIE: \"The EEPROM Ready interrupt generates a constant interrupt when EEPE is cleared\", without the ATmega328P's exception for SPM: EE READY is served during an RWW page erase")]
	public void Atmega2560EeReadyIsGeneratedDuringSpm ()
	{
		Build (mega2560: true);
		Load (StartRwwErase + @"
		sbi 0x1f, 3
		sei
		" + WaitForTheErase);
		var decoder = new SwitchDecoder ();
		_cpu.SleepLimit = ulong.MaxValue;
		var servedBusy = false;
		for (var i = 0; i < 50; i++) {
			decoder.Decode (_cpu);
			_cpu.Tick ();
			if (_cpu.Pc == 0x3c) {
				servedBusy = _spm.Busy;
				break;
			}
		}
		Assert.That (servedBusy, Is.True);
	}

	// EEAR, EEDR, Z on the RWW page at byte 0x100, and the values the six writes use: one-cycle OUTs, so that the
	// windows of EEMPE and SPMEN reach as far as they can
	private const string Setup = @"
		cli
		ldi r16, 5
		out 0x21, r16
		ldi r16, 0x42
		out 0x20, r16
		ldi r30, 0x00
		ldi r31, 0x01
		ldi r17, 0x03      ; PGERS | SPMEN
		ldi r18, 0x04      ; EEMPE
		ldi r19, 0x02      ; EEPE
		ldi r20, 0x08      ; EERIE
	";

	private static readonly (string Name, string Asm)[] SixWrites = [
		("EEMPE", "out 0x1f, r18"), ("EEPE", "out 0x1f, r19"), ("EERIE", "out 0x1f, r20"),
		("SPMCSR", "out 0x37, r17"), ("SPM", "spm"), ("SEI", "sei"),
	];

	private static IEnumerable<int[]> Orders (int[] items)
	{
		if (items.Length <= 1) { yield return items; yield break; }
		for (var i = 0; i < items.Length; i++) {
			var rest = items.Where ((_, j) => j != i).ToArray ();
			foreach (var tail in Orders (rest)) yield return [items[i], .. tail];
		}
	}

	// Runs one order of the six writes; true for each invariant broken: both memories programming at once, EE READY
	// served while either is
	private (bool BothAtOnce, bool ServedDuring) RunOrder (int[] order, bool mega2560, ushort eeReadyVector)
	{
		Build (mega2560);
		Load (Setup + string.Join ("\n", order.Select (i => "\t\t" + SixWrites[i].Asm)) + @"
	wait:
		rjmp wait
		");
		var decoder = new SwitchDecoder ();
		_cpu.SleepLimit = ulong.MaxValue;
		bool both = false, served = false;
		var end = _cpu.Cycles + 120_000;
		while (_cpu.Cycles < end) {
			decoder.Decode (_cpu);
			_cpu.Tick ();
			var eepe = (_cpu.Mmio.Data[EECR] & EEPE) != 0;
			if (eepe && _spm.Busy) both = true;
			if (_cpu.Pc == eeReadyVector) {
				served = eepe || _spm.Busy;
				break;
			}
		}
		return (both, served);
	}

	[Test (Description = "ATmega328P, every order of EEMPE, EEPE, EERIE, the SPMCSR write, SPM and SEI: \"an EEPROM write operation will block all software programming to Flash\" (27.8.8), \"The EEPROM can not be programmed during a CPU write to the Flash memory\" (8.6.3) and \"The interrupt will not be generated during EEPROM write or SPM\" (EERIE): the two memories never program at once, and EE READY is never served while either does")]
	public void NoOrderProgramsBothOrServesEeReadyDuringEither ()
	{
		var broken = new List<string> ();
		foreach (var order in Orders ([0, 1, 2, 3, 4, 5])) {
			var (both, served) = RunOrder (order, false, 0x2c);
			if (both || served) broken.Add ($"{string.Join (", ", order.Select (i => SixWrites[i].Name))}: {(both ? "both at once " : "")}{(served ? "EE READY during" : "")}");
		}
		Assert.That (broken, Is.Empty);
	}

	[Test (Description = "ATmega2560, every order of the six writes: \"an EEPROM write operation will block all software programming to Flash\" (29.6.8) and \"The EEPROM can not be programmed during a CPU write to the Flash memory\" (9.2.1.3) hold, so the memories never program at once; its EERIE has no exception for SPM, so EE READY may come during a page operation, and in some order it does")]
	public void Atmega2560NoOrderProgramsBoth ()
	{
		var broken = new List<string> ();
		var servedDuringSpm = false;
		foreach (var order in Orders ([0, 1, 2, 3, 4, 5])) {
			var (both, served) = RunOrder (order, true, 0x3c);
			if (both) broken.Add (string.Join (", ", order.Select (i => SixWrites[i].Name)));
			servedDuringSpm |= served;
		}
		Assert.Multiple (() => {
			Assert.That (broken, Is.Empty);
			Assert.That (servedDuringSpm, Is.True, "EE READY during a page operation, as the ATmega2560's EERIE allows");
		});
	}

	[Test (Description = "ATmega328P, the reviewer's case: SPMCSR armed, then EEMPE/EEPE, then SPM inside the four cycles: \"an EEPROM write operation will block all software programming to Flash\": the page erase does not start, the EEPROM is written, and EE READY comes after it")]
	public void EepromWriteInProgressBlocksSpm ()
	{
		Build ();
		Load (@"
		cli
		ldi r16, 5
		out 0x21, r16      ; EEARL
		ldi r16, 0x42
		out 0x20, r16      ; EEDR
		ldi r30, 0x00
		ldi r31, 0x01
		ldi r17, 0x03      ; PGERS | SPMEN
		ldi r18, 0x04      ; EEMPE
		ldi r19, 0x0a      ; EERIE | EEPE
		out 0x1f, r18
		out 0x37, r17
		out 0x1f, r19
		spm
		sei
	wait:
		rjmp wait
		");
		_cpu.ProgramMemory[0x80] = 0x1234;
		var decoder = new SwitchDecoder ();
		_cpu.SleepLimit = ulong.MaxValue;
		var eepeAndBusy = false;
		var servedBusy = true;
		for (var i = 0; i < 100_000; i++) {
			decoder.Decode (_cpu);
			_cpu.Tick ();
			if ((_cpu.Mmio.Data[EECR] & EEPE) != 0 && _spm.Busy) eepeAndBusy = true;
			if (_cpu.Pc == 0x2c) {
				servedBusy = _spm.Busy;
				break;
			}
		}
		Assert.Multiple (() => {
			Assert.That (eepeAndBusy, Is.False, "a page erase ran while the EEPROM was being written");
			Assert.That (servedBusy, Is.False, "EE READY served, and not during a page erase");
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0x1234), "the page was not erased");
			Assert.That (_eeprom.ReadMemory (5), Is.EqualTo (0x42), "the EEPROM was written");
		});
	}
}
