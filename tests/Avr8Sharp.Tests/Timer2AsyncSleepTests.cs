using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AVR8Sharp.Core.Utils;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Timer/Counter2 on its crystal against the rest of "Asynchronous Operation of Timer/Counter2" (ATmega328P
/// datasheet 18.9): the compare function disabled while a write is in transfer, TCNT2 as read after a wake-up, and
/// the interrupt that comes again when the chip sleeps again within the TOSC1 cycle. At 16 MHz TOSC1 edge k comes on
/// the first CPU cycle at or after k * 488.28125.
/// </summary>
[TestFixture]
public class Timer2AsyncSleep : AvrTestBase
{
	const int TIFR2 = 0x37;
	const int TCCR2B = 0xb1;
	const int TCNT2 = 0xb2;
	const int OCR2A = 0xb3;
	const int OCR2B = 0xb4;
	const int ASSR = 0xb6;
	const int AS2 = 1 << 5;
	const int OCF2A = 2;
	const int CS20 = 1;

	private TimerPeripheral _timer2 = null!;

	protected override void SetupPeripherals ()
	{
		_timer2 = new TimerPeripheral (Cpu, TimerPeripheral.Timer2Config);
	}

	private void RunTo (ulong cycle)
	{
		while (Cpu.Cycles < cycle) {
			Cpu.Cycles = Math.Min (cycle, Math.Max (Cpu.Cycles + 1, Cpu._nextEventCycle));
			Cpu.Tick ();
		}
	}

	private static ulong ToscEdge (ulong k) => (k * 15625 + 31) / 32;

	// OCR2A = 10, counting from TOSC1 edge 3: TCNT2 leaves 10 on edge 13, and OCF2A follows 3 cycles later
	private void StartWithCompareOn13 ()
	{
		Cpu.WriteData (ASSR, AS2);
		Cpu.WriteData (OCR2A, 10);
		Cpu.WriteData (TCCR2B, CS20);
	}

	// The next match: a period of 256 clocks later, or with TCNT2 = 11 latched on edge 14, when it leaves 10 on 270
	[TestCase (OCR2A, 10, 269UL, TestName = "AnOcr2aWriteInTransferDisablesCompareA")]
	[TestCase (TCNT2, 11, 270UL, TestName = "ATcnt2WriteInTransferDisablesCompareA")]
	public void AWriteInTransferDisablesTheCompare (int register, int value, ulong nextMatch)
	{
		StartWithCompareOn13 ();
		// Written after edge 12, latched on edge 14: in transfer on edge 13
		RunTo (ToscEdge (12) + 1);
		Cpu.WriteData ((ushort)register, (byte)value);
		RunTo (ToscEdge (13) + 3);
		Assert.That (Cpu.Mmio.Data[TIFR2] & OCF2A, Is.Zero, "the match on edge 13");
		// The next one comes as usual
		RunTo (ToscEdge (nextMatch) + 2);
		Assert.That (Cpu.Mmio.Data[TIFR2] & OCF2A, Is.Zero, "before the next match");
		RunTo (ToscEdge (nextMatch) + 3);
		Assert.That (Cpu.Mmio.Data[TIFR2] & OCF2A, Is.EqualTo (OCF2A), "the next match");
	}

	[Test (Description = "An OCR2B write in transfer leaves compare A alone: the text ties each channel to its own OCR2xUB")]
	public void AnOcr2bWriteLeavesCompareA ()
	{
		StartWithCompareOn13 ();
		RunTo (ToscEdge (12) + 1);
		Cpu.WriteData (OCR2B, 50);
		RunTo (ToscEdge (13) + 2);
		Assert.That (Cpu.Mmio.Data[TIFR2] & OCF2A, Is.Zero);
		RunTo (ToscEdge (13) + 3);
		Assert.That (Cpu.Mmio.Data[TIFR2] & OCF2A, Is.EqualTo (OCF2A));
	}

	// avr-gcc 8.5 -Os for the ATmega328P:
	//   ISR(TIMER2_COMPA_vect) { WAKES++; }
	//   ASSR = _BV(AS2); OCR2A = 20; TCCR2B = _BV(CS20); while (ASSR & 0x1f); TIFR2 = 0xff; TIMSK2 = _BV(OCIE2A);
	//   set_sleep_mode(SLEEP_MODE_PWR_SAVE); sei();
	//   BEFORE = TCNT2; sleep_mode(); AFTER = TCNT2; for (i = 0; i < 250; i++) nop; LATER = TCNT2; for (;;) {}
	//   with WAKES, BEFORE, AFTER, LATER the bytes at 0x0700 to 0x0703
	private const string HeldRead =
		":100000000C9434000C943E000C943E000C943E0082\n" +
		":100010000C943E000C943E000C943E000C94400066\n" +
		":100020000C943E000C943E000C943E000C943E0058\n" +
		":100030000C943E000C943E000C943E000C943E0048\n" +
		":100040000C943E000C943E000C943E000C943E0038\n" +
		":100050000C943E000C943E000C943E000C943E0028\n" +
		":100060000C943E000C943E0011241FBECFEFD8E04C\n" +
		":10007000DEBFCDBF0E9450000C947F000C940000A6\n" +
		":100080008F938FB78F93EF93FF93E0E0F7E080813A\n" +
		":100090008F5F8083FF91EF918F918FBF8F91189524\n" +
		":1000A00080E28093B60084E18093B30081E0809386\n" +
		":1000B000B1008091B6008F71E1F78FEF87BB82E0CE\n" +
		":1000C0008093700083B7817F866083BF789480912E\n" +
		":1000D000B2008093010783B7816083BF889583B79F\n" +
		":1000E0008E7F83BF8091B200809302078AEF000069\n" +
		":1000F0008150E9F78091B20080930307FFCFF89415\n" +
		":02010000FFCF2F\n" +
		":00000001FF\n";

	// As above, the main line only: for (;;) sleep_mode();
	private const string SleepAgain =
		":100000000C9434000C943E000C943E000C943E0082\n" +
		":100010000C943E000C943E000C943E000C94400066\n" +
		":100020000C943E000C943E000C943E000C943E0058\n" +
		":100030000C943E000C943E000C943E000C943E0048\n" +
		":100040000C943E000C943E000C943E000C943E0038\n" +
		":100050000C943E000C943E000C943E000C943E0028\n" +
		":100060000C943E000C943E0011241FBECFEFD8E04C\n" +
		":10007000DEBFCDBF0E9450000C946F000C940000B6\n" +
		":100080008F938FB78F93EF93FF93E0E0F7E080813A\n" +
		":100090008F5F8083FF91EF918F918FBF8F91189524\n" +
		":1000A00080E28093B60084E18093B30081E0809386\n" +
		":1000B000B1008091B6008F71E1F78FEF87BB82E0CE\n" +
		":1000C0008093700083B7817F866083BF789483B705\n" +
		":1000D000816083BF889583B78E7F83BFF8CFF89404\n" +
		":0200E000FFCF50\n" +
		":00000001FF\n";

	private NativeLutDecoder Load (string hex)
	{
		var flash = new byte[Cpu.ProgBytes.Length];
		IntelHex.Parse (hex, flash);
		Cpu.LoadProgram (flash);
		return new NativeLutDecoder ();
	}

	[Test (Description = "After a wake-up from power-save TCNT2 reads as before the sleep until the next TOSC1 edge")]
	public void Tcnt2ReadsTheValueFromBeforeTheSleepUntilTheNextToscEdge ()
	{
		var decoder = Load (HeldRead);
		decoder.RunUntil (Cpu, 40_000);
		var before = Cpu.Mmio.Data[0x701];
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[0x700], Is.EqualTo (1), "woken once");
			Assert.That (Cpu.Mmio.Data[0x702], Is.EqualTo (before), "TCNT2 right after the wake-up");
			// The match took TCNT2 from 20 to 21; two TOSC1 edges go by in the 1,000 cycles of the loop
			Assert.That (Cpu.Mmio.Data[0x703], Is.EqualTo (23), "TCNT2 a thousand cycles later");
		});
	}

	[Test (Description = "Sleeping again within the TOSC1 cycle of the interrupt wakes the chip again, and only within it")]
	public void SleepingAgainWithinTheToscCycleWakesAgain ()
	{
		var decoder = Load (SleepAgain);
		decoder.RunUntil (Cpu, 40_000);
		var wakes = Cpu.Mmio.Data[0x700];
		decoder.RunUntil (Cpu, 60_000);
		Assert.Multiple (() => {
			Assert.That (wakes, Is.GreaterThan (1), "wake-ups from one compare match");
			Assert.That (Cpu.Mmio.Data[0x700], Is.EqualTo (wakes), "none once the TOSC1 cycle is over");
		});
	}
}

/// <summary>
/// Timer/Counter2 of the ATmega2560 on its crystal, where its chapter (20.8) differs from the ATmega328P's.
/// </summary>
[TestFixture]
public class Timer2AsyncSleep2560
{

	[Test (Description = "ATmega2560 20.8: \"The interrupt logic needs one TOSC1 cycle to be reset. If the time between " +
	                     "wake-up and re-entering sleep mode is less than one TOSC1 cycle, the interrupt will not occur, and " +
	                     "the device will fail to wake up.\" (the ATmega328P's 18.9 says the opposite, which SleepingAgainWithinTheToscCycleWakesAgain pins)")]
	public void ReenteringPowerSaveWithinOneTosc1CycleFailsToWakeUp ()
	{
		const string firmware = @"
        RJMP main
.org 0x3C               ; TIMER2 OVF of the ATmega2560 (word 0x1E)
        INC r21
        RETI
main:   LDI r16, 0x20   ; ASSR = AS2
        STS 0xb6, r16
        LDI r16, 0x01
        STS 0xb1, r16   ; TCCR2B: the crystal undivided, an overflow every 125,000 cycles
        STS 0x70, r16   ; TIMSK2 = TOIE2
wait:   LDS r17, 0xb6
        ANDI r17, 0x01  ; TCR2BUB
        BRNE wait
        LDI r16, 0x07   ; SMCR = SE, power-save
        OUT 0x33, r16
        SEI
loop:   SLEEP           ; back to sleep at once after each wake-up, well within one TOSC1 cycle
        INC r20
        RJMP loop
";
		var cpu = new AVR8Sharp.Core.Cpu (new Avr8Sharp.Tests.Utils.AsmProgram (firmware).Compile ().Program, 8192);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer2Config);

		new AVR8Sharp.Core.Decoders.NativeLutDecoder ().RunUntil (cpu, 1_010_000);

		Assert.That (cpu.Mmio.Data[21], Is.EqualTo (1), "the first overflow wakes the device, which then fails to wake up");
	}

	[Test (Description = "ATmega2560 20.8: the interrupt lost to a too-early sleep is that sleep's only. Woken by INT0 and " +
	                     "awake for several TOSC1 cycles, the logic is reset: the next overflow wakes the chip")]
	public void AnOverflowAfterAnotherWakeAndAProperSleepWakesTheChip ()
	{
		const string firmware = @"
        RJMP main
.org 0x04               ; INT0 (word 2)
        INC r22
        RETI
.org 0x3C               ; TIMER2 OVF
        INC r21
        RETI
main:   LDI r16, 0x20
        STS 0xb6, r16
        LDI r16, 0x01
        STS 0xb1, r16
        STS 0x70, r16
wait:   LDS r17, 0xb6
        ANDI r17, 0x01
        BRNE wait
        LDI r16, 0x07
        OUT 0x33, r16
        SEI
loop:   SLEEP
        TST r22
        BREQ loop       ; woken by the timer: back to sleep at once
        LDI r25, 4      ; woken by INT0: about 3,000 cycles awake, six TOSC1 cycles
d1:     DEC r24
        BRNE d1
        DEC r25
        BRNE d1
        CLR r22
        RJMP loop
";
		var cpu = new AVR8Sharp.Core.Cpu (new Avr8Sharp.Tests.Utils.AsmProgram (firmware).Compile ().Program, 8192);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer2Config);
		var int0 = new AVR8Sharp.Core.InterruptConfig (address: 0x02, enableRegister: 0x3d, enableMask: 1, flagRegister: 0x3c, flagMask: 1);
		cpu.Mmio.Data[0x3d] = 1;            // EIMSK = INT0
		cpu.UpdateInterruptEnable (int0, 1);
		var decoder = new AVR8Sharp.Core.Decoders.NativeLutDecoder ();

		decoder.RunUntil (cpu, 300_000);
		Assert.That (cpu.Mmio.Data[21], Is.EqualTo (1), "first overflow (125,000) wakes, the one at 250,000 is lost");
		cpu.SetInterruptFlag (int0);
		decoder.RunUntil (cpu, 400_000);
		Assert.That (cpu.Mmio.Data[22], Is.Zero, "INT0 served and the delay over");
		Assert.That (cpu.Mmio.Data[0x3c] & 1, Is.Zero, "INT0 was served");
		Assert.That (cpu.Mmio.Data[21], Is.EqualTo (2), "the overflow at 375,000 comes in a sleep entered long after a wake-up");
	}
}
