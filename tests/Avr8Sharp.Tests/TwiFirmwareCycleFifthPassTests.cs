using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The cycle counts of the 2-wire Serial Interface chapter (ATmega328P 22.5.5, 22.6; ATmega2560 24.5.5, 24.6) against firmware:
/// STS writes TWCR in its second cycle and LDS reads in its second (Data Memory Access Times, Figure 8-4). OUT and IN do not
/// reach the TWI's registers (0xB8 to 0xBD, extended I/O). Each case is read at the cycle before, the cycle of and the cycle
/// after. Fifth datasheet audit.
/// </summary>
[TestFixture]
public class TwiFirmwareCycleFifthPass
{
	const int TWSR = 0xb9, TWDR = 0xbb, TWCR = 0xbc;
	const int TWINT = 0x80, TWSTA = 0x20, TWEN = 0x04;

	static ushort Ldi (int d, int k) => (ushort)(0xE000 | ((k & 0xF0) << 4) | ((d - 16) << 4) | (k & 0x0F));
	static ushort[] Lds (int d, int a) => [(ushort)(0x9000 | (d << 4)), (ushort)a];
	static ushort[] Sts (int a, int r) => [(ushort)(0x9200 | (r << 4)), (ushort)a];

	sealed class Acks (Func<TwiPeripheral> twi) : ITwiEventHandler
	{
		public void Start (bool repeated) => twi ().CompleteStart ();
		public void Stop () => twi ().CompleteStop ();
		public void ConnectToSlave (byte address, bool write) => twi ().CompleteConnect (true);
		public void WriteByte (byte data) => twi ().CompleteWrite (true);
		public void ReadByte (bool ack) => twi ().CompleteRead (0x5A);
	}

	// LDI r17, TWINT|TWSTA|TWEN and LDI r18, TWINT|TWEN (cycles 0, 1); STS TWCR, r17 (cycles 2-3, writes in 3); NOPs; then each access (read: LDS r16..;
	// write: STS of r18) placed so that its second cycle is the cycle given; a NOP sled after it
	sealed class Run
	{
		public readonly AvrCpu Cpu;
		readonly NativeLutDecoder _decoder = new ();

		public Run (bool mega2560, bool pins, params (int At, bool Write, int Address, int Reg)[] accesses)
		{
			var words = new List<ushort> { Ldi (17, TWINT | TWSTA | TWEN), Ldi (18, TWINT | TWEN) };
			words.AddRange (Sts (TWCR, 17));
			var cycle = 4; // the next instruction begins in cycle 4
			foreach (var (at, write, address, reg) in accesses) {
				Assert.That (at - 1, Is.GreaterThanOrEqualTo (cycle), "access placed too early");
				for (; cycle < at - 1; cycle++) words.Add (0x0000);
				words.AddRange (write ? Sts (address, reg) : Lds (reg, address));
				cycle += 2;
			}
			var flash = new ushort[16384];
			words.CopyTo (flash);
			Cpu = new AvrCpu (flash, 8192);
			var port = new GpioPort (Cpu, mega2560 ? GpioPort.Mega2560PortDConfig : GpioPort.PortCConfig);
			var config = mega2560 ? TwiPeripheral.Mega2560TwiConfig : TwiPeripheral.TwiConfig;
			var twi = new TwiPeripheral (Cpu, config, 16_000_000);
			if (pins) {
				port.SetPinValue (config.SdaPin, true);
				port.SetPinValue (config.SclPin, true);
			} else {
				twi.EventHandler = new Acks (() => twi);
			}
		}

		public byte R (int r) => Cpu.Mmio.Data[r];

		public Run To (ulong cycle)
		{
			while (Cpu.Cycles < cycle) {
				_decoder.Decode (Cpu);
				Cpu.Tick ();
			}
			return this;
		}
	}

	// The first cycle in which an LDS of TWCR sees TWINT set: the cycle the START's TWINT rises
	static int TwintCycle (bool mega2560, bool pins)
	{
		int lo = 4, hi = 4000;
		Assert.That (new Run (mega2560, pins, (hi, false, TWCR, 16)).To ((ulong)hi + 4).R (16) & TWINT, Is.EqualTo (TWINT), "TWINT rose");
		while (lo < hi) {
			var mid = (lo + hi) / 2;
			if ((new Run (mega2560, pins, (mid, false, TWCR, 16)).To ((ulong)mid + 4).R (16) & TWINT) != 0) hi = mid; else lo = mid + 1;
		}
		return lo;
	}

	[TestCase (false, false, Description = "ATmega328P, byte path")]
	[TestCase (false, true, Description = "ATmega328P, SDA and SCL")]
	[TestCase (true, false, Description = "ATmega2560, byte path")]
	[TestCase (true, true, Description = "ATmega2560, SDA and SCL (PD1, PD0)")]
	public void TwsrUpdatedInTheCycleAfterTwint (bool mega2560, bool pins)
	{
		// 22.5.5 Control Unit: "the TWI Interrupt Flag (TWINT) is asserted. In the next clock cycle, the TWI Status Register (TWSR)
		// is updated with a status code identifying the event"
		var t = TwintCycle (mega2560, pins);
		var before = new Run (mega2560, pins, (t - 1, false, TWCR, 16), (t + 3, false, TWSR, 19)).To ((ulong)t + 8);
		var twcrOn = new Run (mega2560, pins, (t, false, TWCR, 16)).To ((ulong)t + 4);
		var twsrBefore = new Run (mega2560, pins, (t - 1, false, TWSR, 16)).To ((ulong)t + 4);
		var twsrOn = new Run (mega2560, pins, (t, false, TWSR, 16)).To ((ulong)t + 4);
		var twsrAfter = new Run (mega2560, pins, (t + 1, false, TWSR, 16)).To ((ulong)t + 4);

		Assert.Multiple (() => {
			Assert.That ((before.R (16) & TWINT, twcrOn.R (16) & TWINT), Is.EqualTo ((0, TWINT)), "TWINT by LDS in the cycle before and the cycle of");
			Assert.That (twsrBefore.R (16) & 0xf8, Is.EqualTo (0xf8), "TWSR in the cycle before TWINT");
			Assert.That (twsrOn.R (16) & 0xf8, Is.EqualTo (0xf8), "TWSR in the cycle TWINT is asserted: not yet updated");
			Assert.That (twsrAfter.R (16) & 0xf8, Is.EqualTo (0x08), "TWSR in the next clock cycle: START transmitted");
			Assert.That (before.R (19) & 0xf8, Is.EqualTo (0x08), "and from then on");
		});
	}

	[TestCase (false, Description = "ATmega328P, byte path")]
	[TestCase (true, Description = "ATmega2560, byte path")]
	public void TwintClearedAndTwsrF8FromTheLandingOfTheStsWrite (bool mega2560)
	{
		// 22.6: "Writing a one to TWINT clears the flag"; 22.5.5: "The TWSR only contains relevant status information when the TWI
		// Interrupt Flag is asserted. At all other times, the TWSR contains a special status code". STS TWCR (TWINT | TWEN) writing
		// in cycle w lands at the end of w: the first LDS after it, reading in w + 2, sees TWINT clear and 0xF8; the LDS before it,
		// reading in w - 2, sees TWINT and 0x08
		var t = TwintCycle (mega2560, false);
		var w = t + 4;
		var before = new Run (mega2560, false, (w - 2, false, TWCR, 16), (w, true, TWCR, 18)).To ((ulong)w + 4);
		var beforeSr = new Run (mega2560, false, (w - 2, false, TWSR, 16), (w, true, TWCR, 18)).To ((ulong)w + 4);
		var after = new Run (mega2560, false, (w, true, TWCR, 18), (w + 2, false, TWCR, 16)).To ((ulong)w + 6);
		var afterSr = new Run (mega2560, false, (w, true, TWCR, 18), (w + 2, false, TWSR, 16)).To ((ulong)w + 6);

		Assert.Multiple (() => {
			Assert.That ((before.R (16) & TWINT, beforeSr.R (16) & 0xf8), Is.EqualTo ((TWINT, 0x08)), "before the write");
			Assert.That ((after.R (16) & TWINT, afterSr.R (16) & 0xf8), Is.EqualTo ((0, 0xf8)), "after it");
		});
	}

	[TestCase (false, Description = "ATmega328P: SDA PC4")]
	[TestCase (true, Description = "ATmega2560: SDA PD1")]
	public void StartBeginsAtTheLandingOfTheStsWrite (bool mega2560)
	{
		// 22.6 step 1: "Immediately after the application has cleared TWINT, the TWI will initiate transmission of the START
		// condition". STS TWCR writes in cycle 3 (LDI, LDI, then STS in cycles 2 and 3): SDA falls at its landing, the start of
		// cycle 4
		var run = new Run (mega2560, true);
		var port = run.Cpu.GpioByPort.Values.First ();
		var sda = mega2560 ? 1 : 4;
		var falls = new List<ulong> ();
		port.AddPinInputListener ((byte)sda, l => { if (!l) falls.Add (run.Cpu.EventCycle); });
		run.To (60);
		Assert.That (falls, Is.EqualTo (new[] { 4UL }));
	}
}
