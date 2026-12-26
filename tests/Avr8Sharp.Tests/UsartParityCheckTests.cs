using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// UPEn (ATmega328P datasheet, Receiver Error Flags): "If Parity Check is not enabled the UPEn bit will always be read
/// zero"; UCSRnA bit 2 is set if the character "had a Parity Error when received and the Parity Checking was enabled at
/// that point (UPMn1 = 1)".
/// </summary>
[TestFixture]
public class UsartParityCheck : AvrTestBase
{
	const int UCSR0A = 0xc0;
	const int UCSR0B = 0xc1;
	const int UCSR0C = 0xc2;
	const int RXEN = 0x10;
	const int UPE = 0x04;
	const int RXC = 0x80;
	const int UPM1 = 0x20;
	const int UCSZ_8BIT = 0x06;

	private UsartPeripheral _usart = null!;

	protected override void SetupPeripherals ()
	{
		_usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, 16_000_000);
	}

	[Test (Description = "Parity checking off: a frame delivered with a parity error leaves UPE zero (from the datasheet audit of the serial chapters)")]
	public void UpeReadsZeroWithParityCheckingDisabled ()
	{
		Cpu.WriteData (UCSR0B, RXEN); // UPM0 = 00: parity disabled
		Assert.That (_usart.WriteByte (0x41, immediate: true, parityError: true), Is.True);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | UPE), Is.EqualTo (RXC));
	}

	[Test (Description = "UPMn1 as it is when the frame is received decides: set when the frame ends, the error is reported")]
	public void CheckingEnabledAtTheEndOfTheFrame ()
	{
		Cpu.WriteData (UCSR0B, RXEN);
		Assert.That (_usart.WriteByte (0x41, parityError: true), Is.True);
		Cpu.WriteData (UCSR0C, UPM1 | UCSZ_8BIT);
		Cpu.Cycles += 100_000;
		Cpu.Tick ();
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | UPE), Is.EqualTo (RXC | UPE));
	}
}
