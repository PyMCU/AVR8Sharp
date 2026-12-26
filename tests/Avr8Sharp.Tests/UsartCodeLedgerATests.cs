using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Lines of Usart.cs 1 to 612 that no earlier test reached (sixth audit pass, code ledger, region A).
/// </summary>
[TestFixture]
public class UsartCodeLedgerA : AvrTestBase
{
	const int UCSR0B = 0xc1, UCSR0C = 0xc2, UBRR0L = 0xc4, UBRR0H = 0xc5, UDR0 = 0xc6;
	const int TXEN = 0x08, UCSZ2 = 0x04, TXB8 = 0x01;

	private readonly List<ulong> _starts = new ();
	private readonly List<ushort> _frames = new ();
	private UsartPeripheral _usart = null!;

	protected override void SetupPeripherals ()
	{
		_usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
		_starts.Clear ();
		_frames.Clear ();
		_usart.OnByteTransmit = _ => _starts.Add (Cpu.Cycles);
		_usart.OnFrameTransmit = _frames.Add;
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	[Test (Description = "20.3.1 Internal Clock Generation: the down-counter \"is loaded with the UBRRn value each time the counter has " +
	                     "counted down to zero or when the UBRRnL Register is written\". UBRR0L = 9 at W: ticks at W + 10k. UBRR0H = 1 at " +
	                     "W + 105 and UBRR0H = 2 at W + 107, both before the count in progress runs out at W + 110: the counter reloads " +
	                     "there with the value of then, 521, so the ticks after it are W + 110 + 522k. A byte written at W + 108 goes on " +
	                     "the tick whose number is a multiple of 16 (the divider counted from the UBRR0L write, docs/compat/index.md): " +
	                     "tick 16 = W + 110 + 5 x 522 = W + 2720 (Usart.cs line 585, a second UBRRnH write before the reload)")]
	public void UbrrhWrittenTwiceBeforeTheReload_ReloadKeptAndNewestValueUsed ()
	{
		Cpu.WriteData (UCSR0B, TXEN);
		Run (3);
		var w = Cpu.Cycles;
		Cpu.WriteData (UBRR0L, 9);
		Run (105);
		Cpu.WriteData (UBRR0H, 1);
		Run (2);
		Cpu.WriteData (UBRR0H, 2);
		Run (1);
		Cpu.WriteData (UDR0, 0x55);
		Run (5000);
		Assert.That (_starts, Is.EqualTo (new[] { w + 2720 }));
	}

	[TestCase (0x00, Description = "Table 20-11, UCSZn2:0 = 100 \"Reserved\": read as nine data bits, as 111 (choice, Usart.cs line 366)")]
	[TestCase (0x02, Description = "Table 20-11, UCSZn2:0 = 101 \"Reserved\": read as nine data bits, as 111 (choice, Usart.cs line 366)")]
	[TestCase (0x04, Description = "Table 20-11, UCSZn2:0 = 110 \"Reserved\": read as nine data bits, as 111 (choice, Usart.cs line 366)")]
	public void ReservedCharacterSize_NineDataBits (int ucsz10)
	{
		Cpu.WriteData (UCSR0C, (byte)ucsz10);
		Cpu.WriteData (UCSR0B, TXEN | UCSZ2 | TXB8);
		Assert.That (_usart.BitsPerChar, Is.EqualTo (9));
		Assert.That (_usart.CyclesPerChar, Is.EqualTo (16 * 11), "start, nine data bits, one stop bit");
		Cpu.WriteData (UDR0, 0x41);
		Run (1000);
		Assert.That (_frames, Is.EqualTo (new ushort[] { 0x141 }), "TXB8 sent as the ninth bit");
	}
}
