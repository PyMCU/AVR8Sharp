using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// "When the double buffering is enabled, the CPU has access to the OCRnx Buffer Register, and if double buffering is
/// disabled the CPU will access the OCRnx directly" (ATmega328P 15.5, 16.7, 18.5; ATmega2560 16.5, 17.7, 20.5): an OCRnx
/// written in a PWM mode with the timer stopped goes to the buffer; in the normal mode entered next the register read and
/// the register compared are one, the value written. The timer then counts from 0 at clk/1 and the compare flag of the
/// channel is clear after 5 counts and set by the match on the value written, 10.
/// </summary>
[TestFixture]
public class TimerBufferIntoImmediateMode
{
	// timer config, PWM mode bits (TCCRnA, TCCRnB), OCRnx data address, TCCRnA, TCCRnB, TIFRn and the channel's flag
	public static IEnumerable<TestCaseData> Channels ()
	{
		yield return new TestCaseData ("Uno T0 OCR0A", TimerPeripheral.Timer0Config, 0x03, 0x00, 0x47, 0x44, 0x45, 0x35, 2, false);
		yield return new TestCaseData ("Uno T0 OCR0B", TimerPeripheral.Timer0Config, 0x03, 0x00, 0x48, 0x44, 0x45, 0x35, 4, false);
		yield return new TestCaseData ("Uno T1 OCR1A", TimerPeripheral.Timer1Config, 0x01, 0x08, 0x88, 0x80, 0x81, 0x36, 2, true);
		yield return new TestCaseData ("Uno T1 OCR1B", TimerPeripheral.Timer1Config, 0x01, 0x08, 0x8a, 0x80, 0x81, 0x36, 4, true);
		yield return new TestCaseData ("Uno T2 OCR2A", TimerPeripheral.Timer2Config, 0x03, 0x00, 0xb3, 0xb0, 0xb1, 0x37, 2, false);
		yield return new TestCaseData ("Mega T1 OCR1C", TimerPeripheral.Mega2560Timer1Config, 0x01, 0x08, 0x8c, 0x80, 0x81, 0x36, 8, true);
		yield return new TestCaseData ("Mega T5 OCR5A", TimerPeripheral.Mega2560Timer5Config, 0x01, 0x08, 0x128, 0x120, 0x121, 0x3a, 2, true);
	}

	[TestCaseSource (nameof (Channels))]
	public void OcrWrittenInPwmIsComparedInNormalMode (string name, TimerConfig config, int pwmA, int pwmB, int ocr, int tccra,
		int tccrb, int tifr, int flag, bool wide)
	{
		var cpu = new AvrCpu (new ushort[0x400], 8192);
		_ = new TimerPeripheral (cpu, config);
		void Run (int n) { for (var i = 0; i < n; i++) { cpu.Cycles++; cpu.Tick (); } }
		cpu.WriteData ((ushort)tccra, (byte)pwmA);
		cpu.WriteData ((ushort)tccrb, (byte)pwmB);   // a PWM mode, no clock
		if (wide) cpu.WriteData ((ushort)(ocr + 1), 0);
		cpu.WriteData ((ushort)ocr, 10);             // into the buffer
		cpu.WriteData ((ushort)tccra, 0);
		cpu.WriteData ((ushort)tccrb, 1);            // normal mode, clk/1
		Assert.That (cpu.ReadData ((ushort)ocr), Is.EqualTo (10), $"{name}: read");
		Run (6);
		Assert.That (cpu.Mmio.Data[tifr] & flag, Is.Zero, $"{name}: no match on the old 0");
		Run (10);
		Assert.That (cpu.Mmio.Data[tifr] & flag, Is.EqualTo (flag), $"{name}: the match on 10");
	}
}
