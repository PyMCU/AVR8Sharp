using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The cycle from which a timer register write by an instruction is in effect: a write in cycle C lands at the end of
/// C, the instant a clock event dated C + 1 happens, and that event comes after it; a read in cycle T samples at the end
/// of T and sees an event dated T. OUT and IN access the register in their only cycle; STS and LDS in their second
/// ("The internal data SRAM access is performed in two clkCPU cycles", ATmega328P 8.3.1, Figure 8-4), so each write is
/// made both ways, STS one cycle before OUT, and read both ways, LDS one cycle before IN.
/// </summary>
[TestFixture]
public class TimerLanding
{
	// Runs the program; returns r20 to r27 after it
	private static byte[] Run (string body)
	{
		var source = "        rjmp main\n.org 0x68\nmain:\n" + body + "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 2048);
		_ = new GpioPort (cpu, GpioPort.PortBConfig);
		_ = new GpioPort (cpu, GpioPort.PortDConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 200; i++) { decoder.Decode (cpu); cpu.Tick (); }
		return cpu.Mmio.Data[20..28];
	}

	// The write: by OUT in cycle C, or by STS (a cycle earlier, its second cycle C)
	private static string Write (bool sts, int io, string reg) =>
		sts ? $"        sts 0x{io + 0x20:x2}, {reg}\n" : $"        nop\n        out 0x{io:x2}, {reg}\n";

	// Three reads right after the write: by IN in cycles C + 1, C + 2 and C + 3, or by LDS, each reading in its second
	// cycle, in C + 2, C + 4 and C + 6
	private static string Reads (bool lds, int io) => lds
		? $"        lds r20, 0x{io + 0x20:x2}\n        lds r21, 0x{io + 0x20:x2}\n        lds r22, 0x{io + 0x20:x2}\n"
		: $"        in r20, 0x{io:x2}\n        in r21, 0x{io:x2}\n        in r22, 0x{io:x2}\n";

	[Test (Description = "TCNT0 written 0x40 at clk/1 in cycle C: the count from the landing, read 0x40 in C + 1 (\"A CPU write " +
	                     "overrides (has priority over) all counter clear or count operations\": the clock of C + 1 does not count), " +
	                     "0x41 in C + 2, 0x42 in C + 3, as the ATmega328P measured in mode 9 (STS TCNT1L = 0, then LDS 1, 3, 5)")]
	public void Tcnt0WriteIsTheCountFromTheLanding ([Values] bool sts, [Values] bool lds)
	{
		var r = Run ("        ldi r16, 1\n        out 0x25, r16\n        ldi r16, 0x40\n" + Write (sts, 0x26, "r16") + Reads (lds, 0x26));
		Assert.That (r[..3], Is.EqualTo (lds ? new byte[] { 0x41, 0x43, 0x45 } : new byte[] { 0x40, 0x41, 0x42 }));
	}

	[Test (Description = "TCCR0B = clk/1 written in cycle C starts the counter from 0: the clock of the landing, C + 1, goes with " +
	                     "what was selected before (\"The number of system clock cycles from when the timer is enabled to the " +
	                     "first count occurs can be from 1 to N+1 system clock cycles\"), the first count is the clock of C + 2")]
	public void Tccr0bStartFirstCount ([Values] bool sts, [Values] bool lds)
	{
		var r = Run ("        ldi r16, 1\n" + Write (sts, 0x25, "r16") + Reads (lds, 0x26));
		Assert.That (r[..3], Is.EqualTo (lds ? new byte[] { 1, 3, 5 } : new byte[] { 0, 1, 2 }));
	}

	[Test (Description = "FOC0A with COM0A = 3 written in cycle C sets OC0A at the landing: the edge is dated C + 1 and PIND reads " +
	                     "it from C + 2, as a PORTD write (Figure 14-4)")]
	public void Foc0aEdgeReadsInPindFromTheCycleAfterTheLanding ([Values] bool sts)
	{
		var r = Run ("        ldi r16, 0x40\n        out 0x0a, r16\n        ldi r16, 0xc0\n        out 0x24, r16\n        ldi r16, 0x80\n" +
		             Write (sts, 0x25, "r16") + "        in r20, 0x09\n        in r21, 0x09\n");
		Assert.That (r[..2], Is.EqualTo (new byte[] { 0x00, 0x40 }));
	}

	[Test (Description = "TIFR0 cleared by a write that lands with the overflow: TCNT0 = 0xFE written in C0 overflows on the clock " +
	                     "of C0 + 3; TOV0 = 1 written in C0 + 2 lands at that instant and the overflow comes after it, so TOV0 reads " +
	                     "set; written in C0 + 3 it lands after the overflow and clears it")]
	public void Tifr0ClearAgainstTheOverflowOfItsLanding ([Values] bool sts)
	{
		const string start = "        ldi r16, 1\n        out 0x25, r16\n        ldi r17, 1\n        ldi r16, 0xfe\n        out 0x26, r16\n";
		var sameInstant = Run (start + (sts ? "" : "        nop\n") + Write (sts, 0x15, "r17").Replace ("        nop\n", "") + "        in r20, 0x15\n");
		var after = Run (start + "        nop\n" + (sts ? "" : "        nop\n") + Write (sts, 0x15, "r17").Replace ("        nop\n", "") + "        in r20, 0x15\n");
		Assert.Multiple (() => {
			Assert.That (sameInstant[0] & 1, Is.EqualTo (1), "the overflow after the clear");
			Assert.That (after[0] & 1, Is.Zero, "cleared after the overflow");
		});
	}

	// Timer/Counter0 at clk/N (CS0 = 2 or 3) counting from 0, PSRSYNC written in cycle C, then INs of TCNT0 in cycles
	// C + N, C + 1 + N and C + 2 + N
	private static byte[] AfterPrescalerReset (bool sts, int cs, int n, string reset)
	{
		var body = $"        ldi r16, {cs}\n        out 0x25, r16\n        ldi r16, 0\n        out 0x26, r16\n        ldi r16, {reset}\n" +
		           Write (sts, 0x23, "r16") + string.Concat (Enumerable.Repeat ("        nop\n", n - 1)) +
		           "        in r20, 0x26\n        in r21, 0x26\n        in r22, 0x26\n";
		return Run (body);
	}

	[TestCase (false, 2, 8)]
	[TestCase (true, 2, 8)]
	[TestCase (false, 3, 64)]
	[TestCase (true, 3, 64)]
	[Description ("PSRSYNC written in cycle C: the prescaler is a counter on the system clock, and as with TCNTn (\"A CPU write " +
	              "overrides (has priority over) all counter clear or count operations\", the measured 1, 3, 5, 3) the write " +
	              "wins at the clock edge that lands it: the prescaler holds zero through C + 1 and its tap for clk/N goes over N " +
	              "clocks after the landing. The next count belongs to the clock of C + 1 + N: the IN in C + N does not read it, " +
	              "the IN in C + 1 + N does. So the upper bound comes out: \"The number of system clock cycles from when the " +
	              "timer is enabled to the first count occurs can be from 1 to N+1 system clock cycles\"")]
	public void PsrsyncRestartsThePrescalerAtTheLanding (bool sts, int cs, int n)
	{
		var r = AfterPrescalerReset (sts, cs, n, "1");
		Assert.Multiple (() => {
			Assert.That (r[1], Is.EqualTo (r[0] + 1), "the count on C + 1 + N");
			Assert.That (r[2], Is.EqualTo (r[1]), "none on C + 2 + N");
		});
	}

	[TestCase (false, 2, 8)]
	[TestCase (true, 2, 8)]
	[TestCase (false, 3, 64)]
	[TestCase (true, 3, 64)]
	[Description ("Timer/Counter0 and Timer/Counter1 started under TSM (\"This ensures that the corresponding Timer/Counters are " +
	              "halted\") and released together by a GTCCR write in cycle C (\"When the TSM bit is written to zero, the PSRASY " +
	              "and PSRSYNC bits are cleared by hardware, and the Timer/Counters start counting simultaneously\"): both count " +
	              "first on the clock of C + 1 + N, N clocks after the release lands")]
	public void TimersReleasedFromTsmCountFirstTogetherNClocksAfterTheLanding (bool sts, int cs, int n)
	{
		var source = "        rjmp main\n.org 0x68\nmain:\n" +
		             "        ldi r16, 0x81\n        out 0x23, r16\n" +          // TSM, PSRSYNC
		             $"        ldi r16, {cs}\n        out 0x25, r16\n        sts 0x81, r16\n        nop\n        ldi r16, 0\n" +
		             Write (sts, 0x23, "r16") + string.Concat (Enumerable.Repeat ("        nop\n", n - 1)) +
		             "        in r20, 0x26\n        lds r21, 0x84\n        in r22, 0x26\n        lds r23, 0x84\n" +
		             "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 2048);
		_ = new GpioPort (cpu, GpioPort.PortBConfig);
		_ = new GpioPort (cpu, GpioPort.PortDConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer1Config);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 200; i++) { decoder.Decode (cpu); cpu.Tick (); }
		var r = cpu.Mmio.Data[20..24];
		// IN TCNT0 in C + N, LDS TCNT1L in C + 1 + N (its second cycle), IN TCNT0 in C + 2 + N, LDS TCNT1L in C + 4 + N
		Assert.That (r, Is.EqualTo (new byte[] { 0, 1, 1, 1 }));
	}

	[Test (Description = "A firmware's own PORTD write that raises T0 in cycle C: the pin changes at the landing, C + 1, and \"The " +
	                     "synchronization and edge detector logic introduces a delay of 2.5 to 3.5 system clock cycles from an edge " +
	                     "has been applied to the T1/T0 pin to the counter is updated\" (Figure 17-1), three clocks by the rule the " +
	                     "emulator follows for half clocks: TCNT0 counts on C + 4")]
	public void T0EdgeFromTheFirmwaresOwnPortWrite ([Values] bool sts)
	{
		var r = Run ("        ldi r16, 0x10\n        out 0x0a, r16\n        ldi r16, 7\n        out 0x25, r16\n        nop\n        nop\n" +
		             "        ldi r16, 0x10\n" + Write (sts, 0x0b, "r16") + "        nop\n        nop\n        in r20, 0x26\n        in r21, 0x26\n");
		Assert.That (r[..2], Is.EqualTo (new byte[] { 0, 1 }), "IN in C + 3 and C + 4");
	}
}
