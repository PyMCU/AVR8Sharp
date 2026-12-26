using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>A held reset runs the reset sequence at the assertion and again at the release: the ADC, the comparator and the USI come out as from one reset.</summary>
[TestFixture]
public class AnalogUsiDoubleReset
{
	const int Adck = 128;

	static AvrCpu NopCpu ()
	{
		var flash = new ushort[0x400];
		flash[^1] = 0xcfff;   // RJMP .-2
		return new AvrCpu (flash) { ResetDelayCycles = 1000 };
	}

	static void RunTo (AvrCpu cpu, ulong cycle)
	{
		cpu.Cycles = cycle;
		cpu.Tick ();
	}

	[Test (Description = "A conversion in flight is lost, nothing completes after the release, and the next one is a first conversion on a new grid")]
	public void Adc_And_Comparator ()
	{
		var cpu = NopCpu ();
		var config = AdcPeripheral.AdcConfig;
		var adc = new AdcPeripheral (cpu, config);
		var comparator = new AnalogComparatorPeripheral (cpu, AnalogComparatorPeripheral.Atmega328Config, adc);
		comparator.Ain0Volts = 2.0;
		RunTo (cpu, 10);
		cpu.WriteData (config.ADCSRA, 0xc7);   // ADEN, ADSC, clk/128
		RunTo (cpu, 1000);
		cpu.Reset ();
		var released = cpu.Cycles;
		Assert.That (cpu.InReset, Is.False);
		RunTo (cpu, released + 30 * Adck);
		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[config.ADCSRA], Is.Zero, "no conversion survived either pass");
			Assert.That (cpu.Mmio.Data[0x50] & 0x30, Is.EqualTo (0x20), "ACO set once by the comparison, ACI clear");
		});

		var aden = cpu.Cycles;
		cpu.WriteData (config.ADCSRA, 0xc7);
		RunTo (cpu, aden + Adck / 2 + 25 * Adck - 1);
		Assert.That (cpu.Mmio.Data[config.ADCSRA] & 0x10, Is.Zero);
		RunTo (cpu, aden + Adck / 2 + 25 * Adck);
		Assert.That (cpu.Mmio.Data[config.ADCSRA] & 0x10, Is.EqualTo (0x10), "25 ADC clocks from the first edge after ADEN");
	}

	[Test (Description = "USI: two-wire mode's open drain and disabled pull-ups are released, once or twice")]
	public void Usi ()
	{
		var cpu = NopCpu ();
		var port = new GpioPort (cpu, new GpioPortConfig (pin: 0x36, ddr: 0x37, port: 0x38));
		_ = new UsiPeripheral (cpu, UsiPeripheral.Attiny85UsiConfig);
		cpu.WriteData (0x2d, 0x20);   // USIWM = 10
		cpu.Reset ();
		cpu.WriteData (0x38, 0x05);   // pull-ups on SDA and SCL
		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[0x36] & 0x05, Is.EqualTo (0x05));
			Assert.That (port.GetPinState (0), Is.EqualTo (PinState.InputPullup));
			Assert.That (cpu.Mmio.Data[0x2d], Is.Zero);
		});
	}
}
