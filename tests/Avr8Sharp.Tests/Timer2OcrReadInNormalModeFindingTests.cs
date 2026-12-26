using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P 18.5 (ATmega2560 20.5): "The OCR2x Register is double buffered when using any of the Pulse Width
/// Modulation (PWM) modes. For the Normal and Clear Timer on Compare (CTC) modes of operation, the double buffering is
/// disabled ... When the double buffering is enabled, the CPU has access to the OCR2x Buffer Register, and if double
/// buffering is disabled the CPU will access the OCR2x directly"; Table 18-8 (20-8): mode 0 updates OCRx "Immediate".
/// In normal mode the value read from OCR2A is the one the comparator uses.
/// </summary>
[TestFixture]
public class Timer2OcrReadInNormalModeFinding
{
	[Test (Description = "18.5 / 20.5: \"if double buffering is disabled the CPU will access the OCR2x directly\". OCR2A = 10 written by " +
	                     "STS in fast PWM (mode 3) with the timer stopped goes to the buffer; TCCR2A then selects normal mode. The OCR2A " +
	                     "read by LDS in normal mode is the value compared: if it reads 10, no OCF2A by TCNT2 = 5; if it reads 0, OCF2A " +
	                     "on the first count")]
	public void Ocr2aReadInNormalModeIsTheValueCompared ([Values] bool mega)
	{
		const string source = @"
        rjmp main
.org 0x100
main:   ldi r16, 0x03
        sts 0xb0, r16           ; TCCR2A: fast PWM, mode 3, no clock
        ldi r16, 10
        sts 0xb3, r16           ; OCR2A = 10, into the buffer
        ldi r16, 0x00
        sts 0xb0, r16           ; TCCR2A: normal mode
        lds r20, 0xb3           ; OCR2A as read in normal mode
        ldi r16, 0x01
        sts 0xb1, r16           ; TCCR2B: clk/1
        nop
        nop
        nop
        lds r21, 0xb2           ; TCNT2
        in r22, 0x17            ; TIFR2
hang:   rjmp hang
";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 2048);
		_ = new GpioPort (cpu, mega ? GpioPort.Mega2560PortBConfig : GpioPort.PortBConfig);
		_ = new TimerPeripheral (cpu, mega ? TimerPeripheral.Mega2560Timer2Config : TimerPeripheral.Timer2Config);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 100; i++) { decoder.Decode (cpu); cpu.Tick (); }
		var read = cpu.Mmio.Data[20];
		var tcnt = cpu.Mmio.Data[21];
		var ocf2a = cpu.Mmio.Data[22] & 2;
		Assert.Multiple (() => {
			Assert.That (tcnt, Is.InRange (1, 9), "TCNT2 between the first count and the match at 10");
			Assert.That ((read, ocf2a), Is.EqualTo (read == 0 ? (0, 2) : (10, 0)), "OCF2A follows the OCR2A read back");
		});
	}
}
