using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Timer behaviours checked against the ATmega328P and ATmega2560 datasheets.
/// </summary>
[TestFixture]
public class TimerFidelity : AvrTestBase
{
	const int TIFR0 = 0x35;
	const int TIFR1 = 0x36;
	const int TCCR0A = 0x44;
	const int TCCR0B = 0x45;
	const int TCNT0 = 0x46;
	const int OCR0A = 0x47;
	const int GTCCR = 0x43;
	const int TCCR2B = 0xb1;
	const int TCNT2 = 0xb2;
	const int TIMSK1 = 0x6f;
	const int TCCR1A = 0x80;
	const int TCCR1B = 0x81;
	const int TCCR1C = 0x82;
	const int TCNT1 = 0x84;
	const int TCNT1H = 0x85;
	const int ICR1 = 0x86;
	const int ICR1H = 0x87;
	const int DDRD = 0x2a;
	const int PORTD = 0x2b;

	const int OCF0A = 1 << 1;
	const int ICF1 = 1 << 5;
	const int WGM00 = 1;
	const int WGM01 = 2;
	const int WGM10 = 1;
	const int WGM11 = 2;
	const int WGM12 = 1 << 3;
	const int WGM13 = 1 << 4;
	const int CS00 = 1;
	const int CS01 = 2;
	const int CS10 = 1;
	const int ICES1 = 1 << 6;
	const int ICNC1 = 1 << 7;
	const int COM0A1 = 1 << 7;
	const int FOC0A = 1 << 7;
	const int FOC1A = 1 << 7;
	const int FOC1B = 1 << 6;
	const int TSM = 1 << 7;
	const int PSRASY = 1 << 1;
	const int PSRSYNC = 1 << 0;
	const int CS11 = 2;
	const int CS22 = 4;

	private GpioPort _portB;
	private GpioPort _portD;
	private TimerPeripheral _timer0;
	private TimerPeripheral _timer1;

	private TimerPeripheral _timer2;

	protected override void SetupPeripherals()
	{
		_portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_timer0 = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
		_timer1 = new TimerPeripheral (Cpu, TimerPeripheral.Timer1Config);
		_timer2 = new TimerPeripheral (Cpu, TimerPeripheral.Timer2Config);
	}

	private void RunTo (ulong cycle)
	{
		while (Cpu.Cycles < cycle) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	private ushort Icr1 => Cpu.Mmio.DataView.GetUint16 (ICR1, true);

	private void WriteIcr1 (ushort value)
	{
		Cpu.WriteData (ICR1H, (byte)(value >> 8));
		Cpu.WriteData (ICR1, (byte)value);
	}

	private ushort ReadTcnt1 ()
	{
		var low = Cpu.ReadData (TCNT1);
		return (ushort)((Cpu.ReadData (TCNT1H) << 8) | low);
	}

	[Test (Description = "ICR1 written in an 8-bit fixed TOP mode keeps its high byte")]
	public void Icr1WrittenInFixedTopModeKeepsHighByte ()
	{
		Cpu.WriteData (TCCR1A, WGM10); // Mode 1, as the Arduino core leaves it
		WriteIcr1 (39999);
		Assert.That (Icr1, Is.EqualTo (39999));

		Cpu.WriteData (TCCR1A, WGM11);
		Cpu.WriteData (TCCR1B, WGM13 | WGM12 | CS10); // Mode 14, TOP = ICR1
		Assert.That (_timer1.TOP, Is.EqualTo (39999));
	}

	[Test (Description = "An edge on ICP1 (PB0) captures TCNT1 on the ATmega328P")]
	public void Icp1EdgeOnPb0Captures ()
	{
		Cpu.WriteData (TCCR1B, ICES1 | CS10);
		RunTo (100);
		var tcnt = ReadTcnt1 ();
		_portB.SetPinValue (0, true);
		// ICP1 is "sampled using the same technique as for the T1 pin": the edge reaches the capture three cycles later
		RunTo (102);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.Zero);
		RunTo (103);

		Assert.Multiple (() =>
		{
			Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1));
			Assert.That (Icr1, Is.EqualTo (tcnt + 3));
		});
	}

	[Test (Description = "FOC0A with COM0A = 0 leaves the pin to the port")]
	public void ForceCompareWithCom0LeavesPinAlone ()
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (TCCR0B, FOC0A);
		Cpu.WriteData (PORTD, 1 << 6);
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.High));
	}

	[TestCase (WGM13 | WGM12, 0, TestName = "InputCaptureLeavesIcrAloneInMode12")]
	[TestCase (WGM13 | WGM12, WGM11, TestName = "InputCaptureLeavesIcrAloneInMode14")]
	[TestCase (WGM13, 0, TestName = "InputCaptureLeavesIcrAloneInMode8")]
	[TestCase (WGM13, WGM11, TestName = "InputCaptureLeavesIcrAloneInMode10")]
	public void InputCaptureLeavesIcrAloneWhenIcrIsTop (int wgmB, int wgmA)
	{
		WriteIcr1 (39999);
		Cpu.WriteData (TCCR1A, (byte)wgmA);
		Cpu.WriteData (TCCR1B, (byte)(wgmB | ICES1 | CS10));
		RunTo (500);
		_portB.SetPinValue (0, true);

		Assert.Multiple (() =>
		{
			Assert.That (Icr1, Is.EqualTo (39999));
			Assert.That (_timer1.TOP, Is.EqualTo (39999));
			Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.Zero);
		});
	}

	// Set on the clock that leaves TOP (Figure 15-12): single slope with TOV1, from TOP to BOTTOM; dual slope from TOP to TOP - 1
	[TestCase (WGM13 | WGM12, 0, 1002UL, 2003UL, TestName = "Icf1SetAtTopInMode12")]
	[TestCase (WGM13 | WGM12, WGM11, 1002UL, 2003UL, TestName = "Icf1SetAtTopInMode14")]
	[TestCase (WGM13, 0, 1002UL, 3002UL, TestName = "Icf1SetAtTopInMode8")]
	[TestCase (WGM13, WGM11, 1002UL, 3002UL, TestName = "Icf1SetAtTopInMode10")]
	public void Icf1SetWhenCounterReachesIcrTop (int wgmB, int wgmA, ulong firstTop, ulong nextTop)
	{
		// ICR1 = 1000 and the count starts on the cycle after the TCCR1B write
		WriteIcr1 (1000);
		Cpu.WriteData (TCCR1A, (byte)wgmA);
		Cpu.WriteData (TCCR1B, (byte)(wgmB | CS10));
		RunTo (firstTop - 1);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.Zero);
		RunTo (firstTop);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1));

		Cpu.WriteData (TIFR1, ICF1);
		RunTo (nextTop - 1);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.Zero);
		RunTo (nextTop);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1));
	}

	[Test (Description = "With ICNC1 set, the capture comes four system clocks later than without")]
	public void NoiseCancellerDelaysCaptureByFourClocks ()
	{
		Cpu.WriteData (TCCR1B, ICNC1 | ICES1 | CS10);
		RunTo (100);
		var tcnt = ReadTcnt1 ();
		_portB.SetPinValue (0, true);
		// Three cycles of the T1 sampling and edge detector, "which increases the delay by four system clock cycles"
		RunTo (106);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.Zero);
		RunTo (107);
		Assert.Multiple (() =>
		{
			Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1));
			Assert.That (Icr1, Is.EqualTo (tcnt + 7));
		});
	}

	[TestCase (true, TestName = "NoiseCancellerFiltersShortPulseOnRisingEdge")]
	[TestCase (false, TestName = "NoiseCancellerFiltersShortPulseOnFallingEdge")]
	public void NoiseCancellerFiltersShortPulse (bool risingEdge)
	{
		Cpu.WriteData (TCCR1B, (byte)(ICNC1 | (risingEdge ? ICES1 : 0) | CS10));
		_portB.SetPinValue (0, false);
		RunTo (100);
		_portB.SetPinValue (0, true);
		RunTo (103);
		_portB.SetPinValue (0, false);
		RunTo (200);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.Zero);

		// A pulse of four clocks gets through
		var tcnt = ReadTcnt1 ();
		_portB.SetPinValue (0, true);
		RunTo (204);
		_portB.SetPinValue (0, false);
		RunTo (300);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1));
		// Three cycles of sampling and edge detector, four of the noise canceller
		Assert.That (Icr1, Is.EqualTo (tcnt + (risingEdge ? 7 : 11)));
	}

	[Test (Description = "A TCNT0 write blocks the fast PWM compare match of the next timer clock")]
	public void TcntWriteBlocksFastPwmMatchOnNextClock ()
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (OCR0A, 0x40);
		Cpu.WriteData (TCCR0A, COM0A1 | WGM01 | WGM00);
		Cpu.WriteData (TCCR0B, CS00);
		RunTo (300); // Past BOTTOM, TCNT0 below OCR0A: OC0A high
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.High));

		Cpu.WriteData (TCNT0, 0x40);
		RunTo (310);
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.High), "match on the written value is blocked");

		// The next period matches as usual
		RunTo (310 + 256);
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.Low));
	}

	[Test (Description = "A TCNT0 write one below OCR0A does not block the match that follows")]
	public void TcntWriteBelowCompareDoesNotBlockMatch ()
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (OCR0A, 0x40);
		Cpu.WriteData (TCCR0A, COM0A1 | WGM01 | WGM00);
		Cpu.WriteData (TCCR0B, CS00);
		RunTo (300);
		Cpu.WriteData (TCNT0, 0x3f);
		RunTo (310);
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.Low));
	}

	[Test (Description = "A TCNT0 write equal to OCR0A sets no OCF0A, even with the timer stopped")]
	public void TcntWriteEqualToCompareSetsNoFlag ()
	{
		Cpu.WriteData (OCR0A, 0x40);
		Cpu.WriteData (TCNT0, 0x40);
		RunTo (10);
		Cpu.WriteData (TCCR0B, CS00);
		RunTo (20);
		Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0A, Is.Zero);
	}

	[Test (Description = "OnTimerEvent reports every match and overflow at its cycle, with the flags left set and the interrupts off")]
	public void TimerEventsAtExactCycle ()
	{
		var raised = new List<(TimerEvent Flag, ulong Cycle)> ();
		_timer0.OnTimerEvent = flag => raised.Add ((flag, Cpu.Cycles));
		Cpu.WriteData (OCR0A, 100);
		Cpu.WriteData (TCCR0B, CS01 | CS00); // Prescaler 64, interrupts disabled
		RunTo (2 * 256 * 64 + 2);

		// A match acts on the clock that leaves OCR0x: OCR0B = 0 on the first count and after each wrap
		Assert.That (raised, Is.EqualTo (new[] {
			(TimerEvent.CompareB, 1UL * 64),
			(TimerEvent.CompareA, 101UL * 64),
			(TimerEvent.Overflow, 256UL * 64),
			(TimerEvent.CompareB, 257UL * 64),
			(TimerEvent.CompareA, 357UL * 64),
			(TimerEvent.Overflow, 512UL * 64),
		}));
	}

	[Test (Description = "OnTimerEvent reports input capture")]
	public void TimerEventOnCapture ()
	{
		var raised = new List<TimerEvent> ();
		_timer1.OnTimerEvent = raised.Add;
		Cpu.WriteData (TCCR1B, ICES1 | CS10);
		_portB.SetPinValue (0, true);
		RunTo (Cpu.Cycles + 3); // The edge reaches the capture three cycles later, as on T1; the count matches OCR1A meanwhile
		Assert.That (raised.Count (e => e == TimerEvent.Capture), Is.EqualTo (1));
	}

	[Test (Description = "The first prescaled count comes on the next tick of the shared prescaler, not N cycles after TCCRnB is written")]
	public void PrescaledCountFollowsSharedPrescaler ()
	{
		RunTo (100);
		Cpu.WriteData (TCCR0B, CS01 | CS00); // clk/64, prescaler ticks at 64, 128, ...
		Cpu.WriteData (TCCR1B, CS11);        // clk/8, same prescaler: ticks at 104, 112, ...
		RunTo (127);
		Assert.Multiple (() =>
		{
			Assert.That (Cpu.ReadData (TCNT0), Is.Zero);
			Assert.That (ReadTcnt1 (), Is.EqualTo (3)); // 104, 112, 120
		});
		RunTo (128);
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (1));
	}

	[Test (Description = "PSRSYNC restarts the prescaler of Timer0 and Timer1 and reads back 0")]
	public void PsrsyncResetsSynchronousPrescaler ()
	{
		Cpu.WriteData (TCCR0B, CS01 | CS00);
		RunTo (100); // One count, at 64
		Cpu.WriteData (GTCCR, PSRSYNC);
		Assert.That (Cpu.ReadData (GTCCR), Is.Zero);
		RunTo (163);
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (1));
		RunTo (164);
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (2));
	}

	[Test (Description = "PSRASY restarts the Timer2 prescaler only")]
	public void PsrasyResetsTimer2PrescalerOnly ()
	{
		Cpu.WriteData (TCCR0B, CS01 | CS00); // clk/64
		Cpu.WriteData (TCCR2B, CS22);        // clk/64 on Timer2
		RunTo (100);
		Cpu.WriteData (GTCCR, PSRASY);
		RunTo (128);
		Assert.Multiple (() =>
		{
			Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (2));
			Assert.That (Cpu.ReadData (TCNT2), Is.EqualTo (1));
		});
		RunTo (164);
		Assert.That (Cpu.ReadData (TCNT2), Is.EqualTo (2));
	}

	[Test (Description = "TSM keeps the prescaler reset: the timers stay halted until TSM is cleared, then start together")]
	public void TsmHaltsTimersUntilCleared ()
	{
		Cpu.WriteData (GTCCR, TSM | PSRSYNC);
		Cpu.WriteData (TCCR0B, CS00);
		Cpu.WriteData (TCCR1B, CS10);
		RunTo (100);
		Assert.Multiple (() =>
		{
			Assert.That (Cpu.ReadData (GTCCR), Is.EqualTo (TSM | PSRSYNC));
			Assert.That (Cpu.ReadData (TCNT0), Is.Zero);
			Assert.That (ReadTcnt1 (), Is.Zero);
		});

		Cpu.WriteData (GTCCR, 0);
		Assert.That (Cpu.ReadData (GTCCR), Is.Zero);
		RunTo (150);
		Assert.Multiple (() =>
		{
			Assert.That (Cpu.ReadData (TCNT0), Is.GreaterThan (0));
			Assert.That (ReadTcnt1 (), Is.EqualTo (Cpu.ReadData (TCNT0)));
		});
	}

	[Test (Description = "16.11.3 TCCR1C: \"The FOC1A/FOC1B bits are always read as zero.\"")]
	public void Foc1BitsReadAsZero ()
	{
		Cpu.WriteData (TCCR1C, FOC1A | FOC1B);
		Assert.That (Cpu.ReadData (TCCR1C), Is.Zero);
	}
}
