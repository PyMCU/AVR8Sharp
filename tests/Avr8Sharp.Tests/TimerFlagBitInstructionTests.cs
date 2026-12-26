using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// SBI and CBI on a timer's TIFR: "Some of the Status Flags are cleared by writing a logical one to them. Note that,
/// unlike most other AVRs, the CBI and SBI instructions will only operate on the specified bit, and can therefore be
/// used on registers containing such Status Flags. The CBI and SBI instructions work with registers 0x00 to 0x1F
/// only" (ATmega328P datasheet 8.5, I/O Memory). TIFR0 to TIFR2 of the ATmega328P (I/O 0x15 to 0x17), TIFR0 to TIFR5
/// of the ATmega2560 and TIFR1 of the ATtiny24/44/84 (I/O 0x0B) are in reach.
/// </summary>
[TestFixture]
public class TimerFlagBitInstructions : AvrTestBase
{
	const int TIFR1 = 0x36;
	const int TOV1 = 1 << 0;
	const int OCF1A = 1 << 1;
	const int OCF1B = 1 << 2;

	protected override void SetupPeripherals ()
	{
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer1Config);
	}

	private void Run (string instruction)
	{
		var program = new AsmProgram (instruction + "\nbreak").Compile ();
		Cpu.LoadProgram (program.Program);
		new TestProgramRunner (Cpu).RunInstructions (1);
	}

	[Test (Description = "SBI TIFR1, OCF1A clears OCF1A and leaves TOV1 and OCF1B set")]
	public void SbiClearsOnlyItsFlag ()
	{
		Cpu.Mmio.Data[TIFR1] = TOV1 | OCF1A | OCF1B;
		Run ("sbi 0x16, 1");
		Assert.That (Cpu.Mmio.Data[TIFR1], Is.EqualTo (TOV1 | OCF1B));
	}

	[Test (Description = "CBI TIFR1, OCF1A clears no flag")]
	public void CbiClearsNothing ()
	{
		Cpu.Mmio.Data[TIFR1] = TOV1 | OCF1A | OCF1B;
		Run ("cbi 0x16, 1");
		Assert.That (Cpu.Mmio.Data[TIFR1], Is.EqualTo (TOV1 | OCF1A | OCF1B));
	}

	[Test (Description = "OUT TIFR1 still clears every flag written as one")]
	public void OutClearsTheFlagsWrittenAsOne ()
	{
		Cpu.Mmio.Data[TIFR1] = TOV1 | OCF1A | OCF1B;
		Cpu.Mmio.Data[16] = TOV1 | OCF1B;
		Run ("out 0x16, r16");
		Assert.That (Cpu.Mmio.Data[TIFR1], Is.EqualTo (OCF1A));
	}
}
