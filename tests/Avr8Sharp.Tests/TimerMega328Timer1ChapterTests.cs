using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Statements of the ATmega328P chapter 16 (16-bit Timer/Counter1, DS40002061B) that older tests pinned only on
/// Timer/Counter0 or with a callback that may never run: here each one on Timer/Counter1 and its pins.
/// </summary>
[TestFixture]
public class TimerMega328Timer1Chapter : AvrTestBase
{
	const int TIFR1 = 0x36;
	const int TCCR1A = 0x80;
	const int TCCR1B = 0x81;
	const int TCCR1C = 0x82;
	const int TCNT1 = 0x84;
	const int ICR1 = 0x86;
	const int OCR1AL = 0x88;
	const int OCR1BL = 0x8a;
	const int DDRB = 0x24;
	const int PORTB = 0x25;
	const int DDRD = 0x2a;
	const int PORTD = 0x2b;

	const int TOV = 1;
	const int OCFA = 2;
	const int OCFB = 4;
	const int COMA1 = 1 << 7;
	const int COMA0 = 1 << 6;
	const int COMB1 = 1 << 5;
	const int COMB0 = 1 << 4;
	const int FOCA = 1 << 7;
	const int WGM12 = 1 << 3;
	const int WGM13 = 1 << 4;
	const int CS1 = 1;

	private GpioPort _portB;

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		_ = new GpioPort (Cpu, GpioPort.PortDConfig);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer1Config);
	}

	private void RunTo (ulong cycle)
	{
		while (Cpu.Cycles < cycle) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	private void Step () => RunTo (Cpu.Cycles + 1);

	private int Tcnt1 ()
	{
		var low = Cpu.ReadData (TCNT1);
		return (Cpu.ReadData (TCNT1 + 1) << 8) | low;
	}

	private void Write16 (int low, int value)
	{
		Cpu.WriteData ((ushort)(low + 1), (byte)(value >> 8));
		Cpu.WriteData ((ushort)low, (byte)value);
	}

	// ICR1 can only be written in a mode with ICR1 as TOP: mode 14 for the write, then TCCR1A/B as given
	private void Timer1Mode (int mode, int icr = -1, int ocra = -1, int cs = CS1)
	{
		var com = Cpu.Mmio.Data[TCCR1A] & 0xf0;
		if (ocra >= 0) Write16 (OCR1AL, ocra);
		if (icr >= 0) {
			Cpu.WriteData (TCCR1A, (byte)(com | 2));
			Cpu.WriteData (TCCR1B, WGM13 | WGM12);
			Write16 (ICR1, icr);
		}
		Cpu.WriteData (TCCR1A, (byte)(com | mode & 3));
		Cpu.WriteData (TCCR1B, (byte)((mode & 0xc) << 1 | cs));
	}

	private bool Pb (int pin) => _portB.GetPinState ((byte)pin) == PinState.High;

	private int HighCycles (int pin, int cycles)
	{
		var high = 0;
		for (var i = 0; i < cycles; i++) { Step (); if (Pb (pin)) high++; }
		return high;
	}

	private List<int> RisingEdgeGaps (int pin, int cycles)
	{
		var gaps = new List<int> ();
		var level = Pb (pin);
		ulong last = 0;
		for (var i = 0; i < cycles; i++) {
			Step ();
			var now = Pb (pin);
			if (now && !level) {
				if (last != 0) gaps.Add ((int)(Cpu.Cycles - last));
				last = Cpu.Cycles;
			}
			level = now;
		}
		return gaps;
	}

	[TestCase (2, 8)]
	[TestCase (3, 64)]
	[TestCase (4, 256)]
	[TestCase (5, 1024)]
	[Description ("Table 16-5: CS12:0 = 2..5 select clk_I/O/8, /64, /256 and /1024 (from prescaler); the prescaler runs from " +
	              "reset, so with the clock selected at cycle 0 TCNT1 counts on cycles N, 2N and 3N")]
	public void Timer1ClockSelectTable (int cs, int n)
	{
		Cpu.WriteData (TCCR1B, (byte)cs);
		RunTo ((ulong)(3 * n - 1));
		Assert.That (Tcnt1 (), Is.EqualTo (2));
		RunTo ((ulong)(3 * n));
		Assert.That (Tcnt1 (), Is.EqualTo (3));
	}

	[Test (Description = "Table 16-5: CS12:0 = 6, \"External clock source on T1 pin. Clock on falling edge\" (T1 = PD5): rising " +
	                     "edges leave TCNT1, each falling edge counts once")]
	public void Timer1CountsFallingEdgesOfT1 ()
	{
		Cpu.WriteData (DDRD, 1 << 5);
		Cpu.WriteData (TCCR1B, 6);
		RunTo (Cpu.Cycles + 2);
		for (var i = 0; i < 5; i++) {
			Cpu.WriteData (PORTD, 1 << 5);
			RunTo (Cpu.Cycles + 4);
			Assert.That (Tcnt1 (), Is.EqualTo (i), "after a rising edge");
			Cpu.WriteData (PORTD, 0);
			RunTo (Cpu.Cycles + 4);
		}
		Assert.That (Tcnt1 (), Is.EqualTo (5));
	}

	[Test (Description = "16.5: \"When no clock source is selected (CS12:0 = 0) the timer is stopped. However, the TCNT1 value can " +
	                     "be accessed by the CPU, independent of whether clk_T1 is present or not\"")]
	public void Timer1StoppedWithNoClockSource ()
	{
		Cpu.WriteData (TCCR1B, CS1);
		RunTo (50);
		Cpu.WriteData (TCCR1B, 0);
		RunTo (51); // the write takes effect with the count event of the next cycle
		var stopped = Tcnt1 ();
		RunTo (500);
		Assert.That (Tcnt1 (), Is.EqualTo (stopped));
		Write16 (TCNT1, 0x1234);
		RunTo (600);
		Assert.That (Tcnt1 (), Is.EqualTo (0x1234));
	}

	[Test (Description = "16.6.1: \"An Input Capture can be triggered by software by controlling the port of the ICP1 pin\": " +
	                     "ICP1 = PB0 an output, PORTB0 written high with ICES1 set")]
	public void SoftwareCaptureThroughThePortOfIcp1 ()
	{
		Cpu.WriteData (DDRB, 1);
		Cpu.WriteData (TCCR1B, (1 << 6) | CS1);
		RunTo (100);
		Cpu.WriteData (PORTB, 1);
		RunTo (110);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[TIFR1] & (1 << 5), Is.EqualTo (1 << 5));
			Assert.That (Cpu.ReadData (ICR1) | Cpu.ReadData (ICR1 + 1) << 8, Is.InRange (100, 104));
		});
	}

	[Test (Description = "16.9.1: \"In normal operation the Timer/Counter Overflow Flag (TOV1) will be set in the same timer clock " +
	                     "cycle as the TCNT1 becomes zero\" (mode 0)")]
	public void NormalModeTov1WhenTcnt1BecomesZero ()
	{
		Write16 (TCNT1, 0xfff0);
		Cpu.WriteData (TCCR1B, CS1);
		while (Tcnt1 () != 0xffff) Step ();
		Assert.That (Cpu.Mmio.Data[TIFR1] & TOV, Is.Zero);
		Step ();
		Assert.Multiple (() => {
			Assert.That (Tcnt1 (), Is.Zero);
			Assert.That (Cpu.Mmio.Data[TIFR1] & TOV, Is.EqualTo (TOV));
		});
	}

	[Test (Description = "16.7.2: \"All CPU writes to the TCNT1 Register will block any compare match that occurs in the next timer " +
	                     "clock cycle, even when the timer is stopped. This feature allows OCR1x to be initialized to the same " +
	                     "value as TCNT1 without triggering an interrupt when the Timer/Counter clock is enabled\"")]
	public void TcntWriteBlocksTheNextMatchEvenStopped ()
	{
		Write16 (OCR1AL, 100);
		Write16 (TCNT1, 100);
		RunTo (Cpu.Cycles + 10);
		Cpu.WriteData (TCCR1B, CS1);
		RunTo (Cpu.Cycles + 5);
		Assert.Multiple (() => {
			Assert.That (Tcnt1 (), Is.GreaterThan (100));
			Assert.That (Cpu.Mmio.Data[TIFR1] & OCFA, Is.Zero, "stopped");
		});

		Write16 (TCNT1, 100);
		RunTo (Cpu.Cycles + 5);
		Assert.That (Cpu.Mmio.Data[TIFR1] & OCFA, Is.Zero, "running");
	}

	[Test (Description = "16.8: \"If a system reset occur, the OC1x Register is reset to 0\": with COM1A set and PORTB1 high the " +
	                     "pin shows the OC1A register")]
	public void Oc1aRegisterStartsAtZero ()
	{
		Cpu.WriteData (PORTB, 1 << 1);
		Cpu.WriteData (DDRB, 1 << 1);
		Cpu.WriteData (TCCR1A, COMA1 | COMA0);
		Assert.That (Pb (1), Is.False);
	}

	[Test (Description = "16.7.3: \"The OC1x Register keeps its value even when changing between Waveform Generation modes ... " +
	                     "Changing the COM1x1:0 bits will take effect immediately\"; 16.8.1: \"A change of the COM1x1:0 bits state " +
	                     "will have effect at the first compare match after the bits are written\"")]
	public void Oc1aRegisterKeepsItsValueAndComActsAtTheNextMatch ()
	{
		Cpu.WriteData (DDRB, 1 << 1);
		Cpu.WriteData (TCCR1A, COMA1 | COMA0);
		Cpu.WriteData (TCCR1C, FOCA);              // OC1A = 1
		Assert.That (Pb (1), Is.True);

		Cpu.WriteData (TCCR1A, 0);                 // the pin goes back to PORTB1 at once
		Assert.That (Pb (1), Is.False);
		Timer1Mode (14, icr: 50, cs: 0);           // through fast PWM and back to normal
		Timer1Mode (0, cs: 0);

		Write16 (OCR1AL, 5);
		Cpu.WriteData (TCCR1A, COMA1);             // clear on match: the pin shows OC1A, still 1
		Assert.That (Pb (1), Is.True);
		Cpu.WriteData (TCCR1B, CS1);
		RunTo (Cpu.Cycles + 10);
		Assert.That (Pb (1), Is.False, "cleared at the first match");
	}

	[Test (Description = "16.7.1: \"Forcing compare match will not set the OCF1x Flag or reload/clear the timer, but the OC1x pin " +
	                     "will be updated as if a real compare match had occurred\"; 16.11.3: \"A FOC1A/FOC1B strobe will not " +
	                     "generate any interrupt nor will it clear the timer in Clear Timer on Compare match (CTC) mode using OCR1A " +
	                     "as TOP\"")]
	public void Foc1aInCtcTogglesWithoutFlagOrClear ()
	{
		Cpu.WriteData (DDRB, 1 << 1);
		Cpu.WriteData (TCCR1A, COMA0);
		Timer1Mode (4, ocra: 1000);
		RunTo (50);
		var before = Tcnt1 ();
		Cpu.WriteData (TCCR1C, FOCA);
		Assert.Multiple (() => {
			Assert.That (Pb (1), Is.True, "toggled");
			Assert.That (Tcnt1 (), Is.GreaterThanOrEqualTo (before), "not cleared");
			Assert.That (Cpu.Mmio.Data[TIFR1] & OCFA, Is.Zero, "no OCF1A");
		});
	}

	[TestCase (1, false, true, TestName = "Com1b01TogglesOc1bOnCompareMatch")]
	[TestCase (2, true, false, TestName = "Com1b10ClearsOc1bOnCompareMatch")]
	[TestCase (3, false, true, TestName = "Com1b11SetsOc1bOnCompareMatch")]
	[Description ("Table 16-1 (non-PWM): COM1B1:0 = 1 \"Toggle OC1A/OC1B on Compare Match\", 2 \"Clear\", 3 \"Set\"; on OC1B = PB2, " +
	              "in normal mode with OCR1B = 10")]
	public void NonPwmCompareOutputOnOc1b (int com, bool before, bool after)
	{
		Cpu.WriteData (DDRB, 1 << 2);
		if (before) {
			Cpu.WriteData (TCCR1A, COMB1 | COMB0);
			Cpu.WriteData (TCCR1C, 1 << 6);       // FOC1B: OC1B = 1
		}
		Write16 (OCR1BL, 10);
		Cpu.WriteData (TCCR1A, (byte)(com << 4));
		Cpu.WriteData (TCCR1B, CS1);
		RunTo (8);
		Assert.That (Pb (2), Is.EqualTo (before));
		RunTo (30);
		Assert.That (Pb (2), Is.EqualTo (after));
	}

	[TestCase (9, 2, 160, TestName = "CtcToggleOcr1a9AtClk8Is160Cycles")]
	[TestCase (0, 1, 2, TestName = "CtcToggleOcr1a0IsHalfTheClock")]
	[Description ("16.9.2: \"The waveform frequency is defined by the following equation: f_OC1A = f_clk_I/O / (2 N (1 + OCR1A))\", " +
	              "and \"The waveform generated will have a maximum frequency of f_OC1A = f_clk_I/O/2 when OCR1A is set to zero\"")]
	public void Timer1CtcToggleFrequency (int ocr1a, int cs, int period)
	{
		Cpu.WriteData (DDRB, 1 << 1);
		Cpu.WriteData (TCCR1A, COMA0);
		Timer1Mode (4, ocra: ocr1a, cs: cs);
		var gaps = RisingEdgeGaps (1, period * 8);
		Assert.That (gaps.Count, Is.GreaterThan (3));
		Assert.That (gaps, Is.All.EqualTo (period));
	}

	[Test (Description = "16.9.3: toggling OC1A in fast PWM mode 15: \"The waveform generated will have a maximum frequency of " +
	                     "f_OC1A = f_clk_I/O/2 when OCR1A is set to zero (0x0000)\"")]
	public void FastPwmMode15ToggleAtOcr1aZeroIsHalfTheClock ()
	{
		Cpu.WriteData (DDRB, 1 << 1);
		Cpu.WriteData (TCCR1A, COMA0);
		Timer1Mode (15, ocra: 0);
		var gaps = RisingEdgeGaps (1, 40);
		Assert.That (gaps.Count, Is.GreaterThan (10));
		Assert.That (gaps, Is.All.EqualTo (2));
	}

	[TestCase (COMB1, 310, TestName = "FastPwmNonInvertingOc1bHighFromBottomToMatch")]
	[TestCase (COMB1 | COMB0, 690, TestName = "FastPwmInvertingOc1bLowFromBottomToMatch")]
	[Description ("16.9.3: \"In non-inverting Compare Output mode, the Output Compare (OC1x) is cleared on the compare match between " +
	              "TCNT1 and OCR1x, and set at BOTTOM. In inverting Compare Output mode output is set on compare match and cleared " +
	              "at BOTTOM\" (mode 14, ICR1 = 99, OCR1B = 30: high 31 timer clocks in 100 non-inverted)")]
	public void FastPwmOutputs (int com, int high)
	{
		Cpu.WriteData (DDRB, 1 << 2);
		Write16 (OCR1BL, 30);
		Cpu.WriteData (TCCR1A, (byte)com);
		Timer1Mode (14, icr: 99);
		RunTo (300);
		Assert.That (HighCycles (2, 1000), Is.EqualTo (high));
	}

	[Test (Description = "16.9.3: \"If the OCR1x is set equal to BOTTOM (0x0000) the output will be a narrow spike for each TOP+1 " +
	                     "timer clock cycle\" (mode 14, ICR1 = 99, OCR1B = 0, non-inverting)")]
	public void FastPwmOcr1bAtBottomIsANarrowSpike ()
	{
		Cpu.WriteData (DDRB, 1 << 2);
		Cpu.WriteData (TCCR1A, COMB1);
		Timer1Mode (14, icr: 99);
		RunTo (300);
		Assert.That (HighCycles (2, 1000), Is.EqualTo (10));
	}

	[TestCase (COMB1, 60, TestName = "PhaseCorrectNonInvertingOc1b")]
	[TestCase (COMB1 | COMB0, 140, TestName = "PhaseCorrectInvertingOc1b")]
	[Description ("16.9.4: \"In non-inverting Compare Output mode, the Output Compare (OC1x) is cleared on the compare match between " +
	              "TCNT1 and OCR1x while upcounting, and set on the compare match while downcounting. In inverting Output Compare " +
	              "mode, the operation is inverted\" (mode 10, ICR1 = 100, OCR1B = 30: a period of 200, low from 30 up to 30 down)")]
	public void PhaseCorrectOutputs (int com, int high)
	{
		Cpu.WriteData (DDRB, 1 << 2);
		Write16 (OCR1BL, 30);
		Cpu.WriteData (TCCR1A, (byte)com);
		Timer1Mode (10, icr: 100);
		RunTo (500);
		Assert.That (HighCycles (2, 200), Is.EqualTo (high));
	}

	[Test (Description = "16.9.3: \"If the TOP value is lower than any of the Compare Registers, a compare match will never occur " +
	                     "between the TCNT1 and the OCR1x\" (mode 14, ICR1 = 9, OCR1B = 200)")]
	public void CompareAboveTopNeverMatches ()
	{
		Write16 (OCR1BL, 200);
		Timer1Mode (14, icr: 9);
		for (var i = 0; i < 300; i++) {
			Step ();
			Assert.That (Cpu.Mmio.Data[TIFR1] & OCFB, Is.Zero, $"cycle {Cpu.Cycles}");
		}
	}

	[Test (Description = "16.9.3: \"The ICR1 Register is not double buffered. This means that if ICR1 is changed to a low value when " +
	                     "the counter is running with none or a low prescaler value, there is a risk that the new ICR1 value written " +
	                     "is lower than the current value of TCNT1. The result will then be that the counter will miss the compare " +
	                     "match at the TOP value. The counter will then have to count to the MAX value (0xFFFF) and wrap around " +
	                     "starting at 0x0000 before the compare match can occur\"")]
	public void FastPwmIcr1WrittenBelowTcnt1RunsToMax ()
	{
		Timer1Mode (14, icr: 1000);
		while (Tcnt1 () != 500) Step ();
		Write16 (ICR1, 100);
		var max = 0;
		var wrapped = false;
		for (var i = 0; i < 66000 && !wrapped; i++) {
			Step ();
			var t = Tcnt1 ();
			if (t < 500) wrapped = true; else max = Math.Max (max, t);
		}
		Assert.Multiple (() => {
			Assert.That (wrapped, Is.True);
			Assert.That (max, Is.EqualTo (0xffff));
		});
		var top = 0;
		for (var i = 0; i < 300; i++) { Step (); top = Math.Max (top, Tcnt1 ()); }
		Assert.That (top, Is.EqualTo (100), "the new TOP after the wrap");
	}
}
