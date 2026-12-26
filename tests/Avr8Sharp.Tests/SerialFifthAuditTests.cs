using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Fifth datasheet audit of the serial chapters (ATmega328P 19 to 21, ATmega2560 21 to 23): cycle counts read by firmware
/// at the cycle before, the cycle of and the cycle after, the writes made by OUT and by STS, and statements no earlier
/// ledger line pinned.
/// </summary>
[TestFixture]
public class SerialFifthAudit
{
	const int DDRB = 0x24, PORTB = 0x25, SPCR = 0x4c, SPSR = 0x4d, SPDR = 0x4e;
	const int PIND = 0x29, DDRD = 0x2a, PORTD = 0x2b;
	const int UCSR0A = 0xc0, UCSR0B = 0xc1, UCSR0C = 0xc2, UBRR0L = 0xc4, UDR0 = 0xc6;

	static ushort Ldi (int d, int k) => (ushort)(0xE000 | ((k & 0xF0) << 4) | ((d - 16) << 4) | (k & 0x0F));
	static ushort Io (bool write, int dataAddress, int r)
	{
		var a = dataAddress - 0x20;
		return (ushort)((write ? 0xB800 : 0xB000) | ((a & 0x30) << 5) | (r << 4) | (a & 0x0F));
	}
	static ushort[] Mem (bool write, int dataAddress, int r) => [(ushort)((write ? 0x9200 : 0x9000) | (r << 4)), (ushort)dataAddress];

	// LDI r17, value before the count starts, then the accesses: (cycle of the access, write, address, by STS or LDS).
	// A write stores r17, a read loads r16; NOPs between them.
	static AvrCpu Program (int value, params (int At, bool Write, int Address, bool TwoCycle)[] accesses)
	{
		var words = new List<ushort> { Ldi (17, value) };
		var cycle = 0;
		foreach (var (at, write, address, twoCycle) in accesses) {
			for (; cycle < (twoCycle ? at - 1 : at); cycle++) words.Add (0x0000);
			if (twoCycle) words.AddRange (Mem (write, address, write ? 17 : 16));
			else words.Add (Io (write, address, write ? 17 : 16));
			cycle = at + 1;
		}
		var flash = new ushort[1024];
		words.CopyTo (flash);
		return new AvrCpu (flash, 8192);
	}

	static void RunTo (AvrCpu cpu, IInstructionDecoder dec, ulong end)
	{
		while (cpu.Cycles < end) {
			dec.Decode (cpu);
			cpu.Tick ();
		}
	}

	static IInstructionDecoder Start (AvrCpu cpu)
	{
		var dec = new NativeLutDecoder ();
		dec.Decode (cpu); // the LDI
		cpu.Cycles = 0;
		return dec;
	}

	[TestCase (false, 42, false, 0)]
	[TestCase (false, 43, false, 0x80)]
	[TestCase (false, 44, false, 0x80)]
	[TestCase (true, 42, true, 0)]
	[TestCase (true, 43, true, 0x80)]
	[TestCase (true, 44, true, 0x80)]
	[TestCase (false, 42, true, 0)]
	[TestCase (true, 43, false, 0x80)]
	[Description ("ATmega328P 19.2: \"When configured as a Master ... Writing a byte to the SPI Data Register starts the SPI clock " +
	              "generator ... After shifting one byte, the SPI clock generator stops, setting the end of Transmission Flag (SPIF)\"; " +
	              "Table 19-5, SPR = 00 without SPI2X: fosc/4. SPDR written in cycle 10 (OUT, or STS in its second cycle) lands at 11; " +
	              "eight SCK periods of 4 cycles later SPIF is set: a read of SPSR (IN, or LDS in its second cycle) in 42 sees it clear, in 43 and 44 set")]
	public void Spi_SpifAtFoscOver4_EightPeriodsAfterTheLanding (bool stsWrite, int read, bool ldsRead, int spif)
	{
		var cpu = Program (0x5A, (10, true, SPDR, stsWrite), (read, false, SPSR, ldsRead));
		_ = new GpioPort (cpu, GpioPort.PortBConfig);
		_ = new SpiPeripheral (cpu, SpiPeripheral.SpiConfig, 16_000_000);
		var dec = Start (cpu);
		cpu.WriteData (DDRB, (1 << 2) | (1 << 3) | (1 << 5));
		cpu.WriteData (PORTB, 1 << 2);
		cpu.WriteData (SPCR, 0x50); // SPE, MSTR, fosc/4
		RunTo (cpu, dec, 80);
		Assert.That (cpu.Mmio.Data[16] & 0x80, Is.EqualTo (spif));
	}

	// UBRR0 = 0 from the reset at cycle 0 (no tick there): txclk ticks every 16 cycles, at 16, 32, ...; an 8N1 frame is 160 cycles
	[TestCase (175, 0)]
	[TestCase (176, 0x40)]
	[TestCase (177, 0x40)]
	[Description ("ATmega328P 20.6.3: \"The Transmit Complete (TXCn) Flag bit is set one when the entire frame in the Transmit Shift " +
	              "Register has been shifted out and there are no new data currently present in the transmit buffer\"; Table 20-1, BAUD = " +
	              "fosc/16(UBRRn + 1). STS UDR0 written in cycle 15 lands on the tick at 16 and the frame starts there; ten bits of 16 " +
	              "cycles later, at 176, TXC0 is set: LDS of UCSR0A reading in 175 sees it clear, in 176 and 177 set")]
	public void Usart_TxcAtTheEndOfTheFrame (int read, int txc)
	{
		var cpu = Program (0x55, (15, true, UDR0, true), (read, false, UCSR0A, true));
		_ = new UsartPeripheral (cpu, UsartPeripheral.Usart0Config, 16_000_000);
		var dec = Start (cpu);
		cpu.WriteData (UCSR0B, 0x08); // TXEN
		RunTo (cpu, dec, 200);
		Assert.That (cpu.Mmio.Data[16] & 0x40, Is.EqualTo (txc));
	}

	// A synchronous slave (UMSEL = 01, DDRD4 clear, UCPOL = 0: data set up on the rising edge) with a byte loaded and XCK
	// left floating; the firmware raises XCK through its pull-up by writing PORTD4 (with PD1 TXD driven by the USART)
	[TestCase (false, 13, false)]
	[TestCase (true, 13, false)]
	[TestCase (false, 14, true)]
	[TestCase (false, 15, true)]
	[TestCase (false, 16, true)]
	[Description ("ATmega328P 20.3.3 External Clock: \"External clock input from the XCKn pin is sampled by a synchronization register " +
	              "... The output from the synchronization register must then pass through an edge detector before it can be used by " +
	              "the Transmitter and Receiver. This process introduces a two CPU clock period delay\". PORTD written in cycle 10 (OUT, or " +
	              "STS in its second cycle) raises the input XCK through its pull-up at the landing, 11; the transmitter sets the start " +
	              "bit up two clocks later, 13; PIND shows TXD low from 14 (Figure 14-4): IN PIND in 13 reads TXD high, in 14, 15 and 16 low")]
	public void Usart_XckEdgeFromAPortWrite_TwoClocksToTheTransmitter (bool sts, int read, bool txdLow)
	{
		var cpu = Program (0x10, (10, true, PORTD, sts), (read, false, PIND, false));
		var portD = new GpioPort (cpu, GpioPort.PortDConfig);
		_ = new UsartPeripheral (cpu, UsartPeripheral.Usart0Config, 16_000_000);
		var dec = Start (cpu);
		cpu.WriteData (UCSR0C, 0x46); // synchronous, 8 bits, UCPOL = 0
		cpu.WriteData (UCSR0B, 0x08); // TXEN
		cpu.WriteData (UDR0, 0x00);
		var txd = new List<(ulong, bool)> ();
		portD.AddPinInputListener (1, l => txd.Add ((cpu.EventCycle, l)));
		RunTo (cpu, dec, 40);
		Assert.Multiple (() => {
			Assert.That (txd.FirstOrDefault (), Is.EqualTo ((13UL, false)), "the start bit on TXD");
			Assert.That ((cpu.Mmio.Data[16] & 0x02) == 0, Is.EqualTo (txdLow), "PIND1");
		});
	}

	[TestCase (false)]
	[TestCase (true)]
	[Description ("ATmega328P 21.5.1, Note: \"To ensure immediate initialization of the XCKn output the baud-rate register (UBRRn) must " +
	              "be zero at the time the transmitter is enabled\". After a reset (UBRR0 = 0), DDRD4 set, MSPIM selected with UCPOL and " +
	              "TXEN written: XCK is at its idle level, UCPOL, from the landing of the TXEN write on")]
	public void Mspim_XckInitialisedAtOnceWithUbrrZero (bool ucpol)
	{
		var cpu = Program (0x08, (10, true, UCSR0B, true), (11, false, PIND, false));
		_ = new GpioPort (cpu, GpioPort.PortDConfig);
		_ = new UsartPeripheral (cpu, UsartPeripheral.Usart0Config, 16_000_000);
		var dec = Start (cpu);
		cpu.WriteData (DDRD, 1 << 4);
		cpu.WriteData (UCSR0C, (byte)(0xC0 | (ucpol ? 0x01 : 0)));
		RunTo (cpu, dec, 13);
		Assert.That ((cpu.Mmio.Data[16] & 0x10) != 0, Is.EqualTo (ucpol), "PIND4 read in the cycle after the landing");
	}

	[Test (Description = "ATmega328P 21.2: \"The parity generator and checker, the data and clock recovery logic, and the RX and TX control " +
	                     "logic is disabled\"; 21.5: \"A serial frame for the MSPIM is defined to be one character of 8 data bits\"; 21.8.4 bits " +
	                     "5:3 reserved in MSPI mode. With UPM0 = 10 (even parity) and USBS0 set left in UCSR0C, 0x00 sent at UBRR0 = 1: TXD low " +
	                     "for exactly eight bits of 4 cycles (an even parity bit of 0x00 would be a ninth low bit), 16 XCK edges, TXC0 at the " +
	                     "end of the eighth bit")]
	public void Mspim_UpmAndUsbsIgnored_EightBitsOnTxd ()
	{
		var cpu = new AvrCpu (new ushort[1024], 8192);
		var portD = new GpioPort (cpu, GpioPort.PortDConfig);
		_ = new UsartPeripheral (cpu, UsartPeripheral.Usart0Config, 16_000_000);
		cpu.WriteData (DDRD, 1 << 4);
		cpu.WriteData (UCSR0C, 0xC0 | 0x20 | 0x08); // MSPIM, UPM1, USBS
		cpu.WriteData (UCSR0B, 0x08);
		cpu.WriteData (UBRR0L, 1);
		var txd = new List<(ulong, bool)> ();
		var xck = 0;
		portD.AddPinInputListener (1, l => txd.Add ((cpu.EventCycle, l)));
		portD.AddPinInputListener (4, _ => xck++);
		void Run (int n) { for (var i = 0; i < n; i++) { cpu.Cycles++; cpu.Tick (); } }
		Run (3);
		var start = cpu.Cycles + 1; // the next tick of txclk, every 4 cycles from the UBRR0L write
		cpu.WriteData (UDR0, 0x00);
		Run (32);
		Assert.That (cpu.Mmio.Data[UCSR0A] & 0x40, Is.Zero, "TXC not before the end of the eighth bit");
		Run (10);
		Assert.Multiple (() => {
			Assert.That (txd, Is.EqualTo (new[] { (start, false), (start + 32, true) }));
			Assert.That (xck, Is.EqualTo (16));
			Assert.That (cpu.Mmio.Data[UCSR0A] & 0x40, Is.EqualTo (0x40));
		});
	}

	[Test (Description = "ATmega328P 20.11.2 UCSRnA bit 2 UPEn: \"This bit is set if the next character in the receive buffer had a Parity " +
	                     "Error when received and the Parity Checking was enabled at that point (UPMn1 = 1). This bit is valid until the " +
	                     "receive buffer (UDRn) is read\"; 20.7.5: \"The result of the check is stored in the receive buffer together with the " +
	                     "received data\". Against 20.7.4 \"If Parity Check is not enabled the UPEn bit will always be read zero\" the " +
	                     "register's own description wins (docs/compat/index.md): a frame received with a parity error while UPM01 was set " +
	                     "keeps UPE0 after UPM0 is cleared, until UDR0 is read")]
	public void Usart_UpeStoredWithItsFrame_ParityCheckingDisabledLater ()
	{
		var cpu = new AvrCpu (new ushort[1024], 8192);
		var usart = new UsartPeripheral (cpu, UsartPeripheral.Usart0Config, 16_000_000);
		cpu.WriteData (UCSR0C, 0x26);
		cpu.WriteData (UCSR0B, 0x10);
		Assert.That (usart.WriteByte (0x41, immediate: true, parityError: true), Is.True);
		Assert.That (usart.WriteByte (0x42, immediate: true), Is.True);
		cpu.WriteData (UCSR0C, 0x06); // parity checking off
		Assert.That (cpu.Mmio.Data[UCSR0A] & 0x04, Is.EqualTo (0x04), "stored with the first frame");
		cpu.ReadData (UDR0);
		Assert.That (cpu.Mmio.Data[UCSR0A] & 0x04, Is.Zero, "the second frame had none");
	}

	[Test (Description = "ATmega328P 20.9.1 Using MPCMn: \"1. All Slave MCUs are in Multi-processor Communication mode (MPCMn in UCSRnA is " +
	                     "set). 2. The Master MCU sends an address frame, and all slaves receive and read this frame. In the Slave MCUs, the " +
	                     "RXCn Flag in UCSRnA will be set as normal. 3. Each Slave MCU reads the UDRn Register and determines if it has been " +
	                     "selected. If so, it clears the MPCMn bit in UCSRnA ... 4. The addressed MCU will receive all data frames until a new " +
	                     "address frame is received. The other Slave MCUs, which still have the MPCMn bit set, will ignore the data frames. 5. " +
	                     "When the last data frame is received by the addressed MCU, the addressed MCU sets the MPCMn bit and waits for a new " +
	                     "address frame from master\"; nine data bits, the ninth the frame type")]
	public void Mpcm_TheProcedureOfTheDatasheet ()
	{
		var cpu = new AvrCpu (new ushort[1024], 8192);
		var addressed = new UsartPeripheral (cpu, UsartPeripheral.Usart0Config, 16_000_000);
		cpu.WriteData (UCSR0C, 0x06);
		cpu.WriteData (UCSR0B, 0x14); // RXEN, UCSZ2: nine bits
		cpu.WriteData (UCSR0A, 0x01); // MPCM
		var read = new List<int> ();
		void Frame (ushort value)
		{
			Assert.That (addressed.WriteByte (value, immediate: true), Is.True);
			while ((cpu.Mmio.Data[UCSR0A] & 0x80) != 0) {
				var rxb8 = (cpu.Mmio.Data[UCSR0B] & 0x02) << 7;
				read.Add (rxb8 | cpu.ReadData (UDR0));
			}
		}
		Frame (0x033);          // a data frame before any address: ignored
		Frame (0x101);          // the address frame: RXC as normal
		cpu.WriteData (UCSR0A, 0x00); // selected: MPCM cleared
		Frame (0x044);          // data frames received
		Frame (0x045);
		cpu.WriteData (UCSR0A, 0x01); // the last data frame: MPCM set again
		Frame (0x046);          // data for another slave: ignored
		Frame (0x102);          // the next address frame
		Assert.That (read, Is.EqualTo (new[] { 0x101, 0x044, 0x045, 0x102 }));
	}
}
