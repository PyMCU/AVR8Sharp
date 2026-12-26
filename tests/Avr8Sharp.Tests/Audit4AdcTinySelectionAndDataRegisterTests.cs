using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Fourth datasheet audit, ADC of the ATtiny25/45/85, ATtiny24/44/84 and ATtiny13A: statements the third pass
/// cited to tests written for another chip or for less than the statement says.
/// </summary>
[TestFixture]
public class Audit4AdcTinySelectionAndDataRegisterTests : AvrTestBase
{
	const ushort ADMUX = 0x27, ADCSRA = 0x26, ADCSRB = 0x23, ADCL = 0x24, ADCH = 0x25;
	const int ADEN = 0x80, ADSC = 0x40, ADIF = 0x10, ADPS_128 = 7, Adck = 128;

	private AdcPeripheral _adc = null!;

	private static AdcConfig Config (string chip) => chip switch {
		"t85" => AdcPeripheral.Attiny85AdcConfig,
		"t84" => AdcPeripheral.AttinyX4AdcConfig,
		_ => AdcPeripheral.Attiny13AdcConfig,
	};

	private void RunTo (ulong cycle)
	{
		Cpu.Cycles = cycle;
		Cpu.Tick ();
	}

	private int Result => Cpu.Mmio.Data[ADCL] | (Cpu.Mmio.Data[ADCH] << 8);

	// A conversion started now ends within 26 ADC clocks, the first one included; ADIF is cleared after it
	private int Convert ()
	{
		var start = Cpu.Cycles;
		Cpu.WriteData (ADCSRA, ADEN | ADSC | ADPS_128);
		RunTo (start + 26 * Adck);
		Cpu.WriteData (ADCSRA, ADEN | ADIF | ADPS_128);
		return Result;
	}

	[TestCase ("t85", Description = "ATtiny25/45/85 17.6: \"The channel and reference selection is continuously updated until a conversion is started. Once the conversion starts, the channel and reference selection is locked\"; \"the conversion starts on the following rising ADC clock edge after ADSC is written\"")]
	[TestCase ("t84", Description = "ATtiny24/44/84 16.6: \"The channel and reference selection is continuously updated until a conversion is started. Once the conversion starts, the channel and reference selection is locked\"; \"the conversion starts on the following rising ADC clock edge after ADSC is written\"")]
	public void A_Channel_Written_Before_The_Start_Edge_Is_Taken (string chip)
	{
		_adc = new AdcPeripheral (Cpu, Config (chip));
		_adc.ChannelValues[0] = 1.0;
		_adc.ChannelValues[1] = 2.5;
		Cpu.WriteData (ADMUX, 0);                       // ADC0, VCC reference (5 V)
		Cpu.WriteData (ADCSRA, ADEN | ADSC | ADPS_128); // at 0: the ADC clock first rises at 64
		RunTo (63);
		Cpu.WriteData (ADMUX, 1);                       // ADC1, before the start edge
		RunTo (Adck / 2 + 25 * Adck);
		Assert.That (Result, Is.EqualTo (512), "ADC1, selected before the start at 64");

		Cpu.WriteData (ADCSRA, ADEN | ADIF | ADPS_128);
		RunTo (5000);
		Cpu.WriteData (ADCSRA, ADEN | ADSC | ADPS_128); // starts at the edge at 5056
		RunTo (5100);
		Cpu.WriteData (ADMUX, 0);                       // after the start: locked
		RunTo (5056 + 13 * Adck);
		Assert.That (Result, Is.EqualTo (512), "still ADC1");
	}

	[Test (Description = "ATtiny25/45/85 17.13.4 IPR: \"The Input Polarity mode allows software selectable differential input pairs and full 10 bit ADC resolution, in the unipolar input mode\": with IPR set ADC0 - ADC1 converts ADC1 - ADC0")]
	public void Attiny85_Ipr_Reverses_The_Pair_In_Unipolar_Mode ()
	{
		_adc = new AdcPeripheral (Cpu, AdcPeripheral.Attiny85AdcConfig);
		_adc.ChannelValues[0] = 0;
		_adc.ChannelValues[1] = 0.5;
		Cpu.WriteData (ADMUX, 0x0a);   // ADC0 - ADC1, gain 1, VCC reference
		Assert.That (Convert (), Is.EqualTo (0), "ADC0 below ADC1 without IPR");
		Cpu.WriteData (ADCSRB, 0x20);  // IPR
		Assert.That (Convert (), Is.EqualTo (102), "0.5 V * 1024 / 5 V, the pair reversed");
	}

	[TestCase ("t85", Description = "ATtiny25/45/85 17.13.3.2 ADLAR = 1: ADCH ADC9:2, ADCL ADC1:0, every bit R")]
	[TestCase ("t84", Description = "ATtiny24/44/84 16.13.3.2 ADLAR = 1: ADCH ADC9:2, ADCL ADC1:0, every bit R")]
	[TestCase ("t13", Description = "ATtiny13A 14.12.3.2 ADLAR = 1: ADCH ADC9:2, ADCL ADC1:0, every bit R")]
	public void Left_Adjusted_Data_Registers_Ignore_A_Write (string chip)
	{
		_adc = new AdcPeripheral (Cpu, Config (chip));
		_adc.ChannelValues[1] = 5.0 * 0x123 / 1024 + 0.001;   // 0x123
		if (chip == "t84") Cpu.WriteData (ADCSRB, 0x10);      // ADLAR is in ADCSRB here
		Cpu.WriteData (ADMUX, (byte)(chip == "t84" ? 0x01 : 0x21));  // ADC1, VCC reference, ADLAR in ADMUX on the others
		Convert ();
		Cpu.WriteData (ADCL, 0x3f);
		Cpu.WriteData (ADCH, 0x00);
		Assert.That ((Cpu.ReadData (ADCL), Cpu.ReadData (ADCH)), Is.EqualTo ((0xc0, 0x48)), "0x123 left adjusted");
	}
}
