using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;

namespace Avr8Sharp.Tests;

/// <summary>
/// The load forms that SecondCycleAccessTests leaves out (LD through Y and Z with and without pre-decrement and
/// post-increment, LDD Z+q, LDD Y+63): each takes two cycles, reads in its second, and leaves the pointer as the
/// manual's operation gives it.
/// </summary>
[TestFixture]
public class Audit6OpcodesLoadFormsSecondCycleTests
{
	private const ushort Register = 0x50; // in the I/O space, far enough up for Y+63 and Z+63
	private const int Due = 3;

	// Name, opcode (Rd = r16), pointer register, offset from the pointer to the address read, pointer change
	private static readonly (string Name, ushort Opcode, int Pointer, int Offset, int Step)[] Loads = [
		("ld r16, Y", 0x8108, 28, 0, 0),
		("ld r16, Y+", 0x9109, 28, 0, 1),
		("ld r16, -Y", 0x910a, 28, -1, -1),
		("ldd r16, Y+63", 0xad0f, 28, 63, 0),
		("ld r16, Z", 0x8100, 30, 0, 0),
		("ld r16, Z+", 0x9101, 30, 0, 1),
		("ld r16, -Z", 0x9102, 30, -1, -1),
		("ldd r16, Z+1", 0x8101, 30, 1, 0),
		("ldd r16, Z+63", 0xad07, 30, 63, 0),
	];

	private static void ForEachDecoder (Action<Action<AvrCpu>, string> body)
	{
		var sw = new SwitchDecoder ();
		body (cpu => { sw.Decode (cpu); cpu.Tick (); }, "switch");
		var lut = new LutDecoder ();
		body (cpu => { lut.Decode (cpu); cpu.Tick (); }, "lut");
		var native = new NativeLutDecoder ();
		body (cpu => { native.Decode (cpu); cpu.Tick (); }, "native");
		var runLoop = new NativeLutDecoder ();
		body (cpu => runLoop.RunUntil (cpu, cpu.Cycles + 1), "run loop");
	}

	[Test (Description = "ATmega328P 8.6 Data Memory Access Times: \"The internal data SRAM access is performed in two clkCPU cycles\"; Instruction Set Summary LD/LDD rows: 2 clocks, \"Rd <- (Y), Y <- Y + 1\", \"Y <- Y - 1, Rd <- (Y)\", \"Rd <- (Z + q)\". A load whose second cycle is the cycle of a clock event reads what the event wrote, one whose second cycle is before it does not")]
	public void EveryYAndZLoad_ReadsInItsSecondCycle ()
	{
		ForEachDecoder ((step, decoder) => {
			foreach (var load in Loads)
			foreach (var accessCycle in new[] { Due - 1, Due }) {
				var program = new ushort[0x100];
				var start = accessCycle - 1;
				program[start] = load.Opcode;
				var cpu = new AvrCpu (program);
				var pointer = Register - load.Offset;
				cpu.Mmio.Data[load.Pointer] = (byte)pointer;
				cpu.Mmio.Data[load.Pointer + 1] = (byte)(pointer >> 8);
				cpu.Mmio.Data[Register] = 0x11;
				cpu.ScheduleClockEvent (() => cpu.Mmio.Data[Register] = 0x5a, Due);
				while (cpu.Cycles < (ulong)start) step (cpu);
				Assert.That ((cpu.Pc, cpu.Cycles), Is.EqualTo (((uint)start, (ulong)start)), $"{load.Name}, {decoder}: before it");
				step (cpu);
				var where = $"{load.Name} reading in cycle {accessCycle}, {decoder}";
				Assert.Multiple (() => {
					Assert.That (cpu.Mmio.Data[16], Is.EqualTo (accessCycle >= Due ? 0x5a : 0x11), where);
					Assert.That (cpu.Cycles, Is.EqualTo ((ulong)start + 2), $"{where}: two cycles");
					Assert.That (cpu.Mmio.Data[load.Pointer] | cpu.Mmio.Data[load.Pointer + 1] << 8, Is.EqualTo (pointer + load.Step), $"{where}: the pointer");
				});
			}
		});
	}
}
