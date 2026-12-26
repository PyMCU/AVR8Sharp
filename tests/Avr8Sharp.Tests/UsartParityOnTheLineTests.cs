using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The parity bit of 20.4.1 and the UPM rows of Table 20-9 on TXD, rather than the ParityEnabled and ParityOdd
/// properties (fourth datasheet audit of the serial chapters).
/// </summary>
[TestFixture]
public class UsartParityOnTheLine : AvrTestBase
{
	const int UCSR0B = 0xc1, UCSR0C = 0xc2, UBRR0L = 0xc4, UDR0 = 0xc6;
	const int TXEN = 0x08, UPM1 = 0x20, UPM0 = 0x10, UCSZ_8BIT = 0x06;
	const byte TXD = 1;
	const int Bit = 32; // UBRR = 1, asynchronous normal mode

	private GpioPort _portD = null!;
	private readonly List<(ulong Cycle, bool Level)> _txd = new ();
	private ulong _start;

	protected override void SetupPeripherals ()
	{
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		var usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
		_txd.Clear ();
		usart.OnByteTransmit = _ => _start = Cpu.Cycles;
		_portD.AddListener ((value, previous) => {
			if (((value ^ previous) & (1 << TXD)) != 0) _txd.Add ((Cpu.Cycles, (value & (1 << TXD)) != 0));
		});
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	private bool LevelAt (ulong cycle)
	{
		var level = true;
		foreach (var (c, l) in _txd) {
			if (c > cycle) break;
			level = l;
		}
		return level;
	}

	[TestCase (UPM1, 0x03, false, Description = "20.4.1: \"Peven = d(n-1) xor ... xor d0 xor 0\": even parity of 0x03 (two ones) is 0, sent between the last data bit and the first stop bit")]
	[TestCase (UPM1, 0x07, true, Description = "20.4.1: even parity of 0x07 (three ones) is 1")]
	[TestCase (UPM1 | UPM0, 0x03, true, Description = "20.4.1: \"Podd = d(n-1) xor ... xor d0 xor 1\": odd parity of 0x03 is 1")]
	[TestCase (UPM1 | UPM0, 0x07, false, Description = "20.4.1: odd parity of 0x07 is 0")]
	public void ParityBitOnTxd (int upm, int data, bool parity)
	{
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0C, (byte)(UCSZ_8BIT | upm));
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UDR0, (byte)data);
		Run (20 * Bit);
		var mid = _start + Bit / 2;
		Assert.That (LevelAt (mid), Is.False, "start bit");
		for (var i = 0; i < 8; i++)
			Assert.That (LevelAt (mid + (ulong)((1 + i) * Bit)), Is.EqualTo ((data >> i & 1) != 0), $"data bit {i}");
		Assert.That (LevelAt (mid + 9 * Bit), Is.EqualTo (parity), "parity bit");
		Assert.That (LevelAt (mid + 10 * Bit), Is.True, "stop bit");
	}

	[Test (Description = "Table 20-9: UPM = 00 \"Disabled\": no parity bit, the stop bit follows the last data bit (0x00: the line rises at bit 9)")]
	public void NoParityBitWithUpm00 ()
	{
		Cpu.WriteData (UBRR0L, 1);
		Cpu.WriteData (UCSR0C, UCSZ_8BIT);
		Cpu.WriteData (UCSR0B, TXEN);
		Cpu.WriteData (UDR0, 0x00);
		Run (20 * Bit);
		Assert.That (_txd.Where (e => e.Cycle >= _start), Is.EqualTo (new[] { (_start, false), (_start + 9 * Bit, true) }));
	}
}
