using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

[TestFixture]
public class ClockGateTests
{
	const int SMCR = 0x53;

	static void Advance (AvrCpu cpu, ulong cycles)
	{
		cpu.Cycles += cycles;
		cpu.Tick ();
	}

	[Test (Description = "A stopped clock stands still and carries on from where it was")]
	public void CyclesStandStillWhileStopped ()
	{
		var cpu = new AvrCpu (new ushort[0x100], 512);
		var clock = cpu.CreateClockGate (ClockKind.Io);
		Advance (cpu, 100);
		Assert.That (clock.Cycles, Is.EqualTo (100));

		clock.PowerReduced = true;
		Advance (cpu, 1000);
		Assert.Multiple (() => {
			Assert.That (clock.Running, Is.False);
			Assert.That (clock.Cycles, Is.EqualTo (100));
		});

		clock.PowerReduced = false;
		Advance (cpu, 50);
		Assert.That (clock.Cycles, Is.EqualTo (150));
	}

	[Test (Description = "An event scheduled on a clock waits while the clock is stopped and keeps the cycles it had left")]
	public void EventsWaitForTheirClock ()
	{
		var cpu = new AvrCpu (new ushort[0x100], 512);
		var clock = cpu.CreateClockGate (ClockKind.Io);
		var ranAt = 0UL;
		var free = 0UL;
		var handle = cpu.ScheduleClockEvent (() => ranAt = cpu.Cycles, 100, clock);
		cpu.ScheduleClockEvent (() => free = cpu.Cycles, 500);

		Advance (cpu, 40);
		clock.PowerReduced = true;
		Advance (cpu, 1000);
		Assert.Multiple (() => {
			Assert.That (ranAt, Is.Zero, "its clock is stopped");
			Assert.That (free, Is.EqualTo (1040), "an event on the CPU's own cycles ran");
			Assert.That (cpu.IsClockEventPending (handle), Is.True, "the handle still names the waiting occurrence");
		});

		clock.PowerReduced = false;
		Advance (cpu, 59);
		Assert.That (ranAt, Is.Zero);
		Advance (cpu, 1);
		Assert.That (ranAt, Is.EqualTo (1100), "sixty cycles of its clock were left");
	}

	[Test (Description = "A waiting occurrence can be cancelled, and scheduling on a stopped clock waits too")]
	public void CancelAndScheduleWhileStopped ()
	{
		var cpu = new AvrCpu (new ushort[0x100], 512);
		var clock = cpu.CreateClockGate (ClockKind.Io);
		var first = 0;
		var second = 0UL;
		var handle = cpu.ScheduleClockEvent (() => first++, 10, clock);

		clock.PowerReduced = true;
		var late = cpu.ScheduleClockEvent (() => second = cpu.Cycles, 20, clock);
		Assert.Multiple (() => {
			Assert.That (cpu.CancelClockEvent (handle), Is.True);
			Assert.That (cpu.CancelClockEvent (handle), Is.False);
			Assert.That (cpu.IsClockEventPending (late), Is.True);
		});

		Advance (cpu, 100);
		clock.PowerReduced = false;
		Advance (cpu, 20);
		Assert.Multiple (() => {
			Assert.That (first, Is.Zero);
			Assert.That (second, Is.EqualTo (120));
		});
	}

	// SE with: idle, ADC noise reduction, power-down, power-save, standby, extended standby
	[TestCase (0x01, true, true, true, TestName = "Idle stops no clock")]
	[TestCase (0x03, false, true, true, TestName = "ADC noise reduction stops clkI/O")]
	[TestCase (0x05, false, false, false, TestName = "Power-down stops every clock")]
	[TestCase (0x07, false, false, true, TestName = "Power-save leaves the asynchronous timer")]
	[TestCase (0x0D, false, false, false, TestName = "Standby stops every clock")]
	[TestCase (0x0F, false, false, true, TestName = "Extended standby leaves the asynchronous timer")]
	public void SleepModesStopTheirClocks (int smcr, bool io, bool adc, bool asynchronous)
	{
		var cpu = Sleeping (smcr, out var gates);

		Assert.Multiple (() => {
			Assert.That (cpu.IsSleeping, Is.True);
			Assert.That (gates.Io.Running, Is.EqualTo (io));
			Assert.That (gates.Adc.Running, Is.EqualTo (adc));
			Assert.That (gates.Asynchronous.Running, Is.EqualTo (asynchronous));
		});
	}

	[Test (Description = "Waking restarts the clocks after the oscillator start-up time; the time asleep is not on them")]
	public void WakeUpRestartsTheClocks ()
	{
		var cpu = Sleeping (0x05, out var gates);
		cpu.OscillatorStartUpCycles = 1000;
		var ioBefore = gates.Io.Cycles;
		var interrupt = new InterruptConfig (0x10, 0x6e, 1, 0x35, 1);
		cpu.Mmio.Data[0x6e] = 1;
		cpu.Mmio.Data[0x5f] = 0x80;

		Advance (cpu, 50_000);
		cpu.SetInterruptFlag (interrupt);
		cpu.Tick ();
		var requestedAt = cpu.Cycles;
		Assert.That (gates.Io.Running, Is.False, "the oscillator is starting");

		cpu.SleepLimit = ulong.MaxValue;
		var decoder = new NativeLutDecoder ();
		while (cpu.IsSleeping) {
			decoder.Decode (cpu);
			cpu.Tick ();
		}

		Assert.Multiple (() => {
			Assert.That (cpu.Cycles, Is.EqualTo (requestedAt + 1000 + 4 + 4));
			Assert.That (gates.Io.Running, Is.True);
			// four cycles of halt and the interrupt response, with the clock running again
			Assert.That (gates.Io.Cycles, Is.EqualTo (ioBefore + 4 + 4));
		});
	}

	[Test (Description = "A clock created while the CPU sleeps starts as the sleep mode leaves it")]
	public void GateCreatedAsleepFollowsTheSleepMode ()
	{
		var powerDown = Sleeping (0x05, out _);
		var idle = Sleeping (0x01, out _);

		Assert.Multiple (() => {
			Assert.That (powerDown.CreateClockGate (ClockKind.Io).Running, Is.False);
			Assert.That (idle.CreateClockGate (ClockKind.Io).Running, Is.True);
		});
	}

	[Test (Description = "A reset restarts the clocks and drops the occurrences that were waiting")]
	public void ResetRestartsTheClocks ()
	{
		var cpu = Sleeping (0x05, out var gates);
		gates.Adc.PowerReduced = true;
		var handle = cpu.ScheduleClockEvent (() => Assert.Fail ("dropped by the reset"), 10, gates.Io);

		cpu.Reset ();
		Advance (cpu, 100);

		Assert.Multiple (() => {
			Assert.That (gates.Io.Running, Is.True);
			Assert.That (gates.Adc.Running, Is.True);
			Assert.That (cpu.IsClockEventPending (handle), Is.False);
		});
	}

	static AvrCpu Sleeping (int smcr, out (ClockGate Io, ClockGate Adc, ClockGate Asynchronous) gates)
	{
		var cpu = new AvrCpu (new AsmProgram ("SLEEP").Compile ().Program, 512);
		gates = (cpu.CreateClockGate (ClockKind.Io), cpu.CreateClockGate (ClockKind.Adc), cpu.CreateClockGate (ClockKind.Asynchronous));
		cpu.Mmio.Data[SMCR] = (byte)smcr;
		new NativeLutDecoder ().Decode (cpu);
		cpu.Tick ();
		return cpu;
	}
}

[TestFixture]
public class PowerReductionTests
{
	const int PRR = 0x40;      // ATtiny85
	const int TCCR1 = 0x50;
	const int PRTIM1 = 1 << 3;

	[Test (Description = "\"The current state of the peripheral is frozen\": a timer stops with its PRR bit and carries on when it is cleared")]
	public void PrrBitFreezesItsPeripheral ()
	{
		var cpu = new AvrCpu (new ushort[0x100], 512);
		var timer = new AVR8Sharp.Core.Peripherals.AttinyTimer1Peripheral (cpu);
		var adc = cpu.CreateClockGate (ClockKind.Adc);
		_ = new AVR8Sharp.Core.Peripherals.PowerReductionPeripheral (cpu, PRR, adc, null, null, timer.ClockGate);
		cpu.WriteData (TCCR1, 0x01);   // CK/1
		cpu.Cycles += 10;
		cpu.Tick ();
		var before = timer.DebugTCNT;

		cpu.WriteData (PRR, PRTIM1);
		cpu.Cycles += 100;
		cpu.Tick ();
		Assert.Multiple (() => {
			Assert.That (timer.DebugTCNT, Is.EqualTo (before));
			Assert.That (adc.Running, Is.True, "only the bit that was written");
		});

		cpu.WriteData (PRR, 0);
		cpu.Cycles += 20;
		cpu.Tick ();
		Assert.That (timer.DebugTCNT, Is.EqualTo (before + 20));
	}

	[Test (Description = "A reset clears PRR and restarts the clocks")]
	public void ResetClearsPrr ()
	{
		var cpu = new AvrCpu (new ushort[0x100], 512) { RamStart = 0x60 };
		var clock = cpu.CreateClockGate (ClockKind.Io);
		_ = new AVR8Sharp.Core.Peripherals.PowerReductionPeripheral (cpu, PRR, null, null, null, clock);
		cpu.WriteData (PRR, PRTIM1);
		Assert.That (clock.Running, Is.False);

		cpu.Reset ();

		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[PRR], Is.Zero);
			Assert.That (clock.Running, Is.True);
		});
	}
}
