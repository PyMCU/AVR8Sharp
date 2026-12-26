using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>Bits the register tables mark "–" and R read as zero whatever is written.</summary>
[TestFixture]
public class AdcReservedBits : AvrTestBase
{
	private static AdcConfig Config (string chip) => chip switch {
		"m328" => AdcPeripheral.AdcConfig,
		"m2560" => AdcPeripheral.Atmega2560AdcConfig,
		"t85" => AdcPeripheral.Attiny85AdcConfig,
		"t84" => AdcPeripheral.AttinyX4AdcConfig,
		_ => AdcPeripheral.Attiny13AdcConfig,
	};

	private byte WriteAll (string chip, Func<AdcConfig, byte> register)
	{
		var config = Config (chip);
		_ = new AdcPeripheral (Cpu, config);
		var address = register (config);
		Cpu.WriteData (address, 0xff);
		return Cpu.ReadData (address);
	}

	[TestCase ("m328", 0xef, Description = "ATmega328P 24.9.1 ADMUX: REFS1 REFS0 ADLAR – MUX3 MUX2 MUX1 MUX0, R/W R/W R/W R R/W R/W R/W R/W")]
	[TestCase ("m2560", 0xff, Description = "ATmega2560 26.8.1 ADMUX: REFS1 REFS0 ADLAR MUX4 MUX3 MUX2 MUX1 MUX0, all R/W")]
	[TestCase ("t85", 0xff, Description = "ATtiny25/45/85 17.13.1 ADMUX: REFS1 REFS0 ADLAR REFS2 MUX3 MUX2 MUX1 MUX0, all R/W")]
	[TestCase ("t84", 0xff, Description = "ATtiny24/44/84 16.13.1 ADMUX: REFS1 REFS0 MUX5 MUX4 MUX3 MUX2 MUX1 MUX0, all R/W")]
	[TestCase ("t13", 0x63, Description = "ATtiny13A 14.12.1 ADMUX: – REFS0 ADLAR – – – MUX1 MUX0, R R/W R/W R R R R/W R/W")]
	public void Admux (string chip, int readBack)
	{
		Assert.That (WriteAll (chip, c => c.ADMUX), Is.EqualTo (readBack));
	}

	[TestCase ("m328", 0x47, Description = "ATmega328P 24.9.4 ADCSRB: – ACME – – – ADTS2 ADTS1 ADTS0, R R/W R R R R/W R/W R/W")]
	[TestCase ("m2560", 0x4f, Description = "ATmega2560 26.8.5 ADCSRB: – ACME – – MUX5 ADTS2 ADTS1 ADTS0, R R/W R R R/W R/W R/W R/W")]
	[TestCase ("t85", 0xe7, Description = "ATtiny25/45/85 17.13.4 ADCSRB: BIN ACME IPR – – ADTS2 ADTS1 ADTS0, R/W R/W R/W R R R/W R/W R/W")]
	[TestCase ("t84", 0xff, Description = "ATtiny24/44/84: 15.2.2 marks bits 5 and 3 R, 16.13.4 marks them R/W and says bit 3 \"will always read as what was wrote there\": left as written")]
	[TestCase ("t13", 0x47, Description = "ATtiny13A 14.12.4 ADCSRB: – ACME – – – ADTS2 ADTS1 ADTS0, R R/W R R R R/W R/W R/W")]
	public void Adcsrb (string chip, int readBack)
	{
		Assert.That (WriteAll (chip, c => c.ADCSRB), Is.EqualTo (readBack));
	}

	[TestCase ("m328", 0x3f, Description = "ATmega328P 24.9.5 DIDR0: – – ADC5D ADC4D ADC3D ADC2D ADC1D ADC0D, R R R/W R/W R/W R/W R/W R/W")]
	[TestCase ("m2560", 0xff, Description = "ATmega2560 26.8.6 DIDR0: ADC7D .. ADC0D, all R/W")]
	[TestCase ("t85", 0x3f, Description = "ATtiny25/45/85 17.13.5 DIDR0: – – ADC0D ADC2D ADC3D ADC1D AIN1D AIN0D, R R R/W R/W R/W R/W R/W R/W")]
	[TestCase ("t84", 0xff, Description = "ATtiny24/44/84 16.13.5 DIDR0: ADC7D .. ADC0D, all R/W")]
	[TestCase ("t13", 0x3f, Description = "ATtiny13A 14.12.5 DIDR0: – – ADC0D ADC2D ADC3D ADC1D AIN1D AIN0D, R R R/W R/W R/W R/W R/W R/W")]
	public void Didr0 (string chip, int readBack)
	{
		Assert.That (WriteAll (chip, c => c.DIDR0), Is.EqualTo (readBack));
	}

	[Test (Description = "ADCSRA is R/W in all eight bits on every chip; ADIF reads back only when set by a conversion")]
	public void Adcsra_Has_No_Reserved_Bits ()
	{
		Assert.That (WriteAll ("t13", c => c.ADCSRA) & ~0x50, Is.EqualTo (0xaf));
	}

	[Test (Description = "ATmega328P with port C, whose DIDR0 hook comes first: the reserved bits still read zero")]
	public void Didr0_With_The_Port ()
	{
		_ = new GpioPort (Cpu, GpioPort.PortCConfig);
		Assert.That (WriteAll ("m328", c => c.DIDR0), Is.EqualTo (0x3f));
	}
}
