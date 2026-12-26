namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The cycle of the boundary that Mega2560Timer2SleepBoundaryCycleTests leaves out, where the emulator and ATmega2560
/// 20.8 part. The CPU is awake from the start of cycle W, the end of the start-up, through the end of the cycle S of the
/// SLEEP that puts it back to sleep: S + 1 - W cycles. With S = W + 488 that is 489 cycles, 30.56 us at 16 MHz, more
/// than one TOSC1 cycle (30.52 us), so the interrupt logic has been reset and every overflow wakes the chip.
/// </summary>
[TestFixture]
public class Mega2560Timer2SleepBoundaryFindingTests
{
	[Test (Description = "ATmega2560 20.8: \"The interrupt logic needs one TOSC1 cycle to be reset. If the time between wake-up and " +
	                     "re-entering sleep mode is less than one TOSC1 cycle, the interrupt will not occur, and the device will fail to " +
	                     "wake up\": SLEEP in cycle W + 488 is asleep 489 cycles after the wake-up, not less than 488.28, and every " +
	                     "overflow wakes the chip")]
	public void SleepInWPlus488IsWokenByEveryOverflow ()
	{
		var (s, n) = Mega2560Timer2SleepBoundaryCycleTests.Run (2);
		Assert.That (s, Is.EqualTo (488), "the cycle of SLEEP after the wake-up");
		Assert.That (n, Is.EqualTo (8));
	}
}
