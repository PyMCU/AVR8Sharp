using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// TWSR between states (ATmega328P datasheet, Control Unit): "The TWSR only contains relevant status information when
/// the TWI Interrupt Flag is asserted. At all other times, the TWSR contains a special status code indicating that no
/// relevant status information is available"; Miscellaneous States: "0xF8 ... No relevant state information
/// available; TWINT = 0".
/// </summary>
[TestFixture]
public class TwiStatusBetweenStates : AvrTestBase
{
	const int TWSR = 0xb9;
	const int TWAR = 0xba;
	const int TWDR = 0xbb;
	const int TWCR = 0xbc;
	const int TWEN = 0x04;
	const int TWEA = 0x40;
	const int TWSTA = 0x20;
	const int TWINT = 0x80;

	private TwiPeripheral _twi = null!;

	protected override void SetupPeripherals ()
	{
		_twi = new TwiPeripheral (Cpu, TwiPeripheral.TwiConfig, 16_000_000);
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	[Test (Description = "Master: 0xF8 while the address is on the bus, the prescaler bits kept (from the datasheet audit of the serial chapters)")]
	public void TwsrReadsF8WhileTheAddressIsOnTheBus ()
	{
		Cpu.WriteData (TWSR, 0x01);
		Cpu.WriteData (TWCR, TWINT | TWSTA | TWEN);
		Run (200);
		Assert.That (Cpu.ReadData (TWSR), Is.EqualTo (0x08 | 0x01), "the START is sent");

		Cpu.WriteData (TWDR, 0x84);
		Cpu.WriteData (TWCR, TWINT | TWEN); // SLA+W goes out
		Run (20);
		Assert.That (Cpu.ReadData (TWCR) & TWINT, Is.Zero, "the address is still on the bus");
		Assert.That (Cpu.ReadData (TWSR), Is.EqualTo (0xf8 | 0x01), "no relevant status while TWINT is clear");
		Assert.That (_twi.Status, Is.EqualTo (0xf8), "a host reads what the firmware reads");
		Run (2000);
		Assert.That (Cpu.ReadData (TWSR) & 0xf8, Is.EqualTo (0x20), "SLA+W sent, NACK: the next status with TWINT");
	}

	[Test (Description = "Slave: 0x60, then 0xF8 from the TWINT write until the data byte raises 0x80")]
	public void SlaveBetweenStates ()
	{
		Cpu.WriteData (TWAR, 0x84);
		Cpu.WriteData (TWCR, TWEN | TWEA);
		Assert.That (_twi.SimulateIncomingAddress (0x42, true), Is.True);
		Assert.That (_twi.Status, Is.EqualTo (0x60));
		Cpu.WriteData (TWCR, TWINT | TWEN | TWEA);
		Assert.That (_twi.Status, Is.EqualTo (0xf8));
		Assert.That (_twi.SimulateIncomingData (0x11), Is.True, "still addressed as a receiver");
		Assert.That (_twi.Status, Is.EqualTo (0x80));
	}
}
