using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>ATmega2560 29.7.1 SPMCSR: writes of combinations the register description decides.</summary>
[TestFixture]
public class SpmcsrCombinationTests
{
	private const ushort Break = 0x9598;

	private AvrCpu _cpu = null!;
	private SelfProgrammingPeripheral _spm = null!;

	private void BuildAndRun (string source)
	{
		_cpu = new AvrCpu (new ushort[0x20000], 8192);
		_spm = new SelfProgrammingPeripheral (_cpu, SelfProgrammingPeripheral.Atmega2560Config);
		new AsmProgram (source).Compile ().Program.CopyTo (_cpu.ProgBytes[((int)_spm.BootStart * 2)..]);
		_cpu.Pc = _spm.BootStart;
		var decoder = new NativeLutDecoder ();
		_cpu.SleepLimit = ulong.MaxValue;
		for (var i = 0; i < 1000 && _cpu.ProgramMemory[_cpu.Pc] != Break; i++) {
			decoder.Decode (_cpu);
			_cpu.Tick ();
		}
	}

	[Test (Description = "29.7.1 SPMEN: \"Writing any other combination than \"10001\", \"01001\", \"00101\", \"00011\" or \"00001\" in the lower " +
		"five bits will have no effect\": a write of 00111 after a page erase was armed leaves the erase armed, and the SPM erases")]
	public void InvalidCombinationLeavesTheArmedCommand ()
	{
		BuildAndRun (@"
			ldi r30, 0x00
			ldi r31, 0x01
			ldi r16, 0x03
			ldi r17, 0x07
			out 0x37, r16
			out 0x37, r17
			in r21, 0x37
			spm
			in r22, 0x37
			break
		");
		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[21], Is.EqualTo (0x03), "SPMCSR after the write of 00111: PGERS and SPMEN still set");
			Assert.That (_spm.Busy, Is.True, "the page erase started");
			Assert.That (_cpu.Mmio.Data[22], Is.EqualTo (0x43), "RWWSB, PGERS and SPMEN during the erase");
		});
	}

	[Test (Description = "29.7.1 SIGRD: \"If this bit is written to one at the same time as SPMEN, the next LPM instruction within three clock cycles " +
		"will read a byte from the signature row into the destination register\": SIGRD | RWWSRE | SPMEN, then LPM at Z = 0, reads 0x1E")]
	public void SigrdWithRwwsreReadsTheSignatureRow ()
	{
		BuildAndRun (@"
			clr r30
			clr r31
			ldi r16, 0x31
			out 0x37, r16
			lpm r22, Z
			break
		");
		Assert.That (_cpu.Mmio.Data[22], Is.EqualTo (0x1E));
	}
}
