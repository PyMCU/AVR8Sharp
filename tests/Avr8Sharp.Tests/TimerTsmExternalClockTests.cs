using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.Tests;

/// <summary>
/// GTCCR, TSM: "In this mode, the value that is written to the PSRASY and PSRSYNC bits is kept, hence keeping the
/// corresponding prescaler reset signals asserted. This ensures that the corresponding Timer/Counters are halted and can
/// be configured to the same value without the risk of one of them advancing during configuration" (ATmega328P 17.4.1,
/// ATmega2560 18.4.1). The register's own text names no clock source it spares, and it wins over the prescaler figures,
/// which draw the Tn synchroniser round the prescaler's clear: a timer clocked from Tn is halted too, as one at CSn = 1
/// already was. The synchroniser and edge detector stand in front of the halt and keep sampling Tn: an edge counts if
/// the prescaler reset is not held as it reaches the counter, three clocks after the host applies it.
/// </summary>
[TestFixture]
public class TimerTsmExternalClock
{
	const ushort GTCCR = 0x43;

	private static (AVR8Sharp.Core.Cpu Cpu, GpioPort Port) Build (TimerConfig config, GpioPortConfig portConfig)
	{
		var cpu = new AVR8Sharp.Core.Cpu (new ushort[0x400], 8192);
		var port = new GpioPort (cpu, portConfig);
		_ = new TimerPeripheral (cpu, config);
		return (cpu, port);
	}

	private static void Run (AVR8Sharp.Core.Cpu cpu, int cycles)
	{
		for (var i = 0; i < cycles; i++) { cpu.Cycles++; cpu.Tick (); }
	}

	private static int Tcnt (AVR8Sharp.Core.Cpu cpu, TimerConfig config)
	{
		var low = cpu.ReadData (config.TCNT);
		return config.Bits == 16 ? (cpu.ReadData ((ushort)(config.TCNT + 1)) << 8) | low : low;
	}

	public static IEnumerable<TestCaseData> Timers ()
	{
		foreach (var cs in new[] { 6, 7 }) {
			yield return new TestCaseData ("Uno T0 PD4", TimerPeripheral.Timer0Config, GpioPort.PortDConfig, cs);
			yield return new TestCaseData ("Uno T1 PD5", TimerPeripheral.Timer1Config, GpioPort.PortDConfig, cs);
			yield return new TestCaseData ("Mega T0 PD7", TimerPeripheral.Mega2560Timer0Config, GpioPort.Mega2560PortDConfig, cs);
			yield return new TestCaseData ("Mega T1 PD6", TimerPeripheral.Mega2560Timer1Config, GpioPort.Mega2560PortDConfig, cs);
			yield return new TestCaseData ("Mega T3 PE6", TimerPeripheral.Mega2560Timer3Config, GpioPort.Mega2560PortEConfig, cs);
			yield return new TestCaseData ("Mega T4 PH7", TimerPeripheral.Mega2560Timer4Config, GpioPort.Mega2560PortHConfig, cs);
			yield return new TestCaseData ("Mega T5 PL2", TimerPeripheral.Mega2560Timer5Config, GpioPort.Mega2560PortLConfig, cs);
		}
	}

	[TestCaseSource (nameof (Timers))]
	public void TsmHaltsATimerOnItsExternalClock (string name, TimerConfig config, GpioPortConfig portConfig, int cs)
	{
		var (cpu, port) = Build (config, portConfig);
		var pin = config.ExternalClockPin;
		var idle = cs == 6;            // CS = 6 counts the falling edge
		port.SetPinValue (pin, idle);
		cpu.WriteData (GTCCR, 0x81);   // TSM, PSRSYNC
		cpu.WriteData (config.TCCRB, (byte)cs);
		Run (cpu, 5);
		for (var i = 0; i < 3; i++) {
			port.SetPinValue (pin, !idle); Run (cpu, 5);
			port.SetPinValue (pin, idle); Run (cpu, 5);
		}
		Assert.That (Tcnt (cpu, config), Is.Zero, $"{name}: halted while TSM holds the prescaler reset");

		cpu.WriteData (GTCCR, 0);
		for (var i = 0; i < 3; i++) {
			port.SetPinValue (pin, !idle); Run (cpu, 5);
			port.SetPinValue (pin, idle); Run (cpu, 5);
		}
		Assert.That (Tcnt (cpu, config), Is.EqualTo (3), $"{name}: counting again from the release");
	}

	[TestCase (true, TestName = "EdgeAroundTheWriteThatSetsTsm")]
	[TestCase (false, TestName = "EdgeAroundTheWriteThatReleasesTsm")]
	[Description ("An edge applied on cycle e reaches the counter on e + 3; a write of GTCCR on cycle w takes effect at the end " +
	              "of that cycle. Setting TSM: the edge counts if e + 3 <= w. Releasing it: if e + 3 > w")]
	public void EdgeInTheSynchroniserAroundTsm (bool set)
	{
		for (var offset = -5; offset <= 3; offset++) {
			var (cpu, port) = Build (TimerPeripheral.Timer0Config, GpioPort.PortDConfig);
			if (!set) cpu.WriteData (GTCCR, 0x81);
			cpu.WriteData (0x45, 7);           // TCCR0B: T0, rising
			const int w = 100;
			for (var cycle = 1; cycle <= 120; cycle++) {
				Run (cpu, 1);
				if (cycle == w + offset) port.SetPinValue (4, true);
				if (cycle == w) cpu.WriteData (GTCCR, (byte)(set ? 0x81 : 0));
			}
			var counts = set ? offset + 3 <= 0 : offset + 3 > 0;
			Assert.That (cpu.ReadData (0x46), Is.EqualTo (counts ? 1 : 0), $"edge on w {offset:+0;-0;+0}");
		}
	}

	[Test (Description = "Timer/Counter2 on its crystal: TSM keeps PSRASY, \"hence keeping the corresponding prescaler reset " +
	                     "signals asserted\", and TCNT2 stands still until TSM is cleared")]
	public void TsmHaltsTheAsynchronousTimer2 ()
	{
		var cpu = new AVR8Sharp.Core.Cpu (new ushort[0x400], 8192);
		var timer2 = new TimerPeripheral (cpu, TimerPeripheral.Timer2Config);
		cpu.WriteData (0xb6, 0x20);   // ASSR = AS2
		cpu.WriteData (0xb1, 1);      // TCCR2B: TOSC1 undivided, a count every 488 cycles
		Run (cpu, 2000);
		cpu.WriteData (GTCCR, 0x82);  // TSM, PSRASY
		var held = timer2.DebugTCNT;
		Run (cpu, 10_000);
		Assert.That (timer2.DebugTCNT, Is.EqualTo (held), "halted");
		cpu.WriteData (GTCCR, 0);
		Run (cpu, 10_000);
		Assert.That (timer2.DebugTCNT, Is.InRange (held + 19, held + 21), "counting again");
	}
}
