using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// In non-inverting fast PWM "the Output Compare (OC0x) is cleared on the compare match
/// between TCNT0 and OCR0x, and set at BOTTOM" (ATmega328P datasheet 15.7.3), so with a
/// small OCR0A the pin is set at BOTTOM and cleared a few clocks later, in that order. At
/// prescaler 1 one instruction (CALL and RET take 4 cycles) can cover both.
/// </summary>
[TestFixture]
public class FastPwmBottomOrder
{
	private const ushort PIND = 0x29;
	private const ushort DDRD = 0x2a;
	private const ushort TCCR0A = 0x44;
	private const ushort TCCR0B = 0x45;
	private const ushort OCR0A = 0x47;

	// The pin follows a match one clock later (FastPwmDutyCycleTests): high for TCNT0 0 to OCR0A
	[Test]
	public void PinFollowsBottomThenMatchFromTheRunLoop ([Values (0, 1, 2)] int ocr, [Values] bool eager)
	{
		var program = new AsmProgram (@"
loop:
		CALL sub
		RJMP loop
sub:
		RET
").Compile ();
		var cpu = new AvrCpu (new ushort[0x400]);
		cpu.LoadProgram (program.Program);
		_ = new GpioPort (cpu, GpioPort.PortDConfig);
		var timer = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config) { EagerScheduling = eager };
		cpu.WriteData (DDRD, 0x40); // OC0A (PD6) is an output
		cpu.WriteData (OCR0A, (byte)ocr);
		cpu.WriteData (TCCR0A, 0x83); // Non-inverting on OC0A, fast PWM, TOP = 0xFF
		cpu.WriteData (TCCR0B, 0x01);
		var runner = new TestProgramRunner (cpu);

		var wrong = new List<string> ();
		for (var step = 0; step < 3000; step++) {
			runner.RunInstructions (1);
			var tcnt = timer.DebugTCNT;
			var high = (cpu.Mmio.Data[PIND] & 0x40) != 0;
			// The pin is first set at the first BOTTOM, 256 clocks in
			if (cpu.Cycles > 300 && high != tcnt <= ocr) wrong.Add ($"cycle {cpu.Cycles}: TCNT0 {tcnt}, OC0A {(high ? "high" : "low")}");
		}
		Assert.That (wrong, Is.Empty, $"{wrong.Count} instruction ends with the wrong OC0A level, first ones");
	}
}
