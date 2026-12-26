using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Table 20-1 and Double Speed Operation as the frames on the line show them, rather than the BaudRate property (fourth
/// datasheet audit of the serial chapters): back-to-back frames leave one frame time apart, ten bit times for 8N1.
/// </summary>
[TestFixture]
public class UsartBaudRateOnTheLine : AvrTestBase
{
	const int UCSR0A = 0xc0, UCSR0B = 0xc1, UCSR0C = 0xc2, UBRR0L = 0xc4, UBRR0H = 0xc5, UDR0 = 0xc6;
	const int TXEN = 0x08, U2X = 0x02, UMSEL0 = 0x40, UCSZ_8BIT = 0x06;
	const int DDRD = 0x2a;
	const byte XCK = 4;

	private readonly List<ulong> _starts = new ();

	protected override void SetupPeripherals ()
	{
		_ = new GpioPort (Cpu, GpioPort.PortDConfig);
		var usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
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

	[TestCase (0, false, 16, Description = "Table 20-1, Asynchronous Normal mode (U2Xn = 0): BAUD = fosc / 16(UBRRn + 1), with UBRRn = 0x105 (UBRRnH used): 8N1 frames 10 x 16 x 262 cycles apart")]
	[TestCase (U2X, false, 8, Description = "Table 20-1, Asynchronous Double Speed mode (U2Xn = 1): BAUD = fosc / 8(UBRRn + 1); 20.3.2 \"will reduce the divisor of the baud rate divider from 16 to 8\"")]
	[TestCase (0, true, 2, Description = "Table 20-1, Synchronous Master mode: BAUD = fosc / 2(UBRRn + 1)")]
	[TestCase (U2X, true, 2, Description = "20.3.2: U2Xn \"only has effect for the asynchronous operation\": set in synchronous master mode, the rate stays fosc / 2(UBRRn + 1)")]
	public void BackToBackFramesOneFrameTimeApart (int u2x, bool sync, int divisor)
	{
		if (sync) Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UCSR0C, (byte)((sync ? UMSEL0 : 0) | UCSZ_8BIT));
		Cpu.WriteData (UCSR0A, (byte)u2x);
		Cpu.WriteData (UBRR0H, 0x01);
		Cpu.WriteData (UBRR0L, 0x05);
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UDR0, 0x41);
		Run (divisor * 262 + 10);
		Cpu.WriteData (UDR0, 0x42);
		Run (30 * divisor * 262);
		Assert.That (_starts, Has.Count.EqualTo (2));
		Assert.That (_starts[1] - _starts[0], Is.EqualTo ((ulong)(10 * divisor * 262)));
	}
}
