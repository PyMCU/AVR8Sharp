using System.Reflection;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The branch map of <see cref="CountingDecoder"/> against the decode table, <see cref="ExecutionCounts.Reset"/>, and
/// what <see cref="CountingDecoder"/> and <see cref="ProfilingDecoder"/> report on a firmware with interrupts and sleep.
/// </summary>
[TestFixture]
public class Audit6OpcodesCountingAndProfilingDecoderTests
{
	// The conditional branches and skips of ISM DS40002198A: BRBS (5.10), BRBC (5.9) and their aliases, CPSE (5.48),
	// SBRC (5.100), SBRS (5.101), SBIC (5.96), SBIS (5.97)
	private static readonly HashSet<string> Conditional = ["BRBS", "BRBC", "CPSE", "SBRC", "SBRS", "SBIC", "SBIS"];

	[Test (Description = "Every opcode the decode table sends to a conditional branch or skip (ISM DS40002198A 5.9, 5.10, 5.48, 5.96, " +
	                     "5.97, 5.100, 5.101) is in the counting decoder's branch map, and no other opcode is")]
	public void Branch_Map_Holds_The_Conditional_Branches_And_Skips_And_Nothing_Else ()
	{
		var map = (byte[])typeof (CountingDecoder).GetField ("s_branchMap", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue (null)!;
		var wrong = Enumerable.Range (0, 0x10000)
			.Where (op => (map[op] != 0) != Conditional.Contains (LutDecoder.Table[op].Method.Name))
			.Select (op => $"0x{op:X4} {LutDecoder.Table[op].Method.Name} map {map[op]}")
			.ToList ();
		Assert.Multiple (() => {
			Assert.That (wrong, Is.Empty);
			// 0x800 BRBS/BRBC, 0x400 CPSE, 2 x 0x100 SBRC/SBRS with bit 3 clear, 2 x 0x100 SBIC/SBIS
			Assert.That (map.Count (b => b != 0), Is.EqualTo (0x800 + 0x400 + 0x200 + 0x200));
		});
	}

	[Test (Description = "ExecutionCounts.Reset zeroes every counter and keeps the arrays; ProgramWords is the size it was made with")]
	public void Reset_Zeroes_Every_Counter_And_Keeps_The_Arrays ()
	{
		var counts = new ExecutionCounts (8);
		var arrays = (counts.PcCount, counts.PcCycles, counts.BranchTaken, counts.BranchNotTaken);
		counts.PcCount[7] = 3;
		counts.PcCycles[0] = 5;
		counts.BranchTaken[3] = 1;
		counts.BranchNotTaken[4] = 2;
		counts.Reset ();
		Assert.Multiple (() => {
			Assert.That ((counts.PcCount, counts.PcCycles, counts.BranchTaken, counts.BranchNotTaken), Is.EqualTo (arrays));
			Assert.That (counts.ProgramWords, Is.EqualTo (8));
			Assert.That (counts.TotalInstructions, Is.Zero);
			Assert.That (counts.TotalCycles, Is.Zero);
			Assert.That (counts.BranchTaken.Concat (counts.BranchNotTaken), Has.All.Zero);
			Assert.That (counts.ToJson (), Is.EqualTo ("{\"programWords\":8,\"totalInstructions\":0,\"totalCycles\":0,\"pc\":{},\"cycles\":{},\"branches\":{}}"));
		});
	}

	private const string Firmware = @"
        RJMP main
.org 0x40               ; TIMER0 OVF
        INC r17
        RETI
main:   LDI r16, 0x01   ; TCCR0B = CS00
        OUT 0x25, r16
        STS 0x6e, r16   ; TIMSK0 = TOIE0
        OUT 0x33, r16   ; SMCR = SE, idle
        SEI
loop:   SLEEP
        LDI r24, 0x05
spin:   DEC r24
        BRNE spin
        SBRC r17, 0
        RJMP loop
        CPSE r17, r17
        LDS r20, 0x46
        RJMP loop
";

	[Test (Description = "Through interrupts and sleep, the profiler is told the PC and the cycle counter before each instruction, once per " +
	                     "execution, and the counting decoder counts the same executions, charges every cycle but those of the interrupt " +
	                     "entries (4 each on a 16-bit PC) and classes every BRNE, SBRC and CPSE as taken or not")]
	public void Profiler_And_Counter_Report_What_Decode_Runs ()
	{
		var program = new AsmProgram (Firmware).Compile ().Program;
		AvrCpu Build ()
		{
			var cpu = new AvrCpu (program, 2048);
			_ = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config);
			return cpu;
		}
		const ulong target = 200_000;

		// The reference: what the plain decoder runs, read before each instruction
		var plain = Build ();
		var expected = new List<(uint, ulong)> ();
		var entries = 0;
		plain.OnInterruptDispatch += (_, _) => entries++;
		plain.SleepLimit = target;
		var native = new NativeLutDecoder ();
		while (plain.Cycles < target) {
			if (!plain.IsSleeping) expected.Add ((plain.Pc, plain.Cycles));
			native.Decode (plain);
			plain.Tick ();
		}

		var profiled = Build ();
		var told = new List<(uint, ulong)> ();
		var profiler = new ProfilingDecoder ((pc, cycles) => told.Add ((pc, cycles)));
		profiled.SleepLimit = target;
		while (profiled.Cycles < target) {
			profiler.Decode (profiled);
			profiled.Tick ();
		}

		var counted = Build ();
		var counter = new CountingDecoder (counted);
		counted.SleepLimit = target;
		while (counted.Cycles < target) {
			counter.Decode (counted);
			counted.Tick ();
		}
		var counts = counter.Counts;
		var branchPcs = Enumerable.Range (0, program.Length / 2)
			.Where (pc => LutDecoder.Table[program[2 * pc] | program[2 * pc + 1] << 8].Method.Name is "BRBC" or "SBRC" or "CPSE")
			.ToList ();

		Assert.Multiple (() => {
			Assert.That (entries, Is.GreaterThan (100), "interrupts taken");
			Assert.That (told, Is.EqualTo (expected), "profiler: PC and cycle before each instruction");
			Assert.That (counts.TotalInstructions, Is.EqualTo ((ulong)expected.Count), "executions counted");
			Assert.That (counts.TotalCycles + 4UL * (ulong)entries, Is.EqualTo (counted.Cycles), "cycles charged");
			Assert.That (branchPcs, Has.Count.EqualTo (3));
			foreach (var pc in branchPcs) {
				Assert.That (counts.BranchTaken[pc] + counts.BranchNotTaken[pc], Is.EqualTo (counts.PcCount[pc]), $"PC {pc} classed");
				Assert.That (counts.BranchTaken[pc], Is.GreaterThan (0u), $"PC {pc} taken");
			}
			Assert.That (Enumerable.Range (0, counts.ProgramWords).Where (pc => !branchPcs.Contains (pc))
				.Sum (pc => (long)counts.BranchTaken[pc] + counts.BranchNotTaken[pc]), Is.Zero, "no other PC classed");
		});
	}
}
