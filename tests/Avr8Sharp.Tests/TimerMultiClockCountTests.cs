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
	private const byte TOV0 = 1;
	private const byte WGM00 = 1;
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

	private static AvrCpu NewCpu (bool eager)
	{
		var cpu = new AvrCpu (new ushort[0x400]);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config) { EagerScheduling = eager };
		return cpu;
	}

	private static void Step (AvrCpu cpu, int cycles)
	{
		cpu.Cycles += (ulong)cycles;
		cpu.Tick ();
	}
}
