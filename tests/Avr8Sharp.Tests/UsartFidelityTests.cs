using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

// Receiver FIFO, transmitter enable, MPCM, the ninth bit on transmit and master SPI mode (ATmega328P datasheet, USART and USARTSPI)
public class UsartFidelity
{
	const int FREQ_16MHZ = 16_000_000;

	const int UCSR0A = 0xc0;
	const int UCSR0B = 0xc1;
	const int UCSR0C = 0xc2;
	const int UBRR0L = 0xc4;
	const int UDR0 = 0xc6;

	const int RXC = 0x80;
	const int TXC = 0x40;
	const int UDRE = 0x20;
	const int FE = 0x10;
	const int DOR = 0x08;
	const int UPE = 0x04;
	const int MPCM = 0x01;

	const int RXEN = 0x10;
	const int TXEN = 0x08;
	const int UCSZ2 = 0x04;
	const int RXB8 = 0x02;
	const int TXB8 = 0x01;

	const int UMSEL_SPI = 0xc0;
	const int UDORD = 0x04;
	const int UCPHA = 0x02;
	const int UCPOL = 0x01;
	const int UCSZ_8BIT = 0x06;

	[TestFixture]
	public class ReceiveBuffer : AvrTestBase
	{
		private UsartPeripheral _usart;

		protected override void SetupPeripherals()
		{
			_usart = new UsartPeripheral(Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
			Cpu.WriteData(UCSR0B, RXEN);
		}

		[Test(Description = "With its clock stopped (PRUSART0, or a sleep mode below idle) the receiver takes no frame")]
		public void NoClockNoFrame()
		{
			_usart.ClockGate.PowerReduced = true;
			Assert.That(_usart.WriteByte(0x41), Is.False);

			_usart.ClockGate.PowerReduced = false;
			Assert.That(_usart.WriteByte(0x41), Is.True);
		}

		[Test(Description = "Two unread frames both wait in the two-level receive FIFO; RXC stays set until both are read")]
		public void TwoUnreadFramesAreBothKept()
		{
			_usart.WriteByte(0x41, immediate: true);
			_usart.WriteByte(0x42, immediate: true);

			Assert.That(Cpu.Mmio.Data[UCSR0A] & DOR, Is.Zero, "no overrun with two frames");
			Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x41));
			Assert.That(Cpu.Mmio.Data[UCSR0A] & RXC, Is.EqualTo(RXC), "the second frame is still unread");
			Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x42));
			Assert.That(Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero, "the buffer is empty");
		}

		[Test(Description = "A third frame waits in the receive shift register and moves into the buffer when UDR is read")]
		public void ThirdFrameWaitsInTheShiftRegister()
		{
			_usart.WriteByte(0x41, immediate: true);
			_usart.WriteByte(0x42, immediate: true);
			_usart.WriteByte(0x43, immediate: true);

			Assert.Multiple(() =>
			{
				Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x41));
				Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x42));
				Assert.That(Cpu.Mmio.Data[UCSR0A] & (RXC | DOR), Is.EqualTo(RXC), "the third frame, with no overrun");
				Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x43));
				Assert.That(Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero);
			});
		}

		[Test(Description = "A fourth frame overwrites the one in the shift register; DOR comes with the frame read after the gap")]
		public void OverrunLosesTheFrameInTheShiftRegister()
		{
			var taken = new[]
			{
				_usart.WriteByte(0x41, immediate: true),
				_usart.WriteByte(0x42, immediate: true),
				_usart.WriteByte(0x43, immediate: true),
				_usart.WriteByte(0x44, immediate: true),
			};

			Assert.Multiple(() =>
			{
				Assert.That(taken, Is.All.True, "the receiver takes every frame; the loss happens inside it");
				Assert.That(Cpu.Mmio.Data[UCSR0A] & DOR, Is.Zero, "the head frame was received before the overrun");
				Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x41));
				Assert.That(Cpu.Mmio.Data[UCSR0A] & DOR, Is.Zero, "nothing was lost between the first and the second frame");
				Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x42));
				Assert.That(Cpu.Mmio.Data[UCSR0A] & DOR, Is.EqualTo(DOR), "frames were lost before this one");
				Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x44), "the third frame is the one lost");
				Assert.That(Cpu.Mmio.Data[UCSR0A] & (RXC | DOR), Is.Zero);
			});
		}

		[Test(Description = "FE, UPE and RXB8 belong to the frame at the head of the buffer and change when UDR is read")]
		public void StatusFollowsTheHeadOfTheBuffer()
		{
			Cpu.WriteData(UCSR0C, 0x20 | UCSZ_8BIT); // UPM1: parity checking, which UPE needs
			Cpu.WriteData(UCSR0B, RXEN | UCSZ2); // 9 data bits
			_usart.WriteByte(0x141, immediate: true, frameError: true);
			_usart.WriteByte(0x042, immediate: true, parityError: true);

			Assert.Multiple(() =>
			{
				Assert.That(Cpu.Mmio.Data[UCSR0A] & (FE | UPE), Is.EqualTo(FE), "the first frame's status");
				Assert.That(Cpu.Mmio.Data[UCSR0B] & RXB8, Is.EqualTo(RXB8), "the first frame's ninth bit");
			});
			Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x41));
			Assert.Multiple(() =>
			{
				Assert.That(Cpu.Mmio.Data[UCSR0A] & (FE | UPE), Is.EqualTo(UPE), "the second frame's status");
				Assert.That(Cpu.Mmio.Data[UCSR0B] & RXB8, Is.Zero, "the second frame's ninth bit");
			});
			Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x42));
			Assert.That(Cpu.Mmio.Data[UCSR0A] & (RXC | FE | UPE), Is.Zero);
		}

		[Test(Description = "Disabling the receiver flushes the buffer, the shift register and a frame on its way")]
		public void DisablingTheReceiverFlushesEverything()
		{
			Cpu.WriteData(UBRR0L, 103);
			_usart.WriteByte(0x41, immediate: true);
			_usart.WriteByte(0x42, immediate: true);
			_usart.WriteByte(0x43, immediate: true);
			_usart.WriteByte(0x44);

			Cpu.WriteData(UCSR0B, 0);
			Cpu.WriteData(UCSR0B, RXEN);
			Cpu.Cycles += 20_000;
			Cpu.Tick();

			Assert.Multiple(() =>
			{
				Assert.That(Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero, "nothing survives");
				Assert.That(_usart.RxBusy, Is.False);
			});
			_usart.WriteByte(0x45, immediate: true);
			Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x45));
			Assert.That(Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero);
		}

		// uart3.c: 9600 8N1 polled; three bytes arrive while nobody reads, then UCSR0A and UDR0 are stored three times at 0x700
		const string Uart3Hex = @"
:100000000C9434000C943E000C943E000C943E0082
:100010000C943E000C943E000C943E000C943E0068
:100020000C943E000C943E000C943E000C943E0058
:100030000C943E000C943E000C943E000C943E0048
:100040000C943E000C943E000C943E000C943E0038
:100050000C943E000C943E000C943E000C943E0028
:100060000C943E000C943E0011241FBECFEFD8E04C
:10007000DEBFCDBF0E9440000C9478000C940000BD
:1000800087E690E09093C5008093C40080E1809360
:10009000C10086E08093C20085EA8EBB8AB58130BC
:1000A000E9F78091C0008093000787FF1BC0809113
:1000B000C600809301078091C0008093020787FFEC
:1000C00013C08091C600809303078091C000809385
:1000D000040787FF0BC08091C600809305078AE55F
:1000E0008BBDFFCF8EEEE5CF8EEEEDCF8EEEF5CF52
:0400F000F894FFCFB2
:00000001FF
";

		[Test(Description = "Firmware built with avr-gcc reads three bytes that arrived while it was not reading")]
		public void FirmwareReadsThreeUnreadBytes()
		{
			var runner = AvrBuilder.Create()
				.SetHex(Uart3Hex)
				.SetWorkUnitCycles(1000)
				.AddUsart(UsartPeripheral.Usart0Config, out var usart)
				.UseSwitchDecoder()
				.Build();
			void Run(int cycles)
			{
				var end = runner.Cpu.Cycles + (ulong)cycles;
				while (runner.Cpu.Cycles < end) runner.Execute();
			}

			Run(3000);
			foreach (var b in "ABC")
			{
				usart.WriteByte((byte)b);
				Run(20_000); // a frame at 9600 baud is 16,640 cycles
			}
			runner.Cpu.Mmio.Data[0x4a] = 1; // GPIOR1: go and read
			Run(3000);

			var d = runner.Cpu.Mmio.Data;
			Assert.Multiple(() =>
			{
				Assert.That(d[0x4b], Is.EqualTo(0x5a), "the firmware finished");
				Assert.That(new[] { d[0x701], d[0x703], d[0x705] }, Is.EqualTo(new byte[] { 0x41, 0x42, 0x43 }));
				Assert.That(new[] { d[0x700] & DOR, d[0x702] & DOR, d[0x704] & DOR }, Is.All.Zero, "no overrun");
			});
		}
	}

	[TestFixture]
	public class TransmitterEnable : AvrTestBase
	{
		const ulong Frame = 1664 * 10; // 8N1 at UBRR 103

		private UsartPeripheral _usart;
		private readonly List<(byte Value, ulong Cycle)> _sent = new();

		protected override void SetupPeripherals()
		{
			_usart = new UsartPeripheral(Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
			_usart.OnByteTransmit = b => _sent.Add((b, Cpu.Cycles - T0));
			_sent.Clear();
			Cpu.WriteData(UBRR0L, 103);
			Cpu.Cycles = T0;
		}

		// The tests start on the first tick of txclk after the UBRR0L write, where a byte written goes to the shift register
		// at once ("A clock is generated each time the counter reaches zero", Internal Clock Generation); cycles are
		// counted from there
		const ulong T0 = 1664;

		private void TickAt(ulong cycle)
		{
			Cpu.Cycles = T0 + cycle;
			Cpu.Tick();
		}

		[Test(Description = "A write to UDR with the transmitter disabled stays in the transmit buffer until TXEN is set")]
		public void WriteWithTheTransmitterDisabledWaitsInTheBuffer()
		{
			Cpu.WriteData(UDR0, 0x41);
			TickAt(3 * Frame);

			Assert.Multiple(() =>
			{
				Assert.That(_sent, Is.Empty, "nothing goes out with TXEN clear");
				Assert.That(Cpu.Mmio.Data[UCSR0A] & (UDRE | TXC), Is.Zero, "the byte occupies the buffer");
			});

			Cpu.WriteData(UCSR0B, TXEN);
			Assert.Multiple(() =>
			{
				Assert.That(_sent, Is.EqualTo(new[] { ((byte)0x41, 3 * Frame) }), "it moves to the shift register when the transmitter is enabled");
				Assert.That(Cpu.Mmio.Data[UCSR0A] & UDRE, Is.EqualTo(UDRE));
			});
		}

		[Test(Description = "TXEN cleared in the middle of a frame takes effect only after the frame and the buffered byte are sent")]
		public void DisablingMidFrameSendsOngoingAndPendingFrames()
		{
			Cpu.WriteData(UCSR0B, TXEN);
			Cpu.WriteData(UDR0, 0x41);
			Cpu.WriteData(UDR0, 0x42);
			TickAt(Frame / 2);
			Cpu.WriteData(UCSR0B, 0);

			TickAt(Frame);
			TickAt(2 * Frame);
			Assert.Multiple(() =>
			{
				Assert.That(_sent, Is.EqualTo(new[] { ((byte)0x41, 0UL), ((byte)0x42, Frame) }));
				Assert.That(Cpu.Mmio.Data[UCSR0A] & (TXC | UDRE), Is.EqualTo(TXC | UDRE));
			});

			Cpu.WriteData(UDR0, 0x43);
			TickAt(4 * Frame);
			Assert.That(_sent, Has.Count.EqualTo(2), "once the transmitter is idle the disable is in effect");
		}

		[Test(Description = "Turning TXEN off and on while the buffer is full does not empty the buffer: UDRE stays clear")]
		public void ReenablingWithTheBufferFullKeepsUdreClear()
		{
			Cpu.WriteData(UCSR0B, TXEN);
			Cpu.WriteData(UDR0, 0x41);
			Cpu.WriteData(UDR0, 0x42);
			Cpu.WriteData(UCSR0B, 0);
			Cpu.WriteData(UCSR0B, TXEN);

			Assert.That(Cpu.Mmio.Data[UCSR0A] & UDRE, Is.Zero, "the buffer still holds 0x42");
			Cpu.WriteData(UDR0, 0x43); // ignored: UDRE is clear
			TickAt(Frame);
			TickAt(2 * Frame);
			Assert.That(_sent.Select(s => s.Value), Is.EqualTo(new byte[] { 0x41, 0x42 }));
		}
	}

	[TestFixture]
	public class MultiProcessor : AvrTestBase
	{
		private UsartPeripheral _usart;

		protected override void SetupPeripherals()
		{
			_usart = new UsartPeripheral(Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
		}

		[Test(Description = "MPCM with 9 data bits: frames with the ninth bit clear are data and are ignored")]
		public void NineBitDataFramesAreIgnored()
		{
			Cpu.WriteData(UCSR0B, RXEN | UCSZ2);
			Cpu.WriteData(UCSR0A, MPCM);

			Assert.That(_usart.WriteByte(0x042, immediate: true), Is.True, "the receiver takes the frame");
			Assert.That(Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero, "a data frame is not put in the buffer");

			_usart.WriteByte(0x105, immediate: true);
			Assert.Multiple(() =>
			{
				Assert.That(Cpu.Mmio.Data[UCSR0A] & RXC, Is.EqualTo(RXC), "an address frame is");
				Assert.That(Cpu.Mmio.Data[UCSR0B] & RXB8, Is.EqualTo(RXB8));
				Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x05));
			});

			Cpu.WriteData(UCSR0A, 0); // addressed: receive data frames
			_usart.WriteByte(0x042, immediate: true);
			Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x42));
		}

		[Test(Description = "MPCM with 8 data bits: the first stop bit is the frame type, so a frame with a zero stop bit is data and is ignored")]
		public void EightBitFramesUseTheFirstStopBit()
		{
			Cpu.WriteData(UCSR0B, RXEN);
			Cpu.WriteData(UCSR0A, MPCM);

			_usart.WriteByte(0x42, immediate: true, frameError: true);
			Assert.That(Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero, "stop bit zero: a data frame");

			_usart.WriteByte(0x05, immediate: true);
			Assert.Multiple(() =>
			{
				Assert.That(Cpu.Mmio.Data[UCSR0A] & (RXC | FE), Is.EqualTo(RXC), "stop bit one: an address frame");
				Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x05));
			});
		}
	}

	[TestFixture]
	public class NinthBitOnTransmit : AvrTestBase
	{
		private UsartPeripheral _usart;
		private readonly List<ushort> _frames = new();
		private readonly List<byte> _bytes = new();

		protected override void SetupPeripherals()
		{
			_usart = new UsartPeripheral(Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
			_frames.Clear();
			_bytes.Clear();
			_usart.OnFrameTransmit = f => _frames.Add(f);
			_usart.OnByteTransmit = b => _bytes.Add(b);
			// On the first tick of txclk (UBRR = 0: every 16 cycles from reset), where a byte written goes to the shift
			// register at once ("A clock is generated each time the counter reaches zero", Internal Clock Generation)
			Cpu.Cycles = 16;
		}

		[Test(Description = "OnFrameTransmit carries TXB8 as it was when UDR was written, also for a byte that waits in the buffer")]
		public void FrameCarriesTxb8()
		{
			Cpu.WriteData(UCSR0B, TXEN | UCSZ2 | TXB8);
			Cpu.WriteData(UDR0, 0x41);
			Cpu.WriteData(UDR0, 0x42);
			Cpu.WriteData(UCSR0B, TXEN | UCSZ2); // TXB8 cleared while 0x42 waits
			Cpu.Cycles += (ulong)_usart.CyclesPerChar;
			Cpu.Tick();

			Assert.Multiple(() =>
			{
				Assert.That(_frames, Is.EqualTo(new ushort[] { 0x141, 0x142 }));
				Assert.That(_bytes, Is.EqualTo(new byte[] { 0x41, 0x42 }), "OnByteTransmit still gets the low byte");
			});
		}

		[Test(Description = "OnFrameTransmit carries only the data bits of the frame format")]
		public void FrameHasTheFrameFormatBits()
		{
			Cpu.WriteData(UCSR0C, 0); // 5 data bits
			Cpu.WriteData(UCSR0B, TXEN | TXB8);
			Cpu.WriteData(UDR0, 0xff);

			Assert.That(_frames, Is.EqualTo(new ushort[] { 0x1f }));
		}
	}

	[TestFixture]
	public class MasterSpi : AvrTestBase
	{
		private UsartPeripheral _usart;
		private readonly List<byte> _toSlave = new();

		protected override void SetupPeripherals()
		{
			_usart = new UsartPeripheral(Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
			_toSlave.Clear();
			Cpu.WriteData(UCSR0C, UMSEL_SPI);
			Cpu.WriteData(UCSR0B, RXEN | TXEN);
			Cpu.WriteData(UBRR0L, 3); // 16 MHz / (2 x 4) = 2 MHz, 8 bits in 64 cycles
			Cpu.Cycles = T0;
		}

		// The tests start on the first tick of txclk after the UBRR0L write, where a byte written goes to the shift register
		// at once ("A clock is generated each time the counter reaches zero", Internal Clock Generation); cycles are
		// counted from there
		const ulong T0 = 8;

		private void TickAt(ulong cycle)
		{
			Cpu.Cycles = T0 + cycle;
			Cpu.Tick();
		}

		[Test(Description = "Master SPI mode: 8 bits at fosc / (2 (UBRR + 1)), no start, parity or stop bits")]
		public void Timing()
		{
			Cpu.WriteData(UCSR0C, UMSEL_SPI | 0x30 | 0x08); // UPM and USBS are ignored in this mode
			Assert.Multiple(() =>
			{
				Assert.That(_usart.MasterSpiMode, Is.True);
				Assert.That(_usart.BitsPerChar, Is.EqualTo(8));
				Assert.That(_usart.CyclesPerChar, Is.EqualTo(64));
				Assert.That(_usart.BaudRate, Is.EqualTo(2_000_000));
			});
		}

		[Test(Description = "Every byte sent receives one byte from the slave, with RXC when the transfer ends")]
		public void EachByteSentReceivesOne()
		{
			_usart.OnSpiTransfer = b => { _toSlave.Add(b); return (byte)~b; };
			Cpu.WriteData(UDR0, 0x5a);

			TickAt(63);
			Assert.That(Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero, "not before the eighth bit");
			TickAt(64);
			Assert.Multiple(() =>
			{
				Assert.That(_toSlave, Is.EqualTo(new byte[] { 0x5a }));
				Assert.That(Cpu.Mmio.Data[UCSR0A] & (RXC | TXC), Is.EqualTo(RXC | TXC));
				Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0xa5));
			});
		}

		[Test(Description = "With no slave the line reads high")]
		public void NoSlaveReadsHigh()
		{
			Cpu.WriteData(UDR0, 0x12);
			TickAt(64);
			Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0xff));
		}

		[Test(Description = "Four transfers unread: the third byte is lost, as in normal mode, and the error flags read zero")]
		public void OverflowLosesTheThirdByteWithoutDor()
		{
			_usart.OnSpiTransfer = b => b;
			for (var i = 0; i < 4; i++)
			{
				Cpu.WriteData(UDR0, (byte)(i + 1));
				TickAt((ulong)(i + 1) * 64);
			}

			var read = new List<byte>();
			var flags = 0;
			while ((Cpu.Mmio.Data[UCSR0A] & RXC) != 0)
			{
				flags |= Cpu.Mmio.Data[UCSR0A] & (FE | DOR | UPE);
				read.Add(Cpu.ReadData(UDR0));
			}
			Assert.Multiple(() =>
			{
				Assert.That(read, Is.EqualTo(new byte[] { 1, 2, 4 }));
				Assert.That(flags, Is.Zero);
			});
		}

		[Test(Description = "UDORD, UCPHA and UCPOL select the data order and the SPI mode")]
		public void DataOrderAndMode()
		{
			Assert.Multiple(() =>
			{
				Assert.That(_usart.SpiDataOrder, Is.EqualTo(SpiDataOrder.MsbFirst));
				Assert.That(_usart.SpiMode, Is.EqualTo(0));
			});
			Cpu.WriteData(UCSR0C, UMSEL_SPI | UDORD | UCPHA | UCPOL);
			Assert.Multiple(() =>
			{
				Assert.That(_usart.SpiDataOrder, Is.EqualTo(SpiDataOrder.LsbFirst));
				Assert.That(_usart.SpiMode, Is.EqualTo(3));
				Assert.That(_usart.BitsPerChar, Is.EqualTo(8), "UDORD and UCPHA are not a character size here");
			});
			Cpu.WriteData(UCSR0C, UMSEL_SPI | UCPHA);
			Assert.That(_usart.SpiMode, Is.EqualTo(1));
		}

		[Test(Description = "A host cannot clock a frame into the receiver in master SPI mode")]
		public void WriteByteIsRefused()
		{
			Assert.That(_usart.WriteByte(0x41, immediate: true), Is.False);
		}
	}
}
