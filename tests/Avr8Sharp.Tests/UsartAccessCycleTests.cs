using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// LDS and STS reach the USART's registers in their second cycle (ATmega328P datasheet, Data Memory Access Times, Figure
/// 8-4: the access is "performed in two clkCPU cycles"), where clock events due on that cycle still wait for the end of
/// the instruction. An access sees and decides by everything due by its cycle: an LDS whose second cycle is the cycle a
/// flag is set on reads it set, one whose second cycle is the cycle before reads it clear.
/// </summary>
[TestFixture]
public class UsartAccessCycle
{
	const int UCSR0A = 0xc0, UCSR0B = 0xc1, UCSR0C = 0xc2, UBRR0L = 0xc4, UDR0 = 0xc6;
	const int RXC = 0x80, TXC = 0x40, UDRE = 0x20, FE = 0x10, UPE = 0x04;
	const int RXEN = 0x10, TXEN = 0x08;
	const int DDRD = 0x2a;

	static ushort Ldi (int d, int k) => (ushort)(0xE000 | ((k & 0xF0) << 4) | ((d - 16) << 4) | (k & 0x0F));
	static ushort[] Lds (int d, int a) => [(ushort)(0x9000 | (d << 4)), (ushort)a];
	static ushort[] Sts (int a, int r) => [(ushort)(0x9200 | (r << 4)), (ushort)a];

	sealed class Chip
	{
		public readonly AvrCpu Cpu;
		public readonly GpioPort PortD;
		public readonly UsartPeripheral Usart;
		public readonly List<byte> Sent = new ();
		readonly NativeLutDecoder _decoder = new ();

		// LDI r17, value (before the count starts), then NOPs to cycle `at` - 1 and LDS r16 or STS r17 there, whose
		// second cycle is `at`; `at` = 0: no access
		public Chip (int at, bool write, int address, int value, Action<Chip> setUp)
		{
			var words = new List<ushort> { Ldi (17, value) };
			if (at > 0) {
				for (var i = 0; i < at - 1; i++) words.Add (0x0000);
				words.AddRange (write ? Sts (address, 17) : Lds (16, address));
			}
			var flash = new ushort[16384];
			words.CopyTo (flash);
			Cpu = new AvrCpu (flash, 8192);
			PortD = new GpioPort (Cpu, GpioPort.PortDConfig);
			Usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, 16_000_000);
			Usart.OnByteTransmit = Sent.Add;
			_decoder.Decode (Cpu);
			Cpu.Cycles = 0;
			setUp (this);
		}

		public byte Read => Cpu.Mmio.Data[16];

		public void To (ulong cycle)
		{
			while (Cpu.Cycles < cycle) {
				_decoder.Decode (Cpu);
				Cpu.Tick ();
			}
		}
	}

	// The first cycle at whose end `flag` holds, as the clock events give it
	static ulong FirstCycle (Action<Chip> setUp, Func<Chip, bool> flag)
	{
		var chip = new Chip (0, false, 0, 0, setUp);
		while (!flag (chip) && chip.Cpu.Cycles < 20_000) {
			chip.Cpu.Cycles++;
			chip.Cpu.Tick ();
		}
		Assert.That (flag (chip), Is.True, "the event did not come");
		return chip.Cpu.Cycles;
	}

	static void LdsAround (Action<Chip> setUp, int address, int mask, string what)
	{
		var due = (int)FirstCycle (setUp, c => (c.Cpu.Mmio.Data[address] & mask) != 0);
		var before = new Chip (due - 1, false, address, 0, setUp);
		var on = new Chip (due, false, address, 0, setUp);
		before.To ((ulong)due + 4);
		on.To ((ulong)due + 4);
		Assert.Multiple (() => {
			Assert.That (before.Read & mask, Is.Zero, $"{what}: LDS reading in cycle {due - 1}, before the event");
			Assert.That (on.Read & mask, Is.EqualTo (mask), $"{what}: LDS reading in cycle {due}, the event's own");
		});
	}

	// UBRR = 0: txclk every 16 cycles; a byte written at 0 waits for the tick at 16, its frame ends at 176
	static void Transmitting (Chip c)
	{
		c.Cpu.WriteData (UBRR0L, 0);
		c.Cpu.WriteData (UCSR0B, TXEN);
		c.Cpu.WriteData (UDR0, 0x55);
	}

	[Test (Description = "UDRE set when the waiting byte moves to the shift register, on the tick of txclk")]
	public void Udre () => LdsAround (Transmitting, UCSR0A, UDRE, "UDRE");

	[Test (Description = "TXC set when the frame ends with nothing in the buffer")]
	public void Txc () => LdsAround (Transmitting, UCSR0A, TXC, "TXC");

	static Action<Chip> Receiving (bool frameError, bool parityError) => c => {
		c.Cpu.WriteData (UBRR0L, 0);
		c.Cpu.WriteData (UCSR0C, 0x26); // 8 bits, even parity
		c.Cpu.WriteData (UCSR0B, RXEN);
		c.Usart.WriteByte (0x41, frameError: frameError, parityError: parityError);
	};

	[Test (Description = "Byte path: RXC set when the frame given by the host is complete")]
	public void Rxc_BytePath () => LdsAround (Receiving (false, false), UCSR0A, RXC, "RXC");

	[Test (Description = "Byte path: FE with the frame")]
	public void Fe_BytePath () => LdsAround (Receiving (true, false), UCSR0A, FE, "FE");

	[Test (Description = "Byte path: UPE with the frame")]
	public void Upe_BytePath () => LdsAround (Receiving (false, true), UCSR0A, UPE, "UPE");

	[Test (Description = "Byte path: UDR read by LDS in the cycle the frame completes gives the byte; in the cycle before, nothing yet")]
	public void Udr_BytePath ()
	{
		var setUp = Receiving (false, false);
		var due = (int)FirstCycle (setUp, c => (c.Cpu.Mmio.Data[UCSR0A] & RXC) != 0);
		var before = new Chip (due - 1, false, UDR0, 0, setUp);
		var on = new Chip (due, false, UDR0, 0, setUp);
		before.To ((ulong)due + 4);
		on.To ((ulong)due + 4);
		Assert.That ((before.Read, on.Read), Is.EqualTo ((0, 0x41)));
	}

	// A frame on RXD, dated by the host: 8N1 at UBRR = 1, 32 cycles a bit, the start bit from cycle 10
	static void PinFrame (Chip c)
	{
		c.Cpu.WriteData (UBRR0L, 1);
		c.Cpu.WriteData (UCSR0B, RXEN);
		c.PortD.SetPinValue (0, true);
		int[] wire = [0, 1, 0, 1, 0, 0, 1, 0, 1, 1];
		for (var i = 0; i < wire.Length; i++) c.PortD.SetPinValue (0, wire[i] != 0, 10 + (ulong)(32 * i));
	}

	[Test (Description = "Pins: RXC set at the third sample of the stop bit")]
	public void Rxc_Pins () => LdsAround (PinFrame, UCSR0A, RXC, "RXC");

	[Test (Description = "Synchronous master: TXC set on the leading edge of XCK after the stop bit")]
	public void Txc_SynchronousMaster () => LdsAround (c => {
		c.Cpu.WriteData (DDRD, 1 << 4);
		c.Cpu.WriteData (UBRR0L, 1);
		c.Cpu.WriteData (UCSR0C, 0x46);
		c.Cpu.WriteData (UCSR0B, TXEN);
		c.Cpu.WriteData (UDR0, 0x55);
	}, UCSR0A, TXC, "TXC");

	[Test (Description = "Master SPI mode: RXC with TXC at the end of the byte")]
	public void Rxc_MasterSpi () => LdsAround (c => {
		c.Cpu.WriteData (DDRD, 1 << 4);
		c.Cpu.WriteData (UCSR0C, 0xc0);
		c.Cpu.WriteData (UCSR0B, RXEN | TXEN);
		c.Cpu.WriteData (UBRR0L, 1);
		c.Cpu.WriteData (UDR0, 0x55);
	}, UCSR0A, RXC, "RXC");

	// ── Writes: the decision by what is due on the cycle of the write ──

	[TestCase (15, 1, Description = "STS UDR0 written in cycle 15: the first byte still waits for the tick at 16, UDRE clear: the write is ignored")]
	[TestCase (16, 2, Description = "Written in cycle 16, the tick: the first byte has moved to the shift register, the second is taken")]
	[TestCase (17, 2, Description = "Written in cycle 17: taken")]
	public void UdrWrittenOnTheCycleUdreIsSet (int at, int frames)
	{
		var chip = new Chip (at, true, UDR0, 0x66, Transmitting);
		chip.To (1000);
		Assert.That (chip.Sent.Count, Is.EqualTo (frames));
	}

	[TestCase (175, TXC, Description = "STS UCSR0A with TXC written in cycle 175: TXC is set after it, at 176, and stays")]
	[TestCase (176, 0, Description = "Written in cycle 176, where TXC is set: set first, then cleared by the one written")]
	[TestCase (177, 0, Description = "Written in cycle 177: cleared")]
	public void TxcClearedOnTheCycleItIsSet (int at, int txc)
	{
		var chip = new Chip (at, true, UCSR0A, TXC, Transmitting);
		chip.To (300);
		Assert.That (chip.Cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo (txc));
	}
}
