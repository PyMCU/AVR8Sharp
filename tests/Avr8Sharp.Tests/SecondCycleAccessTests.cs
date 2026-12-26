using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;

namespace Avr8Sharp.Tests;

/// <summary>
/// "The internal data SRAM access is performed in two clkCPU cycles" (Data Memory Access Times, Figure 8-4): a load
/// reads and a store writes in the second cycle of the instruction, SBI and CBI read in their first and write in
/// their second. A clock event due by that cycle comes before the access, as it comes before the access of an
/// instruction of one cycle (IN, OUT) that runs in that cycle.
/// </summary>
[TestFixture]
public class SecondCycleAccessTests
{
	private const ushort Nop = 0x0000;
	// A register in the I/O space, which IN, OUT, SBI and CBI reach as 0x05
	private const ushort Register = 0x25;
	// The cycle the clock event of every test is due on
	private const int Due = 3;

	private static readonly (string Name, ushort[] Words, int AccessCycle)[] Reads = [
		("in r16, 0x05", [0xb105], 0),
		("lds r16, 0x25", [0x9100, Register], 1),
		("ld r16, X", [0x910c], 1),
		("ld r16, X+", [0x910d], 1),
		("ld r16, -X", [0x910e], 1),
		("ldd r16, Y+1", [0x8109], 1),
	];

	private static readonly (string Name, ushort[] Words, int AccessCycle)[] Writes = [
		("out 0x05, r16", [0xb905], 0),
		("sts 0x25, r16", [0x9300, Register], 1),
		("st X, r16", [0x930c], 1),
		("st X+, r16", [0x930d], 1),
		("st -X, r16", [0x930e], 1),
		("std Y+1, r16", [0x8309], 1),
	];

	// The instruction after as many NOPs as put its access in the given cycle, with the pointers on the register
	private static AvrCpu MakeCpu ((string Name, ushort[] Words, int AccessCycle) instruction, int accessCycle)
	{
		var program = new ushort[0x100];
		instruction.Words.CopyTo (program, accessCycle - instruction.AccessCycle);
		var cpu = new AvrCpu (program);
		var pre = instruction.Name.Contains ("-X") ? 1 : 0;
		cpu.Mmio.Data[26] = (byte)(Register + pre);
		cpu.Mmio.Data[28] = Register - 1;
		return cpu;
	}

	private static void ForEachDecoder (Action<Action<AvrCpu>, string> body)
	{
		var sw = new SwitchDecoder ();
		body (cpu => { sw.Decode (cpu); cpu.Tick (); }, "switch");
		var lut = new LutDecoder ();
		body (cpu => { lut.Decode (cpu); cpu.Tick (); }, "lut");
		var native = new NativeLutDecoder ();
		body (cpu => { native.Decode (cpu); cpu.Tick (); }, "native");
		var counting = new CountingDecoder (new ExecutionCounts (0x100));
		body (cpu => { counting.Decode (cpu); cpu.Tick (); }, "counting");
		var runLoop = new NativeLutDecoder ();
		body (cpu => runLoop.RunUntil (cpu, cpu.Cycles + 1), "run loop");
	}

	private static void RunTo (Action<AvrCpu> step, AvrCpu cpu, ulong cycle)
	{
		while (cpu.Cycles < cycle) step (cpu);
	}

	[Test (Description = "A read in cycle T sees what a clock event due on T did, whichever instruction makes it: IN in its only cycle, a load in its second")]
	public void ReadSeesTheEventsDueByItsCycle ()
	{
		ForEachDecoder ((step, decoder) => {
			foreach (var read in Reads)
			foreach (var accessCycle in new[] { Due - 1, Due, Due + 1 }) {
				var cpu = MakeCpu (read, accessCycle);
				cpu.Mmio.Data[Register] = 0x11;
				cpu.ScheduleClockEvent (() => cpu.Mmio.Data[Register] = 0x5a, Due);
				RunTo (step, cpu, (ulong)accessCycle + 1);
				Assert.That (cpu.Mmio.Data[16], Is.EqualTo (accessCycle >= Due ? 0x5a : 0x11), $"{read.Name} reading in cycle {accessCycle}, {decoder}");
			}
		});
	}

	[Test (Description = "A write in cycle T comes after a clock event due on T, whichever instruction makes it: OUT in its only cycle, a store in its second")]
	public void WriteComesAfterTheEventsDueByItsCycle ()
	{
		ForEachDecoder ((step, decoder) => {
			foreach (var write in Writes)
			foreach (var accessCycle in new[] { Due - 1, Due, Due + 1 }) {
				var cpu = MakeCpu (write, accessCycle);
				cpu.Mmio.Data[16] = 0xa5;
				var order = new List<string> ();
				cpu.Mmio.RegisterWrite (Register, (_, _, _, _) => { order.Add ($"write in {cpu.Cycles}"); return false; });
				cpu.ScheduleClockEvent (() => order.Add ("event"), Due);
				RunTo (step, cpu, Due + 3);
				string[] expected = accessCycle >= Due ? ["event", $"write in {accessCycle}"] : [$"write in {accessCycle}", "event"];
				Assert.That (order, Is.EqualTo (expected), $"{write.Name} writing in cycle {accessCycle}, {decoder}");
			}
		});
	}

	[Test (Description = "SBI and CBI read in their first cycle and write their bit in the second, after a clock event due on it: what the event changed in the other bits stays")]
	public void BitWriteComesAfterTheEventsDueByItsCycle ()
	{
		ForEachDecoder ((step, decoder) => {
			foreach (var (name, opcode, start, result) in new[] { ("sbi 0x05, 0", (ushort)0x9a28, (byte)0x00, (byte)0x81), ("cbi 0x05, 0", (ushort)0x9828, (byte)0x01, (byte)0x80) }) {
				var program = new ushort[0x100];
				program[Due - 1] = opcode;
				var cpu = new AvrCpu (program);
				cpu.Mmio.Data[Register] = start;
				var order = new List<string> ();
				cpu.Mmio.RegisterWrite (Register, (_, _, _, _) => { order.Add ($"write in {cpu.Cycles}"); return false; });
				cpu.ScheduleClockEvent (() => { order.Add ("event"); cpu.Mmio.Data[Register] |= 0x80; }, Due);
				RunTo (step, cpu, Due + 1);
				Assert.That (order, Is.EqualTo (new[] { "event", $"write in {Due}" }), $"{name}, {decoder}");
				Assert.That (cpu.Mmio.Data[Register], Is.EqualTo (result), $"{name}, {decoder}");
			}
		});
	}

	[Test (Description = "A reset due on the second cycle of a load or store cuts the instruction short: its access is not made, the register a load names keeps its value, and the program goes on from the reset vector")]
	public void ResetDueOnTheSecondCycle_EndsTheInstructionWithoutItsAccess ()
	{
		ForEachDecoder ((step, decoder) => {
			foreach (var instruction in Reads.Concat (Writes).Where (i => i.AccessCycle == 1)) {
				var cpu = MakeCpu (instruction, Due);
				// The reset vector holds INC r17, so that the next step shows where the program went on
				cpu.ProgramMemory[0] = 0x9513;
				cpu.Mmio.Data[Register] = 0x11;
				cpu.Mmio.Data[16] = 0x77;
				var accesses = 0;
				cpu.Mmio.RegisterWrite (Register, (_, _, _, _) => { accesses++; return false; });
				cpu.Mmio.RegisterRead (Register, address => { accesses++; return cpu.Mmio.Data[address]; });
				cpu.Mmio.Data[17] = 0;
				RunTo (step, cpu, Due - 1);
				Assert.That (cpu.Mmio.Data[17], Is.EqualTo (1), "the INC at the vector ran once on the way");
				cpu.ScheduleClockEvent (cpu.Reset, 1);
				step (cpu);
				var where = $"{instruction.Name}, {decoder}";
				Assert.Multiple (() => {
					Assert.That (accesses, Is.Zero, $"{where}: no access");
					Assert.That (cpu.Mmio.Data[16], Is.EqualTo (0x77), $"{where}: r16");
					Assert.That (cpu.Mmio.Data[Register], Is.Zero, $"{where}: the register, cleared by the reset and not written after it");
					Assert.That ((cpu.Pc, cpu.Cycles), Is.EqualTo ((0u, (ulong)Due)), $"{where}: at the reset vector, on the cycle of the reset");
				});
				step (cpu);
				Assert.That ((cpu.Pc, cpu.Mmio.Data[17]), Is.EqualTo ((1u, (byte)2)), $"{where}: the instruction at the vector runs next");
			}
		});
	}

	[Test (Description = "A host that moves the program counter from a clock event due on the second cycle of a load or store ends the instruction there too")]
	public void HostMovingTheProgramCounter_EndsTheInstructionWithoutItsAccess ()
	{
		ForEachDecoder ((step, decoder) => {
			foreach (var instruction in Reads.Concat (Writes).Where (i => i.AccessCycle == 1)) {
				var cpu = MakeCpu (instruction, Due);
				cpu.Mmio.Data[Register] = 0x11;
				cpu.Mmio.Data[16] = 0x77;
				cpu.ScheduleClockEvent (() => cpu.Pc = 0x40, Due);
				RunTo (step, cpu, Due);
				Assert.That ((cpu.Pc, cpu.Cycles, cpu.Mmio.Data[16], cpu.Mmio.Data[Register]), Is.EqualTo ((0x40u, (ulong)Due, (byte)0x77, (byte)0x11)), $"{instruction.Name}, {decoder}");
			}
		});
	}

	[Test (Description = "The instruction after SEI still runs before a pending interrupt when it serves a clock event before its access, and the interrupt is taken right after it")]
	public void InstructionAfterSeiThatServesAnEvent_RunsBeforeThePendingInterrupt ()
	{
		ForEachDecoder ((step, decoder) => {
			// sei; lds r16, 0x25; nop...; the vector at 8 returns
			var program = new ushort[0x100];
			program[0] = 0x9478;
			program[1] = 0x9100;
			program[2] = Register;
			program[8] = 0x9518;
			var cpu = new AvrCpu (program);
			cpu.QueueInterrupt (new InterruptConfig (8, 0x60, 1, 0x61, 1));
			var dispatched = new List<(uint Pc, ulong Cycle)> ();
			cpu.OnInterruptDispatch += (_, pc) => dispatched.Add ((pc, cpu.Cycles));
			cpu.ScheduleClockEvent (() => cpu.Mmio.Data[Register] = 0x5a, 2);
			RunTo (step, cpu, 3);
			Assert.That (cpu.Mmio.Data[16], Is.EqualTo (0x5a), $"the load saw the event, {decoder}");
			step (cpu);
			Assert.That (dispatched, Has.Count.EqualTo (1), $"{decoder}");
			Assert.That (dispatched[0].Pc, Is.EqualTo (3u), $"after the instruction that follows SEI, {decoder}");
		});
	}
}
