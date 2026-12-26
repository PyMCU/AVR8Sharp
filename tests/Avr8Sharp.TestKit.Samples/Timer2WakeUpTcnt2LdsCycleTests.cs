using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P 18.9 and ATmega2560 20.8, word for word the same: "When waking up from Power-save mode, and the I/O clock
/// (clkI/O) again becomes active, TCNT2 will read as the previous value (before entering sleep) until the next rising
/// TOSC1 edge", read by firmware with LDS (TCNT2 is outside the reach of IN), which reads in its second cycle, at every
/// cycle around that edge. On each preset, with its 16K CK start-up; TOSC1 edge k after the AS2 write comes on the
/// first CPU cycle at or after k * 488.28125.
/// </summary>
[TestFixture (false)]
[TestFixture (true)]
public class Timer2WakeUpTcnt2LdsCycleTests (bool mega)
{
	private int Ovf => mega ? 0x3c : 0x24;

	// Host: AS2 (its cycle is C0), TCCR2B = 1 and TOIE2 written, power-save. Firmware: SEI, SLEEP, then LDS of TCNT2
	// back to back, "pad" NOPs after the wake-up. Returns C0, the cycle the vector runs from, and each LDS's read
	private (ulong C0, ulong Vector, List<(ulong Cycle, int Value)> Reads) Run (int pad)
	{
		AvrTestSimulation sim = mega ? new ArduinoMegaSimulation () : new ArduinoUnoSimulation ();
		sim.WithAsm ($@"
        .org 0
        jmp main
        .org {Ovf}
        reti
main:   sei
        sleep
" + string.Concat (Enumerable.Repeat ("        nop\n", pad)) + string.Concat (Enumerable.Repeat ("        lds r20, 0xb2\n", 400)) + "hang:   rjmp hang\n");
		sim.Cpu.WriteData (0xb6, 0x20);
		var c0 = sim.Cpu.Cycles;
		sim.Cpu.WriteData (0xb1, 1);
		sim.Cpu.WriteData (0x70, 1);
		sim.Cpu.WriteData (0x53, 0x07);
		sim.RunUntil (s => s.Cpu.Pc == (uint)(Ovf / 2), 1_000_000);
		var vector = sim.Cpu.Cycles;
		var reads = new List<(ulong, int)> ();
		var lds = 0;
		while (lds < 400) {
			var op = sim.Cpu.ProgramMemory[sim.Cpu.Pc];
			sim.RunInstructions (1);
			if ((op & 0xfe0f) != 0x9000) continue;
			lds++;
			reads.Add ((sim.Cpu.Cycles - 1, sim.Data[20]));
		}
		return (c0, vector, reads);
	}

	private static ulong Edge (ulong c0, ulong k) => c0 + (k * 15625 + 31) / 32;

	[Test (Description = "18.9 / 20.8: \"When waking up from Power-save mode, and the I/O clock (clkI/O) again becomes active, TCNT2 " +
	                     "will read as the previous value (before entering sleep) until the next rising TOSC1 edge\": LDS reads 0, the " +
	                     "value TCNT2 had when the SLEEP ran, in every cycle up to the one before the first TOSC1 edge after the start-up, " +
	                     "and the counter from that edge's cycle on")]
	public void Tcnt2ReadByLdsHoldsUntilTheFirstToscEdgeAfterTheWakeUp ()
	{
		var a = Run (0);
		var b = Run (1);
		Assert.That (b.C0, Is.EqualTo (a.C0));
		Assert.That (b.Vector, Is.EqualTo (a.Vector));
		var awake = a.Vector - 4 - (mega ? 5UL : 4UL);
		ulong k = 1;
		while (Edge (a.C0, k) <= awake) k++;
		var e = Edge (a.C0, k);
		var reads = a.Reads.Concat (b.Reads).ToDictionary (r => r.Cycle, r => r.Value);
		Assert.That (reads.Keys, Is.SupersetOf (new[] { e - 2, e - 1, e, e + 1 }), "LDS around the edge");
		Assert.Multiple (() => {
			foreach (var (cycle, value) in reads.Where (r => r.Key < Edge (a.C0, k + 1)))
				Assert.That (value, Is.EqualTo (cycle >= e ? (int)((k - 2) % 256) : 0), $"TCNT2 read in cycle {cycle}, edge {k} in {e}");
		});
	}
}
