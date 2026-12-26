using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P chapter 16 (DS40002061B) on Timer/Counter1 itself, where the ledger cited a Timer/Counter0 test or none:
/// the noise canceler sample by sample and with the prescaler, an ICP1 pulse of one cycle, the edge on T1 that is on its
/// way when the clock select lands, TSM with T1, the OC1x register set while the pin is an input, and the count with and
/// without COM1x. Firmware; TCNT1 and TCCR1x are reached by STS and LDS only, PORTB, PORTD, TIFR1 and GTCCR by OUT and IN.
/// </summary>
[TestFixture]
public class Timer1Mega328InputsAndOutputRegister
{
	private static byte[] Run (string body)
	{
		var source = "        rjmp main\n.org 0x68\nmain:\n" + body + "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 2048);
		_ = new GpioPort (cpu, GpioPort.PortBConfig);
		_ = new GpioPort (cpu, GpioPort.PortDConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer1Config);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 400; i++) { decoder.Decode (cpu); cpu.Tick (); }
		return cpu.Mmio.Data[20..28];
	}

	private static string Nops (int n) => string.Concat (Enumerable.Repeat ("        nop\n", n));

	// ICP1 = PB0 an output, TCCR1B as given, TCNT1 = 0 written by STS in C0 and TIFR1 cleared by OUT in C0 + 1; r18 = 1
	private static string CaptureSetup (int tccr1b) =>
		$"        ldi r16, 1\n        out 0x04, r16\n        ldi r16, 0x{tccr1b:x2}\n        sts 0x81, r16\n" + Nops (10) +
		"        ldi r18, 1\n        ldi r19, 0xff\n        ldi r17, 0\n        sts 0x85, r17\n        sts 0x84, r17\n        out 0x16, r19\n";

	[TestCase (3, false, 0)]
	[TestCase (4, true, 9)]
	[Description ("16.6.2: \"The noise canceler input is monitored over four samples, and all four must be equal for changing the " +
	              "output that in turn is used by the edge detector\"; 16.11.2: \"The filter function requires four successive equal " +
	              "valued samples of the ICP1 pin for changing its output\". PORTB0 written high by OUT in C = C0 + 2 and low again " +
	              "by OUT in C + w: ICP1 high for the w cycles C + 1 .. C + w. Three samples change nothing; four capture, on C + 8 " +
	              "as a lasting edge would (ICR1 = 9)")]
	public void NoiseCancelerNeedsFourEqualSamples (int width, bool captured, int icr)
	{
		var r = Run (CaptureSetup (0xc1) + "        out 0x05, r18\n" + Nops (width - 1) + "        out 0x05, r17\n" + Nops (20) +
		             "        in r20, 0x16\n        lds r21, 0x86\n        lds r22, 0x87\n");
		Assert.Multiple (() => {
			Assert.That (r[0] & 0x20, Is.EqualTo (captured ? 0x20 : 0), "ICF1");
			if (captured) Assert.That (r[1] | r[2] << 8, Is.EqualTo (icr), "ICR1");
		});
	}

	[TestCase (0x42, 3, TestName = "Icp1AtClk8CapturesThreeCyclesAfterTheEdge")]
	[TestCase (0xc2, 7, TestName = "NoiseCancelerAtClk8AddsFourSystemClockCycles")]
	[Description ("16.6.2: \"The noise canceler uses the system clock and is therefore not affected by the prescaler\": with " +
	              "clk_I/O/8 selected, ICP1 raised by OUT in C captures on C + 4, and with ICNC1 on C + 8, four system clock cycles " +
	              "later and not four timer clocks: ICF1 reads clear by IN in the cycle before and set in the cycle of the capture")]
	public void NoiseCancelerIsNotPrescaled (int tccr1b, int before)
	{
		var r = Run (CaptureSetup (tccr1b) + "        out 0x05, r18\n" + Nops (before - 1) + "        in r20, 0x16\n        in r21, 0x16\n");
		Assert.That (new[] { r[0] & 0x20, r[1] & 0x20 }, Is.EqualTo (new[] { 0, 0x20 }));
	}

	[TestCase (0x41, 3, TestName = "OneCyclePulseOnIcp1CapturesItsRisingEdge")]
	[TestCase (0x01, 4, TestName = "OneCyclePulseOnIcp1CapturesItsFallingEdge")]
	[Description ("16.6.1: ICP1 is \"sampled using the same technique as for the T1 pin\", and the T1 pin \"is sampled once every " +
	              "system clock cycle by the pin synchronization logic\" (17.3): a pulse made by OUT PORTB in C and OUT in C + 1 holds " +
	              "the pin high for the one cycle C + 1, which a sample sees. The rising edge captures on C + 4, the falling on C + 5")]
	public void OneCyclePulseOnIcp1IsSampled (int tccr1b, int before)
	{
		var r = Run (CaptureSetup (tccr1b) + "        out 0x05, r18\n        out 0x05, r17\n" + Nops (before - 2) +
		             "        in r20, 0x16\n        in r21, 0x16\n");
		Assert.That (new[] { r[0] & 0x20, r[1] & 0x20 }, Is.EqualTo (new[] { 0, 0x20 }));
	}

	[TestCase (2, 1)]
	[TestCase (3, 1)]
	[TestCase (4, 0)]
	[TestCase (5, 0)]
	[Description ("17.3: \"The T1/T0 pin is sampled once every system clock cycle by the pin synchronization logic. The synchronized " +
	              "(sampled) signal is then passed through the edge detector\", whose output the clock select logic takes; Table " +
	              "16-5, CS12:0 = 7. T1 raised by OUT PORTD in cycle C reaches the counter at C + 4 (\"2.5 to 3.5\", taken as 3), with " +
	              "TCCR1B = 0 until STS TCCR1B = 7 in cycle C + k. Landing at C + 3 or at C + 4, the instant the edge arrives, which " +
	              "it comes before, the selection takes the edge; landing after it, it does not")]
	public void T1EdgeOnItsWayWhenTheClockSelectLands (int k, int counted)
	{
		var r = Run ("        ldi r16, 0x20\n        out 0x0a, r16\n" + Nops (6) + "        ldi r18, 0x20\n        ldi r19, 7\n" +
		             "        out 0x0b, r18\n" + Nops (k - 2) + "        sts 0x81, r19\n" + Nops (10) + "        lds r20, 0x84\n");
		Assert.That (r[0], Is.EqualTo (counted));
	}

	[Test (Description = "17.4.1 TSM: \"the value that is written to the PSRASY and PSRSYNC bits is kept, hence keeping the " +
	                     "corresponding prescaler reset signals asserted. This ensures that the corresponding Timer/Counters are " +
	                     "halted\": Timer/Counter1 clocked from T1 (CS12:0 = 7) counts no T1 edge while TSM holds PSRSYNC, and counts " +
	                     "again once GTCCR is written 0")]
	public void TsmHaltsTimer1ClockedFromT1 ()
	{
		var r = Run ("        ldi r16, 0x20\n        out 0x0a, r16\n        ldi r16, 0x81\n        out 0x23, r16\n        ldi r16, 7\n" +
		             "        sts 0x81, r16\n        ldi r18, 0x20\n        ldi r17, 0\n" + Nops (4) +
		             "        out 0x0b, r18\n" + Nops (6) + "        out 0x0b, r17\n" + Nops (6) + "        out 0x0b, r18\n" + Nops (6) +
		             "        lds r20, 0x84\n        out 0x23, r17\n        out 0x0b, r17\n" + Nops (6) + "        out 0x0b, r18\n" + Nops (6) +
		             "        lds r21, 0x84\n");
		Assert.That (r[..2], Is.EqualTo (new byte[] { 0, 1 }), "halted, then counting");
	}

	[Test (Description = "16.8: \"The design of the Output Compare pin logic allows initialization of the OC1x state before the " +
	                     "output is enabled\"; 16.7.3: \"The setup of the OC1x should be performed before setting the Data Direction " +
	                     "Register for the port pin to output. The easiest way of setting the OC1x value is to use the Force Output " +
	                     "Compare (FOC1x) strobe bits in Normal mode\". FOC1A with COM1A1:0 = 3 while DDRB1 = 0: PB1 is an input, " +
	                     "PINB1 reads 0; DDRB1 written 1, PB1 drives the OC1A register, 1")]
	public void Oc1aSetWhileThePinIsAnInputShowsWhenItIsAnOutput ()
	{
		var r = Run ("        ldi r16, 0xc0\n        sts 0x80, r16\n        ldi r16, 0x80\n        sts 0x82, r16\n        nop\n" +
		             "        in r20, 0x03\n        ldi r16, 2\n        out 0x04, r16\n        nop\n        in r21, 0x03\n");
		Assert.That (r[..2].Select (b => b & 2), Is.EqualTo (new[] { 0, 2 }));
	}

	[TestCase (1)]
	[TestCase (4)]
	[TestCase (5)]
	[TestCase (9)]
	[TestCase (11)]
	[TestCase (15)]
	[Description ("16.9: \"The Compare Output mode bits do not affect the counting sequence, while the Waveform Generation mode bits " +
	              "do\": in each mode, with OCR1A = 0x30 and OCR1B = 0x10, TCNT1 read by LDS at the same cycles of a run with " +
	              "COM1A1:0 = 1 and COM1B1:0 = 3 and of one with both 0 gives the same counts")]
	public void CompareOutputModeLeavesTheCountOfTimer1 (int mode)
	{
		string Program (int com) =>
			"        ldi r16, 0\n        sts 0x89, r16\n        ldi r16, 0x30\n        sts 0x88, r16\n        ldi r16, 0x10\n        sts 0x8a, r16\n" +
			"        ldi r16, 6\n        out 0x04, r16\n" +
			$"        ldi r16, 0x{com | mode & 3:x2}\n        sts 0x80, r16\n        ldi r16, 0x{(mode & 0xc) << 1 | 1:x2}\n        sts 0x81, r16\n" +
			string.Concat (Enumerable.Range (20, 8).Select (reg => $"        lds r{reg}, 0x84\n" + Nops (11)));
		var with = Run (Program (0x70));
		var without = Run (Program (0));
		Assert.Multiple (() => {
			Assert.That (with, Is.EqualTo (without));
			Assert.That (with.Distinct ().Count (), Is.GreaterThan (4), "the counter moved");
		});
	}
}
