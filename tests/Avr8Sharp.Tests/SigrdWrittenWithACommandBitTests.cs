using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P (DS40002061B) 27.9.1, SIGRD written together with SPMEN and one of PGERS, PGWRT or RWWSRE. The SIGRD
/// bit's own description decides the LPM: "If this bit is written to one at the same time as SPMEN, the next LPM
/// instruction within three clock cycles will read a byte from the signature row into the destination register";
/// no other bit's description speaks of LPM, and the SPMEN description's "Writing any other combination than
/// "10001", "01001", "00101", "00011" or "00001" in the lower five bits will have no effect" does not cover these
/// writes, whose lower five bits are listed ones. (What the SPM does after such a write stays open: PGERS says it
/// erases, SIGRD says it has no effect.)
/// </summary>
[TestFixture]
public class SigrdWrittenWithACommandBitTests
{
	private const ushort Break = 0x9598;

	[TestCase (0x23, TestName = "SIGRD with PGERS and SPMEN")]
	[TestCase (0x25, TestName = "SIGRD with PGWRT and SPMEN")]
	[TestCase (0x31, TestName = "SIGRD with RWWSRE and SPMEN")]
	[Description ("27.9.1 SIGRD: \"If this bit is written to one at the same time as SPMEN, the next LPM instruction within three clock cycles will read a byte from the signature row into the destination register\"")]
	public void The_Next_Lpm_Reads_The_Signature_Row (int command)
	{
		var cpu = new AvrCpu (new ushort[0x4000], 2048);
		_ = new SelfProgrammingPeripheral (cpu, SelfProgrammingPeripheral.Atmega328PConfig);
		cpu.ProgramMemory[0] = 0x1111;
		new AsmProgram ($@"
			ldi r30, 0x00
			ldi r31, 0x00
			ldi r16, 0x{command:X2}
			out 0x37, r16
			lpm r20, Z
			break").Compile ().Program.CopyTo (cpu.ProgBytes[0x7e00..]);
		cpu.Pc = 0x3f00;
		var decoder = new NativeLutDecoder ();
		while (cpu.ProgramMemory[cpu.Pc] != Break) {
			decoder.Decode (cpu);
			cpu.Tick ();
		}
		Assert.That (cpu.Mmio.Data[20], Is.EqualTo (0x1e), "signature byte 1, not the flash byte 0x11");
	}
}
