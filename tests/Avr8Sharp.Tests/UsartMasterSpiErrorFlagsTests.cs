using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The receiver's error flags once the USART is in master SPI mode (from the fifth datasheet audit of the serial chapters).
/// </summary>
[TestFixture]
public class UsartMasterSpiErrorFlags
{
	const int UCSR0A = 0xc0, UCSR0B = 0xc1, UCSR0C = 0xc2;
	const int FE = 0x10, DOR = 0x08, UPE = 0x04;

	[TestCase (true, false, Description = "FE")]
	[TestCase (false, true, Description = "UPE")]
	[Description ("ATmega328P 21.6.1 Transmitter and Receiver Flags and Interrupts (ATmega2560 23.5.1, word for word): \"the receiver error " +
	              "status flags (FE, DOR, and PE) are not in use and is always read as zero\" in MSPIM mode. A frame received in " +
	              "asynchronous mode with a frame or parity error waits unread in the buffer; UCSR0C then selects master SPI mode " +
	              "(UMSEL0 = 11): UCSR0A reads FE0, DOR0 and UPE0 zero")]
	public void ErrorFlagsReadZeroOnceInMasterSpiMode (bool frameError, bool parityError)
	{
		var cpu = new AvrCpu (new ushort[1024], 8192);
		var portD = new GpioPort (cpu, GpioPort.PortDConfig);
		var usart = new UsartPeripheral (cpu, UsartPeripheral.Usart0Config, 16_000_000);
		cpu.WriteData (UCSR0C, 0x26); // asynchronous, even parity, 8 bits
		cpu.WriteData (UCSR0B, 0x18); // RXEN, TXEN
		Assert.That (usart.WriteByte (0x41, immediate: true, frameError: frameError, parityError: parityError), Is.True);
		Assert.That (cpu.Mmio.Data[UCSR0A] & (FE | UPE), Is.Not.Zero, "precondition: the error flag of the unread frame is set");
		cpu.WriteData (0x2a, 1 << 4); // DDRD4: XCK an output, as MSPIM needs
		cpu.WriteData (UCSR0C, 0xC0); // master SPI mode
		Assert.That (cpu.Mmio.Data[UCSR0A] & (FE | DOR | UPE), Is.Zero);
	}

	// Three frames in the buffer and the shift register, a fourth overruns: DOR comes with the frame after the lost one
	static (AvrCpu Cpu, UsartPeripheral Usart) WithDorAtTheHead (ushort[]? flash = null)
	{
		var cpu = new AvrCpu (flash ?? new ushort[1024], 8192);
		_ = new GpioPort (cpu, GpioPort.PortDConfig);
		var usart = new UsartPeripheral (cpu, UsartPeripheral.Usart0Config, 16_000_000);
		cpu.WriteData (UCSR0B, 0x18);
		for (var b = 1; b <= 4; b++) Assert.That (usart.WriteByte ((ushort)b, immediate: true), Is.True);
		cpu.ReadData (0xc6);
		cpu.ReadData (0xc6);
		Assert.That (cpu.Mmio.Data[UCSR0A] & DOR, Is.EqualTo (DOR), "precondition: DOR with the frame at the head");
		cpu.WriteData (0x2a, 1 << 4);
		return (cpu, usart);
	}

	[Test (Description = "DOR, the third error flag the sentence names, reads zero in master SPI mode too")]
	public void DorReadsZeroInMasterSpiMode ()
	{
		var (cpu, _) = WithDorAtTheHead ();
		cpu.WriteData (UCSR0C, 0xC0);
		Assert.That (cpu.Mmio.Data[UCSR0A] & (FE | DOR | UPE), Is.Zero);
	}

	[Test (Description = "Back to asynchronous mode with the frame still unread: its flags read again (a choice: the sentence speaks of the mode, and the FIFO keeps the flags with the frame, 20.7.2)")]
	public void FlagsReadAgainAfterLeavingMasterSpiMode ()
	{
		var (cpu, _) = WithDorAtTheHead ();
		cpu.WriteData (UCSR0C, 0xC0);
		cpu.WriteData (UCSR0C, 0x06);
		Assert.That (cpu.Mmio.Data[UCSR0A] & DOR, Is.EqualTo (DOR));
	}

	[Test (Description = "Synchronous mode has no such sentence: the flags of the unread frame stay")]
	public void SynchronousModeKeepsTheFlags ()
	{
		var (cpu, _) = WithDorAtTheHead ();
		cpu.WriteData (UCSR0C, 0x46);
		Assert.That (cpu.Mmio.Data[UCSR0A] & DOR, Is.EqualTo (DOR));
	}

	// LDI r16, 0xC0 before the count starts; STS UCSR0C (r16) written in cycle `write`, LDS r17, UCSR0A reading in `read`
	[TestCase (10, 12, 0, Description = "STS UCSR0C written in 10, lands at 11: LDS reading in 12 sees DOR zero")]
	[TestCase (10, 11, 0, Description = "LDS reading in 11, the cycle the write landed on: zero")]
	[TestCase (12, 10, DOR, Description = "LDS reading in 10, before STS UCSR0C written in 12: DOR")]
	public void StsAgainstLds (int write, int read, int dor)
	{
		var words = new List<ushort> { (ushort)(0xE000 | (0xC << 8) | (0 << 4) | 0x0) }; // LDI r16, 0xC0
		var accesses = new List<(int At, ushort[] Words)> {
			(write, [(ushort)(0x9200 | (16 << 4)), (ushort)UCSR0C]),
			(read, [(ushort)(0x9000 | (17 << 4)), (ushort)UCSR0A]),
		};
		var cycle = 0;
		foreach (var (at, instruction) in accesses.OrderBy (a => a.At)) {
			for (; cycle < at - 1; cycle++) words.Add (0x0000);
			words.AddRange (instruction);
			cycle = at + 1;
		}
		var flash = new ushort[1024];
		words.CopyTo (flash);
		var (cpu, _) = WithDorAtTheHead (flash);
		var dec = new NativeLutDecoder ();
		cpu.Pc = 0;
		dec.Decode (cpu);
		cpu.Cycles = 0;
		while (cpu.Cycles < 30) {
			dec.Decode (cpu);
			cpu.Tick ();
		}
		Assert.That (cpu.Mmio.Data[17] & DOR, Is.EqualTo (dor));
	}
}
