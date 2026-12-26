using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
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
		Step (cpu, 1);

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

		Step (cpu, 5);   // SEI, SLEEP, INC r21, RETI, INC r20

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
		Step (cpu, 1);

		Assert.Multiple (() => {
			Assert.That (cpu.SleepMode, Is.EqualTo (mode));
			Assert.That (cpu.Cycles, Is.EqualTo (raisedAt + 1 + 4 + (ulong)startUp + 4));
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
		Step (cpu, 1);
		Assert.That (cpu.IsSleeping, Is.False);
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
			Assert.That (timer0.ClockGate.Cycles, Is.LessThan (400), "clkI/O ran only while the CPU was awake");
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
