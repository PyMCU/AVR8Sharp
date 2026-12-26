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
	private const ushort OCR0B = 0x48;
	private const byte TOV0 = 1;
	private const byte OCF0A = 2;
	private const byte OCF0B = 4;
	private const byte WGM00 = 1;
	private const byte WGM01 = 2;
	private const byte WGM02 = 8;
	private const byte COM0A0 = 0x40;
	private const byte COM0B1 = 0x20;
	private const byte CS00 = 1;
	private const ushort PIND = 0x29;
	private const ushort DDRD = 0x2a;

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

			// Up to MAX, round to BOTTOM, up to TOP by clock 4 and OCF0A as it leaves TOP, down to
			// BOTTOM by clock 6 and TOV0 as it leaves BOTTOM, up to TOP again by clock 8
			Assert.Multiple (() => {
				for (var clock = cyclesPerStep; clock <= 4; clock += cyclesPerStep) Step (cpu, cyclesPerStep);
				Assert.That (cpu.ReadData (TCNT0), Is.EqualTo (2), $"TCNT0 at clock 4, {cyclesPerStep} clocks per count");
				Assert.That (cpu.Mmio.Data[TIFR0] & OCF0A, Is.Zero, $"OCF0A at TOP, {cyclesPerStep} clocks per count");
				for (var clock = cyclesPerStep; clock <= 4; clock += cyclesPerStep) Step (cpu, cyclesPerStep);
				Assert.That (cpu.ReadData (TCNT0), Is.EqualTo (2), $"TCNT0 at clock 8, {cyclesPerStep} clocks per count");
				Assert.That (cpu.Mmio.Data[TIFR0] & OCF0A, Is.EqualTo (OCF0A), $"OCF0A after TOP, {cyclesPerStep} clocks per count");
				Assert.That (cpu.Mmio.Data[TIFR0] & TOV0, Is.EqualTo (TOV0), $"TOV0 after BOTTOM, {cyclesPerStep} clocks per count");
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

	// Phase correct PWM "counts repeatedly from BOTTOM to TOP and then from TOP to BOTTOM"
	// (ATmega328P datasheet 15.7.4): from BOTTOM, where Reset() leaves TCNT0, it counts up
	[TestCase (false)]
	[TestCase (true)]
	public void PhaseCorrectAfterResetCountsUpFromBottom (bool eager)
	{
		var cpu = NewCpu (eager, out var timer);
		cpu.WriteData (TCCR0A, WGM00); // Phase correct PWM, TOP = 0xFF
		cpu.WriteData (TCCR0B, CS00);
		for (var i = 0; i < 5; i++) Step (cpu, 1);

		timer.Reset ();
		Step (cpu, 1); // The count event takes TCCR0B up again
		var counts = new int[4];
		for (var i = 0; i < counts.Length; i++) {
			Step (cpu, 1);
			counts[i] = cpu.ReadData (TCNT0);
		}
		Assert.That (counts, Is.EqualTo (new[] { 1, 2, 3, 4 }), "TCNT0 on the clocks after Reset()");
	}

	[TestCase (false)]
	[TestCase (true)]
	public void CtcWithTopZeroMatchesEveryClock (bool eager)
	{
		var cpu = StartCtcToggle (0, eager);

		// TCNT0 stays at OCR0A = 0: a compare match on every clock, OC0A at fclk/2 (15.7.2)
		Assert.Multiple (() => {
			for (var clock = 1; clock <= 4; clock++) {
				var before = Oc0a (cpu);
				cpu.WriteData (TIFR0, OCF0A);
				Step (cpu, 1);
				Assert.That (cpu.Mmio.Data[TIFR0] & OCF0A, Is.EqualTo (OCF0A), $"OCF0A at clock {clock}");
				Assert.That (Oc0a (cpu), Is.Not.EqualTo (before), $"OC0A toggled at clock {clock}");
			}

			var level = Oc0a (cpu);
			Step (cpu, 2);
			Assert.That (Oc0a (cpu), Is.EqualTo (level), "OC0A after a count of two clocks, toggled twice");
		});
	}

	[TestCase (1, 2, false)]
	[TestCase (1, 2, true)]
	[TestCase (1, 3, false)]
	[TestCase (1, 4, false)]
	[TestCase (2, 3, false)]
	[TestCase (2, 3, true)]
	[TestCase (2, 5, false)]
	[TestCase (3, 4, false)]
	public void CtcCountOfAWholePeriodOrMoreMatchesLikeOneClockAtATime (int top, int clocksPerCount, bool eager)
	{
		var reference = StartCtcToggle (top, eager);
		var cpu = StartCtcToggle (top, eager);
		Assert.Multiple (() => {
			for (var clock = clocksPerCount; clock <= 6 * clocksPerCount; clock += clocksPerCount) {
				for (var i = 0; i < clocksPerCount; i++) Step (reference, 1);
				Step (cpu, clocksPerCount);
				Assert.That ((cpu.ReadData (TCNT0), cpu.Mmio.Data[TIFR0] & OCF0A, Oc0a (cpu)),
					Is.EqualTo ((reference.ReadData (TCNT0), reference.Mmio.Data[TIFR0] & OCF0A, Oc0a (reference))),
					$"(TCNT0, OCF0A, OC0A) at clock {clock}, {clocksPerCount} clocks per count against one");
				cpu.WriteData (TIFR0, OCF0A);
				reference.WriteData (TIFR0, OCF0A);
			}
		});
	}

	// "If the new value written to OCR0A is lower than the current value of TCNT0, the counter
	// will miss the compare match. The counter will then have to count to its maximum value
	// (0xFF) and wrap around starting at 0x00 before the compare match can occur", and "the TOV0
	// Flag is set in the same timer clock cycle that the counter counts from MAX to 0x00" (15.7.2)
	[Test]
	public void CtcAboveTopCountsToMaxAndWraps ([Values] bool eager)
	{
		var wrong = new List<string> ();
		foreach (var top in new[] { 0, 1, 9, 100 })
		foreach (var start in new[] { top + 1, 200, 254, 255 }) {
			if (start <= top) continue;
			foreach (var ocrB in new[] { 3, 230 })
			foreach (var clocksPerCount in new[] { 1, 2, 3, 5, 7, 11, 300 }) {
				var cpu = StartAboveTop (false, top, ocrB, start, eager);
				var model = new SingleSlopeModel { Top = top, OcrB = ocrB, Value = start, Pin = Oc0a (cpu) };
				for (var clock = clocksPerCount; clock <= 700; clock += clocksPerCount) {
					Step (cpu, clocksPerCount);
					for (var i = 0; i < clocksPerCount; i++) model.Clock (false);
					var got = (cpu.ReadData (TCNT0), cpu.Mmio.Data[TIFR0] & 7, Oc0a (cpu));
					var expected = (model.Value, model.Flags, model.Pin);
					if (got != expected) {
						wrong.Add ($"TOP {top}, from {start}, OCR0B {ocrB}, {clocksPerCount} clocks per count, clock {clock}: (TCNT0, TIFR0, OC0A) {got}, expected {expected}");
						break;
					}
					cpu.WriteData (TIFR0, 7);
					model.Flags = 0;
				}
			}
		}
		Assert.That (wrong, Is.Empty, $"{wrong.Count} runs differ, first ones");
	}

	// The 16-bit timer counts "to its maximum value (0xFFFF) and wrap around starting at 0x0000"
	// (16.9.2), and TOV1 is set as it counts from MAX to 0x0000
	[Test]
	public void Timer1CtcAboveTopCountsToMaxAndWraps ([Values] bool eager)
	{
		var cpu = new AvrCpu (new ushort[0x400]);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer1Config) { EagerScheduling = eager };
		cpu.WriteData (0x89, 0); // OCR1AH
		cpu.WriteData (0x88, 9); // OCR1A: TOP
		cpu.WriteData (0x81, 0x09); // TCCR1B: CTC (WGM12), no prescaler
		Step (cpu, 1);
		cpu.WriteData (0x85, 0xff); // TCNT1H
		cpu.WriteData (0x84, 0xf0); // TCNT1 = 0xFFF0, above TOP
		Step (cpu, 1);
		Step (cpu, 15);
		Assert.Multiple (() => {
			Assert.That (cpu.ReadData (0x84) | cpu.Mmio.Data[0x85] << 8, Is.EqualTo (0xffff), "TCNT1 15 clocks later");
			Assert.That (cpu.Mmio.Data[0x36], Is.Zero, "TIFR1 15 clocks later");
		});
		Step (cpu, 11);
		Assert.Multiple (() => {
			Assert.That (cpu.ReadData (0x84) | cpu.Mmio.Data[0x85] << 8, Is.Zero, "TCNT1 11 clocks later: through 0, up to TOP and cleared");
			Assert.That (cpu.Mmio.Data[0x36], Is.EqualTo (0x07), "TIFR1: TOV1 at MAX, OCF1B at 0 (OCR1B = 0), OCF1A at TOP");
		});
	}

	// Fast PWM with TOP = OCR0A counts "until the counter value matches the TOP value" (15.7.3):
	// above TOP it runs to MAX and wraps to BOTTOM as in CTC. TOV0 is set at TOP only (Table 15-8)
	[Test]
	public void FastPwmAboveTopCountsToMaxAndWraps ([Values] bool eager)
	{
		var wrong = new List<string> ();
		foreach (var top in new[] { 1, 9, 100 })
		foreach (var start in new[] { top + 1, 200, 254, 255 }) {
			if (start <= top) continue;
			foreach (var ocrB in new[] { 0, 230 })
			foreach (var clocksPerCount in new[] { 1, 2, 3, 5, 7, 11, 300 }) {
				var cpu = StartAboveTop (true, top, ocrB, start, eager);
				var model = new SingleSlopeModel { Top = top, OcrB = ocrB, Value = start };
				for (var clock = clocksPerCount; clock <= 700; clock += clocksPerCount) {
					Step (cpu, clocksPerCount);
					for (var i = 0; i < clocksPerCount; i++) model.Clock (true);
					var got = (cpu.ReadData (TCNT0), cpu.Mmio.Data[TIFR0] & 7);
					var expected = (model.Value, model.Flags);
					if (got != expected) {
						wrong.Add ($"TOP {top}, from {start}, OCR0B {ocrB}, {clocksPerCount} clocks per count, clock {clock}: (TCNT0, TIFR0) {got}, expected {expected}");
						break;
					}
					cpu.WriteData (TIFR0, 7);
					model.Flags = 0;
				}
			}
		}
		Assert.That (wrong, Is.Empty, $"{wrong.Count} runs differ, first ones");
	}

	// The datasheet's single-slope counter, one timer clock at a time: TCNT0, TIFR0 and OC0A
	// toggled on compare match A as in CTC with COM0A0. A match acts on the next timer clock,
	// the one that leaves OCR0x (15.5, Figures 15-10 and 15-11)
	private class SingleSlopeModel
	{
		public int Top, OcrB, Value, Flags;
		public bool Pin;

		public void Clock (bool fastPwm)
		{
			if (Value == Top) {
				Flags |= OCF0A;
				Pin = !Pin;
			}
			if (Value == OcrB) Flags |= OCF0B;
			if (Value == Top) {
				Value = 0;
				if (fastPwm || Top == 0xff) Flags |= TOV0;
			} else if (Value == 0xff) {
				Value = 0;
				if (!fastPwm) Flags |= TOV0;
			} else {
				Value++;
			}
		}
	}

	// Timer 0 in CTC or fast PWM with TOP = OCR0A = top, TCNT0 written to start (above TOP);
	// in CTC OC0A (PD6, an output) toggles on compare match
	private static AvrCpu StartAboveTop (bool fastPwm, int top, int ocrB, int start, bool eager)
	{
		var cpu = NewCpu (eager);
		_ = new GpioPort (cpu, GpioPort.PortDConfig);
		cpu.WriteData (DDRD, 0x40);
		cpu.WriteData (OCR0A, (byte)top);
		cpu.WriteData (OCR0B, (byte)ocrB);
		cpu.WriteData (TCCR0A, (byte)(fastPwm ? WGM01 | WGM00 : COM0A0 | WGM01));
		cpu.WriteData (TCCR0B, (byte)((fastPwm ? WGM02 : 0) | CS00));
		Step (cpu, 1); // The count event applies the clock select
		cpu.WriteData (TCNT0, (byte)start);
		Step (cpu, 1); // The write takes the place of this clock's count
		cpu.WriteData (TIFR0, 7);
		return cpu;
	}

	// Fast PWM sets OC0B at BOTTOM and clears it on the match (15.7.3): a count that covers
	// both has to leave the pin as the later of the two did, and a count of several periods
	// as the last one did
	[Test]
	public void FastPwmCountAcrossBottomMatchesOneClockAtATime ([Values] bool eager)
	{
		var wrong = new List<string> ();
		foreach (var (wgm2, top) in new[] { (false, 255), (true, 1), (true, 2), (true, 3), (true, 5), (true, 9) }) {
			foreach (var ocrB in new[] { 0, 1, 2, 3, 5, 8 }) {
				if (ocrB > top) continue;
				for (var clocksPerCount = 2; clocksPerCount <= 12; clocksPerCount++) {
					var reference = StartFastPwm (wgm2, top, ocrB, eager);
					var cpu = StartFastPwm (wgm2, top, ocrB, eager);
					for (var clock = clocksPerCount; clock <= 600; clock += clocksPerCount) {
						for (var i = 0; i < clocksPerCount; i++) Step (reference, 1);
						Step (cpu, clocksPerCount);
						var got = (cpu.ReadData (TCNT0), cpu.Mmio.Data[TIFR0] & 7, Oc0b (cpu));
						var expected = (reference.ReadData (TCNT0), reference.Mmio.Data[TIFR0] & 7, Oc0b (reference));
						if (got != expected) {
							wrong.Add ($"TOP {top}, OCR0B {ocrB}, {clocksPerCount} clocks per count, clock {clock}: (TCNT0, TIFR0, OC0B) {got}, one clock at a time {expected}");
							break;
						}
						cpu.WriteData (TIFR0, 7);
						reference.WriteData (TIFR0, 7);
					}
				}
			}
		}
		Assert.That (wrong, Is.Empty, $"{wrong.Count} runs differ, first ones");
	}

	// "Whenever TCNT0 equals OCR0A or OCR0B, the comparator signals a match" (15.5): below a TOP
	// lower than OCR0B the counter never equals it, so OCF0B stays clear (16.9.3: "a compare match
	// will never occur")
	[Test]
	public void CompareAboveTopNeverMatches ([Values] bool fastPwm, [Values] bool eager)
	{
		var cpu = NewCpu (eager);
		cpu.WriteData (OCR0A, 9);
		cpu.WriteData (OCR0B, 200);
		cpu.WriteData (TCCR0A, (byte)(fastPwm ? WGM01 | WGM00 : WGM01));
		cpu.WriteData (TCCR0B, (byte)((fastPwm ? WGM02 : 0) | CS00));
		for (var clock = 1; clock <= 100; clock++) {
			Step (cpu, 1);
			if ((cpu.Mmio.Data[TIFR0] & 4) == 0) continue;
			Assert.Fail ($"OCF0B set at clock {clock}, TCNT0 {cpu.ReadData (TCNT0)}");
		}
	}

	// Timer 0 in fast PWM, TOP = 0xFF or OCR0A, OC0B (PD5, an output) non-inverting
	private static AvrCpu StartFastPwm (bool wgm2, int top, int ocrB, bool eager)
	{
		var cpu = NewCpu (eager);
		_ = new GpioPort (cpu, GpioPort.PortDConfig);
		cpu.WriteData (DDRD, 0x20);
		cpu.WriteData (OCR0A, (byte)top);
		cpu.WriteData (OCR0B, (byte)ocrB);
		cpu.WriteData (TCCR0A, COM0B1 | WGM01 | WGM00);
		cpu.WriteData (TCCR0B, (byte)((wgm2 ? WGM02 : 0) | CS00));
		Step (cpu, 1); // The count event applies the clock select: TCNT0 counts from 0 now
		return cpu;
	}

	private static bool Oc0b (AvrCpu cpu) => (cpu.Mmio.Data[PIND] & 0x20) != 0;

	// Timer 0 in CTC with TOP = OCR0A = top, toggling OC0A (PD6, an output) on compare match
	private static AvrCpu StartCtcToggle (int top, bool eager)
	{
		var cpu = NewCpu (eager);
		_ = new GpioPort (cpu, GpioPort.PortDConfig);
		cpu.WriteData (DDRD, 0x40);
		cpu.WriteData (OCR0A, (byte)top);
		cpu.WriteData (TCCR0A, COM0A0 | WGM01);
		cpu.WriteData (TCCR0B, CS00);
		Step (cpu, 1); // The count event applies the clock select: TCNT0 counts from 0 now
		return cpu;
	}

	private static bool Oc0a (AvrCpu cpu) => (cpu.Mmio.Data[PIND] & 0x40) != 0;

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
