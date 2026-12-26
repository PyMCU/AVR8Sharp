using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Between ADSC (or a trigger) and the start edge the conversion has not started: "the channel and reference
/// selection is continuously updated until a conversion is started", so what a write there selects decides the
/// conversion, its length included.
/// </summary>
[TestFixture]
public class AdcPendingStart : AvrTestBase
{
	const int ADEN = 1 << 7;
	const int ADSC = 1 << 6;
	const int ADATE = 1 << 5;
	const int ADIF = 1 << 4;
	const int ADPS_128 = 7;
	const int REFS0 = 1 << 6;
	const int Adck = 128;

	private AdcPeripheral _adc = null!;
	private AdcConfig _config = null!;

	private void Use (AdcConfig config)
	{
		_config = config;
		_adc = new AdcPeripheral (Cpu, config);
	}

	private void RunTo (ulong cycle)
	{
		Cpu.Cycles = cycle;
		Cpu.Tick ();
	}

	private void WriteAt (ulong cycle, ushort address, int value)
	{
		RunTo (cycle);
		Cpu.WriteData (address, (byte)value);
	}

	private bool Done => (Cpu.Mmio.Data[_config.ADCSRA] & ADIF) != 0;

	private void EndsAt (ulong end)
	{
		RunTo (end - 1);
		Assert.That (Done, Is.False, $"not done at {end - 1}");
		RunTo (end);
		Assert.That (Done, Is.True, $"done at {end}");
	}

	private void FirstConversion ()
	{
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (Adck / 2 + 25 * Adck);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADIF | ADPS_128);
	}

	// From the review of the round, as written there
	[Test (Description = "ATtiny25/45/85: \"Whenever these bits are changed, the next conversion will take 25 ADC clock cycles\": REFS written after ADSC, before the start edge, extends that conversion")]
	public void Attiny85_Refs_Changed_After_Adsc_But_Before_The_Start_Edge_Extends_That_Conversion ()
	{
		Use (AdcPeripheral.Attiny85AdcConfig);
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		RunTo (Adck / 2 + 25 * Adck);
		Assert.That (Done, Is.True);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADIF | ADPS_128);
		// Edges at 64 + 128 k: ADSC at 3300 starts at 3392; REFS1 written at 3302, before that edge
		WriteAt (3300, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		WriteAt (3302, _config.ADMUX, 0x80);
		RunTo (3392 + 13 * Adck);
		Assert.That (Done, Is.False, "a 13-clock conversion with the new reference");
		RunTo (3392 + 25 * Adck);
		Assert.That (Done, Is.True);
	}

	[Test (Description = "ATtiny25/45/85: the conversion after the extended one is a normal one again")]
	public void Attiny85_The_One_After_Is_Normal ()
	{
		Use (AdcPeripheral.Attiny85AdcConfig);
		FirstConversion ();
		WriteAt (3300, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		WriteAt (3302, _config.ADMUX, 0x80);
		EndsAt (3392 + 25 * Adck);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADIF | ADPS_128);
		WriteAt (6600, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (6720 + 13 * Adck);
	}

	[Test (Description = "ATtiny25/45/85: an auto-triggered conversion starts half an ADC clock after the prescaler reset; REFS written in between extends it")]
	public void Attiny85_Refs_Before_The_Start_Of_An_Auto_Triggered_Conversion ()
	{
		Use (AdcPeripheral.Attiny85AdcConfig);
		FirstConversion ();
		Cpu.WriteData (_config.ADCSRB, 0x04);   // Timer0 overflow
		Cpu.WriteData (_config.ADCSRA, ADEN | ADATE | ADIF | ADPS_128);
		RunTo (4000);
		_adc.Trigger (AdcTriggerSource.Timer0Overflow);
		// Prescaler reset at 4003, start at 4067
		WriteAt (4010, _config.ADMUX, 0x80);
		EndsAt (4067 + 25 * Adck);
	}

	[Test (Description = "ATmega2560: a differential channel selected after ADSC (CKADC2 high) but before the start edge takes 14 ADC clocks")]
	public void Mega2560_Differential_Selected_Before_The_Start_Edge ()
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		Cpu.WriteData (_config.ADMUX, REFS0);   // ADC0, single ended
		FirstConversion ();
		WriteAt (3400, _config.ADCSRA, ADEN | ADSC | ADPS_128);   // after edge 27 at 3392: CKADC2 high
		WriteAt (3410, _config.ADMUX, REFS0 | 0x10);              // ADC0 - ADC1 before the start at 3520
		EndsAt (3520 + 14 * Adck);
	}

	[Test (Description = "ATmega2560: and back to single ended before the start edge, 13")]
	public void Mega2560_Single_Ended_Selected_Before_The_Start_Edge ()
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		Cpu.WriteData (_config.ADMUX, REFS0 | 0x10);
		FirstConversion ();
		WriteAt (3400, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		WriteAt (3410, _config.ADMUX, REFS0);
		EndsAt (3520 + 13 * Adck);
	}

	[Test (Description = "A write after the start edge changes nothing of the conversion in flight")]
	public void Mega2560_Writes_After_The_Start_Edge_Are_Locked ()
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		Cpu.WriteData (_config.ADMUX, REFS0);
		FirstConversion ();
		WriteAt (3400, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		WriteAt (3530, _config.ADMUX, REFS0 | 0x10);
		EndsAt (3520 + 13 * Adck);
	}
}
