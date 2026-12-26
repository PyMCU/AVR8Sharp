using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Timer/Counter2 on its crystal waking the chip, on the Arduino Uno (ATmega328P, 18.9) and the Arduino Mega
/// (ATmega2560, 20.8), with firmware and each preset's 16K CK oscillator start-up from power-save. At 16 MHz TOSC1 edge
/// k after the AS2 write comes on the first CPU cycle at or after k * 488.28125.
/// </summary>
[TestFixture (false)]
[TestFixture (true)]
public class Timer2AsyncSleepBothChipsTests
{
	const int TIFR2 = 0x37;
	const int SMCR = 0x53;
	const int TIMSK2 = 0x70;
	const int TCCR2A = 0xb0;
	const int TCCR2B = 0xb1;
	const int TCNT2 = 0xb2;
	const int OCR2A = 0xb3;
	const int ASSR = 0xb6;
	const int AS2 = 1 << 5;
	const int OCF2A = 2;

	private readonly bool _mega;
	private AvrTestSimulation _sim = null!;
	private ulong _c0;

	public Timer2AsyncSleepBothChipsTests (bool mega) => _mega = mega;

	// Byte addresses of the vectors, and the interrupt response: two bytes of PC pushed on the ATmega328P, three on the
	// ATmega2560 ("four clock cycles minimum" / "five clock cycles minimum", Interrupt Response Time)
	private int CompA => _mega ? 0x34 : 0x1c;
	private int Ovf => _mega ? 0x3c : 0x24;
	private ulong Response => _mega ? 5UL : 4UL;

	[SetUp]
	public void SetUp () => _sim = _mega ? new ArduinoMegaSimulation () : new ArduinoUnoSimulation ();

	private void Write (int address, int value) => _sim.Cpu.WriteData ((ushort)address, (byte)value);
	private int Read (int address) => _sim.Cpu.ReadData ((ushort)address);
	private ulong ToscEdge (ulong k) => _c0 + (k * 15625 + 31) / 32;
	private int R (int n) => _sim.Data[n];

	private void Asynchronous ()
	{
		Write (ASSR, AS2);
		_c0 = _sim.Cpu.Cycles;
	}

	private ulong RunToWord (int byteAddress)
	{
		_sim.RunUntil (s => s.Cpu.Pc == (uint)(byteAddress / 2), 1_000_000);
		return _sim.Cpu.Cycles;
	}

	// The overflow wakes the chip; with the datasheet's algorithm the main line waits for OCR2BUB before it sleeps again
	private string OverflowLoop (int smcr, bool algorithm) => OverflowLoop (Ovf, smcr, algorithm);

	internal static string OverflowLoop (int ovf, int smcr, bool algorithm) => $@"
        .org 0
        jmp main
        .org {ovf}
        inc r21
        reti
main:   ldi r16, 0x20
        sts 0xb6, r16       ; ASSR = AS2
        ldi r16, 0x01
        sts 0xb1, r16       ; TCCR2B: the crystal undivided, an overflow every 125,000 cycles
        sts 0x70, r16       ; TIMSK2 = TOIE2
wait:   lds r17, 0xb6
        andi r17, 0x1f
        brne wait
        ldi r16, {smcr}
        out 0x33, r16
        sei
loop:   sleep
        inc r20
" + (algorithm ? @"
        sts 0xb4, r16       ; OCR2B
w2:     lds r17, 0xb6
        andi r17, 0x04      ; OCR2BUB
        brne w2
" : "") + @"
        rjmp loop
";

	[TestCase (0x07, 8, TestName = "PowerSaveKeepsTheOscillator")]
	[TestCase (0x0F, 8, TestName = "ExtendedStandbyKeepsTheOscillator")]
	[TestCase (0x05, 0, TestName = "PowerDownStopsTheOscillator")]
	[TestCase (0x0D, 0, TestName = "StandbyStopsTheOscillator")]
	[Description ("18.9 / 20.8: \"When the asynchronous operation is selected, the 32.768kHz Oscillator for Timer/Counter2 is always running, " +
	              "except in Power-down and Standby modes\": in 1.1 million cycles of sleep the overflow wakes the chip eight times from " +
	              "power-save and extended standby, never from power-down and standby")]
	public void TheOscillatorRunsExceptInPowerDownAndStandby (int smcr, int wakes)
	{
		_sim.WithAsm (OverflowLoop (smcr, true));
		_sim.RunCycles (1_100_000);
		Assert.That (R (21), Is.EqualTo (wakes));
	}

	[TestCase (0x03, TestName = "AdcNoiseReduction")]
	[TestCase (0x07, TestName = "PowerSave")]
	[Description ("18.9 / 20.8: \"the following algorithm can be used to ensure that one TOSC1 cycle has elapsed: Write a value to TCCR2x, " +
	              "TCNT2, or OCR2x. Wait until the corresponding Update Busy Flag in ASSR returns to zero. Enter Power-save or ADC Noise " +
	              "Reduction mode\": with it, each overflow wakes the chip once and none is lost, on both chips")]
	public void TheAlgorithmGivesOneWakeUpPerOverflow (int smcr)
	{
		_sim.WithAsm (OverflowLoop (smcr, true));
		_sim.RunCycles (1_100_000);
		Assert.Multiple (() => {
			Assert.That (R (21), Is.EqualTo (8), "interrupts");
			Assert.That (R (20), Is.EqualTo (8), "wake-ups");
		});
	}

	// Host: TOSC1 from cycle 0, TCCR2B = 1, TOIE2, power-save. Firmware: SEI, SLEEP, then a slide of NOPs that lets the
	// host look at TCNT2 on every cycle
	private string SleepThenNops (int vector) => $@"
        .org 0
        jmp main
        .org {vector}
        reti
main:   sei
        sleep
" + string.Concat (Enumerable.Repeat ("        nop\n", 1200)) + "        rjmp main\n";

	private void PowerSaveOnOverflow ()
	{
		Asynchronous ();
		Write (TCCR2B, 1);
		Write (TIMSK2, 1);
		Write (SMCR, 0x07);
	}

	[Test (Description = "18.9 / 20.8: \"When the interrupt condition is met, the wake up process is started on the following cycle of the " +
	                     "timer clock ... After wake-up, the MCU is halted for four cycles, it executes the interrupt routine, and resumes " +
	                     "execution from the instruction following SLEEP\": the wake-up starts on TOSC1 edge 259 (TOV2 rises 3 cycles " +
	                     "later), the vector runs after the 16K CK start-up, the four cycles and the interrupt response, and RETI returns to the instruction after SLEEP")]
	public void WakeUpFromPowerSaveRunsTheVectorAndResumesAfterSleep ()
	{
		_sim.WithAsm (SleepThenNops (Ovf));
		PowerSaveOnOverflow ();
		var vector = RunToWord (Ovf);
		var main = (int)(_mega ? 0x3e : 0x26);
		_sim.RunInstructions (1);
		Assert.Multiple (() => {
			Assert.That (vector, Is.EqualTo (ToscEdge (259) + 16384 + 4 + Response));
			Assert.That (_sim.Cpu.Pc, Is.EqualTo ((uint)(main / 2 + 2)), "the instruction after SLEEP");
		});
	}

	[Test (Description = "18.9 / 20.8: \"When waking up from Power-save mode, and the I/O clock (clkI/O) again becomes active, TCNT2 will read " +
	                     "as the previous value (before entering sleep) until the next rising TOSC1 edge\", and the recommended procedure " +
	                     "(\"Write any value to either of the registers OCR2x or TCCR2x. Wait for the corresponding Update Busy Flag to be " +
	                     "cleared. Read TCNT2\") gives the counter: the value read changes on the first TOSC1 edge after the clocks are back")]
	public void Tcnt2ReadsTheValueFromBeforeTheSleepUntilTheNextToscEdge ()
	{
		_sim.WithAsm (SleepThenNops (Ovf));
		PowerSaveOnOverflow ();
		var vector = RunToWord (Ovf);
		var awake = vector - 4 - Response;          // clkI/O back
		ulong k = 259;
		while (ToscEdge (k) <= awake) k++;
		var changed = 0UL;
		var value = 0;
		while (_sim.Cpu.Cycles < ToscEdge (k) + 10) {
			value = Read (TCNT2);
			if (value != 0) { changed = _sim.Cpu.Cycles; break; }
			_sim.RunInstructions (1);
		}
		Assert.Multiple (() => {
			Assert.That (changed, Is.EqualTo (ToscEdge (k)), "the first rising TOSC1 edge after the clocks are back");
			Assert.That (value, Is.EqualTo ((int)((k - 2) % 256)), "the counter from then on");
		});
		Write (TCCR2A, 0);
		while ((_sim.Data[ASSR] & 0x02) != 0) _sim.RunInstructions (1);
		var at = _sim.Cpu.Cycles;
		var j = k;
		while (ToscEdge (j + 1) <= at) j++;
		Assert.That (Read (TCNT2), Is.EqualTo ((int)((j - 2) % 256)), "the recommended procedure");
	}

	[Test (Description = "18.9 / 20.8: \"When entering Power-save or ADC Noise Reduction mode after having written to TCNT2, OCR2x, or " +
	                     "TCCR2x, the user must wait until the written register has been updated if Timer/Counter2 is used to wake up the " +
	                     "device. Otherwise, the MCU will enter sleep mode before the changes are effective\": a TCCR2B write followed at " +
	                     "once by SLEEP is latched while the chip sleeps, and the timer it starts wakes it")]
	public void ATccr2bWriteLatchesDuringTheSleep ()
	{
		_sim.WithAsm ($@"
        .org 0
        jmp main
        .org {Ovf}
        inc r21
        reti
main:   ldi r16, 1
        sts 0xb1, r16       ; TCCR2B, in transfer
        sei
loop:   sleep
        rjmp loop
");
		Asynchronous ();
		Write (TIMSK2, 1);
		Write (SMCR, 0x07);
		_sim.RunCycles ((long)(ToscEdge (2) + 1));
		Assert.Multiple (() => {
			Assert.That (_sim.Cpu.IsSleeping, Is.True);
			Assert.That (_sim.Data[ASSR], Is.EqualTo (AS2), "TCR2BUB cleared in the sleep");
			Assert.That (_sim.Data[TCCR2B], Is.EqualTo (1));
		});
		_sim.RunCycles (200_000);
		Assert.That (R (21), Is.EqualTo (1), "the overflow woke the chip");
	}

	[Test (Description = "18.9 / 20.8: \"the Output Compare function is disabled during writing to OCR2x or TCNT2. If the write cycle is " +
	                     "not finished, and the MCU enters sleep mode before the corresponding OCR2xUB bit returns to zero, the device will " +
	                     "never receive a compare match interrupt\": OCR2A rewritten as TCNT2 reaches it and SLEEP at once: the match on " +
	                     "TOSC1 edge 13 sets no flag and wakes nothing; the emulator lets the match a period later (edge 269) wake the chip")]
	public void ACompareMatchDuringAnOcr2aWriteDoesNotWakeTheChip ()
	{
		_sim.WithAsm ($@"
        .org 0
        jmp main
        .org {CompA}
        inc r21
        reti
main:   ldi r18, 10
w:      lds r17, 0xb2
        cpi r17, 10
        brne w
        sts 0xb3, r18       ; OCR2A, in transfer on edge 13
        sei
        sleep
        inc r20
        rjmp main
");
		Asynchronous ();
		Write (OCR2A, 10);
		Write (TCCR2B, 1);
		Write (TIMSK2, 2);
		Write (SMCR, 0x07);
		_sim.RunCycles ((long)(ToscEdge (13) + 4));
		Assert.Multiple (() => {
			Assert.That (_sim.Cpu.IsSleeping, Is.True);
			Assert.That (_sim.Data[ASSR] & 0x08, Is.EqualTo (0x08), "OCR2AUB still set on edge 13");
			Assert.That (_sim.Data[TIFR2] & OCF2A, Is.Zero, "no compare match on edge 13");
		});
		var vector = RunToWord (CompA);
		Assert.That (vector, Is.EqualTo (ToscEdge (269) + 16384 + 4 + Response));
	}
}

/// <summary>
/// The ATmega328P's own rule for re-entering sleep (18.9); the ATmega2560's 20.8 says the opposite
/// (Mega2560Timer2SleepRule.AdcNoiseReductionReenteredAtOnceFailsToWakeUp).
/// </summary>
[TestFixture]
public class Mega328Timer2SleepAgainTests
{
	[Test (Description = "ATmega328P 18.9: \"If re-entering sleep mode within the TOSC1 cycle, the interrupt will immediately occur and the " +
	                     "device wake up again. The result is multiple interrupts and wake-ups within one TOSC1 cycle from the first " +
	                     "interrupt\", in ADC Noise Reduction mode (no oscillator start-up): several wake-ups from the first overflow " +
	                     "(TOSC1 edge 259 plus 3 cycles), none once its TOSC1 cycle is over")]
	public void Mega328AdcNoiseReductionReenteredAtOnceWakesAgainWithinTheToscCycle ()
	{
		var uno = new ArduinoUnoSimulation ();
		uno.WithAsm (Timer2AsyncSleepBothChipsTests.OverflowLoop (0x24, 0x03, false));
		uno.RunUntil (s => s.Data[21] != 0, 1_000_000);
		// One TOSC1 cycle is under 489 CPU cycles
		uno.RunCycles (1000);
		var wakes = uno.Data[21];
		uno.RunCycles (100_000);
		Assert.Multiple (() => {
			Assert.That (wakes, Is.GreaterThan (1), "wake-ups within the TOSC1 cycle of the first interrupt");
			Assert.That (uno.Data[21], Is.EqualTo (wakes), "none after it, until the next overflow");
			Assert.That (uno.Data[20], Is.EqualTo (wakes));
		});
	}
}
