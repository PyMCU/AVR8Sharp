using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// "To ensure sufficient VCC, the device issues an internal reset with a time-out delay (tTOUT) after the device reset
/// is released by all other reset sources ... The delay (tTOUT) is timed from the Watchdog Oscillator and the number
/// of cycles in the delay is set by the SUTx and CKSELx fuse bits", and "The start-up sequence for the clock includes
/// both the time-out delay and the start-up time when the device starts up from reset" (ATmega328P, 9.2.2).
/// </summary>
[TestFixture]
public class ResetTimeOut
{
	const int MCUSR = 0x54;
	const int WDTCSR = 0x60;
	const int PORF = 1, EXTRF = 2, WDRF = 8;
	const int WDE = 1 << 3, WDCE = 1 << 4;
	const int TCCR0B = 0x45, TCNT0 = 0x46;

	// A flash of NOPs (0x0000) with an RJMP .-2 at its end, so the program counter never leaves it
	static AvrCpu NopCpu (int delay)
	{
		var flash = new ushort[0x400];
		flash[^1] = 0xcfff;
		return new AvrCpu (flash) { ResetDelayCycles = delay };
	}

	[Test (Description = "With no limit set the whole hold passes in Reset(), and the CPU starts at the reset vector after it")]
	public void WithoutLimitTheHoldPassesAtOnce ()
	{
		var cpu = NopCpu (1000);
		cpu.Cycles = 500;
		cpu.Pc = 0x20;
		cpu.Reset ();
		Assert.Multiple (() => {
			Assert.That (cpu.Cycles, Is.EqualTo (1500));
			Assert.That (cpu.InReset, Is.False);
			Assert.That (cpu.Pc, Is.Zero);
		});
	}

	[Test (Description = "Construction is the power-on, with time zero at the release: no hold")]
	public void ConstructionDoesNotHold ()
	{
		var programming = new AvrCpu (new ushort[0x4000]);
		var clock = new ClockPeripheral (programming, 16_000_000, ClockPeripheral.ClockConfig);
		_ = new SelfProgrammingPeripheral (programming, SelfProgrammingPeripheral.Atmega328PConfig, 16_000_000);
		Assert.Multiple (() => {
			Assert.That (programming.Cycles, Is.Zero);
			Assert.That (programming.InReset, Is.False);
			Assert.That (programming.ResetDelayCycles, Is.EqualTo (1_040_398));
		});
	}

	[Test (Description = "A host stepping 363 cycles at a time sees no instruction during the hold and never passes a slice's end")]
	public void HostSlicesSeeNoInstructionDuringTheHold ()
	{
		var cpu = NopCpu (1000);
		var decoder = new NativeLutDecoder ();
		ulong target = 0;
		for (var i = 0; i < 3; i++) decoder.RunUntil (cpu, target += 363);
		cpu.Reset ();
		var resetAt = cpu.Cycles;
		Assert.That (cpu.InReset, Is.True, "held right after the reset");
		var executedInHold = 0L;
		while (cpu.InReset) {
			target += 363;
			var executed = decoder.RunUntil (cpu, target);
			if (cpu.InReset) executedInHold += executed;
			Assert.That (cpu.Cycles, Is.LessThanOrEqualTo (target), "never past the slice's end");
		}
		Assert.That (executedInHold, Is.Zero, "instructions executed during the hold");
		// The slice in which the hold ends runs from the release: one NOP per cycle up to the slice's end
		Assert.That (cpu.Pc, Is.EqualTo ((uint)(target - (resetAt + 1000))), "instructions run after the release");
	}

	[Test (Description = "A reset during the hold starts the hold again from that cycle")]
	public void SecondResetRestartsTheHold ()
	{
		var cpu = NopCpu (1000);
		cpu.SleepLimit = 400;
		cpu.Cycles = 100;
		cpu.Reset ();
		Assert.That (cpu.Cycles, Is.EqualTo (400), "passed to the limit");
		cpu.Reset ();
		cpu.SleepLimit = 1300;
		Assert.That (cpu.InReset, Is.True, "1100 is not the end of the second hold");
		cpu.SleepLimit = 1400;
		Assert.Multiple (() => {
			Assert.That (cpu.Cycles, Is.EqualTo (1400));
			Assert.That (cpu.InReset, Is.False);
		});
	}

	[Test (Description = "The watchdog resets the CPU: WDRF once, the watchdog is still at the hold's end, and times out 16 ms after the release")]
	public void WatchdogResetHoldsAndRestartsFromTheRelease ()
	{
		var cpu = NopCpu (100_000);
		var clock = new ClockPeripheral (cpu, 16_000_000, ClockPeripheral.ClockConfig);
		var watchdog = new WatchdogPeripheral (cpu, WatchdogPeripheral.WatchdogConfig, clock);
		cpu.WriteData (MCUSR, 0);
		cpu.WriteData (WDTCSR, WDCE | WDE);
		cpu.WriteData (WDTCSR, WDE); // 16 ms: 256,000 cycles
		// The reset sequence runs at the reset and again at the release
		var passes = new List<(ulong Cycle, bool InReset)> ();
		// Dated by EventCycle: the reset is the watchdog's clock event, served up to an instruction after its cycle
		cpu.OnPeripheralReset += () => passes.Add ((cpu.EventCycle, cpu.InReset));
		var decoder = new NativeLutDecoder ();
		ulong target = 0;
		while (passes.Count == 0) decoder.RunUntil (cpu, target += 363);
		var resetAt = passes[0].Cycle;
		Assert.Multiple (() => {
			Assert.That (resetAt, Is.EqualTo (256_000), "the time-out");
			Assert.That (cpu.InReset, Is.True);
			Assert.That (cpu.Mmio.Data[MCUSR], Is.EqualTo (WDRF), "MCUSR at the reset");
		});
		while (cpu.InReset) {
			decoder.RunUntil (cpu, target += 363);
			Assert.That (cpu.Cycles, Is.LessThanOrEqualTo (target), "never past the slice's end");
		}
		Assert.Multiple (() => {
			Assert.That (passes, Has.Count.EqualTo (2), "a reset and its release, and no time-out during the hold");
			// "a short reset pulse of one CK cycle duration. On the falling edge of this pulse, the delay timer starts counting"
			Assert.That (passes[1].Cycle, Is.EqualTo (resetAt + 1 + 100_000), "the release: the one-CK pulse, then the time-out");
			Assert.That (cpu.Mmio.Data[MCUSR], Is.EqualTo (WDRF), "MCUSR after the release: the cause is not added twice");
			Assert.That (cpu.Mmio.Data[WDTCSR] & WDE, Is.EqualTo (WDE), "WDE with WDRF set");
		});
		while (passes.Count < 3) decoder.RunUntil (cpu, target += 363);
		Assert.That (passes[2].Cycle, Is.EqualTo (resetAt + 1 + 100_000 + 256_000).Within (4), "the next time-out counts from the release");
	}

	[Test (Description = "The external reset of a host sets EXTRF once, as the hold ends too")]
	public void HostResetSetsExtrfOnce ()
	{
		var cpu = NopCpu (1000);
		var clock = new ClockPeripheral (cpu, 16_000_000, ClockPeripheral.ClockConfig);
		_ = new WatchdogPeripheral (cpu, WatchdogPeripheral.WatchdogConfig, clock);
		cpu.SleepLimit = 10;
		cpu.Cycles = 10;
		cpu.Reset ();
		Assert.That (cpu.InReset, Is.True);
		cpu.SleepLimit = 2000;
		Assert.That (cpu.Mmio.Data[MCUSR], Is.EqualTo (PORF | EXTRF));
	}

	[Test (Description = "Time bases start at the release: Timer/Counter0 at clk/1024 counts its first tick 1024 cycles after it")]
	public void PrescalerStartsAtTheRelease ()
	{
		var cpu = NopCpu (1000);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config);
		cpu.Cycles = 5000;
		cpu.Reset ();
		var release = cpu.Cycles;
		Assert.That (release, Is.EqualTo (6000));
		cpu.WriteData (TCCR0B, 5); // clk/1024
		cpu.Cycles = release + 1023;
		cpu.Tick ();
		Assert.That (cpu.ReadData (TCNT0), Is.Zero, "one cycle before the first tick");
		cpu.Cycles = release + 1024;
		cpu.Tick ();
		Assert.That (cpu.ReadData (TCNT0), Is.EqualTo (1), "the first tick");
	}

	// Cycles at the CPU clock after a reset: the clock source cycles (start-up and 14 CK, divided by 8 with CKDIV8
	// programmed) and tTOUT in cycles of the 128 kHz watchdog oscillator (512 for 4.1 ms, 8,192 for 65 ms)
	// ATmega328P, Tables 9-4/9-6 (crystal), 9-9/9-10 (low frequency crystal), 9-12 (RC), 9-14 (128 kHz), 9-16 (external)
	[TestCase ("m328", 0xff, 0xdf, 16_000_000u, 16384 + 14 + 1_024_000, TestName = "ATmega328P crystal 16K CK, 14CK + 65 ms (Uno)")]
	[TestCase ("m328", 0xef, 0xdf, 16_000_000u, 16384 + 14 + 64_000, TestName = "ATmega328P crystal 16K CK, 14CK + 4.1 ms")]
	[TestCase ("m328", 0xdf, 0xdf, 16_000_000u, 16384 + 14, TestName = "ATmega328P crystal 16K CK, BOD: 14CK")]
	[TestCase ("m328", 0xc6, 0xdf, 16_000_000u, 258 + 14 + 64_000, TestName = "ATmega328P resonator 258 CK, 14CK + 4.1 ms")]
	[TestCase ("m328", 0xd6, 0xdf, 16_000_000u, 258 + 14 + 1_024_000, TestName = "ATmega328P resonator 258 CK, 14CK + 65 ms")]
	[TestCase ("m328", 0xe6, 0xdf, 16_000_000u, 1024 + 14, TestName = "ATmega328P resonator 1K CK, BOD: 14CK")]
	[TestCase ("m328", 0xf6, 0xdf, 16_000_000u, 1024 + 14 + 64_000, TestName = "ATmega328P resonator 1K CK, 14CK + 4.1 ms")]
	[TestCase ("m328", 0xc7, 0xdf, 16_000_000u, 1024 + 14 + 1_024_000, TestName = "ATmega328P resonator 1K CK, 14CK + 65 ms")]
	[TestCase ("m328", 0xff, 0xdf, 8_000_000u, 16384 + 14 + 512_000, TestName = "ATmega328P crystal at 8 MHz")]
	[TestCase ("m328", 0x7f, 0xdf, 16_000_000u, (16398 + 7) / 8 + 128_000, TestName = "ATmega328P crystal with CKDIV8: the hold runs at 2 MHz")]
	[TestCase ("m328", 0xe4, 0xdf, 16_000_000u, 1024 + 4 + 1_024_000, TestName = "ATmega328P low frequency crystal 1K CK, 4 CK + 65 ms")]
	[TestCase ("m328", 0xc5, 0xdf, 16_000_000u, 32768 + 4, TestName = "ATmega328P low frequency crystal 32K CK, 4 CK")]
	[TestCase ("m328", 0xe2, 0xdf, 8_000_000u, 6 + 14 + 512_000, TestName = "ATmega328P RC oscillator 6 CK, 14CK + 65 ms")]
	[TestCase ("m328", 0xd2, 0xdf, 8_000_000u, 6 + 14 + 32_000, TestName = "ATmega328P RC oscillator 6 CK, 14CK + 4.1 ms")]
	[TestCase ("m328", 0xc2, 0xdf, 8_000_000u, 6 + 14, TestName = "ATmega328P RC oscillator, BOD: 14CK")]
	[TestCase ("m328", 0xc2, 0x5f, 8_000_000u, 6 + 14 + 32_000, TestName = "ATmega328P RC oscillator, BOD, RSTDISBL programmed: 14CK + 4.1 ms")]
	[TestCase ("m328", 0xc3, 0x5f, 8_000_000u, 6 + 14 + 32_000, TestName = "ATmega328P 128 kHz oscillator, BOD, RSTDISBL programmed: 14CK + 4 ms")]
	[TestCase ("m328", 0xc0, 0x5f, 8_000_000u, 6 + 14, TestName = "ATmega328P external clock, BOD, RSTDISBL programmed: 14CK")]
	[TestCase ("m328", 0xd0, 0xdf, 8_000_000u, 6 + 14 + 32_000, TestName = "ATmega328P external clock 14CK + 4.1 ms")]
	// ATmega2560, Tables 10-4 to 10-14: the low frequency crystal adds 14 CK
	[TestCase ("m2560", 0xff, 0xd9, 16_000_000u, 16384 + 14 + 1_024_000, TestName = "ATmega2560 crystal 16K CK, 14CK + 65 ms (Mega)")]
	[TestCase ("m2560", 0xe4, 0xd9, 16_000_000u, 1024 + 14 + 1_024_000, TestName = "ATmega2560 low frequency crystal 1K CK, 14CK + 65 ms")]
	[TestCase ("m2560", 0xc5, 0xd9, 16_000_000u, 32768 + 14, TestName = "ATmega2560 low frequency crystal 32K CK, 14CK")]
	[TestCase ("m2560", 0xe2, 0xd9, 8_000_000u, 6 + 14 + 512_000, TestName = "ATmega2560 RC oscillator 14CK + 65 ms")]
	// ATtiny25/45/85, Tables 6-3 to 6-13
	[TestCase ("t85", 0xe2, 0xdf, 8_000_000u, 6 + 14 + 512_000, TestName = "ATtiny85 RC oscillator 6 CK, 14CK + 64 ms (default fuses)")]
	[TestCase ("t85", 0xc2, 0xdf, 8_000_000u, 6 + 14, TestName = "ATtiny85 RC oscillator, BOD: 14CK")]
	[TestCase ("t85", 0xc2, 0x5f, 8_000_000u, 6 + 14 + 32_000, TestName = "ATtiny85 RC oscillator, BOD, RSTDISBL programmed: 14CK + 4 ms")]
	[TestCase ("t85", 0xc4, 0x5f, 8_000_000u, 6 + 14 + 32_000, TestName = "ATtiny85 128 kHz oscillator, BOD, RSTDISBL programmed: 14CK + 4 ms")]
	[TestCase ("t85", 0xf1, 0xdf, 16_000_000u, 14 + 16384 + 1_088_000, TestName = "ATtiny85 PLL 14CK + 16K CK + 64 ms, and 4 ms from reset")]
	[TestCase ("t85", 0xc1, 0xdf, 16_000_000u, 14 + 1024 + 128_000, TestName = "ATtiny85 PLL 14CK + 1K CK + 4 ms, and 4 ms from reset")]
	[TestCase ("t85", 0xc3, 0xdf, 6_400_000u, 6 + 14 + 409_600, TestName = "ATtiny85 ATtiny15 mode, SUT 00: 14CK + 64 ms")]
	[TestCase ("t85", 0xe3, 0xdf, 6_400_000u, 6 + 14 + 25_600, TestName = "ATtiny85 ATtiny15 mode, SUT 10: 14CK + 4 ms")]
	[TestCase ("t85", 0xf3, 0xdf, 6_400_000u, 1 + 14, TestName = "ATtiny85 ATtiny15 mode, SUT 11: 1 CK, 14CK")]
	[TestCase ("t85", 0xf3, 0x5f, 6_400_000u, 1 + 14 + 25_600, TestName = "ATtiny85 ATtiny15 mode, SUT 11, RSTDISBL programmed: 14CK + 4 ms")]
	[TestCase ("t85", 0xc6, 0xdf, 8_000_000u, 1024 + 32_000, TestName = "ATtiny85 low frequency crystal 1K CK, 4 ms")]
	[TestCase ("t85", 0xe6, 0xdf, 8_000_000u, 32768 + 512_000, TestName = "ATtiny85 low frequency crystal 32K CK, 64 ms")]
	[TestCase ("t85", 0xff, 0xdf, 16_000_000u, 16384 + 14 + 1_024_000, TestName = "ATtiny85 crystal 16K CK, 14CK + 64 ms")]
	// ATtiny24/44/84, Tables 6-3 to 6-10
	[TestCase ("t84", 0xe2, 0xdf, 8_000_000u, 6 + 14 + 512_000, TestName = "ATtiny84 RC oscillator 14CK + 64 ms (default fuses)")]
	[TestCase ("t84", 0x62, 0xdf, 8_000_000u, (20 + 7) / 8 + 64_000, TestName = "ATtiny84 factory fuses with CKDIV8: the hold runs at 1 MHz")]
	[TestCase ("t84", 0xd6, 0xdf, 8_000_000u, 1024 + 512_000, TestName = "ATtiny84 low frequency crystal 1K CK, 64 ms")]
	// ATtiny13A, Tables 6-3, 6-5 and 6-6: SUT1:0 in low fuse bits 3:2, RSTDISBL high fuse bit 0, CKDIV8 low fuse bit 4
	[TestCase ("t13", 0x7a, 0xff, 9_600_000u, 6 + 14 + 614_400, TestName = "ATtiny13A RC oscillator 14CK + 64 ms (the preset)")]
	[TestCase ("t13", 0x72, 0xff, 9_600_000u, 6 + 14, TestName = "ATtiny13A RC oscillator, BOD: 14CK")]
	[TestCase ("t13", 0x72, 0xfe, 9_600_000u, 6 + 14 + 38_400, TestName = "ATtiny13A RC oscillator, BOD, RSTDISBL programmed: 14CK + 4 ms")]
	[TestCase ("t13", 0x70, 0xfe, 9_600_000u, 6 + 14, TestName = "ATtiny13A external clock, BOD, RSTDISBL programmed: 14CK")]
	[TestCase ("t13", 0x6a, 0xff, 9_600_000u, (20 + 7) / 8 + 76_800, TestName = "ATtiny13A factory fuses with CKDIV8: the hold runs at 1.2 MHz")]
	public void DelayFromTheFuses (string chip, int lowFuse, int highFuse, uint hz, int expected)
	{
		var (config, clockConfig, flashWords) = chip switch {
			"m328" => (SelfProgrammingPeripheral.Atmega328PConfig, ClockPeripheral.ClockConfig, 0x4000),
			"m2560" => (SelfProgrammingPeripheral.Atmega2560Config, ClockPeripheral.ClockConfig, 0x20000),
			"t85" => (SelfProgrammingPeripheral.Attiny85Config, ClockPeripheral.Attiny85ClockConfig, 0x1000),
			"t84" => (SelfProgrammingPeripheral.Attiny84Config, ClockPeripheral.AttinyX4ClockConfig, 0x1000),
			_ => (SelfProgrammingPeripheral.Attiny13Config, ClockPeripheral.Attiny13ClockConfig, 0x200),
		};
		var cpu = new AvrCpu (new ushort[flashWords]);
		var clock = new ClockPeripheral (cpu, hz, clockConfig);
		var programming = new SelfProgrammingPeripheral (cpu, config, hz) {
			LowFuse = (byte)lowFuse,
			HighFuse = (byte)highFuse,
		};
		Assert.That (cpu.ResetDelayCycles, Is.EqualTo (expected));

		// And a reset holds the chip that long
		cpu.Cycles = 1000;
		cpu.Reset ();
		Assert.That (cpu.Cycles, Is.EqualTo (1000 + (ulong)expected));
	}
}
