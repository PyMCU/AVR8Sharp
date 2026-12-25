using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Cpu.Reset() drops every clock event. A peripheral that had one queued has to forget it
/// too, or it is left waiting for an event that never comes.
/// </summary>
[TestFixture]
public class CpuResetPeripherals
{
	private const ushort SPCR = 0x4c;
	private const ushort SPSR = 0x4d;
	private const ushort SPDR = 0x4e;
	private const byte SPE = 0x40;
	private const byte MSTR = 0x10;
	private const byte WCOL = 0x40;
	private const byte SPIF = 0x80;

	private const ushort TCCR0B = 0x45;
	private const ushort TCNT0 = 0x46;
	private const ushort TIFR0 = 0x35;
	private const byte CS00 = 1;

	[Test (Description = "An SPI transfer started after a reset runs, though the reset dropped the one in flight")]
	[Explicit ("Expected to fail until PR #30 makes Cpu.Reset() reset the SPI")]
	public void SpiTransfersAfterResetMidTransfer ()
	{
		var cpu = new AvrCpu (new ushort[0x400]);
		var spi = new SpiPeripheral (cpu, SpiPeripheral.SpiConfig, 16_000_000);
		cpu.WriteData (SPCR, SPE | MSTR);
		cpu.WriteData (SPDR, 0x55);
		cpu.Reset ();

		cpu.WriteData (SPCR, SPE | MSTR);
		cpu.WriteData (SPDR, 0xaa);
		Assert.That (cpu.Mmio.Data[SPSR] & WCOL, Is.Zero, "WCOL: the SPI still thinks the dropped transfer is running");

		cpu.Cycles += (ulong)spi.TransferCycles;
		cpu.Tick ();
		Assert.That (cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF), "SPIF after the transfer time");
	}

	[TestCase (false)]
	[TestCase (true)]
	[Explicit ("Expected to fail until PR #30 makes Cpu.Reset() reset the timers")]
	public void TimerRestartedAfterResetCountsLikeAtPowerOn (bool eager)
	{
		var reset = NewTimer0Cpu (eager);
		var fresh = NewTimer0Cpu (eager);

		// The reset CPU runs its timer for a while and is reset; time passes until the
		// firmware starts the timer again, at the same cycle as on the fresh CPU
		reset.WriteData (TCCR0B, CS00);
		for (var i = 0; i < 100; i++) Step (reset);
		reset.Reset ();
		Assert.That (reset.ReadData (TCCR0B), Is.Zero, "TCCR0B after the reset");
		reset.Cycles += 1000;
		reset.Tick ();
		fresh.Cycles = reset.Cycles;

		reset.WriteData (TCCR0B, CS00);
		fresh.WriteData (TCCR0B, CS00);
		for (var i = 0; i < 600; i++) {
			Step (reset);
			Step (fresh);
			Assert.That ((reset.ReadData (TCNT0), reset.Mmio.Data[TIFR0]), Is.EqualTo ((fresh.ReadData (TCNT0), fresh.Mmio.Data[TIFR0])),
				$"(TCNT0, TIFR0) {i + 1} cycles after the restart");
		}
	}

	private static AvrCpu NewTimer0Cpu (bool eager)
	{
		var cpu = new AvrCpu (new ushort[0x400]);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config) { EagerScheduling = eager };
		return cpu;
	}

	private static void Step (AvrCpu cpu)
	{
		cpu.Cycles++;
		cpu.Tick ();
	}
}
