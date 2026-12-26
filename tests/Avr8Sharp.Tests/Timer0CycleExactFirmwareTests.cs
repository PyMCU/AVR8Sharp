using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The cycle counts and timing figures of the Timer/Counter0 chapter and of the prescaler chapter (ATmega328P chapters 15
/// and 17, ATmega2560 chapters 16 and 18, worded alike), pinned by firmware: each register write is made by OUT in cycle
/// C or by STS whose second cycle is C ("The internal data SRAM access is performed in two clkCPU cycles"), and each read
/// by IN in cycle C + k or by LDS whose second cycle is C + k, at the cycle before, the cycle of and the cycle after the
/// event. A write lands at the end of its cycle and a read samples at the end of its cycle (docs/compat/index.md, "The
/// model of time"). Each case runs on Timer/Counter0 of the ATmega328P (OC0A PD6, T0 PD4) and of the ATmega2560 (OC0A
/// PB7, T0 PD7).
/// </summary>
[TestFixture]
public class Timer0CycleExactFirmware
{
	private const int Tifr0 = 0x15, Gtccr = 0x23, Tccr0A = 0x24, Tccr0B = 0x25, Tcnt0 = 0x26, Ocr0A = 0x27;

	// The pin of OC0A and of T0 as I/O addresses of PINx (DDRx is PINx + 1, PORTx PINx + 2) and a bit
	private static (int Pin, int Bit) Oc0a (bool mega) => mega ? (0x03, 7) : (0x09, 6);
	private static (int Pin, int Bit) T0 (bool mega) => mega ? (0x09, 7) : (0x09, 4);

	// Runs the program and returns r20
	private static byte Run (bool mega, string body)
	{
		var source = "        rjmp main\n.org 0x100\nmain:\n" + body + "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 2048);
		_ = new GpioPort (cpu, mega ? GpioPort.Mega2560PortBConfig : GpioPort.PortBConfig);
		_ = new GpioPort (cpu, mega ? GpioPort.Mega2560PortDConfig : GpioPort.PortDConfig);
		_ = new TimerPeripheral (cpu, mega ? TimerPeripheral.Mega2560Timer0Config : TimerPeripheral.Timer0Config);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 1200; i++) { decoder.Decode (cpu); cpu.Tick (); }
		return cpu.Mmio.Data[20];
	}

	// The write of r16 in cycle C: OUT after a NOP, or STS whose second cycle is C
	private static string Write (bool sts, int io) =>
		sts ? $"        sts 0x{io + 0x20:x2}, r16\n" : $"        nop\n        out 0x{io:x2}, r16\n";

	// A read into r20 in cycle C + k (k >= 2): IN after k - 1 NOPs, or LDS after k - 2
	private static string ReadAt (bool lds, int io, int k) =>
		Nops (lds ? k - 2 : k - 1) + (lds ? $"        lds r20, 0x{io + 0x20:x2}\n" : $"        in r20, 0x{io:x2}\n");

	private static string Nops (int n) => string.Concat (Enumerable.Repeat ("        nop\n", n));

	private static string Set (int io, int value) => $"        ldi r16, 0x{value:x2}\n        out 0x{io:x2}, r16\n";

	// The reads at C + k for each k, masked
	private static int[] At (bool mega, string setup, bool sts, int io, int value, bool lds, int readIo, int mask, params int[] ks) =>
		ks.Select (k => Run (mega, setup + $"        ldi r16, 0x{value:x2}\n" + Write (sts, io) + ReadAt (lds, readIo, k)) & mask).ToArray ();

	[Test (Description = "Figure 15-8 (ATmega2560 Figure 16-8), no prescaling: TOV0 is set on the clock that takes TCNT0 from MAX " +
	                     "to BOTTOM, and \"In normal operation the Timer/Counter Overflow Flag (TOV0) will be set in the same timer " +
	                     "clock cycle as the TCNT0 becomes zero\" (15.7.1). TCNT0 = 0xFD written in C: 0xFF in C + 3, BOTTOM and TOV0 " +
	                     "in C + 4")]
	public void Figure15_8_Tov0WithBottomAtClk1 ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var setup = Set (Tccr0B, 1);
		Assert.Multiple (() => {
			Assert.That (At (mega, setup, sts, Tcnt0, 0xfd, lds, Tcnt0, 0xff, 3, 4, 5), Is.EqualTo (new[] { 0xff, 0x00, 0x01 }), "TCNT0");
			Assert.That (At (mega, setup, sts, Tcnt0, 0xfd, lds, Tifr0, 1, 3, 4, 5), Is.EqualTo (new[] { 0, 1, 1 }), "TOV0");
		});
	}

	[Test (Description = "15.5: \"Whenever TCNT0 equals OCR0A or OCR0B, the comparator signals a match. A match will set the Output " +
	                     "Compare Flag (OCF0A or OCF0B) at the next timer clock cycle\" (Figure 15-10, here at clk/1). OCR0A = 0x11, " +
	                     "TCNT0 = 0x10 written in C: 0x11 in C + 2, OCF0A set with 0x12 in C + 3")]
	public void Ocf0aAtTheTimerClockAfterTheMatchAtClk1 ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var setup = Set (Ocr0A, 0x11) + Set (Tccr0B, 1);
		Assert.Multiple (() => {
			Assert.That (At (mega, setup, sts, Tcnt0, 0x10, lds, Tcnt0, 0xff, 2, 3, 4), Is.EqualTo (new[] { 0x11, 0x12, 0x13 }), "TCNT0");
			Assert.That (At (mega, setup, sts, Tcnt0, 0x10, lds, Tifr0, 2, 2, 3, 4), Is.EqualTo (new[] { 0, 2, 2 }), "OCF0A");
		});
	}

	[Test (Description = "15.5.2: \"All CPU write operations to the TCNT0 Register will block any compare match that occur in the next " +
	                     "timer clock cycle\"; 15.9.3 \"Writing to the TCNT0 Register blocks (removes) the Compare Match on the " +
	                     "following timer clock\". TCNT0 = OCR0A = 0x20 written in C at clk/1: the clock of C + 2 leaves 0x20 and sets " +
	                     "no flag; one period later, on C + 258, the match is not blocked")]
	public void Tcnt0WriteBlocksTheMatchOfTheNextTimerClock ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var setup = Set (Ocr0A, 0x20) + Set (Tccr0B, 1);
		Assert.Multiple (() => {
			Assert.That (At (mega, setup, sts, Tcnt0, 0x20, lds, Tcnt0, 0xff, 2, 3), Is.EqualTo (new[] { 0x21, 0x22 }), "the clocks came");
			Assert.That (At (mega, setup, sts, Tcnt0, 0x20, lds, Tifr0, 2, 2, 3, 4, 257, 258, 259), Is.EqualTo (new[] { 0, 0, 0, 0, 2, 2 }), "OCF0A");
		});
	}

	[Test (Description = "15.5.2: the block holds \"even when the timer is stopped\": TCNT0 = OCR0A = 0x20 written with no clock source, " +
	                     "then TCCR0B = clk/1 written: the first timer clock leaves 0x20 and sets no flag")]
	public void Tcnt0WriteBlocksTheMatchWhileStopped ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		// TCNT0 written by the setup, the start by OUT or STS in C: the first count is on C + 2
		var setup = Set (Ocr0A, 0x20) + Set (Tcnt0, 0x20) + Nops (3);
		Assert.Multiple (() => {
			Assert.That (At (mega, setup, sts, Tccr0B, 1, lds, Tcnt0, 0xff, 2, 3), Is.EqualTo (new[] { 0x21, 0x22 }), "the clocks came");
			Assert.That (At (mega, setup, sts, Tccr0B, 1, lds, Tifr0, 2, 2, 3, 4), Is.EqualTo (new[] { 0, 0, 0 }), "OCF0A");
		});
	}

	// Timer/Counter0 halted by TSM with PSRSYNC at clk/8, set up, then released by a GTCCR write of 0 in C: the first count
	// is on C + 9, the second on C + 17 (TimerLanding.TimersReleasedFromTsmCountFirstTogetherNClocksAfterTheLanding)
	private static string HeldAtClk8 (int tccr0a, int ocr0a, int tcnt0) =>
		Set (Gtccr, 0x81) + Set (Ocr0A, ocr0a) + Set (Tccr0A, tccr0a) + Set (Tccr0B, 2) + Set (Tcnt0, tcnt0) + Nops (2);

	[Test (Description = "Figure 15-9 (ATmega2560 16-9), with prescaler (fclk_I/O/8): TCNT0 goes from MAX to BOTTOM and TOV0 is set on " +
	                     "the same clkI/O edge, the one that carries clkT0. Released from TSM in C, TCNT0 = 0xFE counts to MAX on C + 9 " +
	                     "and to BOTTOM, with TOV0, on C + 17")]
	public void Figure15_9_Tov0WithBottomAtClk8 ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var setup = HeldAtClk8 (0, 0xff, 0xfe);
		Assert.Multiple (() => {
			Assert.That (At (mega, setup, sts, Gtccr, 0, lds, Tcnt0, 0xff, 8, 9, 16, 17, 18), Is.EqualTo (new[] { 0xfe, 0xff, 0xff, 0x00, 0x00 }), "TCNT0");
			Assert.That (At (mega, setup, sts, Gtccr, 0, lds, Tifr0, 1, 16, 17, 18), Is.EqualTo (new[] { 0, 1, 1 }), "TOV0");
		});
	}

	[Test (Description = "Figure 15-10 (ATmega2560 16-10), setting of OCF0x with prescaler (fclk_I/O/8): OCF0A is set on the clkI/O " +
	                     "edge that carries TCNT0 from OCR0A to OCR0A + 1. Released from TSM in C, TCNT0 = 0x80 counts to OCR0A = 0x81 " +
	                     "on C + 9 and on to 0x82, setting OCF0A, on C + 17")]
	public void Figure15_10_Ocf0aAtClk8 ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var setup = HeldAtClk8 (0, 0x81, 0x80);
		Assert.Multiple (() => {
			Assert.That (At (mega, setup, sts, Gtccr, 0, lds, Tcnt0, 0xff, 16, 17), Is.EqualTo (new[] { 0x81, 0x82 }), "TCNT0");
			Assert.That (At (mega, setup, sts, Gtccr, 0, lds, Tifr0, 2, 9, 16, 17, 18), Is.EqualTo (new[] { 0, 0, 2, 2 }), "OCF0A");
		});
	}

	[Test (Description = "Figure 15-11 (ATmega2560 16-11), CTC with prescaler (fclk_I/O/8): OCF0A is set and TCNT0 cleared from TOP " +
	                     "to BOTTOM on the same clkI/O edge. CTC with OCR0A = 5, released from TSM in C with TCNT0 = 4: TOP on C + 9, " +
	                     "BOTTOM and OCF0A on C + 17")]
	public void Figure15_11_CtcClearAndOcf0aAtClk8 ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var setup = HeldAtClk8 (0x02, 0x05, 0x04);
		Assert.Multiple (() => {
			Assert.That (At (mega, setup, sts, Gtccr, 0, lds, Tcnt0, 0xff, 16, 17, 18), Is.EqualTo (new[] { 0x05, 0x00, 0x00 }), "TCNT0");
			Assert.That (At (mega, setup, sts, Gtccr, 0, lds, Tifr0, 2, 16, 17, 18), Is.EqualTo (new[] { 0, 2, 2 }), "OCF0A");
		});
	}

	[Test (Description = "15.7.3: \"In fast PWM mode, the counter is incremented until the counter value matches the TOP value. The " +
	                     "counter is then cleared at the following timer clock cycle\"; Figure 15-6 sets the compare flag and TOV0 there " +
	                     "(Table 15-8, mode 7: TOV0 set on TOP). Mode 7 with OCR0A = 0x10 at clk/1, TCNT0 = 0x0F written in C: TOP in " +
	                     "C + 2, BOTTOM with OCF0A and TOV0 in C + 3")]
	public void FastPwmMode7ClearsOnTheClockAfterTop ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var setup = Set (Ocr0A, 0x10) + Set (Tccr0A, 0x03) + Set (Tccr0B, 0x09);
		Assert.Multiple (() => {
			Assert.That (At (mega, setup, sts, Tcnt0, 0x0f, lds, Tcnt0, 0xff, 2, 3, 4), Is.EqualTo (new[] { 0x10, 0x00, 0x01 }), "TCNT0");
			Assert.That (At (mega, setup, sts, Tcnt0, 0x0f, lds, Tifr0, 3, 2, 3, 4), Is.EqualTo (new[] { 0, 3, 3 }), "OCF0A and TOV0");
		});
	}

	[Test (Description = "15.7.4: \"When the counter reaches TOP, it changes the count direction. The TCNT0 value will be equal to TOP " +
	                     "for one timer clock cycle\". Phase correct mode 1 at clk/1, counting up, TCNT0 = 0xFE written in C: 0xFF in " +
	                     "C + 2 only, 0xFE in C + 3, 0xFD in C + 4")]
	public void PhaseCorrectHoldsTopForOneTimerClock ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var setup = Set (Tccr0A, 0x01) + Set (Tccr0B, 0x01);
		Assert.That (At (mega, setup, sts, Tcnt0, 0xfe, lds, Tcnt0, 0xff, 2, 3, 4), Is.EqualTo (new[] { 0xff, 0xfe, 0xfd }));
	}

	[Test (Description = "15.7.4: \"The Timer/Counter Overflow Flag (TOV0) is set each time the counter reaches BOTTOM\"; the chapter " +
	                     "has no phase correct timing diagram, and Figure 16-12 of the same datasheet acts on the clock that leaves TOP. " +
	                     "Mode 1 at clk/1, TCNT0 = 0xFE written in C counting up: TOP in C + 2, BOTTOM in C + 257, TOV0 with the clock " +
	                     "that leaves it, in C + 258")]
	public void PhaseCorrectSetsTov0OnTheClockThatLeavesBottom ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var setup = Set (Tccr0A, 0x01) + Set (Tccr0B, 0x01);
		Assert.Multiple (() => {
			Assert.That (At (mega, setup, sts, Tcnt0, 0xfe, lds, Tcnt0, 0xff, 256, 257, 258), Is.EqualTo (new[] { 0x01, 0x00, 0x01 }), "TCNT0");
			Assert.That (At (mega, setup, sts, Tcnt0, 0xfe, lds, Tifr0, 1, 257, 258, 259), Is.EqualTo (new[] { 0, 1, 1 }), "TOV0");
		});
	}

	[Test (Description = "15.7.2: \"The waveform generated will have a maximum frequency of fOC0 = fclk_I/O/2 when OCR0A is set to zero " +
	                     "(0x00)\". CTC, COM0A = 1 (toggle), OCR0A = 0, TCCR0B = clk/1 written in C: the first count, on C + 2, " +
	                     "toggles OC0A, and every clock after it; each edge reads in PINx from the cycle after it (Figure 14-4)")]
	public void CtcWithOcr0aZeroTogglesEveryClock ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var (pin, bit) = Oc0a (mega);
		var setup = Set (pin + 1, 1 << bit) + Set (Tccr0A, 0x42) + Set (Ocr0A, 0);
		Assert.That (At (mega, setup, sts, Tccr0B, 1, lds, pin, 1 << bit, 2, 3, 4, 5, 6), Is.EqualTo (new[] { 0, 1, 0, 1, 0 }.Select (v => v << bit)));
	}

	[Test (Description = "15.5.1, 15.9.2: \"When writing a logical one to the FOC0A bit, an immediate Compare Match is forced on the " +
	                     "Waveform Generation unit\". COM0A = 3, FOC0A written in C: OC0A is set at the landing and reads in PINx from " +
	                     "C + 2 (Figure 14-4), whether written by OUT or STS and read by IN or LDS")]
	public void Foc0aActsAtTheLanding ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var (pin, bit) = Oc0a (mega);
		var setup = Set (pin + 1, 1 << bit) + Set (Tccr0A, 0xc0);
		Assert.Multiple (() => {
			Assert.That (At (mega, setup, sts, Tccr0B, 0x80, lds, pin, 1 << bit, 2, 3), Is.EqualTo (new[] { 1 << bit, 1 << bit }), "from C + 2");
			if (!lds)
				Assert.That (At (mega, setup, sts, Tccr0B, 0x80, false, pin, 1 << bit, 1), Is.EqualTo (new[] { 0 }), "not yet in C + 1");
		});
	}

	[Test (Description = "15.5.3: \"Be aware that the COM0x1:0 bits are not double buffered together with the compare value. Changing the " +
	                     "COM0x1:0 bits will take effect immediately\"; 15.6: the OC0x Register overrides the port \"if either of the " +
	                     "COM0x1:0 bits are set\". OC0A set by FOC0A, disconnected (the port drives the pin low), then COM0A = 3 written " +
	                     "in C: the pin takes OC0A at the landing and reads high in PINx from C + 2")]
	public void Com0aConnectsThePinAtTheLanding ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var (pin, bit) = Oc0a (mega);
		var setup = Set (pin + 1, 1 << bit) + Set (Tccr0A, 0xc0) + Set (Tccr0B, 0x80) + Set (Tccr0A, 0) + Nops (2);
		Assert.Multiple (() => {
			Assert.That (Run (mega, setup + $"        in r20, 0x{pin:x2}\n") & (1 << bit), Is.Zero, "disconnected: the port's low");
			Assert.That (At (mega, setup, sts, Tccr0A, 0xc0, lds, pin, 1 << bit, 2, 3), Is.EqualTo (new[] { 1 << bit, 1 << bit }), "connected");
			if (!lds)
				Assert.That (At (mega, setup, sts, Tccr0A, 0xc0, false, pin, 1 << bit, 1), Is.EqualTo (new[] { 0 }), "not yet in C + 1");
		});
	}

	[Test (Description = "17.3 (ATmega2560 18.3): \"The synchronization and edge detector logic introduces a delay of 2.5 to 3.5 system " +
	                     "clock cycles from an edge has been applied to the T1/T0 pin to the counter is updated\", three by the rule for " +
	                     "half clocks; \"transitions on the T0 pin will clock the counter even if the pin is configured as an output\" " +
	                     "(15.9.2). The firmware's own PORTD write in C moves T0 at the landing, C + 1: the count is read from C + 4, " +
	                     "on the rising edge with CS0 = 7 and on the falling edge with CS0 = 6")]
	public void T0EdgeCountsThreeCyclesAfterItReachesThePin ([Values] bool sts, [Values] bool lds, [Values] bool mega, [Values] bool falling)
	{
		var (pin, bit) = T0 (mega);
		// T0 an output, at the level before the edge, then the clock select, then the edge written to PORTD in C
		var setup = Set (pin + 1, 1 << bit) + Set (pin + 2, falling ? 1 << bit : 0) + Nops (4) + Set (Tccr0B, falling ? 6 : 7) + Nops (4);
		Assert.That (At (mega, setup, sts, pin + 2, falling ? 0 : 1 << bit, lds, Tcnt0, 0xff, 2, 3, 4, 5), Is.EqualTo (new[] { 0, 0, 1, 1 }));
	}

	[Test (Description = "17.2 (ATmega2560 18.2): \"The number of system clock cycles from when the timer is enabled to the first count " +
	                     "occurs can be from 1 to N+1 system clock cycles\". TCCR0B = clk/8 written in C at each of the eight phases of " +
	                     "the free-running prescaler: the first count comes 1 to 8 cycles after the landing, each once")]
	public void FirstPrescaledCountComesWithinNPlusOneCycles ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var delays = new List<int> ();
		for (var phase = 0; phase < 8; phase++) {
			var setup = Nops (phase);
			var reads = At (mega, setup, sts, Tccr0B, 2, lds, Tcnt0, 0xff, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11);
			// Read in C + k: the count came k - 1 cycles after the landing, which is the start of C + 1
			delays.Add (Array.FindIndex (reads, v => v != 0) + 2 - 1);
		}
		Assert.That (delays.Order (), Is.EqualTo (Enumerable.Range (1, 8)));
	}

	[Test (Description = "17.4.1 (ATmega2560 18.4.1): PSRSYNC \"is normally cleared immediately by hardware, except if the TSM bit is " +
	                     "set\"; TSM: \"the value that is written to the PSRASY and PSRSYNC bits is kept ... When the TSM bit is written " +
	                     "to zero, the PSRASY and PSRSYNC bits are cleared by hardware\". GTCCR written in C reads 0 from C + 1 after " +
	                     "PSRSYNC alone, keeps TSM and PSRSYNC while TSM is set, and reads 0 after TSM is written to zero")]
	public void GtccrReadsBackFromTheCycleAfterTheWrite ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		Assert.Multiple (() => {
			Assert.That (At (mega, "", sts, Gtccr, 0x01, lds, Gtccr, 0xff, 2, 3), Is.EqualTo (new[] { 0, 0 }), "PSRSYNC alone");
			Assert.That (At (mega, "", sts, Gtccr, 0x81, lds, Gtccr, 0xff, 2, 3), Is.EqualTo (new[] { 0x81, 0x81 }), "kept under TSM");
			Assert.That (At (mega, Set (Gtccr, 0x81), sts, Gtccr, 0x00, lds, Gtccr, 0xff, 2, 3), Is.EqualTo (new[] { 0, 0 }), "TSM released");
		});
	}

	[Test (Description = "17.4.1 (ATmega2560 18.4.1), TSM: \"the value that is written to the PSRASY and PSRSYNC bits is kept, hence " +
	                     "keeping the corresponding prescaler reset signals asserted. This ensures that the corresponding Timer/Counters " +
	                     "are halted\": GTCCR = TSM | PSRSYNC written in C halts Timer/Counter0 at clk/8, TSM with PSRSYNC = 0 keeps no " +
	                     "reset asserted and the timer counts on")]
	public void TsmHaltsOnlyWithPsrsyncWrittenOne ([Values] bool sts, [Values] bool lds, [Values] bool mega)
	{
		var setup = Set (Tccr0B, 2) + Nops (20);
		var held = At (mega, setup, sts, Gtccr, 0x81, lds, Tcnt0, 0xff, 2, 40);
		var running = At (mega, setup, sts, Gtccr, 0x80, lds, Tcnt0, 0xff, 2, 40);
		Assert.Multiple (() => {
			Assert.That (held[1], Is.EqualTo (held[0]), "halted");
			Assert.That (running[1] - running[0], Is.InRange (4, 5), "38 cycles at clk/8");
		});
	}

	[Test (Description = "15.9.1 to 15.9.7 (ATmega2560 16.9): the initial value of TCCR0A, TCCR0B, TCNT0, OCR0A, OCR0B, TIMSK0 and TIFR0 " +
	                     "is 0, and 15.6: \"If a system reset occur, the OC0x Register is reset to 0\". Timer/Counter0 running in fast " +
	                     "PWM with OC0A set and its flags raised is reset: every register reads 0, the counter stands still, and OC0A " +
	                     "connected again with COM0A = 1 in CTC shows the register's 0")]
	public void ResetReturnsEveryTimer0RegisterAndOc0aToZero ([Values] bool mega)
	{
		var (pin, bit) = Oc0a (mega);
		var cpu = new AvrCpu (new AsmProgram ("hang:   rjmp hang\n").Compile ().Program, 2048);
		var port = new GpioPort (cpu, mega ? GpioPort.Mega2560PortBConfig : GpioPort.PortBConfig);
		var portD = new GpioPort (cpu, mega ? GpioPort.Mega2560PortDConfig : GpioPort.PortDConfig);
		_ = new TimerPeripheral (cpu, mega ? TimerPeripheral.Mega2560Timer0Config : TimerPeripheral.Timer0Config);
		var oc0a = mega ? port : portD;
		void Step (int n) { for (var i = 0; i < n; i++) { cpu.Cycles++; cpu.Tick (); } }
		cpu.WriteData ((ushort)(pin + 0x21), (byte)(1 << bit));
		cpu.WriteData (0x47, 0x40);
		cpu.WriteData (0x48, 0x50);
		cpu.WriteData (0x44, 0xc3);                      // inverting fast PWM on OC0A: set on the match
		cpu.WriteData (0x6e, 0x07);
		cpu.WriteData (0x45, 0x01);
		Step (360);
		Assert.Multiple (() => {
			Assert.That (cpu.ReadData (0x35) & 7, Is.EqualTo (7), "flags raised before the reset");
			Assert.That (oc0a.GetPinState ((byte)bit), Is.EqualTo (PinState.High), "OC0A set before the reset");
		});
		cpu.Reset ();
		Step (50);
		Assert.Multiple (() => {
			foreach (var register in new ushort[] { 0x44, 0x45, 0x46, 0x47, 0x48, 0x6e, 0x35 })
				Assert.That (cpu.ReadData (register), Is.Zero, $"0x{register:x2} after the reset");
		});
		cpu.WriteData ((ushort)(pin + 0x21), (byte)(1 << bit));
		cpu.WriteData (0x44, 0x42);
		Step (2);
		Assert.That (oc0a.GetPinState ((byte)bit), Is.EqualTo (PinState.Low), "OC0A register 0 after the reset");
	}
}
