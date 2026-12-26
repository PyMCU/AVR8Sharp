using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// A read of a timer register by the host (a register view, a test, a debugger) changes nothing that happens afterwards,
/// whenever it comes, the cycle of a write included. The one effect a read has on the chip it has here too: a read of
/// TCNTnL or ICRnL loads TEMP ("When the low byte of a 16-bit register is read by the CPU, the high byte of the 16-bit
/// register is copied into the temporary register"), as a debugger's read does on the chip.
/// </summary>
[TestFixture]
public class TimerHostRead : AvrTestBase
{
	const int TCCR0B = 0x45, TCNT0 = 0x46, TIFR0 = 0x35;

	private GpioPort _portB = null!;
	private GpioPort _portD = null!;
	private TimerPeripheral[] _timers = null!;

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_timers = [
			new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config),
			new TimerPeripheral (Cpu, TimerPeripheral.Timer1Config),
			new TimerPeripheral (Cpu, TimerPeripheral.Timer2Config),
		];
	}

	// Every register of the three timers and GTCCR: TIFR0-2, GTCCR, TCCR0A to OCR0B, TIMSK0-2, TCCR1A to OCR1BH, TCCR2A
	// to OCR2B and ASSR
	private static readonly ushort[] TimerRegisters = [
		0x35, 0x36, 0x37, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x6e, 0x6f, 0x70,
		0x80, 0x81, 0x82, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89, 0x8a, 0x8b,
		0xb0, 0xb1, 0xb2, 0xb3, 0xb4, 0xb6,
	];

	private void W (int address, int value) => Cpu.WriteData ((ushort)address, (byte)value);

	private void W16 (int low, int value)
	{
		W (low + 1, value >> 8);
		W (low, value);
	}

	// The host sets the timers up, then runs 6,000 cycles in which it writes TCNT0 and TCNT1 once, toggles T0 for the
	// family that counts it, and reads every timer register after every cycle when asked. What happens is logged:
	// each overflow, compare match and capture, each change of the pins of ports B and D, with its cycle, and the
	// counters and flags at the end
	private List<string> Scenario (string family, bool readAll)
	{
		Setup ();
		var log = new List<string> ();
		for (var i = 0; i < 3; i++) {
			var n = i;
			_timers[i].OnTimerEvent = e => log.Add ($"{Cpu.Cycles} T{n} {e}");
		}
		_portB.AddListener ((value, _) => log.Add ($"{Cpu.Cycles} PORTB {value:X2}"));
		_portD.AddListener ((value, _) => log.Add ($"{Cpu.Cycles} PORTD {value:X2}"));
		W (0x24, 0xff); // DDRB: OC1A, OC1B, OC2A
		W (0x2a, 0xef); // DDRD: OC0A, OC0B, OC2B; PD4 (T0) an input

		switch (family) {
			case "normal":
				W (0x47, 0x40); W (0x45, 2);                      // Timer0 clk/8
				W16 (0x84, 0xff00); W16 (0x88, 0xff80); W (0x81, 1); // Timer1 near MAX, clk/1
				W (0xb3, 0x20); W (0xb1, 3);                      // Timer2 clk/32
				break;
			case "ctc":
				W (0x47, 50); W (0x44, 0x42); W (0x45, 2);         // toggle OC0A
				W16 (0x88, 300); W (0x80, 0x40); W (0x81, 0x09);   // toggle OC1A, clk/1
				W (0xb3, 20); W (0xb0, 0x42); W (0xb1, 2);
				break;
			case "fastpwm":
				W (0x47, 100); W (0x48, 30); W (0x44, 0xa3); W (0x45, 1);
				W (0x81, 0x18); W16 (0x86, 400); W16 (0x88, 100); W16 (0x8a, 350); W (0x80, 0xa2); W (0x81, 0x19);
				W (0xb3, 90); W (0xb4, 10); W (0xb0, 0x23); W (0xb1, 0x09);
				break;
			case "phasecorrect":
				W (0x47, 100); W (0x48, 30); W (0x44, 0xb1); W (0x45, 1);
				W (0x81, 0x10); W16 (0x86, 300); W16 (0x88, 100); W (0x80, 0xc2); W (0x81, 0x11);
				W (0xb3, 90); W (0xb4, 10); W (0xb0, 0x21); W (0xb1, 0x09);
				break;
			case "async":
				W (0xb6, 0x20);                                   // AS2: Timer/Counter2 on its crystal
				W (0xb3, 2); W (0xb0, 0x42); W (0xb1, 0x0a);       // CTC, toggle OC2A, TOSC1/8
				W (0x45, 1);
				break;
			case "external":
				W (0x47, 3); W (0x44, 0x42); W (0x45, 7);          // Timer0 counts the rising edges of T0, CTC at 3
				break;
		}

		for (var cycle = 0; cycle < 6000; cycle++) {
			Step ();
			if (family == "external" && cycle % 5 == 0) _portD.SetPinValue (4, cycle % 10 == 0);
			if (cycle == 2500) { W (0x46, 7); W16 (0x84, 9); }
			if (readAll) foreach (var register in TimerRegisters) Cpu.ReadData (register);
		}

		for (var i = 0; i < 3; i++) log.Add ($"end T{i} TCNT {_timers[i].DebugTCNT}");
		log.Add ($"end TIFR {Cpu.Mmio.Data[0x35]:X2} {Cpu.Mmio.Data[0x36]:X2} {Cpu.Mmio.Data[0x37]:X2} ASSR {Cpu.Mmio.Data[0xb6]:X2}");
		return log;
	}

	[TestCase ("normal")]
	[TestCase ("ctc")]
	[TestCase ("fastpwm")]
	[TestCase ("phasecorrect")]
	[TestCase ("async")]
	[TestCase ("external")]
	[Description ("Reading every timer register of the Uno after every cycle changes no flag, pin edge or count, nor its " +
	              "cycle. The reads of TCNT1L and ICR1L load TEMP, as on the chip; nothing here uses TEMP after them")]
	public void ReadingEveryTimerRegisterAfterEveryCycleChangesNothing (string family)
	{
		var plain = Scenario (family, false);
		var read = Scenario (family, true);
		Assert.That (plain.Count, Is.GreaterThan (5), "the scenario does something");
		Assert.That (read, Is.EqualTo (plain));
	}

	private void Step ()
	{
		Cpu.Cycles++;
		Cpu.Tick ();
	}

	// The cycle of the first count and of the first overflow of Timer/Counter0 after TCCR0B is written at cycle
	// "at", with or without a read of TCNT0 by the host on that same cycle
	private (ulong FirstCount, ulong FirstOverflow) Run (int cs, int at, bool read)
	{
		while (Cpu.Cycles < (ulong)at) Step ();
		Cpu.WriteData (TCCR0B, (byte)cs);
		if (read) Cpu.ReadData (TCNT0);
		ulong first = 0, overflow = 0;
		for (var i = 0; i < 300 * 1024 && overflow == 0; i++) {
			Step ();
			if (first == 0 && Cpu.ReadData (TCNT0) != 0) first = Cpu.Cycles;
			if ((Cpu.Mmio.Data[TIFR0] & 1) != 0) overflow = Cpu.Cycles;
		}
		return (first, overflow);
	}

	[Test (Description = "A read of TCNT0 on the cycle of the TCCR0B write that starts the timer leaves the first count and " +
	                     "the first overflow where they are without it, for each prescaler and each phase of the prescaler")]
	public void ReadOnTheCycleOfTheTccr0bWriteChangesNothing ([Values (1, 2, 3, 4, 5)] int cs)
	{
		var divider = TimerPeripheral.Timer01Dividers[cs];
		for (var phase = 0; phase < Math.Min (divider, 16) + 1; phase++) {
			var at = 100 + phase * Math.Max (1, divider / 16);
			Setup ();
			var plain = Run (cs, at, false);
			Setup ();
			var read = Run (cs, at, true);
			Assert.That (read, Is.EqualTo (plain), $"CS0 = {cs}, TCCR0B written at cycle {at}");
		}
	}
}
