using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// A UBRRnH write without a UBRRnL write, against the baud rate generator of 20.3.1 (from the fourth datasheet audit of the
/// serial chapters). The down-counter is reloaded only at zero or by a UBRRnL write, so the count in progress runs out
/// at the old value and only the ticks after it are spaced by the new UBRRn.
/// </summary>
[TestFixture]
public class UsartUbrrhWrite : AvrTestBase
{
	const int UCSR0B = 0xc1, UBRR0L = 0xc4, UBRR0H = 0xc5, UDR0 = 0xc6;
	const int TXEN = 0x08;

	private readonly List<ulong> _starts = new ();
	private UsartPeripheral _usart = null!;
	private GpioPort _portD = null!;

	protected override void SetupPeripherals ()
	{
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
		var usart = _usart;
		_starts.Clear ();
		usart.OnByteTransmit = _ => _starts.Add (Cpu.Cycles);
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	[Test (Description = "20.3.1 Internal Clock Generation: \"The down-counter, running at system clock (fosc), is loaded with the UBRRn " +
	                     "value each time the counter has counted down to zero or when the UBRRnL Register is written. A clock is generated " +
	                     "each time the counter reaches zero\"; UBRRnL and UBRRnH: \"Writing UBRRnL will trigger an immediate update of the " +
	                     "baud rate prescaler\". UBRR0L = 9 written at W: the generator ticks at W + 10k. UBRR0H = 1 written at W + 105: " +
	                     "the count in progress ends at W + 110 and the counter then reloads with 265, so every later tick is at " +
	                     "W + 110 + 266k. txclk divides those ticks by 16, so a byte written at W + 106 starts on one of them, at the " +
	                     "latest the sixteenth (W + 110 + 15 x 266); counted from the UBRR0L write as the emulator counts the divider, W + 1440")]
	public void UbrrhWrittenAlone_LaterTicksFollowTheRunningCount ()
	{
		Cpu.WriteData (UCSR0B, TXEN);
		Run (3);
		var w = Cpu.Cycles;
		Cpu.WriteData (UBRR0L, 9);
		Run (105);
		Cpu.WriteData (UBRR0H, 1); // UBRR0 = 265
		Run (1);
		Cpu.WriteData (UDR0, 0x55);
		Run (10_000);

		Assert.That (_starts, Has.Count.EqualTo (1));
		var offset = (long)(_starts[0] - w);
		Assert.That ((offset - 110) % 266 == 0 && offset >= 110 && offset <= 110 + 15 * 266, Is.True,
			$"the frame started at W + {offset}, which is no tick of the baud rate generator (W + 110 + 266k, k = 0..15)");
	}

	[Test (Description = "Master SPI mode, txclk the generator divided by 2: UBRR0L = 9 at W, UBRR0H = 1 at W + 105, a byte at W + 106 starts on the first even-numbered tick after the reload at W + 110 (tick 11): W + 376; BaudRate reports the new rate at once")]
	public void MasterSpi_UbrrhWrittenAlone ()
	{
		Cpu.WriteData (0x2a, 1 << 4); // DDRD4: XCK an output
		Cpu.WriteData (0xc2, 0xc0); // master SPI mode
		Cpu.WriteData (UCSR0B, TXEN);
		var w = Cpu.Cycles;
		Cpu.WriteData (UBRR0L, 9);
		Run (105);
		Cpu.WriteData (UBRR0H, 1);
		Assert.That (_usart.BaudRate, Is.EqualTo (16_000_000 / (2 * 266)));
		Run (1);
		Cpu.WriteData (UDR0, 0x55);
		Run (1000);
		Assert.That (_starts, Is.EqualTo (new[] { w + 376 }));
	}

	[Test (Description = "Receiver: UBRR0L = 9 at W, UBRR0H = 1 at W + 105; a start bit falling at W + 120 has its sample 1 on the next tick, W + 376, and RXC comes at the third sample of the stop bit, (9 x 16 + 9) x 266 cycles later")]
	public void Receiver_UbrrhWrittenAlone ()
	{
		Cpu.WriteData (UCSR0B, 0x10); // RXEN
		_portD.SetPinValue (0, true);
		var w = Cpu.Cycles;
		Cpu.WriteData (UBRR0L, 9);
		Run (105);
		Cpu.WriteData (UBRR0H, 1);
		Run (14);
		const int bit = 16 * 266;
		int[] wire = [0, 1, 0, 1, 0, 1, 0, 1, 0, 1]; // start, 0x55 least significant bit first, stop
		for (var i = 0; i < wire.Length; i++) _portD.SetPinValue (0, wire[i] != 0, w + 120 + (ulong)(i * bit));
		ulong rxc = 0;
		for (var i = 0; i < 12 * bit && rxc == 0; i++) {
			Run (1);
			if ((Cpu.Mmio.Data[0xc0] & 0x80) != 0) rxc = Cpu.Cycles;
		}
		Assert.That (rxc, Is.EqualTo (w + 376 + 153 * 266));
		Assert.That (Cpu.ReadData (UDR0), Is.EqualTo (0x55));
	}
}
