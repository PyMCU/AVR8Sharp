using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Master Receiver status codes (ATmega328P datasheet): 0x50 "Data byte has been received; ACK has been returned",
/// 0x58 "Data byte has been received; NOT ACK has been returned". The status tells the acknowledge that went on the
/// bus, the one of the TWEA written with TWINT.
/// </summary>
[TestFixture]
public class TwiMasterReceiverAck : AvrTestBase
{
	const int TWSR = 0xb9;
	const int TWDR = 0xbb;
	const int TWCR = 0xbc;
	const int TWEN = 0x04;
	const int TWEA = 0x40;
	const int TWSTA = 0x20;
	const int TWINT = 0x80;

	private TwiPeripheral _twi = null!;

	private sealed class Slave (TwiPeripheral twi) : ITwiEventHandler
	{
		public bool? ReadAck;
		public void Start (bool repeated) => twi.CompleteStart ();
		public void Stop () => twi.CompleteStop ();
		public void ConnectToSlave (byte address, bool write) => twi.CompleteConnect (true);
		public void WriteByte (byte data) => twi.CompleteWrite (true);
		public void ReadByte (bool ack) => ReadAck = ack; // completed later by the test
	}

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

	[TestCase (true, 0x50)]
	[TestCase (false, 0x58)]
	public void StatusFollowsTheAcknowledgeSent (bool twea, int status)
	{
		var slave = new Slave (_twi);
		_twi.EventHandler = slave;
		Cpu.WriteData (TWCR, TWINT | TWSTA | TWEN);
		Run (100);
		Cpu.WriteData (TWDR, 0xA1);
		Cpu.WriteData (TWCR, TWINT | TWEN);
		Run (500);
		Assert.That (Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo (0x40));

		Cpu.WriteData (TWCR, (byte)(TWINT | TWEN | (twea ? TWEA : 0)));
		Run (10);
		Assert.That (slave.ReadAck, Is.EqualTo (twea));
		Cpu.WriteData (TWCR, (byte)(TWEN | (twea ? 0 : TWEA))); // TWEA flipped while the byte is on the bus
		_twi.CompleteRead (0x5A);
		Run (500);
		Assert.That (Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo (status));
	}
}
