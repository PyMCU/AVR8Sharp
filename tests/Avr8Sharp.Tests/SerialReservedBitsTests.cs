using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Read-only reserved bits of the serial peripherals (ATmega328P and ATmega2560 datasheets, register descriptions):
/// a write of ones leaves them zero.
/// </summary>
[TestFixture]
public class SerialReservedBits : AvrTestBase
{
	const int UBRR0L = 0xc4;
	const int UBRR0H = 0xc5;
	const int TWCR = 0xbc;
	const int TWAMR = 0xbd;

	private UsartPeripheral _usart = null!;

	protected override void SetupPeripherals ()
	{
		_usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
		_ = new TwiPeripheral (Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
	}

	[Test (Description = "UBRR0H: bits 15:12 are reserved and read-only (\"UBRRn[11:0]\", a 12-bit register), so UBRR is at most 4095")]
	public void Ubrrh_UpperNibbleReadOnly ()
	{
		Cpu.WriteData (UBRR0H, 0xFF);
		Cpu.WriteData (UBRR0L, 0xFF);
		Assert.That (Cpu.ReadData (UBRR0H), Is.EqualTo (0x0F));
		Assert.That (_usart.UBRR, Is.EqualTo (4095));
	}

	[Test (Description = "TWCR bit 1: \"This bit is a reserved bit and will always read as zero\"")]
	public void Twcr_Bit1ReadsZero ()
	{
		Cpu.WriteData (TWCR, 0x02);
		Assert.That (Cpu.ReadData (TWCR), Is.Zero);
	}

	[Test (Description = "TWAMR bit 0: \"an unused bit ... and will always read as zero\"")]
	public void Twamr_Bit0ReadsZero ()
	{
		Cpu.WriteData (TWAMR, 0xFF);
		Assert.That (Cpu.ReadData (TWAMR), Is.EqualTo (0xFE));
	}
}
