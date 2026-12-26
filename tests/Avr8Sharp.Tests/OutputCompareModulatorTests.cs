using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The Output Compare Modulator of the ATmega2560 (datasheet chapter 19): OC0A and OC1C share PB7. "The outputs
/// of the Output Compare units (OC1C and OC0A) overrides the normal PORTB7 Register when one of them is enabled
/// ... When both OC1C and OC0A are enabled at the same time, the modulator is automatically enabled", and "the
/// type of modulation (logical AND or OR) can be selected by the PORTB7 Register" (Figure 19-3: AND with
/// PORTB7 = 0, OR with PORTB7 = 1).
/// </summary>
[TestFixture]
public class OutputCompareModulator
{
	private const ushort DDRB = 0x24;
	private const ushort PORTB = 0x25;
	private const ushort TCCR0A = 0x44;
	private const ushort TCCR0B = 0x45;
	private const ushort OCR0A = 0x47;
	private const ushort TCCR1A = 0x80;
	private const ushort TCCR1B = 0x81;
	private const ushort OCR1CL = 0x8c;

	private const byte COM0A0 = 1 << 6;
	private const byte WGM01 = 1 << 1;
	private const byte COM1C1 = 1 << 3;
	private const byte WGM10 = 1 << 0;
	private const byte WGM12 = 1 << 3;
	private const byte CS0 = 1;

	private const int Cycles = 1024;

	private sealed class Mega
	{
		public readonly AvrCpu Cpu = new (new ushort[0x400], 8192);
		public readonly GpioPort PortB;
		private readonly TestProgramRunner _runner;

		public Mega ()
		{
			_ = new ClockPeripheral (Cpu, 16_000_000, ClockPeripheral.ClockConfig);
			PortB = new GpioPort (Cpu, GpioPort.Mega2560PortBConfig);
			_ = new TimerPeripheral (Cpu, TimerPeripheral.Mega2560Timer0Config);
			_ = new TimerPeripheral (Cpu, TimerPeripheral.Mega2560Timer1Config);
			_runner = new TestProgramRunner (Cpu);
		}

		/// <summary>
		/// Timer0 in CTC with OCR0A = 3, the carrier: OC0A toggles every 4 cycles when COM0A = 1. Timer1 in 8-bit fast
		/// PWM with OCR1C = 50, the modulating signal: OC1C high 51 cycles in 256 when COM1C = 2. Both run from clk/1.
		/// </summary>
		public void Start (bool portb7, bool oc0a, bool oc1c)
		{
			Cpu.WriteData (DDRB, 0x80);
			Cpu.WriteData (PORTB, (byte)(portb7 ? 0x80 : 0));
			Cpu.WriteData (OCR0A, 3);
			Cpu.WriteData (OCR1CL, 50);
			Cpu.WriteData (TCCR0A, (byte)((oc0a ? COM0A0 : 0) | WGM01));
			Cpu.WriteData (TCCR1A, (byte)((oc1c ? COM1C1 : 0) | WGM10));
			Cpu.WriteData (TCCR1B, WGM12 | CS0);
			Cpu.WriteData (TCCR0B, CS0);
		}

		public bool Pb7 => PortB.GetPinState (7) == PinState.High;

		/// <summary>The level of PB7 after each of the next <paramref name="cycles"/> cycles.</summary>
		public bool[] Trace (int cycles = Cycles)
		{
			var levels = new bool[cycles];
			for (var i = 0; i < cycles; i++) {
				_runner.RunInstructions (1);
				levels[i] = Pb7;
			}
			return levels;
		}
	}

	private static bool[] Trace (bool portb7, bool oc0a, bool oc1c)
	{
		var mega = new Mega ();
		mega.Start (portb7, oc0a, oc1c);
		return mega.Trace ();
	}

	private static int[] EdgeCycles (bool[] levels) =>
		Enumerable.Range (1, levels.Length - 1).Where (i => levels[i] != levels[i - 1]).ToArray ();

	[Test (Description = "With only COM0A set PB7 carries OC0A: CTC toggle every 1 + OCR0A clocks")]
	public void Timer0AloneDrivesPb7 ([Values] bool portb7)
	{
		var edges = EdgeCycles (Trace (portb7, oc0a: true, oc1c: false));
		var intervals = edges.Zip (edges.Skip (1), (a, b) => b - a).Distinct ();
		Assert.That (intervals, Is.EqualTo (new[] { 4 }));
	}

	[Test (Description = "With only COM1C set PB7 carries OC1C: high for OCR1C + 1 of every 256 clocks")]
	public void Timer1AloneDrivesPb7 ([Values] bool portb7)
	{
		var levels = Trace (portb7, oc0a: false, oc1c: true);
		var edges = EdgeCycles (levels);
		var rises = edges.Where (i => levels[i]).ToArray ();
		var falls = edges.Where (i => !levels[i]).ToArray ();
		Assert.Multiple (() => {
			Assert.That (rises.Zip (rises.Skip (1), (a, b) => b - a).Distinct (), Is.EqualTo (new[] { 256 }), "period");
			Assert.That (falls.Where (f => f > rises[0]).Zip (rises, (f, r) => f - r).Distinct (), Is.EqualTo (new[] { 51 }), "high time");
		});
	}

	[Test (Description = "Both enabled with PORTB7 = 0: PB7 is OC0A AND OC1C, cycle by cycle")]
	public void BothEnabledPortb7LowIsAnd ()
	{
		var oc0a = Trace (false, oc0a: true, oc1c: false);
		var oc1c = Trace (false, oc0a: false, oc1c: true);
		var pb7 = Trace (false, oc0a: true, oc1c: true);
		var expected = oc0a.Zip (oc1c, (a, c) => a && c).ToArray ();
		Assert.Multiple (() => {
			Assert.That (pb7, Is.EqualTo (expected));
			// Bursts of the carrier while OC1C is high, low in between (Figure 19-3, PORTB7 = 0)
			Assert.That (EdgeCycles (pb7), Has.Length.GreaterThan (30));
		});
	}

	[Test (Description = "Both enabled with PORTB7 = 1: PB7 is OC0A OR OC1C, cycle by cycle")]
	public void BothEnabledPortb7HighIsOr ()
	{
		var oc0a = Trace (true, oc0a: true, oc1c: false);
		var oc1c = Trace (true, oc0a: false, oc1c: true);
		var pb7 = Trace (true, oc0a: true, oc1c: true);
		var expected = oc0a.Zip (oc1c, (a, c) => a || c).ToArray ();
		Assert.Multiple (() => {
			Assert.That (pb7, Is.EqualTo (expected));
			Assert.That (EdgeCycles (pb7), Has.Length.GreaterThan (30));
		});
	}

	[Test (Description = "Figure 19-2 takes the modulator inputs from the OC1C and OC0A registers, which \"If a system reset " +
	                     "occur\" are 0 and keep their values while COMnx is 0: not from PORTB7")]
	public void ModulatorInputsAreTheOcRegisters ()
	{
		const ushort TCCR1C = 0x82;
		const byte FOC0A = 1 << 7, FOC1C = 1 << 5, COM0A1 = 1 << 7, COM1C0 = 1 << 2;
		var mega = new Mega ();
		mega.Cpu.WriteData (DDRB, 0x80);
		mega.Cpu.WriteData (PORTB, 0x80);                                   // OR
		mega.Cpu.WriteData (TCCR0A, COM0A1 | COM0A0);                       // normal mode, set on match
		mega.Cpu.WriteData (TCCR1A, COM1C1 | COM1C0);
		Assert.That (mega.Pb7, Is.False, "OC0A = OC1C = 0 after the reset");

		mega.Cpu.WriteData (TCCR1C, FOC1C);
		Assert.That (mega.Pb7, Is.True, "OC1C = 1, OR");
		mega.Cpu.WriteData (TCCR0B, FOC0A);
		mega.Cpu.WriteData (PORTB, 0);                                      // AND of OC0A = 1 and OC1C = 1
		Assert.That (mega.Pb7, Is.True);

		mega.Cpu.WriteData (TCCR0A, 0);                                     // OC1C alone
		mega.Cpu.WriteData (TCCR0A, COM0A1);                                // OC0A is still 1
		Assert.That (mega.Pb7, Is.True, "OC0A kept its value while COM0A was 0");
	}

	[Test (Description = "PORTB7 switches the modulation between AND and OR while both timers run")]
	public void Portb7SelectsTheModulationAtOnce ()
	{
		var mega = new Mega ();
		mega.Start (false, oc0a: true, oc1c: true);
		// 100 cycles into the period OC1C is low: AND holds PB7 low, OR passes the carrier
		mega.Trace (100);
		Assert.That (mega.Trace (16), Is.All.False, "AND while OC1C is low");
		mega.Cpu.WriteData (PORTB, 0x80);
		var edges = EdgeCycles (mega.Trace (16));
		Assert.That (edges.Zip (edges.Skip (1), (a, b) => b - a), Is.EqualTo (new[] { 4, 4 }), "OR passes the carrier while OC1C is low");
	}

	[Test (Description = "Clearing COM0A leaves the modulator: PB7 carries OC1C alone again")]
	public void DisablingOneInputLeavesTheOther ()
	{
		var mega = new Mega ();
		mega.Start (false, oc0a: true, oc1c: true);
		mega.Trace (300);
		mega.Cpu.WriteData (TCCR0A, WGM01);
		var levels = mega.Trace (512);
		var rises = EdgeCycles (levels).Where (i => levels[i]).ToArray ();
		Assert.That (rises.Zip (rises.Skip (1), (a, b) => b - a), Is.EqualTo (new[] { 256 }), "only OC1C's edges");
	}

	[Test (Description = "A host that wraps TimerOverridePin sees both timers' calls, and the modulator still works when it forwards them")]
	public void WrappedTimerOverridePinKeepsTheModulator ()
	{
		var oc0a = Trace (false, oc0a: true, oc1c: false);
		var oc1c = Trace (false, oc0a: false, oc1c: true);
		var mega = new Mega ();
		var apply = mega.PortB.TimerOverridePin;
		var calls = 0;
		mega.PortB.TimerOverridePin = (pin, mode) => {
			calls++;
			apply (pin, mode);
		};
		mega.Start (false, oc0a: true, oc1c: true);
		var pb7 = mega.Trace ();
		Assert.Multiple (() => {
			Assert.That (pb7, Is.EqualTo (oc0a.Zip (oc1c, (a, c) => a && c).ToArray ()));
			Assert.That (calls, Is.GreaterThan (250));
		});
	}
}
