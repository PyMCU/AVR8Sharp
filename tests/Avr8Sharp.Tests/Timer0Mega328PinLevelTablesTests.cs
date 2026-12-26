using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Statements of the ATmega328P's chapters 15 (Timer/Counter0) and 17 (the prescaler) whose older tests did not pin
/// them on Timer/Counter0 at the pin and the cycle: the clock select rows of Table 15-9, a stopped counter, the
/// compare output tables 15-2 to 15-7 row by row on OC0A and OC0B, and a PSRSYNC reset seen by both timers.
/// </summary>
[TestFixture]
public class Timer0Mega328PinLevelTables : AvrTestBase
{
	const int TIFR0 = 0x35;
	const int GTCCR = 0x43;
	const int TCCR0A = 0x44;
	const int TCCR0B = 0x45;
	const int TCNT0 = 0x46;
	const int OCR0A = 0x47;
	const int OCR0B = 0x48;
	const int TCCR1B = 0x81;
	const int TCNT1 = 0x84;
	const int TCNT1H = 0x85;
	const int DDRD = 0x2a;
	const int PORTD = 0x2b;

	const int OCFA = 2;
	const int FOCA = 1 << 7;
	const int FOCB = 1 << 6;
	const int WGM02 = 1 << 3;
	const int CS1 = 1;
	const int PSRSYNC = 1;

	private GpioPort _portD;

	protected override void SetupPeripherals ()
	{
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer1Config);
	}

	private void RunTo (ulong cycle)
	{
		while (Cpu.Cycles < cycle) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	private bool High (int pin) => _portD.GetPinState ((byte)pin) == PinState.High;

	// Channel A: COM0A1:0 in bits 7:6, OCR0A, OC0A on PD6; channel B: COM0B1:0 in bits 5:4, OCR0B, OC0B on PD5
	private static (int Shift, int Ocr, int Pin, int Foc) Channel (char channel) =>
		channel == 'A' ? (6, OCR0A, 6, FOCA) : (4, OCR0B, 5, FOCB);

	[TestCase (1, 1, TestName = "Cs001IsClkIo")]
	[TestCase (2, 8, TestName = "Cs010IsClkIoOver8")]
	[TestCase (3, 64, TestName = "Cs011IsClkIoOver64")]
	[TestCase (4, 256, TestName = "Cs100IsClkIoOver256")]
	[TestCase (5, 1024, TestName = "Cs101IsClkIoOver1024")]
	[Description ("Table 15-9 and 17.1: CS02:0 = 1 \"clkI/O/(No prescaling)\", 2 clkI/O/8, 3 clkI/O/64, 4 clkI/O/256, " +
	              "5 clkI/O/1024 (\"a clock source with a maximum frequency equal to the system clock frequency\", \"the " +
	              "prescaled clock has a frequency of either fCLK_I/O/8, fCLK_I/O/64, fCLK_I/O/256, or fCLK_I/O/1024\"): " +
	              "TCNT0 counts once every N cycles of the free-running prescaler")]
	public void ClockSelectRows (int cs, int n)
	{
		Cpu.WriteData (TCCR0B, (byte)cs);
		// The prescaler runs from reset: prescaled counts at N, 2N, ...; undivided ones from the cycle after the write
		var third = n == 1 ? 4UL : 3UL * (ulong)n;
		RunTo (third - 1);
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (2));
		RunTo (third);
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (3));
		RunTo (third + (ulong)n * 10);
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (13));
	}

	[Test (Description = "15.4: \"If no clock source is selected (CS02:0 = 0) the timer is stopped. However, the TCNT0 value can " +
	                     "be accessed by the CPU, regardless of whether clkT0 is present or not\"; 15.2.2: \"The Timer/Counter " +
	                     "is inactive when no clock source is selected\"")]
	public void StoppedCounterIsReadAndWritten ()
	{
		Cpu.WriteData (TCCR0B, CS1);
		RunTo (40);
		Cpu.WriteData (TCCR0B, 0);
		// The write takes effect with the count event of the next cycle, which counts that cycle's clock as the start of
		// the timer leaves it out: 40 counts for 40 cycles of clk/1. A read on the cycle of the write would see 39, but
		// changes nothing after it
		RunTo (41);
		var stopped = Cpu.ReadData (TCNT0);
		Assert.That (stopped, Is.EqualTo (40));
		RunTo (400);
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (stopped), "stopped");
		Cpu.WriteData (TCNT0, 0xa5);
		RunTo (800);
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (0xa5), "written and read back while stopped");
	}

	[TestCase ('A', 1, TestName = "Oc0aTogglesOnCompareMatch")]
	[TestCase ('A', 2, TestName = "Oc0aClearsOnCompareMatch")]
	[TestCase ('A', 3, TestName = "Oc0aSetsOnCompareMatch")]
	[TestCase ('B', 1, TestName = "Oc0bTogglesOnCompareMatch")]
	[TestCase ('B', 2, TestName = "Oc0bClearsOnCompareMatch")]
	[TestCase ('B', 3, TestName = "Oc0bSetsOnCompareMatch")]
	[Description ("Tables 15-2 and 15-5, non-PWM: COM0x1:0 = 01 \"Toggle OC0x on Compare Match\", 10 \"Clear\", 11 \"Set\". " +
	              "Normal mode, OCR0x = 10: the pin moves on the clock that takes TCNT0 from 10 to 11 (cycle 12) and again " +
	              "one period later (cycle 268)")]
	public void NonPwmCompareOutputRows (char channel, int com)
	{
		var (shift, ocr, pin, foc) = Channel (channel);
		Cpu.WriteData (DDRD, (byte)(1 << pin));
		Cpu.WriteData ((ushort)ocr, 10);
		if (com == 2) {
			Cpu.WriteData (TCCR0A, (byte)(3 << shift));
			Cpu.WriteData (TCCR0B, (byte)foc); // OC0x = 1 first, so that a clear shows
		}
		Cpu.WriteData (TCCR0A, (byte)(com << shift));
		Cpu.WriteData (TCCR0B, CS1);
		var start = High (pin);
		var first = com switch { 1 => !start, 2 => false, _ => true };
		var second = com == 1 ? start : first;
		RunTo (11);
		Assert.That (High (pin), Is.EqualTo (start), "before the match");
		RunTo (12);
		Assert.That (High (pin), Is.EqualTo (first), "the match");
		RunTo (267);
		Assert.That (High (pin), Is.EqualTo (first), "through the period");
		RunTo (268);
		Assert.That (High (pin), Is.EqualTo (second), "the next match");
	}

	[Test (Description = "15.6.1: \"A change of the COM0x1:0 bits state will have effect at the first compare match after the " +
	                     "bits are written. For non-PWM modes, the action can be forced to have immediate effect by using the FOC0x " +
	                     "strobe bits\": from set to clear in normal mode, OC0A stays high until the next match; a FOC0A then acts " +
	                     "at once")]
	public void ComChangeActsAtTheNextMatch ()
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (OCR0A, 10);
		Cpu.WriteData (TCCR0A, 3 << 6);
		Cpu.WriteData (TCCR0B, CS1);
		RunTo (12);
		Assert.That (High (6), Is.True, "set by the match");
		RunTo (100);
		Cpu.WriteData (TCCR0A, 2 << 6);
		Assert.That (High (6), Is.True, "the write itself moves nothing");
		RunTo (267);
		Assert.That (High (6), Is.True);
		RunTo (268);
		Assert.That (High (6), Is.False, "cleared by the next match");
		Cpu.WriteData (TCCR0A, 3 << 6);
		Assert.That (High (6), Is.False);
		Cpu.WriteData (TCCR0B, FOCA | CS1);
		Assert.That (High (6), Is.True, "forced at once");
	}

	[Test (Description = "15.6: \"The Data Direction Register bit for the OC0x pin (DDR_OC0x) must be set as output before the " +
	                     "OC0x value is visible on the pin\": OC0A = 1 with COM0A set leaves PD6 an input until DDRD6 is set")]
	public void Oc0aVisibleOnlyWithTheDirectionAnOutput ()
	{
		Cpu.WriteData (TCCR0A, 3 << 6);
		Cpu.WriteData (TCCR0B, FOCA);
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.Input));
		Cpu.WriteData (DDRD, 1 << 6);
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.High));
	}

	[TestCase ('A', false, TestName = "FastPwmOc0aNonInverting")]
	[TestCase ('A', true, TestName = "FastPwmOc0aInverting")]
	[TestCase ('B', false, TestName = "FastPwmOc0bNonInverting")]
	[TestCase ('B', true, TestName = "FastPwmOc0bInverting")]
	[Description ("Tables 15-3 and 15-6: COM0x1:0 = 10 \"Clear OC0x on Compare Match, set OC0x at BOTTOM (non-inverting mode)\", " +
	              "11 \"Set OC0x on Compare Match, clear OC0x at BOTTOM (inverting mode)\"; 15.7.3. Mode 3, OCR0x = 10: BOTTOM " +
	              "at cycle 257, the match at 268, BOTTOM again at 513")]
	public void FastPwmCompareOutputRows (char channel, bool inverting)
	{
		var (shift, ocr, pin, _) = Channel (channel);
		Cpu.WriteData (DDRD, (byte)(1 << pin));
		Cpu.WriteData ((ushort)ocr, 10);
		Cpu.WriteData (TCCR0A, (byte)((inverting ? 3 : 2) << shift | 3));
		Cpu.WriteData (TCCR0B, CS1);
		var expected = new (ulong Cycle, bool Level)[] {
			(256, inverting), (257, !inverting), (267, !inverting), (268, inverting), (512, inverting), (513, !inverting),
		};
		foreach (var (cycle, level) in expected) {
			RunTo (cycle);
			Assert.That (High (pin), Is.EqualTo (level), $"cycle {cycle}");
		}
	}

	[TestCase ('A', false, TestName = "PhaseCorrectOc0aNonInverting")]
	[TestCase ('A', true, TestName = "PhaseCorrectOc0aInverting")]
	[TestCase ('B', false, TestName = "PhaseCorrectOc0bNonInverting")]
	[TestCase ('B', true, TestName = "PhaseCorrectOc0bInverting")]
	[Description ("Tables 15-4 and 15-7: COM0x1:0 = 10 \"Clear OC0x on Compare Match when up-counting. Set OC0x on Compare Match " +
	              "when down-counting\", 11 the opposite; 15.7.4. Mode 1, OCR0x = 10: the up-counting match at cycle 12, the " +
	              "down-counting one at 502, the next up-counting one at 522")]
	public void PhaseCorrectCompareOutputRows (char channel, bool inverting)
	{
		var (shift, ocr, pin, _) = Channel (channel);
		Cpu.WriteData (DDRD, (byte)(1 << pin));
		Cpu.WriteData ((ushort)ocr, 10);
		Cpu.WriteData (TCCR0A, (byte)((inverting ? 3 : 2) << shift | 1));
		Cpu.WriteData (TCCR0B, CS1);
		var expected = new (ulong Cycle, bool Level)[] {
			(11, false), (12, inverting), (501, inverting), (502, !inverting), (521, !inverting), (522, inverting),
		};
		foreach (var (cycle, level) in expected) {
			RunTo (cycle);
			Assert.That (High (pin), Is.EqualTo (level), $"cycle {cycle}");
		}
	}

	[TestCase (3, TestName = "Com0a01InFastPwmMode3LeavesThePort")]
	[TestCase (1, TestName = "Com0a01InPhaseCorrectMode1LeavesThePort")]
	[Description ("Tables 15-3 and 15-4: COM0A1:0 = 01 \"WGM02 = 0: Normal Port Operation, OC0A Disconnected\": PD6 keeps " +
	              "PORTD6 while the timer runs and matches OCR0A")]
	public void Com0a01WithoutWgm02LeavesThePort (int mode)
	{
		Cpu.WriteData (PORTD, 1 << 6);
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (OCR0A, 10);
		Cpu.WriteData (TCCR0A, (byte)(1 << 6 | mode));
		Cpu.WriteData (TCCR0B, CS1);
		for (var i = 0; i < 1100; i++) {
			RunTo (Cpu.Cycles + 1);
			Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.High), $"cycle {Cpu.Cycles}");
		}
		Assert.That (Cpu.Mmio.Data[TIFR0] & OCFA, Is.EqualTo (OCFA), "the matches came");
	}

	[Test (Description = "Table 15-4: COM0A1:0 = 01 \"WGM02 = 1: Toggle OC0A on Compare Match\"; 15.7.4. Mode 5 with " +
	                     "OCR0A = TOP = 10: one match per period of 20 clocks, so OC0A has a period of 40")]
	public void PhaseCorrectMode5TogglesOc0a ()
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (OCR0A, 10);
		Cpu.WriteData (TCCR0A, 1 << 6 | 1);
		Cpu.WriteData (TCCR0B, WGM02 | CS1);
		RunTo (100);
		var rises = new List<ulong> ();
		var level = High (6);
		for (var i = 0; i < 400; i++) {
			RunTo (Cpu.Cycles + 1);
			if (High (6) && !level) rises.Add (Cpu.Cycles);
			level = High (6);
		}
		Assert.That (rises.Count, Is.GreaterThan (5));
		Assert.That (rises.Zip (rises.Skip (1), (a, b) => b - a), Is.All.EqualTo (40UL));
	}

	[Test (Description = "17.2: \"A prescaler reset will affect the prescaler period for all Timer/Counters it is connected to\"; " +
	                     "17.4.1 PSRSYNC: \"Timer/Counter1 and Timer/Counter0 share the same prescaler and a reset of this " +
	                     "prescaler will affect both timers\": at cycle 100 Timer0 at clk/64 and Timer1 at clk/8 both start their " +
	                     "prescaled period again")]
	public void PsrsyncRestartsBothTimers ()
	{
		Cpu.WriteData (TCCR0B, 3);
		Cpu.WriteData (TCCR1B, 2);
		RunTo (100);
		Cpu.WriteData (GTCCR, PSRSYNC);
		int Tcnt1 () { var low = Cpu.ReadData (TCNT1); return Cpu.ReadData (TCNT1H) << 8 | low; }
		var t1 = Tcnt1 ();
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (1));
		RunTo (107);
		Assert.That (Tcnt1 (), Is.EqualTo (t1), "no Timer1 count at 104");
		RunTo (108);
		Assert.That (Tcnt1 (), Is.EqualTo (t1 + 1));
		RunTo (163);
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (1), "no Timer0 count at 128");
		RunTo (164);
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (2));
	}
}
