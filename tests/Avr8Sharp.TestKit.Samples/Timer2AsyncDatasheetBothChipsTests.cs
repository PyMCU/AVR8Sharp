using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Timer/Counter2 on both chips, against the sentences of "Asynchronous Operation of Timer/Counter2" (ATmega328P 18.9,
/// ATmega2560 20.8, word for word the same here) and the two places of the chapter where the text is at odds with
/// Table 18-8 / Table 20-8. The registers sit at the same addresses on both chips. Registers are written from the host
/// and the clock is stepped without running firmware. At 16 MHz TOSC1 edge k after the AS2 write comes on the first
/// CPU cycle at or after k * 488.28125.
/// </summary>
[TestFixture (false)]
[TestFixture (true)]
public class Timer2AsyncDatasheetBothChipsTests
{
	const int TIFR2 = 0x37;
	const int TIMSK2 = 0x70;
	const int TCCR2A = 0xb0;
	const int TCCR2B = 0xb1;
	const int TCNT2 = 0xb2;
	const int OCR2A = 0xb3;
	const int OCR2B = 0xb4;
	const int ASSR = 0xb6;
	const int DDRB = 0x24;
	const int AS2 = 1 << 5;
	const int TCN2UB = 1 << 4;
	const int OCR2AUB = 1 << 3;
	const int OCR2BUB = 1 << 2;
	const int TCR2AUB = 1 << 1;
	const int TCR2BUB = 1 << 0;
	const int TOV2 = 1;
	const int OCF2A = 2;
	const int COM2A0 = 1 << 6;
	const int WGM21 = 2;
	const int CS20 = 1;

	private readonly bool _mega;
	private AvrTestSimulation _sim = null!;
	private GpioPort _portB = null!;
	private int _oc2a;
	private ulong _c0;

	public Timer2AsyncDatasheetBothChipsTests (bool mega) => _mega = mega;

	[SetUp]
	public void SetUp ()
	{
		if (_mega) {
			var mega = new ArduinoMegaSimulation ();
			_sim = mega;
			_portB = mega.PortB;
			_oc2a = 4;
		} else {
			var uno = new ArduinoUnoSimulation ();
			_sim = uno;
			_portB = uno.PortB;
			_oc2a = 3;
		}
	}

	private void Write (int address, int value) => _sim.Cpu.WriteData ((ushort)address, (byte)value);
	private int Read (int address) => _sim.Cpu.ReadData ((ushort)address);
	private int Assr => _sim.Cpu.Mmio.Data[ASSR];
	private int Tifr2 => _sim.Cpu.Mmio.Data[TIFR2];

	private void Step ()
	{
		_sim.Cpu.Cycles++;
		_sim.Cpu.Tick ();
	}

	private void RunTo (ulong cycle)
	{
		while (_sim.Cpu.Cycles < cycle) Step ();
	}

	// AS2 set now: TOSC1 edges are counted from here
	private void Asynchronous ()
	{
		Write (ASSR, AS2);
		_c0 = _sim.Cpu.Cycles;
	}

	private ulong ToscEdge (ulong k) => _c0 + (k * 15625 + 31) / 32;

	[TestCase (TCNT2, TCN2UB, TestName = "Tcn2ubSetUntilTheSecondToscEdge")]
	[TestCase (OCR2A, OCR2AUB, TestName = "Ocr2aubSetUntilTheSecondToscEdge")]
	[TestCase (OCR2B, OCR2BUB, TestName = "Ocr2bubSetUntilTheSecondToscEdge")]
	[TestCase (TCCR2A, TCR2AUB, TestName = "Tcr2aubSetUntilTheSecondToscEdge")]
	[TestCase (TCCR2B, TCR2BUB, TestName = "Tcr2bubSetUntilTheSecondToscEdge")]
	[Description ("18.9 / 20.8: \"When writing to one of the registers TCNT2, OCR2x, or TCCR2x, the value is transferred to a temporary " +
	              "register, and latched after two positive edges on TOSC1. ... To detect that a transfer to the destination register has " +
	              "taken place, the Asynchronous Status Register - ASSR has been implemented\"")]
	public void UpdateBusyFlagSetUntilTheSecondToscEdge (int register, int busy)
	{
		Asynchronous ();
		RunTo (_c0 + 100);
		Write (register, 1);
		Assert.That (Assr, Is.EqualTo (AS2 | busy));
		RunTo (ToscEdge (2) - 1);
		Assert.That (Assr, Is.EqualTo (AS2 | busy));
		Step ();
		Assert.Multiple (() => {
			Assert.That (Assr, Is.EqualTo (AS2));
			Assert.That (register == TCNT2 ? Read (TCNT2) : _sim.Cpu.Mmio.Data[register], Is.EqualTo (1), "the destination register");
		});
	}

	[Test (Description = "18.9 / 20.8: \"Each of the five mentioned registers have their individual temporary register, which means that " +
	                     "e.g. writing to TCNT2 does not disturb an OCR2x write in progress\": OCR2A written before TOSC1 edge 1 latches on " +
	                     "edge 2, a TCNT2 write after edge 1 latches on edge 3, each with its own value")]
	public void EachRegisterHasItsOwnTemporaryRegister ()
	{
		Asynchronous ();
		RunTo (_c0 + 100);
		Write (OCR2A, 0x55);
		RunTo (ToscEdge (1) + 1);
		Write (TCNT2, 0x22);
		Assert.That (Assr, Is.EqualTo (AS2 | OCR2AUB | TCN2UB));
		RunTo (ToscEdge (2));
		Assert.Multiple (() => {
			Assert.That (Assr, Is.EqualTo (AS2 | TCN2UB), "OCR2A latched, TCNT2 still in transfer");
			Assert.That (_sim.Cpu.Mmio.Data[OCR2A], Is.EqualTo (0x55));
			Assert.That (Read (TCNT2), Is.Zero);
		});
		RunTo (ToscEdge (3));
		Assert.Multiple (() => {
			Assert.That (Assr, Is.EqualTo (AS2));
			Assert.That (Read (TCNT2), Is.EqualTo (0x22));
			Assert.That (_sim.Cpu.Mmio.Data[OCR2A], Is.EqualTo (0x55));
		});
	}

	[Test (Description = "18.9 / 20.8: \"the synchronization of the Interrupt Flags for the asynchronous timer takes 3 processor cycles plus " +
	                     "one timer cycle. The timer is therefore advanced by at least one before the processor can read the timer value " +
	                     "causing the setting of the Interrupt Flag\": OCR2A = 10, TCNT2 leaves 10 on TOSC1 edge 13, OCF2A 3 cycles later " +
	                     "with TCNT2 at 11")]
	public void CompareFlagThreeCyclesAfterTheTimerClock ()
	{
		Asynchronous ();
		Write (OCR2A, 10);
		Write (TCCR2B, CS20);
		RunTo (ToscEdge (13) + 2);
		Assert.That (Tifr2 & OCF2A, Is.Zero);
		Step ();
		Assert.Multiple (() => {
			Assert.That (Tifr2 & OCF2A, Is.EqualTo (OCF2A));
			Assert.That (Read (TCNT2), Is.EqualTo (11));
		});
	}

	[Test (Description = "18.9 / 20.8: the overflow flag takes one timer cycle plus 3 processor cycles: TCNT2 goes from 255 to 0 on " +
	                     "TOSC1 edge 258, TOV2 rises 3 cycles after edge 259, with TCNT2 at 1")]
	public void OverflowFlagOneTimerCyclePlusThreeCycles ()
	{
		Asynchronous ();
		Write (TCCR2B, CS20);
		RunTo (ToscEdge (258));
		Assert.That (Read (TCNT2), Is.Zero);
		RunTo (ToscEdge (259) + 2);
		Assert.That (Tifr2 & TOV2, Is.Zero);
		Step ();
		Assert.Multiple (() => {
			Assert.That (Tifr2 & TOV2, Is.EqualTo (TOV2));
			Assert.That (Read (TCNT2), Is.EqualTo (1));
		});
	}

	[Test (Description = "18.9 / 20.8: \"The Output Compare pin is changed on the timer clock and is not synchronized to the processor " +
	                     "clock\": OC2A (PB3 on the ATmega328P, PB4 on the ATmega2560) toggles on the TOSC1 edge that leaves OCR2A, three " +
	                     "cycles before OCF2A")]
	public void OutputComparePinChangesOnTheTimerClock ()
	{
		Write (DDRB, 1 << _oc2a);
		Asynchronous ();
		Write (OCR2A, 10);
		Write (TCCR2A, COM2A0 | WGM21);
		Write (TCCR2B, CS20);
		RunTo (ToscEdge (13) - 1);
		Assert.That (_portB.GetPinState ((byte)_oc2a), Is.EqualTo (PinState.Low));
		Step ();
		Assert.Multiple (() => {
			Assert.That (_portB.GetPinState ((byte)_oc2a), Is.EqualTo (PinState.High));
			Assert.That (Tifr2 & OCF2A, Is.Zero);
		});
		RunTo (ToscEdge (13) + 3);
		Assert.That (Tifr2 & OCF2A, Is.EqualTo (OCF2A));
	}

	// Normal mode, OC2A toggled on compare match: OCR2A = 10 matches as TCNT2 leaves 10 on TOSC1 edge 13. Written after
	// edge 12, a register is latched on edge 14 and in transfer on edge 13. The next match: 256 clocks later, or with
	// TCNT2 = 11 latched on edge 14, when it leaves 10 on edge 270
	[TestCase (OCR2A, 10, 269UL, TestName = "AnOcr2aWriteInTransferDisablesTheFlagAndThePin")]
	[TestCase (TCNT2, 11, 270UL, TestName = "ATcnt2WriteInTransferDisablesTheFlagAndThePin")]
	[Description ("18.9 / 20.8: \"the Output Compare function is disabled during writing to OCR2x or TCNT2\": the match that falls " +
	              "while the write is in transfer neither sets OCF2A nor toggles OC2A; the next one does both")]
	public void AWriteInTransferDisablesTheOutputCompareFunction (int register, int value, ulong nextMatch)
	{
		Write (DDRB, 1 << _oc2a);
		Asynchronous ();
		Write (OCR2A, 10);
		Write (TCCR2A, COM2A0);
		Write (TCCR2B, CS20);
		RunTo (ToscEdge (12) + 1);
		Write (register, value);
		RunTo (ToscEdge (13) + 3);
		Assert.Multiple (() => {
			Assert.That (Tifr2 & OCF2A, Is.Zero, "no flag on edge 13");
			Assert.That (_portB.GetPinState ((byte)_oc2a), Is.EqualTo (PinState.Low), "no toggle on edge 13");
		});
		RunTo (ToscEdge (nextMatch) - 1);
		Assert.That (_portB.GetPinState ((byte)_oc2a), Is.EqualTo (PinState.Low));
		Step ();
		Assert.That (_portB.GetPinState ((byte)_oc2a), Is.EqualTo (PinState.High), "the next match toggles");
		RunTo (ToscEdge (nextMatch) + 3);
		Assert.That (Tifr2 & OCF2A, Is.EqualTo (OCF2A), "the next match sets the flag");
	}

	[Test (Description = "18.9 / 20.8, the safe procedure for switching clock source: \"Disable the Timer/Counter2 interrupts ... Select " +
	                     "clock source by setting AS2 ... Write new values to TCNT2, OCR2x, and TCCR2x ... Wait for TCN2xUB, OCR2xUB, and " +
	                     "TCR2xUB ... Clear the Timer/Counter2 Interrupt Flags\": once the flags are clear the timer holds the written " +
	                     "values and counts on from them, and no flag is left")]
	public void TheSafeSwitchingProcedureLeavesTheWrittenValues ()
	{
		Write (TIMSK2, 0);
		Asynchronous ();
		Write (TCNT2, 200);
		Write (OCR2A, 50);
		Write (TCCR2B, CS20);
		var waited = 0;
		while ((Assr & 0x1f) != 0 && waited++ < 2000) Step ();
		Write (TIFR2, 0xff);
		Assert.Multiple (() => {
			Assert.That (_sim.Cpu.Cycles, Is.EqualTo (ToscEdge (2)), "the busy flags clear on TOSC1 edge 2");
			Assert.That (Read (TCNT2), Is.EqualTo (200));
			Assert.That (Read (OCR2A), Is.EqualTo (50));
			Assert.That (Read (TCCR2B), Is.EqualTo (CS20));
			Assert.That (Tifr2, Is.Zero);
		});
		RunTo (ToscEdge (3));
		Assert.That (Read (TCNT2), Is.EqualTo (201));
	}

	[TestCase (0, 255, TestName = "Mode0TopIsMax")]
	[TestCase (1, 255, TestName = "Mode1PhaseCorrectTopIs0xFF")]
	[TestCase (2, 100, TestName = "Mode2TopIsOcr2a")]
	[TestCase (3, 255, TestName = "Mode3FastPwmTopIs0xFF")]
	[TestCase (5, 100, TestName = "Mode5PhaseCorrectTopIsOcr2a")]
	[TestCase (7, 100, TestName = "Mode7FastPwmTopIsOcr2a")]
	[Description ("ATmega328P 18.7.4 / ATmega2560 20.4.4 print, in the phase correct section, \"TOP is defined as 0xFF when WGM2:0 = 3, " +
	              "and OCR2A when MGM2:0 = 7\", copied from fast PWM; the section's own first sentence (\"The phase correct PWM mode " +
	              "(WGM22:0 = 1 or 5)\") and Table 18-8 / 20-8 give 0xFF in modes 0, 1, 3 and OCRA in modes 2, 5, 7")]
	public void Timer2TopFollowsTheModeTable (int mode, int top)
	{
		Write (OCR2A, 100);
		Write (TCCR2A, mode & 3);
		Write (TCCR2B, (mode & 4) << 1 | CS20);
		var max = 0;
		var min = 255;
		for (var i = 0; i < 700; i++) {
			Step ();
			max = Math.Max (max, Read (TCNT2));
			if (i > 300) min = Math.Min (min, Read (TCNT2));
		}
		Assert.Multiple (() => {
			Assert.That (max, Is.EqualTo (top));
			Assert.That (min, Is.Zero);
		});
	}

	[TestCase (0, 0, TestName = "Mode0TovAtMax")]
	[TestCase (1, 1, TestName = "Mode1TovAtBottom")]
	[TestCase (3, 0, TestName = "Mode3FastPwmTovAtMax")]
	[TestCase (5, 1, TestName = "Mode5TovAtBottom")]
	[TestCase (7, 0, TestName = "Mode7FastPwmTovAtTop")]
	[Description ("ATmega328P 18.11.7 / ATmega2560 20.10.8 TOV2: \"In PWM mode, this bit is set when Timer/Counter2 changes counting " +
	              "direction at 0x00\", against 18.7.3 \"The Timer/Counter Overflow Flag (TOV2) is set each time the counter reaches TOP\" " +
	              "and Table 18-8 / 20-8 (TOV Flag Set on MAX, BOTTOM, TOP): the fast PWM modes set TOV2 on the wrap from TOP, the phase " +
	              "correct ones at BOTTOM. The counter read on the cycle TOV2 rises: 0 after MAX or TOP, 1 as it leaves BOTTOM")]
	public void Timer2TovColumn (int mode, int tcntAtTov)
	{
		Write (OCR2A, 100);
		Write (TCCR2A, mode & 3);
		Write (TCCR2B, (mode & 4) << 1 | CS20);
		while ((Tifr2 & TOV2) == 0) Step ();
		Write (TIFR2, TOV2);
		while ((Tifr2 & TOV2) == 0) Step ();
		Assert.That (Read (TCNT2), Is.EqualTo (tcntAtTov));
	}
}
