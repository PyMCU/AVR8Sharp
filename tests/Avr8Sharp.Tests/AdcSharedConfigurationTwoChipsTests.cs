using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.Tests;

/// <summary>
/// The five AdcConfig objects and their channel, reference and trigger tables are static and shared by every chip in
/// the process: two chips on one configuration convert each by its own registers, and using them changes no table.
/// </summary>
[TestFixture]
public class AdcSharedConfigurationTwoChips
{
	const int ADEN = 0x80, ADSC = 0x40, ADIF = 0x10, ADPS_128 = 7, Adck = 128;

	private static string Snapshot (AdcConfig c) =>
		string.Join (";", c.MuxChannels.OrderBy (e => e.Key).Select (e =>
			$"{e.Key}:{e.Value.Type},{e.Value.Channel},{e.Value.Voltage},{e.Value.PositiveChannel},{e.Value.NegativeChannel},{e.Value.Gain}")) +
		"|" + string.Join (",", c.AdcReferences) +
		"|" + string.Join (",", c.TriggerFlags ?? []) +
		"|" + string.Join (",", c.TriggerSources ?? []);

	private static int Convert (AVR8Sharp.Core.Cpu cpu, AdcConfig config)
	{
		var start = cpu.Cycles;
		cpu.WriteData (config.ADCSRA, ADEN | ADSC | ADPS_128);
		cpu.Cycles = start + 26 * Adck;
		cpu.Tick ();
		Assert.That (cpu.Mmio.Data[config.ADCSRA] & ADIF, Is.EqualTo (ADIF), "precondition: the conversion completed");
		return cpu.Mmio.Data[config.ADCL] | (cpu.Mmio.Data[config.ADCH] << 8);
	}

	[TestCase ("t85", Description = "ATtiny25/45/85 Table 17-3 and 17-4: ADC1 at 0.55 V reads 512 against 1.1 V (REFS2:0 = 010) on one chip and 113 against VCC 5 V (000) on the other")]
	[TestCase ("m2560", Description = "ATmega2560 Tables 26-3 and 26-4: ADC1 at 0.55 V reads 512 against 1.1 V (REFS1:0 = 10) on one chip and 113 against AVCC 5 V (01) on the other")]
	public void Two_Chips_On_One_Configuration_Keep_Their_Own_State (string chip)
	{
		var config = chip == "t85" ? AdcPeripheral.Attiny85AdcConfig : AdcPeripheral.Atmega2560AdcConfig;
		var before = Snapshot (config);
		var cpuA = new AVR8Sharp.Core.Cpu (new ushort[0x400], 0x900);
		var cpuB = new AVR8Sharp.Core.Cpu (new ushort[0x400], 0x900);
		var adcA = new AdcPeripheral (cpuA, config);
		var adcB = new AdcPeripheral (cpuB, config);
		adcA.ChannelValues[1] = 0.55;
		adcB.ChannelValues[1] = 0.55;
		cpuA.WriteData (config.ADMUX, (byte)(0x80 | 1));
		cpuB.WriteData (config.ADMUX, (byte)((chip == "t85" ? 0x00 : 0x40) | 1));
		Assert.That (Convert (cpuA, config), Is.EqualTo (512));
		Assert.That (Convert (cpuB, config), Is.EqualTo (113));
		Assert.That (adcB.ChannelValues[1], Is.EqualTo (0.55));
		Assert.That (Snapshot (config), Is.EqualTo (before));
	}
}
