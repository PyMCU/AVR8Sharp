using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// One count of the timer covers every timer clock since the last one: several when an
/// instruction takes several cycles at prescaler 1, many when the host moves Cycles ahead.
/// The result has to be the one the clocks give one at a time (ATmega328P datasheet,
/// chapter 15 "8-bit Timer/Counter0 with PWM"). Both schedules share this code, so
/// TimerLazySchedulingTests cannot see a mistake here.
/// </summary>
[TestFixture]
public class TimerMultiClockCount
{
	private const ushort TIFR0 = 0x35;
	private const ushort TCCR0A = 0x44;
	private const ushort TCCR0B = 0x45;
	private const ushort TCNT0 = 0x46;
	private const ushort OCR0A = 0x47;
	private const byte TOV0 = 1;
	private const byte OCF0A = 2;
	private const byte WGM00 = 1;
	private const byte WGM01 = 2;
	private const byte WGM02 = 8;
	private const byte CS00 = 1;

	[TestCase (false)]
	[TestCase (true)]
	public void PhaseCorrectCountOfMoreThan255Clocks (bool eager)
	{
		var cpu = NewCpu (eager);
		cpu.WriteData (TCCR0A, WGM00); // Phase correct PWM, TOP = 0xFF
		cpu.WriteData (TCCR0B, CS00);
		Step (cpu, 1); // The count event applies the clock select: TCNT0 counts from 0 now

		// Up to TOP in 255 clocks, down to BOTTOM in 255 more (TOV0), then up again for 90
		Step (cpu, 600);
		Assert.Multiple (() => {
			Assert.That (cpu.ReadData (TCNT0), Is.EqualTo (90), "TCNT0 after 600 clocks");
			Assert.That (cpu.Mmio.Data[TIFR0] & TOV0, Is.EqualTo (TOV0), "TOV0");
		});
		Step (cpu, 1);
		Assert.That (cpu.ReadData (TCNT0), Is.EqualTo (91), "TCNT0 one clock later, still counting up");
	}

	[TestCase (false)]
	[TestCase (true)]
	public void PhaseCorrectAboveTopCountsLikeOneClockAtATime (bool eager)
	{
		foreach (var cyclesPerStep in new[] { 1, 4 }) {
			var cpu = NewCpu (eager);
			cpu.WriteData (OCR0A, 2); // Buffered: TOP becomes 2 at the first count, from TOP = 0
			cpu.WriteData (TCCR0A, WGM00); // Phase correct PWM, TOP = OCR0A
			cpu.WriteData (TCCR0B, WGM02 | CS00);
			Step (cpu, 1);
			Step (cpu, 1);
			cpu.WriteData (TCNT0, 0xfe); // Above TOP
			Step (cpu, 1);
			Assert.That (cpu.ReadData (TCNT0), Is.EqualTo (0xfe));
			cpu.WriteData (TIFR0, 0xff);

			// Up to MAX, round to BOTTOM, up to TOP (OCF0A) by clock 4, down to BOTTOM (TOV0)
			// by clock 6, up to TOP again by clock 8
			Assert.Multiple (() => {
				for (var clock = cyclesPerStep; clock <= 4; clock += cyclesPerStep) Step (cpu, cyclesPerStep);
				Assert.That (cpu.ReadData (TCNT0), Is.EqualTo (2), $"TCNT0 at clock 4, {cyclesPerStep} clocks per count");
				Assert.That (cpu.Mmio.Data[TIFR0] & OCF0A, Is.EqualTo (OCF0A), $"OCF0A at TOP, {cyclesPerStep} clocks per count");
				for (var clock = cyclesPerStep; clock <= 4; clock += cyclesPerStep) Step (cpu, cyclesPerStep);
				Assert.That (cpu.ReadData (TCNT0), Is.EqualTo (2), $"TCNT0 at clock 8, {cyclesPerStep} clocks per count");
				Assert.That (cpu.Mmio.Data[TIFR0] & TOV0, Is.EqualTo (TOV0), $"TOV0 at BOTTOM, {cyclesPerStep} clocks per count");
			});
		}
	}

	[TestCase (false)]
	[TestCase (true)]
	public void CtcAfterResetCountsToTheResetTop (bool eager)
	{
		var cpu = NewCpu (eager, out var timer);
		cpu.WriteData (OCR0A, 9);
		cpu.WriteData (TCCR0A, WGM01); // CTC, TOP = OCR0A
		cpu.WriteData (TCCR0B, CS00);
		for (var i = 0; i < 5; i++) Step (cpu, 1);

		// Reset() clears OCR0A, so TOP is 0, and the count event takes TCCR0B up again
		timer.Reset ();
		for (var i = 0; i < 20; i++) {
			Step (cpu, 1);
			Assert.That (cpu.ReadData (TCNT0), Is.Zero, $"TCNT0 {i + 1} clocks after Reset()");
		}
	}

	private static AvrCpu NewCpu (bool eager) => NewCpu (eager, out _);

	private static AvrCpu NewCpu (bool eager, out TimerPeripheral timer)
	{
		var cpu = new AvrCpu (new ushort[0x400]);
		timer = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config) { EagerScheduling = eager };
		return cpu;
	}

	private static void Step (AvrCpu cpu, int cycles)
	{
		cpu.Cycles += (ulong)cycles;
		cpu.Tick ();
	}
}
