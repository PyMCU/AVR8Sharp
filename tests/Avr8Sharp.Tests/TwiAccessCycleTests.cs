using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// LDS and STS reach the TWI's registers in their second cycle (ATmega328P datasheet, Data Memory Access Times, Figure 8-4:
/// the access is "performed in two clkCPU cycles"), where clock events due on that cycle still wait for the end of the
/// instruction. An access sees and decides by everything due by its cycle.
/// </summary>
[TestFixture]
public class TwiAccessCycle
{
	const int TWSR = 0xb9, TWDR = 0xbb, TWCR = 0xbc;
	const int TWINT = 0x80, TWSTA = 0x20, TWWC = 0x08, TWEN = 0x04, TWEA = 0x40;

	static ushort Ldi (int d, int k) => (ushort)(0xE000 | ((k & 0xF0) << 4) | ((d - 16) << 4) | (k & 0x0F));
	static ushort[] Lds (int d, int a) => [(ushort)(0x9000 | (d << 4)), (ushort)a];
	static ushort[] Sts (int a, int r) => [(ushort)(0x9200 | (r << 4)), (ushort)a];

	// A slave that acknowledges and sends 0x5A
	sealed class Slave (TwiPeripheral twi) : ITwiEventHandler
	{
		public void Start (bool repeated) => twi.CompleteStart ();
		public void Stop () => twi.CompleteStop ();
		public void ConnectToSlave (byte address, bool write) => twi.CompleteConnect (true);
		public void WriteByte (byte data) => twi.CompleteWrite (true);
		public void ReadByte (bool ack) => twi.CompleteRead (0x5A);
	}

	sealed class Chip
	{
		public readonly AvrCpu Cpu;
		public readonly GpioPort PortC;
		public readonly TwiPeripheral Twi;
		readonly NativeLutDecoder _decoder = new ();

		// LDI r17, value (before the count starts), then LDS r16 or STS r17 whose second cycle is `at`; `at` = 0: none.
		// `start` is the cycle the program goes on from after setUp (which may run the clock to get the TWI ready).
		public Chip (int at, bool write, int address, int value, bool pins, Action<Chip> setUp, int start = 0)
		{
			var words = new List<ushort> { Ldi (17, value) };
			if (at > 0) {
				for (var i = 0; i < at - 1 - start; i++) words.Add (0x0000);
				words.AddRange (write ? Sts (address, 17) : Lds (16, address));
			}
			var flash = new ushort[16384];
			words.CopyTo (flash);
			Cpu = new AvrCpu (flash, 8192);
			PortC = new GpioPort (Cpu, GpioPort.PortCConfig);
			Twi = new TwiPeripheral (Cpu, TwiPeripheral.TwiConfig, 16_000_000);
			if (pins) {
				PortC.SetPinValue (4, true);
				PortC.SetPinValue (5, true);
			} else {
				Twi.EventHandler = new Slave (Twi);
			}
			_decoder.Decode (Cpu);
			Cpu.Cycles = 0;
			setUp (this);
			Start = (int)Cpu.Cycles;
		}

		public readonly int Start;

		public byte Read => Cpu.Mmio.Data[16];
		public bool Twint => (Cpu.Mmio.Data[TWCR] & TWINT) != 0;

		public void To (ulong cycle)
		{
			while (Cpu.Cycles < cycle) {
				_decoder.Decode (Cpu);
				Cpu.Tick ();
			}
		}
	}

	static ulong FirstCycle (bool pins, Action<Chip> setUp, Func<Chip, bool> condition)
	{
		var chip = new Chip (0, false, 0, 0, pins, setUp);
		chip.Cpu.Cycles++; // past the TWINT of the set-up
		chip.Cpu.Tick ();
		while (!condition (chip) && chip.Cpu.Cycles < 20_000) {
			chip.Cpu.Cycles++;
			chip.Cpu.Tick ();
		}
		Assert.That (condition (chip), Is.True, "the event did not come");
		return chip.Cpu.Cycles;
	}

	static void Start (Chip c) => c.Cpu.WriteData (TWCR, TWINT | TWSTA | TWEN);

	// SLA+R acknowledged, then a byte read: TWINT rises with 0x50 and 0x5A in TWDR
	static void Reading (Chip c)
	{
		Start (c);
		while (!c.Twint) { c.Cpu.Cycles++; c.Cpu.Tick (); }
		c.Cpu.WriteData (TWDR, 0xA1);
		c.Cpu.WriteData (TWCR, TWINT | TWEN);
		while (!c.Twint) { c.Cpu.Cycles++; c.Cpu.Tick (); }
		c.Cpu.WriteData (TWCR, TWINT | TWEA | TWEN); // the program goes on from here

	}

	[TestCase (false, Description = "TWINT of the START on the byte path, its wire time counted")]
	[TestCase (true, Description = "TWINT of the START on the pins")]
	public void Twint (bool pins)
	{
		var due = (int)FirstCycle (pins, Start, c => c.Twint);
		var before = new Chip (due - 1, false, TWCR, 0, pins, Start);
		var on = new Chip (due, false, TWCR, 0, pins, Start);
		before.To ((ulong)due + 4);
		on.To ((ulong)due + 4);
		Assert.That ((before.Read & TWINT, on.Read & TWINT), Is.EqualTo ((0, TWINT)));
	}

	[Test (Description = "TWSR, which the CPU sees updated the cycle after TWINT: 0xF8 by LDS reading in the TWINT cycle, 0x08 in the next")]
	public void Twsr ()
	{
		var due = (int)FirstCycle (false, Start, c => c.Twint);
		var on = new Chip (due, false, TWSR, 0, false, Start);
		var after = new Chip (due + 1, false, TWSR, 0, false, Start);
		on.To ((ulong)due + 4);
		after.To ((ulong)due + 4);
		Assert.That ((on.Read & 0xf8, after.Read & 0xf8), Is.EqualTo ((0xf8, 0x08)));
	}

	[Test (Description = "TWDR of a master receiver: the SLA+R by LDS reading in the cycle before the byte completes, 0x5A in the cycle it does")]
	public void Twdr ()
	{
		var due = (int)FirstCycle (false, Reading, c => c.Twint);
		var start = new Chip (0, false, 0, 0, false, Reading).Start;
		var before = new Chip (due - 1, false, TWDR, 0, false, Reading, start);
		var on = new Chip (due, false, TWDR, 0, false, Reading, start);
		before.To ((ulong)due + 4);
		on.To ((ulong)due + 4);
		Assert.That ((before.Read, on.Read), Is.EqualTo ((0xA1, 0x5A)));
	}

	[TestCase (-1, TWWC, 0xFF, Description = "STS TWDR in the cycle before TWINT rises: TWWC, TWDR kept")]
	[TestCase (0, 0, 0xA4, Description = "STS TWDR in the cycle TWINT rises: taken")]
	[TestCase (1, 0, 0xA4, Description = "STS TWDR in the cycle after: taken")]
	public void TwdrWrittenOnTheCycleTwintRises (int offset, int twwc, int twdr)
	{
		var due = (int)FirstCycle (false, Start, c => c.Twint);
		var chip = new Chip (due + offset, true, TWDR, 0xA4, false, Start);
		chip.To ((ulong)due + 4);
		Assert.That ((chip.Cpu.Mmio.Data[TWCR] & TWWC, (int)chip.Cpu.Mmio.Data[TWDR]), Is.EqualTo ((twwc, twdr)));
	}

	[TestCase (-1, 0x08, Description = "STS TWCR (TWINT | TWEN) in the cycle before TWINT rises: the START is still on its way, nothing is dispatched, and 0x08 comes after it")]
	[TestCase (0, 0x18, Description = "In the cycle TWINT rises: the write clears it and SLA+W goes out, acknowledged: 0x18")]
	[TestCase (1, 0x18, Description = "In the cycle after: the same")]
	public void TwcrWrittenOnTheCycleTwintRises (int offset, int status)
	{
		Action<Chip> setUp = c => { c.Cpu.Mmio.Data[TWDR] = 0xA4; Start (c); };
		var due = (int)FirstCycle (false, setUp, c => c.Twint);
		var chip = new Chip (due + offset, true, TWCR, TWINT | TWEN, false, setUp);
		chip.To ((ulong)due + 1000);
		Assert.That ((chip.Twint, chip.Cpu.Mmio.Data[TWSR] & 0xf8), Is.EqualTo ((true, status)));
	}
}
