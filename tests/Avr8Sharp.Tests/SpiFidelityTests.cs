using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

[TestFixture]
public class SpiFidelity : AvrTestBase
{
	const int SPCR = 0x4c;
	const int SPSR = 0x4d;
	const int SPDR = 0x4e;

	const int MSTR = 0x10;
	const int SPE = 0x40;
	const int WCOL = 0x40;
	const int SPIF = 0x80;

	SpiPeripheral _spi;
	int _transfers;

	protected override void SetupPeripherals ()
	{
		_spi = new SpiPeripheral (Cpu, SpiPeripheral.SpiConfig, 16_000_000);
		_transfers = 0;
		_spi.OnTransfer = b => { _transfers++; return b ^ 0xff; };
		Cpu.WriteData (SPCR, SPE | MSTR);
	}

	void FinishTransfer ()
	{
		Cpu.Cycles += (ulong)_spi.TransferCycles;
		Cpu.Tick ();
	}

	[Test (Description = "Master: writing SPDR without reading SPSR first leaves SPIF set")]
	public void MasterSpdrWriteAloneKeepsSpif ()
	{
		Cpu.WriteData (SPDR, 0x01);
		FinishTransfer ();
		Cpu.WriteData (SPDR, 0x02);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF));
			Assert.That (_transfers, Is.EqualTo (2), "the write still starts a transfer");
		});
	}

	[Test (Description = "Master: reading SPSR with SPIF set and then writing SPDR clears SPIF")]
	public void MasterSpsrReadThenSpdrWriteClearsSpif ()
	{
		Cpu.WriteData (SPDR, 0x01);
		FinishTransfer ();
		Cpu.ReadData (SPSR);
		Cpu.WriteData (SPDR, 0x02);
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.Zero);
	}

	[Test (Description = "Master: WCOL stays set until SPSR is read with WCOL set and then SPDR is accessed")]
	public void MasterWcolNeedsTheStatusRead ()
	{
		Cpu.WriteData (SPDR, 0x01);
		Cpu.WriteData (SPDR, 0x02); // collision
		FinishTransfer ();
		Cpu.WriteData (SPDR, 0x03);
		Assert.That (Cpu.Mmio.Data[SPSR] & WCOL, Is.EqualTo (WCOL), "no SPSR read came before that write");

		Cpu.ReadData (SPSR);
		Cpu.ReadData (SPDR);
		Assert.That (Cpu.Mmio.Data[SPSR] & (WCOL | SPIF), Is.Zero, "WCOL and SPIF are cleared together");
	}

	[Test (Description = "Clearing SPE during a transfer aborts it: no SPIF and no received byte")]
	public void ClearingSpeAbortsTransfer ()
	{
		Cpu.Mmio.Data[SPDR] = 0x55;
		Cpu.WriteData (SPDR, 0x01);
		Cpu.Cycles += 10;
		Cpu.Tick ();
		Cpu.WriteData (SPCR, MSTR);
		FinishTransfer ();
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.Zero);
			Assert.That (Cpu.Mmio.Data[SPDR], Is.EqualTo (0x55), "the receive buffer keeps the byte received before");
		});

		// Enabled again, the SPI is idle: the next write starts a transfer instead of colliding
		Cpu.WriteData (SPCR, SPE | MSTR);
		Cpu.WriteData (SPDR, 0x0f);
		FinishTransfer ();
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[SPSR] & (SPIF | WCOL), Is.EqualTo (SPIF));
			Assert.That (Cpu.Mmio.Data[SPDR], Is.EqualTo (0xf0));
		});
	}
}
