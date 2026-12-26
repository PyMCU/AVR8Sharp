using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// A CPU write of TCNTn in the dual-slope modes, to every position in each direction of the count: where the counter goes
/// on the next clocks, the compare match the write blocks, and the level of OCnx afterwards. The direction is kept
/// except at BOTTOM (up, as measured on an ATmega328P in mode 9: 1, 3, 5, 3), at a variable TOP (up and on past it: "The
/// compare match for the TOP will be ignored and the counter will continue to 0xFFFF") and at a fixed TOP (down, as when
/// the counter arrives there). The symmetry rule at TOP (15.7.4, "the OCnx value at MAX must correspond to the result
/// of an up-counting Compare Match") is in the chapters of the 8-bit timers only, and so only they apply it.
/// </summary>
[TestFixture]
public class TimerDualSlopeTcntWrite : AvrTestBase
{
	const int TIFR0 = 0x35, TIFR1 = 0x36;
	const int TCCR0A = 0x44, TCCR0B = 0x45, TCNT0 = 0x46, OCR0A = 0x47, OCR0B = 0x48;
	const int TCCR1A = 0x80, TCCR1B = 0x81, TCNT1 = 0x84, ICR1 = 0x86, OCR1A = 0x88, OCR1B = 0x8a;
	const int DDRB = 0x24, DDRD = 0x2a;
	const int WGM00 = 1, WGM02 = 1 << 3, COM0A1 = 1 << 7, COM0A0 = 1 << 6, CS00 = 1;
	const int WGM10 = 1, WGM11 = 2, WGM12 = 1 << 3, WGM13 = 1 << 4, COM1A1 = 1 << 7, COM1A0 = 1 << 6, CS10 = 1;
	const byte OC0A = 6; // PD6
	const byte OC1A = 1; // PB1

	private GpioPort _portB = null!;
	private GpioPort _portD = null!;

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer1Config);
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	private void Write16 (int low, int value)
	{
		Cpu.WriteData ((ushort)(low + 1), (byte)(value >> 8));
		Cpu.WriteData ((ushort)low, (byte)value);
	}

	private int Tcnt (int timer)
	{
		if (timer == 0) return Cpu.ReadData (TCNT0);
		var low = Cpu.ReadData (TCNT1);
		return (Cpu.ReadData (TCNT1 + 1) << 8) | low;
	}

	private void WriteTcnt (int timer, int value)
	{
		if (timer == 0) Cpu.WriteData (TCNT0, (byte)value);
		else Write16 (TCNT1, value);
	}

	// Timer/Counter0 mode 1 (TOP 0xFF, the compare channel OCR0A) or 5 (TOP OCR0A, channel OCR0B); Timer/Counter1 mode 1
	// (TOP 0xFF, channel OCR1A), 9 and 11 (TOP OCR1A, channel OCR1B) or 10 (TOP ICR1, channel OCR1A). The compare
	// output, when asked for, is on channel A in the modes where it is not TOP
	private void Start (int timer, int mode, int top, int ocr, int com = 0)
	{
		if (timer == 0) {
			if (mode == 5) {
				Cpu.WriteData (OCR0A, (byte)top);
				Cpu.WriteData (OCR0B, (byte)ocr);
				Cpu.WriteData (TCCR0A, WGM00);
				Cpu.WriteData (TCCR0B, WGM02 | CS00);
			} else {
				Cpu.WriteData (OCR0A, (byte)ocr);
				Cpu.WriteData (TCCR0A, (byte)(com | WGM00));
				Cpu.WriteData (TCCR0B, CS00);
			}
			return;
		}
		switch (mode) {
			case 1:
				Write16 (OCR1A, ocr);
				Cpu.WriteData (TCCR1A, (byte)(com | WGM10));
				Cpu.WriteData (TCCR1B, CS10);
				break;
			case 9:
			case 11:
				Cpu.WriteData (TCCR1B, WGM12);   // CTC first, where OCR1A is written directly
				Write16 (OCR1A, top);
				Write16 (OCR1B, ocr);
				Cpu.WriteData (TCCR1A, (byte)(mode == 11 ? WGM11 | WGM10 : WGM10));
				Cpu.WriteData (TCCR1B, WGM13 | CS10);
				break;
			default:
				Cpu.WriteData (TCCR1A, WGM11);
				Cpu.WriteData (TCCR1B, WGM13);
				Write16 (ICR1, top);
				Write16 (OCR1A, ocr);
				Cpu.WriteData (TCCR1B, WGM13 | CS10);
				break;
		}
	}

	private void ToDirection (int timer, int top, bool up)
	{
		if (up) {
			Run (5);
			return;
		}
		for (var i = 0; i < 0x200 && Tcnt (timer) != top; i++) Run (1);
		Run (3);
	}

	[TestCase (0, 1, 0xFF, 0x80, 0x0, true, 0x1, 0x2, TestName = "T0Mode1_Bottom_Up")]
	[TestCase (0, 1, 0xFF, 0x80, 0x0, false, 0x1, 0x2, TestName = "T0Mode1_Bottom_Down")]
	[TestCase (0, 1, 0xFF, 0x80, 0x60, true, 0x61, 0x62, TestName = "T0Mode1_BelowOcr_Up")]
	[TestCase (0, 1, 0xFF, 0x80, 0x60, false, 0x5F, 0x5E, TestName = "T0Mode1_BelowOcr_Down")]
	[TestCase (0, 1, 0xFF, 0x80, 0x80, true, 0x81, 0x82, TestName = "T0Mode1_AtOcr_Up")]
	[TestCase (0, 1, 0xFF, 0x80, 0x80, false, 0x7F, 0x7E, TestName = "T0Mode1_AtOcr_Down")]
	[TestCase (0, 1, 0xFF, 0x80, 0xA0, true, 0xA1, 0xA2, TestName = "T0Mode1_AboveOcr_Up")]
	[TestCase (0, 1, 0xFF, 0x80, 0xA0, false, 0x9F, 0x9E, TestName = "T0Mode1_AboveOcr_Down")]
	[TestCase (0, 1, 0xFF, 0x80, 0xFF, true, 0xFE, 0xFD, TestName = "T0Mode1_FixedTop_Up")]
	[TestCase (0, 1, 0xFF, 0x80, 0xFF, false, 0xFE, 0xFD, TestName = "T0Mode1_FixedTop_Down")]
	[TestCase (0, 5, 0xC0, 0x40, 0x0, true, 0x1, 0x2, TestName = "T0Mode5_Bottom_Up")]
	[TestCase (0, 5, 0xC0, 0x40, 0x0, false, 0x1, 0x2, TestName = "T0Mode5_Bottom_Down")]
	[TestCase (0, 5, 0xC0, 0x40, 0x20, true, 0x21, 0x22, TestName = "T0Mode5_BelowOcr_Up")]
	[TestCase (0, 5, 0xC0, 0x40, 0x20, false, 0x1F, 0x1E, TestName = "T0Mode5_BelowOcr_Down")]
	[TestCase (0, 5, 0xC0, 0x40, 0x40, true, 0x41, 0x42, TestName = "T0Mode5_AtOcr_Up")]
	[TestCase (0, 5, 0xC0, 0x40, 0x40, false, 0x3F, 0x3E, TestName = "T0Mode5_AtOcr_Down")]
	[TestCase (0, 5, 0xC0, 0x40, 0x60, true, 0x61, 0x62, TestName = "T0Mode5_AboveOcr_Up")]
	[TestCase (0, 5, 0xC0, 0x40, 0x60, false, 0x5F, 0x5E, TestName = "T0Mode5_AboveOcr_Down")]
	[TestCase (0, 5, 0xC0, 0x40, 0xC0, true, 0xC1, 0xC2, TestName = "T0Mode5_VariableTop_Up")]
	[TestCase (0, 5, 0xC0, 0x40, 0xC0, false, 0xC1, 0xC2, TestName = "T0Mode5_VariableTop_Down")]
	[TestCase (0, 5, 0xC0, 0x40, 0xD0, true, 0xD1, 0xD2, TestName = "T0Mode5_AboveTop_Up")]
	[TestCase (0, 5, 0xC0, 0x40, 0xD0, false, 0xCF, 0xCE, TestName = "T0Mode5_AboveTop_Down")]
	[TestCase (0, 5, 0xC0, 0x40, 0xFF, true, 0x0, 0x1, TestName = "T0Mode5_Max_Up")]
	[TestCase (0, 5, 0xC0, 0x40, 0xFF, false, 0xFE, 0xFD, TestName = "T0Mode5_Max_Down")]
	[TestCase (1, 1, 0xFF, 0x80, 0x0, true, 0x1, 0x2, TestName = "T1Mode1_Bottom_Up")]
	[TestCase (1, 1, 0xFF, 0x80, 0x0, false, 0x1, 0x2, TestName = "T1Mode1_Bottom_Down")]
	[TestCase (1, 1, 0xFF, 0x80, 0x60, true, 0x61, 0x62, TestName = "T1Mode1_BelowOcr_Up")]
	[TestCase (1, 1, 0xFF, 0x80, 0x60, false, 0x5F, 0x5E, TestName = "T1Mode1_BelowOcr_Down")]
	[TestCase (1, 1, 0xFF, 0x80, 0x80, true, 0x81, 0x82, TestName = "T1Mode1_AtOcr_Up")]
	[TestCase (1, 1, 0xFF, 0x80, 0x80, false, 0x7F, 0x7E, TestName = "T1Mode1_AtOcr_Down")]
	[TestCase (1, 1, 0xFF, 0x80, 0xA0, true, 0xA1, 0xA2, TestName = "T1Mode1_AboveOcr_Up")]
	[TestCase (1, 1, 0xFF, 0x80, 0xA0, false, 0x9F, 0x9E, TestName = "T1Mode1_AboveOcr_Down")]
	[TestCase (1, 1, 0xFF, 0x80, 0xFF, true, 0xFE, 0xFD, TestName = "T1Mode1_FixedTop_Up")]
	[TestCase (1, 1, 0xFF, 0x80, 0xFF, false, 0xFE, 0xFD, TestName = "T1Mode1_FixedTop_Down")]
	[TestCase (1, 1, 0xFF, 0x80, 0x10F, true, 0x110, 0x111, TestName = "T1Mode1_AboveTop_Up")]
	[TestCase (1, 1, 0xFF, 0x80, 0x10F, false, 0x10E, 0x10D, TestName = "T1Mode1_AboveTop_Down")]
	[TestCase (1, 1, 0xFF, 0x80, 0xFFFF, true, 0x0, 0x1, TestName = "T1Mode1_Max_Up")]
	[TestCase (1, 1, 0xFF, 0x80, 0xFFFF, false, 0xFFFE, 0xFFFD, TestName = "T1Mode1_Max_Down")]
	[TestCase (1, 9, 0xC0, 0x40, 0x0, true, 0x1, 0x2, TestName = "T1Mode9_Bottom_Up")]
	[TestCase (1, 9, 0xC0, 0x40, 0x0, false, 0x1, 0x2, TestName = "T1Mode9_Bottom_Down")]
	[TestCase (1, 9, 0xC0, 0x40, 0x20, true, 0x21, 0x22, TestName = "T1Mode9_BelowOcr_Up")]
	[TestCase (1, 9, 0xC0, 0x40, 0x20, false, 0x1F, 0x1E, TestName = "T1Mode9_BelowOcr_Down")]
	[TestCase (1, 9, 0xC0, 0x40, 0x40, true, 0x41, 0x42, TestName = "T1Mode9_AtOcr_Up")]
	[TestCase (1, 9, 0xC0, 0x40, 0x40, false, 0x3F, 0x3E, TestName = "T1Mode9_AtOcr_Down")]
	[TestCase (1, 9, 0xC0, 0x40, 0x60, true, 0x61, 0x62, TestName = "T1Mode9_AboveOcr_Up")]
	[TestCase (1, 9, 0xC0, 0x40, 0x60, false, 0x5F, 0x5E, TestName = "T1Mode9_AboveOcr_Down")]
	[TestCase (1, 9, 0xC0, 0x40, 0xC0, true, 0xC1, 0xC2, TestName = "T1Mode9_VariableTop_Up")]
	[TestCase (1, 9, 0xC0, 0x40, 0xC0, false, 0xC1, 0xC2, TestName = "T1Mode9_VariableTop_Down")]
	[TestCase (1, 9, 0xC0, 0x40, 0xD0, true, 0xD1, 0xD2, TestName = "T1Mode9_AboveTop_Up")]
	[TestCase (1, 9, 0xC0, 0x40, 0xD0, false, 0xCF, 0xCE, TestName = "T1Mode9_AboveTop_Down")]
	[TestCase (1, 9, 0xC0, 0x40, 0xFFFF, true, 0x0, 0x1, TestName = "T1Mode9_Max_Up")]
	[TestCase (1, 9, 0xC0, 0x40, 0xFFFF, false, 0xFFFE, 0xFFFD, TestName = "T1Mode9_Max_Down")]
	[TestCase (1, 11, 0xC0, 0x40, 0x0, true, 0x1, 0x2, TestName = "T1Mode11_Bottom_Up")]
	[TestCase (1, 11, 0xC0, 0x40, 0x0, false, 0x1, 0x2, TestName = "T1Mode11_Bottom_Down")]
	[TestCase (1, 11, 0xC0, 0x40, 0x20, true, 0x21, 0x22, TestName = "T1Mode11_BelowOcr_Up")]
	[TestCase (1, 11, 0xC0, 0x40, 0x20, false, 0x1F, 0x1E, TestName = "T1Mode11_BelowOcr_Down")]
	[TestCase (1, 11, 0xC0, 0x40, 0x40, true, 0x41, 0x42, TestName = "T1Mode11_AtOcr_Up")]
	[TestCase (1, 11, 0xC0, 0x40, 0x40, false, 0x3F, 0x3E, TestName = "T1Mode11_AtOcr_Down")]
	[TestCase (1, 11, 0xC0, 0x40, 0x60, true, 0x61, 0x62, TestName = "T1Mode11_AboveOcr_Up")]
	[TestCase (1, 11, 0xC0, 0x40, 0x60, false, 0x5F, 0x5E, TestName = "T1Mode11_AboveOcr_Down")]
	[TestCase (1, 11, 0xC0, 0x40, 0xC0, true, 0xC1, 0xC2, TestName = "T1Mode11_VariableTop_Up")]
	[TestCase (1, 11, 0xC0, 0x40, 0xC0, false, 0xC1, 0xC2, TestName = "T1Mode11_VariableTop_Down")]
	[TestCase (1, 11, 0xC0, 0x40, 0xD0, true, 0xD1, 0xD2, TestName = "T1Mode11_AboveTop_Up")]
	[TestCase (1, 11, 0xC0, 0x40, 0xD0, false, 0xCF, 0xCE, TestName = "T1Mode11_AboveTop_Down")]
	[TestCase (1, 11, 0xC0, 0x40, 0xFFFF, true, 0x0, 0x1, TestName = "T1Mode11_Max_Up")]
	[TestCase (1, 11, 0xC0, 0x40, 0xFFFF, false, 0xFFFE, 0xFFFD, TestName = "T1Mode11_Max_Down")]
	[TestCase (1, 10, 0xC0, 0x40, 0x0, true, 0x1, 0x2, TestName = "T1Mode10_Bottom_Up")]
	[TestCase (1, 10, 0xC0, 0x40, 0x0, false, 0x1, 0x2, TestName = "T1Mode10_Bottom_Down")]
	[TestCase (1, 10, 0xC0, 0x40, 0x20, true, 0x21, 0x22, TestName = "T1Mode10_BelowOcr_Up")]
	[TestCase (1, 10, 0xC0, 0x40, 0x20, false, 0x1F, 0x1E, TestName = "T1Mode10_BelowOcr_Down")]
	[TestCase (1, 10, 0xC0, 0x40, 0x40, true, 0x41, 0x42, TestName = "T1Mode10_AtOcr_Up")]
	[TestCase (1, 10, 0xC0, 0x40, 0x40, false, 0x3F, 0x3E, TestName = "T1Mode10_AtOcr_Down")]
	[TestCase (1, 10, 0xC0, 0x40, 0x60, true, 0x61, 0x62, TestName = "T1Mode10_AboveOcr_Up")]
	[TestCase (1, 10, 0xC0, 0x40, 0x60, false, 0x5F, 0x5E, TestName = "T1Mode10_AboveOcr_Down")]
	[TestCase (1, 10, 0xC0, 0x40, 0xC0, true, 0xC1, 0xC2, TestName = "T1Mode10_VariableTop_Up")]
	[TestCase (1, 10, 0xC0, 0x40, 0xC0, false, 0xC1, 0xC2, TestName = "T1Mode10_VariableTop_Down")]
	[TestCase (1, 10, 0xC0, 0x40, 0xD0, true, 0xD1, 0xD2, TestName = "T1Mode10_AboveTop_Up")]
	[TestCase (1, 10, 0xC0, 0x40, 0xD0, false, 0xCF, 0xCE, TestName = "T1Mode10_AboveTop_Down")]
	[TestCase (1, 10, 0xC0, 0x40, 0xFFFF, true, 0x0, 0x1, TestName = "T1Mode10_Max_Up")]
	[TestCase (1, 10, 0xC0, 0x40, 0xFFFF, false, 0xFFFE, 0xFFFD, TestName = "T1Mode10_Max_Down")]
	public void NextClocksAfterAWrite (int timer, int mode, int top, int ocr, int written, bool up, int first, int second)
	{
		Start (timer, mode, top, ocr);
		ToDirection (timer, top, up);
		WriteTcnt (timer, written);
		Cpu.WriteData ((ushort)(timer == 0 ? TIFR0 : TIFR1), 0xff);
		Run (1); // the write lands at the end of its cycle
		var seen = new[] { Tcnt (timer), 0, 0 };
		Run (1);
		seen[1] = Tcnt (timer);
		Run (1);
		seen[2] = Tcnt (timer);
		Assert.That (seen, Is.EqualTo (new[] { written, first, second }));
		if (written == ocr) {
			// "All CPU write operations to the TCNTn Register will block any compare match that occur in the next timer
			// clock cycle": the clock that leaves the written OCRnx sets no flag
			var flag = timer == 0 ? (mode == 5 ? 4 : 2) : (mode is 9 or 11 ? 4 : 2);
			Assert.That (Cpu.Mmio.Data[timer == 0 ? TIFR0 : TIFR1] & flag, Is.Zero, "the match on the written value");
		}
	}

	[TestCase (0, false, PinState.Low, TestName = "Timer0FixedTopWrittenBelowOcr_NonInverted_UpLevelAtTop")]
	[TestCase (0, true, PinState.High, TestName = "Timer0FixedTopWrittenBelowOcr_Inverted_UpLevelAtTop")]
	[TestCase (1, false, PinState.High, TestName = "Timer1FixedTopWrittenBelowOcr_NonInverted_KeepsItsLevel")]
	[TestCase (1, true, PinState.Low, TestName = "Timer1FixedTopWrittenBelowOcr_Inverted_KeepsItsLevel")]
	[Description ("Counting up below OCRnx with the down-counting level, TCNTn written to the fixed TOP 0xFF: 15.7.4 makes " +
	              "this a transition without compare match for the 8-bit timers (\"The timer starts counting from a value " +
	              "higher than the one in OCRnx, and for that reason misses the Compare Match\"); the 16-bit chapters have " +
	              "no such sentence, and OC1A keeps its level until the next match")]
	public void FixedTopWrittenWhileCountingUpBelowOcr (int timer, bool inverted, PinState level)
	{
		Cpu.WriteData ((ushort)(timer == 0 ? DDRD : DDRB), (byte)(timer == 0 ? 1 << OC0A : 1 << OC1A));
		var com = timer == 0 ? (inverted ? COM0A1 | COM0A0 : COM0A1) : (inverted ? COM1A1 | COM1A0 : COM1A1);
		Start (timer, 1, 0xff, 0x80, com);
		Run (1030); // two periods of 510: counting up from BOTTOM again, with the level of the down-counting match
		for (var i = 0; i < 100 && Tcnt (timer) != 0x20; i++) Run (1);
		WriteTcnt (timer, 0xff);
		Run (20);
		Assert.That (Tcnt (timer), Is.InRange (0x81, 0xF0), "counting down from TOP, above OCRnx");
		Assert.That ((timer == 0 ? _portD : _portB).GetPinState (timer == 0 ? OC0A : OC1A), Is.EqualTo (level));
	}

	[TestCase (0, false, PinState.Low, TestName = "Timer0WrittenAboveOcr_NonInverted_UpLevelAtTop")]
	[TestCase (0, true, PinState.High, TestName = "Timer0WrittenAboveOcr_Inverted_UpLevelAtTop")]
	[TestCase (1, false, PinState.High, TestName = "Timer1WrittenAboveOcr_NonInverted_KeepsItsLevel")]
	[TestCase (1, true, PinState.Low, TestName = "Timer1WrittenAboveOcr_Inverted_KeepsItsLevel")]
	[Description ("Counting up below OCRnx, TCNTn written above it (0xF0): the counter misses the up-counting match and " +
	              "turns at TOP, where the 8-bit timers give OCnx the up-counting level and the 16-bit ones do not")]
	public void WrittenAboveOcrWhileCountingUp (int timer, bool inverted, PinState level)
	{
		Cpu.WriteData ((ushort)(timer == 0 ? DDRD : DDRB), (byte)(timer == 0 ? 1 << OC0A : 1 << OC1A));
		var com = timer == 0 ? (inverted ? COM0A1 | COM0A0 : COM0A1) : (inverted ? COM1A1 | COM1A0 : COM1A1);
		Start (timer, 1, 0xff, 0x80, com);
		Run (1030);
		for (var i = 0; i < 100 && Tcnt (timer) != 0x20; i++) Run (1);
		WriteTcnt (timer, 0xf0);
		Run (40);
		Assert.That (Tcnt (timer), Is.InRange (0x81, 0xF0), "past TOP, counting down above OCRnx");
		Assert.That ((timer == 0 ? _portD : _portB).GetPinState (timer == 0 ? OC0A : OC1A), Is.EqualTo (level));
	}

	[TestCase (0xFE, Description = "Control: written just below MAX, the counter counts up to MAX, turns, and OC0A takes the up-counting level there")]
	[TestCase (0xFF, Description = "ATmega328P 15.7.4 (Phase Correct PWM Mode): \"The timer starts counting from a value higher than the one in " +
	                               "OCR0x, and for that reason misses the Compare Match and hence the OCnx change that would have happened on the way " +
	                               "up\" is a transition without Compare Match, as \"To ensure symmetry around BOTTOM the OCnx value at MAX must " +
	                               "correspond to the result of an up-counting Compare Match\". TCNT0 written to MAX while counting up below " +
	                               "OCR0A: now counting down from MAX, OC0A never takes the up-counting level")]
	public void TcntWrittenAboveOcr0a_WhileCountingUp_Oc0aTakesTheUpLevelAtMax (int written)
	{
		Cpu.WriteData (DDRD, 1 << OC0A);
		Cpu.WriteData (OCR0A, 0x80);
		Cpu.WriteData (TCCR0A, COM0A1 | WGM00); // mode 1, clear on the up-counting match, set on the down-counting one
		Cpu.WriteData (TCCR0B, CS00);
		Run (1030); // two periods of 510: counting up from BOTTOM again
		for (var i = 0; i < 100 && Cpu.ReadData (TCNT0) != 0x20; i++) Run (1);
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (0x20));
		Assert.That (_portD.GetPinState (OC0A), Is.EqualTo (PinState.High), "set by the down-counting match of the period before");
		Cpu.WriteData (TCNT0, (byte)written);
		Run (20);
		Assert.That (Cpu.ReadData (TCNT0), Is.LessThan (0xF0), "counting down after MAX");
		Assert.That (Cpu.ReadData (TCNT0), Is.GreaterThan (0x80));
		Assert.That (_portD.GetPinState (OC0A), Is.EqualTo (PinState.Low), "the up-counting level at MAX");
	}

}
