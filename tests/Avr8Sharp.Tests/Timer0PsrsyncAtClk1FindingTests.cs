using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P 17.1 (ATmega2560 18.1): "The Timer/Counter can be clocked directly by the system clock (by setting the
/// CSn2:0 = 1)"; Figure 17-2 (18-2) wires clkI/O to the CSn2:0 = 1 input of each clock select past the prescaler, whose
/// Clear alone PSRSYNC drives; 17.2: "One example of prescaling artifacts occurs when the timer is enabled and clocked by
/// the prescaler (6 &gt; CSn2:0 &gt; 1)"; 17.4.1, PSRSYNC: "When this bit is one, Timer/Counter1 and Timer/Counter0
/// prescaler will be Reset. This bit is normally cleared immediately by hardware, except if the TSM bit is set". A
/// PSRSYNC write without TSM resets the prescaler and leaves a timer at clk/1, which the prescaler does not clock, to
/// count every system clock. (TSM, which keeps the reset asserted and by its own text halts the timers, is not the case
/// here.)
/// </summary>
[TestFixture]
public class Timer0PsrsyncAtClk1Finding
{
	private static byte Run (bool mega, string body)
	{
		var source = "        rjmp main\n.org 0x100\nmain:\n" + body + "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 2048);
		_ = new GpioPort (cpu, mega ? GpioPort.Mega2560PortBConfig : GpioPort.PortBConfig);
		_ = new GpioPort (cpu, mega ? GpioPort.Mega2560PortDConfig : GpioPort.PortDConfig);
		_ = new TimerPeripheral (cpu, mega ? TimerPeripheral.Mega2560Timer0Config : TimerPeripheral.Timer0Config);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 200; i++) { decoder.Decode (cpu); cpu.Tick (); }
		return cpu.Mmio.Data[20];
	}

	// Timer/Counter0 at clk/1, GTCCR = value written in C by OUT or STS, TCNT0 read in C + k by IN or LDS
	private static byte ReadAfter (bool mega, int gtccr, bool sts, bool lds, int k)
	{
		var write = sts ? "        sts 0x43, r17\n" : "        nop\n        out 0x23, r17\n";
		var nops = string.Concat (Enumerable.Repeat ("        nop\n", lds ? k - 2 : k - 1));
		var read = lds ? "        lds r20, 0x46\n" : "        in r20, 0x26\n";
		return Run (mega, $"        ldi r16, 1\n        out 0x25, r16\n        ldi r17, {gtccr}\n        nop\n        nop\n" + write + nops + read);
	}

	[Test (Description = "17.1: \"The Timer/Counter can be clocked directly by the system clock (by setting the CSn2:0 = 1)\"; Figure " +
	                     "17-2 takes clkI/O to CSn2:0 = 1 past the prescaler that PSRSYNC clears. PSRSYNC written in C (no TSM): TCNT0 " +
	                     "at clk/1 reads in C + 1 to C + 4 what it reads when GTCCR is written 0 instead, a count every cycle")]
	public void PsrsyncLeavesAClk1TimerCountingEveryCycle ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var ks = lds ? new[] { 2, 3, 4 } : new[] { 1, 2, 3, 4 };
		var reset = ks.Select (k => (int)ReadAfter (mega, 1, sts, lds, k)).ToArray ();
		var none = ks.Select (k => (int)ReadAfter (mega, 0, sts, lds, k)).ToArray ();
		Assert.That (reset, Is.EqualTo (none));
	}
}
