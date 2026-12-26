using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

[TestFixture]
public class ClockFidelity : AvrTestBase
{
	const int CLKPR = 0x61;
	const int TINY_CLKPR = 0x46;
	const int CLKPCE = 128;

	readonly List<uint> _changes = [];

	protected override void SetupPeripherals ()
	{
		_changes.Clear ();
		Clock.FrequencyChanged += _changes.Add;
	}

	[Test (Description = "A CLKPR change raises FrequencyChanged with the new CPU frequency")]
	public void ClkprRaisesFrequencyChanged ()
	{
		Cpu.WriteData (CLKPR, CLKPCE);
		Cpu.WriteData (CLKPR, 3);
		Cpu.Cycles += 2; Cpu.Tick (); // the new division is active from the end of the cycle after the write
		Cpu.WriteData (CLKPR, CLKPCE);
		Cpu.WriteData (CLKPR, 3); // same factor: no change
		Cpu.Cycles += 2; Cpu.Tick (); // the new division is active from the end of the cycle after the write
		Assert.That (_changes, Is.EqualTo (new uint[] { 2_000_000 }));
	}

	[Test (Description = "ATmega328P 9.12.2 CLKPR: \"CLKPCE is cleared by hardware four cycles after it is written or when CLKPS bits are written\": it reads one while CLKPS can still be written")]
	public void ClkpceReadsOneForItsFourCycles ()
	{
		Cpu.WriteData (CLKPR, CLKPCE);
		PassCycles (4);
		var lastCycle = Cpu.ReadData (CLKPR);
		PassCycles (1);
		var cleared = Cpu.ReadData (CLKPR);
		Cpu.WriteData (CLKPR, CLKPCE);
		Cpu.WriteData (CLKPR, 3);
		Cpu.Cycles += 2; Cpu.Tick (); // the new division is active from the end of the cycle after the write
		Assert.Multiple (() => {
			Assert.That (lastCycle, Is.EqualTo (CLKPCE));
			Assert.That (cleared, Is.Zero, "cleared four cycles after the write");
			Assert.That (Cpu.ReadData (CLKPR), Is.EqualTo (3), "cleared by the CLKPS write");
		});
	}

	[Test (Description = "ATmega328P 9.12.2 CLKPR: \"Rewriting the CLKPCE bit within this time-out period does neither extend the time-out period, nor clear the CLKPCE bit\"")]
	public void RewritingClkpceChangesNothing ()
	{
		Cpu.WriteData (CLKPR, CLKPCE);
		PassCycles (2);
		Cpu.WriteData (CLKPR, CLKPCE);
		var afterRewrite = Cpu.ReadData (CLKPR);
		Cpu.WriteData (CLKPR, 3);
		PassCycles (2); // the new division is active from the end of the cycle after the write
		var divided = Clock.Frequency;
		Cpu.WriteData (CLKPR, CLKPCE);
		PassCycles (3);
		Cpu.WriteData (CLKPR, CLKPCE);
		PassCycles (2);
		Cpu.WriteData (CLKPR, 0);
		Assert.Multiple (() => {
			Assert.That (afterRewrite, Is.EqualTo (CLKPCE), "the rewrite neither clears CLKPCE nor selects factor 1");
			Assert.That (divided, Is.EqualTo (2_000_000), "the CLKPS write after the rewrite takes effect");
			Assert.That (Clock.Frequency, Is.EqualTo (2_000_000), "the rewrite did not extend the window");
		});
	}

	[Test (Description = "A reset returns CLKPR to division factor 1 and raises FrequencyChanged")]
	public void ResetRaisesFrequencyChanged ()
	{
		Cpu.WriteData (CLKPR, CLKPCE);
		Cpu.WriteData (CLKPR, 1);
		Cpu.Cycles += 2; Cpu.Tick (); // the new division is active from the end of the cycle after the write
		Cpu.Reset ();
		Assert.Multiple (() => {
			Assert.That (Clock.Frequency, Is.EqualTo (16_000_000));
			Assert.That (_changes, Is.EqualTo (new uint[] { 8_000_000, 16_000_000 }));
		});
	}

	[Test (Description = "The base frequency can change after the peripherals exist; the prescaler still applies")]
	public void BaseFrequencyIsSettable ()
	{
		Cpu.WriteData (CLKPR, CLKPCE);
		Cpu.WriteData (CLKPR, 1);
		Cpu.Cycles += 2; Cpu.Tick (); // the new division is active from the end of the cycle after the write
		Cpu.Cycles = 8_000_002; // 1 s at 8 MHz after the two cycles at 16 MHz
		Clock.BaseFrequency = 8_000_000;
		Assert.Multiple (() => {
			Assert.That (Clock.BaseFrequency, Is.EqualTo (8_000_000));
			Assert.That (Clock.Frequency, Is.EqualTo (4_000_000));
			Assert.That (_changes, Is.EqualTo (new uint[] { 8_000_000, 4_000_000 }));
			Assert.That (Clock.TimeMillis, Is.EqualTo (1000), "the time elapsed so far is kept");
		});
		Assert.Throws<ArgumentOutOfRangeException> (() => Clock.BaseFrequency = 0);
	}

	[Test (Description = "CKDIV8 programmed: CLKPR resets to 0011, division factor 8")]
	public void Ckdiv8ResetsToDivideByEight ()
	{
		Assert.That (Clock.Ckdiv8, Is.False, "unprogrammed by default");
		Clock.Ckdiv8 = true;
		Assert.Multiple (() => {
			Assert.That (Clock.Frequency, Is.EqualTo (2_000_000));
			Assert.That (Cpu.ReadData (CLKPR), Is.EqualTo (3));
		});

		Cpu.WriteData (CLKPR, CLKPCE);
		Cpu.WriteData (CLKPR, 0);
		Cpu.Cycles += 2; Cpu.Tick (); // the new division is active from the end of the cycle after the write
		Assert.That (Clock.Frequency, Is.EqualTo (16_000_000), "any factor can be written");

		Cpu.Reset ();
		Assert.Multiple (() => {
			Assert.That (Clock.Frequency, Is.EqualTo (2_000_000));
			Assert.That (Cpu.ReadData (CLKPR), Is.EqualTo (3));
		});
	}

	[Test (Description = "ATtiny CLKPR is at data address 0x46")]
	public void AttinyClkpr ()
	{
		Assert.That (ClockPeripheral.AttinyClockConfig.CLKPR, Is.EqualTo (TINY_CLKPR));
		var clock = new ClockPeripheral (Cpu, 8_000_000, ClockPeripheral.AttinyClockConfig);
		Cpu.WriteData (TINY_CLKPR, CLKPCE);
		Cpu.WriteData (TINY_CLKPR, 3);
		Cpu.Cycles += 2; Cpu.Tick (); // the new division is active from the end of the cycle after the write
		Assert.Multiple (() => {
			Assert.That (clock.Frequency, Is.EqualTo (1_000_000));
			Assert.That (Cpu.ReadData (TINY_CLKPR), Is.EqualTo (3));
		});
	}

	[Test (Description = "A machine built with AddClock: the runner's speed follows the prescaler")]
	public void BuilderClockSetsTheRunnerSpeed ()
	{
		var runner = AVR8Sharp.Core.AvrBuilder.Create ()
			.SetSpeed (16_000_000)
			.AddClock (ClockPeripheral.ClockConfig, out var clock)
			.Build ();

		runner.Cpu.WriteData (CLKPR, CLKPCE);
		runner.Cpu.WriteData (CLKPR, 1); // divide by 2
		runner.Cpu.Cycles += 2; runner.Cpu.Tick (); // the new division is active from the end of the cycle after the write

		Assert.Multiple (() => {
			Assert.That (clock.Frequency, Is.EqualTo (8_000_000));
			Assert.That (runner.Speed, Is.EqualTo (8_000_000));
		});
	}
}
