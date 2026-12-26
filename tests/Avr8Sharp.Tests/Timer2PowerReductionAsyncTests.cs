using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P datasheet, PRR: "PRTIM2: Writing a logic one to this bit shuts down the Timer/Counter2 module in
/// synchronous mode (AS2 is 0)". On its crystal (AS2 = 1) Timer/Counter2 is not shut down, so its registers are not frozen.
/// </summary>
[TestFixture]
public class Timer2PowerReductionAsync : AvrTestBase
{
	const int PRR = 0x64;
	const int PRTIM2 = 1 << 6;
	const int TCCR2B = 0xb1;
	const int TCNT2 = 0xb2;
	const int OCR2A = 0xb3;
	const int ASSR = 0xb6;
	const int AS2 = 1 << 5;
	const int OCR2AUB = 1 << 3;

	private TimerPeripheral _timer2 = null!;

	protected override void SetupPeripherals ()
	{
		_timer2 = new TimerPeripheral (Cpu, TimerPeripheral.Timer2Config);
		_ = new PowerReductionPeripheral (Cpu, PRR, null, null, null, null, null, null, _timer2.ClockGate, null);
	}

	private void RunTo (ulong cycle)
	{
		while (Cpu.Cycles < cycle) {
			Cpu.Cycles = Math.Min (cycle, Math.Max (Cpu.Cycles + 1, Cpu._nextEventCycle));
			Cpu.Tick ();
		}
	}

	[Test (Description = "AS2 = 1 and PRTIM2 set: an OCR2A write still goes to its temporary register (OCR2AUB set)")]
	public void AsyncTimer2IsNotFrozenByPrtim2 ()
	{
		Cpu.WriteData (ASSR, AS2);
		Cpu.WriteData (TCCR2B, 1);
		RunTo (20_000);
		Cpu.WriteData (PRR, PRTIM2);
		Cpu.WriteData (OCR2A, 0x55);
		Assert.That (Cpu.Mmio.Data[ASSR] & OCR2AUB, Is.EqualTo (OCR2AUB), "OCR2AUB after the write");
	}

	[Test (Description = "AS2 = 1 and PRTIM2 set: TCNT2 goes on counting on the crystal")]
	public void AsyncTimer2KeepsCountingWithPrtim2 ()
	{
		Cpu.WriteData (ASSR, AS2);
		Cpu.WriteData (TCCR2B, 1);
		RunTo (20_000);
		Cpu.WriteData (PRR, PRTIM2);
		var before = _timer2.DebugTCNT;
		RunTo (40_000);
		Assert.That (_timer2.DebugTCNT, Is.Not.EqualTo (before));
	}

	[Test (Description = "Clearing AS2 while PRTIM2 is set puts the timer in synchronous mode, shut down: it stops at that moment")]
	public void ClearingAs2WithPrtim2SetStopsTheTimer ()
	{
		Cpu.WriteData (ASSR, AS2);
		Cpu.WriteData (TCCR2B, 1);
		RunTo (20_000);
		Cpu.WriteData (PRR, PRTIM2);
		Cpu.WriteData (ASSR, 0);
		Assert.That (_timer2.ClockGate.Running, Is.False, "the clock once AS2 is clear");
		var before = _timer2.DebugTCNT;
		RunTo (40_000);
		Assert.Multiple (() => {
			Assert.That (_timer2.DebugTCNT, Is.EqualTo (before), "TCNT2 stands still");
			Assert.That (Cpu.Mmio.Data[ASSR] & AS2, Is.Zero);
		});
		// Shut down, the module takes no write: AS2 cannot be set again until PRTIM2 is cleared
		Cpu.WriteData (ASSR, AS2);
		Assert.That (Cpu.Mmio.Data[ASSR] & AS2, Is.Zero, "ASSR while shut down");
		Cpu.WriteData (PRR, 0);
		Cpu.WriteData (ASSR, AS2);
		Assert.That (_timer2.ClockGate.Running, Is.True, "on the crystal again");
	}
}
