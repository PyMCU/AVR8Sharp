using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>A host that writes the flash while self-programming is at work: the host's image wins.</summary>
[TestFixture]
public class HostFlashWrite
{
	private const int SPMCSR = 0x57;

	private AvrCpu _cpu = null!;
	private SelfProgrammingPeripheral _spm = null!;

	private void Build ()
	{
		_cpu = new AvrCpu (new ushort[0x4000], 2048);
		_spm = new SelfProgrammingPeripheral (_cpu, SelfProgrammingPeripheral.Atmega328PConfig, 16_000_000);
	}

	private void Load (int byteAddress, string source)
	{
		var bytes = new AsmProgram (source).Compile ().Program;
		bytes.CopyTo (_cpu.ProgBytes[byteAddress..]);
	}

	// The boot section erases the RWW page at word 0x80 and spins: the RWW section is blocked for 4.1 ms
	private void StartRwwErase (int zHigh = 0x01)
	{
		Build ();
		Load (0, "ldi r20, 0x77\n break");
		Load (0x7e00, $"ldi r30, 0\n ldi r31, {zHigh}\n ldi r16, 3\n out 0x37, r16\n spm\n spin: rjmp spin");
		_cpu.Pc = _spm.BootStart;
		new NativeLutDecoder ().RunUntil (_cpu, 50);
		Assert.That (_cpu.Mmio.Data[SPMCSR] & 0x40, Is.Not.Zero, "RWWSB: the section is blocked");
	}

	[Test (Description = "LoadProgram(ushort[]) while the RWW section is blocked: the image must survive the end of the block")]
	public void LoadProgramWords_WhileBlocked_SurvivesTheReset ()
	{
		StartRwwErase ();
		var image = new ushort[0x100];
		image[0] = 0x1234;
		_cpu.LoadProgram (image);

		_cpu.SleepLimit = ulong.MaxValue;
		_cpu.Reset ();

		Assert.That (_cpu.ProgramMemory[0], Is.EqualTo (0x1234), "word 0 of the image the host loaded");
	}

	[Test (Description = "A host image loaded while an SPM erase of the RWW section is in flight must not be erased afterwards by it")]
	public void HostImage_IsNotOverwrittenByTheEraseInFlight ()
	{
		StartRwwErase (zHigh: 0x00);   // erases the page at word 0, the reset vector
		var image = new byte[0x200];
		image[0] = 0x34;
		image[1] = 0x12;
		_cpu.LoadProgram (image);
		Assert.That (_cpu.ProgramMemory[0], Is.EqualTo (0x1234), "loaded");

		_cpu.SleepLimit = ulong.MaxValue;
		_cpu.Reset ();

		Assert.That (_cpu.ProgramMemory[0], Is.EqualTo (0x1234), "the reset vector of the image the host loaded");
	}
}

