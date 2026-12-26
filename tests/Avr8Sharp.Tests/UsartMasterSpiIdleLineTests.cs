using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// TXD of the USART in master SPI mode once a frame is out and none follows (from the fourth datasheet audit of the serial
/// chapters).
/// </summary>
[TestFixture]
public class UsartMasterSpiIdleLine : AvrTestBase
{
	const int UCSR0A = 0xc0, UCSR0B = 0xc1, UCSR0C = 0xc2, UBRR0L = 0xc4, UDR0 = 0xc6;
	const int TXEN = 0x08, TXC = 0x40, UMSEL_SPI = 0xc0;
	const int DDRD = 0x2a;
	const byte TXD = 1, XCK = 4;

	private GpioPort _portD = null!;

	protected override void SetupPeripherals ()
	{
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_ = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	[Test (Description = "USART in SPI Mode 21.5 Frame Formats: \"When a complete frame is transmitted, a new frame can directly follow it, or " +
	                     "the communication line can be set to an idle (high) state\"; 21.2: \"the pin control logic and interrupt generation " +
	                     "logic is identical in both modes of operation\" (in normal mode the line idles high between frames). A frame " +
	                     "whose last bit is 0, with no frame after it: TXD is high once the frame is out")]
	public void TxdIdlesHighAfterTheLastFrame ()
	{
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UCSR0C, UMSEL_SPI);
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UBRR0L, 1);
		_portD.AddListener ((_, _) => { }); // a host watching the port, so the bits are put on TXD
		Cpu.WriteData (UDR0, 0x00);
		Run (200);
		Assert.That (Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (TXC), "the frame is out");
		Assert.That (_portD.GetPinState (TXD), Is.EqualTo (PinState.High), "TXD keeps the last bit sent instead of the idle (high) state");
	}

	[TestCase (0)]
	[TestCase (1)]
	[TestCase (2)]
	[TestCase (3)]
	[Description ("Every SPI mode: TXD returns high on the edge that would set up the next frame's first bit, the end of the frame, 8 XCK periods after it started; two bytes back to back have no high pulse between them")]
	public void IdleHighAtTheEndOfTheFrame_NoPulseBetweenFrames (int mode)
	{
		var edges = new List<(ulong, bool)> ();
		Cpu.WriteData (DDRD, 1 << XCK);
		Cpu.WriteData (UCSR0C, (byte)(UMSEL_SPI | ((mode & 1) != 0 ? 0x02 : 0) | ((mode & 2) != 0 ? 0x01 : 0)));
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UBRR0L, 1); // half a period 2 cycles, a byte 32
		_portD.AddPinInputListener (TXD, level => edges.Add ((Cpu.Cycles, level)));
		Run (4); // the first tick of txclk
		var start = Cpu.Cycles;
		Cpu.WriteData (UDR0, 0x00);
		Cpu.WriteData (UDR0, 0x00);
		Run (100);
		Assert.That (edges, Is.EqualTo (new[] { (start, false), (start + 64, true) }));
	}
}
