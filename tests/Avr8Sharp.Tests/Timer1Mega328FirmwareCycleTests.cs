using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P chapter 16 (16-bit Timer/Counter1, DS40002061B), the statements that give a clock cycle, pinned with
/// firmware. TCNT1, OCR1x, ICR1, TCCR1A/B/C and TIMSK1 lie in the extended I/O space, so only STS and LDS reach them
/// ("For I/O Registers located in extended I/O map, IN, OUT ... must be replaced with instructions that allow access to
/// extended I/O. Typically LDS and STS"); TIFR1, PORTB, PINB and PORTD are reached by OUT and IN as well. A store
/// writes and a load reads in its second cycle (8.3.1, Figure 8-4): a write in cycle C is in effect from C + 1, an
/// LDS right after it reads in C + 2, a NOP before it moves the read to C + 3.
/// </summary>
[TestFixture]
public class Timer1Mega328FirmwareCycle
{
	// Runs the program on an ATmega328P with ports B and D, the analog comparator and Timer/Counter1; returns r20 to r27
	private static byte[] Run (string body)
	{
		var source = "        rjmp main\n.org 0x68\nmain:\n" + body + "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 2048);
		_ = new GpioPort (cpu, GpioPort.PortBConfig);
		_ = new GpioPort (cpu, GpioPort.PortDConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer1Config);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 300; i++) { decoder.Decode (cpu); cpu.Tick (); }
		return cpu.Mmio.Data[20..28];
	}

	private static string Nops (int n) => string.Concat (Enumerable.Repeat ("        nop\n", n));

	// TCNT1 = value by STS TCNT1H then STS TCNT1L, whose second cycle is C
	private static string WriteTcnt1 (int value) =>
		$"        ldi r17, 0x{value >> 8:x2}\n        ldi r16, 0x{value & 0xff:x2}\n        sts 0x85, r17\n        sts 0x84, r16\n";

	// Four INs of TIFR1 into r20..r23, in the four cycles after the instruction before them
	private const string FourTifr1Ins = "        in r20, 0x16\n        in r21, 0x16\n        in r22, 0x16\n        in r23, 0x16\n";

	[TestCase (0, 0x12ff)]
	[TestCase (1, 0x1300)]
	[TestCase (2, 0x1301)]
	[Description ("16.3: \"When the low byte of a 16-bit register is written by the CPU, the high byte stored in the temporary " +
	              "register, and the low byte written are both copied into the 16-bit register in the same clock cycle. When the " +
	              "low byte of a 16-bit register is read by the CPU, the high byte of the 16-bit register is copied into the " +
	              "temporary register in the same clock cycle as the low byte is read\"; 16.5: \"A CPU write overrides (has " +
	              "priority over) all counter clear or count operations\". TCNT1 = 0x12FE written at clk/1 by STS TCNT1L in cycle C " +
	              "reads 0x12FE + 1 + n by an LDS in C + 2 + n; the LDS of TCNT1H two cycles later gives the high byte of that " +
	              "same cycle (0x12 at n = 0, when the counter already holds 0x1300)")]
	public void Tcnt1WriteAndReadAreWholeInOneCycle (int nops, int expected)
	{
		var r = Run ("        ldi r16, 1\n        sts 0x81, r16\n" + WriteTcnt1 (0x12fe) + Nops (nops) +
		             "        lds r20, 0x84\n        lds r21, 0x85\n");
		Assert.That (r[0] | r[1] << 8, Is.EqualTo (expected));
	}

	[TestCase (0x00fe, 4)]
	[TestCase (0x00ff, 3)]
	[TestCase (0x0100, 0)]
	[Description ("16.7: \"A match will set the Output Compare Flag (OCF1x) at the next timer clock cycle\" (Figure 16-10: OCF1x " +
	              "rises on the clock that takes TCNT1 from OCR1x to OCR1x + 1) and 16.7.2: \"All CPU writes to the TCNT1 Register " +
	              "will block any compare match that occurs in the next timer clock cycle\". OCR1A = 0x100 at clk/1, TCNT1 written " +
	              "in cycle C: 0xFF holds 0xFF in C + 1 and 0x100 in C + 2, so OCF1A reads set by IN from C + 3; 0xFE from C + 4; " +
	              "0x100 itself never (the clock of C + 2, which leaves it, is the blocked one)")]
	public void Ocf1aOnTheClockThatLeavesOcr1aAndTheBlockOfTheWrite (int tcnt, int firstSet)
	{
		var r = Run ("        ldi r16, 1\n        sts 0x89, r16\n        ldi r16, 0\n        sts 0x88, r16\n" +
		             "        ldi r16, 1\n        sts 0x81, r16\n        ldi r16, 0xff\n        out 0x16, r16\n" +
		             WriteTcnt1 (tcnt) + FourTifr1Ins);
		var expected = Enumerable.Range (1, 4).Select (k => (byte)(firstSet != 0 && k >= firstSet ? 2 : 0)).ToArray ();
		Assert.That (r[..4].Select (b => (byte)(b & 2)), Is.EqualTo (expected), "IN TIFR1 in C + 1 .. C + 4");
	}

	[TestCase (0, 0)]
	[TestCase (1, 2)]
	[Description ("Figure 16-10 read by LDS: TCNT1 = 0xFF written in cycle C with OCR1A = 0x100, OCF1A is set by the clock of " +
	              "C + 3; an LDS of TIFR1 reading in C + 2 finds it clear, one reading in C + 3 set")]
	public void Ocf1aReadByLds (int nops, int expected)
	{
		var r = Run ("        ldi r16, 1\n        sts 0x89, r16\n        ldi r16, 0\n        sts 0x88, r16\n" +
		             "        ldi r16, 1\n        sts 0x81, r16\n        ldi r16, 0xff\n        out 0x16, r16\n" +
		             WriteTcnt1 (0xff) + Nops (nops) + "        lds r20, 0x36\n");
		Assert.That (r[0] & 2, Is.EqualTo (expected));
	}

	[TestCase (false, 0, 2, TestName = "Ocf1aClearedByOutLandingWithTheMatchStaysSet")]
	[TestCase (false, 1, 0, TestName = "Ocf1aClearedByOutAfterTheMatch")]
	[TestCase (true, 0, 2, TestName = "Ocf1aClearedByStsLandingWithTheMatchStaysSet")]
	[TestCase (true, 1, 0, TestName = "Ocf1aClearedByStsAfterTheMatch")]
	[Description ("16.11.9: \"OCF1A can be cleared by writing a logic one to its bit location\"; the match of TCNT1 = 0xFF written " +
	              "in C with OCR1A = 0x100 sets OCF1A on the clock of C + 3. Written by OUT in C + 2 (or STS whose second cycle is " +
	              "C + 2) the clear lands at the instant of that clock and comes first (the rule for a write and a clock event at " +
	              "the same instant): OCF1A reads set in C + 3. A cycle later it clears the flag")]
	public void Ocf1aClearAgainstItsMatch (bool sts, int later, int expected)
	{
		var clear = sts ? "        sts 0x36, r18\n" : "        nop\n        out 0x16, r18\n";
		var r = Run ("        ldi r18, 2\n        ldi r16, 1\n        sts 0x89, r16\n        ldi r16, 0\n        sts 0x88, r16\n" +
		             "        ldi r16, 1\n        sts 0x81, r16\n        ldi r16, 0xff\n        out 0x16, r16\n" +
		             WriteTcnt1 (0xff) + Nops (later) + clear + "        in r20, 0x16\n");
		Assert.That (r[0] & 2, Is.EqualTo (expected));
	}

	[TestCase (0x81, 1)]
	[TestCase (0x82, 2)]
	[TestCase (0x83, 3)]
	[Description ("16.7 and 16.3: OCR1A written in normal mode (\"For the Normal and Clear Timer on Compare (CTC) modes of " +
	              "operation, the double buffering is disabled\") by STS OCR1AL in cycle C, its high byte from TEMP (16.3.1, \"the " +
	              "high byte only needs to be written once\"). TCNT1 holds 0x81 in C, 0x82 in C + 1, 0x83 in C + 2: written equal to " +
	              "the value of C + 1 (0x82) the flag comes with the clock of C + 2 that leaves it, equal to that of C + 2 with the " +
	              "clock of C + 3, and equal to that of C (0x81) with the clock of C + 1, at the instant the write lands, which by " +
	              "the rule comes first")]
	public void Ocr1aWrittenAroundTheCountItMatches (int ocr, int firstSet)
	{
		var r = Run ("        ldi r16, 1\n        sts 0x81, r16\n        ldi r16, 0xff\n        out 0x16, r16\n" +
		             $"        ldi r18, 0x{ocr:x2}\n" + WriteTcnt1 (0x80) + "        sts 0x88, r18\n" +
		             "        in r20, 0x16\n        in r21, 0x16\n        in r22, 0x16\n");
		var expected = Enumerable.Range (1, 3).Select (k => (byte)(k >= firstSet ? 2 : 0)).ToArray ();
		Assert.That (r[..3].Select (b => (byte)(b & 2)), Is.EqualTo (expected), "IN TIFR1 in C + 1 .. C + 3");
	}

	[Test (Description = "16.8 and Table 16-1: COM1A1:0 = 1 \"Toggle OC1A/OC1B on Compare Match\"; the OC1A register moves on the " +
	                     "clock that sets OCF1A (Figure 16-10), C + 3 for TCNT1 = 0xFF written in C with OCR1A = 0x100, and PINB " +
	                     "shows the pin from the cycle after (Figure 14-4, as for a PORTB write): IN PINB reads PB1 high from C + 4")]
	public void Oc1aToggleReadsInPinbTheCycleAfterTheMatch ()
	{
		var r = Run ("        ldi r16, 2\n        out 0x04, r16\n        ldi r16, 0x40\n        sts 0x80, r16\n" +
		             "        ldi r16, 1\n        sts 0x89, r16\n        ldi r16, 0\n        sts 0x88, r16\n" +
		             "        ldi r16, 1\n        sts 0x81, r16\n" + WriteTcnt1 (0xff) +
		             "        in r20, 0x03\n        in r21, 0x03\n        in r22, 0x03\n        in r23, 0x03\n");
		Assert.That (r[..4].Select (b => b & 2), Is.EqualTo (new[] { 0, 0, 0, 2 }), "IN PINB in C + 1 .. C + 4");
	}

	[Test (Description = "16.7.1 and 16.11.3: \"When writing a logical one to the FOC1A/FOC1B bit, an immediate compare match is " +
	                     "forced on the Waveform Generation unit\": FOC1A with COM1A1:0 = 3 written by STS TCCR1C in cycle C sets OC1A " +
	                     "at the landing; PINB reads it from C + 2 (Figure 14-4), not in C + 1")]
	public void Foc1aSetsOc1aAtTheLanding ()
	{
		var r = Run ("        ldi r16, 2\n        out 0x04, r16\n        ldi r16, 0xc0\n        sts 0x80, r16\n        ldi r16, 0x80\n" +
		             "        sts 0x82, r16\n        in r20, 0x03\n        in r21, 0x03\n");
		Assert.That (r[..2], Is.EqualTo (new byte[] { 0, 2 }));
	}

	[TestCase (false, false, 6, TestName = "Icp1CaptureByOutPortb")]
	[TestCase (true, false, 6, TestName = "Icp1CaptureByStsPortb")]
	[TestCase (false, true, 10, TestName = "Icp1CaptureByOutPortbWithTheNoiseCanceler")]
	[TestCase (true, true, 10, TestName = "Icp1CaptureByStsPortbWithTheNoiseCanceler")]
	[Description ("16.6.1: \"An Input Capture can be triggered by software by controlling the port of the ICP1 pin\"; ICP1 is " +
	              "\"sampled using the same technique as for the T1 pin\", whose synchroniser and edge detector delay an edge by " +
	              "\"2.5 to 3.5 system clock cycles\" (Figure 17-1), taken as 3; \"when the noise canceler is enabled ... which " +
	              "increases the delay by four system clock cycles\"; 16.6: \"The Input Capture Flag (ICF1) is set at the same " +
	              "system clock as the TCNT1 value is copied into ICR1\". TCNT1 = 0 written in C0, PORTB0 raised by a write in " +
	              "C = C0 + 3 (the pin changes at C + 1): the capture is on C + 4 (C + 8 with ICNC1), ICF1 reads set by IN from " +
	              "that cycle and not the one before, and ICR1 holds the count of that cycle, 6 (10)")]
	public void Icp1CaptureFromTheFirmwaresPortWrite (bool sts, bool icnc, int icr)
	{
		var write = sts ? "        sts 0x25, r18\n" : "        nop\n        out 0x05, r18\n";
		var r = Run ("        ldi r16, 1\n        out 0x04, r16\n" + $"        ldi r16, 0x{(icnc ? 0xc1 : 0x41):x2}\n        sts 0x81, r16\n" +
		             Nops (10) + "        ldi r18, 1\n        ldi r19, 0xff\n" + WriteTcnt1 (0) + "        out 0x16, r19\n" + write +
		             Nops (icnc ? 4 : 0) + FourTifr1Ins + "        lds r24, 0x86\n        lds r25, 0x87\n");
		Assert.Multiple (() => {
			Assert.That (r[..4].Select (b => b & 0x20), Is.EqualTo (new[] { 0, 0, 0, 0x20 }), "ICF1 by IN in the four cycles up to the capture");
			Assert.That (r[4] | r[5] << 8, Is.EqualTo (icr), "ICR1");
		});
	}

	[TestCase (false, 0, 0)]
	[TestCase (false, 1, 0)]
	[TestCase (false, 2, 1)]
	[TestCase (true, 0, 0)]
	[TestCase (true, 1, 0)]
	[TestCase (true, 2, 1)]
	[Description ("Table 16-5, CS12:0 = 7 \"External clock source on T1 pin. Clock on rising edge\" and 16.11.2 \"transitions on " +
	              "the T1 pin will clock the counter even if the pin is configured as an output. This feature allows software " +
	              "control of the counting\": PORTD5 raised by OUT (or STS) in cycle C moves T1 at C + 1, and the \"2.5 to 3.5 " +
	              "system clock cycles\" of Figure 17-1, taken as 3, bring the count on C + 4: an LDS of TCNT1L reading in C + 2 " +
	              "or C + 3 finds 0, one reading in C + 4 finds 1")]
	public void T1EdgeFromTheFirmwaresPortWrite (bool sts, int nops, int expected)
	{
		var write = sts ? "        sts 0x2b, r18\n" : "        nop\n        out 0x0b, r18\n";
		var r = Run ("        ldi r16, 0x20\n        out 0x0a, r16\n        ldi r16, 7\n        sts 0x81, r16\n" + Nops (6) +
		             "        ldi r18, 0x20\n" + write + Nops (nops) + "        lds r20, 0x84\n");
		Assert.That (r[0], Is.EqualTo (expected));
	}

	[TestCase (0, TestName = "Tov1InNormalModeWhenTcnt1BecomesZero")]
	[TestCase (4, TestName = "Tov1InCtcModeFromMaxToZero")]
	[Description ("16.9.1: \"In normal operation the Timer/Counter Overflow Flag (TOV1) will be set in the same timer clock cycle as " +
	              "the TCNT1 becomes zero\"; 16.9.2: \"the TOV1 Flag is set in the same timer clock cycle that the counter counts " +
	              "from MAX to 0x0000\" (mode 4 with OCR1A = 0x10 below the count). TCNT1 = 0xFFFE written in C holds 0xFFFF in " +
	              "C + 2 and 0 in C + 3: TOV1 reads set by IN from C + 3")]
	public void Tov1WhenTheCounterWrapsToZero (int mode)
	{
		var r = Run ("        ldi r16, 0\n        sts 0x89, r16\n        ldi r16, 0x10\n        sts 0x88, r16\n" +
		             $"        ldi r16, 0x{(mode & 0xc) << 1 | 1:x2}\n        sts 0x81, r16\n        ldi r16, 0xff\n        out 0x16, r16\n" +
		             WriteTcnt1 (0xfffe) + FourTifr1Ins);
		Assert.That (r[..4].Select (b => b & 1), Is.EqualTo (new[] { 0, 0, 1, 1 }), "TOV1 by IN in C + 1 .. C + 4");
	}

	// Mode 14 (fast PWM), 10 (phase correct) or 8 (phase and frequency correct) with ICR1 = 0x10 as TOP, started at clk/1,
	// TIFR1 cleared, then TCNT1 = 0x0F written in cycle C
	private static string IcrTopAtTopMinusOne (int mode) =>
		$"        ldi r16, 0x{mode & 3:x2}\n        sts 0x80, r16\n        ldi r16, 0x{(mode & 0xc) << 1:x2}\n        sts 0x81, r16\n" +
		"        ldi r17, 0\n        ldi r16, 0x10\n        sts 0x87, r17\n        sts 0x86, r16\n" +
		$"        ldi r16, 0x{(mode & 0xc) << 1 | 1:x2}\n        sts 0x81, r16\n        ldi r16, 0xff\n        out 0x16, r16\n" +
		WriteTcnt1 (0x0f);

	[Test (Description = "16.9.3: \"The counter is then cleared at the following timer clock cycle\"; \"The Timer/Counter Overflow " +
	                     "Flag (TOV1) is set each time the counter reaches TOP. In addition the OC1A or ICF1 Flag is set at the same " +
	                     "timer clock cycle as TOV1 is set\"; Figure 16-12 (FPWM): TOV1 and ICF1 rise on the clock from TOP to " +
	                     "BOTTOM. Mode 14, ICR1 = 0x10, TCNT1 = 0x0F written in C: TOP in C + 2, BOTTOM and both flags in C + 3")]
	public void FastPwmTopFigure16_12 ()
	{
		var flags = Run (IcrTopAtTopMinusOne (14) + FourTifr1Ins);
		var counts = new int[3];
		for (var n = 0; n < 3; n++) counts[n] = Run (IcrTopAtTopMinusOne (14) + Nops (n) + "        lds r20, 0x84\n")[0];
		Assert.Multiple (() => {
			Assert.That (flags[..4].Select (b => b & 0x21), Is.EqualTo (new[] { 0, 0, 0x21, 0x21 }), "TOV1 and ICF1 by IN in C + 1 .. C + 4");
			Assert.That (counts, Is.EqualTo (new[] { 0x10, 0, 1 }), "TCNT1 by LDS in C + 2 .. C + 4");
		});
	}

	[TestCase (10, TestName = "PhaseCorrectTopAndBottomFigure16_12")]
	[TestCase (8, TestName = "PhaseFrequencyCorrectTopAndBottomFigure16_12")]
	[Description ("16.9.4 and 16.9.5: \"The TCNT1 value will be equal to TOP for one timer clock cycle\"; the ICF1 Flag is set at " +
	              "TOP and \"The Timer/Counter Overflow Flag (TOV1) is set each time the counter reaches BOTTOM\" (TOV1 \"set at the " +
	              "same timer clock cycle as the OCR1x Registers are updated with the double buffer value (at BOTTOM)\"); Figure " +
	              "16-12 (PC and PFC PWM) and its renaming for BOTTOM. ICR1 = 0x10, TCNT1 = 0x0F written in C counting up: TOP in " +
	              "C + 2, ICF1 with the clock of C + 3 that leaves it; down to 0 in C + 18, TOV1 with the clock of C + 19")]
	public void DualSlopeTopAndBottom (int mode)
	{
		var r = Run (IcrTopAtTopMinusOne (mode) + FourTifr1Ins + Nops (13) + "        in r24, 0x16\n        in r25, 0x16\n");
		var counts = new int[3];
		for (var n = 0; n < 3; n++) counts[n] = Run (IcrTopAtTopMinusOne (mode) + Nops (n) + "        lds r20, 0x84\n")[0];
		Assert.Multiple (() => {
			Assert.That (r[..4].Select (b => b & 0x21), Is.EqualTo (new[] { 0, 0, 0x20, 0x20 }), "ICF1 by IN in C + 1 .. C + 4");
			Assert.That (r[4..6].Select (b => b & 1), Is.EqualTo (new[] { 0, 1 }), "TOV1 by IN in C + 18 and C + 19");
			Assert.That (counts, Is.EqualTo (new[] { 0x10, 0x0f, 0x0e }), "TCNT1 by LDS in C + 2 .. C + 4");
		});
	}
}
