using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATtiny24/44/84 14.5.1 USIDR: "If a serial clock occurs at the same cycle the register is written, the register will
/// contain the value written and no shift is performed", on the ATtiny84's USI (USCK on PA4, DI on PA6).
/// </summary>
[TestFixture]
public class Audit4UsiAttiny84UsidrWrite : AvrTestBase
{
	const int USIDR = 0x2f;
	const byte DI = 6;
	const byte USCK = 4;

	private GpioPort _portA = null!;

	protected override void SetupPeripherals ()
	{
		_portA = new GpioPort (Cpu, new GpioPortConfig (pin: 0x39, ddr: 0x3a, port: 0x3b));
	}

	[TestCase (3UL, 0xa5, Description = "ATtiny84 14.5.1: an edge before OUT USIDR lands: the write replaces the shifted value")]
	[TestCase (4UL, 0xa5, Description = "ATtiny84 14.5.1: the edge on the cycle OUT USIDR writes: the value written, no shift")]
	[TestCase (5UL, 0x4a, Description = "ATtiny84 14.5.1: the next edge shifts the value written")]
	public void Out_And_An_External_Edge (ulong edge, int usidr)
	{
		_ = new UsiPeripheral (Cpu, UsiPeripheral.AttinyX4UsiConfig);
		_portA.SetPinValue (DI, false);
		_portA.SetPinValue (USCK, false);
		_portA.SetPinValue (USCK, true, edge);
		var program = new AsmProgram (@"
        LDI r16, 0x08   ; USICS1: external clock, positive edge
        LDI r17, 0xa5
        OUT 0x0d, r16
        OUT 0x0f, r17
        NOP
        NOP
        NOP
").Compile ();
		Cpu.LoadProgram (program.Program);
		new TestProgramRunner (Cpu, _ => { }).RunInstructions (7);
		Assert.That (Cpu.Mmio.Data[USIDR], Is.EqualTo (usidr));
	}
}
