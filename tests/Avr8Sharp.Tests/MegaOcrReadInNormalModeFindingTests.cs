using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The OCRnx of every timer of the ATmega328P and the ATmega2560, against the sentence each output compare chapter has:
/// "When the double buffering is enabled, the CPU has access to the OCRnx Buffer Register, and if double buffering is
/// disabled the CPU will access the OCRnx directly" (ATmega328P 15.5, 16.7, 18.5; ATmega2560 16.5, 17.7, 20.5), with the
/// "Immediate" update of the normal and CTC modes in each WGM table. OCRnx = 10 is written in a buffered PWM mode with
/// the timer stopped; the timer is then put in normal mode (or CTC with OCRnA as TOP) and read back. The value read in
/// a mode without double buffering is the one the comparator uses: read 10, no OCFnx before TCNTn reaches 10; read 0
/// (the old value), OCFnx on the first count. Either outcome passes; a read of 10 with a compare at 0 fails.
/// </summary>
[TestFixture]
public class MegaOcrReadInNormalModeFinding
{
	private static TimerConfig Config (bool mega, int n) => (mega, n) switch {
		(false, 0) => TimerPeripheral.Timer0Config,
		(false, 1) => TimerPeripheral.Timer1Config,
		(false, 2) => TimerPeripheral.Timer2Config,
		(true, 0) => TimerPeripheral.Mega2560Timer0Config,
		(true, 1) => TimerPeripheral.Mega2560Timer1Config,
		(true, 2) => TimerPeripheral.Mega2560Timer2Config,
		(true, 3) => TimerPeripheral.Mega2560Timer3Config,
		(true, 4) => TimerPeripheral.Mega2560Timer4Config,
		(true, 5) => TimerPeripheral.Mega2560Timer5Config,
		_ => throw new ArgumentException ("no such timer")
	};

	private static string Sts (int address, int value) => $"        ldi r16, 0x{value:x2}\n        sts 0x{address:x3}, r16\n";

	[TestCase ("ATmega328P", 0, 'A', false)]
	[TestCase ("ATmega328P", 0, 'B', false)]
	[TestCase ("ATmega328P", 0, 'A', true)]
	[TestCase ("ATmega328P", 1, 'A', false)]
	[TestCase ("ATmega328P", 1, 'A', true)]
	[TestCase ("ATmega328P", 1, 'B', false)]
	[TestCase ("ATmega328P", 2, 'A', false)]
	[TestCase ("ATmega328P", 2, 'A', true)]
	[TestCase ("ATmega328P", 2, 'B', false)]
	[TestCase ("ATmega2560", 0, 'A', false)]
	[TestCase ("ATmega2560", 0, 'B', false)]
	[TestCase ("ATmega2560", 0, 'A', true)]
	[TestCase ("ATmega2560", 1, 'A', false)]
	[TestCase ("ATmega2560", 1, 'A', true)]
	[TestCase ("ATmega2560", 1, 'B', false)]
	[TestCase ("ATmega2560", 1, 'C', false)]
	[TestCase ("ATmega2560", 2, 'A', false)]
	[TestCase ("ATmega2560", 2, 'A', true)]
	[TestCase ("ATmega2560", 2, 'B', false)]
	[TestCase ("ATmega2560", 3, 'A', false)]
	[TestCase ("ATmega2560", 3, 'A', true)]
	[TestCase ("ATmega2560", 3, 'B', false)]
	[TestCase ("ATmega2560", 3, 'C', false)]
	[TestCase ("ATmega2560", 4, 'A', false)]
	[TestCase ("ATmega2560", 4, 'A', true)]
	[TestCase ("ATmega2560", 4, 'B', false)]
	[TestCase ("ATmega2560", 4, 'C', false)]
	[TestCase ("ATmega2560", 5, 'A', false)]
	[TestCase ("ATmega2560", 5, 'A', true)]
	[TestCase ("ATmega2560", 5, 'B', false)]
	[TestCase ("ATmega2560", 5, 'C', false)]
	[Description ("15.5, 16.7, 18.5 (ATmega2560 16.5, 17.7, 20.5): \"if double buffering is disabled the CPU will access the OCRnx " +
	              "directly\"; WGM tables: normal and CTC update OCRnx \"Immediate\". OCRnx = 10 written by STS in fast PWM (mode 3, " +
	              "or mode 14 on a 16-bit timer) with the timer stopped goes to the buffer; the timer then goes to normal mode (or " +
	              "CTC, mode 2 or 4) and runs at clk/1. The OCRnx read by LDS is the value compared: 10 and no OCFnx by TCNTn < 10, " +
	              "or 0 and OCFnx on the first count")]
	public void OcrReadWithoutDoubleBufferingIsTheValueCompared (string chip, int n, char channel, bool ctc) =>
		Check (chip, n, channel, ctc, true);

	[TestCase ("ATmega328P", 0, 'A')]
	[TestCase ("ATmega328P", 1, 'B')]
	[TestCase ("ATmega328P", 2, 'B')]
	[TestCase ("ATmega2560", 1, 'C')]
	[TestCase ("ATmega2560", 5, 'A')]
	[Description ("Control for the cases above: OCRnx = 10 written in normal mode, where the write is immediate, is read 10 and " +
	              "compared at 10, so the harness passes where the emulator keeps one value")]
	public void ControlOcrWrittenInNormalModeIsReadAndCompared (string chip, int n, char channel) =>
		Check (chip, n, channel, false, false);

	private static void Check (string chip, int n, char channel, bool ctc, bool pwmFirst)
	{
		var mega = chip == "ATmega2560";
		var c = Config (mega, n);
		var ocr = channel switch { 'A' => c.OCRA, 'B' => c.OCRB, _ => c.OCRC };
		var ocf = channel switch { 'A' => c.OCFA, 'B' => c.OCFB, _ => c.OCFC };
		Assert.That (ocr, Is.Not.Zero, "the channel exists");
		var wide = c.Bits == 16;
		string body;
		if (wide) {
			// Mode 14 (WGMn3:2 in TCCRnB, WGMn1 in TCCRnA), then mode 2 (still buffered), then mode 0 or mode 4
			body = (pwmFirst ? Sts (c.TCCRA, 0x02) + Sts (c.TCCRB, 0x18) : "") + Sts (ocr + 1, 0) + Sts (ocr, 10) +
			       Sts (c.TCCRB, 0x00) + Sts (c.TCCRA, 0x00) +
			       $"        lds r20, 0x{ocr:x3}\n        lds r23, 0x{ocr + 1:x3}\n" +
			       Sts (c.TCCRB, ctc ? 0x09 : 0x01);
		} else {
			// Mode 3, then mode 0 or mode 2
			body = (pwmFirst ? Sts (c.TCCRA, 0x03) : "") + Sts (ocr, 10) + Sts (c.TCCRA, ctc ? 0x02 : 0x00) +
			       $"        lds r20, 0x{ocr:x3}\n        clr r23\n" + Sts (c.TCCRB, 0x01);
		}
		body += string.Concat (Enumerable.Repeat ("        nop\n", 5)) +
		        $"        lds r21, 0x{c.TCNT:x3}\n        lds r22, 0x{c.TIFR:x3}\n";
		var source = "        rjmp main\n.org 0x100\nmain:\n" + body + "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 8192);
		_ = new TimerPeripheral (cpu, c);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 200; i++) { decoder.Decode (cpu); cpu.Tick (); }
		var read = cpu.Mmio.Data[20] | cpu.Mmio.Data[23] << 8;
		var tcnt = cpu.Mmio.Data[21];
		var flag = (cpu.Mmio.Data[22] & ocf) != 0;
		Assert.Multiple (() => {
			Assert.That (read, Is.EqualTo (0).Or.EqualTo (10), "OCRnx reads the written value or the old one");
			Assert.That ((read, flag), Is.EqualTo (read == 0 ? (0, true) : (10, false)), $"OCFnx follows the OCRnx read back (TCNTn {tcnt})");
			if (read == 10) Assert.That (tcnt, Is.InRange (1, 9), "TCNTn between the first count and the match at 10");
		});
	}
}
