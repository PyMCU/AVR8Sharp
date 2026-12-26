using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;

namespace Avr8Sharp.Tests;

/// <summary>
/// Flash is kept once: whichever route writes it, the opcode fetch and LPM/ELPM read the same bytes.
/// </summary>
[TestFixture]
public class FlashCoherence
{
	private const ushort LdiR16A5 = 0xea05;   // ldi r16, 0xa5
	private const ushort LpmR17Inc = 0x9115;  // lpm r17, Z+
	private const ushort LpmR18 = 0x9124;     // lpm r18, Z
	private const ushort ElpmR17Inc = 0x9117; // elpm r17, Z+
	private const ushort ElpmR18 = 0x9126;    // elpm r18, Z
	private const ushort Elpm = 0x95d8;       // elpm (r0)
	private const ushort Lpm = 0x95c8;        // lpm (r0)

	private static readonly IInstructionDecoder[] Decoders = [new SwitchDecoder (), new LutDecoder (), new NativeLutDecoder ()];

	private static void Write (AvrCpu cpu, string route, int word, ushort value)
	{
		switch (route) {
			case "ProgramMemory": cpu.ProgramMemory[word] = value; break;
			case "ProgBytes": cpu.ProgBytes[word * 2] = (byte)value; cpu.ProgBytes[word * 2 + 1] = (byte)(value >> 8); break;
			case "SetProgramWord": cpu.SetProgramWord (word, value); break;
			case "SetProgramByteEven": cpu.SetProgramWord (word, (ushort)(value & 0xff00)); cpu.SetProgramByte (word * 2, (byte)value); break;
			case "SetProgramByteOdd": cpu.SetProgramWord (word, (ushort)(value & 0x00ff)); cpu.SetProgramByte (word * 2 + 1, (byte)(value >> 8)); break;
		}
	}

	[Test]
	public void EveryWriteRouteIsSeenByFetchAndLpm (
		[Values ("ProgramMemory", "ProgBytes", "SetProgramWord", "SetProgramByteEven", "SetProgramByteOdd")] string route,
		[Values (0x4000, 0x20000)] int words)
	{
		foreach (var decoder in Decoders) {
			var cpu = new AvrCpu (new ushort[words]);
			var large = words > 0x8000;
			var target = words - 2;
			cpu.SetProgramWord (0, large ? ElpmR17Inc : LpmR17Inc);
			cpu.SetProgramWord (1, large ? ElpmR18 : LpmR18);
			Write (cpu, route, target, LdiR16A5);

			var address = target * 2;
			cpu.Mmio.Data[30] = (byte)address;
			cpu.Mmio.Data[31] = (byte)(address >> 8);
			cpu.Mmio.Data[0x5b] = (byte)(address >> 16);
			decoder.Decode (cpu);
			decoder.Decode (cpu);
			cpu.Pc = (uint)target;
			decoder.Decode (cpu);

			var name = $"{route}, {words:x} words, {decoder.GetType ().Name}";
			Assert.Multiple (() => {
				Assert.That (cpu.Mmio.Data[17], Is.EqualTo (0x05), "low byte through LPM, " + name);
				Assert.That (cpu.Mmio.Data[18], Is.EqualTo (0xea), "high byte through LPM, " + name);
				Assert.That (cpu.Mmio.Data[16], Is.EqualTo (0xa5), "opcode fetch, " + name);
			});
		}
	}

	[Test]
	public void OddLengthByteImageKeepsItsLastByte ()
	{
		var cpu = new AvrCpu (new byte[] { 0x11, 0x22, 0x33 });
		Assert.Multiple (() => {
			Assert.That (cpu.ProgramMemory, Has.Length.EqualTo (2));
			Assert.That (cpu.ProgBytes[2], Is.EqualTo (0x33));
			Assert.That (cpu.ProgramMemory[1], Is.EqualTo (0x0033));
		});
	}

	[Test (Description = "\"Z15: always ignored\" (ATmega328P): the address has as many bits as the flash, so LPM past its end reads from the start again")]
	public void LpmPastTheEndOfFlashWraps ()
	{
		var cpu = new AvrCpu (new ushort[0x400]); // 2 KB: Z can point past the end
		cpu.SetProgramWord (0, Lpm);
		cpu.SetProgramWord (1, 0xBEEF);
		cpu.Mmio.Data[30] = 0x02;
		cpu.Mmio.Data[31] = 0x08;   // Z = 0x0802, which is byte 2

		new LutDecoder ().Decode (cpu);

		Assert.That (cpu.Mmio.Data[0], Is.EqualTo (0xEF));
	}

	[Test (Description = "ELPM past the end of flash wraps the same way")]
	public void ElpmPastTheEndOfFlashWraps ()
	{
		var cpu = new AvrCpu (new ushort[0x10000]); // 128 KB: RAMPZ = 2 points past the end
		cpu.SetProgramWord (0, Elpm);
		cpu.Mmio.Data[0x5b] = 2;    // RAMPZ:Z = 0x20000, which is byte 0

		new LutDecoder ().Decode (cpu);

		Assert.That (cpu.Mmio.Data[0], Is.EqualTo (Elpm & 0xff));
	}
}
