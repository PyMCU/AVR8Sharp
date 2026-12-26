using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AVR8Sharp.Core.Utils;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

[TestFixture]
public class WatchdogFidelity : AvrTestBase
{
	const int MCUSR = 0x54;
	const int WDRF = 1 << 3;

	const int WDTCSR = 0x60;
	const int WDP0 = 1 << 0;
	const int WDP1 = 1 << 1;
	const int WDP2 = 1 << 2;
	const int WDE = 1 << 3;
	const int WDCE = 1 << 4;
	const int WDP3 = 1 << 5;
	const int WDIE = 1 << 6;

	const int CLKPR = 0x61;
	const int CLKPCE = 0x80;

	// 2K cycles of the 128 kHz oscillator at 16 MHz
	const int Timeout16Ms = 256_000;

	WatchdogPeripheral _watchdog;

	// Each test builds its own watchdog: two on one register would both handle every write
	void Create (ClockPeripheral? clock = null, WatchdogConfig? config = null)
	{
		_watchdog = new WatchdogPeripheral (Cpu, config ?? WatchdogPeripheral.WatchdogConfig, clock ?? Clock);
	}

	void WatchdogResetOnce ()
	{
		Create ();
		Cpu.WriteData (WDTCSR, WDCE | WDE);
		Cpu.WriteData (WDTCSR, WDE | WDP2 | WDP1); // 128K oscillator cycles: 16,384,000 CPU cycles
		Cpu.Cycles += 16_384_000;
		Cpu.Tick ();
		Assert.That (Cpu.ReadData (MCUSR) & WDRF, Is.EqualTo (WDRF), "the watchdog reset the CPU");
	}

	// avr-gcc -Os -mmcu=atmega328p of:
	//   #define STARTS (*(volatile unsigned char *)0x0700)
	//   int main(void) { STARTS++; if (!(MCUSR & _BV(WDRF))) wdt_enable(WDTO_15MS); for (;;); }
	const string WdtLoopHex = @"
:100000000C9434000C943E000C943E000C943E0082
:100010000C943E000C943E000C943E000C943E0068
:100020000C943E000C943E000C943E000C943E0058
:100030000C943E000C943E000C943E000C943E0048
:100040000C943E000C943E000C943E000C943E0038
:100050000C943E000C943E000C943E000C943E0028
:100060000C943E000C943E0011241FBECFEFD8E04C
:10007000DEBFCDBF0E9440000C9453000C940000E2
:10008000809100078F5F8093000704B603FC0AC0CD
:1000900088E198E00FB6F894A895809360000FBEB1
:0A00A00090936000FFCFF894FFCFAB
:00000001FF";

	[Test (Description = "Firmware that never clears WDRF is reset by the watchdog every 16 ms")]
	public void FirmwareThatLeavesWdrfSetKeepsResetting ()
	{
		Create ();
		var flash = new byte[Cpu.ProgBytes.Length];
		Assert.That (IntelHex.Parse (WdtLoopHex, flash).Errors, Is.Empty);
		Cpu.LoadProgram (flash);
		var decoder = new NativeLutDecoder ();

		while (Cpu.Cycles < 16_000_000 / 5) { // 200 ms
			decoder.Decode (Cpu);
			Cpu.Tick ();
		}

		// First start, then one start per 16 ms timeout
		Assert.That (Cpu.Mmio.Data[0x700], Is.InRange (12, 13));
	}

	[Test (Description = "After a watchdog reset WDE reads one and the watchdog runs at the shortest timeout")]
	public void WatchdogResetLeavesWdeSetAtShortestTimeout ()
	{
		WatchdogResetOnce ();

		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (WDTCSR), Is.EqualTo (WDE));
			Assert.That (_watchdog.Enabled, Is.True);
			Assert.That (_watchdog.Prescaler, Is.EqualTo (2048));
		});

		Cpu.Pc = 0x10;
		Cpu.Cycles += Timeout16Ms - 1;
		Cpu.Tick ();
		Assert.That (Cpu.Pc, Is.EqualTo (0x10), "not yet");
		Cpu.Cycles += 1;
		Cpu.Tick ();
		Assert.That (Cpu.Pc, Is.Zero, "16 ms after the reset");
	}

	[Test (Description = "WDE cannot be cleared while WDRF is set, and can once WDRF is cleared")]
	public void WdeClearsOnlyAfterWdrf ()
	{
		WatchdogResetOnce ();

		Cpu.WriteData (WDTCSR, WDCE | WDE);
		Cpu.WriteData (WDTCSR, 0);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (WDTCSR) & WDE, Is.EqualTo (WDE));
			Assert.That (_watchdog.Enabled, Is.True);
		});

		Cpu.WriteData (MCUSR, 0);
		Assert.That (Cpu.ReadData (WDTCSR) & WDE, Is.EqualTo (WDE), "clearing WDRF does not clear WDE");

		Cpu.WriteData (WDTCSR, WDCE | WDE);
		Cpu.WriteData (WDTCSR, 0);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (WDTCSR) & WDE, Is.Zero);
			Assert.That (_watchdog.Enabled, Is.False);
		});
	}

	[Test (Description = "\"BORF: This bit is set if a Brown-out Reset occurs. The bit is reset by a Power-on Reset, or by writing a logic zero to the flag.\"")]
	public void BrownOutResetSetsBorf ()
	{
		Create ();
		Cpu.WriteData (MCUSR, 0);
		Cpu.Pc = 0x10;

		_watchdog.BrownOutReset ();

		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (MCUSR), Is.EqualTo (0x04), "BORF alone: not an external reset");
			Assert.That (Cpu.Pc, Is.Zero, "the CPU was reset");
		});

		Cpu.Reset ();
		Assert.That (Cpu.ReadData (MCUSR), Is.EqualTo (0x06), "BORF stays until it is written to zero; this one was external");
		Cpu.WriteData (MCUSR, 0);
		Assert.That (Cpu.ReadData (MCUSR), Is.Zero);
		_watchdog.BrownOutReset ();
		_watchdog.PowerOnReset ();
		Assert.That (Cpu.ReadData (MCUSR), Is.EqualTo (0x01), "a power-on reset clears BORF");
	}

	[Test (Description = "An external reset with WDRF still set leaves the watchdog running")]
	public void ExternalResetWithWdrfSetKeepsWatchdog ()
	{
		WatchdogResetOnce ();
		Cpu.Reset ();
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (MCUSR) & WDRF, Is.EqualTo (WDRF));
			Assert.That (Cpu.ReadData (WDTCSR), Is.EqualTo (WDE));
			Assert.That (_watchdog.Enabled, Is.True);
		});
	}

	[Test (Description = "1 MHz, WDTO_1S: 128K cycles of the 128 kHz oscillator are 1,024,000 CPU cycles")]
	public void TimeoutIsExactAtOneMegahertz ()
	{
		Create (new ClockPeripheral (Cpu, 1_000_000, ClockPeripheral.ClockConfig));
		Cpu.Pc = 0x10;
		Cpu.WriteData (WDTCSR, WDCE | WDE);
		Cpu.WriteData (WDTCSR, WDE | WDP2 | WDP1);
		Assert.That (_watchdog.Prescaler, Is.EqualTo (128 * 1024));

		Cpu.Cycles += 1_024_000 - 1;
		Cpu.Tick ();
		Assert.That (Cpu.Pc, Is.EqualTo (0x10), "not yet");
		Cpu.Cycles += 1;
		Cpu.Tick ();
		Assert.That (Cpu.Pc, Is.Zero);
	}

	[Test (Description = "ATmega328P 11.9.2 WDTCSR, WDCE: \"Once written to one, hardware will clear WDCE after four clock cycles\": it reads one through the fourth cycle after the write, in which the window still takes a write, and is cleared at its end")]
	public void WdceReadsOneForItsFourCycles ()
	{
		Create ();
		Cpu.WriteData (WDTCSR, WDCE | WDE);
		var written = Cpu.ReadData (WDTCSR);
		PassCycles (4);
		var lastCycle = Cpu.ReadData (WDTCSR);
		PassCycles (1);
		var cleared = Cpu.ReadData (WDTCSR);
		Cpu.WriteData (WDTCSR, 0);
		Assert.Multiple (() => {
			Assert.That (written, Is.EqualTo (WDCE | WDE));
			Assert.That (lastCycle, Is.EqualTo (WDCE | WDE));
			Assert.That (cleared, Is.EqualTo (WDE), "cleared at the end of the fourth cycle after the write");
			Assert.That (Cpu.ReadData (WDTCSR), Is.EqualTo (WDE), "the window is closed: WDE stays set");
		});

		Cpu.WriteData (WDTCSR, WDCE | WDE);
		PassCycles (4);
		Cpu.WriteData (WDTCSR, WDP2);
		Assert.That (Cpu.ReadData (WDTCSR) & ~WDCE, Is.EqualTo (WDP2), "in the fourth cycle the window still takes the write");
	}

	const int WDIF = 1 << 7;

	[Test (Description = "ATmega328P 11.8.2: \"it is required that the system uses the WDR - Watchdog Timer Reset - instruction to restart the counter before the time-out value is reached\": rewriting WDTCSR with the value it holds does not postpone the time-out")]
	public void WdtcsrWriteDoesNotRestartTheCounter ()
	{
		Create ();
		Cpu.WriteData (WDTCSR, WDIE); // interrupt mode, 16 ms
		PassCycles (160_000);
		Cpu.WriteData (WDTCSR, WDIE); // the same value again, no WDR
		PassCycles (Timeout16Ms - 160_000 - 1);
		var before = Cpu.Mmio.Data[WDTCSR] & WDIF;
		PassCycles (1);
		Assert.Multiple (() => {
			Assert.That (before, Is.Zero);
			Assert.That (Cpu.Mmio.Data[WDTCSR] & WDIF, Is.EqualTo (WDIF), "16 ms after the watchdog started");
		});
	}

	[Test (Description = "ATmega328P 11.8.2: \"a change in the WDP bits can result in a time-out when switching to a shorter time-out period\": 20 ms into a 32 ms period, switching to 16 ms times out at once")]
	public void ShorterPrescalerWhoseTimeHasPassedTimesOutAtOnce ()
	{
		Create ();
		Cpu.WriteData (WDTCSR, WDCE | WDE);
		Cpu.WriteData (WDTCSR, WDIE | WDP0); // 32 ms
		PassCycles (20 * 16_000);
		var before = Cpu.Mmio.Data[WDTCSR] & WDIF;
		Cpu.WriteData (WDTCSR, WDCE | WDE);
		Cpu.WriteData (WDTCSR, WDIE); // 16 ms, which has already passed
		PassCycles (1);
		Assert.Multiple (() => {
			Assert.That (before, Is.Zero, "no time-out at 20 ms of 32");
			Assert.That (Cpu.Mmio.Data[WDTCSR] & WDIF, Is.EqualTo (WDIF));
		});
	}

	[Test (Description = "A longer prescaler moves the time-out on from where the count started, not from the write")]
	public void LongerPrescalerCountsFromWhereTheCountStarted ()
	{
		Create ();
		Cpu.WriteData (WDTCSR, WDIE); // 16 ms
		PassCycles (10 * 16_000);
		Cpu.WriteData (WDTCSR, WDCE | WDE);
		Cpu.WriteData (WDTCSR, WDIE | WDP0); // 32 ms from the start
		PassCycles (2 * Timeout16Ms - 10 * 16_000 - 1);
		var before = Cpu.Mmio.Data[WDTCSR] & WDIF;
		PassCycles (1);
		Assert.Multiple (() => {
			Assert.That (before, Is.Zero);
			Assert.That (Cpu.Mmio.Data[WDTCSR] & WDIF, Is.EqualTo (WDIF), "32 ms after the start");
		});
	}

	[Test (Description = "A write that starts a stopped watchdog starts its count; WDR restarts a running one")]
	public void StartingTheWatchdogStartsTheCount ()
	{
		Create ();
		PassCycles (100_000);
		Cpu.WriteData (WDTCSR, WDIE);
		PassCycles (200_000);
		Cpu.OnWatchdogReset (); // WDR
		PassCycles (Timeout16Ms - 1);
		var before = Cpu.Mmio.Data[WDTCSR] & WDIF;
		PassCycles (1);
		Assert.Multiple (() => {
			Assert.That (before, Is.Zero);
			Assert.That (Cpu.Mmio.Data[WDTCSR] & WDIF, Is.EqualTo (WDIF));
		});
	}

	[Test (Description = "avr-libc wdt_enable (WDR, then WDCE|WDE and the new value written within four cycles): the period counts from the WDR, and the two writes leave it there")]
	public void WdtEnableCountsFromItsWdr ()
	{
		Create ();
		Cpu.WriteData (WDTCSR, WDCE | WDE);
		Cpu.WriteData (WDTCSR, WDIE | WDP0); // running at 32 ms
		PassCycles (300_000);
		Cpu.OnWatchdogReset ();
		Cpu.WriteData (WDTCSR, WDCE | WDE);
		PassCycles (2);
		Cpu.WriteData (WDTCSR, WDIE); // 16 ms
		PassCycles (Timeout16Ms - 3);
		var before = Cpu.Mmio.Data[WDTCSR] & WDIF;
		PassCycles (1);
		Assert.Multiple (() => {
			Assert.That (before, Is.Zero);
			Assert.That (Cpu.Mmio.Data[WDTCSR] & WDIF, Is.EqualTo (WDIF), "16 ms after the WDR");
		});
	}

	[Test (Description = "ATmega328P, WDTON unprogrammed: WDE is set without the timed sequence, the prescaler still needs it (\"The sequence for clearing WDE and changing time-out configuration is as follows\")")]
	public void WdeSetsWithoutTimedSequence ()
	{
		Create ();
		Cpu.WriteData (WDTCSR, WDE | WDP3);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (WDTCSR), Is.EqualTo (WDE));
			Assert.That (_watchdog.Enabled, Is.True);
			Assert.That (_watchdog.Prescaler, Is.EqualTo (2048));
		});

		Cpu.Pc = 0x10;
		Cpu.Cycles += Timeout16Ms;
		Cpu.Tick ();
		Assert.That (Cpu.Pc, Is.Zero);
	}

	[Test (Description = "Safety level 1: clearing WDE without the timed sequence is ignored")]
	public void WdeDoesNotClearWithoutTimedSequence ()
	{
		Create ();
		Cpu.WriteData (WDTCSR, WDE);
		Cpu.WriteData (WDTCSR, 0);
		Assert.That (_watchdog.Enabled, Is.True);
	}

	[Test (Description = "Halving the CPU clock mid-count halves the CPU cycles left to the timeout")]
	public void ClockPrescalerChangeRescalesTimeout ()
	{
		Create ();
		Cpu.Pc = 0x10;
		Cpu.WriteData (WDTCSR, WDCE | WDE);
		Cpu.WriteData (WDTCSR, WDE);
		Cpu.Cycles += Timeout16Ms / 2;
		Cpu.Tick ();

		Cpu.WriteData (CLKPR, CLKPCE);
		Cpu.WriteData (CLKPR, 1); // 8 MHz from two cycles on: the 8 ms left less those two cycles are 63,999 cycles
		Cpu.Cycles += 2; Cpu.Tick (); // the new division is active from the end of the cycle after the write
		Cpu.Cycles += Timeout16Ms / 4 - 2;
		Cpu.Tick ();
		Assert.That (Cpu.Pc, Is.EqualTo (0x10), "not yet");
		Cpu.Cycles += 1;
		Cpu.Tick ();
		Assert.That (Cpu.Pc, Is.Zero);
	}

	[TestCase (0x0C, Description = "ATtiny85: WDTCR at 0x41, WDT vector 12")]
	[TestCase (0x08, Description = "ATtiny13: WDTCR at 0x41, WDT vector 8")]
	[TestCase (0x04, Description = "ATtiny84: WDTCSR at 0x41, WDT vector 4")]
	public void AttinyWatchdogConfigs (int vector)
	{
		var config = vector switch {
			0x0C => WatchdogPeripheral.Tiny85WatchdogConfig,
			0x08 => WatchdogPeripheral.Tiny13WatchdogConfig,
			_ => WatchdogPeripheral.TinyX4WatchdogConfig,
		};
		Create (config: config);
		Assert.Multiple (() => {
			Assert.That (config.WDTCSR, Is.EqualTo (0x41));
			Assert.That (config.MCUSR, Is.EqualTo (0x54));
		});

		Cpu.Pc = 0x20;
		Cpu.Mmio.Data[SREG] = SREG_I;
		Cpu.WriteData (0x41, WDIE);
		Assert.That (_watchdog.Enabled, Is.True);
		Cpu.Cycles += Timeout16Ms;
		Cpu.Tick ();
		Cpu.Tick ();
		Assert.That (Cpu.Pc, Is.EqualTo (vector));
	}


	// "If WDE is set, the Watchdog Timer is in Interrupt and System Reset Mode. The first time-out in the Watchdog Timer
	// will set WDIF. Executing the corresponding interrupt vector will clear WDIE and WDIF automatically by hardware
	// (the Watchdog goes to System Reset Mode). ... If the interrupt is not executed before the next time-out, a
	// System Reset will be applied." (ATmega328P, WDTCSR; the same in the ATmega2560 and the ATtiny13A)
	[Test (Description = "ATmega328P: WDIE stays set at the first time-out, and a second one before the vector resets")]
	public void InterruptAndResetModeKeepsWdieUntilTheVector ()
	{
		Create ();
		Cpu.Pc = 0x20;
		Cpu.WriteData (WDTCSR, WDCE | WDE);
		Cpu.WriteData (WDTCSR, WDE | WDIE);
		Cpu.Cycles += Timeout16Ms;
		Cpu.Tick ();
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (WDTCSR), Is.EqualTo (WDIF | WDIE | WDE), "WDTCSR after the first time-out");
			Assert.That (Cpu.Pc, Is.EqualTo (0x20), "no reset at the first time-out");
		});

		Cpu.Cycles += Timeout16Ms;
		Cpu.Tick ();
		Assert.Multiple (() => {
			Assert.That (Cpu.Pc, Is.Zero, "the second time-out with the interrupt not executed");
			Assert.That (Cpu.ReadData (MCUSR) & WDRF, Is.EqualTo (WDRF), "WDRF");
		});
	}

	[Test (Description = "ATmega328P: executing the WDT vector clears WDIE and WDIF, and the next time-out resets")]
	public void WdtVectorClearsWdie ()
	{
		Create ();
		Cpu.Pc = 0x20;
		Cpu.WriteData (WDTCSR, WDCE | WDE);
		Cpu.WriteData (WDTCSR, WDE | WDIE);
		Cpu.Cycles += Timeout16Ms;
		Cpu.Tick ();
		Cpu.Mmio.Data[SREG] = SREG_I;
		Cpu.Tick ();
		Assert.Multiple (() => {
			Assert.That (Cpu.Pc, Is.EqualTo (0x0c), "the WDT vector");
			Assert.That (Cpu.ReadData (WDTCSR), Is.EqualTo (WDE), "WDTCSR once the vector has run");
		});

		// Re-enabling WDIE after the interrupt keeps the watchdog in interrupt and system reset mode
		Cpu.WriteData (WDTCSR, (byte)(Cpu.ReadData (WDTCSR) | WDIE));
		Cpu.Pc = 0x20;
		Cpu.Cycles += Timeout16Ms;
		Cpu.Tick ();
		Assert.That (Cpu.ReadData (WDTCSR), Is.EqualTo (WDIF | WDIE | WDE), "WDTCSR at the time-out after WDIE was set again");
	}

	// "If WDE is set, WDIE is automatically cleared by hardware when a time-out occurs" (ATtiny25/45/85, WDTCR; the
	// same in the ATtiny24/44/84)
	[Test (Description = "ATtiny85: WDIE is cleared at the time-out itself")]
	public void Attiny85ClearsWdieAtTheTimeout ()
	{
		Create (config: WatchdogPeripheral.Tiny85WatchdogConfig);
		Cpu.Pc = 0x20;
		Cpu.WriteData (0x41, WDCE | WDE);
		Cpu.WriteData (0x41, WDE | WDIE);
		Cpu.Cycles += Timeout16Ms;
		Cpu.Tick ();
		Assert.That (Cpu.ReadData (0x41), Is.EqualTo (WDIF | WDE), "WDTCR after the first time-out");
	}
}
