using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Third datasheet audit, ATmega2560 10.3 to 10.9: every row of the start-up tables, the start-up time from power-down
/// and power-save and the additional delay from reset (Table 10-2: 0, 512 and 8K watchdog oscillator cycles, timed at
/// 128 kHz whatever the clock, 10.7). Low fuse = CKDIV8 CKOUT SUT1 SUT0 CKSEL3:0, CKDIV8 and CKOUT unprogrammed.
/// </summary>
[TestFixture]
public class Audit3M2560B1_ClockFuseTables
{
	const int Wdt4ms = 64_000, Wdt65ms = 1_024_000; // 512 and 8,192 cycles of 128 kHz, in 16 MHz cycles

	// Table 10-4 (Low Power Crystal, CKSEL3:1 = 111) and Table 10-6 (Full Swing, CKSEL3:1 = 011), CKSEL0 and SUT1:0
	[TestCase (0xCE, 258, 14 + Wdt4ms, TestName = "Table 10-4 CKSEL0 0 SUT 00: 258CK, 14CK + 4.1ms")]
	[TestCase (0xDE, 258, 14 + Wdt65ms, TestName = "Table 10-4 CKSEL0 0 SUT 01: 258CK, 14CK + 65ms")]
	[TestCase (0xEE, 1024, 14, TestName = "Table 10-4 CKSEL0 0 SUT 10: 1KCK, 14CK")]
	[TestCase (0xFE, 1024, 14 + Wdt4ms, TestName = "Table 10-4 CKSEL0 0 SUT 11: 1KCK, 14CK + 4.1ms")]
	[TestCase (0xCF, 1024, 14 + Wdt65ms, TestName = "Table 10-4 CKSEL0 1 SUT 00: 1KCK, 14CK + 65ms")]
	[TestCase (0xDF, 16384, 14, TestName = "Table 10-4 CKSEL0 1 SUT 01: 16KCK, 14CK")]
	[TestCase (0xEF, 16384, 14 + Wdt4ms, TestName = "Table 10-4 CKSEL0 1 SUT 10: 16KCK, 14CK + 4.1ms")]
	[TestCase (0xFF, 16384, 14 + Wdt65ms, TestName = "Table 10-4 CKSEL0 1 SUT 11: 16KCK, 14CK + 65ms")]
	[TestCase (0xC8, 258, 14 + Wdt4ms, TestName = "Table 10-4 CKSEL3:1 100: 258CK, 14CK + 4.1ms")]
	[TestCase (0xFB, 16384, 14 + Wdt65ms, TestName = "Table 10-4 CKSEL3:1 101: 16KCK, 14CK + 65ms")]
	[TestCase (0xEC, 1024, 14, TestName = "Table 10-4 CKSEL3:1 110: 1KCK, 14CK")]
	[TestCase (0xC6, 258, 14 + Wdt4ms, TestName = "Table 10-6 CKSEL0 0 SUT 00: 258 CK, 14CK + 4.1ms")]
	[TestCase (0xD6, 258, 14 + Wdt65ms, TestName = "Table 10-6 CKSEL0 0 SUT 01: 258 CK, 14CK + 65ms")]
	[TestCase (0xE6, 1024, 14, TestName = "Table 10-6 CKSEL0 0 SUT 10: 1K CK, 14CK")]
	[TestCase (0xF6, 1024, 14 + Wdt4ms, TestName = "Table 10-6 CKSEL0 0 SUT 11: 1K CK, 14CK + 4.1ms")]
	[TestCase (0xC7, 1024, 14 + Wdt65ms, TestName = "Table 10-6 CKSEL0 1 SUT 00: 1K CK, 14CK + 65ms")]
	[TestCase (0xD7, 16384, 14, TestName = "Table 10-6 CKSEL0 1 SUT 01: 16K CK, 14CK")]
	[TestCase (0xE7, 16384, 14 + Wdt4ms, TestName = "Table 10-6 CKSEL0 1 SUT 10: 16K CK, 14CK + 4.1ms")]
	[TestCase (0xF7, 16384, 14 + Wdt65ms, TestName = "Table 10-6 CKSEL0 1 SUT 11: 16K CK, 14CK + 65ms")]
	// Table 10-8, Low Frequency Crystal (CKSEL3:1 = 010); SUT 11 reserved
	[TestCase (0xC4, 1024, 14, TestName = "Table 10-8 CKSEL0 0 SUT 00: 1K CK, 14CK")]
	[TestCase (0xD4, 1024, 14 + Wdt4ms, TestName = "Table 10-8 CKSEL0 0 SUT 01: 1K CK, 14CK + 4.1ms")]
	[TestCase (0xE4, 1024, 14 + Wdt65ms, TestName = "Table 10-8 CKSEL0 0 SUT 10: 1K CK, 14CK + 65ms")]
	[TestCase (0xC5, 32768, 14, TestName = "Table 10-8 CKSEL0 1 SUT 00: 32K CK, 14CK")]
	[TestCase (0xD5, 32768, 14 + Wdt4ms, TestName = "Table 10-8 CKSEL0 1 SUT 01: 32K CK, 14CK + 4.1ms")]
	[TestCase (0xE5, 32768, 14 + Wdt65ms, TestName = "Table 10-8 CKSEL0 1 SUT 10: 32K CK, 14CK + 65ms")]
	// Table 10-10 (Calibrated RC, 0010), Table 10-12 (128 kHz, 0011), Table 10-14 (External Clock, 0000); SUT 11 reserved
	[TestCase (0xC2, 6, 14, TestName = "Table 10-10 SUT 00: 6CK, 14CK")]
	[TestCase (0xD2, 6, 14 + Wdt4ms, TestName = "Table 10-10 SUT 01: 6CK, 14CK + 4.1ms")]
	[TestCase (0xE2, 6, 14 + Wdt65ms, TestName = "Table 10-10 SUT 10: 6CK, 14CK + 65ms")]
	[TestCase (0xC3, 6, 14, TestName = "Table 10-12 SUT 00: 6CK, 14CK")]
	[TestCase (0xD3, 6, 14 + Wdt4ms, TestName = "Table 10-12 SUT 01: 6CK, 14CK + 4ms")]
	[TestCase (0xE3, 6, 14 + Wdt65ms, TestName = "Table 10-12 SUT 10: 6CK, 14CK + 64ms")]
	[TestCase (0xC0, 6, 14, TestName = "Table 10-14 SUT 00: 6CK, 14CK")]
	[TestCase (0xD0, 6, 14 + Wdt4ms, TestName = "Table 10-14 SUT 01: 6CK, 14CK + 4.1ms")]
	[TestCase (0xE0, 6, 14 + Wdt65ms, TestName = "Table 10-14 SUT 10: 6CK, 14CK + 65ms")]
	[Description ("10.3.2: \"The start-up sequence for the clock includes both the time-out delay and the start-up time when the device starts " +
	              "up from reset. When starting up from Power-save or Power-down mode, VCC is assumed to be at a sufficient level and only the " +
	              "start-up time is included.\" Each row of Tables 10-4, 10-6, 10-8, 10-10, 10-12 and 10-14 at 16 MHz")]
	public void StartUpAndResetDelayOfEachRow (int lowFuse, int startUp, int additional)
	{
		var cpu = new AvrCpu (new ushort[0x20000]);
		_ = new ClockPeripheral (cpu, 16_000_000, ClockPeripheral.ClockConfig);
		_ = new SelfProgrammingPeripheral (cpu, SelfProgrammingPeripheral.Atmega2560Config, 16_000_000) { LowFuse = (byte)lowFuse };
		Assert.Multiple (() => {
			Assert.That (cpu.OscillatorStartUpCycles, Is.EqualTo (startUp), "Start-up Time from Power-down and Power-save");
			Assert.That (cpu.ResetDelayCycles, Is.EqualTo (startUp + additional), "start-up time + Additional Delay from Reset");
		});
	}

	[Test (Description = "The ATmega2560 has no RSTDISBL fuse (high fuse bit 7 is OCDEN): programming bit 7 leaves the RC oscillator's " +
	                     "14CK row of Table 10-10 at 14CK")]
	public void OcdenDoesNotLengthenTheRcDelay ()
	{
		var cpu = new AvrCpu (new ushort[0x20000]);
		_ = new ClockPeripheral (cpu, 16_000_000, ClockPeripheral.ClockConfig);
		_ = new SelfProgrammingPeripheral (cpu, SelfProgrammingPeripheral.Atmega2560Config, 16_000_000) { LowFuse = 0xC2, HighFuse = 0x59 };
		Assert.That (cpu.ResetDelayCycles, Is.EqualTo (6 + 14));
	}
}
