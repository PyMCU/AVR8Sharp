using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Phase correct PWM of the 8-bit timers, ATmega328P datasheet 15.7.4 (18.7.4 for Timer/Counter2, the same in the
/// ATmega2560 and ATtiny datasheets): "At the very start of period 2 in Figure 15-7 OCnx has a transition from high to
/// low even though there is no Compare Match. The point of this transition is to ensure symmetry around BOTTOM. There
/// are two cases that give a transition without Compare Match. OCRnx changes its value from MAX, like in Figure 15-7.
/// When the OCR0A value is MAX the OCn pin value is the same as the result of a down-counting Compare Match. To ensure
/// symmetry around BOTTOM the OCnx value at MAX must correspond to the result of an up-counting Compare Match. The
/// timer starts counting from a value higher than the one in OCRnx, and for that reason misses the Compare Match and
/// hence the OCnx change that would have happened on the way up." A period of Figure 15-7 starts at TOP, where OCRnx
/// is updated.
/// </summary>
[TestFixture]
public class TimerPhaseCorrectSymmetry : AvrTestBase
{
	const int DDRD = 0x2a;
	const int TCCR0A = 0x44;
	const int TCCR0B = 0x45;
	const int TCNT0 = 0x46;
	const int OCR0A = 0x47;
	const int COM0A1 = 1 << 7;
	const int COM0A0 = 1 << 6;
	const int WGM00 = 1;

	private GpioPort _portD = null!;

	protected override void SetupPeripherals ()
	{
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
	}

	private bool Oc0a => _portD.GetPinState (6) == PinState.High;

	private void Step ()
	{
		Cpu.Cycles++;
		Cpu.Tick ();
	}

	// Runs until TCNT0 leaves TOP (255 -> 254): the clock that starts a period of Figure 15-7
	private void RunToTop ()
	{
		var previous = Cpu.ReadData (TCNT0);
		while (true) {
			Step ();
			var tcnt = Cpu.ReadData (TCNT0);
			if (previous == 255 && tcnt == 254) return;
			previous = tcnt;
		}
	}

	private void Start (bool inverted, byte ocr)
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (OCR0A, ocr);
		Cpu.WriteData (TCCR0A, (byte)(COM0A1 | (inverted ? COM0A0 : 0) | WGM00));
		Cpu.WriteData (TCCR0B, 1);
	}

	[TestCase (false, TestName = "OcrFromMaxFallsAtTop")]
	[TestCase (true, TestName = "OcrFromMaxRisesAtTopWhenInverted")]
	public void OcrChangedFromMaxTakesTheUpCountingLevelAtTop (bool inverted)
	{
		Start (inverted, 0xff);
		RunToTop ();
		RunToTop ();
		Assert.That (Oc0a, Is.EqualTo (!inverted), "OCR0A = MAX: the level of a down-counting match");
		Cpu.WriteData (OCR0A, 0x40);
		// Through the rest of period, the old OCR0A still in place
		var before = new List<bool> ();
		while (Cpu.ReadData (TCNT0) != 255) { Step (); before.Add (Oc0a); }
		Assert.That (before, Is.All.EqualTo (!inverted), "up to TOP");
		Step ();
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (254));
		Assert.That (Oc0a, Is.EqualTo (inverted), "on the clock that leaves TOP: the level of an up-counting match");
		// Then the down-counting match at 0x40 and the up-counting one, 128 clocks apart around BOTTOM
		var edges = new List<int> ();
		var level = Oc0a;
		for (var clock = 0; clock < 510; clock++) {
			Step ();
			if (Oc0a != level) { edges.Add (clock); level = Oc0a; }
		}
		Assert.That (edges.Count, Is.EqualTo (2), "the down-counting match and the up-counting one, and none at the next TOP");
		Assert.That (edges[1] - edges[0], Is.EqualTo (128));
	}

	[TestCase (false, TestName = "MissedUpCountMatchFallsAtTop")]
	[TestCase (true, TestName = "MissedUpCountMatchRisesAtTopWhenInverted")]
	public void TcntWrittenAboveOcrTakesTheUpCountingLevelAtTop (bool inverted)
	{
		Start (inverted, 0x40);
		RunToTop ();
		// Past BOTTOM, counting up below OCR0A: the level of the down-counting match. The write does not turn the
		// counter round, so 0x10 is waited for on the way up
		while (Cpu.ReadData (TCNT0) != 0) Step ();
		while (Cpu.ReadData (TCNT0) != 0x10) Step ();
		Assert.That (Oc0a, Is.EqualTo (!inverted));
		Cpu.WriteData (TCNT0, 0x80);
		while (Cpu.ReadData (TCNT0) != 255) Step ();
		Assert.That (Oc0a, Is.EqualTo (!inverted), "the match on the way up was missed");
		Step ();
		Assert.That (Oc0a, Is.EqualTo (inverted), "on the clock that leaves TOP: the level of an up-counting match");
	}

	[Test (Description = "OCR0A = MAX holds the output high and OCR0A = BOTTOM low, period after period (non-inverted)")]
	public void ExtremeValuesHoldTheOutput ([Values (0, 0xff)] int ocr)
	{
		Start (false, (byte)ocr);
		RunToTop ();
		var levels = new HashSet<bool> ();
		for (var clock = 0; clock < 1020; clock++) { Step (); levels.Add (Oc0a); }
		Assert.That (levels, Is.EqualTo (new HashSet<bool> { ocr != 0 }));
	}
}
