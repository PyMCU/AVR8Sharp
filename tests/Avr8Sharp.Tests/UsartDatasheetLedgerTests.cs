using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Statements of the USART0 and USART in SPI Mode chapters of the ATmega328P datasheet (DS40002061B, chapters 20 and
/// 21; chapters 22 and 23 of the ATmega2560, word for word) that the third audit pass pinned.
/// </summary>
[TestFixture]
public class UsartDatasheetLedger : AvrTestBase
{
	const int UCSR0A = 0xc0;
	const int UCSR0B = 0xc1;
	const int UCSR0C = 0xc2;
	const int UBRR0L = 0xc4;
	const int UBRR0H = 0xc5;
	const int UDR0 = 0xc6;
	const int RXC = 0x80;
	const int TXC = 0x40;
	const int UDRE = 0x20;
	const int FE = 0x10;
	const int DOR = 0x08;
	const int UPE = 0x04;
	const int U2X = 0x02;
	const int MPCM = 0x01;
	const int RXCIE = 0x80;
	const int RXEN = 0x10;
	const int TXEN = 0x08;
	const int UCSZ2 = 0x04;
	const int RXB8 = 0x02;
	const int TXB8 = 0x01;
	const int UMSEL_SYNC = 0x40;
	const int UMSEL_MSPI = 0xC0;
	const int UPM1 = 0x20;
	const int UPM0 = 0x10;
	const int USBS = 0x08;
	const int UCSZ_8BIT = 0x06;
	const int UCPOL = 0x01;
	const int UDORD = 0x04;
	const int UCPHA = 0x02;

	const int DDRD = 0x2a;
	const byte RXD = 0;
	const byte TXD = 1;
	const byte XCK = 4;

	private GpioPort _portD = null!;
	private UsartPeripheral _usart = null!;

	protected override void SetupPeripherals ()
	{
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
	}

	private void W (int address, int value) => Cpu.WriteData ((ushort)address, (byte)value);

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	// Drives RXD with one level per cycle from the next cycle on, applied before the clock events of their cycle
	private void Drive (IReadOnlyList<int> levels)
	{
		foreach (var level in levels) {
			Cpu.Cycles++;
			_portD.SetPinValue (RXD, level != 0);
			Cpu.Tick ();
		}
	}

	private static int[] Wire (int data, int bits, int parity, int stop, int bitCycles)
	{
		var levels = new List<int> { 0 };
		for (var i = 0; i < bits; i++) levels.Add ((data >> i) & 1);
		if (parity >= 0) levels.Add (parity);
		for (var i = 0; i < stop; i++) levels.Add (1);
		return levels.SelectMany (l => Enumerable.Repeat (l, bitCycles)).ToArray ();
	}

	[TestCase (0x38, 0, 0x35, 0x15, Description = "USART 20.4 Frame Formats: \"The Receiver and Transmitter use the same setting\": 5 data bits, odd parity, two stop bits, TXD looped back to RXD")]
	[TestCase (0x06 | UPM1, UCSZ2, 0x1A5, 0x1A5, Description = "USART 20.4 Frame Formats: \"The Receiver and Transmitter use the same setting\": 9 data bits, even parity, one stop bit, TXD looped back to RXD")]
	[TestCase (0x06 | UCPOL, 0, 0x5A, 0x5A, Description = "USART UCSRnC UCPOLn: \"This bit is used for synchronous mode only\": UCPOL set in asynchronous mode leaves the 8N1 frame as it is, TXD looped back to RXD")]
	public void Format_SharedByTransmitterAndReceiver (int ucsrc, int ucsz2, int sent, int expected)
	{
		W (UBRR0L, 1);
		W (UCSR0C, ucsrc);
		W (UCSR0B, TXEN | RXEN | ucsz2 | ((sent & 0x100) != 0 ? TXB8 : 0));
		_portD.SetPinValue (RXD, true);
		_portD.AddListener ((value, previous) => {
			if (((value ^ previous) & (1 << TXD)) != 0) _portD.SetPinValue (RXD, (value & (1 << TXD)) != 0);
		});
		W (UDR0, sent);
		Run (14 * 32 + 64);

		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | FE | DOR | UPE), Is.EqualTo (RXC));
		var ninth = (Cpu.Mmio.Data[UCSR0B] & RXB8) != 0 ? 0x100 : 0;
		Assert.That (ninth | Cpu.ReadData (UDR0), Is.EqualTo (expected));
	}

	[TestCase (5, Description = "USART 20.7.1: \"If the Frame Format is set to receive less than eight bits, the MSBs ... will be read as zero\"; UDRn: \"the receiver will set the unused bits to zero\": 5 bits")]
	[TestCase (6, Description = "USART 20.7.1: \"If the Frame Format is set to receive less than eight bits, the MSBs ... will be read as zero\": 6 bits")]
	[TestCase (7, Description = "USART 20.7.1: \"If the Frame Format is set to receive less than eight bits, the MSBs ... will be read as zero\": 7 bits")]
	public void Receive_UnusedHighBitsReadZero (int bits)
	{
		W (UCSR0C, (bits - 5) << 1);
		W (UCSR0B, RXEN);
		Assert.That (_usart.WriteByte (0xFF, immediate: true), Is.True);
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo ((1 << bits) - 1));
	}

	[Test (Description = "USART 20.7.4 Receiver Error Flags: \"None of the Error Flags can generate interrupts\": FE, DOR and UPE set with I set and RXCIE clear request nothing; RXCIE then requests the RX complete vector")]
	public void ErrorFlags_RequestNoInterrupt ()
	{
		var dispatched = new List<int> ();
		Cpu.OnInterruptDispatch += (vector, _) => dispatched.Add (vector);
		W (UCSR0C, UCSZ_8BIT | UPM1);
		W (UCSR0B, RXEN);
		for (var i = 0; i < 4; i++) _usart.WriteByte (0x10, immediate: true, frameError: true, parityError: true);
		Cpu.ReadData (UDR0);
		Cpu.ReadData (UDR0);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (FE | DOR | UPE), Is.EqualTo (FE | DOR | UPE), "the head frame has all three");
		Cpu.Mmio.Data[SREG] = SREG_I;
		Run (10);
		Assert.That (dispatched, Is.Empty);

		W (UCSR0B, RXEN | RXCIE);
		Run (10);
		Assert.That (dispatched, Is.EqualTo (new[] { 0x24 }));
	}

	[Test (Description = "USART 20.7.4: \"The DORn Flag is cleared when the frame received was successfully moved from the Shift Register to the receive buffer\": the frame after an overrun reads DOR = 0")]
	public void Dor_ClearedByTheNextFrameMovedToTheBuffer ()
	{
		W (UCSR0B, RXEN);
		for (var i = 1; i <= 4; i++) _usart.WriteByte ((ushort)i, immediate: true);
		var frames = new List<(int, int)> ();
		while ((Cpu.Mmio.Data[UCSR0A] & RXC) != 0) {
			var dor = Cpu.Mmio.Data[UCSR0A] & DOR;
			frames.Add ((Cpu.ReadData (UDR0), dor));
		}
		Assert.That (frames, Is.EqualTo (new[] { (1, 0), (2, 0), (4, DOR) }), "frame 3, in the shift register, lost to frame 4's start bit");

		_usart.WriteByte (5, immediate: true);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | DOR), Is.EqualTo (RXC));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (5));
	}

	[Test (Description = "USART 20.8.2 and Figure 20-7: \"Note that the Receiver only uses the first stop bit of a frame\"; \"the new high to low transition indicating the start bit of a new frame can come right after the last of the bits used for majority voting\" (A): with USBS set, a start bit right after sample 10 of the first stop bit is received")]
	public void Receive_NextStartBitRightAfterTheLastVotingSample ()
	{
		W (UBRR0L, 1); // a sample every 2 cycles, 32 per bit
		W (UCSR0C, UCSZ_8BIT | USBS); // "The Receiver ignores this setting"
		W (UCSR0B, RXEN);
		_portD.SetPinValue (RXD, true);
		Run (5);

		// Frame A from the next cycle on; its stop bit is high up to frame cycle 9 * 32 + 18, its sample 10 (the moment RXC rises,
		// SerialPins.Usart_Receive_FrameFromRxd), and frame B's start bit falls on the cycle after
		var levels = new List<int> (Wire (0x55, 8, -1, 1, 32)[..(9 * 32 + 19)]);
		levels.AddRange (Wire (0xA3, 8, -1, 1, 32));
		levels.AddRange (Enumerable.Repeat (1, 32));
		Drive (levels);

		var frames = new List<(int, int)> ();
		while ((Cpu.Mmio.Data[UCSR0A] & RXC) != 0) {
			var status = Cpu.Mmio.Data[UCSR0A] & (FE | DOR | UPE);
			frames.Add ((Cpu.ReadData (UDR0), status));
		}
		Assert.That (frames, Is.EqualTo (new[] { (0x55, 0), (0xA3, 0) }));
	}

	[Test (Description = "USART 20.9 Multi-processor Communication Mode: \"The Transmitter is unaffected by the MPCMn setting\": with MPCM set a 9-bit frame goes out with TXB8 as written and takes as long as without")]
	public void Mpcm_LeavesTheTransmitterAlone ()
	{
		(List<ushort> Frames, ulong Txc) Send (bool mpcm)
		{
			Setup ();
			var frames = new List<ushort> ();
			_usart.OnFrameTransmit = frames.Add;
			W (UCSR0A, mpcm ? MPCM : 0);
			W (UCSR0C, UCSZ_8BIT);
			W (UCSR0B, TXEN | UCSZ2);
			W (UDR0, 0x42);
			Run (200);
			W (UCSR0A, (mpcm ? MPCM : 0) | TXC); // TXC of the first frame cleared by writing a one
			W (UCSR0B, TXEN | UCSZ2 | TXB8);
			W (UDR0, 0x43);
			while ((Cpu.Mmio.Data[UCSR0A] & TXC) == 0 && Cpu.Cycles < 2000) Run (1);
			return (frames, Cpu.Cycles);
		}

		var without = Send (false);
		var with = Send (true);
		Assert.That (with.Frames, Is.EqualTo (new ushort[] { 0x042, 0x143 }));
		Assert.That (with.Txc, Is.EqualTo (without.Txc));
	}

	[Test (Description = "USART register descriptions, Initial Value: UDRn 0, UCSRnA 0x20 (UDREn), UCSRnB 0x00, UCSRnC 0x06, UBRRnH and UBRRnL 0, whatever they held before the reset")]
	public void Registers_ResetValues ()
	{
		W (UCSR0A, U2X | MPCM);
		W (UCSR0B, TXEN | RXEN | UCSZ2 | TXB8);
		W (UCSR0C, UMSEL_SYNC | UPM1 | USBS | UCPOL);
		W (UBRR0H, 0x0F);
		W (UBRR0L, 0xFF);
		_usart.WriteByte (0x1FF, immediate: true);

		Cpu.Reset ();

		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[UCSR0A], Is.EqualTo (0x20));
			Assert.That (Cpu.Mmio.Data[UCSR0B], Is.EqualTo (0x00));
			Assert.That (Cpu.Mmio.Data[UCSR0C], Is.EqualTo (0x06));
			Assert.That (Cpu.Mmio.Data[UBRR0H], Is.Zero);
			Assert.That (Cpu.Mmio.Data[UBRR0L], Is.Zero);
			Assert.That (Cpu.ReadData (UDR0), Is.Zero, "the unread frame went with the reset");
		});
	}

	[Test (Description = "USART UCSRnB, Bit 1 RXB8n: Read/Write \"R\": a write of UCSRnB leaves RXB8 as the received frame set it")]
	public void Rxb8_IsReadOnly ()
	{
		W (UCSR0B, RXEN | UCSZ2 | RXB8);
		Assert.That (Cpu.Mmio.Data[UCSR0B] & RXB8, Is.Zero, "a one written does not stick");
		_usart.WriteByte (0x100, immediate: true);
		Assert.That (Cpu.Mmio.Data[UCSR0B] & RXB8, Is.EqualTo (RXB8));
		W (UCSR0B, RXEN | UCSZ2);
		Assert.That (Cpu.Mmio.Data[UCSR0B] & RXB8, Is.EqualTo (RXB8), "a zero written does not clear it");
	}

	[Test (Description = "USART 20.3.1/20.3.2: txclk is the baud rate generator divided by 8 with U2X: UBRR = 0, a UDR0 write 3 cycles after the UBRR0L write starts its frame 8 cycles after it, UDRE clear until then")]
	public void Transmitter_DoubleSpeed_TxclkEveryEightCycles ()
	{
		var starts = new List<ulong> ();
		_usart.OnByteTransmit = _ => starts.Add (Cpu.Cycles);
		W (UCSR0A, U2X);
		W (UBRR0L, 0);
		var phase = Cpu.Cycles;
		W (UCSR0B, TXEN);
		Run (3);
		W (UDR0, 0x55);
		Run (4);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & UDRE, Is.Zero, "cycle 7: waiting in the buffer");
		Run (1);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & UDRE, Is.EqualTo (UDRE));
		Assert.That (starts, Is.EqualTo (new[] { phase + 8 }));
	}

	[TestCase (U2X, UCSZ_8BIT, 0, 77 * 2, Description = "USART byte path, 20.7.1 \"When the first stop bit is received ... moved into the receive buffer\": U2X, 8N1, UBRR = 1: RXC at sample 6 of 8 of the stop bit, (9 x 8 + 5) x 2 cycles after the start bit")]
	[TestCase (0, UCSZ_8BIT | UPM1 | USBS, UCSZ2, 185 * 2, Description = "USART byte path, 20.7.1: 9 data bits, even parity, two stop bits, UBRR = 1: RXC at sample 10 of the first stop bit, (11 x 16 + 9) x 2 cycles after the start bit")]
	[TestCase (0, UMSEL_SYNC | UCSZ_8BIT, 0, 19 * 2, Description = "USART byte path, 20.7.1: synchronous 8N1, UBRR = 1: RXC on the sampling edge of the stop bit, 19 half periods of 2 cycles after the start bit")]
	public void WriteByte_RxcWhenTheFirstStopBitIsReceived (int ucsra, int ucsrc, int ucsz2, int cycles)
	{
		// A synchronous master: a slave's bit time is that of the external XCK, and a frame given to it is taken at once
		if ((ucsrc & UMSEL_SYNC) != 0) W (DDRD, 1 << XCK);
		W (UCSR0A, ucsra);
		W (UBRR0L, 1);
		W (UCSR0C, ucsrc);
		W (UCSR0B, RXEN | ucsz2);
		Assert.That (_usart.WriteByte (0x41), Is.True);
		Run (cycles - 1);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero);
		Run (1);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.EqualTo (RXC));
	}

	// ── USART in SPI mode ────────────────────────────────────────────────────

	private void MasterSpi (int ucsrc = UMSEL_MSPI)
	{
		W (DDRD, 1 << XCK); // "the XCKn pin must be set as output"
		W (UBRR0L, 0);
		W (UCSR0C, ucsrc);
		W (UBRR0L, 0);
	}

	[Test (Description = "USART in SPI mode 21.5: \"16-bit data transfer can be achieved by writing two data bytes to UDRn. A UART transmit complete interrupt will then signal that the 16-bit value has been shifted out\": TXC after the second byte, not between them")]
	public void MasterSpi_SixteenBitsByTwoWrites_TxcAfterBoth ()
	{
		MasterSpi ();
		var starts = new List<ulong> ();
		_usart.OnByteTransmit = _ => starts.Add (Cpu.Cycles);
		_usart.OnSpiTransfer = b => (byte)~b;
		W (UCSR0B, TXEN | RXEN);
		W (UDR0, 0x12);
		while ((Cpu.Mmio.Data[UCSR0A] & UDRE) == 0) Run (1);
		W (UDR0, 0x34);
		while (starts.Count < 2) Run (1);
		Assert.That (starts[1] - starts[0], Is.EqualTo (16UL), "back to back, 8 bits of 2 cycles");
		Run (15);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.Zero, "the first byte ended without TXC");
		Run (1);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC), "TXC when the 16 bits are out");
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0xED));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0xCB));
	}

	[Test (Description = "USART in SPI mode 21.6.2: \"The behavior of the slave devices when disabling the transmitter or receiver is identical to normal USART operation\": TXEN cleared with a byte in the shift register and one in the buffer sends both; RXEN cleared flushes the receive buffer")]
	public void MasterSpi_DisablingAsInNormalMode ()
	{
		MasterSpi ();
		var sent = new List<byte> ();
		_usart.OnByteTransmit = sent.Add;
		_usart.OnSpiTransfer = b => b;
		W (UCSR0B, TXEN | RXEN);
		W (UDR0, 0x12);
		while ((Cpu.Mmio.Data[UCSR0A] & UDRE) == 0) Run (1);
		W (UDR0, 0x34);
		W (UCSR0B, RXEN);
		Run (40);
		Assert.That (sent, Is.EqualTo (new byte[] { 0x12, 0x34 }));
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (TXC | RXC), Is.EqualTo (TXC | RXC));

		W (UCSR0B, 0);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero);
		W (UCSR0B, RXEN);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero, "the two bytes were flushed");
	}

	[Test (Description = "USART in SPI mode 21.8.4 UCSRnC: \"The UDORDn, UCPHAn, and UCPOLn can be set in the same write operation where the MSPIM is enabled\": one write of 0xC7 gives LSB first, mode 3, XCK idle high, and the byte goes out so")]
	public void MasterSpi_UdordUcphaUcpolInTheEnablingWrite ()
	{
		W (DDRD, 1 << XCK);
		W (UCSR0C, UMSEL_MSPI | UDORD | UCPHA | UCPOL);
		Assert.That (_portD.GetPinState (XCK), Is.EqualTo (PinState.High), "idle at UCPOL = 1");
		var atSample = new List<bool> ();
		// Mode 3: data set up on the leading (falling) edge, sampled on the trailing (rising) one
		_portD.AddListener ((value, previous) => {
			if (((value ^ previous) & (1 << XCK)) != 0 && (value & (1 << XCK)) != 0) atSample.Add ((value & (1 << TXD)) != 0);
		});
		W (UCSR0B, TXEN);
		W (UDR0, 0x35);
		Run (100);
		Assert.That (atSample, Is.EqualTo (new[] { true, false, true, false, true, true, false, false }), "0x35 LSB first on the rising edges");
	}

	[Test (Description = "USART in SPI mode 21.8.3 UCSRnB RXENn: \"Enabling the receiver only ... in MSPI mode has no meaning since the transfer is started by the transmitter\": with RXEN alone a UDR write moves nothing")]
	public void MasterSpi_ReceiverAloneMovesNothing ()
	{
		MasterSpi ();
		var sent = 0;
		_usart.OnByteTransmit = _ => sent++;
		W (UCSR0B, RXEN);
		W (UDR0, 0x55);
		Run (200);
		Assert.That (sent, Is.Zero);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (RXC | TXC), Is.Zero);
	}
}
