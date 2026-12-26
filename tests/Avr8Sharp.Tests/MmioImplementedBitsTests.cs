using AVR8Sharp.Core.Memory;

namespace Avr8Sharp.Tests;

/// <summary>
/// <see cref="MmioController.SetImplementedBits"/>: the bits a register does not have read as zero, whoever handles it.
/// </summary>
[TestFixture]
public class MmioImplementedBitsTests
{
	[Test (Description = "A register with no hook keeps only its bits, also through a partial (SBI) write")]
	public void Unhooked_StoresOnlyItsBits ()
	{
		var mmio = new MmioController (0x100);
		mmio.SetImplementedBits (0x40, 0x0F);
		mmio.WriteData (0x40, 0xFF);
		Assert.That (mmio.Data[0x40], Is.EqualTo (0x0F));
		mmio.WriteData (0x40, 0xFF, 0x80);
		Assert.That (mmio.Data[0x40], Is.EqualTo (0x0F));
	}

	[Test (Description = "A hook sees only the bits that exist, so one that stores the value itself stores them alone")]
	public void Hook_SeesMaskedValue ()
	{
		var mmio = new MmioController (0x100);
		byte seen = 0;
		mmio.RegisterWrite (0x30, (value, _, address, _) => { seen = value; mmio.Data[address] = value; return true; });
		mmio.SetImplementedBits (0x30, 0x7F);
		mmio.WriteData (0x30, 0xFF);
		Assert.That (seen, Is.EqualTo (0x7F));
		Assert.That (mmio.Data[0x30], Is.EqualTo (0x7F));
	}

	[Test (Description = "Declaring the bits masks the stored byte at once; RAM beyond the register is untouched")]
	public void Declaring_MasksStoredByte_RamUntouched ()
	{
		var mmio = new MmioController (0x100);
		mmio.Data[0x50] = 0xFF;
		mmio.SetImplementedBits (0x50, 0x03);
		Assert.That (mmio.Data[0x50], Is.EqualTo (0x03));
		mmio.WriteData (0x51, 0xFF);
		Assert.That (mmio.Data[0x51], Is.EqualTo (0xFF));
	}
}
