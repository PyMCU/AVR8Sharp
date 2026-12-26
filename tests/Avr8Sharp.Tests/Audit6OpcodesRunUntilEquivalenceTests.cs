using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// <see cref="NativeLutDecoder.RunUntil"/> against the loop of the other decoders (AvrRunner.RunLoop: SleepLimit set
/// to the target, then Decode and Tick until the cycle counter reaches it), on one firmware that sleeps, takes
/// interrupts, reads a timer register in the second cycle of LDS, is reset by its watchdog with a reset time-out
/// that a run can end inside, and is reset by the host; a clock event of the test lands at random cycles, inside
/// multi-cycle instructions too. Two CPUs in one process, one per loop: the whole state and the date of every
/// event must be the same at every target.
/// </summary>
[TestFixture]
public class Audit6OpcodesRunUntilEquivalenceTests
{
	private const string Firmware = @"
        RJMP main
.org 0x38               ; TIMER0 COMPA
        RJMP isr
.org 0x40               ; TIMER0 OVF
        RJMP isr
isr:    PUSH r16
        IN r16, 0x3f
        INC r17
        LDS r19, 0x46   ; TCNT0, read in the second cycle
        OUT 0x3f, r16
        POP r16
        RETI
main:   LDI r16, 0x01   ; TCCR0B = CS00
        OUT 0x25, r16
        LDI r16, 0x80   ; OCR0A
        OUT 0x27, r16
        LDI r16, 0x03   ; TIMSK0 = OCIE0A | TOIE0
        STS 0x6e, r16
        LDI r16, 0x01   ; SMCR = SE, idle
        OUT 0x33, r16
        LDI r16, 0x18   ; WDTCSR = WDCE | WDE, then WDE alone: reset after 16 ms
        STS 0x60, r16
        LDI r16, 0x08
        STS 0x60, r16
        SEI
loop:   LDS r20, 0x46
        IN r21, 0x26
        ADD r22, r20
        SLEEP
        LDI r24, 0x23
        LDI r25, 0x00
spin:   SBIW r24, 1
        BRNE spin
        CLI
        RCALL sub
        SEI
        PUSH r22
        POP r23
        STS 0x0120, r23
        LDI r30, 0x00
        LDI r31, 0x00
        LPM r0, Z+
        IN r16, 0x3f
        ORI r16, 0x80
        OUT 0x3f, r16
        RJMP loop
sub:    ADD r18, r17
        RET
";

	private sealed class Rig
	{
		public readonly AvrCpu Cpu;
		public readonly List<string> Log = [];

		public Rig (byte[] program)
		{
			Cpu = new AvrCpu (program, 2048) { ResetDelayCycles = 1000 };
			_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
			var clock = new ClockPeripheral (Cpu, 16_000_000, ClockPeripheral.ClockConfig);
			_ = new WatchdogPeripheral (Cpu, WatchdogPeripheral.WatchdogConfig, clock);
			Cpu.OnInterruptDispatch += (vector, pc) => Log.Add ($"irq {vector} from {pc} at {Cpu.Cycles}");
			Cpu.OnSleep += mode => Log.Add ($"sleep {mode} at {Cpu.Cycles}");
			Cpu.OnPeripheralReset += () => Log.Add ($"reset at {Cpu.Cycles}, event cycle {Cpu.EventCycle}, held {Cpu.InReset}");
		}

		public void Schedule (int delay) =>
			Cpu.ScheduleClockEvent (() => Log.Add ($"event of {Cpu.EventCycle} served at {Cpu.Cycles}, PC {Cpu.Pc}"), delay);

		public string State ()
		{
			var c = Cpu;
			return $"PC {c.Pc} cycles {c.Cycles} SREG {c.Sreg} SP {c.Sp} sleeping {c.IsSleeping} reset {c.InReset} " +
			       $"next event {c._nextEventCycle} next irq {c._nextInterrupt} halted {c._haltedUntil}";
		}
	}

	[Test (Description = "NativeLutDecoder.RunUntil is documented as \"the same as calling Decode and Cpu.Tick in a loop\": with sleep, " +
	                     "interrupts, the hold after SEI, RETI and OUT SREG, a load whose access a clock event precedes, a watchdog reset whose " +
	                     "time-out a run ends inside, host resets and a clock event inside multi-cycle instructions, the state and the dates are equal")]
	public void RunUntil_Equals_Decode_And_Tick_Through_Sleep_Resets_And_Events ()
	{
		var program = new AsmProgram (Firmware).Compile ().Program;
		var stepped = new Rig (program);
		var looped = new Rig (program);
		var rng = new Random (6);
		int endedHeld = 0, endedAsleep = 0;

		for (var chunk = 0; chunk < 30_000; chunk++) {
			if (chunk % 3_000 == 2_999) {
				stepped.Cpu.Reset ();
				looped.Cpu.Reset ();
			}
			if (rng.Next (3) == 0) {
				var delay = rng.Next (1, 300);
				stepped.Schedule (delay);
				looped.Schedule (delay);
			}
			var target = stepped.Cpu.Cycles + (ulong)rng.Next (0, 400);

			var cpu = stepped.Cpu;
			var decoder = new NativeLutDecoder ();
			var instructions = 0L;
			cpu.SleepLimit = target;
			while (cpu.Cycles < target) {
				decoder.Decode (cpu);
				cpu.Tick ();
				instructions++;
			}
			var executed = new NativeLutDecoder ().RunUntil (looped.Cpu, target);

			var (s, l) = (stepped.State (), looped.State ());
			if (s != l || !looped.Cpu.Mmio.Data.AsSpan ().SequenceEqual (cpu.Mmio.Data) || !looped.Log.SequenceEqual (stepped.Log))
				Assert.Fail ($"Chunk {chunk}, target {target}:\n Decode + Tick ({instructions} instructions): {s}\n RunUntil ({executed}): {l}\n" +
				             $" last log entries: {string.Join (" | ", stepped.Log.TakeLast (3))}\n vs {string.Join (" | ", looped.Log.TakeLast (3))}");
			if (cpu.IsSleeping) endedAsleep++;
			if (cpu.InReset) endedHeld++;
		}
		var sleeps = stepped.Log.Count (e => e.StartsWith ("sleep"));
		TestContext.Out.WriteLine ($"{stepped.Log.Count} log entries, {sleeps} sleeps, {endedAsleep} runs ended asleep, {endedHeld} ended in a reset hold");
		Assert.Multiple (() => {
			Assert.That (sleeps, Is.GreaterThan (1000), "sleeps entered");
			Assert.That (endedAsleep, Is.GreaterThan (1000), "runs that ended asleep");
			Assert.That (endedHeld, Is.GreaterThan (10), "runs that ended inside a reset time-out");
			Assert.That (stepped.Log.Count (e => e.StartsWith ("event") && !e.StartsWith ("event of " + e.Split (' ')[2] + " served at " + e.Split (' ')[2])),
				Is.GreaterThan (100), "test events served later than their own cycle (inside an instruction)");
			Assert.That (stepped.Log.Count (e => e.StartsWith ("reset")), Is.GreaterThan (2 * (30_000 / 3_000) + 10), "watchdog resets (two entries each, assertion and release) as well as host resets");
		});
	}
}
