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
	const int OCR1AL = 0x88;
	const int OCR1AH = 0x89;
	const int DDRB = 0x24;
	const int DDRD = 0x2a;
	const int OCR1BL = 0x8a;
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
	const int COM0A0 = 1 << 6;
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

	private ushort Read16 (int low)
	{
		var l = Cpu.ReadData ((ushort)low);
		return (ushort)((Cpu.ReadData ((ushort)(low + 1)) << 8) | l);
	}

	private ushort ReadTcnt1 ()
	{
		var low = Cpu.ReadData (TCNT1);
		return (ushort)((Cpu.ReadData (TCNT1H) << 8) | low);
	}

	[Test (Description = "16.6: \"The ICR1 Register can only be written when using a Waveform Generation mode that " +
	                     "utilizes the ICR1 Register for defining the counter's TOP value\": written in mode 1, as the Arduino " +
	                     "core leaves Timer1, it keeps the last capture; written in mode 14 it keeps its whole high byte")]
	public void Icr1WrittenOnlyWhenIcrIsTop ()
	{
		Cpu.WriteData (TCCR1A, WGM10); // Mode 1, an 8-bit fixed TOP
		WriteIcr1 (39999);
		Assert.That (Icr1, Is.Zero);

		Cpu.WriteData (TCCR1A, WGM11);
		Cpu.WriteData (TCCR1B, WGM13 | WGM12 | CS10); // Mode 14, TOP = ICR1
		Assert.That (_timer1.TOP, Is.Zero, "the refused write did not wait for the mode");
		WriteIcr1 (39999);
		Assert.Multiple (() => {
			Assert.That (Icr1, Is.EqualTo (39999), "not masked by a fixed TOP");
			Assert.That (_timer1.TOP, Is.EqualTo (39999));
		});
	}

	[Test (Description = "A capture in normal mode still loads ICR1, which reads it through TEMP")]
	public void Icr1ReadsTheLastCaptureInNormalMode ()
	{
		Cpu.WriteData (TCCR1B, CS10);
		RunTo (100);
		_timer1.TriggerCapture ();
		var captured = Icr1;
		WriteIcr1 (0x1234);
		Assert.That (Read16 (ICR1), Is.EqualTo (captured));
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
		// ICR1 can only be written in the mode that makes it TOP
		Cpu.WriteData (TCCR1A, (byte)wgmA);
		Cpu.WriteData (TCCR1B, (byte)wgmB);
		WriteIcr1 (39999);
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
		Cpu.WriteData (TCCR1A, (byte)wgmA);
		Cpu.WriteData (TCCR1B, (byte)wgmB);
		WriteIcr1 (1000);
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

	[Test (Description = "16.7: \"OCR1x is not read via the high byte temporary register (TEMP) ... When the high byte I/O " +
	                     "location is written by the CPU, the TEMP Register will be updated by the value written. Then when the " +
	                     "low byte (OCR1xL) is written ... the high byte will be copied\": a write of OCR1AH alone leaves OCR1A")]
	public void Ocr1ahWriteAloneLeavesOcr1a ()
	{
		Cpu.WriteData (OCR1AH, 0x12);
		Assert.That (Read16 (OCR1AL), Is.Zero);
	}

	[Test (Description = "16.6: \"When the low byte is read the high byte is copied into the high byte temporary register " +
	                     "(TEMP). When the CPU reads the ICR1H I/O location it will access the TEMP Register.\"")]
	public void Icr1hReadsTheHighByteLatchedByTheIcr1lRead ()
	{
		Cpu.WriteData (TCNT1H, 0x12);
		Cpu.WriteData (TCNT1, 0x00);
		Cpu.WriteData (TCCR1B, CS10);
		PassCycles (10);

		var low = Cpu.ReadData (ICR1); // ICR1 = 0x0000: TEMP = 0x00
		_timer1.TriggerCapture ();     // ICR1 = 0x12xx after the low byte was read
		var high = Cpu.ReadData (ICR1H);

		Assert.That ((high << 8) | low, Is.Zero);
	}

	[Test (Description = "16.6: an ICR1H write only reaches TEMP; the next ICR1L read copies the high byte of ICR1 into TEMP")]
	public void Icr1hWriteAloneDoesNotShowInIcr1 ()
	{
		Cpu.WriteData (ICR1H, 0x12);
		Assert.That (Read16 (ICR1), Is.Zero);
	}

	[Test (Description = "16.3: \"The same temporary register is shared between all 16-bit registers within each 16-bit " +
	                     "timer ... When the low byte of a 16-bit register is read by the CPU, the high byte of the 16-bit " +
	                     "register is copied into the temporary register\": a TCNT1L read between the two bytes of a write " +
	                     "replaces the high byte written")]
	public void TcntLowReadReplacesTheHighByteOfAWriteInProgress ()
	{
		Cpu.WriteData (TCNT1H, 0x12); // TEMP = 0x12
		Cpu.ReadData (TCNT1);         // TCNT1 = 0x0000: TEMP = 0x00, as an interrupt handler reading TCNT1 does
		Cpu.WriteData (TCNT1, 0x34);  // TCNT1 = TEMP:0x34

		Assert.That (Read16 (TCNT1), Is.EqualTo (0x0034));
	}

	[Test (Description = "In the PWM modes the buffered OCR1A takes the value written: a TCNT1L read that reloads TEMP " +
	                     "before the update at BOTTOM does not reach it")]
	public void BufferedOcr1aTakesTheWrittenValueNotTemp ()
	{
		Cpu.WriteData (OCR1AH, 0x03);
		Cpu.WriteData (OCR1AL, 0xff);
		Cpu.WriteData (TCCR1A, WGM11 | WGM10);
		Cpu.WriteData (TCCR1B, WGM13 | WGM12 | CS10); // mode 15, TOP = OCR1A, updated at BOTTOM
		RunTo (100);
		Cpu.WriteData (OCR1AH, 0x02);
		Cpu.WriteData (OCR1AL, 0x00);                  // buffer 0x0200
		Cpu.ReadData (TCNT1);                         // TEMP = 0x00
		Assert.That (_timer1.TOP, Is.EqualTo (0x3ff), "TOP waits for BOTTOM");
		RunTo (0x400 + 10);
		Assert.Multiple (() => {
			Assert.That (_timer1.TOP, Is.EqualTo (0x200));
			Assert.That (Read16 (OCR1AL), Is.EqualTo (0x200), "OCR1A reads the buffer, not TEMP");
		});
	}

	[Test (Description = "\"Note that when using fixed TOP values the unused bits are masked to zero when any of the OCR1x " +
	                     "Registers are written\": the mask applies to the register, TEMP keeps the byte written")]
	public void FixedTopMasksOcr1aButNotTemp ()
	{
		Cpu.WriteData (TCCR1A, WGM10);                  // mode 1, phase correct 8-bit
		Cpu.WriteData (OCR1AH, 0xff);
		Cpu.WriteData (OCR1AL, 0x80);
		Cpu.WriteData (TCNT1, 0x01);                    // TEMP still holds 0xff
		Assert.Multiple (() => {
			Assert.That (Read16 (OCR1AL), Is.EqualTo (0x0080));
			Assert.That (Read16 (TCNT1), Is.EqualTo (0xff01));
		});
	}

	[Test (Description = "15.6: \"If a system reset occur, the OC0x Register is reset to 0\", and with COM0A set the pin " +
	                     "shows the OC0A register (Figure 15-4), not PORTD6")]
	public void Oc0aRegisterStartsAtZero ()
	{
		Cpu.WriteData (PORTD, 1 << 6);
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (TCCR0A, COM0A1 | COM0A0); // normal mode, set on compare match; no match yet
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.Low));
	}

	[Test (Description = "15.5.3: \"The OC0x Registers keep their values even when changing between Waveform Generation " +
	                     "modes\"; 15.6.1: COM0x1:0 = 0 means \"no action on the OC0x Register\": OC0A set by FOC0A is still " +
	                     "set when COM0A is enabled again")]
	public void Oc0aRegisterKeepsItsValueWhileDisconnected ()
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (TCCR0A, COM0A1 | COM0A0);
		Cpu.WriteData (TCCR0B, FOC0A); // OC0A = 1
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.High));

		Cpu.WriteData (TCCR0A, 0);      // the pin goes back to PORTD6 = 0
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.Low));

		Cpu.WriteData (TCCR0A, COM0A1); // clear on compare match, no match yet: the pin shows OC0A = 1
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.High));
	}

	[Test (Description = "15.6.1: COM0x1:0 = 0 \"tells the Waveform Generator that no action on the OC0x Register is to be " +
	                     "performed on the next compare match\", and FOC0A acts by \"the value present in the COM0A1:0 bits\": " +
	                     "neither a match nor a force with COM0A = 0 moves OC0A")]
	public void Com0LeavesTheOc0aRegisterAlone ()
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (OCR0A, 5);
		Cpu.WriteData (TCCR0B, FOC0A | CS00);  // a force, then matches, with COM0A = 0
		RunTo (300);
		Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0A, Is.EqualTo (OCF0A), "the match came");
		Cpu.WriteData (PORTD, 1 << 6);
		Cpu.WriteData (TCCR0B, 0);
		Cpu.WriteData (TCCR0A, COM0A1);        // the pin shows OC0A, still 0
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.Low));
	}

	[Test (Description = "With COM0A set and DDRD6 an input, matches still move OC0A: \"The design of the Output Compare " +
	                     "pin logic allows initialization of the OC0x state before the output is enabled\"")]
	public void Oc0aRegisterMovesWhileThePinIsAnInput ()
	{
		Cpu.WriteData (TCCR0A, COM0A1 | COM0A0);
		Cpu.WriteData (TCCR0B, FOC0A);          // OC0A = 1, the pin an input
		Cpu.WriteData (DDRD, 1 << 6);
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.High));
	}

	[Test (Description = "15.9.2: \"If external pin modes are used for the Timer/Counter0, transitions on the T0 pin will clock " +
	                     "the counter even if the pin is configured as an output. This feature allows software control of the counting.\"")]
	public void T0TransitionsCountWithThePinAnOutput ()
	{
		Cpu.WriteData (DDRD, 1 << 4);
		Cpu.WriteData (TCCR0B, 7); // rising edge on T0
		RunTo (Cpu.Cycles + 2);
		for (var i = 0; i < 5; i++) {
			Cpu.WriteData (PORTD, 1 << 4);
			RunTo (Cpu.Cycles + 4);
			Cpu.WriteData (PORTD, 0);
			RunTo (Cpu.Cycles + 4);
		}
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (5));
	}

	[Test (Description = "15.7.3: \"If the OCR0A is set equal to BOTTOM, the output will be a narrow spike for each MAX+1 timer " +
	                     "clock cycle. Setting the OCR0A equal to MAX will result in a constantly high or low output\"")]
	public void FastPwmExtremeValues ()
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (TCCR0A, COM0A1 | WGM01 | WGM00);
		Cpu.WriteData (TCCR0B, CS00);
		RunTo (300);
		var high = 0;
		for (var i = 0; i < 512; i++) {
			RunTo (Cpu.Cycles + 1);
			if (_portD.GetPinState (6) == PinState.High) high++;
		}
		Assert.That (high, Is.EqualTo (2), "OCR0A = 0: one clock in 256");

		Cpu.WriteData (OCR0A, 0xff);
		RunTo (Cpu.Cycles + 300);
		var low = 0;
		for (var i = 0; i < 512; i++) {
			RunTo (Cpu.Cycles + 1);
			if (_portD.GetPinState (6) == PinState.Low) low++;
		}
		Assert.That (low, Is.Zero, "OCR0A = MAX: constantly high");
	}

	[TestCase (0x00ff, PinState.High, TestName = "PhaseCorrectOcr1aAtTopIsContinuouslyHigh")]
	[TestCase (0x0000, PinState.Low, TestName = "PhaseCorrectOcr1aAtBottomIsContinuouslyLow")]
	[Description ("16.9.4: \"If the OCR1x is set equal to BOTTOM the output will be continuously low and if set equal to TOP " +
	              "the output will be continuously high for non-inverted PWM mode\"")]
	public void PhaseCorrectExtremeValues (int ocr, PinState level)
	{
		Cpu.WriteData (DDRB, 1 << 1);                // OC1A
		Cpu.WriteData (OCR1AH, (byte)(ocr >> 8));
		Cpu.WriteData (OCR1AL, (byte)ocr);
		Cpu.WriteData (TCCR1A, (1 << 7) | WGM10);    // COM1A1, mode 1 (8-bit, TOP 0xFF)
		Cpu.WriteData (TCCR1B, CS10);
		RunTo (1100);                                // past the first TOP, where the buffered OCR1A is loaded
		var other = 0;
		for (var i = 0; i < 1100; i++) {
			RunTo (Cpu.Cycles + 1);
			if (_portB.GetPinState (1) != level) other++;
		}
		Assert.That (other, Is.Zero);
	}

	[Test (Description = "15.9.2: \"A FOC0A strobe will not generate any interrupt, nor will it clear the timer in CTC mode " +
	                     "using OCR0A as TOP.\"")]
	public void Foc0aInCtcNeitherClearsNorFlags ()
	{
		Cpu.WriteData (OCR0A, 200);
		Cpu.WriteData (TCCR0A, WGM01);
		Cpu.WriteData (TCCR0B, CS00);
		RunTo (50);
		var before = Cpu.ReadData (TCNT0);
		Cpu.WriteData (TCCR0B, FOC0A | CS00);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (TCNT0), Is.GreaterThanOrEqualTo (before));
			Assert.That (Cpu.Mmio.Data[TIFR0] & OCF0A, Is.Zero);
		});
	}

	[Test (Description = "16.9.3: toggling OC1A on compare match in fast PWM \"applies only if OCR1A is used to define the TOP " +
	                     "value (WGM13:0 = 15)\" and gives a 50% duty cycle")]
	public void FastPwmMode15ToggleGivesHalfDuty ()
	{
		Cpu.WriteData (DDRB, 1 << 1);
		Cpu.WriteData (OCR1AH, 0);
		Cpu.WriteData (OCR1AL, 99);
		Cpu.WriteData (TCCR1A, (1 << 6) | WGM11 | WGM10); // COM1A0
		Cpu.WriteData (TCCR1B, WGM13 | WGM12 | CS10);
		RunTo (500);
		var high = 0;
		for (var i = 0; i < 2000; i++) {
			RunTo (Cpu.Cycles + 1);
			if (_portB.GetPinState (1) == PinState.High) high++;
		}
		Assert.That (high, Is.EqualTo (1000));
	}

	[Test (Description = "Table 16-2: COM1B1:0 = 1 in fast PWM mode 14 or 15 leaves \"OC1B disconnected (normal port operation)\"")]
	public void FastPwmCom1b0LeavesOc1bToThePort ()
	{
		Cpu.WriteData (DDRB, 1 << 2);                 // OC1B
		Cpu.WriteData (0x25, 1 << 2);                 // PORTB2
		Cpu.WriteData (OCR1AH, 0);
		Cpu.WriteData (OCR1AL, 99);
		Cpu.WriteData (OCR1BL, 10);
		Cpu.WriteData (TCCR1A, (1 << 4) | WGM11 | WGM10); // COM1B0
		Cpu.WriteData (TCCR1B, WGM13 | WGM12 | CS10);
		var low = 0;
		for (var i = 0; i < 500; i++) {
			RunTo (Cpu.Cycles + 1);
			if (_portB.GetPinState (2) != PinState.High) low++;
		}
		Assert.That (low, Is.Zero);
	}

	[Test (Description = "ATmega2560 18.4.1: \"Timer/Counter0, Timer/Counter1, Timer/Counter3, Timer/Counter4 and " +
	                     "Timer/Counter5 share the same prescaler and a reset of this prescaler will affect all timers\"")]
	public void PsrsyncResetsThePrescalerOfTimer5OnTheMega ()
	{
		var cpu = new AVR8Sharp.Core.Cpu (new ushort[0x400], 8192);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer0Config);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer5Config);
		void Run (ulong cycle) { while (cpu.Cycles < cycle) { cpu.Cycles++; cpu.Tick (); } }
		byte Tcnt5 () { var l = cpu.ReadData (0x124); cpu.ReadData (0x125); return l; }

		cpu.WriteData (0x121, CS11 | CS10); // TCCR5B: clk/64, counts at 64, 128, ...
		Run (100);
		cpu.WriteData (GTCCR, PSRSYNC);
		Run (163);
		Assert.That (Tcnt5 (), Is.EqualTo (1), "no count at 128");
		Run (164);
		Assert.That (Tcnt5 (), Is.EqualTo (2));
	}

	// TOP = 0 from the reset state in every mode with a variable TOP but CTC: OCR1A (buffered) or ICR1 (not buffered)
	[TestCase (WGM10, WGM13, false, TestName = "TopZeroMode9PfcOcr1a")]
	[TestCase (0, WGM13, true, TestName = "TopZeroMode8PfcIcr1")]
	[TestCase (WGM11 | WGM10, WGM13, false, TestName = "TopZeroMode11PcOcr1a")]
	[TestCase (WGM11, WGM13, true, TestName = "TopZeroMode10PcIcr1")]
	[TestCase (WGM11 | WGM10, WGM13 | WGM12, false, TestName = "TopZeroMode15FastPwmOcr1a")]
	[TestCase (WGM11, WGM13 | WGM12, true, TestName = "TopZeroMode14FastPwmIcr1")]
	[Description ("With TOP = 0 the counter stays at BOTTOM, which is TOP too: each timer clock sets TOV1 and the flag of " +
	              "TOP (OCF1A, or ICF1 with ICR1 as TOP), and a buffered OCR1A is loaded at once (\"TOV1 is set at the same " +
	              "timer clock cycle as the OCR1x Registers are updated with the double buffer value (at BOTTOM)\"), so the " +
	              "counter then runs up to the TOP written")]
	public void TopZeroHoldsAtBottomAndTakesTheTopWritten (int wgmA, int wgmB, bool icrTop)
	{
		Cpu.WriteData (TCCR1A, (byte)wgmA);
		Cpu.WriteData (TCCR1B, (byte)(wgmB | CS10));
		RunTo (Cpu.Cycles + 5);
		Assert.Multiple (() => {
			Assert.That (ReadTcnt1 (), Is.Zero, "held at BOTTOM");
			Assert.That (Cpu.Mmio.Data[TIFR1] & 1, Is.EqualTo (1), "TOV1");
			Assert.That (Cpu.Mmio.Data[TIFR1] & 2, Is.EqualTo (2), "OCF1A, OCR1A = 0");
			Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (icrTop ? ICF1 : 0), "ICF1");
		});

		Cpu.WriteData (TIFR1, 0xff);
		if (icrTop) WriteIcr1 (10);
		else { Cpu.WriteData (OCR1AH, 0); Cpu.WriteData (OCR1AL, 10); }
		var max = 0;
		for (var i = 0; i < 100; i++) {
			RunTo (Cpu.Cycles + 1);
			max = Math.Max (max, ReadTcnt1 ());
		}
		Assert.That (max, Is.EqualTo (10));
	}

	[TestCase (WGM00, TestName = "TopZeroMode5PcOcr0a")]
	[TestCase (WGM01 | WGM00, TestName = "TopZeroMode7FastPwmOcr0a")]
	[Description ("Timer/Counter0 with OCR0A as TOP at 0: held at BOTTOM with TOV0 and OCF0A on each clock, then running " +
	              "up to the buffered OCR0A written")]
	public void TopZeroOnTimer0 (int wgmA)
	{
		Cpu.WriteData (TCCR0A, (byte)wgmA);
		Cpu.WriteData (TCCR0B, (1 << 3) | CS00);   // WGM02
		RunTo (Cpu.Cycles + 5);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (TCNT0), Is.Zero, "held at BOTTOM");
			Assert.That (Cpu.Mmio.Data[TIFR0] & 3, Is.EqualTo (3), "TOV0 and OCF0A");
		});
		Cpu.WriteData (TIFR0, 0xff);
		Cpu.WriteData (OCR0A, 10);
		var max = 0;
		for (var i = 0; i < 100; i++) {
			RunTo (Cpu.Cycles + 1);
			max = Math.Max (max, Cpu.ReadData (TCNT0));
		}
		Assert.That (max, Is.EqualTo (10));
	}

	[Test (Description = "15.7.4: \"When the counter reaches TOP, it changes the count direction\"; 15.5.3: \"do not write the " +
	                     "TCNT0 value equal to BOTTOM when the counter is downcounting\", which assumes a write leaves the counter " +
	                     "counting down. A TCNT0 write while counting down does not turn the counter round")]
	public void PhaseCorrectTcnt0WriteKeepsCountingDown ()
	{
		Cpu.WriteData (TCCR0A, WGM00); // mode 1: phase correct, TOP = 0xFF
		Cpu.WriteData (TCCR0B, CS00);
		while (Cpu.ReadData (TCNT0) != 0xff) RunTo (Cpu.Cycles + 1);
		RunTo (Cpu.Cycles + 2);
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (0xfd), "counting down from TOP");
		Cpu.WriteData (TCNT0, 100);
		RunTo (Cpu.Cycles + 2);        // the write lands at the end of its cycle; the next timer clock counts from 100
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (99), "still counting down");
	}

	[Test (Description = "16.9.4 and 16.7.3: as for Timer/Counter0, a TCNT1 write while counting down leaves the direction")]
	public void PhaseCorrectTcnt1WriteKeepsCountingDown ()
	{
		Cpu.WriteData (TCCR1A, WGM10); // mode 1: phase correct 8-bit, TOP = 0x00FF
		Cpu.WriteData (TCCR1B, CS10);
		while (ReadTcnt1 () != 0xff) RunTo (Cpu.Cycles + 1);
		RunTo (Cpu.Cycles + 2);
		Assert.That (ReadTcnt1 (), Is.EqualTo (0xfd), "counting down from TOP");
		Cpu.WriteData (TCNT1H, 0);
		Cpu.WriteData (TCNT1, 100);
		RunTo (Cpu.Cycles + 2);
		Assert.That (ReadTcnt1 (), Is.EqualTo (99), "still counting down");
	}

	[Test (Description = "A TCNT0 write of BOTTOM while counting down turns the counter up, as an ATmega328P does in mode 9 " +
	                     "(TCNT1 = 0 written, then read 1, 3, 5, 3)")]
	public void PhaseCorrectTcntWriteOfBottomCountsUp ()
	{
		Cpu.WriteData (TCCR0A, WGM00);
		Cpu.WriteData (TCCR0B, CS00);
		while (Cpu.ReadData (TCNT0) != 0xff) RunTo (Cpu.Cycles + 1);
		RunTo (Cpu.Cycles + 2);
		Cpu.WriteData (TCNT0, 0);
		RunTo (Cpu.Cycles + 3);
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (2));
	}

	[Test (Description = "A TCNT0 write of the fixed TOP while counting up turns the counter down, as when it arrives at TOP " +
	                     "by counting: no compare match makes a fixed TOP, so the write blocks nothing there")]
	public void PhaseCorrectTcntWriteOfFixedTopCountsDown ()
	{
		Cpu.WriteData (TCCR0A, WGM00);
		Cpu.WriteData (TCCR0B, CS00);
		RunTo (Cpu.Cycles + 20);
		Cpu.WriteData (TCNT0, 0xff);
		RunTo (Cpu.Cycles + 3);
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (0xfd));
	}

	[Test (Description = "16.7.3: \"Do not write the TCNT1 equal to TOP in PWM modes with variable TOP values. The compare match " +
	                     "for the TOP will be ignored and the counter will continue to 0xFFFF.\" In phase correct mode 11 the " +
	                     "written TOP is passed going up")]
	public void PhaseCorrectTcntWriteOfVariableTopRunsOn ()
	{
		Cpu.WriteData (TCCR1B, WGM12);                  // CTC first, where OCR1A is written directly
		Cpu.WriteData (OCR1AH, 0);
		Cpu.WriteData (OCR1AL, 100);
		Cpu.WriteData (TCCR1A, WGM11 | WGM10);
		Cpu.WriteData (TCCR1B, WGM13 | CS10);           // mode 11, TOP = OCR1A = 100
		RunTo (Cpu.Cycles + 20);
		Cpu.WriteData (TCNT1H, 0);
		Cpu.WriteData (TCNT1, 100);
		RunTo (Cpu.Cycles + 3);
		Assert.That (ReadTcnt1 (), Is.EqualTo (102));
	}

	[TestCase (0, TestName = "Com1a01LeavesOc1aDisconnectedInMode8")]
	[TestCase (WGM11, TestName = "Com1a01LeavesOc1aDisconnectedInMode10")]
	[Description ("ATmega328P Table 16-3, COM1A1:0 = 01: \"WGM13:0 = 9 or 11: Toggle OC1A on Compare Match, OC1B " +
	              "disconnected (normal port operation). For all other WGM1 settings, normal port operation, OC1A/OC1B " +
	              "disconnected.\" In modes 8 and 10 PB1 follows PORTB1")]
	public void Com1a01LeavesOc1aDisconnectedWithIcrTop (int wgmA)
	{
		Cpu.WriteData (DDRB, 1 << 1);
		Cpu.WriteData (0x25, 1 << 1);                  // PORTB1
		Cpu.WriteData (TCCR1A, (byte)((1 << 6) | wgmA)); // COM1A0
		Cpu.WriteData (TCCR1B, WGM13);
		WriteIcr1 (20);
		Cpu.WriteData (OCR1AH, 0);
		Cpu.WriteData (OCR1AL, 5);
		Cpu.WriteData (TCCR1B, WGM13 | CS10);
		for (var i = 0; i < 100; i++) {
			RunTo (Cpu.Cycles + 1);
			Assert.That (_portB.GetPinState (1), Is.EqualTo (PinState.High));
		}
	}
}
