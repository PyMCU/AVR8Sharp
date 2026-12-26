using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATtiny25/45/85 Table 15-1 (ATtiny24/44/84 Table 14-1), two-wire mode: "Pull-ups on the SDA and SCL port pin
/// are disabled in Two-wire mode."
/// </summary>
[TestFixture]
public class UsiTwoWirePullUps : AvrTestBase
{
	const int USICR = 0x2d;
	const int PINB = 0x36;
	const int DDRB = 0x37;
	const int PORTB = 0x38;
	const int USIWM0 = 1 << 4;
	const int USIWM1 = 1 << 5;
	const byte SDA = 0;
	const byte DO = 1;
	const byte SCL = 2;

	private GpioPort _portB = null!;

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, new GpioPortConfig (pin: PINB, ddr: DDRB, port: PORTB));
		_ = new UsiPeripheral (Cpu, UsiPeripheral.Attiny85UsiConfig);
	}

	private int Pins => Cpu.Mmio.Data[PINB];

	[TestCase (USIWM1, Description = "USIWM = 10")]
	[TestCase (USIWM1 | USIWM0, Description = "USIWM = 11")]
	public void Two_Wire_Mode_Disables_The_Pull_Ups_Of_Sda_And_Scl (int mode)
	{
		Cpu.WriteData (PORTB, 0x07);   // pull-ups on SDA, DO and SCL, all inputs
		Assert.That (Pins & 0x07, Is.EqualTo (0x07), "pulled up");

		Cpu.WriteData (USICR, (byte)mode);
		Assert.Multiple (() => {
			Assert.That (Pins & 0x07, Is.EqualTo (1 << DO), "SDA and SCL float, DO keeps its pull-up");
			Assert.That (_portB.GetPinState (SDA), Is.EqualTo (PinState.Input));
			Assert.That (_portB.GetPinState (SCL), Is.EqualTo (PinState.Input));
			Assert.That (_portB.GetPinState (DO), Is.EqualTo (PinState.InputPullup));
		});

		Cpu.WriteData (USICR, USIWM0);
		Assert.That (Pins & 0x07, Is.EqualTo (0x07), "three-wire mode: the pull-ups are back");
	}

	[Test (Description = "\"The SDA and SCL pin inputs is not affected by enabling this mode\": a line the outside drives still reads")]
	public void Driven_Lines_Still_Read ()
	{
		Cpu.WriteData (PORTB, 0x05);
		Cpu.WriteData (USICR, USIWM1);
		_portB.SetPinValue (SDA, true);
		_portB.SetPinValue (SCL, true);
		Assert.That (Pins & 0x05, Is.EqualTo (0x05));
	}
}
