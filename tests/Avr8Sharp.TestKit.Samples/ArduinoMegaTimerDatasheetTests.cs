using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The timer chapters of the ATmega2560 (2549Q, chapters 16 to 20) where the Mega preset takes a path of its own:
/// the vectors, the pins, PRR0 and PRR1, channel C of Timer/Counter1, 3, 4 and 5, the update of OCR0A in mode 3, the
/// modulator's DDRB7 and the comparator's capture input. Registers are written from the host and the clock is stepped
/// without running firmware.
/// </summary>
[TestFixture]
public class ArduinoMegaTimerDatasheetTests
{
	// The 16-bit timers: register block base, TIMSKn, TIFRn, vectors CAPT/COMPA/COMPB/COMPC/OVF, the port and bits
	// of OCnA/B/C, Tn and ICPn
	public sealed record Timer16 (string Name, int Tccra, int Timsk, int Tifr, int Capt, int CompA, int CompB, int CompC,
		int Ovf, char OcPort, byte OcA, byte OcB, byte OcC, char TPort, byte TPin, char IcpPort, byte IcpPin, int PrrAddress, int PrrBit)
	{
		public override string ToString () => Name;
	}

	public static readonly Timer16[] Timers16 =
	[
		new ("Timer1", 0x80, 0x6f, 0x36, 0x20, 0x22, 0x24, 0x26, 0x28, 'B', 5, 6, 7, 'D', 6, 'D', 4, 0x64, 3),
		new ("Timer3", 0x90, 0x71, 0x38, 0x3e, 0x40, 0x42, 0x44, 0x46, 'E', 3, 4, 5, 'E', 6, 'E', 7, 0x65, 3),
		new ("Timer4", 0xa0, 0x72, 0x39, 0x52, 0x54, 0x56, 0x58, 0x5a, 'H', 3, 4, 5, 'H', 7, 'L', 0, 0x65, 4),
		new ("Timer5", 0x120, 0x73, 0x3a, 0x5c, 0x5e, 0x60, 0x62, 0x64, 'L', 3, 4, 5, 'L', 2, 'L', 1, 0x65, 5),
	];

	private static GpioPort Port (ArduinoMegaSimulation mega, char name) => name switch {
		'B' => mega.PortB, 'D' => mega.PortD, 'E' => mega.PortE, 'G' => mega.PortG, 'H' => mega.PortH, 'L' => mega.PortL,
		_ => throw new ArgumentOutOfRangeException (nameof (name))
	};

	// DDRx of each port
	private static int Ddr (char name) => name switch {
		'B' => 0x24, 'D' => 0x2a, 'E' => 0x2d, 'G' => 0x33, 'H' => 0x101, 'L' => 0x10a,
		_ => throw new ArgumentOutOfRangeException (nameof (name))
	};

	private static void Step (ArduinoMegaSimulation mega, int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			mega.Cpu.Cycles++;
			mega.Cpu.Tick ();
		}
	}

	private static void Write (ArduinoMegaSimulation mega, int address, int value) => mega.Cpu.WriteData ((ushort)address, (byte)value);

	private static ushort Read16 (ArduinoMegaSimulation mega, int low)
	{
		var l = mega.Cpu.ReadData ((ushort)low);
		return (ushort)((mega.Cpu.ReadData ((ushort)(low + 1)) << 8) | l);
	}

	// Steps until the CPU takes a vector and returns the word address it went to
	private static int TakenVector (ArduinoMegaSimulation mega)
	{
		var pc = mega.Cpu.Pc;
		mega.Cpu.Mmio.Data[0x5f] = 0x80; // SREG: I
		for (var i = 0; i < 400 && mega.Cpu.Pc == pc; i++) Step (mega, 1);
		return (int)mega.Cpu.Pc;
	}

	private static IEnumerable<TestCaseData> Vectors16 ()
	{
		foreach (var t in Timers16) {
			yield return new TestCaseData (t, 1, t.CompA).SetName ($"{t.Name}CompareAVector");
			yield return new TestCaseData (t, 2, t.CompB).SetName ($"{t.Name}CompareBVector");
			yield return new TestCaseData (t, 3, t.CompC).SetName ($"{t.Name}CompareCVector");
			yield return new TestCaseData (t, 0, t.Ovf).SetName ($"{t.Name}OverflowVector");
		}
	}

	[TestCaseSource (nameof (Vectors16))]
	[Description ("ATmega2560 14.1 Table 14-1 (vectors) and 17.11 (TIMSKn: OCIEnC bit 3, OCIEnB bit 2, OCIEnA bit 1, TOIEn bit 0; " +
	              "TIFRn the flags in the same bits; TCCRnA/B, TCNTn and OCRnx at the addresses of the Register Summary): each " +
	              "interrupt of Timer/Counter1, 3, 4 and 5 runs its own vector")]
	public void SixteenBitTimerVectors (Timer16 t, int bit, int vector)
	{
		var mega = new ArduinoMegaSimulation ();
		if (bit == 0) {
			Write (mega, t.Tccra + 5, 0xff);    // TCNTnH -> TEMP
			Write (mega, t.Tccra + 4, 0xff);    // TCNTn = 0xFFFF
		} else {
			Write (mega, t.Tccra + 6 + 2 * bit, 3); // OCRnA/B/C = 3, written directly in normal mode
		}
		Write (mega, t.Timsk, 1 << bit);
		Write (mega, t.Tccra + 1, 1);           // clk/1
		Assert.That (TakenVector (mega), Is.EqualTo (vector));
	}

	[TestCaseSource (nameof (Timers16))]
	[Description ("ATmega2560 17.11.5 ICESn: \"when the ICESn bit is written to one, a rising (positive) edge will trigger the " +
	              "capture\"; ICIEn is bit 5 of TIMSKn; the ICPn pins of the alternate port functions (PD4, PE7, PL0, PL1) and " +
	              "the TIMERn CAPT vectors of Table 14-1")]
	public void SixteenBitTimerCaptureFromItsPin (Timer16 t)
	{
		var mega = new ArduinoMegaSimulation ();
		Write (mega, t.Tccra + 1, (1 << 6) | 1); // ICESn, clk/1
		Write (mega, t.Timsk, 1 << 5);
		Step (mega, 10);
		Port (mega, t.IcpPort).SetPinValue (t.IcpPin, true);
		Assert.That (TakenVector (mega), Is.EqualTo (t.Capt));
	}

	[TestCaseSource (nameof (Timers16))]
	[Description ("ATmega2560 Table 17-6: CSn2:0 = 7, \"External clock source on Tn pin. Clock on rising edge\", on the Tn pins of the " +
	              "alternate port functions: T1 PD6, T3 PE6, T4 PH7, T5 PL2")]
	public void SixteenBitTimerCountsItsTnPin (Timer16 t)
	{
		var mega = new ArduinoMegaSimulation ();
		Write (mega, t.Tccra + 1, 7);
		Step (mega, 2);
		var port = Port (mega, t.TPort);
		for (var i = 0; i < 5; i++) {
			port.SetPinValue (t.TPin, true);
			Step (mega, 4);
			port.SetPinValue (t.TPin, false);
			Step (mega, 4);
		}
		Assert.That (Read16 (mega, t.Tccra + 4), Is.EqualTo (5));
	}

	[TestCaseSource (nameof (Timers16))]
	[Description ("ATmega2560 17.11.9: \"When writing a logical one to the FOCnA/FOCnB/FOCnC bit, an immediate compare match is forced " +
	              "on the waveform generation unit. The OCnA/OCnB/OCnC output is changed according to its COMnx1:0 bits setting\"; " +
	              "Table 17-3 COMnx1:0 = 3 \"Set OCnA/OCnB/OCnC on compare match\", on the pins OC1A/B/C PB5/6/7, OC3A/B/C " +
	              "PE3/4/5, OC4A/B/C PH3/4/5, OC5A/B/C PL3/4/5")]
	public void SixteenBitTimerOutputsOnTheirPins (Timer16 t)
	{
		var mega = new ArduinoMegaSimulation ();
		Write (mega, Ddr (t.OcPort), (1 << t.OcA) | (1 << t.OcB) | (1 << t.OcC));
		Write (mega, t.Tccra, 0xfc);            // COMnA, COMnB, COMnC = 3, normal mode
		var port = Port (mega, t.OcPort);
		Assert.That (port.GetPinState (t.OcC), Is.EqualTo (PinState.Low), "OCnC starts at 0");
		Write (mega, t.Tccra + 2, 0xe0);        // FOCnA, FOCnB, FOCnC
		Assert.Multiple (() => {
			Assert.That (port.GetPinState (t.OcA), Is.EqualTo (PinState.High), "OCnA");
			Assert.That (port.GetPinState (t.OcB), Is.EqualTo (PinState.High), "OCnB");
			Assert.That (port.GetPinState (t.OcC), Is.EqualTo (PinState.High), "OCnC");
			Assert.That (mega.Data[t.Tccra + 2], Is.Zero, "\"The FOCnA/FOCnB/FOCnB bits are always read as zero\"");
		});
	}

	[TestCase (0x2a, 0x2c, 0x2e, TestName = "Timer0Vectors")]
	[Description ("ATmega2560 Table 14-1: TIMER0 COMPA $002A, COMPB $002C, OVF $002E")]
	public void Timer0Vectors (int compA, int compB, int ovf)
	{
		foreach (var (bit, vector) in new[] { (1, compA), (2, compB), (0, ovf) }) {
			var mega = new ArduinoMegaSimulation ();
			Write (mega, 0x47, 3);
			Write (mega, 0x48, 3);
			Write (mega, 0x6e, 1 << bit);
			Write (mega, 0x45, 1);
			Assert.That (TakenVector (mega), Is.EqualTo (vector), $"bit {bit}");
		}
	}

	[TestCase (0x1a, 0x1c, 0x1e, TestName = "Timer2Vectors")]
	[Description ("ATmega2560 Table 14-1: TIMER2 COMPA $001A, COMPB $001C, OVF $001E")]
	public void Timer2Vectors (int compA, int compB, int ovf)
	{
		foreach (var (bit, vector) in new[] { (1, compA), (2, compB), (0, ovf) }) {
			var mega = new ArduinoMegaSimulation ();
			Write (mega, 0xb3, 3);
			Write (mega, 0xb4, 3);
			Write (mega, 0x70, 1 << bit);
			Write (mega, 0xb1, 1);
			Assert.That (TakenVector (mega), Is.EqualTo (vector), $"bit {bit}");
		}
	}

	[Test (Description = "ATmega2560 alternate port functions: OC0A PB7, OC0B PG5, OC2A PB4, OC2B PH6, each set by FOCnx with " +
	                     "COMnx1:0 = 3 (Tables 16-2 and 20-2, \"Set OCnx on Compare Match\")")]
	public void EightBitTimerOutputsOnTheirPins ()
	{
		var mega = new ArduinoMegaSimulation ();
		Write (mega, 0x24, 0x90);   // DDRB7, DDRB4
		Write (mega, 0x33, 0x20);   // DDRG5
		Write (mega, 0x101, 0x40);  // DDRH6
		Write (mega, 0x44, 0xf0);   // TCCR0A: COM0A, COM0B = 3
		Write (mega, 0xb0, 0xf0);   // TCCR2A
		Write (mega, 0x45, 0xc0);   // FOC0A, FOC0B
		Write (mega, 0xb1, 0xc0);   // FOC2A, FOC2B
		Assert.Multiple (() => {
			Assert.That (mega.PortB.GetPinState (7), Is.EqualTo (PinState.High), "OC0A");
			Assert.That (mega.PortG.GetPinState (5), Is.EqualTo (PinState.High), "OC0B");
			Assert.That (mega.PortB.GetPinState (4), Is.EqualTo (PinState.High), "OC2A");
			Assert.That (mega.PortH.GetPinState (6), Is.EqualTo (PinState.High), "OC2B");
		});
	}

	[Test (Description = "ATmega2560 Table 16-9: CS02:0 = 7, external clock on T0, rising edge; T0 is PD7")]
	public void Timer0CountsT0OnPd7 ()
	{
		var mega = new ArduinoMegaSimulation ();
		Write (mega, 0x45, 7);
		Step (mega, 2);
		for (var i = 0; i < 3; i++) {
			mega.PortD.SetPinValue (7, true);
			Step (mega, 4);
			mega.PortD.SetPinValue (7, false);
			Step (mega, 4);
		}
		Assert.That (mega.Cpu.ReadData (0x46), Is.EqualTo (3));
	}

	// PRR0 (0x64): PRTIM2 bit 6, PRTIM0 bit 5, PRTIM1 bit 3; PRR1 (0x65): PRTIM5 bit 5, PRTIM4 bit 4, PRTIM3 bit 3
	[TestCase (0x45, 0x46, 0x64, 5, TestName = "Prtim0InPrr0FreezesTimer0")]
	[TestCase (0x81, 0x84, 0x64, 3, TestName = "Prtim1InPrr0FreezesTimer1")]
	[TestCase (0xb1, 0xb2, 0x64, 6, TestName = "Prtim2InPrr0FreezesTimer2")]
	[TestCase (0x91, 0x94, 0x65, 3, TestName = "Prtim3InPrr1FreezesTimer3")]
	[TestCase (0xa1, 0xa4, 0x65, 4, TestName = "Prtim4InPrr1FreezesTimer4")]
	[TestCase (0x121, 0x124, 0x65, 5, TestName = "Prtim5InPrr1FreezesTimer5")]
	[Description ("ATmega2560 17.2: \"The Power Reduction Timer/Counter3 bit, PRTIM3, in PRR1 - Power Reduction Register 1 must be " +
	              "written to zero to enable Timer/Counter3 module\" (PRTIM4, PRTIM5 the same; PRTIM1 and, in 16.2 and 20.1, PRTIM0 " +
	              "and PRTIM2 in PRR0), with the bits of 11.10.2 and 11.10.3")]
	public void PowerReductionBitStopsItsTimer (int tccrb, int tcnt, int prr, int bit)
	{
		var mega = new ArduinoMegaSimulation ();
		Write (mega, prr, 1 << bit);
		Write (mega, tccrb, 1);
		Step (mega, 50);
		Assert.That (mega.Cpu.ReadData ((ushort)tcnt), Is.Zero, "stopped");
		Write (mega, prr, 0);
		Write (mega, tccrb, 1);
		Step (mega, 50);
		Assert.That (mega.Cpu.ReadData ((ushort)tcnt), Is.Not.Zero, "running once the bit is cleared");
	}

	// Channel C of Timer/Counter3 (OC3C = PE5, no modulator there): TCCR3A 0x90, TCCR3B 0x91, TCCR3C 0x92, ICR3 0x96,
	// OCR3A 0x98, OCR3C 0x9C
	private static ArduinoMegaSimulation Timer3 (int wgm, int com3c, int ocr3c, int top = 99, bool port = false)
	{
		var mega = new ArduinoMegaSimulation ();
		Write (mega, 0x2d, 1 << 5);                          // DDRE5
		if (port) Write (mega, 0x2e, 1 << 5);                 // PORTE5
		Write (mega, 0x99, top >> 8);
		Write (mega, 0x98, top);                              // OCR3A, written in normal mode
		Write (mega, 0x9d, ocr3c >> 8);
		Write (mega, 0x9c, ocr3c);                            // OCR3C
		Write (mega, 0x91, (wgm & 0xc) << 1);                 // WGM33:2, stopped
		Write (mega, 0x97, top >> 8);
		Write (mega, 0x96, top);                              // ICR3, taken in the modes where it is TOP
		Write (mega, 0x90, (com3c << 2) | (wgm & 3));
		Write (mega, 0x91, ((wgm & 0xc) << 1) | 1);           // clk/1
		return mega;
	}

	private static int CyclesNotAt (ArduinoMegaSimulation mega, PinState level, int cycles)
	{
		var other = 0;
		for (var i = 0; i < cycles; i++) {
			Step (mega, 1);
			if (mega.PortE.GetPinState (5) != level) other++;
		}
		return other;
	}

	[TestCase (5), TestCase (14), TestCase (15), TestCase (1), TestCase (8), TestCase (9), TestCase (10), TestCase (11)]
	[Description ("ATmega2560 Tables 17-4 and 17-5, COMnC1:0 = 1: \"WGM13:0 = 14 or 15 [9 or 11]: Toggle OC1A on Compare Match, " +
	              "OC1B and OC1C disconnected (normal port operation). For all other WGM1 settings, normal port operation, " +
	              "OC1A/OC1B/OC1C disconnected\": in every PWM mode OC3C leaves PE5 to PORTE5")]
	public void Com3c01LeavesOc3cToThePortInPwmModes (int wgm)
	{
		var mega = Timer3 (wgm, 1, 10, port: true);
		Assert.That (CyclesNotAt (mega, PinState.High, 600), Is.Zero);
	}

	[Test (Description = "ATmega2560 Table 17-3, COMnC1:0 = 1 in a non-PWM mode: \"Toggle OCnA/OCnB/OCnC on compare match\"; in CTC " +
	                     "mode 4 with OCR3A = 99 and OCR3C = 10, OC3C toggles once every 100 clocks")]
	public void Com3c01TogglesOc3cInCtc ()
	{
		var mega = Timer3 (4, 1, 10);
		Step (mega, 50);
		var edges = 0;
		var last = mega.PortE.GetPinState (5);
		for (var i = 0; i < 1000; i++) {
			Step (mega, 1);
			var now = mega.PortE.GetPinState (5);
			if (now != last) edges++;
			last = now;
		}
		Assert.That (edges, Is.EqualTo (10));
	}

	[TestCase (2, PinState.High, TestName = "Ocr3cAtTopNonInvertingFastPwmIsConstantlyHigh")]
	[TestCase (3, PinState.Low, TestName = "Ocr3cAtTopInvertingFastPwmIsConstantlyLow")]
	[Description ("ATmega2560 Table 17-4 note: \"A special case occurs when OCRnA/OCRnB/OCRnC equals TOP and COMnA1/COMnB1/COMnC1 " +
	              "is set. In this case the compare match is ignored, but the set or clear is done at BOTTOM\": mode 5 (TOP 0x00FF) " +
	              "with OCR3C = 0xFF")]
	public void Ocr3cAtTopInFastPwm (int com, PinState level)
	{
		var mega = Timer3 (5, com, 0xff);
		Step (mega, 300);
		Assert.That (CyclesNotAt (mega, level, 1100), Is.Zero);
	}

	[TestCase (0xff, PinState.High, TestName = "Ocr3cAtTopPhaseCorrectIsContinuouslyHigh")]
	[TestCase (0, PinState.Low, TestName = "Ocr3cAtBottomPhaseCorrectIsContinuouslyLow")]
	[Description ("ATmega2560 17.9.4 and the note of Table 17-5: \"If the OCRnx is set equal to BOTTOM the output will be continuously " +
	              "low and if set equal to TOP the output will be continuously high for non-inverted PWM mode\", for OC3C in mode 1")]
	public void Ocr3cExtremesInPhaseCorrect (int ocr, PinState level)
	{
		var mega = Timer3 (1, 2, ocr);
		Step (mega, 1100);
		Assert.That (CyclesNotAt (mega, level, 1100), Is.Zero);
	}

	[Test (Description = "ATmega2560 17.7: \"The OCRnx Register is double buffered when using any of the twelve Pulse Width Modulation " +
	                     "(PWM) modes\", and in fast PWM the buffer is loaded at TOP (Table 17-2, Update of OCRnx at BOTTOM): OCR3C " +
	                     "written to 20 when the counter is past 20 still clears OC3C at the old value 100 in that period")]
	public void Ocr3cIsBufferedInFastPwm ()
	{
		var mega = Timer3 (5, 2, 100);
		Step (mega, 300);
		while (Read16 (mega, 0x94) != 50) Step (mega, 1);
		Write (mega, 0x9d, 0);
		Write (mega, 0x9c, 20);
		while (Read16 (mega, 0x94) != 90) Step (mega, 1);
		Assert.That (mega.PortE.GetPinState (5), Is.EqualTo (PinState.High), "OCR3C is still 100");
		while (Read16 (mega, 0x94) != 110) Step (mega, 1);
		Assert.That (mega.PortE.GetPinState (5), Is.EqualTo (PinState.Low), "cleared at 100");
		while (Read16 (mega, 0x94) != 10) Step (mega, 1);
		Assert.That (mega.PortE.GetPinState (5), Is.EqualTo (PinState.High), "set at BOTTOM");
		while (Read16 (mega, 0x94) != 30) Step (mega, 1);
		Assert.That (mega.PortE.GetPinState (5), Is.EqualTo (PinState.Low), "the next period clears at 20");
	}

	[Test (Description = "ATmega2560 17.9.3: \"When using fixed TOP values the unused bits are masked to zero when any of the OCRnx " +
	                     "Registers are written\": OCR3C written 0x01FF in mode 5 (8-bit) reads 0x00FF")]
	public void FixedTopMasksOcr3c ()
	{
		var mega = Timer3 (5, 0, 0);
		Write (mega, 0x9d, 0x01);
		Write (mega, 0x9c, 0xff);
		Assert.Multiple (() => {
			Assert.That (mega.Cpu.ReadData (0x9c), Is.EqualTo (0xff));
			Assert.That (mega.Cpu.ReadData (0x9d), Is.Zero);
		});
	}

	[Test (Description = "ATmega2560 17.11.9: \"The FOCnA/FOCnB/FOCnC bits are only active when the WGMn3:0 bits specifies a non-PWM " +
	                     "mode\": FOC3C in fast PWM mode 14 leaves OC3C, in normal mode it toggles it (COM3C1:0 = 1)")]
	public void Foc3cOnlyActsInNonPwmModes ()
	{
		var mega = Timer3 (14, 3, 50);
		Write (mega, 0x91, 0x18);                 // stopped, still mode 14
		var before = mega.PortE.GetPinState (5);
		Write (mega, 0x92, 0x20);                 // FOC3C
		Assert.That (mega.PortE.GetPinState (5), Is.EqualTo (before), "PWM mode: no force");

		var normal = Timer3 (0, 1, 50);
		Write (normal, 0x91, 0);
		Write (normal, 0x92, 0x20);
		Assert.That (normal.PortE.GetPinState (5), Is.EqualTo (PinState.High), "normal mode: toggled from 0");
	}

	[Test (Description = "ATmega2560 17.11.9 TCCRnC: \"Bit 4:0 - Reserved Bits\" (read 0) and FOCnA/B/C \"always read as zero\"")]
	public void Tccr3cReadsZero ()
	{
		var mega = new ArduinoMegaSimulation ();
		foreach (var a in new[] { 0x82, 0x92, 0xa2, 0x122 }) Write (mega, a, 0xff);
		Assert.That (new[] { mega.Data[0x82], mega.Data[0x92], mega.Data[0xa2], mega.Data[0x122] }, Is.All.Zero);
	}

	[Test (Description = "ATmega2560 Table 16-8, mode 3 (Fast PWM, TOP 0xFF): \"Update of OCRx at TOP\", TOV \"Set on MAX\". Figure " +
	                     "17-12 shows \"OCRnx (Update at TOP)\" changing on the clock that takes the counter from TOP to BOTTOM, " +
	                     "the clock that sets TOVn in fast PWM: OCR0A written while TCNT0 holds 0xFF is used from the next BOTTOM")]
	public void Timer0Mode3UpdatesOcr0aOnTheWrapFromTop ()
	{
		var mega = new ArduinoMegaSimulation ();
		Write (mega, 0x47, 200);                  // OCR0A in normal mode
		Write (mega, 0x44, 0x03);                 // WGM01:0 = 3
		Write (mega, 0x45, 1);
		while (mega.Cpu.ReadData (0x46) != 0xff) Step (mega, 1);
		Write (mega, 0x35, 0x07);                 // clear the flags
		Write (mega, 0x47, 10);
		Step (mega, 1);
		Assert.Multiple (() => {
			Assert.That (mega.Cpu.ReadData (0x46), Is.Zero);
			Assert.That (mega.Data[0x35] & 1, Is.EqualTo (1), "TOV0 on the wrap");
		});
		while (mega.Cpu.ReadData (0x46) != 12) Step (mega, 1);
		Assert.That (mega.Data[0x35] & 2, Is.EqualTo (2), "OCF0A at the new 10");
	}

	[Test (Description = "ATmega2560 19.2: \"Note that the DDRB7 controls the direction of the port independent of the COMnx1:0 bit " +
	                     "setting\": with OC0A and OC1C both enabled and set, PB7 is not driven while DDRB7 is 0")]
	public void Ddrb7ControlsTheModulatorOutput ()
	{
		var mega = new ArduinoMegaSimulation ();
		Write (mega, 0x44, 0xc0);                 // COM0A = 3
		Write (mega, 0x80, 0x0c);                 // COM1C = 3
		Write (mega, 0x45, 0x80);                 // FOC0A: OC0A = 1
		Write (mega, 0x82, 0x20);                 // FOC1C: OC1C = 1
		Assert.That (mega.PortB.GetPinState (7), Is.EqualTo (PinState.Input));
		Write (mega, 0x24, 0x80);
		Assert.That (mega.PortB.GetPinState (7), Is.EqualTo (PinState.High), "AND of 1 and 1, PORTB7 = 0");
	}

	[Test (Description = "ATmega2560 17.6: \"The Analog Comparator Output (ACO) can only trigger the Timer/Counter1 ICP - not " +
	                     "Timer/Counter3, 4 or 5\": with ACIC set a rising ACO captures in Timer/Counter1 only")]
	public void ComparatorCapturesInTimer1Only ()
	{
		var mega = new ArduinoMegaSimulation ();
		foreach (var tccrb in new[] { 0x81, 0x91, 0xa1, 0x121 }) Write (mega, tccrb, (1 << 6) | 1); // ICESn, clk/1
		Write (mega, 0x50, 1 << 2);               // ACSR: ACIC
		Step (mega, 100);
		mega.Comparator.Ain0Volts = 1.0;
		Step (mega, 20);
		Assert.Multiple (() => {
			Assert.That (mega.Data[0x36] & 0x20, Is.EqualTo (0x20), "ICF1");
			Assert.That (mega.Data[0x38] & 0x20, Is.Zero, "ICF3");
			Assert.That (mega.Data[0x39] & 0x20, Is.Zero, "ICF4");
			Assert.That (mega.Data[0x3a] & 0x20, Is.Zero, "ICF5");
		});
	}

	[TestCase (0x91, 0x94, TestName = "PsrsyncResetsTimer3Prescaler")]
	[TestCase (0xa1, 0xa4, TestName = "PsrsyncResetsTimer4Prescaler")]
	[Description ("ATmega2560 18.4.1 PSRSYNC: \"When this bit is one, Timer/Counter0, Timer/Counter1, Timer/Counter3, Timer/Counter4 " +
	              "and Timer/Counter5 prescaler will be Reset\"")]
	public void PsrsyncResetsThePrescalerOfTimers3And4 (int tccrb, int tcnt)
	{
		var mega = new ArduinoMegaSimulation ();
		var start = mega.Cpu.Cycles;
		Write (mega, tccrb, 3);                   // clk/64
		Step (mega, 100 - (int)(start % 64));
		Write (mega, 0x43, 1);                    // PSRSYNC
		var reset = mega.Cpu.Cycles;
		var before = mega.Cpu.ReadData ((ushort)tcnt);
		Step (mega, 63);
		Assert.That (mega.Cpu.ReadData ((ushort)tcnt), Is.EqualTo (before), "no count until 64 cycles after the reset");
		Step (mega, 1);
		Assert.That (mega.Cpu.ReadData ((ushort)tcnt), Is.EqualTo (before + 1), $"count at {reset + 64}");
	}

	[Test (Description = "ATmega2560 18.4.1 TSM: \"the value that is written to the PSRASY and PSRSYNC bits is kept, hence keeping " +
	                     "the corresponding prescaler reset signals asserted. This ensures that the corresponding Timer/Counters are " +
	                     "halted\": Timer/Counter5 stands still until TSM is cleared")]
	public void TsmHaltsTimer5 ()
	{
		var mega = new ArduinoMegaSimulation ();
		Write (mega, 0x43, 0x81);                 // TSM, PSRSYNC
		Write (mega, 0x121, 1);
		Step (mega, 50);
		Assert.That (mega.Cpu.ReadData (0x124), Is.Zero);
		Write (mega, 0x43, 0);
		Step (mega, 50);
		Assert.That (mega.Cpu.ReadData (0x124), Is.Not.Zero);
	}
}
