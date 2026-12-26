using AVR8Sharp.Core.Peripherals;
using AVR8Sharp.Core.Utils;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

[TestFixture]
public class EepromFidelity : AvrTestBase
{
	const int EECR = 0x3f;
	const int EEDR = 0x40;
	const int EEARL = 0x41;
	const int EEARH = 0x42;
	const int EEPE = 2;
	const int EEMPE = 4;
	const int EEPM0 = 16;
	const int EEPM1 = 32;

	const int CLKPR = 0x61;
	const int CLKPCE = 0x80;

	// avr-objcopy -j .eeprom of: uint16_t EEMEM id = 0xBEEF; uint8_t EEMEM gap[16]; uint8_t EEMEM cal[4] = {0x12, 0x34, 0x56, 0x78};
	const string Eep = @"
:10000000EFBE000000000000000000000000000043
:06001000000012345678D6
:00000001FF";

	[Test (Description = "The peripheral exposes its backend")]
	public void BackendIsExposed ()
	{
		var backend = new EepromMemoryBackend (1024);
		var eeprom = new EepromPeripheral (Cpu, backend);
		Assert.That (eeprom.Backend, Is.SameAs (backend));
	}

	[Test (Description = "The memory backend is built from, exports and loads a byte array")]
	public void MemoryBackendImportExport ()
	{
		var contents = new byte[] { 1, 2, 3, 4 };
		var backend = new EepromMemoryBackend (contents);
		contents[0] = 9;
		Assert.Multiple (() => {
			Assert.That (backend.ReadMemory (0), Is.EqualTo (1), "the constructor copies");
			Assert.That (backend.ReadMemory (5), Is.EqualTo (2), "the size is the array's");
			Assert.That (backend.ToArray (), Is.EqualTo (new byte[] { 1, 2, 3, 4 }));
		});

		backend.Load ([7, 8]);
		Assert.That (backend.ToArray (), Is.EqualTo (new byte[] { 7, 8, 3, 4 }));
		Assert.Throws<ArgumentException> (() => backend.Load (new byte[5]));
		Assert.Throws<ArgumentException> (() => new EepromMemoryBackend (Array.Empty<byte> ()));
	}

	[Test (Description = "An .eep file loads into an erased EEPROM image")]
	public void LoadsEepFile ()
	{
		var image = IntelHex.ParseEeprom (Eep, 1024, out var info);
		var expected = new byte[1024];
		Array.Fill (expected, (byte)0xFF);
		new byte[] { 0xEF, 0xBE }.CopyTo (expected, 0);
		Array.Fill (expected, (byte)0, 2, 16);
		new byte[] { 0x12, 0x34, 0x56, 0x78 }.CopyTo (expected, 18);
		Assert.Multiple (() => {
			Assert.That (info.Errors, Is.Empty);
			Assert.That (info.ByteCount, Is.EqualTo (22));
			Assert.That (image, Is.EqualTo (expected));
		});

		IntelHex.ParseEeprom (Eep, 16, out info);
		Assert.That (info.Errors, Has.Count.EqualTo (1), "bytes beyond the EEPROM are reported");
	}

	[Test (Description = "The programming time follows CLKPR when the peripheral has the clock")]
	public void WriteTimeFollowsClkpr ()
	{
		var eeprom = new EepromPeripheral (Cpu, new EepromMemoryBackend (1024)) { Clock = Clock };
		Cpu.WriteData (CLKPR, CLKPCE);
		Cpu.WriteData (CLKPR, 1); // 8 MHz: 3.4 ms are 27,200 cycles
		Cpu.Cycles += 2; Cpu.Tick (); // the new division is active from the end of the cycle after the write

		Cpu.WriteData (EEARL, 0);
		Cpu.WriteData (EEDR, 0x42);
		Cpu.WriteData (EECR, EEMPE);
		Cpu.WriteData (EECR, EEPE);
		var start = Cpu.Cycles - 2; // the write halts the CPU for 2 cycles

		Cpu.Cycles = start + 27_200 - 1;
		Cpu.Tick ();
		Assert.That (Cpu.Mmio.Data[EECR] & EEPE, Is.EqualTo (EEPE), "still programming");
		Cpu.Cycles = start + 27_200;
		Cpu.Tick ();
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[EECR] & EEPE, Is.Zero);
			Assert.That (eeprom.Backend.ReadMemory (0), Is.EqualTo (0x42));
		});
	}

	private void StartWrite (EepromPeripheral eeprom, byte address, byte data)
	{
		Cpu.WriteData (EEARL, address);
		Cpu.WriteData (EEDR, data);
		Cpu.WriteData (EECR, EEMPE);
		Cpu.WriteData (EECR, EEPE);
	}

	// "While EEPE is set, any write to EEPMn will be ignored" (ATmega328P, 8.6.3 EECR)
	[Test (Description = "EEPM1:0 keep their value while EEPE is set and take a write once it has cleared")]
	public void EepmWritesIgnoredWhileEepeIsSet ()
	{
		var eeprom = new EepromPeripheral (Cpu, new EepromMemoryBackend (1024));
		StartWrite (eeprom, 3, 0x12);
		Cpu.WriteData (EECR, EEPM1);
		Assert.That (Cpu.Mmio.Data[EECR] & (EEPM1 | EEPM0), Is.Zero, "EEPM1:0 written during the write");

		Cpu.Cycles += 54_400;
		Cpu.Tick ();
		Assert.That (Cpu.Mmio.Data[EECR] & EEPE, Is.Zero, "EEPE once the write is done");
		Cpu.WriteData (EECR, EEPM1);
		Assert.That (Cpu.Mmio.Data[EECR] & (EEPM1 | EEPM0), Is.EqualTo (EEPM1), "EEPM1:0 written after the write");
	}

	// "If a write operation is in progress, it is neither possible to read the EEPROM, nor to change the EEAR
	// Register" (ATmega328P, 8.6.3 EECR, EERE)
	[Test (Description = "EEARH and EEARL keep their value while a write is in progress")]
	public void EearWritesIgnoredDuringWrite ()
	{
		var backend = new EepromMemoryBackend (1024);
		var eeprom = new EepromPeripheral (Cpu, backend);
		StartWrite (eeprom, 3, 0x12);
		Cpu.WriteData (EEARL, 4);
		Cpu.WriteData (EEARH, 1);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[EEARL], Is.EqualTo (3), "EEARL written during the write");
			Assert.That (Cpu.Mmio.Data[EEARH], Is.Zero, "EEARH written during the write");
		});

		Cpu.Cycles += 54_400;
		Cpu.Tick ();
		Cpu.WriteData (EEARL, 4);
		Cpu.WriteData (EEARH, 1);
		Assert.Multiple (() => {
			Assert.That (backend.ReadMemory (3), Is.EqualTo (0x12), "the byte written");
			Assert.That (Cpu.Mmio.Data[EEARL], Is.EqualTo (4), "EEARL written after the write");
			Assert.That (Cpu.Mmio.Data[EEARH], Is.EqualTo (1), "EEARH written after the write");
		});
	}

	// "If a reset occurs while a write operation is in progress, the write operation will be completed provided that
	// the power supply voltage is sufficient" (8.4.2), and "During reset, the EEPMn bits will be reset to 0b00 unless
	// the EEPROM is busy programming" (8.6.3): the write goes on across the reset, with EEPE and EEPM1:0 set
	[Test (Description = "An erase-only write in progress at a reset keeps EEPE and EEPM0 set and ends on its own time")]
	public void WriteGoesOnAcrossReset ()
	{
		var backend = new EepromMemoryBackend (1024);
		var eeprom = new EepromPeripheral (Cpu, backend);
		backend.WriteMemory (3, 0x12);
		Cpu.WriteData (EEARL, 3);
		Cpu.WriteData (EEDR, 0x34);
		// Erase only: 1.8 ms, 28,800 cycles at 16 MHz
		Cpu.WriteData (EECR, EEMPE | EEPM0);
		var start = Cpu.Cycles;
		Cpu.WriteData (EECR, EEPE | EEPM0);
		Cpu.Cycles += 1000;
		Cpu.Reset ();
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[EECR], Is.EqualTo (EEPM0 | EEPE), "EECR after the reset");
			Assert.That (backend.ReadMemory (3), Is.EqualTo (0x12), "the byte right after the reset");
		});

		StartWrite (eeprom, 4, 0x56);
		Cpu.Cycles = start + 28_799;
		Cpu.Tick ();
		Assert.That (Cpu.Mmio.Data[EECR] & EEPE, Is.EqualTo (EEPE), "EEPE one cycle before the end");
		Cpu.Cycles++;
		Cpu.Tick ();
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[EECR] & EEPE, Is.Zero, "EEPE at the end");
			Assert.That (backend.ReadMemory (3), Is.EqualTo (0xff), "the byte erased");
			Assert.That (backend.ReadMemory (4), Is.EqualTo (0xff), "the byte a write started during the busy time was for");
		});
	}
}
