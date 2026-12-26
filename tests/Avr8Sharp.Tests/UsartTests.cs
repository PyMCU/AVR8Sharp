using System.Text;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

[TestFixture]
public class Usart : AvrTestBase
{
	const int FREQ_16MHZ = 16_000_000;
	const int FREQ_11_0529MHZ = 11059200;

	// USART0 Registers
	const int UCSR0A = 0xc0;
	const int UCSR0B = 0xc1;
	const int UCSR0C = 0xc2;
	const int UBRR0L = 0xc4;
	const int UBRR0H = 0xc5;
	const int UDR0 = 0xc6;

	// Register bit names
	const int U2X0 = 2;
	const int TXEN = 8;
	const int RXEN = 16;
	const int UDRIE = 0x20;
	const int TXCIE = 0x40;
	const int RXC = 0x80;
	const int TXC = 0x40;
	const int UDRE = 0x20;
	const int USBS = 0x08;
	const int UPM0 = 0x10;
	const int UPM1 = 0x20;
	const int FE = 0x10;     // Frame Error (UCSRA)
	const int DOR = 0x08;    // Data OverRun (UCSRA)
	const int UPE = 0x04;    // Parity Error (UCSRA)
	const int UMSEL0 = 0x40; // USART Mode Select 0 (UCSRC) — synchronous when set, async clear
	const int UCSZ_8BIT = 0x06; // UCSZ1|UCSZ0 = 8-bit frame (UCSRC default)

	// Interrupt address
	const int PC_INT_UDRE = 0x26;
	const int PC_INT_TXC = 0x28;
	const int UCSZ0 = 2;
	const int UCSZ1 = 4;
	const int UCSZ2 = 4;

	private UsartPeripheral _usart;

	protected override void SetupPeripherals()
	{
		_usart = new UsartPeripheral(Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
	}

	[Test(Description = "Should correctly calculate the baudRate from UBRR")]
	public void BaudRateCalculation()
	{
		_usart = new UsartPeripheral(Cpu,  UsartPeripheral.Usart0Config, FREQ_11_0529MHZ);

		Cpu.WriteData (UBRR0H, 0);
		Cpu.WriteData (UBRR0L, 5);
		
		Assert.That (_usart.BaudRate, Is.EqualTo(115_200));
	}
	
	[Test(Description = "BaudRate follows FrequencyHz, which a board updates when CLKPR divides the clock")]
	public void BaudRateFollowsFrequency()
	{
		Cpu.WriteData (UBRR0L, 103);
		Assert.That (_usart.BaudRate, Is.EqualTo(9_615));

		_usart.FrequencyHz = 8_000_000;

		Assert.That (_usart.BaudRate, Is.EqualTo(4_807));
	}

	[Test(Description = "Should correctly calculate the baudRate from UBRR in double-speed mode")]
	public void BaudRateCalculationDoubleSpeed()
	{
		Cpu.WriteData (UBRR0H, 3);
		Cpu.WriteData (UBRR0L, 64);
		Cpu.WriteData (UCSR0A, U2X0);
		
		Assert.That (_usart.BaudRate, Is.EqualTo(2_400));
	}

	[Test(Description = "Synchronous master mode (UMSEL=01): baud = f/(2*(UBRR+1)), U2X ignored")]
	public void BaudRateCalculationSynchronous()
	{
		Cpu.WriteData (UCSR0C, UMSEL0 | UCSZ_8BIT); // synchronous master, 8-bit
		Cpu.WriteData (UBRR0H, 0);
		Cpu.WriteData (UBRR0L, 3);                  // 16MHz / (2*(3+1)) = 2,000,000

		Assert.Multiple(() =>
		{
			Assert.That (_usart.SyncMode, Is.True);
			Assert.That (_usart.Multiplier, Is.EqualTo(2));
			Assert.That (_usart.BaudRate, Is.EqualTo(2_000_000));
		});
	}

	[Test(Description = "Should call onConfigurationChange when the baudRate changes")]
	public void ConfigurationChange()
	{
		var configChangeCount = 0;
		
		_usart.OnConfigurationChange += () => configChangeCount++;
		
		Cpu.WriteData (UBRR0H, 0);
		Assert.That (configChangeCount, Is.EqualTo(1));
		
		Cpu.WriteData (UBRR0L, 5);
		Assert.That (configChangeCount, Is.EqualTo(2));
		
		Cpu.WriteData (UCSR0A, U2X0);
		Assert.That (configChangeCount, Is.EqualTo(3));
	}
	
	[Test(Description = "Should invoke onByteTransmit when UDR0 is written to")]
	public void TransmitByte()
	{
		var byteTransmitCount = 0;
		
		_usart.OnByteTransmit += (b) => byteTransmitCount = b;
		
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UDR0, 0x61);
		// "A clock is generated each time the counter reaches zero" (Internal Clock Generation): the byte moves to the shift
	// register on the first tick of txclk, 16 x (UBRR + 1) cycles after the count started at reset
		Assert.That (byteTransmitCount, Is.Zero);
		Cpu.Cycles += 16;
		Cpu.Tick ();

		Assert.That (byteTransmitCount, Is.EqualTo(0x61));
	}

	[TestFixture]
	public class BitsPerChar : AvrTestBase
	{
		private UsartPeripheral _usart;

		protected override void SetupPeripherals()
		{
			_usart = new UsartPeripheral(Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
		}

		[Test(Description = "Should return 5-bits per byte when UCSZ = 0")]
		public void FiveBitsPerChar()
		{
			Cpu.WriteData (UCSR0C, 0);
			
			Assert.That (_usart.BitsPerChar, Is.EqualTo(5));
		}
		
		[Test(Description = "Should return 6-bits per byte when UCSZ = 1")]
		public void SixBitsPerChar()
		{
			Cpu.WriteData (UCSR0C, UCSZ0);
			
			Assert.That (_usart.BitsPerChar, Is.EqualTo(6));
		}
		
		[Test(Description = "Should return 7-bits per byte when UCSZ = 2")]
		public void SevenBitsPerChar()
		{
			Cpu.WriteData (UCSR0C, UCSZ1);
			
			Assert.That (_usart.BitsPerChar, Is.EqualTo(7));
		}
		
		[Test(Description = "Should return 8-bits per byte when UCSZ = 3")]
		public void EightBitsPerChar()
		{
			Cpu.WriteData (UCSR0C, UCSZ0 | UCSZ1);
			
			Assert.That (_usart.BitsPerChar, Is.EqualTo(8));
		}
		
		[Test(Description = "Should return 9-bits per byte when UCSZ = 7")]
		public void NineBitsPerChar()
		{
			Cpu.WriteData (UCSR0C, UCSZ0 | UCSZ1);
			Cpu.WriteData (UCSR0B, UCSZ2);
			
			Assert.That (_usart.BitsPerChar, Is.EqualTo(9));
		}
		
		[Test(Description = "Should call onConfigurationChange when bitsPerChar change")]
		public void ConfigurationChange()
		{
			var configChangeCount = 0;
			
			_usart.OnConfigurationChange += () => configChangeCount++;
			
			Cpu.WriteData (UCSR0C, UCSZ0 | UCSZ1);
			Assert.That (configChangeCount, Is.EqualTo(1));
			
			Cpu.WriteData (UCSR0B, UCSZ2);
			Assert.That (configChangeCount, Is.EqualTo(2));
			
			Cpu.WriteData (UCSR0B, UCSZ2);
			Assert.That (configChangeCount, Is.EqualTo(2));
		}
	}

	[TestFixture]
	public class StopBits : AvrTestBase
	{
		private UsartPeripheral _usart;

		protected override void SetupPeripherals()
		{
			_usart = new UsartPeripheral(Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
		}

		[Test(Description = "Should return 1 when USBS = 0")]
		public void OneStopBit()
		{
			Assert.That (_usart.StopBits, Is.EqualTo(1));
		}
		
		[Test(Description = "Should return 2 when USBS = 1")]
		public void TwoStopBits()
		{
			Cpu.WriteData (UCSR0C, USBS);
			
			Assert.That (_usart.StopBits, Is.EqualTo(2));
		}
	}

	[TestFixture]
	public class Parity : AvrTestBase
	{
		private UsartPeripheral _usart;

		protected override void SetupPeripherals()
		{
			_usart = new UsartPeripheral(Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
		}

		[Test(Description = "Should return false when UPM1 = 0")]
		public void ParityDisabled()
		{
			Assert.That (_usart.ParityEnabled, Is.False);
		}
		
		[Test(Description = "Should return true when UPM1 = 1")]
		public void ParityEnabled()
		{
			Cpu.WriteData (UCSR0C, UPM1);
			
			Assert.That (_usart.ParityEnabled, Is.True);
		}
		
		[Test(Description = "Should return false when UPM0 = 0")]
		public void ParityEven()
		{
			Assert.That (_usart.ParityOdd, Is.False);
		}
		
		[Test(Description = "Should return true when UPM0 = 1")]
		public void ParityOdd()
		{
			Cpu.WriteData (UCSR0C, UPM0);
			
			Assert.That (_usart.ParityOdd, Is.True);
		}
	}

	[TestFixture]
	public class TxEnableRxEnable : AvrTestBase
	{
		private UsartPeripheral _usart;

		protected override void SetupPeripherals()
		{
			_usart = new UsartPeripheral(Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
		}

		[Test(Description = "TxEnable should equal true when the transitter is enabled")]
		public void TxEnable()
		{
			Assert.That (_usart.TxEnable, Is.False);
			
			Cpu.WriteData (UCSR0B, TXEN);
			
			Assert.That (_usart.TxEnable, Is.True);
		}
		
		[Test(Description = "RxEnable should equal true when the transitter is enabled")]
		public void RxEnable()
		{
			Assert.That (_usart.RxEnable, Is.False);
			
			Cpu.WriteData (UCSR0B, RXEN);
			
			Assert.That (_usart.RxEnable, Is.True);
		}
	}
	
	[TestFixture]
	public class Tick : AvrTestBase
	{
		private UsartPeripheral _usart;

		protected override void SetupPeripherals()
		{
			_usart = new UsartPeripheral(Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
		}

		[Test(Description = "Should trigger data register empty interrupt if UDRE is set")]
		public void DataRegisterEmptyInterrupt()
		{
			Cpu.WriteData (UCSR0B, UDRIE | TXEN);
			Cpu.Mmio.Data[SREG] = 0x80; // SREG: I-------
			Cpu.Tick();
            Assert.Multiple(() =>
            {
                Assert.That(Cpu.Pc, Is.EqualTo(PC_INT_UDRE));
                Assert.That(Cpu.Cycles, Is.EqualTo(4)); // 4 cycles from DoInterrupt (interrupt response, excludes the interrupted instruction)
                Assert.That((Cpu.Mmio.Data[UCSR0A] & UDRE), Is.EqualTo(UDRE)); // taking the vector does not clear it (19.6.3)
            });
        }

		[Test(Description = "UDRE stays set when its interrupt is taken, so a driver that turns UDRIE off with nothing to send gets the interrupt again when it turns it back on (datasheet 19.6.3)")]
		public void DataRegisterEmptyIsALevel()
		{
			Cpu.WriteData(UCSR0B, UDRIE | TXEN);
			Cpu.Mmio.Data[SREG] = 0x80;
			Cpu.Tick();
			Assert.Multiple(() =>
			{
				Assert.That(Cpu.Pc, Is.EqualTo(PC_INT_UDRE), "the vector is taken");
				Assert.That(Cpu.Mmio.Data[UCSR0A] & UDRE, Is.EqualTo(UDRE), "UDRE after the vector is taken");
			});

			// The handler returns without writing UDR: the interrupt is requested again at once
			Cpu.Pc = 0;
			Cpu.Mmio.Data[SREG] = 0x80;
			Cpu.Tick();
			Assert.That(Cpu.Pc, Is.EqualTo(PC_INT_UDRE), "requested for as long as UDRE is set");

			// Nothing to send: the handler turns the interrupt off
			Cpu.WriteData(UCSR0B, TXEN);
			Cpu.Pc = 0;
			Cpu.Mmio.Data[SREG] = 0x80;
			Cpu.Tick();
			Assert.Multiple(() =>
			{
				Assert.That(Cpu.Pc, Is.EqualTo(0), "not requested while UDRIE is off");
				Assert.That(Cpu.Mmio.Data[UCSR0A] & UDRE, Is.EqualTo(UDRE), "UDRE while UDRIE is off");
			});

			// Later the driver has a byte and turns the interrupt back on
			Cpu.WriteData(UCSR0B, UDRIE | TXEN);
			Cpu.Tick();
			Assert.That(Cpu.Pc, Is.EqualTo(PC_INT_UDRE), "requested again when UDRIE comes back");

			// Writing UDR is what clears it: the first byte goes straight to the idle shift register, the second fills the buffer
			Cpu.WriteData(UDR0, 0x41);
			Cpu.WriteData(UDR0, 0x42);
			Cpu.Pc = 0;
			Cpu.Mmio.Data[SREG] = 0x80;
			Cpu.Tick();
			Assert.Multiple(() =>
			{
				Assert.That(Cpu.Pc, Is.EqualTo(0), "not requested while the byte is on its way");
				Assert.That(Cpu.Mmio.Data[UCSR0A] & UDRE, Is.Zero, "UDRE after a write to UDR");
			});
		}

		[Test (Description = "Should trigger data TX Complete interrupt if TXCIE is set")]
		public void TxCompleteInterrupt ()
		{
			Cpu.WriteData (UCSR0B, TXCIE | TXEN);
			Cpu.WriteData (UDR0, 0x61);
			Cpu.Mmio.Data[SREG] = 0x80; // SREG: I-------
			// "A clock is generated each time the counter reaches zero" (Internal Clock Generation): the byte moves to the shift
		// register on the first tick of txclk, 16 x (UBRR + 1) cycles after the count started at reset
			Cpu.Cycles = 999_999;
			Cpu.Tick();
			Cpu.Cycles = 1_000_000;
			Cpu.Tick();
            Assert.Multiple(() =>
            {
                Assert.That(Cpu.Pc, Is.EqualTo(PC_INT_TXC));
                Assert.That(Cpu.Cycles, Is.EqualTo(1_000_000 + 4)); // 4 cycles from DoInterrupt
                Assert.That((Cpu.Mmio.Data[UCSR0A] & TXC), Is.EqualTo(0));
            });
        }

		[Test (Description = "Should not trigger data TX Complete interrupt if UDR was not written to")]
		public void TxCompleteInterruptNotTriggered ()
		{
			Cpu.WriteData (UCSR0B, TXCIE | TXEN);
			Cpu.Mmio.Data[SREG] = 0x80; // SREG: I-------
			Cpu.Tick();
			Assert.Multiple(() =>
			{
				Assert.That(Cpu.Pc, Is.EqualTo(0));
				Assert.That(Cpu.Cycles, Is.EqualTo(0));
			});
		}
		
		[Test(Description = "Should not trigger any interrupt if interrupts are disabled")]
		public void InterruptsDisabled()
		{
			Cpu.WriteData (UCSR0B, UDRIE | TXEN);
			Cpu.WriteData (UDR0, 0x61);
			Cpu.Mmio.Data[SREG] = 0; // SREG: 0 (disable interrupts)
			// "A clock is generated each time the counter reaches zero" (Internal Clock Generation): the byte moves to the shift
		// register on the first tick of txclk, 16 x (UBRR + 1) cycles after the count started at reset
			Cpu.Cycles = 999_999;
			Cpu.Tick();
			Cpu.Cycles = 1_000_000;
			Cpu.Tick();
			Assert.Multiple(() =>
			{
				Assert.That(Cpu.Pc, Is.EqualTo(0));
				Assert.That(Cpu.Cycles, Is.EqualTo(1_000_000));
				Assert.That(Cpu.Mmio.Data[UCSR0A], Is.EqualTo(TXC | UDRE));
			});
		}
	}

	// Datasheet 19.6.1 / 19.6.3 / 19.10.1: a transmit buffer in front of the shift register
	[TestFixture]
	public class TransmitBuffer : AvrTestBase
	{
		const ulong Frame = 1664 * 10; // 8N1 at UBRR 103: 10 symbols of 16 x 104 cycles

		private UsartPeripheral _usart;
		private readonly List<(byte Value, ulong Cycle)> _sent = new();

		protected override void SetupPeripherals()
		{
			_usart = new UsartPeripheral(Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
			_usart.OnByteTransmit = b => _sent.Add((b, Cpu.Cycles - T0));
			_sent.Clear();
			Cpu.WriteData(UBRR0L, 103);
			Cpu.WriteData(UCSR0B, TXEN);
			Cpu.Cycles = T0;
		}

		// The tests start on the first tick of txclk after the UBRR0L write, where a byte written goes to the shift register
		// at once ("The Transmitter divides the baud rate generator clock output by 2, 8 or 16", Internal Clock Generation);
		// cycles are counted from there
		const ulong T0 = 1664;

		private void TickAt(ulong cycle)
		{
			Cpu.Cycles = T0 + cycle;
			Cpu.Tick();
		}

		[Test(Description = "The second byte waits in the transmit buffer and goes out the moment the first frame ends")]
		public void TwoBytesBackToBack()
		{
			Cpu.WriteData(UDR0, 0x41);
			Assert.Multiple(() =>
			{
				Assert.That(_sent, Is.EqualTo(new[] { ((byte)0x41, 0UL) }), "the first byte starts at the write");
				Assert.That(Cpu.Mmio.Data[UCSR0A] & UDRE, Is.EqualTo(UDRE), "the buffer is empty again: it went to the shift register");
			});

			Cpu.WriteData(UDR0, 0x42);
			Assert.Multiple(() =>
			{
				Assert.That(_sent, Has.Count.EqualTo(1), "the second byte waits for the shift register");
				Assert.That(Cpu.Mmio.Data[UCSR0A] & UDRE, Is.Zero, "the buffer holds the second byte");
			});

			TickAt(Frame - 1);
			Assert.That(_sent, Has.Count.EqualTo(1), "not before the first frame ends");

			TickAt(Frame);
			Assert.Multiple(() =>
			{
				Assert.That(_sent, Is.EqualTo(new[] { ((byte)0x41, 0UL), ((byte)0x42, Frame) }), "the second byte starts as the first frame ends");
				Assert.That(Cpu.Mmio.Data[UCSR0A] & UDRE, Is.EqualTo(UDRE), "the buffer is empty again");
				Assert.That(Cpu.Mmio.Data[UCSR0A] & TXC, Is.Zero, "a frame is still on the wire");
			});

			TickAt(2 * Frame - 1);
			Assert.That(Cpu.Mmio.Data[UCSR0A] & TXC, Is.Zero, "TXC before the second frame ends");
			TickAt(2 * Frame);
			Assert.That(Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo(TXC), "TXC when the second frame ends with nothing in the buffer");
		}

		[Test(Description = "A write to UDR while UDRE is clear is ignored by the transmitter (19.10.1)")]
		public void WriteWithTheBufferFullIsIgnored()
		{
			Cpu.WriteData(UDR0, 0x41);
			Cpu.WriteData(UDR0, 0x42);
			Cpu.WriteData(UDR0, 0x43);

			for (var cycle = Frame; cycle <= 4 * Frame; cycle += Frame) TickAt(cycle);

			Assert.That(_sent, Is.EqualTo(new[] { ((byte)0x41, 0UL), ((byte)0x42, Frame) }));
		}

		[Test(Description = "With UDRIE on, the interrupt is requested right after the first write: the buffer is empty again")]
		public void DataRegisterEmptyInterruptAfterTheFirstWrite()
		{
			Cpu.WriteData(UCSR0B, TXEN | UDRIE);
			Cpu.WriteData(UDR0, 0x41);
			Cpu.Mmio.Data[SREG] = 0x80;
			Cpu.Tick();

			Assert.That(Cpu.Pc, Is.EqualTo(PC_INT_UDRE));
		}

		[Test(Description = "A frame end processed late still starts the next frame when the previous one ended")]
		public void LateFrameEndKeepsFramesOneFrameApart()
		{
			Cpu.WriteData(UDR0, 0x41);
			Cpu.WriteData(UDR0, 0x42);

			TickAt(Frame + 5);
			Cpu.WriteData(UDR0, 0x43);

			TickAt(2 * Frame - 1);
			Assert.That(_sent, Has.Count.EqualTo(2), "the second frame has not ended yet");
			TickAt(2 * Frame);
			Assert.That(_sent[2], Is.EqualTo(((byte)0x43, 2 * Frame)), "the third byte starts exactly two frame times after the first");

			TickAt(3 * Frame - 1);
			Assert.That(Cpu.Mmio.Data[UCSR0A] & TXC, Is.Zero, "TXC before the third frame ends");
			TickAt(3 * Frame);
			Assert.That(Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo(TXC), "TXC when the third frame ends");
		}

		[Test(Description = "A CPU reset in the middle of a frame drops the frame and the buffered byte")]
		public void CpuResetMidFrame()
		{
			Cpu.WriteData(UDR0, 0x41);
			Cpu.WriteData(UDR0, 0x42);
			TickAt(Frame / 2);

			Cpu.Reset();
			Cpu.WriteData(UBRR0L, 103);
			Cpu.WriteData(UCSR0B, TXEN);
			Cpu.WriteData(UDR0, 0x43);
			Assert.That(Cpu.Mmio.Data[UCSR0A] & UDRE, Is.Zero, "the new byte waits for the first tick of txclk after the UBRR0L write");

			TickAt(Frame / 2 + 1664);
			TickAt(Frame / 2 + 1664 + Frame);
			Assert.Multiple(() =>
			{
				Assert.That(_sent, Is.EqualTo(new[] { ((byte)0x41, 0UL), ((byte)0x43, Frame / 2 + 1664) }), "the buffered byte is gone");
				Assert.That(Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo(TXC), "the frame started after the reset ends on time");
			});
		}

		[Test(Description = "The peripheral's own reset in the middle of a frame drops the frame and the buffered byte")]
		public void PeripheralResetMidFrame()
		{
			Cpu.WriteData(UDR0, 0x41);
			Cpu.WriteData(UDR0, 0x42);
			TickAt(Frame / 2);

			_usart.Reset();
			TickAt(3 * Frame);

			Assert.Multiple(() =>
			{
				Assert.That(_sent, Is.EqualTo(new[] { ((byte)0x41, 0UL) }), "the buffered byte is gone");
				Assert.That(Cpu.Mmio.Data[UCSR0A], Is.EqualTo(UDRE), "no frame end arrives after the reset");
			});
		}

		[TestCase(0, 0, 0, 7, Description = "5 data bits, 1 stop bit")]
		[TestCase(UCSZ0, 0, 0, 8, Description = "6 data bits, 1 stop bit")]
		[TestCase(UCSZ1, 0, 0, 9, Description = "7 data bits, 1 stop bit")]
		[TestCase(UCSZ0 | UCSZ1, 0, 0, 10, Description = "8 data bits, 1 stop bit")]
		[TestCase(UCSZ0 | UCSZ1, UCSZ2, 0, 11, Description = "9 data bits, 1 stop bit")]
		[TestCase(0, 0, USBS, 8, Description = "5 data bits, 2 stop bits")]
		[TestCase(UCSZ0 | UCSZ1, 0, USBS, 11, Description = "8 data bits, 2 stop bits")]
		public void FrameTimeForEveryFormat(int ucsrc, int ucsrb, int usbs, int symbols)
		{
			var frame = 1664UL * (ulong)symbols;
			Cpu.WriteData(UCSR0C, (byte)(ucsrc | usbs));
			Cpu.WriteData(UCSR0B, (byte)(TXEN | ucsrb));

			Cpu.WriteData(UDR0, 0x41);
			Cpu.WriteData(UDR0, 0x42);
			TickAt(frame - 1);
			Assert.That(_sent, Has.Count.EqualTo(1), "the second byte before one frame time");
			TickAt(frame);
			Assert.That(_sent, Has.Count.EqualTo(2), "the second byte at one frame time");
			Assert.That(_sent[1].Cycle, Is.EqualTo(frame));
			TickAt(2 * frame - 1);
			Assert.That(Cpu.Mmio.Data[UCSR0A] & TXC, Is.Zero, "TXC before two frame times");
			TickAt(2 * frame);
			Assert.That(Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo(TXC), "TXC at two frame times");
		}
	}

	[TestFixture]
	public class OnLineTransmit : AvrTestBase
	{
		private UsartPeripheral _usart;

		protected override void SetupPeripherals()
		{
			_usart = new UsartPeripheral(Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
		}

		// Writes each byte with the transmit buffer empty, as firmware polling UDRE does (19.6.1)
		private void Send(params byte[] bytes)
		{
			foreach (var b in bytes)
			{
				Cpu.WriteData(UDR0, b);
				Cpu.Cycles += (ulong)_usart.CyclesPerChar;
				Cpu.Tick();
			}
		}

		[Test(Description = "Should call onLineTransmit with the current line buffer after every newline")]
		public void LineTransmit()
		{
			var builder = new StringBuilder();
			
			_usart.OnLineTransmit += (line) => builder.Append(line);
			
			Cpu.WriteData (UCSR0B, TXEN);
			Send (0x48, 0x65, 0x6c, 0x6c, 0x6f, 0xa); // "Hello\n"
			
			Assert.That (builder.ToString(), Is.EqualTo("Hello"));
		}
		
		[Test(Description = "Should not call onLineTransmit if no newline was received")]
		public void LineTransmitNoNewline()
		{
			var builder = new StringBuilder();
			
			_usart.OnLineTransmit += (line) => builder.Append(line);
			
			Cpu.WriteData (UCSR0B, TXEN);
			Cpu.WriteData (UDR0, 0x48); // 'H'
			Cpu.WriteData (UDR0, 0x69); // 'i'
			
			Assert.That (builder.ToString(), Is.EqualTo(""));
		}
		
		[Test(Description = "Should clear the line buffer after each call to onLineTransmit")]
		public void LineBufferClear()
		{
			string lineToTransmit = "";
			
			_usart.OnLineTransmit += (line) => lineToTransmit = line;
			
			Cpu.WriteData (UCSR0B, TXEN);
			Send (0x48, 0x69, 0xa); // "Hi\n"
			Send (0x74, 0x68, 0x65, 0x72, 0x65, 0xa); // "there\n"
			
			Assert.That (lineToTransmit, Is.EqualTo("there"));
		}
	}

	[TestFixture]
	public class WriteByte : AvrTestBase
	{
		[Test(Description = "Should return false if called when RX is busy")]
		public void RxBusy()
		{
			var usart = new UsartPeripheral(Cpu,  UsartPeripheral.Usart0Config, FREQ_16MHZ);
			
			Cpu.WriteData (UCSR0B, RXEN);
			Cpu.WriteData (UBRR0L, 103); // baud: 9600
			
			Assert.That (usart.WriteByte(10), Is.True);
			Assert.That (usart.WriteByte(10), Is.False);
			
			Cpu.Tick();
			
			Assert.That (usart.WriteByte(10), Is.False);
		}
	}

	[TestFixture]
	public class ReceiveErrors : AvrTestBase
	{
		private UsartPeripheral _usart;

		protected override void SetupPeripherals()
		{
			_usart = new UsartPeripheral(Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
		}

		[Test(Description = "Frame Error (FE) is set for a malformed frame and cleared after UDR is read")]
		public void FrameError()
		{
			Cpu.WriteData (UCSR0B, RXEN);
			_usart.WriteByte(0x42, immediate: true, frameError: true);

			Assert.Multiple(() =>
			{
				Assert.That (Cpu.Mmio.Data[UCSR0A] & FE, Is.EqualTo(FE), "FE must be set");
				Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.EqualTo(RXC), "RXC must be set");
			});

			Cpu.ReadData (UDR0);
			Assert.That (Cpu.Mmio.Data[UCSR0A] & FE, Is.EqualTo(0), "FE must clear after reading UDR");
		}

		[Test(Description = "Parity Error (UPE) is set for a frame with bad parity, with parity checking enabled (UPMn1 = 1)")]
		public void ParityError()
		{
			Cpu.WriteData (UCSR0C, UPM1 | UCSZ0 | UCSZ1);
			Cpu.WriteData (UCSR0B, RXEN);
			_usart.WriteByte(0x42, immediate: true, parityError: true);

			Assert.That (Cpu.Mmio.Data[UCSR0A] & UPE, Is.EqualTo(UPE), "UPE must be set");
		}

		[Test(Description = "Data OverRun (DOR): with two frames in the buffer and one in the shift register, a new frame overwrites the shift register and DOR comes with the next frame read (datasheet, Receiver Error Flags)")]
		public void DataOverRun()
		{
			Cpu.WriteData (UCSR0B, RXEN);
			_usart.WriteByte(0x11, immediate: true);
			_usart.WriteByte(0x22, immediate: true);
			_usart.WriteByte(0x33, immediate: true); // waits in the shift register

			var fourth = _usart.WriteByte(0x44, immediate: true); // overrun: 0x33 is lost

			Assert.Multiple(() =>
			{
				Assert.That (fourth, Is.True, "the receiver takes the frame");
				Assert.That (Cpu.Mmio.Data[UCSR0A] & DOR, Is.EqualTo(0), "the head frame came before the overrun");
			});

			Assert.That (Cpu.ReadData (UDR0), Is.EqualTo(0x11));
			Assert.That (Cpu.ReadData (UDR0), Is.EqualTo(0x22));
			Assert.That (Cpu.Mmio.Data[UCSR0A] & DOR, Is.EqualTo(DOR), "DOR comes with the frame after the gap");
			Assert.That (Cpu.ReadData (UDR0), Is.EqualTo(0x44));
			Assert.That (Cpu.Mmio.Data[UCSR0A] & DOR, Is.EqualTo(0), "DOR clears after reading UDR");
		}
	}

	[TestFixture]
	public class Integration : AvrTestBase
	{
		private UsartPeripheral _usart;

		protected override void SetupPeripherals()
		{
			_usart = new UsartPeripheral(Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
		}

		// The frame starts on the first tick of txclk, 1664 cycles after the UBRR0L write ("A clock is generated each time the
		// counter reaches zero", Internal Clock Generation), and lasts 16,640 cycles
		[Test(Description = "Should set the TXC bit one frame (~1.04 ms) after the first tick of txclk when baud rate set to 9600")]
		public void TxComplete()
		{
			Cpu.WriteData (UCSR0B, TXEN);
			Cpu.WriteData (UBRR0L, 103); // baud: 9600
			Cpu.WriteData (UDR0, 0x48); // 'H'
			Cpu.Cycles += 18_303;
			Cpu.Tick();
			Assert.That ((Cpu.Mmio.Data[UCSR0A] & TXC), Is.EqualTo(0));
			Cpu.Cycles += 1;
			Cpu.Tick();
			Assert.That ((Cpu.Mmio.Data[UCSR0A] & TXC), Is.EqualTo(TXC));
		}
		
		// "When the first stop bit is received ... the contents of the Shift Register will be moved into the receive buffer"
		// (Receiving Frames with 5 to 8 Data Bits): at its third sample, (9 x 16 + 9) x 104 = 15,912 cycles
		[Test(Description = "Should be ready to receive the next byte after ~0.99 ms when baudrate set to 9600: the first stop bit sampled")]
		public void ReadyToReceive()
		{
			var rxCompleteCallback = 0;
			_usart.OnRxComplete += () => rxCompleteCallback++;
			
			Cpu.WriteData (UCSR0B, RXEN);
			Cpu.WriteData (UBRR0L, 103); // baud: 9600
			Assert.That (_usart.WriteByte(0x42), Is.True);
			Cpu.Cycles += 15_911;
			Cpu.Tick();
            Assert.Multiple(() =>
            {
                Assert.That((Cpu.Mmio.Data[UCSR0A] & RXC), Is.EqualTo(0)); // byte not received yet
                Assert.That(_usart.RxBusy, Is.True);
                Assert.That(rxCompleteCallback, Is.EqualTo(0));
            });
            Cpu.Cycles += 1;
			Cpu.Tick();
            Assert.Multiple(() =>
            {
                Assert.That((Cpu.Mmio.Data[UCSR0A] & RXC), Is.EqualTo(RXC));
                Assert.That(_usart.RxBusy, Is.False);
                Assert.That(rxCompleteCallback, Is.EqualTo(1));
                Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x42));
                Assert.That (Cpu.ReadData(UDR0), Is.EqualTo(0));
            });
		}
	}

	[TestFixture]
	public class NineBitFrame : AvrTestBase
	{
		const int FREQ_16MHZ = 16_000_000;
		const int UCSR0B = 0xc1;
		const int UCSR0C = 0xc2;
		const int UCSZ0  = 2;
		const int UCSZ1  = 4;
		const int UCSZ2  = 4; // in UCSR0B
		const int RXEN   = 16;

		[Test (Description = "RxMasks[9] must be 0x1ff so the 9th data bit is not silently discarded")]
		public void RxMask_NineBit_Is_0x1ff ()
		{
			Assert.That(UsartPeripheral.RxMasks[9], Is.EqualTo(0x1ff),
				"9-bit RX mask must be 0x1ff so bit 8 survives; was incorrectly 0xff before fix");
		}

		[Test (Description = "BitsPerChar returns 9 when UCSZ2:0 = 7")]
		public void BitsPerChar_Nine ()
		{
			var usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);

			Cpu.WriteData (UCSR0C, UCSZ0 | UCSZ1);
			Cpu.WriteData (UCSR0B, UCSZ2);

			Assert.That (usart.BitsPerChar, Is.EqualTo (9));
		}
	}

	[TestFixture]
	public class Usart3 : AvrTestBase
	{
		// ATmega2560 USART3 register addresses (extended I/O, > 0xFF)
		const ushort UCSR3A = 0x130;
		const ushort UCSR3B = 0x131;
		const ushort UCSR3C = 0x132;
		const ushort UBRR3L = 0x134;
		const ushort UBRR3H = 0x135;
		const ushort UDR3   = 0x136;

		const int FREQ_16MHZ = 16_000_000;
		const int TXEN = 8;
		const int RXEN = 16;
		const int RXC  = 0x80;

		private static readonly UsartConfig Usart3Config = new UsartConfig
		{
			RxCompleteInterrupt        = 0xD8,
			DataRegisterEmptyInterrupt = 0xDC,
			TxCompleteInterrupt        = 0xE0,
			UCSRA = UCSR3A, UCSRB = UCSR3B, UCSRC = UCSR3C,
			UBRRL = UBRR3L, UBRRH = UBRR3H, UDR = UDR3,
		};

		private UsartPeripheral? _usart3;

		protected override void SetupPeripherals()
		{
			try
			{
				_usart3 = new UsartPeripheral (Cpu, Usart3Config, FREQ_16MHZ);
			}
			catch (Exception e)
			{
				_usart3 = null;
			}
		}

		[Test (Description = "USART3 (ATmega2560) can be instantiated with ushort register addresses > 0xFF")]
		public void Usart3_CanBeCreated ()
		{
			Assert.That(_usart3, Is.Not.Null, "USART3 must be initialized before testing");
		}

		[Test (Description = "USART3 transmits a byte and invokes OnByteTransmit callback")]
		public void Usart3_Transmit ()
		{
			if (_usart3 == null)
			{
				Assert.Fail ("USART3 is not initialized");
				return;
			}

			byte? received = null;
			_usart3.OnByteTransmit = b => received = b;

			// Enable TX, then write a byte: OnByteTransmit fires when it moves to the shift register, on the first tick of
			// txclk ("A clock is generated each time the counter reaches zero", Internal Clock Generation)
			Cpu.WriteData (UCSR3B, TXEN);
			Cpu.WriteData (UDR3, 0x55);
			Cpu.Cycles += 16;
			Cpu.Tick ();

			Assert.That (received, Is.EqualTo (0x55), "USART3 must invoke OnByteTransmit with the transmitted byte");
		}

		[Test (Description = "USART3 receives a byte and sets RXC flag")]
		public void Usart3_Receive ()
		{
			if (_usart3 == null)
			{
				Assert.Fail ("USART3 is not initialized");
				return;
			}

			// Enable RX, baud 9600 @ 16 MHz
			Cpu.WriteData (UCSR3B, RXEN);
			Cpu.Mmio.Data[UBRR3L] = 103;

			// WriteByte simulates an incoming byte (as if arriving on the RX pin)
			_usart3.WriteByte (0xAB);

			// Advance clock to complete reception (10 bits @ 9600 baud)
			Cpu.Cycles += 16_800;
			Cpu.Tick ();

			Assert.Multiple (() =>
			{
				Assert.That (Cpu.Mmio.Data[UCSR3A] & RXC, Is.EqualTo (RXC), "RXC must be set after receive");
				Assert.That (Cpu.ReadData (UDR3), Is.EqualTo (0xAB), "UDR3 must hold the received byte");
			});
		}
	}

	[TestFixture]
	public class UcsraStatusBits : AvrTestBase
	{
		private UsartPeripheral _usart;

		protected override void SetupPeripherals ()
		{
			_usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, FREQ_16MHZ);
		}

		[Test (Description = "Writing UCSRA must leave the read-only status bits alone (datasheet 19.10.2)")]
		public void WriteDoesNotTouchReadOnlyBits ()
		{
			// Put every read-only bit up the way the hardware would: RXC and FE/UPE come with a
			// bad frame, TXC and UDRE come from a completed transmission, DOR from an overrun.
			Cpu.WriteData (UCSR0C, UPM1 | UCSZ_8BIT); // parity checking, which UPE needs
			Cpu.WriteData (UCSR0B, RXEN | TXEN);
			Cpu.Mmio.Data[UBRR0L] = 103; // 9600 @ 16 MHz
			_usart.WriteByte (0x40, immediate: true);
			_usart.WriteByte (0x41, immediate: true);
			_usart.WriteByte (0x42, immediate: true);
			_usart.WriteByte (0x43, immediate: true, frameError: true, parityError: true); // overruns 0x42
			Cpu.ReadData (UDR0);
			Cpu.ReadData (UDR0); // 0x43 is at the head, with DOR
			Cpu.Mmio.Data[UCSR0A] |= TXC | UDRE;

			var before = Cpu.Mmio.Data[UCSR0A];
			Assert.That (before & (RXC | FE | UPE | DOR | TXC | UDRE),
				Is.EqualTo (RXC | FE | UPE | DOR | TXC | UDRE),
				"the fixture must start with every read-only bit set");

			// What Serial.begin() and PyMCU's uart_init() both write to select double speed.
			Cpu.WriteData (UCSR0A, U2X0);

			Assert.Multiple (() =>
			{
				Assert.That (Cpu.Mmio.Data[UCSR0A] & RXC, Is.EqualTo (RXC), "RXC is read-only");
				Assert.That (Cpu.Mmio.Data[UCSR0A] & UDRE, Is.EqualTo (UDRE), "UDRE is read-only");
				Assert.That (Cpu.Mmio.Data[UCSR0A] & FE, Is.EqualTo (FE), "FE is read-only");
				Assert.That (Cpu.Mmio.Data[UCSR0A] & DOR, Is.EqualTo (DOR), "DOR is read-only");
				Assert.That (Cpu.Mmio.Data[UCSR0A] & UPE, Is.EqualTo (UPE), "UPE is read-only");
				Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC),
					"writing a zero to TXC must not clear it");
				Assert.That (Cpu.Mmio.Data[UCSR0A] & U2X0, Is.EqualTo (U2X0), "U2X is writable");
			});
		}

		[Test (Description = "TXC is cleared by writing a one to it, not a zero (datasheet 19.10.2)")]
		public void TxcClearsOnlyOnWritingOne ()
		{
			Cpu.WriteData (UCSR0B, TXEN);
			Cpu.Mmio.Data[UCSR0A] |= TXC;

			Cpu.WriteData (UCSR0A, U2X0); // a zero in the TXC position
			Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC),
				"a zero written to TXC leaves it set");

			Cpu.WriteData (UCSR0A, TXC); // a one in the TXC position
			Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (0),
				"a one written to TXC clears it");
		}

		[Test (Description = "A second init must not strand the transmitter (wokwi/avr8js#158)")]
		public void SecondInitLeavesTheTransmitterReady ()
		{
			// First init: UCSRA for double speed, then UCSRB turns TXEN on and UDRE comes up.
			Cpu.WriteData (UCSR0A, U2X0);
			Cpu.Mmio.Data[UBRR0L] = 16;
			Cpu.WriteData (UCSR0B, RXEN | TXEN);
			Assert.That (Cpu.Mmio.Data[UCSR0A] & UDRE, Is.EqualTo (UDRE),
				"the transmitter is ready after the first init");

			// Second init, byte for byte the same, with TXEN already on and nothing in flight.
			Cpu.WriteData (UCSR0A, U2X0);
			Cpu.Mmio.Data[UBRR0L] = 16;
			Cpu.WriteData (UCSR0B, RXEN | TXEN);

			Assert.That (Cpu.Mmio.Data[UCSR0A] & UDRE, Is.EqualTo (UDRE),
				"the transmitter must still be ready: a firmware polling UDRE would spin forever");
		}
	}


	[Test(Description = "A UCSRB write that keeps RXEN set (e.g. toggling UDRIE) must not drop a received byte")]
	public void UcsrbWriteKeepsPendingRxc()
	{
		Cpu.WriteData(UCSR0B, RXEN | TXEN);
		_usart.WriteByte(0x42, immediate: true);
		Cpu.WriteData(UCSR0B, RXEN | TXEN | UDRIE);
		Cpu.WriteData(UCSR0B, RXEN | TXEN);

		Assert.Multiple(() =>
		{
			Assert.That(Cpu.Mmio.Data[UCSR0A] & RXC, Is.EqualTo(RXC), "RXC must survive");
			Assert.That(Cpu.ReadData(UDR0), Is.EqualTo(0x42));
		});
	}

	[Test(Description = "Disabling the receiver (RXEN 1->0) flushes the receive buffer and RXC (datasheet 19.7.3)")]
	public void DisablingReceiverFlushesBuffer()
	{
		Cpu.WriteData(UCSR0B, RXEN);
		_usart.WriteByte(0x42, immediate: true);
		Cpu.WriteData(UCSR0B, 0);

		Assert.That(Cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero);

		Cpu.WriteData(UCSR0B, RXEN);
		Assert.That(Cpu.ReadData(UDR0), Is.Zero, "the stale byte must be gone");
	}
}
