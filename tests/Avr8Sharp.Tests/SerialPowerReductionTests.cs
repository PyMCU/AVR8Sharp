using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The USART, the SPI and the TWI with their bit set in PRR: "The current state of the peripheral is frozen and the
/// I/O registers can not be read or written" (ATmega328P datasheet, Power Reduction Register). A write changes
/// nothing, a read gives what the register holds without touching the peripheral, and clearing the bit leaves it "in
/// the same state as before shutdown".
/// </summary>
[TestFixture]
public class SerialPowerReduction : AvrTestBase
{
	const int PRR = PowerReductionPeripheral.MegaPrr;
	const int PRTWI = 0x80;
	const int PRSPI = 0x04;
	const int PRUSART0 = 0x02;

	const int UCSR0A = 0xc0;
	const int UCSR0B = 0xc1;
	const int UCSR0C = 0xc2;
	const int UBRR0L = 0xc4;
	const int UBRR0H = 0xc5;
	const int UDR0 = 0xc6;
	const int RXC = 0x80;
	const int TXC = 0x40;
	const int UDRE = 0x20;
	const int TXEN = 0x08;
	const int RXEN = 0x10;

	const int SPCR = 0x4c;
	const int SPSR = 0x4d;
	const int SPDR = 0x4e;
	const int SPE = 0x40;
	const int MSTR = 0x10;
	const int SPIF = 0x80;

	const int TWBR = 0xb8;
	const int TWSR = 0xb9;
	const int TWAR = 0xba;
	const int TWDR = 0xbb;
	const int TWCR = 0xbc;
	const int TWAMR = 0xbd;
	const int TWINT = 0x80;
	const int TWEA = 0x40;
	const int TWSTA = 0x20;
	const int TWEN = 0x04;

	private UsartPeripheral _usart = null!;
	private SpiPeripheral _spi = null!;
	private TwiPeripheral _twi = null!;

	protected override void SetupPeripherals ()
	{
		_usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
		_spi = new SpiPeripheral (Cpu, SpiPeripheral.SpiConfig, DefaultFreq);
		_twi = new TwiPeripheral (Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
		_ = new PowerReductionPeripheral (Cpu, PowerReductionPeripheral.MegaPrr,
			null, _usart.ClockGate, _spi.ClockGate, null, null, null, null, _twi.ClockGate);
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	private byte[] Registers (params int[] addresses) => addresses.Select (a => Cpu.Mmio.Data[a]).ToArray ();

	// ── USART ────────────────────────────────────────────────────────────────

	[Test (Description = "USART with PRUSART0 set: writes to UCSR0A/B/C, UBRR0 and UDR0 change nothing, TXC is not cleared by writing a one, and the frame in flight carries on where it stopped once the bit is cleared")]
	public void Usart_WritesChangeNothing ()
	{
		Cpu.WriteData (UBRR0L, 9);
		Cpu.WriteData (UCSR0B, TXEN);
		var sent = new List<byte> ();
		_usart.OnByteTransmit = sent.Add;
		Cpu.WriteData (UDR0, 0x41);
		// The frame starts on the first tick of txclk, 16 x 10 = 160 cycles after the UBRR0L write ("A clock is generated
		// each time the counter reaches zero", Internal Clock Generation)
		Run (160 + _usart.CyclesPerChar);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC));
		Cpu.WriteData (UDR0, 0x42); // a frame in flight
		Run (100);
		var before = Registers (UCSR0A, UCSR0B, UCSR0C, UBRR0L, UBRR0H);

		Cpu.WriteData (PRR, PRUSART0);
		Cpu.WriteData (UCSR0A, TXC | 0x02);
		Cpu.WriteData (UCSR0B, RXEN);
		Cpu.WriteData (UCSR0C, 0x40);
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UBRR0H, 1);
		Cpu.WriteData (UDR0, 0x43);
		Assert.That (Registers (UCSR0A, UCSR0B, UCSR0C, UBRR0L, UBRR0H), Is.EqualTo (before));
		Run (10_000);

		Cpu.WriteData (PRR, 0);
		Assert.That (Registers (UCSR0A, UCSR0B, UCSR0C, UBRR0L, UBRR0H), Is.EqualTo (before), "as before shutdown");
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC), "the TXC of the first frame, kept through the UDR write and the PRR write of a one");
		Cpu.WriteData (UCSR0A, TXC);
		Run (_usart.CyclesPerChar - 101);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (TXC | UDRE), Is.EqualTo (UDRE));
		Run (1);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC), "the second frame ends where it would have");
		Assert.That (sent, Is.EqualTo (new byte[] { 0x41, 0x42 }), "the byte written under PRR was not taken");
	}

	[Test (Description = "USART with PRUSART0 set: a read of UDR0 gives the byte at the head of the receive buffer and leaves it there, with RXC")]
	public void Usart_UdrReadTakesNothing ()
	{
		Cpu.WriteData (UCSR0B, RXEN);
		_usart.WriteByte (0x5A, immediate: true);
		_usart.WriteByte (0xA5, immediate: true);

		Cpu.WriteData (PRR, PRUSART0);
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x5A));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x5A));
		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.EqualTo (RXC));

		Cpu.WriteData (PRR, 0);
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x5A));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0xA5));
		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero);
	}

	[Test (Description = "USART with PRUSART0 set: a falling edge on RXD starts no frame, then or when the bit is cleared")]
	public void Usart_RxdEdgeStartsNothing ()
	{
		var portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		portD.SetPinValue (0, true);
		Cpu.WriteData (UBRR0L, 0);
		Cpu.WriteData (UCSR0B, RXEN);
		Cpu.WriteData (PRR, PRUSART0);
		portD.SetPinValue (0, false);
		Run (100);
		Assert.That (_usart.RxBusy, Is.False);
		Cpu.WriteData (PRR, 0);
		Run (16 * 12);
		Assert.That (_usart.RxBusy, Is.False);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero, "the edge came while the clock was stopped");
	}

	// ── SPI ──────────────────────────────────────────────────────────────────

	[Test (Description = "SPI with PRSPI set: writes to SPCR, SPSR and SPDR change nothing and start no transfer")]
	public void Spi_WritesChangeNothing ()
	{
		Cpu.WriteData (SPCR, SPE | MSTR);
		var before = Registers (SPCR, SPSR, SPDR);

		Cpu.WriteData (PRR, PRSPI);
		Cpu.WriteData (SPCR, 0);
		Cpu.WriteData (SPSR, 1);
		Cpu.WriteData (SPDR, 0x55);
		Assert.That (Registers (SPCR, SPSR, SPDR), Is.EqualTo (before));

		Cpu.WriteData (PRR, 0);
		Run (1000);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.Zero, "no transfer was started");
	}

	[Test (Description = "SPI with PRSPI set: reading SPSR and then SPDR does not clear SPIF; SPSR read before shutdown and SPDR after it clears it")]
	public void Spi_ReadsHaveNoSideEffects ()
	{
		Cpu.WriteData (SPCR, SPE | MSTR);
		Cpu.WriteData (SPDR, 0x55);
		Run (_spi.TransferCycles);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF));

		Cpu.WriteData (PRR, PRSPI);
		Cpu.ReadData (SPSR);
		Cpu.ReadData (SPDR);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF), "frozen: SPIF stays");

		Cpu.WriteData (PRR, 0);
		Cpu.ReadData (SPDR);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF), "the SPSR read under PRR did not count");
		Cpu.ReadData (SPSR);
		Cpu.WriteData (PRR, PRSPI);
		Cpu.WriteData (PRR, 0);
		Cpu.ReadData (SPDR);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.Zero, "the sequence started before shutdown ends after it");
	}

	[Test (Description = "SPI slave with PRSPI set: a transfer from an external master is not taken")]
	public void Spi_SlaveTakesNothing ()
	{
		Cpu.WriteData (SPCR, SPE);
		Cpu.WriteData (SPDR, 0x3C);
		Cpu.WriteData (PRR, PRSPI);

		Assert.That (_spi.SimulateMasterTransfer (0x81, out _), Is.False);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.Zero);

		Cpu.WriteData (PRR, 0);
		Assert.That (_spi.SimulateMasterTransfer (0x81, out var reply), Is.True);
		Assert.That (reply, Is.EqualTo (0x3C));
	}

	// ── TWI ──────────────────────────────────────────────────────────────────

	[Test (Description = "TWI with PRTWI set: writes to TWBR, TWSR, TWAR, TWDR, TWAMR and TWCR change nothing; TWINT is not cleared and no START goes out")]
	public void Twi_WritesChangeNothing ()
	{
		Cpu.WriteData (TWCR, TWEN | TWINT | TWSTA);
		Run (200);
		Assert.That (Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo (0x08));
		var before = Registers (TWBR, TWSR, TWAR, TWDR, TWCR, TWAMR);

		Cpu.WriteData (PRR, PRTWI);
		Cpu.WriteData (TWBR, 12);
		Cpu.WriteData (TWSR, 3);
		Cpu.WriteData (TWAR, 0x84);
		Cpu.WriteData (TWDR, 0xA4);
		Cpu.WriteData (TWAMR, 0x02);
		Cpu.WriteData (TWCR, TWEN | TWINT | TWEA);
		Run (1000);
		Assert.That (Registers (TWBR, TWSR, TWAR, TWDR, TWCR, TWAMR), Is.EqualTo (before));

		Cpu.WriteData (PRR, 0);
		Run (1000);
		Assert.That (Registers (TWBR, TWSR, TWAR, TWDR, TWCR, TWAMR), Is.EqualTo (before), "as before shutdown");
	}

	[Test (Description = "TWI slave with PRTWI set: data, a STOP and an acknowledge from an external master change nothing")]
	public void Twi_SlaveTakesNothing ()
	{
		Cpu.WriteData (TWAR, 0x84);
		Cpu.WriteData (TWCR, TWEN | TWEA);
		Assert.That (_twi.SimulateIncomingAddress (0x42, true), Is.True);
		Cpu.WriteData (TWCR, TWEN | TWEA | TWINT);
		Cpu.WriteData (PRR, PRTWI);

		Assert.That (_twi.SimulateIncomingData (0x11), Is.False);
		_twi.SimulateIncomingStop ();
		Assert.That (Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo (0xf8), "between states since TWINT was written, and frozen there");
		Assert.That (Cpu.Mmio.Data[TWCR] & TWINT, Is.Zero);

		Cpu.WriteData (PRR, 0);
		Assert.That (_twi.SimulateIncomingData (0x11), Is.True, "still addressed");
	}
}
