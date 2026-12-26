using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AVR8Sharp.Core.Utils;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

[TestFixture]
public class SleepTests
{
	const int SMCR = 0x53;
	const int MCUCR = 0x55;
	const int SREG = 0x5F;
	const int R20 = 20;
	const int R21 = 21;
	const int SE = 0x01;
	const int SM_POWER_DOWN = 0x04;
	const int SM_STANDBY = 0x0C;

	// An interrupt the test raises by hand: vector at word 0x10, enabled by bit 0 of 0x6e
	static readonly InterruptConfig HostInterrupt = new (0x10, 0x6e, 1, 0x35, 1);

	// Sleeps over and over. r20 counts the times the main line came back from SLEEP, r21 the ISRs.
	static string Firmware (string before = "SEI") => $@"
        RJMP main
.org 0x20
        INC r21
        RETI
main:   LDI r16, 0x01
        STS 0x6e, r16
        {before}
loop:   SLEEP
        INC r20
        RJMP loop
";

	static AvrCpu Build (string source, int smcr = SE)
	{
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 8192);
		cpu.Mmio.Data[SMCR] = (byte)smcr;
		return cpu;
	}

	static void Step (AvrCpu cpu, int instructions, IInstructionDecoder? decoder = null)
	{
		decoder ??= new NativeLutDecoder ();
		for (var i = 0; i < instructions; i++) {
			decoder.Decode (cpu);
			cpu.Tick ();
		}
	}

	// Runs the sleeping CPU until it is awake again; the start-up time passes in one step
	static void StepUntilAwake (AvrCpu cpu, int limit = 100)
	{
		cpu.SleepLimit = ulong.MaxValue;
		for (var i = 0; cpu.IsSleeping; i++) {
			Assert.That (i, Is.LessThan (limit), "still asleep");
			Step (cpu, 1);
		}
		cpu.SleepLimit = 0;
	}

	[Test (Description = "\"the SE bit in SMCR must be written to logic one and a SLEEP instruction must be executed\"")]
	public void WithoutSleepEnable_SleepDoesNothing ()
	{
		var cpu = Build (Firmware (), smcr: 0);
		var raised = 0;
		cpu.OnSleep += _ => raised++;

		Step (cpu, 100);

		Assert.Multiple (() => {
			Assert.That (cpu.IsSleeping, Is.False);
			Assert.That (cpu.Mmio.Data[R20], Is.GreaterThan (20), "the loop kept running");
			Assert.That (raised, Is.Zero);
		});
	}

	[Test (Description = "With SE set the CPU stops on the SLEEP: nothing after it runs, time still passes")]
	public void WithSleepEnable_TheCpuStops ()
	{
		var cpu = Build (Firmware ());
		var modes = new List<byte> ();
		cpu.OnSleep += modes.Add;

		Step (cpu, 100);
		var sleepAt = cpu.Pc;
		var cycles = cpu.Cycles;
		Step (cpu, 100);

		Assert.Multiple (() => {
			Assert.That (cpu.IsSleeping, Is.True);
			Assert.That (cpu.SleepMode, Is.EqualTo (SleepMode.Idle));
			Assert.That (cpu.Mmio.Data[R20], Is.Zero);
			Assert.That (cpu.Pc, Is.EqualTo (sleepAt));
			Assert.That (cpu.Cycles, Is.EqualTo (cycles + 100));
			Assert.That (modes, Is.EqualTo (new byte[] { 0 }), "raised once, on entry");
		});
	}

	[Test (Description = "\"halted for four cycles in addition to the start-up time, executes the interrupt routine, and resumes execution from the instruction following SLEEP\"")]
	public void EnabledInterrupt_WakesTheCpu ()
	{
		var cpu = Build (Firmware ());
		Step (cpu, 100);
		var sleepAt = cpu.Pc;
		uint pushed = 0;
		cpu.OnInterruptDispatch += (_, pc) => pushed = pc;

		var raisedAt = cpu.Cycles;
		cpu.SetInterruptFlag (HostInterrupt);
		Step (cpu, 1);   // the SLEEP that sees the request
		Assert.That (cpu.IsSleeping, Is.True, "the wake-up has only begun");
		Step (cpu, 1);   // the SLEEP that ends the sleep, and the interrupt

		Assert.Multiple (() => {
			Assert.That (cpu.IsSleeping, Is.False);
			Assert.That (cpu.Pc, Is.EqualTo (0x10), "in the vector");
			Assert.That (pushed, Is.EqualTo (sleepAt + 1), "returns to the instruction after SLEEP");
			// one cycle in which the request is seen, four of wake-up, four of interrupt response
			Assert.That (cpu.Cycles, Is.EqualTo (raisedAt + 1 + 4 + 4));
		});

		Step (cpu, 3);   // INC r21, RETI, INC r20
		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[R21], Is.EqualTo (1));
			Assert.That (cpu.Mmio.Data[R20], Is.EqualTo (1));
		});
	}

	[Test (Description = "With I clear no interrupt is served, so none wakes the CPU")]
	public void GlobalInterruptsOff_NothingWakes ()
	{
		var cpu = Build (Firmware (before: "CLI"));
		Step (cpu, 100);

		cpu.SetInterruptFlag (HostInterrupt);
		Step (cpu, 1000);

		Assert.Multiple (() => {
			Assert.That (cpu.IsSleeping, Is.True);
			Assert.That (cpu.Mmio.Data[R21], Is.Zero);
		});
	}

	[Test (Description = "sei(); sleep_cpu(); with a request already pending: SLEEP runs, the ISR follows, the main line continues")]
	public void RequestPendingBeforeSeiSleep_IsServedAfterTheSleep ()
	{
		var cpu = Build (Firmware ());
		var slept = 0;
		cpu.OnSleep += _ => slept++;
		Step (cpu, 3);   // RJMP, LDI, STS: the interrupt is enabled, I is still clear
		cpu.SetInterruptFlag (HostInterrupt);

		Step (cpu, 6);   // SEI, SLEEP, the SLEEP that wakes, INC r21, RETI, INC r20

		Assert.Multiple (() => {
			Assert.That (slept, Is.EqualTo (1), "the instruction after SEI ran before the interrupt");
			Assert.That (cpu.Mmio.Data[R21], Is.EqualTo (1));
			Assert.That (cpu.Mmio.Data[R20], Is.EqualTo (1));
		});
	}

	[Test (Description = "A reset ends the sleep")]
	public void Reset_WakesTheCpu ()
	{
		var cpu = Build (Firmware ());
		Step (cpu, 100);

		cpu.Reset ();
		cpu.Mmio.Data[SMCR] = 0;
		Step (cpu, 20);

		Assert.Multiple (() => {
			Assert.That (cpu.IsSleeping, Is.False);
			Assert.That (cpu.Mmio.Data[R20], Is.GreaterThan (0));
		});
	}

	[TestCase (SE | SM_POWER_DOWN, SleepMode.PowerDown, 16384)]
	[TestCase (SE | SM_STANDBY, SleepMode.Standby, 6)]
	[TestCase (SE, SleepMode.Idle, 0)]
	public void WakeUp_AddsTheStartUpTimeOfTheMode (int smcr, SleepMode mode, int startUp)
	{
		var cpu = Build (Firmware (), smcr);
		cpu.OscillatorStartUpCycles = 16384;
		Step (cpu, 100);

		var raisedAt = cpu.Cycles;
		cpu.SetInterruptFlag (HostInterrupt);
		StepUntilAwake (cpu);

		Assert.Multiple (() => {
			Assert.That (cpu.SleepMode, Is.EqualTo (mode));
			Assert.That (cpu.Pc, Is.EqualTo (0x10), "in the vector");
			// one cycle in which the request is seen, the start-up time, four of halt, four of interrupt response
			Assert.That (cpu.Cycles, Is.EqualTo (raisedAt + 1 + (ulong)startUp + 4 + 4));
		});
	}

	[Test (Description = "ATtiny85: SE and SM1:0 are bits 5 and 4:3 of MCUCR; 0x53 is TCCR0B there")]
	public void TinyLayout_ReadsMcucr ()
	{
		var cpu = Build (Firmware (), smcr: 0x03);   // TCCR0B = clk/64, as millis() leaves it
		cpu.SleepConfig = SleepConfig.McucrTiny;
		var modes = new List<byte> ();
		cpu.OnSleep += modes.Add;

		Step (cpu, 50);
		Assert.That (cpu.IsSleeping, Is.False, "SE is clear in MCUCR");

		cpu.Mmio.Data[MCUCR] = 0x20 | 0x10;   // SE, SM1: power-down
		Step (cpu, 50);

		Assert.Multiple (() => {
			Assert.That (cpu.IsSleeping, Is.True);
			Assert.That (cpu.SleepMode, Is.EqualTo (SleepMode.PowerDown));
			Assert.That (modes, Is.EqualTo (new byte[] { 2 }));
		});
	}

	[Test (Description = "RunUntil passes a sleep in one step and stops on its target")]
	public void RunUntil_DoesNotStepThroughTheSleep ()
	{
		var cpu = Build (Firmware ());
		var decoder = new NativeLutDecoder ();
		var target = 1_000_000_000UL;

		var executed = decoder.RunUntil (cpu, target);

		Assert.Multiple (() => {
			Assert.That (cpu.Cycles, Is.EqualTo (target));
			Assert.That (cpu.IsSleeping, Is.True);
			Assert.That (executed, Is.LessThan (20));
		});
	}

	// ── What may wake the CPU, and when ───────────────────────────────────────

	const int EICRA = 0x69;
	const int EIMSK = 0x3d;
	const int EIFR = 0x3c;
	const int SM_ADC = 0x02;

	// Every vector of the ATmega328P runs INC r21, RETI. The main line sleeps and counts its returns in r20.
	static string VectorFirmware ()
	{
		var source = new System.Text.StringBuilder ("        RJMP main\n        NOP\n");
		for (var vector = 1; vector < 26; vector++) source.Append ("        INC r21\n        RETI\n");
		return source.Append ("main:   SEI\nloop:   SLEEP\n        INC r20\n        RJMP loop\n").ToString ();
	}

	static GpioPort PortDWithInt0 (AvrCpu cpu, bool edgeNeedsIoClock) => new (cpu, new GpioPortConfig (
		pin: 0x29, ddr: 0x2a, port: 0x2b,
		externalInterrupts: [null, null, new ExternalInterrupt (eicr: EICRA, eimsk: EIMSK, eifr: EIFR, iscOffset: 0, index: 0, interrupt: 2, edgeNeedsIoClock: edgeNeedsIoClock)]));

	// Lets a sleeping CPU pass to whatever it waits for, and gives a woken one time for its ISR
	static void Wait (AvrCpu cpu, int instructions = 100)
	{
		cpu.SleepLimit = ulong.MaxValue;
		Step (cpu, instructions);
		cpu.SleepLimit = 0;
	}

	[TestCase (SE | SM_POWER_DOWN, true, false, TestName = "An edge that needs the I/O clock does not wake from power-down")]
	[TestCase (SE | SM_ADC, true, false, TestName = "An edge that needs the I/O clock does not wake from ADC noise reduction")]
	[TestCase (SE, true, true, TestName = "An edge that needs the I/O clock wakes from idle")]
	[TestCase (SE | SM_POWER_DOWN, false, true, TestName = "An edge detected asynchronously wakes from power-down")]
	public void ExternalInterruptEdge (int smcr, bool edgeNeedsIoClock, bool wakes)
	{
		var cpu = Build (VectorFirmware (), smcr);
		var port = PortDWithInt0 (cpu, edgeNeedsIoClock);
		port.SetPinValue (2, true);
		cpu.WriteData (EICRA, 0x02);   // falling edge
		cpu.WriteData (EIMSK, 0x01);
		Step (cpu, 100);
		Assert.That (cpu.IsSleeping, Is.True);

		port.SetPinValue (2, false);
		Wait (cpu);

		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[R21], Is.EqualTo (wakes ? 1 : 0));
			Assert.That (cpu.Mmio.Data[EIFR] & 1, Is.Zero, wakes ? "served" : "the edge was not seen at all");
		});
	}

	// "If a logic high level ("one") is present on an asynchronous external interrupt pin configured as "Interrupt on
	// Rising Edge, Falling Edge, or Any Logic Change on Pin" while the external interrupt is not enabled, the
	// corresponding External Interrupt Flag will be set when resuming from the above mentioned Sleep mode, as the
	// clamping in these sleep mode produces the requested logic change" (ATmega328P, 14.2.5): power-down, power-save
	// and standby clamp the input, idle does not
	[TestCase (SE | SM_POWER_DOWN, 0x03, true, false, 1, TestName = "A high level on INT0 (rising, masked) sets INTF0 on waking from power-down")]
	[TestCase (SE | SM_STANDBY, 0x02, true, false, 1, TestName = "A high level on INT0 (falling, masked) sets INTF0 on waking from standby")]
	[TestCase (SE, 0x03, true, false, 0, TestName = "A high level on INT0 (rising, masked) sets no flag on waking from idle")]
	[TestCase (SE | SM_POWER_DOWN, 0x03, false, true, 0, TestName = "A pulse on a clamped INT0 (rising, masked) sets no flag")]
	[TestCase (SE, 0x03, false, true, 1, TestName = "A pulse on INT0 (rising, masked) in idle sets INTF0")]
	public void ClampedExternalInterruptPin (int smcr, int eicra, bool high, bool pulse, int intf0)
	{
		var cpu = Build (VectorFirmware (), smcr);
		var port = PortDWithInt0 (cpu, edgeNeedsIoClock: false);
		cpu.Mmio.Data[HostInterrupt.EnableRegister] = 1;
		port.SetPinValue (2, high);
		cpu.WriteData (EICRA, (byte)eicra);
		cpu.WriteData (EIFR, 0x01);
		Step (cpu, 100);
		Assert.That (cpu.IsSleeping, Is.True);
		if (pulse) {
			port.SetPinValue (2, true);
			port.SetPinValue (2, false);
		}

		cpu.SetInterruptFlag (HostInterrupt);
		StepUntilAwake (cpu);
		Assert.That (cpu.Mmio.Data[EIFR] & 1, Is.EqualTo (intf0), "INTF0 after the wake-up");
	}

	[TestCase (true, TestName = "A low level held through the start-up time is served")]
	[TestCase (false, TestName = "A low level that ends during the start-up time wakes the CPU without an interrupt")]
	public void LowLevelDuringTheStartUp (bool held)
	{
		var cpu = Build (VectorFirmware (), SE | SM_POWER_DOWN);
		cpu.OscillatorStartUpCycles = 16384;
		var port = PortDWithInt0 (cpu, edgeNeedsIoClock: true);
		port.SetPinValue (2, true);
		cpu.WriteData (EICRA, 0x00);   // low level
		cpu.WriteData (EIMSK, 0x01);
		Step (cpu, 100);

		port.SetPinValue (2, false);
		Step (cpu, 10);                // the request starts the oscillator
		Assert.That (cpu.IsSleeping, Is.True);
		if (!held) port.SetPinValue (2, true);
		StepUntilAwake (cpu);
		Step (cpu, 1);

		if (held) {
			Assert.That (cpu.Mmio.Data[R21], Is.EqualTo (1), "in the handler");
		} else {
			Assert.Multiple (() => {
				Assert.That (cpu.Mmio.Data[R21], Is.Zero, "no interrupt");
				Assert.That (cpu.Mmio.Data[R20], Is.EqualTo (1), "the main line went on after the SLEEP");
			});
		}
	}

	// "If Timer/Counter2 is enabled, it will keep running during sleep ... The Timer/Counter2 can be clocked both
	// synchronously and asynchronously in Power-save mode"; in ADC noise reduction it "will only keep running in
	// asynchronous mode". Timer/Counter2 at clk/1024 on the I/O clock overflows every 262,144 cycles.
	[TestCase (SE | 0x06, 3, TestName = "Timer/Counter2 on the I/O clock runs in power-save and wakes the chip")]
	[TestCase (SE | 0x0e, 3, TestName = "Timer/Counter2 on the I/O clock runs in extended standby and wakes the chip")]
	[TestCase (SE, 3, TestName = "Timer/Counter2 on the I/O clock runs in idle")]
	[TestCase (SE | SM_ADC, 0, TestName = "Timer/Counter2 on the I/O clock stands still in ADC noise reduction")]
	[TestCase (SE | SM_POWER_DOWN, 0, TestName = "Timer/Counter2 stands still in power-down")]
	[TestCase (SE | SM_STANDBY, 0, TestName = "Timer/Counter2 stands still in standby")]
	public void SynchronousTimer2AndSleep (int smcr, int wakeUps)
	{
		var cpu = Build (VectorFirmware (), smcr);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer2Config);
		var timer0 = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config);
		cpu.WriteData (0xb1, 0x07);   // TCCR2B: clk/1024
		cpu.WriteData (0x70, 0x01);   // TIMSK2: TOIE2
		cpu.WriteData (0x45, 0x05);   // TCCR0B: Timer/Counter0 at clk/1024, with no interrupt

		new NativeLutDecoder ().RunUntil (cpu, 3 * 262_144 + 60_000);

		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[R21], Is.EqualTo (wakeUps));
			// The clock that keeps Timer/Counter2 going in power-save is "only available for Timer/Counter2"
			if ((smcr & 0x0e) is 0x06 or 0x0e) Assert.That (timer0.ClockGate.Running, Is.False, "Timer/Counter0 has no clock");
		});
	}

	[TestCase (SE, true, TestName = "The comparator interrupt wakes from idle")]
	[TestCase (SE | SM_ADC, false, TestName = "The comparator interrupt does not wake from ADC noise reduction")]
	[TestCase (SE | SM_POWER_DOWN, false, TestName = "The comparator interrupt does not wake from power-down")]
	public void ComparatorInterrupt (int smcr, bool wakes)
	{
		const int ACSR = 0x50, ACI = 0x10, ACIE = 0x08, ACO = 0x20;
		var cpu = Build (VectorFirmware (), smcr);
		var comparator = new AnalogComparatorPeripheral (cpu, AnalogComparatorPeripheral.Atmega328Config) { Ain1Volts = 2, Ain0Volts = 1 };
		cpu.WriteData (ACSR, ACIE | ACI);   // interrupt on toggle, the flag cleared
		Step (cpu, 100);
		Assert.That (cpu.Mmio.Data[R21], Is.Zero);

		comparator.Ain0Volts = 3;
		Wait (cpu);

		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[R21], Is.EqualTo (wakes ? 1 : 0));
			Assert.That (cpu.Mmio.Data[ACSR] & ACO, Is.EqualTo (wakes ? ACO : 0), "ACO is clocked by the I/O clock");
		});
	}

	[TestCase (SE, true, TestName = "EEPROM ready wakes from idle")]
	[TestCase (SE | SM_ADC, true, TestName = "EEPROM ready wakes from ADC noise reduction")]
	[TestCase (SE | SM_POWER_DOWN, false, TestName = "EEPROM ready does not wake from power-down")]
	public void EepromReadyInterrupt (int smcr, bool wakes)
	{
		const int EECR = 0x3f, EERIE = 0x08;
		var cpu = Build (VectorFirmware (), smcr);
		_ = new EepromPeripheral (cpu, new EepromMemoryBackend (1024));
		Step (cpu, 100);
		Assert.That (cpu.IsSleeping, Is.True);

		cpu.WriteData (EECR, EERIE);   // as a handler of the firmware would have left it
		Wait (cpu);
		if (wakes) {
			Assert.That (cpu.Mmio.Data[R21], Is.GreaterThan (0));
			return;
		}
		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[R21], Is.Zero);
			Assert.That (cpu.IsSleeping, Is.True);
		});

		// Once something else has woken the CPU, the request that was waiting is served as well
		cpu.Mmio.Data[0x6e] = 1;
		cpu.SetInterruptFlag (HostInterrupt);
		Wait (cpu);
		Assert.That (cpu.Mmio.Data[R21], Is.GreaterThan (1));
	}

	// Sleeps in power-down; further on, a loop that counts in r22 with the HostInterrupt enabled
	const string SleepThenLoop = @"
        RJMP main
.org 0x20
        INC r21
        RETI
main:   LDI r16, 0x01
        STS 0x6e, r16
        SEI
        SLEEP
        RJMP main
count:  INC r22
        RJMP count
";

	[TestCase (false, TestName = "A host that moves the program counter off the SLEEP ends the sleep (one instruction at a time)")]
	[TestCase (true, TestName = "A host that moves the program counter off the SLEEP ends the sleep (RunUntil)")]
	public void MovingTheProgramCounterEndsTheSleep (bool runUntil)
	{
		var cpu = Build (SleepThenLoop, SE | SM_POWER_DOWN);
		var clock = cpu.CreateClockGate (ClockKind.Io);
		var decoder = new NativeLutDecoder ();
		Step (cpu, 20, decoder);
		Assert.That (cpu.IsSleeping && !clock.Running, Is.True);

		cpu.Pc = 0x18;   // count
		var before = cpu.Cycles;
		if (runUntil) decoder.RunUntil (cpu, before + 300);
		else Step (cpu, 100, decoder);
		cpu.SetInterruptFlag (HostInterrupt);
		Step (cpu, 4, decoder);

		Assert.Multiple (() => {
			Assert.That (cpu.IsSleeping, Is.False);
			Assert.That (clock.Running, Is.True, "the clocks are back");
			Assert.That (cpu.Mmio.Data[22], Is.GreaterThan (30), "the code at the new address runs");
			Assert.That (cpu.Mmio.Data[R21], Is.EqualTo (1), "and takes interrupts");
		});
	}

	[Test (Description = "A loop that sets SleepLimit, as the TestKit's do, ends a sleep the program counter was moved off before it runs")]
	public void SettingSleepLimitEndsASleepTheProgramCounterLeft ()
	{
		var cpu = Build (SleepThenLoop, SE | SM_POWER_DOWN);
		var clock = cpu.CreateClockGate (ClockKind.Io);
		Step (cpu, 20);
		cpu.SleepLimit = ulong.MaxValue;
		Assert.That (cpu.IsSleeping, Is.True, "still on its SLEEP");

		cpu.Pc = 0x18;   // count
		cpu.SleepLimit = ulong.MaxValue;

		Assert.Multiple (() => {
			Assert.That (cpu.IsSleeping, Is.False);
			Assert.That (clock.Running, Is.True);
		});
	}

	// ── How the run loops pass a sleep ────────────────────────────────────────

	[Test (Description = "A sleeping CPU passes time up to SleepLimit or its next clock event, whichever comes first")]
	public void SleepLimit_BoundsTheTimeOneStepPasses ()
	{
		var cpu = Build (Firmware ());
		Step (cpu, 100);
		var start = cpu.Cycles;
		Step (cpu, 10);
		Assert.That (cpu.Cycles, Is.EqualTo (start + 10), "one cycle per SLEEP without a limit");

		cpu.SleepLimit = cpu.Cycles + 1000;
		Step (cpu, 1);
		Assert.That (cpu.Cycles, Is.EqualTo (start + 10 + 1000), "to the limit");

		var ranAt = 0UL;
		cpu.ScheduleClockEvent (() => ranAt = cpu.Cycles, 300);
		cpu.SleepLimit = ulong.MaxValue;
		var before = cpu.Cycles;
		Step (cpu, 1);
		Assert.Multiple (() => {
			Assert.That (cpu.Cycles, Is.EqualTo (before + 300), "to the next clock event");
			Assert.That (ranAt, Is.EqualTo (before + 300));
		});

		Step (cpu, 5);
		Assert.That (cpu.Cycles, Is.EqualTo (before + 305), "nothing to wait for: one cycle per SLEEP");
	}

	[TestCase (DecoderType.Switch)]
	[TestCase (DecoderType.Lut)]
	[TestCase (DecoderType.NativeLut)]
	public void Runner_PassesASleepWithEveryDecoder (DecoderType decoder)
	{
		var runner = new AvrRunner (new byte[0x8000], 8192);
		runner.LoadProgram (new AsmProgram (Firmware ()).Compile ().Program);
		runner.SetDecoder (decoder);
		runner.Cpu.Mmio.Data[SMCR] = SE;

		// One instruction per cycle would be a thousand million of them
		runner.Run (1_000_000_000);

		Assert.Multiple (() => {
			Assert.That (runner.Cpu.Cycles, Is.EqualTo (1_000_000_000UL));
			Assert.That (runner.Cpu.SleepLimit, Is.EqualTo (1_000_000_000UL));
			Assert.That (runner.Cpu.IsSleeping, Is.True);
		});
	}

	[Test (Description = "The start-up time passes like the sleep: a run stops on its target in the middle of it, and clock events in it run on time")]
	public void RunUntil_StopsOnItsTargetDuringTheStartUp ()
	{
		var cpu = Build (Firmware (), SE | SM_POWER_DOWN);
		cpu.OscillatorStartUpCycles = 16384;
		var decoder = new NativeLutDecoder ();
		decoder.RunUntil (cpu, 1000);
		cpu.SetInterruptFlag (HostInterrupt);
		var ranAt = 0UL;
		cpu.ScheduleClockEvent (() => ranAt = cpu.Cycles, 5000);

		decoder.RunUntil (cpu, 2000);
		Assert.Multiple (() => {
			Assert.That (cpu.Cycles, Is.EqualTo (2000UL));
			Assert.That (cpu.IsSleeping, Is.True, "the oscillator is still starting");
		});

		decoder.RunUntil (cpu, 30_000);
		Assert.Multiple (() => {
			Assert.That (ranAt, Is.EqualTo (6000UL));
			Assert.That (cpu.Mmio.Data[R21], Is.EqualTo (1));
		});
	}

	[TestCase (0x20 | 0x10, false, TestName = "The ATtiny85 PLL is switched off in power-down and locks again after the wake-up")]
	[TestCase (0x20, true, TestName = "The ATtiny85 PLL keeps its lock through idle")]
	public void PllLockAndSleep (int mcucr, bool keepsLock)
	{
		const int PLLCSR = 0x47, PLLE = 0x02, PLOCK = 0x01;
		var cpu = Build (Firmware (), smcr: 0);
		cpu.SleepConfig = SleepConfig.McucrTiny;
		_ = new AttinyTimer1Peripheral (cpu);
		cpu.WriteData (PLLCSR, PLLE);
		Step (cpu, 600);   // SE is clear: the loop spins for more than the 100 us (800 cycles) of the lock
		Assert.That (cpu.ReadData (PLLCSR) & PLOCK, Is.EqualTo (PLOCK), "locked");

		cpu.Mmio.Data[MCUCR] = (byte)mcucr;
		Step (cpu, 50);
		Assert.That (cpu.IsSleeping, Is.True);
		cpu.SetInterruptFlag (HostInterrupt);
		StepUntilAwake (cpu);
		cpu.Mmio.Data[MCUCR] = 0;

		Assert.That (cpu.ReadData (PLLCSR) & PLOCK, Is.EqualTo (keepsLock ? PLOCK : 0), "right after the wake-up");
		Step (cpu, 600);
		Assert.That (cpu.ReadData (PLLCSR) & PLOCK, Is.EqualTo (PLOCK), "100 us later");
	}

	[Test (Description = "Power-down stops clkI/O: the ATtiny85 Timer1 stands still while the CPU sleeps and carries on after")]
	public void PowerDown_StopsTheAttinyTimer ()
	{
		const int TCCR1 = 0x50, TCNT1 = 0x4f;
		var cpu = Build (Firmware ());
		cpu.SleepConfig = SleepConfig.McucrTiny;
		cpu.Mmio.Data[MCUCR] = 0x20 | 0x10;   // SE, power-down
		var timer = new AttinyTimer1Peripheral (cpu);
		cpu.WriteData (TCCR1, 0x08);          // CK/128

		Step (cpu, 100);
		Assert.That (cpu.IsSleeping, Is.True);
		var before = timer.DebugTCNT;
		Step (cpu, 128 * 50);
		Assert.That (timer.DebugTCNT, Is.EqualTo (before), "no clock, no count");

		cpu.SetInterruptFlag (HostInterrupt);
		StepUntilAwake (cpu);
		cpu.Mmio.Data[MCUCR] = 0;             // SE clear: the loop of the firmware no longer sleeps
		var woke = cpu.Cycles;
		while (cpu.Cycles < woke + 128 * 10) Step (cpu, 1);

		Assert.Multiple (() => {
			Assert.That (timer.DebugTCNT, Is.InRange (before + 9, before + 11), "ten more counts since the wake-up");
			Assert.That (cpu.ReadData (TCNT1), Is.EqualTo (timer.DebugTCNT));
		});
	}

	[Test (Description = "Idle leaves clkI/O running: the same timer keeps counting")]
	public void Idle_LeavesTheAttinyTimerRunning ()
	{
		var cpu = Build (Firmware ());
		cpu.SleepConfig = SleepConfig.McucrTiny;
		cpu.Mmio.Data[MCUCR] = 0x20;          // SE, idle
		var timer = new AttinyTimer1Peripheral (cpu);
		cpu.WriteData (0x50, 0x08);

		Step (cpu, 100);
		var before = timer.DebugTCNT;
		Step (cpu, 128 * 50);

		Assert.That (timer.DebugTCNT, Is.InRange (before + 49, before + 51));
	}

	[Test (Description = "Power-save: Timer2 on its crystal keeps running and wakes the CPU, Timer0 on clkI/O stands still")]
	public void PowerSave_AsynchronousTimer2Wakes ()
	{
		const string firmware = @"
        RJMP main
.org 0x24               ; TIMER2 OVF
        INC r21
        RETI
main:   LDI r16, 0x20   ; ASSR = AS2
        STS 0xb6, r16
        LDI r16, 0x01
        STS 0xb1, r16   ; TCCR2B: the 32,768 Hz crystal undivided, an overflow every 125,000 cycles
        STS 0x70, r16   ; TIMSK2 = TOIE2
        OUT 0x25, r16   ; TCCR0B: clk/1
        LDI r16, 0x07   ; SMCR = SE, power-save
        OUT 0x33, r16
        SEI
loop:   SLEEP
        INC r20
        ; If re-entering sleep mode within the TOSC1 cycle, the interrupt will immediately occur and the device
        ; wake up again (18.9): the datasheet's way out, a write and its update busy flag, lets one TOSC1 cycle go by
        STS 0xb4, r16   ; OCR2B
wait:   LDS r17, 0xb6
        ANDI r17, 0x04  ; OCR2BUB
        BRNE wait
        RJMP loop
";
		var cpu = new AvrCpu (new AsmProgram (firmware).Compile ().Program, 8192);
		var timer0 = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer2Config);

		new NativeLutDecoder ().RunUntil (cpu, 1_010_000);

		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[R21], Is.EqualTo (8), "eight overflows of Timer2 in a million cycles");
			Assert.That (cpu.Mmio.Data[R20], Is.EqualTo (8));
			Assert.That (cpu.SleepMode, Is.EqualTo (SleepMode.PowerSave));
			// Awake for the wait of two TOSC1 edges (under 977 cycles) after each wake-up
			Assert.That (timer0.ClockGate.Cycles, Is.LessThan (8 * 1000), "clkI/O ran only while the CPU was awake");
		});
	}

	[Test (Description = "Idle with Timer0 switched off in PRR: its overflow no longer wakes the CPU")]
	public void Idle_WithTimer0PowerReduced_SleepsThroughItsOverflows ()
	{
		const string firmware = @"
        RJMP main
.org 0x40               ; TIMER0 OVF
        INC r21
        RETI
main:   LDI r16, 0x01
        OUT 0x25, r16   ; TCCR0B: clk/1
        STS 0x6e, r16   ; TIMSK0 = TOIE0
        OUT 0x33, r16   ; SMCR = SE, idle
        LDI r16, 0x20
        STS 0x64, r16   ; PRR = PRTIM0
        SEI
loop:   SLEEP
        INC r20
        RJMP loop
";
		var cpu = new AvrCpu (new AsmProgram (firmware).Compile ().Program, 8192);
		var timer0 = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config);
		_ = new PowerReductionPeripheral (cpu, PowerReductionPeripheral.MegaPrr, null, null, null, null, null, timer0.ClockGate);

		new NativeLutDecoder ().RunUntil (cpu, 10_000);

		Assert.Multiple (() => {
			Assert.That (cpu.IsSleeping, Is.True);
			Assert.That (cpu.Mmio.Data[R21], Is.Zero);
		});

		cpu.WriteData (0x64, 0);   // the clock comes back, as power_timer0_enable() does from an ISR
		new NativeLutDecoder ().RunUntil (cpu, 10_600);
		Assert.That (cpu.Mmio.Data[R21], Is.GreaterThanOrEqualTo (1));
	}

	[Test (Description = "Timer 0 overflow wakes an idle CPU every 256 cycles, the same in every decoder and in RunUntil")]
	public void Idle_TimerInterruptWakes_TheSameInEveryRunLoop ()
	{
		const string timerFirmware = @"
        RJMP main
.org 0x40               ; TIMER0 OVF
        INC r21
        RETI
main:   LDI r16, 0x01   ; TCCR0B = CS00
        OUT 0x25, r16
        STS 0x6e, r16   ; TIMSK0 = TOIE0
        OUT 0x33, r16   ; SMCR = SE, idle
        SEI
loop:   SLEEP
        INC r20
        RJMP loop
";
		var program = new AsmProgram (timerFirmware).Compile ().Program;
		const ulong target = 256 * 20 + 100;

		(uint, ulong, byte, byte, bool) Run (Action<AvrCpu> run)
		{
			var cpu = new AvrCpu (program, 8192);
			_ = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config);
			run (cpu);
			return (cpu.Pc, cpu.Cycles, cpu.Mmio.Data[R20], cpu.Mmio.Data[R21], cpu.IsSleeping);
		}

		void Loop (AvrCpu cpu, IInstructionDecoder decoder)
		{
			while (cpu.Cycles < target) {
				decoder.Decode (cpu);
				cpu.Tick ();
			}
		}

		var native = Run (cpu => Loop (cpu, new NativeLutDecoder ()));
		var lut = Run (cpu => Loop (cpu, new LutDecoder ()));
		var sw = Run (cpu => Loop (cpu, new SwitchDecoder ()));
		var fast = Run (cpu => new NativeLutDecoder ().RunUntil (cpu, target));

		Assert.Multiple (() => {
			Assert.That (native.Item4, Is.EqualTo (20), "one ISR per overflow");
			Assert.That (native.Item3, Is.EqualTo (20), "one return from SLEEP per ISR");
			Assert.That (lut, Is.EqualTo (native));
			Assert.That (sw, Is.EqualTo (native));
			Assert.That (fast, Is.EqualTo (native));
		});
	}
}
