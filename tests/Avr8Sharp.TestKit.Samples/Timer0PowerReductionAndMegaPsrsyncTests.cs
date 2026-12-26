using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Timer/Counter0 statements that need a preset's PRR or its own timers: PRTIM0 of the ATmega328P (15.2) and the
/// PSRSYNC reset of Timer/Counter0 and 1 on the ATmega2560 (18.4.1). Registers are written from the host and the
/// clock is stepped without running firmware.
/// </summary>
[TestFixture]
public class Timer0PowerReductionAndMegaPsrsyncTests
{
	private static void Step (AVR8Sharp.Core.Cpu cpu, int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			cpu.Cycles++;
			cpu.Tick ();
		}
	}

	[Test (Description = "ATmega328P 15.2: \"The PRTIM0 bit in 'Minimizing Power Consumption' on page 51 must be written to " +
	                     "zero to enable Timer/Counter0 module\": with PRR bit 5 set a running Timer0 stands still, cleared it " +
	                     "goes on from the count it had")]
	public void Prtim0StopsTimer0OnTheUno ()
	{
		var uno = new ArduinoUnoSimulation ();
		var cpu = uno.Cpu;
		cpu.WriteData (0x45, 1);                  // TCCR0B: clk/1
		Step (cpu, 50);
		var before = cpu.ReadData (0x46);
		Assert.That (before, Is.Not.Zero, "running");
		cpu.WriteData (0x64, 1 << 5);             // PRR: PRTIM0
		Step (cpu, 1000);
		cpu.WriteData (0x64, 0);
		Assert.That (cpu.ReadData (0x46), Is.InRange (before, before + 2), "stood still while PRTIM0 was set");
		Step (cpu, 20);
		Assert.That (cpu.ReadData (0x46), Is.InRange (before + 19, before + 22), "counting again");
	}

	[TestCase (0x45, 0x46, TestName = "PsrsyncResetsTimer0PrescalerOnTheMega")]
	[TestCase (0x81, 0x84, TestName = "PsrsyncResetsTimer1PrescalerOnTheMega")]
	[Description ("ATmega2560 18.4.1 PSRSYNC: \"When this bit is one, Timer/Counter0, Timer/Counter1, Timer/Counter3, Timer/Counter4 " +
	              "and Timer/Counter5 prescaler will be Reset\" (3, 4 and 5 have their own tests)")]
	public void PsrsyncResetsThePrescalerOfTimers0And1 (int tccrb, int tcnt)
	{
		var mega = new ArduinoMegaSimulation ();
		var cpu = mega.Cpu;
		var start = cpu.Cycles;
		cpu.WriteData ((ushort)tccrb, 3);         // clk/64
		Step (cpu, 100 - (int)(start % 64));
		cpu.WriteData (0x43, 1);                  // PSRSYNC
		var before = cpu.ReadData ((ushort)tcnt);
		Step (cpu, 63);
		Assert.That (cpu.ReadData ((ushort)tcnt), Is.EqualTo (before), "no count until 64 cycles after the reset");
		Step (cpu, 1);
		Assert.That (cpu.ReadData ((ushort)tcnt), Is.EqualTo (before + 1));
	}
}
