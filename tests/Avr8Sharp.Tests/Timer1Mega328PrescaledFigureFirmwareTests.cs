using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P Figures 16-11 and 16-13 (clk_I/O/8) read by firmware cycle by cycle: TCNT1 by an LDS reading in each
/// cycle after the write that sets it up, the flags by an IN of TIFR1 in each cycle, one run per cycle. The flag must rise
/// in the cycle the count takes its next value, after the count held the value before for eight cycles.
/// </summary>
[TestFixture]
public class Timer1Mega328PrescaledFigureFirmware
{
	private static byte Run (string body)
	{
		var source = "        rjmp main\n.org 0x68\nmain:\n" + body + "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 2048);
		_ = new GpioPort (cpu, GpioPort.PortBConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer1Config);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 400; i++) { decoder.Decode (cpu); cpu.Tick (); }
		return cpu.Mmio.Data[20];
	}

	private static string Nops (int n) => string.Concat (Enumerable.Repeat ("        nop\n", n));

	private static string WriteTcnt1 (int value) =>
		$"        ldi r17, 0x{value >> 8:x2}\n        ldi r16, 0x{value & 0xff:x2}\n        sts 0x85, r17\n        sts 0x84, r16\n";

	// TCNT1 and TIFR1 & mask in the cycles C + 2 .. C + 1 + cycles after the setup, whose last write is in cycle C
	private static (int[] Count, int[] Flag) Trace (string setup, int mask, int cycles)
	{
		var count = new int[cycles];
		var flag = new int[cycles];
		for (var i = 0; i < cycles; i++) {
			count[i] = Run (setup + Nops (i) + "        lds r20, 0x84\n");          // reads in C + 2 + i
			flag[i] = Run (setup + Nops (i + 1) + "        in r20, 0x16\n") & mask; // reads in C + 2 + i
		}
		return (count, flag);
	}

	private static void AssertFlagRisesWithTheCount (int[] count, int[] flag, int from, int to)
	{
		var f = Array.FindIndex (flag, v => v != 0);
		Assert.That (f, Is.GreaterThanOrEqualTo (8), "the flag rises inside the trace");
		Assert.Multiple (() => {
			Assert.That (count[f], Is.EqualTo (to), "the count in the cycle the flag rises");
			Assert.That (count[(f - 8)..f], Is.All.EqualTo (from), "the count held for one timer clock before it");
			Assert.That (flag[f..], Is.All.Not.Zero, "the flag stays set");
		});
	}

	[Test (Description = "Figure 16-11 (clk_I/O/8): OCF1A rises in the cycle TCNT1 goes from OCR1A, held for eight cycles, to OCR1A " +
	                     "+ 1. OCR1A = 0x100, TCNT1 = 0xFF written by STS")]
	public void PrescaledCompareFlagFigure16_11ByFirmware ()
	{
		var setup = "        ldi r16, 1\n        sts 0x89, r16\n        ldi r16, 0\n        sts 0x88, r16\n        ldi r16, 2\n" +
		            "        sts 0x81, r16\n        ldi r16, 0xff\n        out 0x16, r16\n" + WriteTcnt1 (0xff);
		var (count, flag) = Trace (setup, 2, 26);
		AssertFlagRisesWithTheCount (count, flag, 0x00, 0x01);
	}

	// Mode 14, 10 or 8 with ICR1 = top, started at clk/8, TIFR1 cleared, then TCNT1 written
	private static string IcrTop (int mode, int top, int tcnt) =>
		$"        ldi r16, 0x{mode & 3:x2}\n        sts 0x80, r16\n        ldi r16, 0x{(mode & 0xc) << 1:x2}\n        sts 0x81, r16\n" +
		$"        ldi r17, 0\n        ldi r16, 0x{top:x2}\n        sts 0x87, r17\n        sts 0x86, r16\n" +
		$"        ldi r16, 0x{(mode & 0xc) << 1 | 2:x2}\n        sts 0x81, r16\n        ldi r16, 0xff\n        out 0x16, r16\n" + WriteTcnt1 (tcnt);

	[Test (Description = "Figure 16-13 (clk_I/O/8), CTC and FPWM: TOV1 and ICF1 rise in the cycle TCNT1 goes from TOP, held for " +
	                     "eight cycles, to BOTTOM (mode 14, ICR1 = 0x10, TCNT1 = 0x0F written)")]
	public void PrescaledFastPwmTopFigure16_13ByFirmware ()
	{
		var (count, flag) = Trace (IcrTop (14, 0x10, 0x0f), 0x21, 26);
		AssertFlagRisesWithTheCount (count, flag, 0x10, 0);
		Assert.That (flag.Where (v => v != 0), Is.All.EqualTo (0x21), "TOV1 with ICF1");
	}

	[Test (Description = "Figure 16-13 (clk_I/O/8), PC PWM: ICF1 rises in the cycle TCNT1 goes from TOP, held for eight cycles, to " +
	                     "TOP - 1 (mode 10, ICR1 = 0x10, TCNT1 = 0x0F written)")]
	public void PrescaledPhaseCorrectTopFigure16_13ByFirmware ()
	{
		var (count, flag) = Trace (IcrTop (10, 0x10, 0x0f), 0x20, 26);
		AssertFlagRisesWithTheCount (count, flag, 0x10, 0x0f);
	}

	[Test (Description = "16.10: \"TOP should be replaced by BOTTOM, TOP-1 by BOTTOM+1 and so on. The same renaming applies for " +
	                     "modes that set the TOV1 Flag at BOTTOM\": mode 8 at clk/8 (ICR1 = 3, TCNT1 = 2 written, counting up), TOV1 " +
	                     "rises in the cycle TCNT1 goes from BOTTOM, held for eight cycles, to BOTTOM + 1")]
	public void PrescaledPfcBottomFigure16_13ByFirmware ()
	{
		var (count, flag) = Trace (IcrTop (8, 3, 2), 1, 56);
		AssertFlagRisesWithTheCount (count, flag, 0, 1);
	}
}
