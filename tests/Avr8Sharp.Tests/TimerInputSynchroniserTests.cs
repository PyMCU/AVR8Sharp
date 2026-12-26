using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The Tn and ICPn inputs of the timers (ATmega328P datasheet 17.3 and 16.6): "The T1/T0 pin is sampled once every
/// system clock cycle by the pin synchronization logic", and "the synchronization and edge detector logic introduces a
/// delay of 2.5 to 3.5 system clock cycles from an edge has been applied to the T1/T0 pin to the counter is updated".
/// Figure 17-1 is the pin synchroniser (latch and flip-flop, the same as in front of PINx), the edge detector's
/// flip-flop, then the counter: an edge the host applies on cycle t reads in PINx from t + 1 and counts on t + 3.
/// "Both the Input Capture pin (ICP1) and the Analog Comparator output (ACO) inputs are sampled using the same
/// technique as for the T1 pin ... when the noise canceler is enabled, additional logic is inserted before the edge
/// detector, which increases the delay by four system clock cycles."
/// </summary>
[TestFixture]
public class TimerInputSynchroniser : AvrTestBase
{
	const int TIFR1 = 0x36;
	const int TCCR0B = 0x45;
	const int TCNT0 = 0x46;
	const int TCCR1B = 0x81;
	const int TCNT1 = 0x84;
	const int TCNT1H = 0x85;
	const int ICR1 = 0x86;
	const int ICF1 = 1 << 5;
	const int ICNC1 = 1 << 7;
	const int ICES1 = 1 << 6;
	const int CS10 = 1 << 0;
	const int CS11 = 1 << 1;
	const int T0 = 4; // PD4
	const int ExternalRising = 7;

	private GpioPort _portB = null!;
	private GpioPort _portD = null!;

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer1Config);
	}

	private void RunTo (ulong cycle)
	{
		while (Cpu.Cycles < cycle) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	private int Tcnt0 => Cpu.ReadData (TCNT0);

	private ushort Tcnt1 ()
	{
		var low = Cpu.ReadData (TCNT1);
		return (ushort)((Cpu.ReadData (TCNT1H) << 8) | low);
	}

	private ushort Icr1 => Cpu.Mmio.DataView.GetUint16 (ICR1, true);

	[Test (Description = "An edge on T0 applied on cycle t counts on cycle t + 3")]
	public void T0EdgeCountsThreeCyclesLater ()
	{
		Cpu.WriteData (TCCR0B, ExternalRising);
		RunTo (100);
		_portD.SetPinValue (T0, true);
		RunTo (102);
		Assert.That (Tcnt0, Is.Zero, "cycle t + 2");
		RunTo (103);
		Assert.That (Tcnt0, Is.EqualTo (1), "cycle t + 3");
	}

	[Test (Description = "Edges closer together than the delay each count, in order, on their own cycle")]
	public void T0EdgesTwoCyclesApartCountInTurn ()
	{
		Cpu.WriteData (TCCR0B, ExternalRising);
		var counts = new List<(ulong Cycle, int Tcnt)> ();
		RunTo (100);
		for (var cycle = 100UL; cycle < 112; cycle++) {
			// Rising edges on 100, 102 and 104
			if (cycle < 106) _portD.SetPinValue (T0, cycle % 2 == 0);
			RunTo (cycle + 1);
			counts.Add ((Cpu.Cycles, Tcnt0));
		}
		var changes = counts.Where ((c, i) => i > 0 && c.Tcnt != counts[i - 1].Tcnt).Select (c => (long)c.Cycle).ToArray ();
		Assert.Multiple (() => {
			Assert.That (changes, Is.EqualTo (new long[] { 103, 105, 107 }));
			Assert.That (Tcnt0, Is.EqualTo (3));
		});
	}

	[Test (Description = "Levels dated with a cycle count three cycles after their own cycle")]
	public void DatedT0EdgesCountThreeCyclesAfterTheirCycle ()
	{
		Cpu.WriteData (TCCR0B, ExternalRising);
		_portD.SetPinValue (T0, true, atCycle: 50);
		_portD.SetPinValue (T0, false, atCycle: 52);
		_portD.SetPinValue (T0, true, atCycle: 54);
		RunTo (52);
		Assert.That (Tcnt0, Is.Zero);
		RunTo (53);
		Assert.That (Tcnt0, Is.EqualTo (1));
		RunTo (56);
		Assert.That (Tcnt0, Is.EqualTo (1));
		RunTo (57);
		Assert.That (Tcnt0, Is.EqualTo (2));
	}

	[Test (Description = "An edge on ICP1 applied on cycle t captures on cycle t + 3, with TCNT1 of that cycle")]
	public void Icp1CapturesThreeCyclesLater ()
	{
		Cpu.WriteData (TCCR1B, ICES1 | CS10);
		RunTo (100);
		_portB.SetPinValue (0, true);
		RunTo (102);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.Zero, "cycle t + 2");
		RunTo (103);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1), "cycle t + 3");
			Assert.That (Icr1, Is.EqualTo (Tcnt1 ()));
		});
	}

	[Test (Description = "With ICNC1 the capture comes on cycle t + 7")]
	public void NoiseCancellerAddsFourCycles ()
	{
		Cpu.WriteData (TCCR1B, ICNC1 | ICES1 | CS10);
		RunTo (100);
		_portB.SetPinValue (0, true);
		RunTo (106);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.Zero, "cycle t + 6");
		RunTo (107);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1), "cycle t + 7");
			Assert.That (Icr1, Is.EqualTo (Tcnt1 ()));
		});
	}

	[Test (Description = "With the clk/8 prescaler ICR1 takes the count of cycle t + 3, past a prescaler tick")]
	public void PrescaledTimerCapturesTheCountOfTheLaterCycle ()
	{
		Cpu.WriteData (TCCR1B, ICES1 | CS11);
		// The shared prescaler ticks on the multiples of 8: TCNT1 moves on 104
		RunTo (101);
		var before = Tcnt1 ();
		_portB.SetPinValue (0, true);
		RunTo (104);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1));
			Assert.That (Icr1, Is.EqualTo (Tcnt1 ()));
			Assert.That (Icr1, Is.EqualTo (before + 1));
		});
	}

	[Test (Description = "A capture dated with a cycle comes three cycles after that cycle")]
	public void DatedIcp1EdgeCapturesThreeCyclesAfterItsCycle ()
	{
		Cpu.WriteData (TCCR1B, ICES1 | CS10);
		_portB.SetPinValue (0, true, atCycle: 200);
		RunTo (202);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.Zero);
		RunTo (203);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1));
			Assert.That (Icr1, Is.EqualTo (Tcnt1 ()));
		});
	}

	[Test (Description = "Edges on T0 and ICP1 on their way allocate nothing")]
	public void EdgesOnTheirWayDoNotAllocate ()
	{
		Cpu.WriteData (TCCR0B, ExternalRising);
		Cpu.WriteData (TCCR1B, ICES1 | CS10);
		var high = false;
		Allocations.AssertNoAllocations (() => {
			high = !high;
			_portD.SetPinValue (T0, high);
			_portB.SetPinValue (0, high);
			Cpu.Cycles += 2;
			Cpu.Tick ();
		});
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1));
	}
}
