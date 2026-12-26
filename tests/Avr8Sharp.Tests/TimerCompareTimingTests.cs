using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The cycle of each compare event, from the ATmega328P datasheet: "A match will set the Output
/// Compare Flag at the next timer clock cycle" (14.5, 15.7), the clock on which TCNTn leaves
/// OCRnx (Figures 14-10, 14-11, 15-10 to 15-13). With no prescaler and TCCRnB written at cycle
/// 0, the first count comes at cycle 2, so TCNTn holds c - 2 + 1 = c - 1 at cycle c.
/// </summary>
[TestFixture]
public class TimerCompareTiming : AvrTestBase
{
	const int TIFR0 = 0x35;
	const int TIFR1 = 0x36;
	const int TCCR0A = 0x44;
	const int TCCR0B = 0x45;
	const int TCNT0 = 0x46;
	const int OCR0A = 0x47;
	const int OCR0B = 0x48;
	const int TCCR1B = 0x81;
	const int TCNT1 = 0x84;
	const int TCNT1H = 0x85;
	const int OCR1A = 0x88;
	const int OCR1AH = 0x89;
	const int DDRD = 0x2a;

	const int TOV0 = 1;
	const int OCF0A = 1 << 1;
	const int OCF0B = 1 << 2;
	const int OCF1A = 1 << 1;
	const int WGM00 = 1;
	const int WGM01 = 2;
	const int WGM02 = 1 << 3;
	const int WGM12 = 1 << 3;
	const int COM0A0 = 1 << 6;
	const int COM0A1 = 1 << 7;
	const int COM0B1 = 1 << 5;
	const int CS00 = 1;
	const int CS10 = 1;
	const int CS11 = 2;

	private GpioPort _portD;
	private TimerPeripheral _timer0;

	protected override void SetupPeripherals ()
	{
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_timer0 = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer1Config);
	}

	private void RunTo (ulong cycle)
	{
		while (Cpu.Cycles < cycle) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	private bool Oc0a => _portD.GetPinState (6) == PinState.High;

	private bool Oc0b => _portD.GetPinState (5) == PinState.High;

	[Test (Description = "Normal mode: OCF0A is set on the clock that takes TCNT0 from OCR0A to OCR0A + 1, and OnTimerEvent reports it on that cycle")]
	public void NormalModeFlagOnClockAfterMatch ()
	{
		var events = new List<(TimerEvent, ulong)> ();
		_timer0.OnTimerEvent = e => events.Add ((e, Cpu.Cycles));
		Cpu.WriteData (OCR0A, 10);
		Cpu.WriteData (OCR0B, 200);
		Cpu.WriteData (TCCR0B, CS00);
		RunTo (11);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (10));
			Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0A, Is.Zero, "TCNT0 = OCR0A: the match is not registered yet");
		});
		RunTo (12);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (11));
			Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0A, Is.EqualTo (OCF0A));
			Assert.That (events, Is.EqualTo (new[] { (TimerEvent.CompareA, 12UL) }));
		});
	}

	[Test (Description = "CTC: OCF0A is set on the clock that clears TCNT0 from TOP to BOTTOM, and OC0A toggles with it")]
	public void CtcFlagAndClearOnSameClock ()
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (OCR0A, 10);
		Cpu.WriteData (TCCR0A, COM0A0 | WGM01);
		Cpu.WriteData (TCCR0B, CS00);
		RunTo (11);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (10));
			Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0A, Is.Zero);
			Assert.That (Oc0a, Is.False);
		});
		RunTo (12);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (TCNT0), Is.Zero);
			Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0A, Is.EqualTo (OCF0A));
			Assert.That (Oc0a, Is.True);
		});

		// fOC0A = fclk / (2 (1 + OCR0A)): a toggle every 11 clocks
		RunTo (22);
		Assert.That (Oc0a, Is.True);
		RunTo (23);
		Assert.That (Oc0a, Is.False);
	}

	[Test (Description = "Fast PWM: OC0B clears with OCF0B as TCNT0 leaves OCR0B and sets at BOTTOM, OCR0B + 1 clocks high")]
	public void FastPwmPinAndFlagTogether ()
	{
		Cpu.WriteData (DDRD, 1 << 5);
		Cpu.WriteData (OCR0B, 10);
		Cpu.WriteData (TCCR0A, COM0B1 | WGM01 | WGM00);
		Cpu.WriteData (TCCR0B, CS00);
		RunTo (11);
		Assert.Multiple (() => {
			Assert.That (Oc0b, Is.False, "OC0B keeps its reset level until the first BOTTOM");
			Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0B, Is.Zero);
		});
		RunTo (12);
		Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0B, Is.EqualTo (OCF0B));

		// TOV0 and BOTTOM at cycle 257, the match 11 clocks later
		RunTo (257);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[TIFR0] & TOV0, Is.EqualTo (TOV0));
			Assert.That (Oc0b, Is.True);
		});
		Cpu.WriteData (TIFR0, OCF0B);
		RunTo (267);
		Assert.Multiple (() => {
			Assert.That (Oc0b, Is.True);
			Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0B, Is.Zero);
		});
		RunTo (268);
		Assert.Multiple (() => {
			Assert.That (Oc0b, Is.False);
			Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0B, Is.EqualTo (OCF0B));
		});
	}

	[Test (Description = "Fast PWM with TOP = OCR0A: OCF0A and TOV0 on the clock from TOP to BOTTOM")]
	public void FastPwmTopFlagsOnWrap ()
	{
		Cpu.WriteData (OCR0A, 10);
		Cpu.WriteData (TCCR0A, WGM01 | WGM00);
		Cpu.WriteData (TCCR0B, WGM02 | CS00);
		RunTo (11);
		Assert.That (Cpu.Mmio.Data[TIFR0] & (OCF0A | TOV0), Is.Zero);
		RunTo (12);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (TCNT0), Is.Zero);
			Assert.That (Cpu.Mmio.Data[TIFR0] & (OCF0A | TOV0), Is.EqualTo (OCF0A | TOV0));
		});
	}

	[Test (Description = "Phase correct: the match on the way up and on the way down, and TOV0 at BOTTOM, act on the clock that leaves the value")]
	public void PhaseCorrectEventsOnClockAfterValue ()
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (OCR0A, 10);
		Cpu.WriteData (TCCR0A, COM0A1 | WGM00);
		Cpu.WriteData (TCCR0B, CS00);

		// Up: 10 at cycle 11, 11 at cycle 12. OC0A is cleared, as it already is
		RunTo (11);
		Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0A, Is.Zero);
		RunTo (12);
		Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0A, Is.EqualTo (OCF0A));
		Cpu.WriteData (TIFR0, OCF0A);

		// TOP 255 at cycle 256, down to 10 at cycle 501: OC0A set at 502
		RunTo (501);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (10));
			Assert.That (Oc0a, Is.False);
			Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0A, Is.Zero);
		});
		RunTo (502);
		Assert.Multiple (() => {
			Assert.That (Oc0a, Is.True);
			Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0A, Is.EqualTo (OCF0A));
		});

		// BOTTOM at cycle 511, TOV0 as the counter leaves it at 512
		RunTo (511);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (TCNT0), Is.Zero);
			Assert.That (Cpu.Mmio.Data[TIFR0] & TOV0, Is.Zero);
		});
		RunTo (512);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (1));
			Assert.That (Cpu.Mmio.Data[TIFR0] & TOV0, Is.EqualTo (TOV0));
		});

		// Up through 10 again: cleared at 522, 2 x 10 clocks high
		RunTo (521);
		Assert.That (Oc0a, Is.True);
		RunTo (522);
		Assert.That (Oc0a, Is.False);
	}

	[Test (Description = "A TCNT0 write of TOP in CTC blocks the TOP match: the counter runs on to MAX and wraps")]
	public void CtcTcntWriteOfTopBlocksClear ()
	{
		Cpu.WriteData (OCR0A, 10);
		Cpu.WriteData (TCCR0A, WGM01);
		Cpu.WriteData (TCCR0B, CS00);
		RunTo (5);
		Cpu.WriteData (TCNT0, 10);
		RunTo (7); // The write takes the place of the count at 6, the blocked match is at 7
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (11));
			Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0A, Is.Zero);
		});

		// 11 at cycle 7, MAX at 251, BOTTOM and TOV0 at 252, TOP at 262 and the match at 263
		RunTo (252);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (TCNT0), Is.Zero);
			Assert.That (Cpu.Mmio.Data[TIFR0] & (OCF0A | TOV0), Is.EqualTo (TOV0));
		});
		RunTo (263);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (TCNT0), Is.Zero);
			Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0A, Is.EqualTo (OCF0A));
		});
	}

	[Test (Description = "Compare matches in CTC and phase correct PWM, with their pins and flags, do not allocate")]
	public void CompareEventsDoNotAllocate ()
	{
		Cpu.WriteData (DDRD, (1 << 6) | (1 << 5));
		Cpu.WriteData (OCR0A, 3);
		Cpu.WriteData (OCR0B, 1);
		Cpu.WriteData (TCCR0A, COM0A0 | WGM01);
		Cpu.WriteData (TCCR0B, CS00);
		RunTo (100);
		Allocations.AssertNoAllocations (() => RunTo (Cpu.Cycles + 8));
		Assert.That (Cpu.Mmio.Data[TIFR0] & (OCF0A | OCF0B), Is.EqualTo (OCF0A | OCF0B));

		Cpu.WriteData (TCCR0A, COM0A1 | COM0B1 | WGM00);
		Cpu.WriteData (TCCR0B, WGM02 | CS00);
		Allocations.AssertNoAllocations (() => RunTo (Cpu.Cycles + 8));
	}

	[Test (Description = "Timer1 CTC at clk/64: TCNT1 reads BOTTOM when OCF1A appears, never TOP")]
	public void CtcPrescaledFlagFindsCounterAtBottom ()
	{
		Cpu.WriteData (OCR1AH, 0);
		Cpu.WriteData (OCR1A, 249);
		Cpu.WriteData (TCCR1B, WGM12 | CS11 | CS10);

		// Prescaler ticks at 64k: TOP 249 at 249 x 64, BOTTOM and OCF1A at 250 x 64
		RunTo (250 * 64 - 1);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[TIFR1] & OCF1A, Is.Zero);
			Assert.That (Cpu.ReadData (TCNT1) | Cpu.ReadData (TCNT1H) << 8, Is.EqualTo (249));
		});
		RunTo (250 * 64);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[TIFR1] & OCF1A, Is.EqualTo (OCF1A));
			Assert.That (Cpu.ReadData (TCNT1) | Cpu.ReadData (TCNT1H) << 8, Is.Zero);
		});
	}
}
