using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The text that the Timer/Counter2 chapter shares with the Timer/Counter0 chapter (ATmega328P 18.4 to 18.7 and Tables
/// 18-2 to 18-9; ATmega2560 20.3 to 20.6 and Tables 20-2 to 20-9, word for word the same), pinned on Timer/Counter2
/// itself on both chips (fixture false: ATmega328P, OC2A PB3, OC2B PD3; true: ATmega2560, OC2A PB4, OC2B PH6). The table
/// rows and levels are written from the host and stepped a cycle at a time; the sentences that give a clock cycle are
/// run as firmware, the write by STS whose second cycle is C (TCCR2A, TCCR2B, TCNT2 and OCR2A are outside the reach of
/// OUT) and the read by IN or LDS in C + k.
/// </summary>
[TestFixture (false)]
[TestFixture (true)]
public class Timer2SharedTextBothChips (bool mega)
{
	const int TIFR2 = 0x37, TCCR2A = 0xb0, TCCR2B = 0xb1, TCNT2 = 0xb2, OCR2A = 0xb3, OCR2B = 0xb4, ASSR = 0xb6;
	const int TOV2 = 1, OCF2A = 2, OCF2B = 4, FOC2A = 0x80, FOC2B = 0x40, WGM22 = 8, CS1 = 1, AS2 = 0x20, EXCLK = 0x40;

	private AvrCpu _cpu = null!;
	private GpioPort _portB = null!, _portOc2b = null!;

	// OC2A and OC2B: the port, the pin, and the data addresses of DDRx and PORTx
	private (GpioPort Port, int Pin, int Ddr, int PortReg) Oc (char channel) => channel == 'A'
		? (_portB, mega ? 4 : 3, 0x24, 0x25)
		: (_portOc2b, mega ? 6 : 3, mega ? 0x101 : 0x2a, mega ? 0x102 : 0x2b);

	// COM2x1:0 in bits 7:6 for A, 5:4 for B; OCR2x; FOC2x
	private static (int Shift, int Ocr, int Foc, int Flag) Channel (char channel) =>
		channel == 'A' ? (6, OCR2A, FOC2A, OCF2A) : (4, OCR2B, FOC2B, OCF2B);

	private AvrCpu Chip (string body = "")
	{
		var source = "        rjmp main\n.org 0x100\nmain:\n" + body + "hang:   rjmp hang\n";
		_cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 8192);
		_portB = new GpioPort (_cpu, mega ? GpioPort.Mega2560PortBConfig : GpioPort.PortBConfig);
		var portD = new GpioPort (_cpu, mega ? GpioPort.Mega2560PortDConfig : GpioPort.PortDConfig);
		_portOc2b = mega ? new GpioPort (_cpu, GpioPort.Mega2560PortHConfig) : portD;
		_ = new TimerPeripheral (_cpu, mega ? TimerPeripheral.Mega2560Timer2Config : TimerPeripheral.Timer2Config);
		return _cpu;
	}

	[SetUp]
	public void SetUp () => Chip ();

	private void Write (int address, int value) => _cpu.WriteData ((ushort)address, (byte)value);
	private int Read (int address) => _cpu.ReadData ((ushort)address);
	private int Tifr2 => _cpu.Mmio.Data[TIFR2];

	private void Step ()
	{
		_cpu.Cycles++;
		_cpu.Tick ();
	}

	private void RunTo (ulong cycle)
	{
		while (_cpu.Cycles < cycle) Step ();
	}

	private bool High (char channel)
	{
		var (port, pin, _, _) = Oc (channel);
		return port.GetPinState ((byte)pin) == PinState.High;
	}

	private void Output (char channel) => Write (Oc (channel).Ddr, 1 << Oc (channel).Pin);

	// ── Table 18-9 / 20-9 ─────────────────────────────────────────────────────────────────────────────────────────

	[TestCase (2, 8)]
	[TestCase (3, 32)]
	[TestCase (4, 64)]
	[TestCase (5, 128)]
	[TestCase (6, 256)]
	[TestCase (7, 1024)]
	[Description ("Table 18-9 / 20-9: CS22:0 = 2..7 select clkT2S/8, /32, /64, /128, /256, /1024 (\"From prescaler\"): TCNT2 counts " +
	              "once every N cycles of the free-running prescaler")]
	public void ClockSelectRows (int cs, int n)
	{
		Write (TCCR2B, cs);
		RunTo ((ulong)(5 * n - 1));
		Assert.That (Read (TCNT2), Is.EqualTo (4));
		RunTo ((ulong)(5 * n));
		Assert.That (Read (TCNT2), Is.EqualTo (5));
	}

	[Test (Description = "Table 18-9 / 20-9: CS22:0 = 1 \"clkT2S/(No prescaling)\", 0 \"No clock source (Timer/Counter stopped)\"; " +
	                     "18.4 / 20.3: \"If no clock source is selected (CS22:0 = 0) the timer is stopped. However, the TCNT2 value can be " +
	                     "accessed by the CPU, regardless of whether clkT2 is present or not\"")]
	public void NoPrescalingStopAndAStoppedCounterReadAndWritten ()
	{
		Write (TCCR2B, CS1);
		RunTo (40);
		var a = Read (TCNT2);
		RunTo (90);
		Assert.That (Read (TCNT2) - a, Is.EqualTo (50), "one count a cycle");
		Write (TCCR2B, 0);
		RunTo (91);
		var stopped = Read (TCNT2);
		RunTo (400);
		Assert.That (Read (TCNT2), Is.EqualTo (stopped), "stopped");
		Write (TCNT2, 0xa5);
		RunTo (800);
		Assert.That (Read (TCNT2), Is.EqualTo (0xa5), "written and read back while stopped");
	}

	// ── Tables 18-2 to 18-7 / 20-2 to 20-7 ────────────────────────────────────────────────────────────────────────

	[TestCase ('A', 1, TestName = "Oc2aTogglesOnCompareMatch")]
	[TestCase ('A', 2, TestName = "Oc2aClearsOnCompareMatch")]
	[TestCase ('A', 3, TestName = "Oc2aSetsOnCompareMatch")]
	[TestCase ('B', 1, TestName = "Oc2bTogglesOnCompareMatch")]
	[TestCase ('B', 2, TestName = "Oc2bClearsOnCompareMatch")]
	[TestCase ('B', 3, TestName = "Oc2bSetsOnCompareMatch")]
	[Description ("Tables 18-2 and 18-5 / 20-2 and 20-5, non-PWM: COM2x1:0 = 01 \"Toggle OC2x on Compare Match\", 10 \"Clear\", 11 " +
	              "\"Set\". Normal mode, OCR2x = 10: the pin moves on the clock that takes TCNT2 from 10 to 11 (cycle 12) and again one " +
	              "period later (cycle 268)")]
	public void NonPwmCompareOutputRows (char channel, int com)
	{
		var (shift, ocr, foc, _) = Channel (channel);
		Output (channel);
		Write (ocr, 10);
		if (com == 2) {
			Write (TCCR2A, 3 << shift);
			Write (TCCR2B, foc); // OC2x = 1 first, so that a clear shows
		}
		Write (TCCR2A, com << shift);
		Write (TCCR2B, CS1);
		var start = High (channel);
		var first = com switch { 1 => !start, 2 => false, _ => true };
		var second = com == 1 ? start : first;
		RunTo (11);
		Assert.That (High (channel), Is.EqualTo (start), "before the match");
		RunTo (12);
		Assert.That (High (channel), Is.EqualTo (first), "the match");
		RunTo (267);
		Assert.That (High (channel), Is.EqualTo (first), "through the period");
		RunTo (268);
		Assert.That (High (channel), Is.EqualTo (second), "the next match");
	}

	[TestCase ('A', false, TestName = "FastPwmOc2aNonInverting")]
	[TestCase ('A', true, TestName = "FastPwmOc2aInverting")]
	[TestCase ('B', false, TestName = "FastPwmOc2bNonInverting")]
	[TestCase ('B', true, TestName = "FastPwmOc2bInverting")]
	[Description ("Tables 18-3 and 18-6 / 20-3 and 20-6: COM2x1:0 = 10 \"Clear OC2x on Compare Match, set OC2x at BOTTOM, (non-inverting " +
	              "mode)\", 11 \"Set OC2x on Compare Match, clear OC2x at BOTTOM, (inverting mode)\". Mode 3, OCR2x = 10: BOTTOM at " +
	              "cycle 257, the match at 268, BOTTOM again at 513")]
	public void FastPwmCompareOutputRows (char channel, bool inverting)
	{
		var (shift, ocr, _, _) = Channel (channel);
		Output (channel);
		Write (ocr, 10);
		Write (TCCR2A, (inverting ? 3 : 2) << shift | 3);
		Write (TCCR2B, CS1);
		foreach (var (cycle, level) in new (ulong, bool)[] {
			         (256, inverting), (257, !inverting), (267, !inverting), (268, inverting), (512, inverting), (513, !inverting) }) {
			RunTo (cycle);
			Assert.That (High (channel), Is.EqualTo (level), $"cycle {cycle}");
		}
	}

	[TestCase ('A', false, TestName = "PhaseCorrectOc2aNonInverting")]
	[TestCase ('A', true, TestName = "PhaseCorrectOc2aInverting")]
	[TestCase ('B', false, TestName = "PhaseCorrectOc2bNonInverting")]
	[TestCase ('B', true, TestName = "PhaseCorrectOc2bInverting")]
	[Description ("Tables 18-4 and 18-7 / 20-4 and 20-7: COM2x1:0 = 10 \"Clear OC2x on Compare Match when up-counting. Set OC2x on " +
	              "Compare Match when down-counting\", 11 the opposite. Mode 1, OCR2x = 10: the up-counting match at cycle 12, the " +
	              "down-counting one at 502, the next up-counting one at 522")]
	public void PhaseCorrectCompareOutputRows (char channel, bool inverting)
	{
		var (shift, ocr, _, _) = Channel (channel);
		Output (channel);
		Write (ocr, 10);
		Write (TCCR2A, (inverting ? 3 : 2) << shift | 1);
		Write (TCCR2B, CS1);
		foreach (var (cycle, level) in new (ulong, bool)[] {
			         (11, false), (12, inverting), (501, inverting), (502, !inverting), (521, !inverting), (522, inverting) }) {
			RunTo (cycle);
			Assert.That (High (channel), Is.EqualTo (level), $"cycle {cycle}");
		}
	}

	[TestCase ('A', 3, TestName = "Com2a01InFastPwmMode3LeavesThePort")]
	[TestCase ('A', 1, TestName = "Com2a01InPhaseCorrectMode1LeavesThePort")]
	[TestCase ('B', 3, TestName = "Com2b01InFastPwmMode3LeavesThePort")]
	[TestCase ('B', 7, TestName = "Com2b01InFastPwmMode7LeavesThePort")]
	[TestCase ('B', 1, TestName = "Com2b01InPhaseCorrectMode1LeavesThePort")]
	[TestCase ('B', 5, TestName = "Com2b01InPhaseCorrectMode5LeavesThePort")]
	[Description ("Tables 18-3 and 18-4 / 20-3 and 20-4: COM2A1:0 = 01 \"WGM22 = 0: Normal Port Operation, OC2A Disconnected\"; Tables " +
	              "18-6 and 18-7 / 20-6 and 20-7: COM2B1:0 = 01 \"Reserved\": the pin keeps PORTx while the timer runs and matches")]
	public void Com01InThePwmModesLeavesThePort (char channel, int mode)
	{
		var (shift, ocr, _, flag) = Channel (channel);
		var (port, pin, ddr, portReg) = Oc (channel);
		Write (portReg, 1 << pin);
		Write (ddr, 1 << pin);
		Write (OCR2A, 100);
		Write (ocr, 10);
		Write (TCCR2A, 1 << shift | mode & 3);
		Write (TCCR2B, (mode & 4) << 1 | CS1);
		for (var i = 0; i < 1100; i++) {
			Step ();
			Assert.That (port.GetPinState ((byte)pin), Is.EqualTo (PinState.High), $"cycle {_cpu.Cycles}");
		}
		Assert.That (Tifr2 & flag, Is.EqualTo (flag), "the matches came");
	}

	[TestCase (5, 40, TestName = "PhaseCorrectMode5TogglesOc2a")]
	[TestCase (7, 22, TestName = "FastPwmMode7TogglesOc2a")]
	[Description ("Tables 18-3 and 18-4 / 20-3 and 20-4: COM2A1:0 = 01 \"WGM22 = 1: Toggle OC2A on Compare Match\"; 18.7.3 / 20.4.3: \"A frequency " +
	              "(with 50% duty cycle) waveform output in fast PWM mode can be achieved by setting OC2x to toggle its logical level on " +
	              "each compare match\". OCR2A = TOP = 10: one match per period of 20 clocks in mode 5 and of 11 in mode 7, so OC2A has " +
	              "a period of 40 and of 22")]
	public void Com2a01WithWgm22TogglesOc2a (int mode, int period)
	{
		Output ('A');
		Write (OCR2A, 10);
		Write (TCCR2A, 1 << 6 | mode & 3);
		Write (TCCR2B, WGM22 | CS1);
		RunTo (100);
		var rises = new List<ulong> ();
		var highs = 0;
		var level = High ('A');
		for (var i = 0; i < 20 * period; i++) {
			Step ();
			if (High ('A')) highs++;
			if (High ('A') && !level) rises.Add (_cpu.Cycles);
			level = High ('A');
		}
		Assert.That (rises.Count, Is.GreaterThan (5));
		Assert.That (rises.Zip (rises.Skip (1), (a, b) => b - a), Is.All.EqualTo ((ulong)period));
		Assert.That (highs, Is.EqualTo (10 * period), "50% duty cycle");
	}

	[TestCase ('A', 3, 255, TestName = "FastPwmOcr2aEqualToMaxIsConstantlyHigh")]
	[TestCase ('B', 7, 100, TestName = "FastPwmOcr2bEqualToTopIsConstantlyHigh")]
	[TestCase ('B', 3, 255, TestName = "FastPwmOcr2bEqualToMaxIsConstantlyHigh")]
	[TestCase ('A', 1, 255, TestName = "PhaseCorrectOcr2aEqualToMaxIsConstantlyHigh")]
	[TestCase ('B', 5, 100, TestName = "PhaseCorrectOcr2bEqualToTopIsConstantlyHigh")]
	[Description ("Tables 18-3, 18-4, 18-6 and 18-7 / 20-3, 20-4, 20-6 and 20-7, note 1: \"A special case occurs when OCR2x equals TOP " +
	              "and COM2x1 is set. In this case, the Compare Match is ignored, but the set or clear is done at BOTTOM\" (TOP in the " +
	              "phase correct tables); 18.7.3 / 20.4.3: \"Setting the OCR2A equal to MAX will result in a constantly high or low output\"; " +
	              "18.7.4 / 20.4.4: \"if set equal to MAX the output will be continuously high for non-inverted PWM mode\"")]
	public void OcrEqualToTopHoldsTheOutput (char channel, int mode, int value)
	{
		var (shift, ocr, _, _) = Channel (channel);
		Output (channel);
		Write (OCR2A, 100);
		Write (ocr, value);
		Write (TCCR2A, 2 << shift | mode & 3);
		Write (TCCR2B, (mode & 4) << 1 | CS1);
		RunTo (600);
		for (var i = 0; i < 1100; i++) {
			Step ();
			Assert.That (High (channel), Is.True, $"cycle {_cpu.Cycles}");
		}
	}

	[Test (Description = "18.7.3 / 20.4.3: \"If the OCR2A is set equal to BOTTOM, the output will be a narrow spike for each MAX+1 timer clock " +
	                     "cycle\": mode 3, non-inverting, OCR2A = 0: OC2A high one clock in 256")]
	public void FastPwmOcr2aAtBottomIsANarrowSpike ()
	{
		Output ('A');
		Write (TCCR2A, 2 << 6 | 3);
		Write (TCCR2B, CS1);
		RunTo (300);
		var high = 0;
		for (var i = 0; i < 512; i++) {
			Step ();
			if (High ('A')) high++;
		}
		Assert.That (high, Is.EqualTo (2));
	}

	[TestCase (false, TestName = "PhaseCorrectOcr2aAtBottomIsContinuouslyLow")]
	[TestCase (true, TestName = "PhaseCorrectOcr2aAtBottomInvertedIsContinuouslyHigh")]
	[Description ("18.7.4 / 20.4.4: \"If the OCR2A is set equal to BOTTOM, the output will be continuously low ... For inverted PWM the output " +
	              "will have the opposite logic values\"")]
	public void PhaseCorrectOcr2aAtBottom (bool inverted)
	{
		Output ('A');
		Write (TCCR2A, (inverted ? 3 : 2) << 6 | 1);
		Write (TCCR2B, CS1);
		RunTo (600);
		for (var i = 0; i < 1100; i++) {
			Step ();
			Assert.That (High ('A'), Is.EqualTo (inverted), $"cycle {_cpu.Cycles}");
		}
	}

	// ── 18.5, 18.5.1, 18.6, 18.6.1, 18.7.2 / 20.5, 20.5.1, 20.6, 20.6.1, 20.4.2 ──────────────────────────────────────────────────────────

	[Test (Description = "18.5 / 20.5: \"The OCR2x Register is double buffered when using any of the Pulse Width Modulation (PWM) modes. " +
	                     "For the Normal and Clear Timer on Compare (CTC) modes of operation, the double buffering is disabled\", and Table " +
	                     "18-8 / 20-8: mode 0 \"Immediate\". Normal mode: OCR2B = 100 written while TCNT2 is 50 makes the match of that pass")]
	public void NormalModeOcrIsWrittenDirectly ()
	{
		Write (OCR2B, 200);
		Write (TCCR2B, CS1);
		while (Read (TCNT2) != 50) Step ();
		Write (OCR2B, 100);
		Write (TIFR2, 0xff);
		while (Read (TCNT2) != 102) Step ();
		Assert.That (Tifr2 & OCF2B, Is.EqualTo (OCF2B));
	}

	[Test (Description = "18.5 / 20.5: \"When the double buffering is enabled, the CPU has access to the OCR2x Buffer Register\", and " +
	                     "\"The double buffering synchronizes the update of the OCR2x Compare Register to either top or bottom\"; Table 18-8 " +
	                     "/ 20-8, fast PWM mode 3: Update of OCRx at BOTTOM. OCR2B written mid-period reads back the new value while the " +
	                     "old one still makes the match of the period")]
	public void FastPwmOcr2bReadsTheBufferAndUpdatesAtBottom ()
	{
		Write (OCR2B, 200);
		Write (TCCR2A, 3);
		Write (TCCR2B, CS1);
		while (Read (TCNT2) != 50) Step ();
		Write (OCR2B, 100);
		Write (TIFR2, 0xff);
		Assert.That (Read (OCR2B), Is.EqualTo (100), "the buffer");
		while (Read (TCNT2) != 150) Step ();
		Assert.That (Tifr2 & OCF2B, Is.Zero, "no match at 100 in this period");
		while (Read (TCNT2) != 202) Step ();
		Assert.That (Tifr2 & OCF2B, Is.EqualTo (OCF2B), "the old 200 matched");
		Write (TIFR2, 0xff);
		while (Read (TCNT2) != 102) Step ();
		Assert.That (Tifr2 & OCF2B, Is.EqualTo (OCF2B), "100 from BOTTOM on");
	}

	[Test (Description = "Table 18-8 / 20-8, phase correct mode 1: Update of OCRx at TOP. OCR2B written on the way up matches only after " +
	                     "TOP, on the way down")]
	public void PhaseCorrectOcr2bUpdatesAtTop ()
	{
		Write (OCR2B, 200);
		Write (TCCR2A, 1);
		Write (TCCR2B, CS1);
		while (Read (TCNT2) != 50) Step ();
		Write (OCR2B, 100);
		Write (TIFR2, 0xff);
		while (Read (TCNT2) != 150) Step ();
		Assert.That (Tifr2 & OCF2B, Is.Zero, "no match at 100 going up");
		while (Read (TCNT2) != 255) Step ();
		Write (TIFR2, 0xff);
		while (Read (TCNT2) != 150) Step ();
		Assert.That (Tifr2 & OCF2B, Is.Zero, "the new value: no match at 200 going down");
		while (Read (TCNT2) != 99) Step ();
		Assert.That (Tifr2 & OCF2B, Is.EqualTo (OCF2B));
	}

	[Test (Description = "18.5.1 / 20.5.1: \"Forcing compare match will not set the OCF2x Flag or reload/clear the timer, but the OC2x " +
	                     "pin will be updated as if a real compare match had occurred\"; 18.11.2 / 20.10.2: \"A FOC2A strobe will not generate " +
	                     "any interrupt, nor will it clear the timer in CTC mode using OCR2A as TOP. The FOC2A bit is always read as zero\". " +
	                     "CTC, OCR2A = 200, COM2A = toggle: FOC2A toggles OC2A, TCNT2 goes on, no OCF2A")]
	public void Foc2aInCtcTogglesNeitherClearsNorFlags ()
	{
		Output ('A');
		Write (OCR2A, 200);
		Write (TCCR2A, 1 << 6 | 2);
		Write (TCCR2B, CS1);
		RunTo (50);
		var before = Read (TCNT2);
		Write (TCCR2B, FOC2A | CS1);
		Assert.Multiple (() => {
			Assert.That (High ('A'), Is.True, "toggled");
			Assert.That (Read (TCNT2), Is.GreaterThanOrEqualTo (before), "not cleared");
			Assert.That (Tifr2 & OCF2A, Is.Zero, "no flag");
			Assert.That (Read (TCCR2B), Is.EqualTo (CS1), "FOC2A reads zero");
		});
	}

	[TestCase (3)]
	[TestCase (1)]
	[TestCase (7)]
	[TestCase (5)]
	[Description ("18.11.2 / 20.10.2: \"The FOC2A bit is only active when the WGM bits specify a non-PWM mode\" (FOC2B the same): in the " +
	                     "PWM modes a strobe leaves OC2A and OC2B at 0")]
	public void Foc2xInAPwmModeDoesNothing (int mode)
	{
		Output ('A');
		Output ('B');
		Write (TCCR2A, 0xf0 | mode & 3);
		Write (TCCR2B, FOC2A | FOC2B | (mode & 4) << 1);
		Assert.Multiple (() => {
			Assert.That (High ('A'), Is.False, "OC2A");
			Assert.That (High ('B'), Is.False, "OC2B");
		});
	}

	[Test (Description = "18.6.1 / 20.6.1: \"A change of the COM2x1:0 bits state will have effect at the first compare match after the " +
	                     "bits are written. For non-PWM modes, the action can be forced to have immediate effect by using the FOC2x strobe " +
	                     "bits\": from set to clear in normal mode, OC2A stays high until the next match; a FOC2A then acts at once")]
	public void ComChangeActsAtTheNextMatch ()
	{
		Output ('A');
		Write (OCR2A, 10);
		Write (TCCR2A, 3 << 6);
		Write (TCCR2B, CS1);
		RunTo (12);
		Assert.That (High ('A'), Is.True, "set by the match");
		RunTo (100);
		Write (TCCR2A, 2 << 6);
		Assert.That (High ('A'), Is.True, "the write itself moves nothing");
		RunTo (267);
		Assert.That (High ('A'), Is.True);
		RunTo (268);
		Assert.That (High ('A'), Is.False, "cleared by the next match");
		Write (TCCR2A, 3 << 6);
		Assert.That (High ('A'), Is.False);
		Write (TCCR2B, FOC2A | CS1);
		Assert.That (High ('A'), Is.True, "forced at once");
	}

	[TestCase ('A')]
	[TestCase ('B')]
	[Description ("18.6 / 20.6: \"The Data Direction Register bit for the OC2x pin (DDR_OC2x) must be set as output before the OC2x value " +
	              "is visible on the pin\", \"The design of the Output Compare pin logic allows initialization of the OC2x state before " +
	              "the output is enabled\": OC2x = 1 set by FOC2x leaves the pin an input until its DDR bit is set")]
	public void Oc2xVisibleOnlyWithTheDirectionAnOutput (char channel)
	{
		var (shift, _, foc, _) = Channel (channel);
		var (port, pin, _, _) = Oc (channel);
		Write (TCCR2A, 3 << shift);
		Write (TCCR2B, foc);
		Assert.That (port.GetPinState ((byte)pin), Is.EqualTo (PinState.Input));
		Output (channel);
		Assert.That (port.GetPinState ((byte)pin), Is.EqualTo (PinState.High));
	}

	[TestCase (0)]
	[TestCase (1)]
	[TestCase (2)]
	[TestCase (3)]
	[TestCase (5)]
	[TestCase (7)]
	[Description ("18.6 / 20.6: \"The general I/O port function is overridden by the Output Compare (OC2x) from the Waveform Generator if " +
	              "either of the COM2x1:0 bits are set ... The port override function is independent of the Waveform Generation mode\"; " +
	              "18.7 / 20.4: \"The Compare Output mode bits do not affect the counting sequence\". With COM2A1 set and the timer stopped, " +
	              "OC2A (0 after reset) shows on the pin, not PORTx = 1, in every mode; and TCNT2 counts alike with and without COM2A")]
	public void OverrideIsIndependentOfTheMode (int mode)
	{
		var (_, pin, _, portReg) = Oc ('A');
		Write (portReg, 1 << pin);
		Output ('A');
		Write (OCR2A, 100);
		Write (TCCR2A, 2 << 6 | mode & 3);
		Write (TCCR2B, (mode & 4) << 1);
		Assert.That (High ('A'), Is.False, "OC2A, not PORTx");
		Write (TCCR2B, (mode & 4) << 1 | CS1);
		var with = new List<int> ();
		for (var i = 0; i < 600; i++) { Step (); with.Add (Read (TCNT2)); }
		Chip ();
		Write (OCR2A, 100);
		Write (TCCR2A, mode & 3);
		Write (TCCR2B, (mode & 4) << 1 | CS1);
		var without = new List<int> ();
		for (var i = 0; i < 600; i++) { Step (); without.Add (Read (TCNT2)); }
		Assert.That (with, Is.EqualTo (without), "the counting sequence");
	}

	[Test (Description = "18.5.3 / 20.5.3: \"The OC2x Register keeps its value even when changing between Waveform Generation modes\": " +
	                     "OC2A set by FOC2A in normal mode stays set through fast PWM and phase correct mode selected with the timer stopped")]
	public void Oc2aKeepsItsValueAcrossModes ()
	{
		Output ('A');
		Write (TCCR2A, 3 << 6);
		Write (TCCR2B, FOC2A);
		Assert.That (High ('A'), Is.True);
		Write (TCCR2A, 3 << 6 | 3);
		Assert.That (High ('A'), Is.True, "fast PWM");
		Write (TCCR2A, 3 << 6 | 1);
		Assert.That (High ('A'), Is.True, "phase correct");
		Write (TCCR2A, 3 << 6 | 2);
		Assert.That (High ('A'), Is.True, "CTC");
	}

	[Test (Description = "18.7.2 / 20.4.2: \"If the new value written to OCR2A is lower than the current value of TCNT2, the counter will " +
	                     "miss the compare match. The counter will then have to count to its maximum value (0xFF) and wrap around starting " +
	                     "at 0x00 before the compare match can occur\", and \"the TOV2 Flag is set in the same timer clock cycle that the " +
	                     "counter counts from MAX to 0x00\". CTC, OCR2A = 100 written while TCNT2 is 150")]
	public void CtcTopWrittenBelowTheCountWrapsThroughMax ()
	{
		Write (OCR2A, 200);
		Write (TCCR2A, 2);
		Write (TCCR2B, CS1);
		while (Read (TCNT2) != 150) Step ();
		Write (OCR2A, 100);
		Write (TIFR2, 0xff);
		while (Read (TCNT2) != 255) Step ();
		Assert.That (Tifr2 & (TOV2 | OCF2A), Is.Zero, "no match and no overflow up to MAX");
		Step ();
		Assert.Multiple (() => {
			Assert.That (Read (TCNT2), Is.Zero, "wrapped");
			Assert.That (Tifr2 & TOV2, Is.EqualTo (TOV2), "TOV2 on MAX to 0x00");
		});
		while (Read (TCNT2) != 100) Step ();
		Assert.That (Tifr2 & OCF2A, Is.Zero);
		Step ();
		Assert.Multiple (() => {
			Assert.That (Read (TCNT2), Is.Zero, "cleared at the new TOP");
			Assert.That (Tifr2 & OCF2A, Is.EqualTo (OCF2A));
		});
	}

	// ── 18.11.8 / 20.10.6, ASSR on both chips ─────────────────────────────────────────────────────────────────────

	[Test (Description = "18.11.8 / 20.10.6 ASSR: bit 7 reserved and read as zero, EXCLK and AS2 R/W, TCN2UB, OCR2AUB, OCR2BUB, TCR2AUB " +
	                     "and TCR2BUB read-only; in synchronous mode a write sets no busy flag")]
	public void AssrBitsAndSynchronousWrites ()
	{
		Write (OCR2A, 5);
		Write (TCCR2B, 0);
		Write (ASSR, 0xff & ~AS2);
		Assert.That (Read (ASSR), Is.EqualTo (EXCLK));
		Write (ASSR, 0xff);
		Assert.That (Read (ASSR), Is.EqualTo (EXCLK | AS2));
	}

	[Test (Description = "18.11.8 / 20.10.6: \"When reading TCNT2, the actual timer value is read. When reading OCR2A, OCR2B, TCCR2A and " +
	                     "TCCR2B the value in the temporary storage register is read\": written in asynchronous mode, OCR2A, OCR2B, TCCR2A " +
	                     "and TCCR2B read the new values at once while their busy flags are set, TCNT2 the counter")]
	public void ReadsDuringTheTransfer ()
	{
		Write (ASSR, AS2);
		RunTo (100);
		Write (TCNT2, 0x50);
		Write (OCR2A, 0x41);
		Write (OCR2B, 0x42);
		Write (TCCR2A, 0x03);
		Write (TCCR2B, 0x00);
		Assert.Multiple (() => {
			Assert.That (Read (ASSR) & 0x1e, Is.EqualTo (0x1e), "TCN2UB, OCR2AUB, OCR2BUB and TCR2AUB set");
			Assert.That (Read (TCNT2), Is.Zero, "the counter");
			Assert.That (Read (OCR2A), Is.EqualTo (0x41));
			Assert.That (Read (OCR2B), Is.EqualTo (0x42));
			Assert.That (Read (TCCR2A), Is.EqualTo (0x03));
		});
	}

	// ── The clock cycles of 18.5.1, 18.5.3, 18.7.2 to 18.7.4 / 20.5.1, 20.5.3, 20.4.2 to 20.4.4, by firmware ──────

	// Runs the program for 1200 cycles and returns r20
	private byte Run (string body)
	{
		var cpu = Chip (body);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 1200; i++) { decoder.Decode (cpu); cpu.Tick (); }
		return cpu.Mmio.Data[20];
	}

	private static string Nops (int n) => string.Concat (Enumerable.Repeat ("        nop\n", n));

	private static string Set (int address, int value) => $"        ldi r16, 0x{value:x2}\n        sts 0x{address:x2}, r16\n";

	// Write of "value" by STS whose second cycle is C, then a read of "address" into r20 in C + k: IN (I/O addresses
	// only) after k - 1 NOPs, or LDS after k - 2; masked
	private int[] At (string setup, int write, int value, bool lds, int address, int mask, params int[] ks) =>
		ks.Select (k => Run (setup + Set (write, value) +
		                     (lds ? Nops (k - 2) + $"        lds r20, 0x{address:x2}\n" : Nops (k - 1) + $"        in r20, 0x{address - 0x20:x2}\n")) & mask)
		  .ToArray ();

	// PINB and the OC2A bit
	private int Pinb => 0x23;
	private int Oc2aBit => 1 << (mega ? 4 : 3);

	[Test (Description = "18.7.3 / 20.4.3: \"In fast PWM mode, the counter is incremented until the counter value matches the TOP value. " +
	                     "The counter is then cleared at the following timer clock cycle\"; Table 18-8 / 20-8, mode 7: TOV flag set on TOP. " +
	                     "Mode 7, OCR2A = 0x10, clk/1, TCNT2 = 0x0F written by STS in C: LDS reads TOP in C + 2, BOTTOM in C + 3; OCF2A " +
	                     "and TOV2 read by IN and by LDS clear in C + 2, set in C + 3")]
	public void FastPwmMode7ClearsOnTheClockAfterTop ([Values] bool lds)
	{
		var setup = Set (OCR2A, 0x10) + Set (TCCR2A, 0x03) + Set (TCCR2B, 0x09);
		Assert.Multiple (() => {
			Assert.That (At (setup, TCNT2, 0x0f, true, TCNT2, 0xff, 2, 3, 4), Is.EqualTo (new[] { 0x10, 0x00, 0x01 }), "TCNT2");
			Assert.That (At (setup, TCNT2, 0x0f, lds, TIFR2, 3, 2, 3, 4), Is.EqualTo (new[] { 0, 3, 3 }), "OCF2A and TOV2");
		});
	}

	[Test (Description = "18.7.4 / 20.4.4: \"When the counter reaches TOP, it changes the count direction. The TCNT2 value will be equal to " +
	                     "TOP for one timer clock cycle\". Mode 1, clk/1, counting up, TCNT2 = 0xFE written by STS in C: LDS reads 0xFF in " +
	                     "C + 2 only, 0xFE in C + 3, 0xFD in C + 4")]
	public void PhaseCorrectHoldsTopForOneTimerClock ()
	{
		var setup = Set (TCCR2A, 0x01) + Set (TCCR2B, 0x01);
		Assert.That (At (setup, TCNT2, 0xfe, true, TCNT2, 0xff, 2, 3, 4), Is.EqualTo (new[] { 0xff, 0xfe, 0xfd }));
	}

	[Test (Description = "18.7.4 / 20.4.4: \"The Timer/Counter Overflow Flag (TOV2) is set each time the counter reaches BOTTOM\", with " +
	                     "Figure 18-7 / 20-5 (TOVn Interrupt Flag Set at BOTTOM) and Table 18-8 / 20-8 (TOV2 set on BOTTOM in mode 1), " +
	                     "on the clock that leaves it as for Timer/Counter0. Mode 1, clk/1, TCNT2 = 0xFE written by STS in C: BOTTOM in " +
	                     "C + 257, TOV2 read by IN and by LDS from C + 258")]
	public void PhaseCorrectSetsTov2OnTheClockThatLeavesBottom ([Values] bool lds)
	{
		var setup = Set (TCCR2A, 0x01) + Set (TCCR2B, 0x01);
		Assert.Multiple (() => {
			Assert.That (At (setup, TCNT2, 0xfe, true, TCNT2, 0xff, 256, 257, 258), Is.EqualTo (new[] { 0x01, 0x00, 0x01 }), "TCNT2");
			Assert.That (At (setup, TCNT2, 0xfe, lds, TIFR2, 1, 257, 258, 259), Is.EqualTo (new[] { 0, 1, 1 }), "TOV2");
		});
	}

	[Test (Description = "18.7.2 / 20.4.2: \"The waveform generated will have a maximum frequency of fOC2A = fclk_I/O/2 when OCR2A is set " +
	                     "to zero (0x00)\". CTC, COM2A = toggle, OCR2A = 0, TCCR2B = clk/1 written by STS in C: the first count, on C + 2, " +
	                     "toggles OC2A, and every clock after it; PINB reads each edge from the cycle after it (Figure 14-4 / 13-4)")]
	public void CtcWithOcr2aZeroTogglesEveryClock ([Values] bool lds)
	{
		var setup = Set (0x24, Oc2aBit) + Set (TCCR2A, 0x42) + Set (OCR2A, 0);
		Assert.That (At (setup, TCCR2B, 1, lds, Pinb, Oc2aBit, 2, 3, 4, 5, 6), Is.EqualTo (new[] { 0, 1, 0, 1, 0 }.Select (v => v * Oc2aBit)));
	}

	[Test (Description = "18.5.1 / 20.5.1 and 18.11.2 / 20.10.2: \"When writing a logical one to the FOC2A bit, an immediate Compare Match " +
	                     "is forced on the Waveform Generation unit\". COM2A = set, FOC2A written by STS in C: OC2A is set at the landing " +
	                     "and PINB reads it from C + 2, by IN and by LDS; IN in C + 1 does not")]
	public void Foc2aActsAtTheLanding ([Values] bool lds)
	{
		var setup = Set (0x24, Oc2aBit) + Set (TCCR2A, 0xc0);
		Assert.Multiple (() => {
			Assert.That (At (setup, TCCR2B, 0x80, lds, Pinb, Oc2aBit, 2, 3), Is.EqualTo (new[] { Oc2aBit, Oc2aBit }), "from C + 2");
			Assert.That (At (setup, TCCR2B, 0x80, false, Pinb, Oc2aBit, 1), Is.EqualTo (new[] { 0 }), "not yet in C + 1");
		});
	}

	[Test (Description = "18.5.3 / 20.5.3: \"Be aware that the COM2x1:0 bits are not double buffered together with the compare value. " +
	                     "Changing the COM2x1:0 bits will take effect immediately\". OC2A set by FOC2A, disconnected (the port drives the pin " +
	                     "low), then COM2A = 3 written by STS in C: the pin takes OC2A at the landing and PINB reads high from C + 2, by IN " +
	                     "and by LDS; IN in C + 1 does not")]
	public void Com2aConnectsThePinAtTheLanding ([Values] bool lds)
	{
		var setup = Set (0x24, Oc2aBit) + Set (TCCR2A, 0xc0) + Set (TCCR2B, 0x80) + Set (TCCR2A, 0) + Nops (2);
		Assert.Multiple (() => {
			Assert.That (Run (setup + "        in r20, 0x03\n") & Oc2aBit, Is.Zero, "disconnected: the port's low");
			Assert.That (At (setup, TCCR2A, 0xc0, lds, Pinb, Oc2aBit, 2, 3), Is.EqualTo (new[] { Oc2aBit, Oc2aBit }), "connected");
			Assert.That (At (setup, TCCR2A, 0xc0, false, Pinb, Oc2aBit, 1), Is.EqualTo (new[] { 0 }), "not yet in C + 1");
		});
	}
}
