using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// USICLK, ATtiny25/45/85 15.5.4 (ATtiny24/44/84 14.5.4): "The output will change immediately when the clock
/// strobe is executed, i.e., during the same instruction cycle. The value shifted into the USI Data Register is
/// sampled the previous instruction cycle."
/// </summary>
[TestFixture]
public class UsiStrobeSampling : AvrTestBase
{
	const int USIDR = 0x2f;
	const int PINB = 0x36;
	const int DDRB = 0x37;
	const int PORTB = 0x38;
	const byte DI = 0;

	private GpioPort _portB = null!;

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, new GpioPortConfig (pin: PINB, ddr: DDRB, port: PORTB));
		_ = new UsiPeripheral (Cpu, UsiPeripheral.Attiny85UsiConfig);
	}

	private void Run (string strobe, int instructions)
	{
		// LDI at 0, five NOPs, the strobe from cycle 6
		var program = new AsmProgram ("        LDI r16, 0x02   ; USICLK, USICS = 00\n" +
			string.Concat (Enumerable.Repeat ("        NOP\n", 5)) + strobe + "        NOP\n        NOP\n").Compile ();
		Cpu.LoadProgram (program.Program);
		new TestProgramRunner (Cpu, _ => { }).RunInstructions (instructions);
	}

	[TestCase (4UL, 1, Description = "DI rose two cycles before the strobe: shifted in")]
	[TestCase (5UL, 1, Description = "DI rose one cycle before the strobe, the previous instruction cycle: shifted in")]
	[TestCase (6UL, 0, Description = "DI rose on the strobe's own cycle: not yet sampled")]
	public void Out_Usicr_Samples_The_Previous_Cycle (ulong rise, int bit)
	{
		_portB.SetPinValue (DI, false);
		_portB.SetPinValue (DI, true, rise);
		Run ("        OUT 0x0d, r16\n", 8);
		Assert.That (Cpu.Mmio.Data[USIDR], Is.EqualTo (bit));
	}

	[TestCase (5UL, 1, Description = "STS writes in its second cycle, 7: the previous one is 6, where DI is already high")]
	[TestCase (6UL, 1)]
	[TestCase (7UL, 0, Description = "DI rose in the cycle STS writes in")]
	public void Sts_Usicr_Samples_The_Cycle_Before_Its_Write (ulong rise, int bit)
	{
		_portB.SetPinValue (DI, false);
		_portB.SetPinValue (DI, true, rise);
		Run ("        STS 0x2d, r16\n", 8);
		Assert.That (Cpu.Mmio.Data[USIDR], Is.EqualTo (bit));
	}

	[Test (Description = "DI falling: the strobe on the cycle of the fall still takes the one")]
	public void A_Fall_On_The_Strobe_Cycle_Is_Not_Seen ()
	{
		_portB.SetPinValue (DI, true);
		_portB.SetPinValue (DI, false, 6);
		Run ("        OUT 0x0d, r16\n", 8);
		Assert.That (Cpu.Mmio.Data[USIDR], Is.EqualTo (1));
	}
}
