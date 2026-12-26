using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AVR8Sharp.Core.Utils;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Timer/Counter2 clocked from TOSC1, checked against "8-bit Timer/Counter2 with PWM and
/// Asynchronous Operation" in the ATmega328P datasheet. At 16 MHz a 32,768 Hz TOSC1 period is
/// 488.28125 CPU cycles, so TOSC1 edge k comes on the first CPU cycle at or after k * 488.28125.
/// </summary>
[TestFixture]
public class Timer2AsyncTests : AvrTestBase
{
	const int TIFR2 = 0x37;
	const int GTCCR = 0x43;
	const int TIMSK2 = 0x70;
	const int TCCR2A = 0xb0;
	const int TCCR2B = 0xb1;
	const int TCNT2 = 0xb2;
	const int OCR2A = 0xb3;
	const int OCR2B = 0xb4;
	const int ASSR = 0xb6;
	const int GPIOR0 = 0x3e;

	const int EXCLK = 1 << 6;
	const int AS2 = 1 << 5;
	const int TCN2UB = 1 << 4;
	const int OCR2AUB = 1 << 3;
	const int OCR2BUB = 1 << 2;
	const int TCR2AUB = 1 << 1;
	const int TCR2BUB = 1 << 0;
	const int TOV2 = 1;
	const int OCF2A = 2;
	const int WGM21 = 2;
	const int CS20 = 1;
	const int CS22 = 4;
	const int PSRASY = 1 << 1;

	private TimerPeripheral _timer2;

	protected override void SetupPeripherals ()
	{
		_timer2 = new TimerPeripheral (Cpu, TimerPeripheral.Timer2Config);
	}

	// Jumps from clock event to clock event, as a sleeping CPU does
	private void RunTo (ulong cycle)
	{
		while (Cpu.Cycles < cycle) {
			Cpu.Cycles = Math.Min (cycle, Math.Max (Cpu.Cycles + 1, Cpu._nextEventCycle));
			Cpu.Tick ();
		}
	}

	private static ulong ToscEdge (ulong k) => (k * 15625 + 31) / 32; // ceil(k * 488.28125)

	private int Assr => Cpu.Mmio.Data[ASSR];

	[TestCase (TCNT2, TCN2UB, TestName = "Tcn2ubSetUntilSecondToscEdge")]
	[TestCase (OCR2A, OCR2AUB, TestName = "Ocr2aubSetUntilSecondToscEdge")]
	[TestCase (OCR2B, OCR2BUB, TestName = "Ocr2bubSetUntilSecondToscEdge")]
	[TestCase (TCCR2A, TCR2AUB, TestName = "Tcr2aubSetUntilSecondToscEdge")]
	[TestCase (TCCR2B, TCR2BUB, TestName = "Tcr2bubSetUntilSecondToscEdge")]
	public void UpdateBusyFlagSetUntilSecondToscEdge (int register, int busy)
	{
		Cpu.WriteData (ASSR, AS2);
		RunTo (100);
		Cpu.WriteData ((ushort)register, 0);
		Assert.That (Assr, Is.EqualTo (AS2 | busy));
		RunTo (ToscEdge (2) - 1);
		Assert.That (Assr & busy, Is.EqualTo (busy));
		RunTo (ToscEdge (2));
		Assert.That (Assr, Is.EqualTo (AS2));
	}

	[Test (Description = "Synchronous writes take effect at once and set no update busy flag; the busy flags are read-only")]
	public void SynchronousWritesSetNoBusyFlag ()
	{
		Cpu.WriteData (OCR2A, 5);
		Cpu.WriteData (TCCR2B, CS20);
		Cpu.WriteData (ASSR, 0x1f | EXCLK);
		Assert.That (Assr, Is.EqualTo (EXCLK));
	}

	[Test (Description = "A TCCR2B write takes effect when latched: the count starts on the TOSC1 edge after it")]
	public void ClockSelectTakesEffectWhenLatched ()
	{
		Cpu.WriteData (ASSR, AS2);
		RunTo (100);
		Cpu.WriteData (TCCR2B, CS20);
		Assert.That (Cpu.ReadData (TCCR2B), Is.EqualTo (CS20), "reads return the temporary register");
		RunTo (ToscEdge (3) - 1);
		Assert.That (Cpu.ReadData (TCNT2), Is.Zero);
		RunTo (ToscEdge (3));
		Assert.That (Cpu.ReadData (TCNT2), Is.EqualTo (1));
	}

	[Test (Description = "Reading TCNT2 returns the counter, not the value still in transfer")]
	public void TcntReadReturnsCounterWhileWriteInTransfer ()
	{
		Cpu.WriteData (ASSR, AS2);
		Cpu.WriteData (TCNT2, 50);
		Cpu.WriteData (OCR2A, 0x40);
		Assert.Multiple (() =>
		{
			Assert.That (Cpu.ReadData (TCNT2), Is.Zero);
			Assert.That (Cpu.ReadData (OCR2A), Is.EqualTo (0x40));
		});
		RunTo (ToscEdge (2));
		Assert.That (Cpu.ReadData (TCNT2), Is.EqualTo (50));
	}

	[Test (Description = "The count follows TOSC1 exactly over 1000 CTC periods of 48,828.125 cycles: no drift")]
	public void CountFollowsToscWithoutDrift ()
	{
		Cpu.WriteData (ASSR, AS2);
		Cpu.WriteData (TCCR2A, WGM21);
		Cpu.WriteData (OCR2A, 99);
		Cpu.WriteData (TCCR2B, CS20);
		// Latched on edge 2, counting from edge 3: TCNT2 at edge k is (k - 2) % 100
		const ulong k = 100_003;
		RunTo (ToscEdge (k) - 1);
		Assert.That (Cpu.ReadData (TCNT2), Is.Zero);
		RunTo (ToscEdge (k));
		Assert.That (Cpu.ReadData (TCNT2), Is.EqualTo (1));
		Assert.That (ToscEdge (k), Is.EqualTo (48_829_590UL));
	}

	[Test (Description = "OCF2A reaches TIFR2 on the timer clock after TCNT2 equals OCR2A, plus 3 CPU cycles: \"the timer is always advanced by at least one before the processor can read the counter value\"")]
	public void CompareFlagSynchronisationDelay ()
	{
		const int OCF2A = 2;
		Cpu.WriteData (ASSR, AS2);
		Cpu.WriteData (OCR2A, 10);
		Cpu.WriteData (TCCR2B, CS20);
		// Counting from edge 3: TCNT2 is 10 on edge 12 and 11 on edge 13
		RunTo (ToscEdge (13) + 2);
		Assert.That (Cpu.Mmio.Data[TIFR2] & OCF2A, Is.Zero);
		RunTo (ToscEdge (13) + 3);
		Assert.Multiple (() =>
		{
			Assert.That (Cpu.Mmio.Data[TIFR2] & OCF2A, Is.EqualTo (OCF2A));
			Assert.That (Cpu.ReadData (TCNT2), Is.EqualTo (11), "advanced by one past the match");
		});
	}

	[Test (Description = "TOV2 reaches TIFR2 one timer clock and 3 CPU cycles after the overflow")]
	public void OverflowFlagSynchronisationDelay ()
	{
		var raised = new List<ulong> ();
		_timer2.OnTimerEvent = flag => { if (flag == TimerEvent.Overflow) raised.Add (Cpu.Cycles); };
		Cpu.WriteData (ASSR, AS2);
		Cpu.WriteData (TCCR2B, CS20);
		// Counting from edge 3, 255 -> 0 on edge 258, flag after edge 259 plus 3 cycles
		RunTo (ToscEdge (258));
		Assert.That (Cpu.ReadData (TCNT2), Is.Zero);
		RunTo (ToscEdge (259) + 2);
		Assert.That (Cpu.Mmio.Data[TIFR2] & TOV2, Is.Zero);
		RunTo (ToscEdge (259) + 3);
		Assert.Multiple (() =>
		{
			Assert.That (Cpu.Mmio.Data[TIFR2] & TOV2, Is.EqualTo (TOV2));
			Assert.That (raised, Is.EqualTo (new[] { ToscEdge (259) + 3 }));
		});
	}

	[Test (Description = "Switching AS2 keeps TCNT2, OCR2x and TCCR2x: the datasheet only says they might be corrupted")]
	public void SwitchingAs2KeepsRegisters ()
	{
		Cpu.WriteData (TCNT2, 77);
		Cpu.WriteData (OCR2A, 0x40);
		Cpu.WriteData (OCR2B, 0x20);
		Cpu.WriteData (TCCR2A, WGM21);
		Cpu.WriteData (ASSR, AS2);
		Assert.Multiple (() =>
		{
			Assert.That (Cpu.ReadData (TCNT2), Is.EqualTo (77));
			Assert.That (Cpu.ReadData (OCR2A), Is.EqualTo (0x40));
			Assert.That (Cpu.ReadData (OCR2B), Is.EqualTo (0x20));
			Assert.That (Cpu.ReadData (TCCR2A), Is.EqualTo (WGM21));
			Assert.That (_timer2.TOP, Is.EqualTo (0x40));
		});
	}

	[Test (Description = "A write still in transfer when AS2 is cleared takes effect at once")]
	public void ClearingAs2LatchesPendingWrites ()
	{
		Cpu.WriteData (ASSR, AS2);
		Cpu.WriteData (TCCR2A, WGM21);
		Cpu.WriteData (OCR2A, 9);
		Cpu.WriteData (ASSR, 0);
		Assert.Multiple (() =>
		{
			Assert.That (Assr, Is.Zero);
			Assert.That (_timer2.TOP, Is.EqualTo (9));
		});
	}

	[Test (Description = "An OCR2A write waits for its latch: the compare match before it uses the old value")]
	public void CompareUsesOldValueUntilLatched ()
	{
		Cpu.WriteData (ASSR, AS2);
		Cpu.WriteData (OCR2A, 200);
		Cpu.WriteData (TCCR2B, CS20);
		RunTo (ToscEdge (3)); // TCNT2 = 1
		Cpu.WriteData (OCR2A, 2);
		RunTo (ToscEdge (4) + 1000); // TCNT2 = 2 on edge 4, OCR2A latched on edge 5
		Assert.Multiple (() =>
		{
			Assert.That (Cpu.Mmio.Data[TIFR2] & OCF2A, Is.Zero);
			Assert.That (Cpu.ReadData (OCR2A), Is.EqualTo (2));
		});
	}

	[Test (Description = "PSRASY in asynchronous mode reads one until the prescaler is reset on the next TOSC1 edge")]
	public void PsrasyHeldUntilToscEdge ()
	{
		Cpu.WriteData (ASSR, AS2);
		Cpu.WriteData (TCCR2B, CS22); // TOSC1 / 64
		RunTo (ToscEdge (100) + 1);
		Cpu.WriteData (GTCCR, PSRASY);
		Assert.That (Cpu.ReadData (GTCCR), Is.EqualTo (PSRASY));
		RunTo (ToscEdge (101) - 1);
		Assert.That (Cpu.ReadData (GTCCR), Is.EqualTo (PSRASY));
		RunTo (ToscEdge (101));
		Assert.That (Cpu.ReadData (GTCCR), Is.Zero);
		var tcnt = Cpu.ReadData (TCNT2);
		RunTo (ToscEdge (101 + 64) - 1);
		Assert.That (Cpu.ReadData (TCNT2), Is.EqualTo (tcnt));
		RunTo (ToscEdge (101 + 64));
		Assert.That (Cpu.ReadData (TCNT2), Is.EqualTo (tcnt + 1));
	}

	[Test (Description = "ClockFrequency converts TOSC1 periods into CPU cycles: at 8 MHz a period is 244.140625 cycles")]
	public void ClockFrequencySetsToscPeriod ()
	{
		_timer2.ClockFrequency = 8_000_000;
		Cpu.WriteData (ASSR, AS2);
		Cpu.WriteData (OCR2A, 1);
		RunTo (488);
		Assert.That (Assr & OCR2AUB, Is.EqualTo (OCR2AUB));
		RunTo (489);
		Assert.That (Assr & OCR2AUB, Is.Zero);
	}

	[Test (Description = "Firmware built by avr-gcc: a 32,768 Hz watch crystal, prescaler 128, overflows once a second")]
	public void FirmwareOneSecondTick ()
	{
		// ASSR = AS2; TCNT2 = 0; TCCR2A = 0; TCCR2B = CS22 | CS20; wait for the busy flags; TIFR2 = 7;
		// TIMSK2 = TOIE2; sei; ISR(TIMER2_OVF_vect) GPIOR0++; the main loop sleeps in idle mode
		const string hex =
			":100000000C9434000C943E000C943E000C943E0082\n" +
			":100010000C943E000C943E000C943E000C943E0068\n" +
			":100020000C943E000C9440000C943E000C943E0056\n" +
			":100030000C943E000C943E000C943E000C943E0048\n" +
			":100040000C943E000C943E000C943E000C943E0038\n" +
			":100050000C943E000C943E000C943E000C943E0028\n" +
			":100060000C943E000C943E0011241FBECFEFD8E04C\n" +
			":10007000DEBFCDBF0E944A000C946A000C940000C1\n" +
			":100080008F938FB78F938EB38F5F8EBB8F918FBF00\n" +
			":100090008F9118951092700080E28093B6001092B4\n" +
			":1000A000B2001092B00085E08093B1008091B6005C\n" +
			":1000B0008371E1F787E087BB81E0809370007894DB\n" +
			":1000C00083B7817F83BF83B7816083BF889583B700\n" +
			":0800D0008E7FF8CFF894FFCFFA\n" +
			":00000001FF\n";
		var flash = new byte[Cpu.ProgBytes.Length];
		IntelHex.Parse (hex, flash);
		Cpu.LoadProgram (flash);
		var decoder = new NativeLutDecoder ();

		decoder.RunUntil (Cpu, 3 * 16_000_000 - 1000);
		Assert.That (Cpu.Mmio.Data[GPIOR0], Is.EqualTo (2));
		// One timer clock (1/256 s) of flag synchronisation after the third second
		decoder.RunUntil (Cpu, 3 * 16_000_000 + 63_500);
		Assert.That (Cpu.Mmio.Data[GPIOR0], Is.EqualTo (3));
		decoder.RunUntil (Cpu, 10 * 16_000_000 + 63_500);
		Assert.That (Cpu.Mmio.Data[GPIOR0], Is.EqualTo (10));
	}

	[Test (Description = "Asynchronous overflows and latched writes do not allocate")]
	public void AsynchronousEventsDoNotAllocate ()
	{
		Cpu.WriteData (ASSR, AS2);
		Cpu.WriteData (TIMSK2, 0);
		Cpu.WriteData (TCCR2B, CS20);
		byte ocr = 0;
		Allocations.AssertNoAllocations (() => {
			Cpu.WriteData (OCR2A, ocr++);
			RunTo (Cpu.Cycles + 125_000);
			Cpu.WriteData (TIFR2, 7);
		});
		Assert.That (Assr & OCR2AUB, Is.Zero);
	}
}
