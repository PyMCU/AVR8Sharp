using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P chapter 16 (DS40002061B), statements of Timer/Counter1 whose ledger citations did not pin them: OCR1x read
/// without TEMP, an access to another 16-bit register between the two bytes, the input capture disconnected while ICR1
/// is TOP, OCF1A at TOP in the modes with OCR1A as TOP, the block of a TCNT1 write on both compare units, OCR1x changed
/// only by a write, and the double buffering in each of the twelve PWM modes. Firmware: TCNT1, OCR1x, ICR1 and TCCR1x by
/// STS and LDS, TIFR1 and PORTB by OUT and IN.
/// </summary>
[TestFixture]
public class Timer1Mega328TempBufferAndTopFlag
{
	private static byte[] Run (string body)
	{
		var source = "        rjmp main\n.org 0x68\nmain:\n" + body + "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 2048);
		_ = new GpioPort (cpu, GpioPort.PortBConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer1Config);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 300; i++) { decoder.Decode (cpu); cpu.Tick (); }
		return cpu.Mmio.Data[20..28];
	}

	private static string Nops (int n) => string.Concat (Enumerable.Repeat ("        nop\n", n));

	// A 16-bit register written high byte first by STS
	private static string Write16 (int low, int value) =>
		$"        ldi r17, 0x{value >> 8:x2}\n        ldi r16, 0x{value & 0xff:x2}\n        sts 0x{low + 1:x2}, r17\n        sts 0x{low:x2}, r16\n";

	// TCCR1A and TCCR1B for WGM13:0 = mode, with CS12:0 = cs and the other TCCR1B bits given
	private static string Mode (int mode, int cs, int tccr1b = 0) =>
		$"        ldi r16, 0x{mode & 3:x2}\n        sts 0x80, r16\n        ldi r16, 0x{(mode & 0xc) << 1 | cs | tccr1b:x2}\n        sts 0x81, r16\n";

	private const string FourTifr1Ins = "        in r20, 0x16\n        in r21, 0x16\n        in r22, 0x16\n        in r23, 0x16\n";

	[Test (Description = "16.3: \"Not all 16-bit accesses uses the temporary register for the high byte. Reading the OCR1A/B 16-bit " +
	                     "registers does not involve using the temporary register\"; 16.7: \"OCR1x is not read via the high byte " +
	                     "temporary register (TEMP)\". OCR1A = 0x1234 and OCR1B = 0x5678, then TEMP = 0x9A by STS TCNT1H: LDS OCR1AH " +
	                     "reads 0x12 and LDS OCR1BH 0x56, while LDS ICR1H, which is read through TEMP (16.6), reads 0x9A")]
	public void Ocr1xHighByteIsNotReadThroughTemp ()
	{
		var r = Run (Write16 (0x88, 0x1234) + Write16 (0x8a, 0x5678) + "        ldi r16, 0x9a\n        sts 0x85, r16\n" +
		             "        lds r20, 0x89\n        lds r21, 0x8b\n        lds r22, 0x87\n");
		Assert.That (r[..3], Is.EqualTo (new byte[] { 0x12, 0x56, 0x9a }));
	}

	[TestCase ("", 0x1234, TestName = "Tcnt1WriteWithNothingBetweenTheBytes")]
	[TestCase ("        lds r18, 0x86\n", 0x0034, TestName = "Icr1lReadBetweenTheBytesOfATcnt1Write")]
	[TestCase ("        ldi r18, 0x56\n        sts 0x8b, r18\n", 0x5634, TestName = "Ocr1bhWriteBetweenTheBytesOfATcnt1Write")]
	[Description ("16.3: \"If an interrupt occurs between the two instructions accessing the 16-bit register, and the interrupt " +
	              "code updates the temporary register by accessing the same or any other of the 16-bit Timer Registers, then the " +
	              "result of the access outside the interrupt will be corrupted\". STS TCNT1H = 0x12, an access to another 16-bit " +
	              "register (LDS ICR1L, ICR1 = 0, or STS OCR1BH = 0x56), STS TCNT1L = 0x34, the timer stopped: TCNT1 takes the high " +
	              "byte the other access left in TEMP")]
	public void AccessToAnotherSixteenBitRegisterBetweenTheBytes (string between, int expected)
	{
		var r = Run ("        ldi r16, 0x12\n        sts 0x85, r16\n" + between + "        ldi r16, 0x34\n        sts 0x84, r16\n" +
		             "        lds r20, 0x84\n        lds r21, 0x85\n");
		Assert.That (r[0] | r[1] << 8, Is.EqualTo (expected));
	}

	[TestCase (12, false)]
	[TestCase (14, false)]
	[TestCase (8, false)]
	[TestCase (10, false)]
	[TestCase (0, true)]
	[Description ("16.6.1: \"the input of the noise canceler and edge detector is always enabled unless the Timer/Counter is set " +
	              "in a Waveform Generation mode that uses ICR1 to define TOP\"; 16.11.2: \"When the ICR1 is used as TOP value ... " +
	              "the ICP1 is disconnected and consequently the Input Capture function is disabled\". ICR1 = 0x4000, ICES1, clk/1, " +
	              "ICP1 (PB0) raised by OUT: ten cycles later ICF1 reads clear and ICR1 still 0x4000 in modes 12, 14, 8 and 10; in " +
	              "mode 0 the same edge captures")]
	public void Icp1IsDisconnectedWhileIcr1IsTop (int mode, bool captures)
	{
		var r = Run ("        ldi r16, 1\n        out 0x04, r16\n" + Mode (mode, 0) + Write16 (0x86, 0x4000) + Mode (mode, 1, 0x40) +
		             "        ldi r16, 0xff\n        out 0x16, r16\n        ldi r18, 1\n        out 0x05, r18\n" + Nops (10) +
		             "        in r20, 0x16\n        lds r21, 0x86\n        lds r22, 0x87\n");
		Assert.Multiple (() => {
			Assert.That (r[0] & 0x20, Is.EqualTo (captures ? 0x20 : 0), "ICF1");
			if (!captures) Assert.That (r[1] | r[2] << 8, Is.EqualTo (0x4000), "ICR1");
		});
	}

	[TestCase (15, 0x03, TestName = "FastPwmMode15Ocf1aWithTov1AtTop")]
	[TestCase (11, 0x02, TestName = "PhaseCorrectMode11Ocf1aAtTop")]
	[TestCase (9, 0x02, TestName = "PhaseFrequencyCorrectMode9Ocf1aAtTop")]
	[Description ("16.9.3: \"The Timer/Counter Overflow Flag (TOV1) is set each time the counter reaches TOP. In addition the OC1A " +
	              "or ICF1 Flag is set at the same timer clock cycle as TOV1 is set when either OCR1A or ICR1 is used for defining " +
	              "the TOP value\"; 16.9.4: \"When either OCR1A or ICR1 is used for defining the TOP value, the OC1A or ICF1 Flag is " +
	              "set accordingly at the same timer clock cycle as the OCR1x Registers are updated with the double buffer value " +
	              "(at TOP)\"; Figure 16-12. OCR1A = 0x10 as TOP, clk/1, TCNT1 = 0x0F written by STS in C: TOP in C + 2, OCF1A (with " +
	              "TOV1 in mode 15, without it in the dual-slope modes) read by IN from C + 3, not in C + 2")]
	public void Ocf1aAtTopWhenOcr1aIsTop (int mode, int flags)
	{
		var r = Run (Write16 (0x88, 0x10) + Mode (mode, 1) + "        ldi r16, 0xff\n        out 0x16, r16\n" + Write16 (0x84, 0x0f) +
		             FourTifr1Ins);
		Assert.That (r[..4].Select (b => b & 0x03), Is.EqualTo (new[] { 0, 0, flags, flags }), "TOV1 and OCF1A by IN in C + 1 .. C + 4");
	}

	[TestCase (0x00ff, 3)]
	[TestCase (0x0100, 0)]
	[TestCase (0x00fe, 4)]
	[Description ("16.11.4: \"Modifying the counter (TCNT1) while the counter is running introduces a risk of missing a Compare " +
	              "Match between TCNT1 and one of the OCR1x Registers. Writing to the TCNT1 Register blocks (removes) the Compare " +
	              "Match on the following timer clock for all compare units\"; 16.7.2. OCR1A = OCR1B = 0x100 in normal mode at " +
	              "clk/1, TCNT1 written by STS in C: 0xFF sets OCF1A and OCF1B together from C + 3 (IN TIFR1), 0xFE from C + 4, " +
	              "0x100 neither")]
	public void Tcnt1WriteBlocksBothCompareUnits (int tcnt, int firstSet)
	{
		var r = Run ("        ldi r16, 1\n        sts 0x89, r16\n        sts 0x8b, r16\n        ldi r16, 0\n        sts 0x88, r16\n" +
		             "        sts 0x8a, r16\n" + Mode (0, 1) + "        ldi r16, 0xff\n        out 0x16, r16\n" + Write16 (0x84, tcnt) +
		             FourTifr1Ins);
		var expected = Enumerable.Range (1, 4).Select (k => firstSet != 0 && k >= firstSet ? 6 : 0).ToArray ();
		Assert.That (r[..4].Select (b => b & 6), Is.EqualTo (expected), "OCF1A and OCF1B by IN in C + 1 .. C + 4");
	}

	[TestCase (0)]
	[TestCase (14)]
	[TestCase (15)]
	[TestCase (10)]
	[Description ("16.7: \"The content of the OCR1x (Buffer or Compare) Register is only changed by a write operation (the " +
	              "Timer/Counter does not update this register automatically as the TCNT1 and ICR1 Register)\". OCR1A = 0x10, " +
	              "OCR1B = 7 (ICR1 = 0x10 where it is TOP), the timer run at clk/1 through matches and several TOPs: LDS reads " +
	              "OCR1A and OCR1B as written while TCNT1 has moved")]
	public void Ocr1xIsChangedOnlyByAWrite (int mode)
	{
		var r = Run (Write16 (0x88, 0x10) + Mode (mode, 0) + Write16 (0x86, 0x10) + Write16 (0x8a, 0x07) + Mode (mode, 1) + Nops (70) +
		             "        lds r20, 0x88\n        lds r21, 0x89\n        lds r22, 0x8a\n        lds r23, 0x8b\n" +
		             "        lds r24, 0x84\n        lds r25, 0x85\n");
		Assert.Multiple (() => {
			Assert.That (r[0] | r[1] << 8, Is.EqualTo (0x10), "OCR1A");
			Assert.That (r[2] | r[3] << 8, Is.EqualTo (0x07), "OCR1B");
			Assert.That (r[4] | r[5] << 8, Is.Not.Zero, "TCNT1 moved");
		});
	}

	[TestCase (1, true)]
	[TestCase (2, true)]
	[TestCase (3, true)]
	[TestCase (5, true)]
	[TestCase (6, true)]
	[TestCase (7, true)]
	[TestCase (8, true)]
	[TestCase (9, true)]
	[TestCase (10, true)]
	[TestCase (11, true)]
	[TestCase (14, true)]
	[TestCase (15, true)]
	[TestCase (0, false)]
	[TestCase (4, false)]
	[TestCase (12, false)]
	[Description ("16.7: \"The OCR1x Register is double buffered when using any of the twelve Pulse Width Modulation (PWM) modes. " +
	              "For the Normal and Clear Timer on Compare (CTC) modes of operation, the double buffering is disabled\". TOP = " +
	              "0x200 (OCR1A or ICR1) or fixed, OCR1B = 0 from reset, TCNT1 = 0x20 written with the timer stopped, OCR1B = 0x24 " +
	              "written, then clk/1: the count passes 0x24 with no OCF1B in the twelve PWM modes, where the write went to the " +
	              "buffer, and sets OCF1B in modes 0, 4 and 12")]
	public void Ocr1bIsBufferedInTheTwelvePwmModes (int mode, bool buffered)
	{
		var r = Run (Write16 (0x88, 0x200) + Mode (mode, 0) + Write16 (0x86, 0x200) + Write16 (0x84, 0x20) + Write16 (0x8a, 0x24) +
		             "        ldi r16, 0xff\n        out 0x16, r16\n" + Mode (mode, 1) + Nops (15) +
		             "        in r20, 0x16\n        lds r21, 0x84\n        lds r22, 0x85\n");
		Assert.Multiple (() => {
			Assert.That (r[1] | r[2] << 8, Is.InRange (0x26, 0x40), "the count passed 0x24 counting up");
			Assert.That (r[0] & 4, Is.EqualTo (buffered ? 0 : 4), "OCF1B");
		});
	}
}
