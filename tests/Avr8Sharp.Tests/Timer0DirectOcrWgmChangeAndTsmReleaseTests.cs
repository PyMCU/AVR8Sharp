using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Statements of the Timer/Counter0 and prescaler chapters (ATmega328P 15 and 17, ATmega2560 16 and 18, worded alike)
/// whose cited tests pinned something nearby: OCR0A written directly in normal and CTC mode, a CTC TOP written below
/// TCNT0, the OC0A register across a change of the waveform generation mode, the release from TSM seen by both timers
/// of the prescaler on the same cycle, and PSRSYNC read back by the first instruction that can. Writes are made by OUT
/// in cycle C or by STS whose second cycle is C, reads by IN in cycle C + k or by LDS whose second cycle is C + k, as in
/// Timer0CycleExactFirmware. Each case runs on the ATmega328P and the ATmega2560.
/// </summary>
[TestFixture]
public class Timer0DirectOcrWgmChangeAndTsmRelease
{
	private const int Tifr0 = 0x15, Gtccr = 0x23, Tccr0A = 0x24, Tccr0B = 0x25, Tcnt0 = 0x26, Ocr0A = 0x27;
	private const int Tccr1B = 0x81, Tcnt1L = 0x84;

	private static byte Run (bool mega, string body)
	{
		var source = "        rjmp main\n.org 0x100\nmain:\n" + body + "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 8192);
		_ = new GpioPort (cpu, mega ? GpioPort.Mega2560PortBConfig : GpioPort.PortBConfig);
		_ = new GpioPort (cpu, mega ? GpioPort.Mega2560PortDConfig : GpioPort.PortDConfig);
		_ = new TimerPeripheral (cpu, mega ? TimerPeripheral.Mega2560Timer0Config : TimerPeripheral.Timer0Config);
		_ = new TimerPeripheral (cpu, mega ? TimerPeripheral.Mega2560Timer1Config : TimerPeripheral.Timer1Config);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 1200; i++) { decoder.Decode (cpu); cpu.Tick (); }
		return cpu.Mmio.Data[20];
	}

	private static string Write (bool sts, int io) =>
		sts ? $"        sts 0x{io + 0x20:x2}, r16\n" : $"        nop\n        out 0x{io:x2}, r16\n";

	// A read into r20 in cycle C + k: IN after k - 1 NOPs (k >= 1), or LDS after k - 2 (k >= 2). A data address above
	// the I/O space is read by LDS whatever lds says
	private static string ReadAt (bool lds, int address, int k, bool data = false)
	{
		if (data) lds = true;
		var at = data ? address : address + 0x20;
		return Nops (lds ? k - 2 : k - 1) + (lds ? $"        lds r20, 0x{at:x2}\n" : $"        in r20, 0x{address:x2}\n");
	}

	private static string Nops (int n) => string.Concat (Enumerable.Repeat ("        nop\n", n));

	private static string Set (int io, int value) => $"        ldi r16, 0x{value:x2}\n        out 0x{io:x2}, r16\n";

	private static int[] At (bool mega, string setup, bool sts, int io, int value, bool lds, int readAddress, int mask, bool data, params int[] ks) =>
		ks.Select (k => Run (mega, setup + $"        ldi r16, 0x{value:x2}\n" + Write (sts, io) + ReadAt (lds, readAddress, k, data)) & mask).ToArray ();

	// TCNT0 = 0x50 written by OUT three cycles before C, at clk/1: it reads 0x52 + k in cycle C + k
	private static string Counting (int tccr0a) => Set (Ocr0A, 0x80) + Set (Tccr0A, tccr0a) + Set (Tccr0B, 1) + Set (Tcnt0, 0x50);

	[Test (Description = "15.5 (ATmega2560 16.5): \"For the normal and Clear Timer on Compare (CTC) modes of operation, the double " +
	                     "buffering is disabled ... if double buffering is disabled the CPU will access the OCR0x directly\". " +
	                     "OCR0A = 0x80 and the counter at 0x52 in C, OCR0A = 0x60 written in C: the match is at 0x60 in the same " +
	                     "period, OCF0A on the clock that leaves it (C + 15), and in CTC the counter is cleared there")]
	public void Ocr0aWrittenInNormalOrCtcIsComparedAtOnce ([Values] bool ctc, [Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var setup = Counting (ctc ? 0x02 : 0x00);
		Assert.Multiple (() => {
			Assert.That (At (mega, setup, sts, Ocr0A, 0x60, lds, Tcnt0, 0xff, false, 14, 15),
				Is.EqualTo (new[] { 0x60, ctc ? 0x00 : 0x61 }), "TCNT0");
			Assert.That (At (mega, setup, sts, Ocr0A, 0x60, lds, Tifr0, 2, false, 14, 15, 16), Is.EqualTo (new[] { 0, 2, 2 }), "OCF0A");
		});
	}

	[Test (Description = "15.7.2 (ATmega2560 16.7.2): \"If the new value written to OCR0A is lower than the current value of TCNT0, " +
	                     "the counter will miss the compare match. The counter will then have to count to its maximum value (0xFF) " +
	                     "and wrap around starting at 0x00 before the compare match can occur\"; TOV0 \"is set in the same timer clock " +
	                     "cycle that the counter counts from MAX to 0x00\". CTC with OCR0A = 0x80, OCR0A = 0x20 written in C with the " +
	                     "counter at 0x52: past the old TOP (0x82 in C + 48), MAX in C + 173, BOTTOM with TOV0 in C + 174, 0x20 in " +
	                     "C + 206 and the match, OCF0A with BOTTOM, in C + 207")]
	public void Ocr0aWrittenBelowTcnt0InCtcRunsToMaxAndWraps ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var setup = Counting (0x02);
		Assert.Multiple (() => {
			Assert.That (At (mega, setup, sts, Ocr0A, 0x20, lds, Tcnt0, 0xff, false, 48, 173, 174, 206, 207),
				Is.EqualTo (new[] { 0x82, 0xff, 0x00, 0x20, 0x00 }), "TCNT0");
			Assert.That (At (mega, setup, sts, Ocr0A, 0x20, lds, Tifr0, 1, false, 173, 174), Is.EqualTo (new[] { 0, 1 }), "TOV0");
			Assert.That (At (mega, setup, sts, Ocr0A, 0x20, lds, Tifr0, 2, false, 174, 206, 207), Is.EqualTo (new[] { 0, 0, 2 }), "OCF0A");
		});
	}

	[Test (Description = "15.5.3 (ATmega2560 16.5.3): \"The easiest way of setting the OC0x value is to use the Force Output Compare " +
	                     "(FOC0x) strobe bits in Normal mode. The OC0x Registers keep their values even when changing between " +
	                     "Waveform Generation modes.\" OC0A set (COM0A = 3) or cleared (COM0A = 2) by FOC0A in normal mode, the clock " +
	                     "stopped, then the mode changed through CTC, fast PWM, phase correct PWM and back to normal with COM0A kept: " +
	                     "OC0A, which the pin shows, keeps its value in each")]
	public void Oc0aKeepsItsValueAcrossTheWaveformGenerationModes ([Values] bool set, [Values] bool mega)
	{
		var cpu = new AvrCpu (new ushort[0x400], 8192);
		var portB = new GpioPort (cpu, mega ? GpioPort.Mega2560PortBConfig : GpioPort.PortBConfig);
		var portD = new GpioPort (cpu, mega ? GpioPort.Mega2560PortDConfig : GpioPort.PortDConfig);
		_ = new TimerPeripheral (cpu, mega ? TimerPeripheral.Mega2560Timer0Config : TimerPeripheral.Timer0Config);
		var (port, bit) = mega ? (portB, 7) : (portD, 6);
		void Step (int n) { for (var i = 0; i < n; i++) { cpu.Cycles++; cpu.Tick (); } }
		var com = set ? 0xc0 : 0x80;
		var level = set ? PinState.High : PinState.Low;
		cpu.WriteData ((ushort)(mega ? 0x24 : 0x2a), (byte)(1 << bit));
		cpu.WriteData (0x47, 0x10);
		if (!set) {
			cpu.WriteData (0x44, 0xc0);
			cpu.WriteData (0x45, 0x80);   // OC0A = 1 first, so that the clear shows
			Step (2);
		}
		cpu.WriteData (0x44, (byte)com);
		cpu.WriteData (0x45, 0x80);       // FOC0A
		Step (2);
		Assert.That (port.GetPinState ((byte)bit), Is.EqualTo (level), "forced in normal mode");
		Assert.Multiple (() => {
			foreach (var mode in new[] { 2, 3, 7, 1, 5, 0 }) {
				cpu.WriteData (0x44, (byte)(com | mode & 3));
				cpu.WriteData (0x45, (byte)((mode & 4) << 1));
				Step (20);
				Assert.That (port.GetPinState ((byte)bit), Is.EqualTo (level), $"mode {mode}");
			}
		});
	}

	[Test (Description = "17.4.1 (ATmega2560 18.4.1) TSM: \"When the TSM bit is written to zero, the PSRASY and PSRSYNC bits are " +
	                     "cleared by hardware, and the Timer/Counters start counting simultaneously.\" Timer/Counter0 and " +
	                     "Timer/Counter1 at clk/8 halted by TSM with PSRSYNC, GTCCR = 0 written in C: neither has counted in C + 8, " +
	                     "both have in C + 9")]
	public void TimersReleasedFromTsmCountFirstOnTheSameCycle ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var setup = Set (Gtccr, 0x81) + Set (Tccr0B, 2) + "        sts 0x81, r16\n" + Nops (2);
		Assert.Multiple (() => {
			Assert.That (At (mega, setup, sts, Gtccr, 0, lds, Tcnt0, 0xff, false, 8, 9), Is.EqualTo (new[] { 0, 1 }), "TCNT0");
			Assert.That (At (mega, setup, sts, Gtccr, 0, lds, Tcnt1L, 0xff, true, 8, 9), Is.EqualTo (new[] { 0, 1 }), "TCNT1L");
		});
	}

	[Test (Description = "17.4.1 (ATmega2560 18.4.1) PSRSYNC: \"This bit is normally cleared immediately by hardware, except if the " +
	                     "TSM bit is set\". GTCCR written in C and read by IN in C + 1, the first cycle a read can have: 0 after " +
	                     "PSRSYNC alone, TSM and PSRSYNC while TSM is set")]
	public void PsrsyncReadsZeroInTheCycleAfterItsWrite ([Values] bool sts, [Values] bool mega)
	{
		Assert.Multiple (() => {
			Assert.That (At (mega, "", sts, Gtccr, 0x01, false, Gtccr, 0xff, false, 1), Is.EqualTo (new[] { 0 }), "PSRSYNC alone");
			Assert.That (At (mega, "", sts, Gtccr, 0x81, false, Gtccr, 0xff, false, 1), Is.EqualTo (new[] { 0x81 }), "kept under TSM");
		});
	}
}
