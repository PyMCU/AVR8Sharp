using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// An edge on T0 around the TCCR0B write that selects or deselects the external clock. "The synchronization and edge
/// detector logic introduces a delay of 2.5 to 3.5 system clock cycles from an edge has been applied to the T1/T0 pin to
/// the counter is updated" (ATmega328P 17.3, Figure 17-1): the synchroniser and the edge detector sample T0 on every
/// clock whatever CS02:0 selects, and the clock select logic takes their output. An edge applied by the host on cycle e
/// reaches the counter on cycle e + 3; a write of TCCR0B on cycle w takes effect at the end of that cycle. So the edge
/// counts when it reaches the counter while CS02:0 selects it: when selecting, for e + 3 after w (an edge already in
/// the synchroniser counts); when deselecting, for e + 3 not after w. The text leaves the change of selection while T0
/// is changing open ("otherwise it is a risk that a false Timer/Counter clock pulse is generated"): these edges are
/// clean, one per run, the pin stable on the cycle of the write.
/// </summary>
[TestFixture]
public class TimerExternalClockSelect : AvrTestBase
{
	const int TCCR0B = 0x45, TCNT0 = 0x46;

	private GpioPort _portD = null!;
	private TimerPeripheral _timer0 = null!;

	protected override void SetupPeripherals ()
	{
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_timer0 = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
	}

	private void Step ()
	{
		Cpu.Cycles++;
		Cpu.Tick ();
	}

	private void RunTo (ulong cycle)
	{
		while (Cpu.Cycles < cycle) Step ();
	}

	private int CountedEdge (int startCs, int newCs, bool rising, int edgeOffset)
	{
		const int w = 100;
		_portD.SetPinValue (4, !rising);
		Cpu.WriteData (TCCR0B, (byte)startCs);
		var e = w + edgeOffset;
		for (var cycle = 1UL; cycle <= 120; cycle++) {
			RunTo (cycle);
			if (cycle == (ulong)e) _portD.SetPinValue (4, rising);
			if (cycle == w) Cpu.WriteData (TCCR0B, (byte)newCs);
		}
		return Cpu.ReadData (TCNT0);
	}

	[Test (Description = "Selecting the external clock (CS02:0 = 7, rising): an edge counts if it reaches the counter after " +
	                     "the write, the ones still in the synchroniser included")]
	public void EdgeAroundTheWriteThatSelectsT0 ([Range (-5, 3)] int edgeOffset)
	{
		Assert.That (CountedEdge (0, 7, true, edgeOffset), Is.EqualTo (edgeOffset + 3 > 0 ? 1 : 0));
	}

	[Test (Description = "Selecting the falling edge (CS02:0 = 6): the same, for a falling edge")]
	public void FallingEdgeAroundTheWriteThatSelectsT0 ([Range (-5, 3)] int edgeOffset)
	{
		Assert.That (CountedEdge (0, 6, false, edgeOffset), Is.EqualTo (edgeOffset + 3 > 0 ? 1 : 0));
	}

	[Test (Description = "Deselecting the external clock: an edge counts if it reaches the counter by the cycle of the write; " +
	                     "one still in the synchroniser when the write lands is lost")]
	public void EdgeAroundTheWriteThatDeselectsT0 ([Range (-5, 3)] int edgeOffset)
	{
		Assert.That (CountedEdge (7, 0, true, edgeOffset), Is.EqualTo (edgeOffset + 3 <= 0 ? 1 : 0));
	}

	[Test (Description = "Switching from the rising to the falling edge: a rising edge in the synchroniser when the write " +
	                     "lands no longer counts")]
	public void RisingEdgeAroundTheSwitchToTheFallingEdge ([Range (-5, 3)] int edgeOffset)
	{
		Assert.That (CountedEdge (7, 6, true, edgeOffset), Is.EqualTo (edgeOffset + 3 <= 0 ? 1 : 0));
	}
}
