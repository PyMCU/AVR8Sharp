using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// TXCn (ATmega328P datasheet, Transmitter Flags and Interrupts): "The TXCn Flag bit is automatically cleared when a
/// transmit complete interrupt is executed, or it can be cleared by writing a one to its bit location", and USART
/// Initialization: "the TXCn Flag must be cleared before each transmission (before UDRn is written) if it is used
/// for this purpose". A write to UDRn leaves it as it is.
/// </summary>
[TestFixture]
public class UsartTxcFlag : AvrTestBase
{
	const int UCSR0A = 0xc0;
	const int UCSR0B = 0xc1;
	const int UCSR0C = 0xc2;
	const int UBRR0L = 0xc4;
	const int UDR0 = 0xc6;
	const int TXC = 0x40;
	const int TXEN = 0x08;
	const int TXCIE = 0x40;

	protected override void SetupPeripherals ()
	{
		_ = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, 16_000_000);
	}

	[Test (Description = "A write to UDR0 after a frame leaves TXC set (from the datasheet audit of the serial chapters)")]
	public void WritingUdrLeavesTxcSet ()
	{
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UBRR0L, 103);
		Cpu.WriteData (UDR0, 0x41);
		// the byte waits for the first tick of txclk after the UBRR0L write ("A clock is generated each time the counter
		// reaches zero"), and the frame scheduled from it ends one step after a jump
		Cpu.Cycles += 20_000; // one frame is 16,640 cycles
		Cpu.Tick ();
		Cpu.Cycles += 1;
		Cpu.Tick ();
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC), "the first frame is out");

		Cpu.WriteData (UDR0, 0x42);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC), "writing UDR0 must not clear TXC");
		Cpu.WriteData (UCSR0A, TXC);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.Zero, "writing a one clears it");
		Cpu.Cycles += 20_000;
		Cpu.Tick (); // the byte goes to the shift register on its tick of txclk, and the frame is due by now
		Cpu.Cycles += 1;
		Cpu.Tick ();
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC), "set again at the end of the second frame");
	}

	[Test (Description = "Master SPI mode: a write to UDR0 leaves TXC set too")]
	public void MasterSpi_WritingUdrLeavesTxcSet ()
	{
		Cpu.WriteData (UCSR0C, 0xc0);
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UDR0, 0x41);
		// the byte waits for the first tick of txclk after the UBRR0L write ("A clock is generated each time the counter
		// reaches zero"), and the frame scheduled from it ends one step after a jump
		Cpu.Cycles += 100;
		Cpu.Tick ();
		Cpu.Cycles += 1;
		Cpu.Tick ();
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC));
		Cpu.WriteData (UDR0, 0x42);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC));
	}

	[Test (Description = "A pending TX complete interrupt is not cancelled by a UDR0 write: it is cleared when its vector runs")]
	public void PendingInterruptSurvivesAUdrWrite ()
	{
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UBRR0L, 0);
		Cpu.WriteData (UDR0, 0x41);
		// the byte waits for the first tick of txclk after the UBRR0L write ("A clock is generated each time the counter
		// reaches zero"), and the frame scheduled from it ends one step after a jump
		Cpu.Cycles += 200;
		Cpu.Tick ();
		Cpu.Cycles += 1;
		Cpu.Tick ();
		Cpu.WriteData (UDR0, 0x42);
		Cpu.WriteData (UCSR0B, TXEN | TXCIE);
		Cpu.WriteData (0x5d, 0xff); // SP
		Cpu.WriteData (0x5e, 0x08);
		Cpu.WriteData (0x5f, 0x80); // SREG: I
		Cpu.Cycles += 1;
		Cpu.Tick ();
		Assert.That (Cpu.Pc, Is.EqualTo (0x28), "USART_TX_vect");
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.Zero, "cleared by the interrupt");
	}
}
