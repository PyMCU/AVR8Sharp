using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Statements of the ATmega328P timer chapters (DS40002061B: 15 Timer/Counter0, 16 Timer/Counter1, 17 the prescalers,
/// 18 Timer/Counter2) that no other test pinned: the tables of the register descriptions, the frequency equations, the
/// timing diagrams with the prescaler, the vectors and the pins.
/// </summary>
[TestFixture]
public class TimerMega328Datasheet : AvrTestBase
{
	const int TIFR0 = 0x35;
	const int TIFR1 = 0x36;
	const int TIFR2 = 0x37;
	const int GTCCR = 0x43;
	const int TCCR0A = 0x44;
	const int TCCR0B = 0x45;
	const int TCNT0 = 0x46;
	const int OCR0A = 0x47;
	const int OCR0B = 0x48;
	const int TIMSK0 = 0x6e;
	const int TIMSK1 = 0x6f;
	const int TIMSK2 = 0x70;
	const int TCCR1A = 0x80;
	const int TCCR1B = 0x81;
	const int TCCR1C = 0x82;
	const int TCNT1 = 0x84;
	const int TCNT1H = 0x85;
	const int ICR1 = 0x86;
	const int ICR1H = 0x87;
	const int OCR1AL = 0x88;
	const int OCR1AH = 0x89;
	const int OCR1BL = 0x8a;
	const int OCR1BH = 0x8b;
	const int TCCR2A = 0xb0;
	const int TCCR2B = 0xb1;
	const int TCNT2 = 0xb2;
	const int OCR2A = 0xb3;
	const int OCR2B = 0xb4;
	const int ASSR = 0xb6;
	const int DDRB = 0x24;
	const int PORTB = 0x25;
	const int DDRD = 0x2a;
	const int PORTD = 0x2b;

	const int TOV = 1;
	const int OCFA = 2;
	const int OCFB = 4;
	const int ICF1 = 1 << 5;
	const int COMA1 = 1 << 7;
	const int COMA0 = 1 << 6;
	const int COMB1 = 1 << 5;
	const int COMB0 = 1 << 4;
	const int FOCA = 1 << 7;
	const int FOCB = 1 << 6;
	const int WGM02 = 1 << 3;
	const int WGM12 = 1 << 3;
	const int WGM13 = 1 << 4;
	const int CS1 = 1;
	const int CS8 = 2;
	const int ICES1 = 1 << 6;
	const int AS2 = 1 << 5;
	const int EXCLK = 1 << 6;

	private GpioPort _portB;
	private GpioPort _portD;
	private TimerPeripheral _timer0;
	private TimerPeripheral _timer1;
	private TimerPeripheral _timer2;

	protected override void SetupPeripherals ()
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

	private void Step () => RunTo (Cpu.Cycles + 1);

	private int Tcnt1 ()
	{
		var low = Cpu.ReadData (TCNT1);
		return (Cpu.ReadData (TCNT1H) << 8) | low;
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
		if (ocra >= 0) Write16 (OCR1AL, ocra); // in mode 0, where OCR1A is not buffered
		if (icr >= 0) {
			Cpu.WriteData (TCCR1A, (byte)(com | 2));
			Cpu.WriteData (TCCR1B, WGM13 | WGM12);
			Write16 (ICR1, icr);
		}
		Cpu.WriteData (TCCR1A, (byte)(com | mode & 3));
		Cpu.WriteData (TCCR1B, (byte)((mode & 0xc) << 1 | cs));
	}

	// Cycles between successive rising edges of a pin over the given number of cycles
	private List<int> RisingEdgeGaps (GpioPort port, byte pin, int cycles)
	{
		var gaps = new List<int> ();
		var level = port.GetPinState (pin) == PinState.High;
		ulong last = 0;
		for (var i = 0; i < cycles; i++) {
			Step ();
			var now = port.GetPinState (pin) == PinState.High;
			if (now && !level) {
				if (last != 0) gaps.Add ((int)(Cpu.Cycles - last));
				last = Cpu.Cycles;
			}
			level = now;
		}
		return gaps;
	}

	private static void AssertPeriod (List<int> gaps, int period, int atLeast)
	{
		Assert.That (gaps.Count, Is.GreaterThan (atLeast));
		Assert.That (gaps, Is.All.EqualTo (period));
	}

	// ── 15 Timer/Counter0 ──────────────────────────────────────────────────

	[TestCase (0, 255, TestName = "Timer0Mode0TopIsMax")]
	[TestCase (1, 255, TestName = "Timer0Mode1TopIsMax")]
	[TestCase (2, 100, TestName = "Timer0Mode2TopIsOcr0a")]
	[TestCase (3, 255, TestName = "Timer0Mode3TopIsMax")]
	[TestCase (5, 100, TestName = "Timer0Mode5TopIsOcr0a")]
	[TestCase (7, 100, TestName = "Timer0Mode7TopIsOcr0a")]
	[Description ("Table 15-1: \"The TOP value can be assigned to be the fixed value 0xFF (MAX) or the value stored in the OCR0A " +
	              "Register\", by Table 15-8, TOP column: 0xFF in modes 0, 1 and 3, OCRA in modes 2, 5 and 7")]
	public void Timer0TopFollowsTheModeTable (int mode, int top)
	{
		Cpu.WriteData (OCR0A, 100); // mode 0: not buffered
		Cpu.WriteData (TCCR0A, (byte)(mode & 3));
		Cpu.WriteData (TCCR0B, (byte)((mode & 4) << 1 | CS1));
		var max = 0;
		for (var i = 0; i < 700; i++) { Step (); max = Math.Max (max, Cpu.ReadData (TCNT0)); }
		Assert.That (max, Is.EqualTo (top));
	}

	[TestCase (0, 0, TestName = "Timer0Mode0TovAtMax")]
	[TestCase (1, 1, TestName = "Timer0Mode1TovAtBottom")]
	[TestCase (3, 0, TestName = "Timer0Mode3TovAtMax")]
	[TestCase (5, 1, TestName = "Timer0Mode5TovAtBottom")]
	[TestCase (7, 0, TestName = "Timer0Mode7TovAtTop")]
	[Description ("Table 15-8, TOV Flag Set on: MAX (modes 0, 3), BOTTOM (modes 1, 5), TOP (mode 7). The counter read on the " +
	              "cycle TOV0 rises: 0 after MAX or TOP, 1 as it leaves BOTTOM in the phase correct modes")]
	public void Timer0TovColumn (int mode, int tcntAtTov)
	{
		Cpu.WriteData (OCR0A, 100);
		Cpu.WriteData (TCCR0A, (byte)(mode & 3));
		Cpu.WriteData (TCCR0B, (byte)((mode & 4) << 1 | CS1));
		while ((Cpu.Mmio.Data[TIFR0] & TOV) == 0) Step ();
		Cpu.WriteData (TIFR0, TOV);
		while ((Cpu.Mmio.Data[TIFR0] & TOV) == 0) Step ();
		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (tcntAtTov));
	}

	[Test (Description = "15.5: \"When the double buffering is enabled, the CPU has access to the OCR0x Buffer Register\"; " +
	                     "Table 15-8, fast PWM mode 3: Update of OCRx at BOTTOM. OCR0B written mid-period reads back the new " +
	                     "value while the old one still makes the match of the period")]
	public void FastPwmOcr0bReadsTheBufferAndUpdatesAtBottom ()
	{
		Cpu.WriteData (OCR0B, 200);
		Cpu.WriteData (TCCR0A, 3);
		Cpu.WriteData (TCCR0B, CS1);
		while (Cpu.ReadData (TCNT0) != 50) Step ();
		Cpu.WriteData (OCR0B, 100);
		Cpu.WriteData (TIFR0, 0xff);
		Assert.That (Cpu.ReadData (OCR0B), Is.EqualTo (100), "the buffer");
		while (Cpu.ReadData (TCNT0) != 150) Step ();
		Assert.That (Cpu.Mmio.Data[TIFR0] & OCFB, Is.Zero, "no match at 100 in this period");
		while (Cpu.ReadData (TCNT0) != 202) Step ();
		Assert.That (Cpu.Mmio.Data[TIFR0] & OCFB, Is.EqualTo (OCFB), "the old 200 matched");
		Cpu.WriteData (TIFR0, 0xff);
		while (Cpu.ReadData (TCNT0) != 102) Step ();
		Assert.That (Cpu.Mmio.Data[TIFR0] & OCFB, Is.EqualTo (OCFB), "100 from BOTTOM on");
	}

	[Test (Description = "Table 15-8, phase correct mode 1: Update of OCRx at TOP. OCR0B written on the way up matches only " +
	                     "after TOP, on the way down")]
	public void PhaseCorrectOcr0bUpdatesAtTop ()
	{
		Cpu.WriteData (OCR0B, 200);
		Cpu.WriteData (TCCR0A, 1);
		Cpu.WriteData (TCCR0B, CS1);
		while (Cpu.ReadData (TCNT0) != 50) Step ();
		Cpu.WriteData (OCR0B, 100);
		Cpu.WriteData (TIFR0, 0xff);
		while (Cpu.ReadData (TCNT0) != 150) Step ();
		Assert.That (Cpu.Mmio.Data[TIFR0] & OCFB, Is.Zero, "no match at 100 going up");
		while (Cpu.ReadData (TCNT0) != 255) Step ();
		Cpu.WriteData (TIFR0, 0xff);
		while (Cpu.ReadData (TCNT0) != 150) Step ();
		Assert.That (Cpu.Mmio.Data[TIFR0] & OCFB, Is.Zero, "the new value: no match at 200 going down");
		while (Cpu.ReadData (TCNT0) != 99) Step ();
		Assert.That (Cpu.Mmio.Data[TIFR0] & OCFB, Is.EqualTo (OCFB));
	}

	[TestCase (0)]
	[TestCase (1)]
	[TestCase (2)]
	[TestCase (3)]
	[TestCase (5)]
	[TestCase (7)]
	[Description ("15.6: \"The general I/O port function is overridden by the Output Compare (OC0x) from the Waveform Generator " +
	              "if either of the COM0x1:0 bits are set ... The port override function is independent of the Waveform " +
	              "Generation mode.\" With COM0A1 set, PD6 shows OC0A (0 after reset), not PORTD6 = 1, in every mode")]
	public void OverrideIsIndependentOfTheMode (int mode)
	{
		Cpu.WriteData (PORTD, 1 << 6);
		Cpu.WriteData (DDRD, 1 << 6);
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.High));
		Cpu.WriteData (TCCR0A, (byte)(COMA1 | mode & 3));
		Cpu.WriteData (TCCR0B, (byte)((mode & 4) << 1));
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.Low));
	}

	[Test (Description = "15.7: \"The Compare Output mode bits do not affect the counting sequence, while the Waveform Generation " +
	                     "mode bits do\": the same counts, clock by clock, with and without COM0A and COM0B")]
	public void CompareOutputModeLeavesTheCount ()
	{
		List<int> Run (byte com)
		{
			var cpu = new AVR8Sharp.Core.Cpu (new ushort[0x400], 2048);
			_ = new GpioPort (cpu, GpioPort.PortDConfig);
			_ = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config);
			cpu.WriteData (OCR0A, 60);
			cpu.WriteData (OCR0B, 20);
			cpu.WriteData (TCCR0A, (byte)(com | 1));     // phase correct, TOP = OCR0A
			cpu.WriteData (TCCR0B, WGM02 | CS1);
			var counts = new List<int> ();
			for (var i = 0; i < 400; i++) { cpu.Cycles++; cpu.Tick (); counts.Add (cpu.ReadData (TCNT0)); }
			return counts;
		}
		Assert.That (Run (COMA0 | COMB1 | COMB0), Is.EqualTo (Run (0)));
	}

	[Test (Description = "15.7.2: \"f_OCnx = f_clk_I/O / (2 N (1 + OCRnx))\": OCR0A = 9 at clk/8 toggles OC0A every 80 cycles, " +
	                     "a period of 160")]
	public void CtcToggleFrequency ()
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (OCR0A, 9);
		Cpu.WriteData (TCCR0A, COMA0 | 2);
		Cpu.WriteData (TCCR0B, CS8);
		AssertPeriod (RisingEdgeGaps (_portD, 6, 2000), 160, 5);
	}

	[Test (Description = "15.7.3: \"A frequency (with 50% duty cycle) waveform output in fast PWM mode can be achieved by setting " +
	                     "OC0x to toggle its logical level on each compare match (COM0x1:0 = 1). The waveform generated will have " +
	                     "a maximum frequency of fOC0 = fclk_I/O/2 when OCR0A is set to zero\" (mode 7)")]
	public void FastPwmToggleAtOcr0aZeroIsHalfTheClock ()
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (TCCR0A, COMA0 | 3);
		Cpu.WriteData (TCCR0B, WGM02 | CS1);
		RunTo (10);
		AssertPeriod (RisingEdgeGaps (_portD, 6, 100), 2, 40);
	}

	[Test (Description = "15.7.3: \"f_OCnxPWM = f_clk_I/O / (N 256)\": fast PWM mode 3 at clk/8, a period of 2048 cycles")]
	public void FastPwmFrequency ()
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (OCR0A, 50);
		Cpu.WriteData (TCCR0A, COMA1 | 3);
		Cpu.WriteData (TCCR0B, CS8);
		AssertPeriod (RisingEdgeGaps (_portD, 6, 12000), 2048, 3);
	}

	[Test (Description = "15.7.4: \"f_OCnxPCPWM = f_clk_I/O / (N 510)\": phase correct mode 1 at clk/8, a period of 4080 cycles")]
	public void PhaseCorrectFrequency ()
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (OCR0A, 50);
		Cpu.WriteData (TCCR0A, COMA1 | 1);
		Cpu.WriteData (TCCR0B, CS8);
		AssertPeriod (RisingEdgeGaps (_portD, 6, 30000), 4080, 3);
	}

	[TestCase (3)]
	[TestCase (7)]
	[TestCase (1)]
	[TestCase (5)]
	[Description ("Tables 15-6 and 15-7: COM0B1:0 = 01 is \"Reserved\" in fast PWM and phase correct PWM, which gives the waveform " +
	              "generator no action and says nothing of the pin; 15.9.1: \"If one or both of the COM0B1:0 bits are set, the OC0B " +
	              "output overrides the normal port functionality of the I/O pin it is connected to\", and 15.6: \"The port override " +
	              "function is independent of the Waveform Generation mode\". PD5 shows the OC0B register, set by FOC0B in normal mode " +
	              "(15.5.3: \"The OC0x Registers keep their values even when changing between Waveform Generation modes\"), and no " +
	              "match moves it while PORTD5 is low")]
	public void Com0b01InThePwmModesShowsTheOc0bRegister (int mode)
	{
		Cpu.WriteData (DDRD, 1 << 5);
		Cpu.WriteData (TCCR0A, COMB1 | COMB0);
		Cpu.WriteData (TCCR0B, FOCB);                    // OC0B = 1
		Cpu.WriteData (OCR0A, 100);
		Cpu.WriteData (OCR0B, 10);
		Cpu.WriteData (TCCR0A, (byte)(COMB0 | mode & 3));
		Cpu.WriteData (TCCR0B, (byte)((mode & 4) << 1 | CS1));
		for (var i = 0; i < 600; i++) {
			Step ();
			Assert.That (_portD.GetPinState (5), Is.EqualTo (PinState.High));
		}
		Assert.That (Cpu.Mmio.Data[TIFR0] & OCFB, Is.EqualTo (OCFB), "the matches came");
	}

	[TestCase (7, 100, TestName = "FastPwmOcr0bEqualToTopIsConstantlyHigh")]
	[TestCase (3, 255, TestName = "FastPwmOcr0bEqualToMaxIsConstantlyHigh")]
	[TestCase (5, 100, TestName = "PhaseCorrectOcr0bEqualToTopIsConstantlyHigh")]
	[Description ("Tables 15-6 and 15-7, note 1: \"A special case occurs when OCR0B equals TOP and COM0B1 is set. In this case, " +
	              "the Compare Match is ignored, but the set or clear is done at TOP\": non-inverting OC0B stays high")]
	public void Ocr0bEqualToTopHoldsTheOutput (int mode, int ocr0b)
	{
		Cpu.WriteData (DDRD, 1 << 5);
		Cpu.WriteData (OCR0A, 100);
		Cpu.WriteData (TCCR0A, (byte)(mode & 3));
		Cpu.WriteData (TCCR0B, (byte)((mode & 4) << 1));
		Cpu.WriteData (OCR0B, (byte)ocr0b); // into the buffer, loaded at the first update
		Cpu.WriteData (TCCR0A, (byte)(COMB1 | mode & 3));
		Cpu.WriteData (TCCR0B, (byte)((mode & 4) << 1 | CS1));
		RunTo (600);
		for (var i = 0; i < 1100; i++) {
			Step ();
			Assert.That (_portD.GetPinState (5), Is.EqualTo (PinState.High), $"cycle {Cpu.Cycles}");
		}
	}

	[TestCase (3)]
	[TestCase (1)]
	[Description ("15.9.2: \"The FOC0A bit is only active when the WGM bits specify a non-PWM mode\", and \"The FOC0A bit is " +
	              "always read as zero\": in fast PWM and phase correct PWM a FOC0A strobe leaves OC0A at 0")]
	public void Foc0aInAPwmModeDoesNothing (int mode)
	{
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (TCCR0A, (byte)(COMA1 | COMA0 | mode));
		Cpu.WriteData (TCCR0B, FOCA | FOCB);
		Assert.Multiple (() => {
			Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.Low));
			Assert.That (Cpu.ReadData (TCCR0B), Is.Zero);
		});
	}

	// ── Vectors and pins ───────────────────────────────────────────────────

	[TestCase (0, 0x1c, TestName = "Timer0CompaVectorIs0x1C")]
	[TestCase (1, 0x1e, TestName = "Timer0CompbVectorIs0x1E")]
	[TestCase (2, 0x20, TestName = "Timer0OvfVectorIs0x20")]
	[TestCase (3, 0x14, TestName = "Timer1CaptVectorIs0x14")]
	[TestCase (4, 0x16, TestName = "Timer1CompaVectorIs0x16")]
	[TestCase (5, 0x18, TestName = "Timer1CompbVectorIs0x18")]
	[TestCase (6, 0x1a, TestName = "Timer1OvfVectorIs0x1A")]
	[TestCase (7, 0x0e, TestName = "Timer2CompaVectorIs0x0E")]
	[TestCase (8, 0x10, TestName = "Timer2CompbVectorIs0x10")]
	[TestCase (9, 0x12, TestName = "Timer2OvfVectorIs0x12")]
	[Description ("Table 12-6 (Reset and Interrupt Vectors), word addresses: TIMER2 COMPA 0x000E, COMPB 0x0010, OVF 0x0012, " +
	              "TIMER1 CAPT 0x0014, COMPA 0x0016, COMPB 0x0018, OVF 0x001A, TIMER0 COMPA 0x001C, COMPB 0x001E, OVF 0x0020; " +
	              "the enables in TIMSK0/1/2 (OCIExB bit 2, OCIExA bit 1, TOIEx bit 0, ICIE1 bit 5)")]
	public void TimerVectors (int source, int vector)
	{
		var (timsk, tccrb, ocra, enable) = source switch {
			< 3 => (TIMSK0, TCCR0B, OCR0A, 1 << (source == 2 ? 0 : source + 1)),
			< 7 => (TIMSK1, TCCR1B, OCR1AL, source == 3 ? ICF1 : 1 << (source == 6 ? 0 : source - 3)),
			_ => (TIMSK2, TCCR2B, OCR2A, 1 << (source == 9 ? 0 : source - 6)),
		};
		Cpu.WriteData ((ushort)ocra, 5);
		Cpu.WriteData ((ushort)(ocra + 1), 7);   // OCRnB (OCR1AH for Timer1, where OCR1B stays 0)
		Cpu.WriteData ((ushort)tccrb, CS1);
		Cpu.WriteData ((ushort)timsk, (byte)enable);
		Cpu.WriteData (SREG, SREG_I);
		if (source == 3) _timer1.TriggerCapture ();
		for (var i = 0; i < 70000 && Cpu.Pc == 0; i++) Step ();
		Assert.That (Cpu.Pc, Is.EqualTo (vector));
	}

	[TestCase (TCCR0A, TCCR0B, COMA1 | COMA0, FOCA, 'D', 6, TestName = "Oc0aIsPd6")]
	[TestCase (TCCR0A, TCCR0B, COMB1 | COMB0, FOCB, 'D', 5, TestName = "Oc0bIsPd5")]
	[TestCase (TCCR1A, TCCR1C, COMA1 | COMA0, FOCA, 'B', 1, TestName = "Oc1aIsPb1")]
	[TestCase (TCCR1A, TCCR1C, COMB1 | COMB0, FOCB, 'B', 2, TestName = "Oc1bIsPb2")]
	[TestCase (TCCR2A, TCCR2B, COMA1 | COMA0, FOCA, 'B', 3, TestName = "Oc2aIsPb3")]
	[TestCase (TCCR2A, TCCR2B, COMB1 | COMB0, FOCB, 'D', 3, TestName = "Oc2bIsPd3")]
	[Description ("Table 14-3 and 14-9 (alternate functions of ports B and D): OC0A PD6, OC0B PD5, OC1A PB1, OC1B PB2, OC2A " +
	              "PB3, OC2B PD3. A forced compare with COMnx = set drives the pin high")]
	public void CompareOutputPins (int tccra, int focRegister, int com, int foc, char port, int pin)
	{
		var gpio = port == 'B' ? _portB : _portD;
		Cpu.WriteData ((ushort)(port == 'B' ? DDRB : DDRD), (byte)(1 << pin));
		Assert.That (gpio.GetPinState ((byte)pin), Is.EqualTo (PinState.Low));
		Cpu.WriteData ((ushort)tccra, (byte)com);
		Cpu.WriteData ((ushort)focRegister, (byte)foc);
		Assert.That (gpio.GetPinState ((byte)pin), Is.EqualTo (PinState.High));
	}

	// ── 16 Timer/Counter1 ──────────────────────────────────────────────────

	[TestCase (1, 0x00ff)]
	[TestCase (2, 0x01ff)]
	[TestCase (3, 0x03ff)]
	[TestCase (4, 300)]
	[TestCase (5, 0x00ff)]
	[TestCase (6, 0x01ff)]
	[TestCase (7, 0x03ff)]
	[TestCase (8, 200)]
	[TestCase (9, 300)]
	[TestCase (10, 200)]
	[TestCase (11, 300)]
	[TestCase (12, 200)]
	[TestCase (14, 200)]
	[TestCase (15, 300)]
	[Description ("16.2.2: TOP is \"one of the fixed values: 0x00FF, 0x01FF, or 0x03FF, or ... the value stored in the OCR1A or " +
	              "ICR1 Register\", by Table 16-4, TOP column (OCR1A = 300, ICR1 = 200)")]
	public void Timer1TopFollowsTheModeTable (int mode, int top)
	{
		Timer1Mode (mode, icr: 200, ocra: 300);
		var max = 0;
		for (var i = 0; i < 2300; i++) { Step (); max = Math.Max (max, Tcnt1 ()); }
		Assert.That (max, Is.EqualTo (top));
	}

	[TestCase (1, 1)]
	[TestCase (2, 1)]
	[TestCase (3, 1)]
	[TestCase (5, 0)]
	[TestCase (6, 0)]
	[TestCase (7, 0)]
	[TestCase (8, 1)]
	[TestCase (9, 1)]
	[TestCase (10, 1)]
	[TestCase (11, 1)]
	[TestCase (14, 0)]
	[TestCase (15, 0)]
	[Description ("Table 16-4, TOV1 Flag Set on: BOTTOM in modes 1-3 and 8-11, TOP in modes 5-7, 14 and 15. The counter read on " +
	              "the cycle TOV1 rises: 1 as it leaves BOTTOM, 0 after TOP")]
	public void Timer1TovColumn (int mode, int tcntAtTov)
	{
		Timer1Mode (mode, icr: 200, ocra: 300);
		while ((Cpu.Mmio.Data[TIFR1] & TOV) == 0) Step ();
		Cpu.WriteData (TIFR1, TOV);
		while ((Cpu.Mmio.Data[TIFR1] & TOV) == 0) Step ();
		Assert.That (Tcnt1 (), Is.EqualTo (tcntAtTov));
	}

	[TestCase (4, TestName = "Timer1Mode4TovAtMax")]
	[TestCase (12, TestName = "Timer1Mode12TovAtMax")]
	[Description ("16.9.2: \"As for the Normal mode of operation, the TOV1 Flag is set in the same timer clock cycle that the " +
	              "counter counts from MAX to 0x0000\" (Table 16-4: MAX in modes 4 and 12), with TOP below the counter")]
	public void CtcSetsTov1FromMax (int mode)
	{
		Timer1Mode (mode, icr: 200, ocra: 200, cs: 0);
		Write16 (TCNT1, 0xfff0);
		Cpu.WriteData (TCCR1B, (byte)(Cpu.Mmio.Data[TCCR1B] | CS1));
		while (Tcnt1 () != 0xffff) Step ();
		Assert.That (Cpu.Mmio.Data[TIFR1] & TOV, Is.Zero);
		Step ();
		Assert.Multiple (() => {
			Assert.That (Tcnt1 (), Is.Zero);
			Assert.That (Cpu.Mmio.Data[TIFR1] & TOV, Is.EqualTo (TOV));
		});
	}

	[TestCase (10, 99, TestName = "PhaseCorrectOcr1bUpdatesAtTop")]
	[TestCase (8, 149, TestName = "PhaseFrequencyCorrectOcr1bUpdatesAtBottom")]
	[Description ("Table 16-4, Update of OCR1x at: TOP in mode 10, BOTTOM in mode 8 (16.9.5: \"The main difference between the " +
	              "phase correct, and the phase and frequency correct PWM mode is the time the OCR1x Register is updated\"). " +
	              "OCR1B = 150 changed to 100 on the way up: the match on the way down is at 100 in mode 10, still at 150 in mode 8")]
	public void Timer1UpdateColumn (int mode, int tcntAtDownMatch)
	{
		Write16 (OCR1BL, 150);
		Timer1Mode (mode, icr: 200);
		while (Tcnt1 () != 50) Step ();
		Write16 (OCR1BL, 100);
		while (Tcnt1 () != 200) Step ();
		Cpu.WriteData (TIFR1, 0xff);
		while ((Cpu.Mmio.Data[TIFR1] & OCFB) == 0) Step ();
		Assert.That (Tcnt1 (), Is.EqualTo (tcntAtDownMatch));
	}

	[Test (Description = "16.3.1: \"If writing to more than one 16-bit register where the high byte is the same for all registers " +
	                     "written, then the high byte only needs to be written once\"")]
	public void HighByteWrittenOnceServesSeveralRegisters ()
	{
		Cpu.WriteData (OCR1AH, 0x12);
		Cpu.WriteData (OCR1AL, 0x34);
		Cpu.WriteData (OCR1BL, 0x56);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (OCR1BL) | Cpu.ReadData (OCR1BH) << 8, Is.EqualTo (0x1256));
			Assert.That (Cpu.ReadData (OCR1AL) | Cpu.ReadData (OCR1AH) << 8, Is.EqualTo (0x1234));
		});
	}

	[Test (Description = "16.3: \"To do a 16-bit write, the high byte must be written before the low byte\": written low byte " +
	                     "first, OCR1A takes the low byte with the TEMP of before, and the high byte waits in TEMP")]
	public void LowByteFirstIsNotASixteenBitWrite ()
	{
		Cpu.WriteData (OCR1AL, 0x34);
		Cpu.WriteData (OCR1AH, 0x12);
		Assert.That (Cpu.ReadData (OCR1AL) | Cpu.ReadData (OCR1AH) << 8, Is.EqualTo (0x0034));
	}

	[Test (Description = "16.6.1: \"the input of the noise canceler and edge detector is always enabled unless the Timer/Counter is " +
	                     "set in a Waveform Generation mode that uses ICR1 to define TOP\": with no clock selected an ICP1 edge " +
	                     "still captures TCNT1 and sets ICF1")]
	public void CaptureWithTheTimerStopped ()
	{
		Write16 (TCNT1, 1234);
		Cpu.WriteData (TCCR1B, ICES1);
		RunTo (Cpu.Cycles + 5);
		_portB.SetPinValue (0, true);
		RunTo (Cpu.Cycles + 10);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1));
			Assert.That (Cpu.ReadData (ICR1) | Cpu.ReadData (ICR1H) << 8, Is.EqualTo (1234));
		});
	}

	[Test (Description = "16.6.3: \"If the processor has not read the captured value in the ICR1 Register before the next event " +
	                     "occurs, the ICR1 will be overwritten with a new value\"")]
	public void NextCaptureOverwritesIcr1 ()
	{
		Cpu.WriteData (TCCR1B, ICES1 | CS1);
		RunTo (100);
		_portB.SetPinValue (0, true);
		RunTo (120);
		var first = Cpu.Mmio.Data[ICR1] | Cpu.Mmio.Data[ICR1H] << 8;
		_portB.SetPinValue (0, false);
		RunTo (200);
		_portB.SetPinValue (0, true);
		RunTo (220);
		var second = Cpu.ReadData (ICR1) | Cpu.ReadData (ICR1H) << 8;
		Assert.Multiple (() => {
			Assert.That (first, Is.EqualTo (102));
			Assert.That (second, Is.EqualTo (202));
		});
	}

	[Test (Description = "16.8: \"The COM1x1:0 bits have no effect on the Input Capture unit\": the same capture with OC1A and " +
	                     "OC1B connected")]
	public void CompareOutputModeLeavesTheCapture ()
	{
		Cpu.WriteData (DDRB, 0b110);
		Cpu.WriteData (TCCR1A, COMA1 | COMA0 | COMB0);
		Cpu.WriteData (TCCR1B, ICES1 | CS1);
		RunTo (100);
		_portB.SetPinValue (0, true);
		RunTo (120);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1));
			Assert.That (Cpu.ReadData (ICR1) | Cpu.ReadData (ICR1H) << 8, Is.EqualTo (102));
		});
	}

	[Test (Description = "16.7.3: \"Do not write the TCNT1 equal to TOP in PWM modes with variable TOP values. The compare match " +
	                     "for the TOP will be ignored and the counter will continue to 0xFFFF.\" Fast PWM mode 15 with OCR1A = 100: " +
	                     "written 100, the counter runs through 0xFFFF and wraps")]
	public void FastPwmTcntWriteOfTopRunsToMax ()
	{
		Timer1Mode (15, ocra: 100);
		RunTo (30);
		Write16 (TCNT1, 100);
		var max = 0;
		var wrapped = false;
		for (var i = 0; i < 66000 && !wrapped; i++) {
			Step ();
			var t = Tcnt1 ();
			if (t < 100) wrapped = true; else max = Math.Max (max, t);
		}
		Assert.Multiple (() => {
			Assert.That (wrapped, Is.True);
			Assert.That (max, Is.EqualTo (0xffff));
			Assert.That (Tcnt1 (), Is.Zero);
		});
	}

	[TestCase (11, TestName = "PhaseCorrectMode11ToggleHasHalfDuty")]
	[TestCase (9, TestName = "PhaseFrequencyCorrectMode9ToggleHasHalfDuty")]
	[Description ("16.9.4: \"If OCR1A is used to define the TOP value (WGM13:0 = 11) and COM1A1:0 = 1, the OC1A output will toggle " +
	              "with a 50% duty cycle\"; 16.9.5 the same for WGM13:0 = 9")]
	public void DualSlopeToggleHasHalfDuty (int mode)
	{
		Cpu.WriteData (DDRB, 1 << 1);
		Cpu.WriteData (TCCR1A, COMA0);
		Timer1Mode (mode, ocra: 99);
		RunTo (500);
		var high = 0;
		for (var i = 0; i < 4 * 99 * 5; i++) { Step (); if (_portB.GetPinState (1) == PinState.High) high++; }
		Assert.That (high, Is.EqualTo (2 * 99 * 5));
	}

	[TestCase (0, PinState.Low, TestName = "PfcOcr1bAtBottomIsContinuouslyLow")]
	[TestCase (100, PinState.High, TestName = "PfcOcr1bAtTopIsContinuouslyHigh")]
	[Description ("16.9.5: \"If the OCR1x is set equal to BOTTOM the output will be continuously low and if set equal to TOP the " +
	              "output will be set to high for non-inverted PWM mode\" (mode 8, ICR1 = 100)")]
	public void PhaseFrequencyCorrectExtremeValues (int ocr, PinState level)
	{
		Cpu.WriteData (DDRB, 1 << 2);
		Write16 (OCR1BL, ocr);
		Cpu.WriteData (TCCR1A, COMB1);
		Timer1Mode (8, icr: 100);
		RunTo (300);
		for (var i = 0; i < 600; i++) {
			Step ();
			Assert.That (_portB.GetPinState (2), Is.EqualTo (level));
		}
	}

	[Test (Description = "Table 16-2 (fast PWM), COM1A1:0 = 01: \"WGM13:0 = 14 or 15: Toggle OC1A on Compare Match\". The text of " +
	                     "16.9.3 names mode 15 only; the register description wins: mode 14 toggles OC1A at OCR1A, 50% duty")]
	public void FastPwmMode14TogglesOc1a ()
	{
		Cpu.WriteData (DDRB, 1 << 1);
		Write16 (OCR1AL, 10);
		Cpu.WriteData (TCCR1A, COMA0);
		Timer1Mode (14, icr: 99);
		RunTo (500);
		var high = 0;
		for (var i = 0; i < 2000; i++) { Step (); if (_portB.GetPinState (1) == PinState.High) high++; }
		Assert.That (high, Is.EqualTo (1000));
	}

	[TestCase (1)]
	[TestCase (5)]
	[TestCase (8)]
	[TestCase (9)]
	[TestCase (10)]
	[TestCase (11)]
	[TestCase (14)]
	[TestCase (15)]
	[Description ("Tables 16-2 and 16-3, COM1B1:0 = 01: \"OC1B disconnected (normal port operation)\" in every PWM mode")]
	public void Com1b01LeavesOc1bToThePort (int mode)
	{
		Cpu.WriteData (DDRB, 1 << 2);
		Cpu.WriteData (PORTB, 1 << 2);
		Write16 (OCR1BL, 10);
		Cpu.WriteData (TCCR1A, COMB0);
		Timer1Mode (mode, icr: 99, ocra: 99);
		for (var i = 0; i < 1200; i++) {
			Step ();
			Assert.That (_portB.GetPinState (2), Is.EqualTo (PinState.High));
		}
	}

	[TestCase (14, 100)]
	[TestCase (5, 0xff)]
	[Description ("Table 16-2, note 1: \"A special case occurs when OCR1A/OCR1B equals TOP and COM1A1/COM1B1 is set. In this case " +
	              "the compare match is ignored, but the set or clear is done at BOTTOM\"; 16.9.3: \"Setting the OCR1x equal to " +
	              "TOP will result in a constant high or low output\"")]
	public void FastPwmOcr1bEqualToTopIsConstantlyHigh (int mode, int ocr)
	{
		Cpu.WriteData (DDRB, 1 << 2);
		Write16 (OCR1BL, ocr);
		Cpu.WriteData (TCCR1A, COMB1);
		Timer1Mode (mode, icr: 100);
		RunTo (600);
		for (var i = 0; i < 600; i++) {
			Step ();
			Assert.That (_portB.GetPinState (2), Is.EqualTo (PinState.High));
		}
	}

	[TestCase (14, 99, 8, 800, TestName = "FastPwmMode14FrequencyIsClockOverNTimesTopPlusOne")]
	[TestCase (10, 100, 1, 200, TestName = "PhaseCorrectMode10FrequencyIsClockOverTwoNTop")]
	[TestCase (8, 100, 1, 200, TestName = "PfcMode8FrequencyIsClockOverTwoNTop")]
	[TestCase (8, 100, 8, 1600, TestName = "PfcMode8AtClk8FrequencyIsClockOverTwoNTop")]
	[Description ("16.9.3: \"f_OCnxPWM = f_clk_I/O / (N (1 + TOP))\"; 16.9.4 and 16.9.5: \"f = f_clk_I/O / (2 N TOP)\"")]
	public void Timer1PwmFrequency (int mode, int icr, int n, int period)
	{
		Cpu.WriteData (DDRB, 1 << 2);
		Write16 (OCR1BL, 30);
		Cpu.WriteData (TCCR1A, COMB1);
		Timer1Mode (mode, icr: icr, cs: n == 1 ? CS1 : CS8);
		AssertPeriod (RisingEdgeGaps (_portB, 2, period * 6), period, 3);
	}

	[Test (Description = "16.11.2, Table 16-5: \"If external pin modes are used for the Timer/Counter1, transitions on the T1 pin will " +
	                     "clock the counter even if the pin is configured as an output\" (T1 = PD5); 17.3: \"An external clock " +
	                     "source can not be prescaled\": one count per edge")]
	public void T1TransitionsCountWithThePinAnOutput ()
	{
		Cpu.WriteData (DDRD, 1 << 5);
		Cpu.WriteData (TCCR1B, 7);
		RunTo (Cpu.Cycles + 2);
		for (var i = 0; i < 5; i++) {
			Cpu.WriteData (PORTD, 1 << 5);
			RunTo (Cpu.Cycles + 4);
			Cpu.WriteData (PORTD, 0);
			RunTo (Cpu.Cycles + 4);
		}
		Assert.That (Tcnt1 (), Is.EqualTo (5));
	}

	[Test (Description = "16.7.3: \"Do not write the TCNT1 equal to TOP in PWM modes with variable TOP values. The compare match " +
	                     "for the TOP will be ignored and the counter will continue to 0xFFFF.\" Phase correct mode 11 with " +
	                     "OCR1A = 100: written 100, the counter counts up to 0xFFFF")]
	public void PhaseCorrectTcntWriteOfTopRunsToMax ()
	{
		Timer1Mode (11, ocra: 100);
		RunTo (30);
		Write16 (TCNT1, 100);
		var max = 0;
		for (var i = 0; i < 65600; i++) { Step (); max = Math.Max (max, Tcnt1 ()); }
		Assert.That (max, Is.EqualTo (0xffff));
	}

	[Test (Description = "Project rule (measured on an ATmega328P in mode 9: TCNT1 = 0 written, then 1, 3, 5, 3): a TCNTn write " +
	                     "that lands on the update point of a double-buffered OCRnx loads it. 15.5: \"The double buffering " +
	                     "synchronizes the update of the OCR0x Compare Registers to either top or bottom\": fast PWM mode 3, " +
	                     "OCR0B = 200 with 100 in the buffer, TCNT0 = 0 written: the match is at 100 in the same period")]
	public void FastPwmTcnt0WriteOfBottomLoadsTheBuffer ()
	{
		Cpu.WriteData (OCR0B, 200);
		Cpu.WriteData (TCCR0A, 3);
		Cpu.WriteData (TCCR0B, CS1);
		while (Cpu.ReadData (TCNT0) != 50) Step ();
		Cpu.WriteData (OCR0B, 100);
		Cpu.WriteData (TCNT0, 0);
		Cpu.WriteData (TIFR0, 0xff);
		while (Cpu.ReadData (TCNT0) != 102) Step ();
		Assert.That (Cpu.Mmio.Data[TIFR0] & OCFB, Is.EqualTo (OCFB));
	}

	[Test (Description = "The same rule for a buffered TOP: fast PWM mode 15 with OCR1A = 300 and 100 in the buffer, TCNT1 = 0 " +
	                     "written: the counter turns at 100 (16.9.3: \"The OCR1A Compare Register will then be updated with the " +
	                     "value in the Buffer Register at the next timer clock cycle the TCNT1 matches TOP\")")]
	public void FastPwmTcnt1WriteOfBottomLoadsTheBufferedTop ()
	{
		Timer1Mode (15, ocra: 300);
		while (Tcnt1 () != 50) Step ();
		Write16 (OCR1AL, 100);
		Write16 (TCNT1, 0);
		var max = 0;
		for (var i = 0; i < 250; i++) { Step (); max = Math.Max (max, Tcnt1 ()); }
		Assert.That (max, Is.EqualTo (100));
	}

	// ── Timing diagrams with the prescaler ──────────────────────────────────

	// Runs until the flag rises; returns the counter on that cycle and on the one before
	private (int Before, int At) CountersAroundFlag (int tifr, int flag, Func<int> counter)
	{
		var before = counter ();
		while ((Cpu.Mmio.Data[tifr] & flag) == 0) {
			before = counter ();
			Step ();
		}
		return (before, counter ());
	}

	[Test (Description = "Figure 15-9 (clk_I/O/8): TOV0 rises on the clock edge that takes TCNT0 from MAX to BOTTOM, after TCNT0 " +
	                     "has held MAX for eight cycles")]
	public void PrescaledOverflowFigure15_9 ()
	{
		Cpu.WriteData (TCCR0B, CS8);
		var (before, at) = CountersAroundFlag (TIFR0, TOV, () => Cpu.ReadData (TCNT0));
		Assert.Multiple (() => {
			Assert.That (before, Is.EqualTo (255));
			Assert.That (at, Is.Zero);
			Assert.That (Cpu.Cycles % 8, Is.Zero, "on a prescaler tick");
		});
	}

	[Test (Description = "Figure 15-10 (clk_I/O/8): OCF0B rises on the clock edge that takes TCNT0 from OCR0B to OCR0B + 1")]
	public void PrescaledCompareFlagFigure15_10 ()
	{
		Cpu.WriteData (OCR0B, 20);
		Cpu.WriteData (TCCR0B, CS8);
		var (before, at) = CountersAroundFlag (TIFR0, OCFB, () => Cpu.ReadData (TCNT0));
		Assert.Multiple (() => {
			Assert.That (before, Is.EqualTo (20));
			Assert.That (at, Is.EqualTo (21));
		});
	}

	[Test (Description = "Figure 15-11 (clk_I/O/8): in CTC OCF0A rises on the clock edge that clears TCNT0 from TOP to BOTTOM")]
	public void PrescaledCtcFigure15_11 ()
	{
		Cpu.WriteData (OCR0A, 20);
		Cpu.WriteData (TCCR0A, 2);
		Cpu.WriteData (TCCR0B, CS8);
		var (before, at) = CountersAroundFlag (TIFR0, OCFA, () => Cpu.ReadData (TCNT0));
		Assert.Multiple (() => {
			Assert.That (before, Is.EqualTo (20));
			Assert.That (at, Is.Zero);
		});
	}

	[Test (Description = "Figure 16-11 (clk_I/O/8): OCF1A rises on the clock edge that takes TCNT1 from OCR1A to OCR1A + 1")]
	public void PrescaledCompareFlagFigure16_11 ()
	{
		Write16 (OCR1AL, 300);
		Cpu.WriteData (TCCR1B, CS8);
		var (before, at) = CountersAroundFlag (TIFR1, OCFA, Tcnt1);
		Assert.Multiple (() => {
			Assert.That (before, Is.EqualTo (300));
			Assert.That (at, Is.EqualTo (301));
		});
	}

	[Test (Description = "Figure 16-13 (clk_I/O/8), fast PWM with ICR1 as TOP: TOV1 and ICF1 rise on the clock edge from TOP to " +
	                     "BOTTOM, and OCR1x takes the new value there (\"Old OCRnx Value\", \"New OCRnx Value\")")]
	public void PrescaledFastPwmTopFigure16_13 ()
	{
		Write16 (OCR1BL, 50);
		Timer1Mode (14, icr: 100, cs: CS8);
		while (Tcnt1 () != 60) Step ();
		Write16 (OCR1BL, 20);                       // into the buffer
		Cpu.WriteData (TIFR1, 0xff);
		var (before, at) = CountersAroundFlag (TIFR1, ICF1, Tcnt1);
		Assert.Multiple (() => {
			Assert.That (before, Is.EqualTo (100));
			Assert.That (at, Is.Zero);
			Assert.That (Cpu.Mmio.Data[TIFR1] & TOV, Is.EqualTo (TOV), "TOV1 with ICF1");
			Assert.That (Cpu.Mmio.Data[TIFR1] & OCFB, Is.Zero, "no match at 50 after the old period");
		});
		var (b2, a2) = CountersAroundFlag (TIFR1, OCFB, Tcnt1);
		Assert.That ((b2, a2), Is.EqualTo ((20, 21)), "the new OCR1B from BOTTOM on");
	}

	[Test (Description = "Figure 16-13 (clk_I/O/8), phase correct with ICR1 as TOP: ICF1 rises on the clock edge from TOP to TOP - 1")]
	public void PrescaledPhaseCorrectTopFigure16_13 ()
	{
		Timer1Mode (10, icr: 100, cs: CS8);
		var (before, at) = CountersAroundFlag (TIFR1, ICF1, Tcnt1);
		Assert.Multiple (() => {
			Assert.That (before, Is.EqualTo (100));
			Assert.That (at, Is.EqualTo (99));
		});
	}

	[Test (Description = "16.10: \"When using phase and frequency correct PWM mode the OCR1x Register is updated at BOTTOM. The " +
	                     "timing diagrams will be the same, but TOP should be replaced by BOTTOM, TOP-1 by BOTTOM+1 and so on. The " +
	                     "same renaming applies for modes that set the TOV1 Flag at BOTTOM\": mode 8 at clk/8, TOV1 on the edge " +
	                     "from BOTTOM to BOTTOM + 1")]
	public void PrescaledPfcBottomFigure16_13 ()
	{
		Timer1Mode (8, icr: 100, cs: CS8);
		while ((Cpu.Mmio.Data[TIFR1] & TOV) == 0) Step ();
		Cpu.WriteData (TIFR1, 0xff);
		var (before, at) = CountersAroundFlag (TIFR1, TOV, Tcnt1);
		Assert.Multiple (() => {
			Assert.That (before, Is.Zero);
			Assert.That (at, Is.EqualTo (1));
		});
	}

	// ── 18 Timer/Counter2 ──────────────────────────────────────────────────

	[TestCase (2, 8)]
	[TestCase (3, 32)]
	[TestCase (4, 64)]
	[TestCase (5, 128)]
	[TestCase (6, 256)]
	[TestCase (7, 1024)]
	[Description ("Table 18-9: CS22:0 = 2..7 select clk_T2S/8, /32, /64, /128, /256, /1024 (18.10: \"the possible prescaled " +
	              "selections are: clkT2S/8, clkT2S/32, clkT2S/64, clkT2S/128, clkT2S/256, and clkT2S/1024\")")]
	public void Timer2ClockSelectTable (int cs, int n)
	{
		Cpu.WriteData (TCCR2B, (byte)cs);
		RunTo ((ulong)(5 * n - 1));
		Assert.That (Cpu.ReadData (TCNT2), Is.EqualTo (4));
		RunTo ((ulong)(5 * n));
		Assert.That (Cpu.ReadData (TCNT2), Is.EqualTo (5));
	}

	[Test (Description = "Table 18-9: CS22:0 = 1 is clk_T2S with no prescaling, 0 stops the timer")]
	public void Timer2NoPrescalingAndStop ()
	{
		Cpu.WriteData (TCCR2B, 1);
		RunTo (100);
		var start = Cpu.ReadData (TCNT2);
		RunTo (150);
		var count = Cpu.ReadData (TCNT2);
		Cpu.WriteData (TCCR2B, 0);
		RunTo (152);
		var stopped = Cpu.ReadData (TCNT2);
		RunTo (300);
		Assert.Multiple (() => {
			Assert.That (count - start, Is.EqualTo (50));
			Assert.That (Cpu.ReadData (TCNT2), Is.EqualTo (stopped));
		});
	}

	[Test (Description = "18.11.8: ASSR bit 7 \"is reserved and will always read as zero\", EXCLK and AS2 are R/W, the five update " +
	                     "busy flags are read-only")]
	public void AssrBits ()
	{
		Cpu.WriteData (ASSR, 0xff);
		Assert.That (Cpu.ReadData (ASSR), Is.EqualTo (EXCLK | AS2));
	}

	[Test (Description = "18.9: \"The Output Compare pin is changed on the timer clock and is not synchronized to the processor " +
	                     "clock\": on TOSC1, OC2A toggles on the TOSC1 edge that leaves OCR2A, three cycles before OCF2A reaches TIFR2")]
	public void AsynchronousOc2aChangesOnTheTimerClock ()
	{
		static ulong ToscEdge (ulong k) => (k * 15625 + 31) / 32; // ceil(k * 488.28125) at 16 MHz
		Cpu.WriteData (DDRB, 1 << 3);
		Cpu.WriteData (ASSR, AS2);
		Cpu.WriteData (OCR2A, 10);
		Cpu.WriteData (TCCR2A, COMA0 | 2);
		Cpu.WriteData (TCCR2B, CS1);
		// Latched on TOSC1 edge 2, counting from edge 3: TCNT2 is 10 on edge 12, cleared on edge 13
		while (Cpu.Cycles < ToscEdge (13) - 1) {
			Cpu.Cycles = Math.Min (ToscEdge (13) - 1, Math.Max (Cpu.Cycles + 1, Cpu._nextEventCycle));
			Cpu.Tick ();
		}
		Assert.That (_portB.GetPinState (3), Is.EqualTo (PinState.Low));
		Step ();
		Assert.Multiple (() => {
			Assert.That (_portB.GetPinState (3), Is.EqualTo (PinState.High));
			Assert.That (Cpu.Mmio.Data[TIFR2] & OCFA, Is.Zero);
		});
		RunTo (Cpu.Cycles + 3);
		Assert.That (Cpu.Mmio.Data[TIFR2] & OCFA, Is.EqualTo (OCFA));
	}
}
