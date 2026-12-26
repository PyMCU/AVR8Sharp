using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P 22.5.5 Control Unit, ATmega2560 24.5.5: "When an event requiring the attention of the application occurs on the TWI
/// bus, the TWI Interrupt Flag (TWINT) is asserted. In the next clock cycle, the TWI Status Register (TWSR) is updated with a
/// status code identifying the event." For the slave statuses, raised by SCL edges of another master: the host dates every edge of
/// the frame ahead of the CPU (GpioPort.SetPinValue with a cycle), and the firmware reads TWCR and TWSR by LDS (second cycle) at
/// the cycle before, of and after TWINT. Fifth datasheet audit.
/// </summary>
[TestFixture]
public class TwiSlaveStatusCycleFifthPass
{
	const int TWSR = 0xb9, TWAR = 0xba, TWCR = 0xbc;
	const int TWINT = 0x80, TWEA = 0x40, TWEN = 0x04;
	const ulong Begin = 100;

	static ushort[] Lds (int d, int a) => [(ushort)(0x9000 | (d << 4)), (ushort)a];

	// The host's side of the frame: START, then the bytes, bit by bit (SDA set while SCL is low, SCL high for 4 cycles of 8),
	// the acknowledge bit left to the slave; `stop` ends with a STOP. Returns the cycle of the SCL fall that ends each byte's ACK.
	static List<ulong> Frame (GpioPort port, byte sda, byte scl, byte[] bytes, bool stop, out ulong stopAt)
	{
		var t = Begin;
		port.SetPinValue (sda, false, t);
		port.SetPinValue (scl, false, t += 4);
		var ackFalls = new List<ulong> ();
		foreach (var b in bytes) {
			for (var bit = 0; bit < 9; bit++) {
				var level = bit == 8 || ((b << bit) & 0x80) != 0;
				port.SetPinValue (sda, level, t += 2);
				port.SetPinValue (scl, true, t += 2);
				port.SetPinValue (scl, false, t += 4);
			}
			ackFalls.Add (t);
			t += 40; // room for the firmware; the slave holds SCL low until TWINT is written, which nobody does here
		}
		stopAt = 0;
		if (stop) {
			port.SetPinValue (sda, false, t += 2);
			port.SetPinValue (scl, true, t += 2);
			port.SetPinValue (sda, true, stopAt = t + 4);
		}
		return ackFalls;
	}

	sealed class Run
	{
		public readonly AvrCpu Cpu;
		public readonly List<ulong> AckFalls;
		readonly NativeLutDecoder _decoder = new ();

		// LDS r16 from `address` with its second cycle on `at`; NOPs elsewhere
		public Run (bool mega2560, int at, int address, byte[] bytes)
		{
			var words = new List<ushort> ();
			for (var i = 0; i < at - 1; i++) words.Add (0x0000);
			words.AddRange (Lds (16, address));
			var flash = new ushort[16384];
			words.CopyTo (flash);
			Cpu = new AvrCpu (flash, 8192);
			var port = new GpioPort (Cpu, mega2560 ? GpioPort.Mega2560PortDConfig : GpioPort.PortCConfig);
			var config = mega2560 ? TwiPeripheral.Mega2560TwiConfig : TwiPeripheral.TwiConfig;
			_ = new TwiPeripheral (Cpu, config, 16_000_000);
			port.SetPinValue (config.SdaPin, true);
			port.SetPinValue (config.SclPin, true);
			Cpu.WriteData (TWAR, 0x84);
			Cpu.WriteData (TWCR, TWEN | TWEA);
			AckFalls = Frame (port, config.SdaPin, config.SclPin, bytes, false, out _);
		}

		public byte R16 => Cpu.Mmio.Data[16];

		public Run To (ulong cycle)
		{
			while (Cpu.Cycles < cycle) {
				_decoder.Decode (Cpu);
				Cpu.Tick ();
			}
			return this;
		}
	}

	[TestCase (false, Description = "ATmega328P: own SLA+W 0x84 on PC4/PC5, 0x60 at the SCL fall after the acknowledge")]
	[TestCase (true, Description = "ATmega2560: the same on PD1/PD0")]
	public void OwnSlaWStatus_TwsrTheCycleAfterTwint (bool mega2560)
	{
		var bytes = new byte[] { 0x84 };
		var t = (int)new Run (mega2560, 2, TWCR, bytes).AckFalls[0];
		var twcr = new Func<int, int> (at => new Run (mega2560, at, TWCR, bytes).To ((ulong)at + 4).R16);
		var twsr = new Func<int, int> (at => new Run (mega2560, at, TWSR, bytes).To ((ulong)at + 4).R16 & 0xf8);

		Assert.Multiple (() => {
			Assert.That ((twcr (t - 1) & TWINT, twcr (t) & TWINT), Is.EqualTo ((0, TWINT)), "TWINT rises on the dated SCL fall's own cycle");
			Assert.That ((twsr (t - 1), twsr (t), twsr (t + 1)), Is.EqualTo ((0xf8, 0xf8, 0x60)), "TWSR 0xF8 before and in the TWINT cycle, 0x60 the next");
		});
	}

	[TestCase (false, Description = "ATmega328P: STOP after a received byte (0x80 answered by the host's TWINT write): 0xA0 on the SDA rise")]
	[TestCase (true, Description = "ATmega2560: the same")]
	public void StopStatus_TwsrTheCycleAfterTwint (bool mega2560)
	{
		// 0xA0 needs the slave addressed and SCL released: the host plays the firmware's TWINT writes between instructions, then
		// the STOP's SDA rise is dated ahead of the CPU and read by LDS
		(AvrCpu Cpu, ulong Stop) Make (int at, int address)
		{
			var words = new List<ushort> ();
			for (var i = 0; i < at - 1; i++) words.Add (0x0000);
			words.AddRange (Lds (16, address));
			var flash = new ushort[16384];
			words.CopyTo (flash);
			var cpu = new AvrCpu (flash, 8192);
			var port = new GpioPort (cpu, mega2560 ? GpioPort.Mega2560PortDConfig : GpioPort.PortCConfig);
			var config = mega2560 ? TwiPeripheral.Mega2560TwiConfig : TwiPeripheral.TwiConfig;
			_ = new TwiPeripheral (cpu, config, 16_000_000);
			port.SetPinValue (config.SdaPin, true);
			port.SetPinValue (config.SclPin, true);
			cpu.WriteData (TWAR, 0x84);
			cpu.WriteData (TWCR, TWEN | TWEA);
			var falls = Frame (port, config.SdaPin, config.SclPin, [0x84, 0x11], true, out var stop);
			var dec = new NativeLutDecoder ();
			var answered = 0;
			while (cpu.Cycles < (ulong)at + 4) {
				dec.Decode (cpu);
				cpu.Tick ();
				// the firmware's answer to 0x60 and 0x80, written a few cycles after each, well before the next edge
				if (answered < 2 && cpu.Cycles >= falls[answered] + 4) {
					Assert.That (cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo (answered == 0 ? 0x60 : 0x80));
					cpu.WriteData (TWCR, TWINT | TWEN | TWEA);
					answered++;
				}
			}
			return (cpu, stop);
		}

		var t = (int)Make (2, TWCR).Stop;
		int Twcr (int at) => Make (at, TWCR).Cpu.Mmio.Data[16];
		int Twsr (int at) => Make (at, TWSR).Cpu.Mmio.Data[16] & 0xf8;

		Assert.Multiple (() => {
			Assert.That ((Twcr (t - 1) & TWINT, Twcr (t) & TWINT), Is.EqualTo ((0, TWINT)), "TWINT rises on the dated STOP's own cycle");
			Assert.That ((Twsr (t - 1), Twsr (t), Twsr (t + 1)), Is.EqualTo ((0xf8, 0xf8, 0xa0)), "TWSR 0xF8 before and in the TWINT cycle, 0xA0 the next");
		});
	}
}
