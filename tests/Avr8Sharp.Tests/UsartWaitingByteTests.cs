using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>A byte that waits in the transmit buffer for its tick of txclk (from the review of the transmitter on txclk).</summary>
[TestFixture]
public class UsartWaitingByte : AvrTestBase
{
	const int UCSR0A = 0xc0, UCSR0B = 0xc1, UBRR0L = 0xc4, UDR0 = 0xc6;
	const int UDRE = 0x20, TXC = 0x40, TXEN = 0x08;
	const int DDRD = 0x2a;

	private GpioPort _portD = null!;
	private UsartPeripheral _usart = null!;
	private readonly List<ulong> _starts = new ();

	protected override void SetupPeripherals ()
	{
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
		_starts.Clear ();
		_usart.OnByteTransmit = _ => _starts.Add (Cpu.Cycles);
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	[Test (Description = "\"The disabling of the Transmitter (setting the TXEN to zero) will not become effective until ongoing and " +
	                     "pending transmissions are completed, i.e., when the Transmit Shift Register and Transmit Buffer Register do not " +
	                     "contain data to be transmitted\": a byte waiting for txclk when TXEN is cleared still goes out, even when DDRD4 " +
	                     "(XCK, an ordinary pin in asynchronous mode) is written meanwhile")]
	public void ByteWaitingForTxclk_TxenCleared_ThenDdrXckWritten_StillGoesOut ()
	{
		Cpu.WriteData (UBRR0L, 103); // txclk every 16 x 104 = 1664 cycles
		Cpu.WriteData (UCSR0B, TXEN);
		Run (5);
		Cpu.WriteData (UDR0, 0x55); // waits for the tick at 1664
		Cpu.WriteData (UCSR0B, 0); // pending transmission: TXEN 0 not yet effective
		Run (5);
		Cpu.WriteData (DDRD, 1 << 4); // pinMode(4, OUTPUT)
		Run (40_000);
		Assert.That (_starts, Has.Count.EqualTo (1), "the pending byte was never sent");
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (UDRE | TXC), Is.EqualTo (UDRE | TXC));
	}

	[Test (Description = "The same with UCSR0C rewritten (asynchronous mode kept) after TXEN is cleared: the waiting byte goes out on its tick")]
	public void ByteWaitingForTxclk_TxenCleared_ThenUcsrcWritten_StillGoesOut ()
	{
		Cpu.WriteData (UBRR0L, 103);
		Cpu.WriteData (UCSR0B, TXEN);
		Run (5);
		Cpu.WriteData (UDR0, 0x55);
		Cpu.WriteData (UCSR0B, 0);
		Run (5);
		Cpu.WriteData (0xc2, 0x06); // UCSR0C, 8N1 as it was
		Run (40_000);
		Assert.That (_starts, Is.EqualTo (new ulong[] { 1664 }));
		Assert.That (Cpu.Mmio.Data[UCSR0A] & (UDRE | TXC), Is.EqualTo (UDRE | TXC));
		Assert.That (_portD.GetPinState (1), Is.EqualTo (PinState.Input), "TXD let go once the frame is out");
	}

	[Test (Description = "U2X0 set while a byte waits: txclk divides by 8 from then, so the byte goes on the first tick of the new clock")]
	public void ByteWaitingForTxclk_U2xChanged_GoesOnTheNewClock ()
	{
		Cpu.WriteData (UBRR0L, 103);
		Cpu.WriteData (UCSR0B, TXEN);
		Run (5);
		Cpu.WriteData (UDR0, 0x55); // would wait for 1664
		Run (5);
		Cpu.WriteData (UCSR0A, 0x02); // U2X0: ticks every 8 x 104 = 832 cycles from the UBRR0L write
		Run (20_000);
		Assert.That (_starts, Is.EqualTo (new ulong[] { 832 }));
	}
}
