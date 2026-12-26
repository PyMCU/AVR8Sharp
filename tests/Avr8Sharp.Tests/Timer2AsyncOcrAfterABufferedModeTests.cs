using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// OCR2A and OCR2B of an asynchronous Timer/Counter2 (AS2 = 1, clocked from TOSC1) after the timer leaves a buffered
/// mode, ATmega328P (18.5, 18.9, 18.11.8) and ATmega2560 (20.5, 20.8, 20.10.6). Every write to TCCR2A, TCCR2B and OCR2x
/// goes through the temporary register of 18.9 ("latched after two positive edges on TOSC1"), and the firmware waits
/// for its update busy flag (TCR2AUB, TCR2BUB, OCR2AUB, OCR2BUB) to clear before it goes on, as 18.9 advises.
/// </summary>
[TestFixture]
public class Timer2AsyncOcrAfterABufferedMode
{
	const int TIFR2 = 0x37, TCCR2A = 0xb0, TCCR2B = 0xb1, TCNT2 = 0xb2, OCR2A = 0xb3, OCR2B = 0xb4, ASSR = 0xb6;

	private static string Sts (int address, int value) => $"        ldi r16, 0x{value:x2}\n        sts 0x{address:x2}, r16\n";

	private static int _label;

	// Polls ASSR until the busy flag clears
	private static string Latched (int busy)
	{
		var label = $"u{System.Threading.Interlocked.Increment (ref _label)}";
		return $"{label}:  lds r17, 0xb6\n        andi r17, 0x{busy:x2}\n        brne {label}\n";
	}

	// Polls TCNT2 until it reads at least the value
	private static string Until (int value)
	{
		var label = $"c{System.Threading.Interlocked.Increment (ref _label)}";
		return $"{label}:  lds r17, 0xb2\n        cpi r17, {value}\n        brlo {label}\n";
	}

	// Runs the program to its end and returns the registers r20 to r27
	private static byte[] Run (bool mega, string body)
	{
		var source = "        rjmp main\n.org 0x200\nmain:\n" + body + "        ldi r31, 1\nhang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 8192);
		_ = new TimerPeripheral (cpu, mega ? TimerPeripheral.Mega2560Timer2Config : TimerPeripheral.Timer2Config);
		var decoder = new NativeLutDecoder ();
		while (cpu.Mmio.Data[31] == 0 && cpu.Cycles < 200_000) { decoder.Decode (cpu); cpu.Tick (); }
		Assert.That (cpu.Mmio.Data[31], Is.EqualTo (1), "the program ran to its end");
		return cpu.Mmio.Data.Skip (20).Take (8).ToArray ();
	}

	private static (int Ocr, int Busy, int Flag) Channel (char channel) => channel == 'A' ? (OCR2A, 0x08, 2) : (OCR2B, 0x04, 4);

	// AS2, then OCR2x = 10 written in fast PWM mode 3 (buffered) or in normal mode, the timer stopped; then normal mode,
	// OCR2x read by LDS into r20, the timer started at TOSC1/1; TIFR2 read by IN into r21 once TCNT2 reads 5 (r22), and
	// into r23 once TCNT2 reads 12 (r24)
	private static byte[] Program (bool mega, char channel, bool buffered, int rewrite = -1)
	{
		var (ocr, busy, _) = Channel (channel);
		var body = Sts (ASSR, 0x20) +
		           (buffered ? Sts (TCCR2A, 0x03) + Latched (0x02) : "") +
		           Sts (ocr, 10) + Latched (busy) +
		           (buffered ? Sts (TCCR2A, 0x00) + Latched (0x02) : "") +
		           (rewrite >= 0 ? Sts (ocr, rewrite) + Latched (busy) : "") +
		           $"        lds r20, 0x{ocr:x2}\n" +
		           Sts (TCCR2B, 0x01) + Latched (0x01) +
		           Until (5) + "        in r21, 0x17\n        lds r22, 0xb2\n" +
		           Until (12) + "        in r23, 0x17\n        lds r24, 0xb2\n" +
		           Until (25) + "        in r25, 0x17\n        lds r26, 0xb2\n";
		return Run (mega, body);
	}

	[TestCase (false, 'A', TestName = "Mega328Ocr2aWrittenInNormalModeIsComparedAtTheLatchedValue")]
	[TestCase (false, 'B', TestName = "Mega328Ocr2bWrittenInNormalModeIsComparedAtTheLatchedValue")]
	[TestCase (true, 'A', TestName = "Mega2560Ocr2aWrittenInNormalModeIsComparedAtTheLatchedValue")]
	[TestCase (true, 'B', TestName = "Mega2560Ocr2bWrittenInNormalModeIsComparedAtTheLatchedValue")]
	[Description ("18.5 / 20.5: \"For the Normal and Clear Timer on Compare (CTC) modes of operation, the double buffering is disabled " +
	              "... if double buffering is disabled the CPU will access the OCR2x directly\", with 18.9 / 20.8 \"latched after two " +
	              "positive edges on TOSC1\" and 18.11.8 / 20.10.6 OCR2xUB. Control: AS2 = 1, OCR2x = 10 written in normal mode and " +
	              "OCR2xUB waited for, the timer started from TOSC1: LDS reads 10, OCF2x reads clear by IN once TCNT2 reads 5, set " +
	              "once it reads 12")]
	public void OcrWrittenInNormalModeIsComparedAtTheLatchedValue (bool mega, char channel)
	{
		var r = Program (mega, channel, false);
		var flag = Channel (channel).Flag;
		Assert.Multiple (() => {
			Assert.That (r[0], Is.EqualTo (10), "OCR2x read back");
			Assert.That ((r[2], r[1] & flag), Is.EqualTo (((byte)5, 0)), "no OCF2x at TCNT2 = 5");
			Assert.That ((r[4], r[3] & flag), Is.EqualTo (((byte)12, flag)), "OCF2x by TCNT2 = 12");
		});
	}

	[TestCase (false, 'A', TestName = "Mega328Ocr2aWrittenAfterLeavingFastPwmIsComparedAtTheLatchedValue")]
	[TestCase (false, 'B', TestName = "Mega328Ocr2bWrittenAfterLeavingFastPwmIsComparedAtTheLatchedValue")]
	[TestCase (true, 'A', TestName = "Mega2560Ocr2aWrittenAfterLeavingFastPwmIsComparedAtTheLatchedValue")]
	[TestCase (true, 'B', TestName = "Mega2560Ocr2bWrittenAfterLeavingFastPwmIsComparedAtTheLatchedValue")]
	[Description ("18.5 / 20.5: \"if double buffering is disabled the CPU will access the OCR2x directly\", after the timer leaves a " +
	              "buffered mode. AS2 = 1; OCR2x = 10 written in fast PWM mode 3 with the timer stopped (to the buffer, which no " +
	              "update point empties) and OCR2xUB waited for; TCCR2A = 0 (normal mode) and TCR2AUB waited for; then OCR2x = 20 " +
	              "written and OCR2xUB waited for, and the timer started from TOSC1. LDS reads 20 (the temporary register, 18.11.8); " +
	              "OCF2x reads clear by IN once TCNT2 reads 5 and 12, and set once it reads 25: the direct write is the value " +
	              "compared, and the 10 left in the buffer plays no part")]
	public void OcrWrittenAfterLeavingABufferedModeIsComparedAtTheLatchedValue (bool mega, char channel)
	{
		var r = Program (mega, channel, true, 20);
		var flag = Channel (channel).Flag;
		Assert.Multiple (() => {
			Assert.That (r[0], Is.EqualTo (20), "OCR2x read back");
			Assert.That ((r[2], r[1] & flag), Is.EqualTo (((byte)5, 0)), "no OCF2x at TCNT2 = 5");
			Assert.That ((r[4], r[3] & flag), Is.EqualTo (((byte)12, 0)), "no OCF2x at TCNT2 = 12");
			Assert.That ((r[6], r[5] & flag), Is.EqualTo (((byte)25, flag)), "OCF2x by TCNT2 = 25");
		});
	}

	[TestCase (false, 'A', TestName = "Mega328Ocr2aWrittenInFastPwmReadsTheTemporaryRegisterInNormalMode")]
	[TestCase (false, 'B', TestName = "Mega328Ocr2bWrittenInFastPwmReadsTheTemporaryRegisterInNormalMode")]
	[TestCase (true, 'A', TestName = "Mega2560Ocr2aWrittenInFastPwmReadsTheTemporaryRegisterInNormalMode")]
	[TestCase (true, 'B', TestName = "Mega2560Ocr2bWrittenInFastPwmReadsTheTemporaryRegisterInNormalMode")]
	[Description ("18.11.8 / 20.10.6: \"When reading OCR2A, OCR2B, TCCR2A and TCCR2B the value in the temporary storage register is " +
	              "read\". AS2 = 1; OCR2x = 10 written in fast PWM mode 3 with the timer stopped and OCR2xUB waited for; TCCR2A = 0 " +
	              "and TCR2AUB waited for: LDS of OCR2x in normal mode reads 10. Which value the comparator then uses, the 10 latched " +
	              "into the buffer or the OCR2x of before, the text does not say; that part is a choice line, not tested here")]
	public void OcrWrittenInABufferedModeReadsTheTemporaryRegister (bool mega, char channel)
	{
		var r = Program (mega, channel, true);
		Assert.That (r[0], Is.EqualTo (10));
	}
}
