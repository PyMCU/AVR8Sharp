using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P 15.5 (ATmega2560 16.5): "The OCR0x Registers are double buffered when using any of the Pulse Width
/// Modulation (PWM) modes. For the normal and Clear Timer on Compare (CTC) modes of operation, the double buffering is
/// disabled ... When the double buffering is enabled, the CPU has access to the OCR0x Buffer Register, and if double
/// buffering is disabled the CPU will access the OCR0x directly"; Table 15-8 (16-8): mode 0 updates OCRx "Immediate".
/// In normal mode the value read from OCR0A is the one the comparator uses.
/// </summary>
[TestFixture]
public class Timer0OcrReadInNormalModeFinding
{
	[Test (Description = "15.5: \"if double buffering is disabled the CPU will access the OCR0x directly\". OCR0A = 10 written in fast " +
	                     "PWM (mode 3) with the timer stopped goes to the buffer; TCCR0A then selects normal mode. The OCR0A read in " +
	                     "normal mode is the value compared: if it reads 10, no OCF0A by TCNT0 = 5; if it reads 0, OCF0A on the first " +
	                     "count")]
	public void Ocr0aReadInNormalModeIsTheValueCompared ([Values] bool mega)
	{
		const string source = @"
        rjmp main
.org 0x100
main:   ldi r16, 0x03
        out 0x24, r16           ; TCCR0A: fast PWM, mode 3, no clock
        ldi r16, 10
        out 0x27, r16           ; OCR0A = 10, into the buffer
        ldi r16, 0x00
        out 0x24, r16           ; TCCR0A: normal mode
        in r20, 0x27            ; OCR0A as read in normal mode
        ldi r16, 0x01
        out 0x25, r16           ; TCCR0B: clk/1
        nop
        nop
        nop
        nop
        nop
        in r21, 0x26            ; TCNT0
        in r22, 0x15            ; TIFR0
hang:   rjmp hang
";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 2048);
		_ = new GpioPort (cpu, mega ? GpioPort.Mega2560PortBConfig : GpioPort.PortBConfig);
		_ = new GpioPort (cpu, mega ? GpioPort.Mega2560PortDConfig : GpioPort.PortDConfig);
		_ = new TimerPeripheral (cpu, mega ? TimerPeripheral.Mega2560Timer0Config : TimerPeripheral.Timer0Config);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 100; i++) { decoder.Decode (cpu); cpu.Tick (); }
		var read = cpu.Mmio.Data[20];
		var tcnt = cpu.Mmio.Data[21];
		var ocf0a = cpu.Mmio.Data[22] & 2;
		Assert.Multiple (() => {
			Assert.That (tcnt, Is.InRange (1, 9), "TCNT0 between the first count and the match at 10");
			Assert.That ((read, ocf0a), Is.EqualTo (read == 0 ? (0, 2) : (10, 0)), "OCF0A follows the OCR0A read back");
		});
	}
}
