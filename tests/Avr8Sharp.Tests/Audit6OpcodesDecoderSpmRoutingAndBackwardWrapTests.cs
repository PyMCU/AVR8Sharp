using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Two things of the decoders that DecoderEquivalenceTests and DecodeTableTests leave open. SPM (0x95E8) without a
/// self-programming unit does nothing, as NOP does, so the equivalence run cannot tell whether SwitchDecoder reaches
/// it. And the decoders' epilogue wraps the program counter modulo the flash size: the end-of-flash tests go forward
/// only, not backward past word 0 as a relative jump can on a 4K-word part.
/// </summary>
[TestFixture (typeof (SwitchDecoder))]
[TestFixture (typeof (LutDecoder))]
[TestFixture (typeof (NativeLutDecoder))]
public class Audit6OpcodesDecoderSpmRoutingAndBackwardWrapTests<TDecoder> where TDecoder : struct, IInstructionDecoder
{
	private const int Words4K = 0x1000; // ATtiny85 / ATtiny84: 8 KB of flash

	[Test (Description = "ISM DS40002198A, SPM section: opcode 1001 0101 1110 1000. Every decoder runs SPM there: with PGERS and SPMEN " +
	                     "written to SPMCSR just before, the page erase starts")]
	public void Opcode95E8_ReachesSpm ()
	{
		var cpu = new AvrCpu (new ushort[0x4000], 2048);
		var spm = new SelfProgrammingPeripheral (cpu, SelfProgrammingPeripheral.Atmega328PConfig);
		new AsmProgram (@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			out 0x37, r16
			spm
		").Compile ().Program.CopyTo (cpu.ProgBytes[((int)spm.BootStart * 2)..]);
		cpu.Pc = spm.BootStart;
		var decoder = new TDecoder ();
		for (var i = 0; i < 5; i++) {
			decoder.Decode (cpu);
			cpu.Tick ();
		}
		Assert.That (spm.Busy, Is.True, "the page erase started");
	}

	[Test (Description = "ISM DS40002198A, RJMP section: \"For AVR microcontrollers with pogram memory not exceeding 4K words (8 KB), this " +
	                     "instruction can address the entire memory from every address location\", PC <- PC + k + 1: RJMP .-4096 bytes at word 0 lands on " +
	                     "word 4096 + 1 - 2048 = 2049, in two cycles")]
	public void RjmpBackwardFromWordZero_WrapsOnA4KWordPart ()
	{
		var cpu = new AvrCpu (new ushort[Words4K], 512) { Pc = 0 };
		cpu.ProgramMemory[0] = 0xC800; // RJMP k = -2048
		new TDecoder ().Decode (cpu);
		Assert.That ((cpu.Pc, cpu.Cycles), Is.EqualTo ((2049u, 2UL)));
	}

	[Test (Description = "ISM DS40002198A, RJMP section, as above: RJMP .+2 bytes (k = 1) in the last word lands on word (4095 + 2) mod 4096 = 1")]
	public void RjmpForwardFromTheLastWord_WrapsOnA4KWordPart ()
	{
		var cpu = new AvrCpu (new ushort[Words4K], 512) { Pc = Words4K - 1 };
		cpu.ProgramMemory[Words4K - 1] = 0xC001;
		new TDecoder ().Decode (cpu);
		Assert.That ((cpu.Pc, cpu.Cycles), Is.EqualTo ((1u, 2UL)));
	}

	[Test (Description = "ISM DS40002198A, RCALL section: \"For AVR microcontrollers with program memory not exceeding 4K words (8 KB), this " +
	                     "instruction can address the entire memory from every address location\", STACK <- PC + 1: RCALL k = -2048 at word 0 lands on " +
	                     "word 2049 and pushes the return address 1")]
	public void RcallBackwardFromWordZero_WrapsOnA4KWordPart ()
	{
		var cpu = new AvrCpu (new ushort[Words4K], 512) { Pc = 0 };
		cpu.ProgramMemory[0] = 0xD800; // RCALL k = -2048
		cpu.SetReg16 (93, 0x25F);
		new TDecoder ().Decode (cpu);
		Assert.Multiple (() => {
			Assert.That (cpu.Pc, Is.EqualTo (2049u));
			Assert.That (cpu.GetReg16 (93), Is.EqualTo (0x25D), "SP <- SP - 2");
			Assert.That ((cpu.Mmio.Data[0x25F], cpu.Mmio.Data[0x25E]), Is.EqualTo (((byte)1, (byte)0)), "return address 0x0001");
		});
	}

	[Test (Description = "ISM DS40002198A, BRBS section: PC <- PC + k + 1, -64 <= k <= +63. The 12-bit program counter of a 4K-word part " +
	                     "wraps as RJMP's does: BRBS 0, .-128 bytes at word 0 with C set lands on word 4096 + 1 - 64 = 4033, in two cycles")]
	public void BranchBackwardFromWordZero_WrapsOnA4KWordPart ()
	{
		var cpu = new AvrCpu (new ushort[Words4K], 512) { Pc = 0 };
		cpu.ProgramMemory[0] = 0xF200; // BRBS 0 (BRCS), k = -64
		cpu._sregArith = 0x01;
		new TDecoder ().Decode (cpu);
		Assert.That ((cpu.Pc, cpu.Cycles), Is.EqualTo ((4033u, 2UL)));
	}
}
