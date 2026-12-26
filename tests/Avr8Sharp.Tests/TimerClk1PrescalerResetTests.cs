using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// "The Timer/Counter can be clocked directly by the system clock (by setting the CSn2:0 = 1)" (ATmega328P 17.1, ATmega2560
/// 18.1), past the prescaler whose Clear PSRSYNC drives (Figure 17-2); Timer/Counter2 likewise takes clkT2S/1 past its own
/// prescaler, which PSRASY clears (Figure 18-12). A prescaler reset without TSM leaves a timer at clk/1 counting every
/// cycle: TCNTn reads the same after the reset as without it.
/// </summary>
[TestFixture]
public class TimerClk1PrescalerReset
{
	private static int[] Run (int timer, int gtccr, bool async)
	{
		var (tccrb, tcnt) = timer switch { 0 => (0x45, 0x46), 1 => (0x81, 0x84), _ => (0xb1, 0xb2) };
		var reads = string.Concat (Enumerable.Range (0, 6).Select (i => $"        lds r{20 + i}, 0x{tcnt:x2}\n" + (async ? string.Concat (Enumerable.Repeat ("        nop\n", 600)) : "")));
		var source = "        rjmp main\n.org 0x100\nmain:\n" + (async ? "        ldi r16, 0x20\n        sts 0xb6, r16\n" : "") +
		             $"        ldi r16, 1\n        sts 0x{tccrb:x2}, r16\n        ldi r17, {gtccr}\n        nop\n        nop\n        out 0x23, r17\n" +
		             reads + "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 2048);
		_ = new GpioPort (cpu, GpioPort.PortBConfig);
		_ = new GpioPort (cpu, GpioPort.PortDConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer1Config);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer2Config);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 6000; i++) { decoder.Decode (cpu); cpu.Tick (); }
		return Enumerable.Range (0, 6).Select (i => (int)cpu.Mmio.Data[20 + i]).ToArray ();
	}

	[TestCase (0, 1, false, TestName = "PsrsyncLeavesTimer0AtClk1")]
	[TestCase (1, 1, false, TestName = "PsrsyncLeavesTimer1AtClk1")]
	[TestCase (2, 2, false, TestName = "PsrasyLeavesTimer2AtClk1")]
	[TestCase (2, 2, true, TestName = "PsrasyLeavesTimer2OnTosc1Undivided")]
	public void PrescalerResetLeavesAnUndividedTimerCounting (int timer, int reset, bool async)
	{
		Assert.That (Run (timer, reset, async), Is.EqualTo (Run (timer, 0, async)));
	}
}
