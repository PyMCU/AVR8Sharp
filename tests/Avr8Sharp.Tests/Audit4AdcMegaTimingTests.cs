using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Fourth datasheet audit: the rows of the ADC conversion time tables (ATmega328P Table 24-1, ATmega2560 Table 26-1)
/// on each mega's own configuration, where earlier tests ran them on the ATmega328P's only, and the data registers'
/// Read/Write row with a result present.
/// </summary>
[TestFixture]
public class Audit4AdcMegaTimingTests : AvrTestBase
{
	const int ADEN = 1 << 7;
	const int ADSC = 1 << 6;
	const int ADATE = 1 << 5;
	const int ADIF = 1 << 4;
	const int ADPS_128 = 7;
	const int REFS0 = 1 << 6;
	const int ADLAR = 1 << 5;
	const int Adck = 128;

	private AdcPeripheral _adc = null!;
	private AdcConfig _config = null!;
	private readonly List<ulong> _sampled = new ();

	private void Use (string chip)
	{
		_config = chip == "m328" ? AdcPeripheral.AdcConfig : AdcPeripheral.Atmega2560AdcConfig;
		_sampled.Clear ();
		_adc = new AdcPeripheral (Cpu, _config);
		_adc.ReadChannelVolts = channel => {
			_sampled.Add (Cpu.Cycles);
			return _adc.ChannelValues[channel];
		};
	}

	private void RunTo (ulong cycle)
	{
		Cpu.Cycles = cycle;
		Cpu.Tick ();
	}

	private bool Done => (Cpu.Mmio.Data[_config.ADCSRA] & ADIF) != 0;

	private void EndsAt (ulong end)
	{
		RunTo (end - 1);
		Assert.That (Done, Is.False, $"not done at {end - 1}");
		RunTo (end);
		Assert.That (Done, Is.True, $"done at {end}");
	}

	private void SampledAt (ulong at)
	{
		_sampled.Clear ();
		RunTo (at - 1);
		Assert.That (_sampled, Is.Empty, $"no sample before {at}");
		RunTo (at);
		Assert.That (_sampled, Is.EqualTo (new[] { at }), $"sample-and-hold at {at}");
	}

	[TestCase ("m328", Description = "ATmega328P Table 24-1: \"First conversion\" sample-and-hold 13.5, conversion time 25 ADC clocks; 24.4 \"The prescaler starts counting from the moment the ADC is switched on by setting the ADEN bit\"")]
	[TestCase ("m2560", Description = "ATmega2560 Table 26-1: \"First conversion\" sample-and-hold 13.5, conversion time 25 ADC clocks; 26.4 \"The prescaler starts counting from the moment the ADC is switched on by setting the ADEN bit\"")]
	public void First_Conversion (string chip)
	{
		Use (chip);
		Cpu.WriteData (_config.ADMUX, REFS0);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADSC | ADPS_128);
		// The first rising edge of the ADC clock after ADEN at 0 is at 64
		SampledAt (64 + 27 * Adck / 2);
		EndsAt (64 + 25 * Adck);
		Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.Zero, "ADSC cleared with ADIF set");
	}

	[TestCase ("m328", Description = "ATmega328P Table 24-1: \"Normal conversions, single ended\" 1.5 and 13; 24.4 \"the conversion starts at the following rising edge of the ADC clock cycle\"")]
	[TestCase ("m2560", Description = "ATmega2560 Table 26-1: \"Normal conversions, single ended\" 1.5 and 13; 26.4 \"the conversion starts at the following rising edge of the ADC clock cycle\"")]
	public void Normal_Conversion (string chip)
	{
		Use (chip);
		Cpu.WriteData (_config.ADMUX, REFS0);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (64 + 25 * Adck);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADIF | ADPS_128);
		// ADSC at 5000; the edges lie at 64 + 128 k, the next at 64 + 39 * 128 = 5056
		RunTo (5000);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADSC | ADPS_128);
		SampledAt (5056 + 3 * Adck / 2);
		EndsAt (5056 + 13 * Adck);
	}

	[TestCase ("m328", Description = "ATmega328P Table 24-1: \"Auto Triggered conversions\" 2 and 13.5; 24.4 \"the sample-and-hold takes place two ADC clock cycles after the rising edge on the trigger source signal. Three additional CPU clock cycles are used for synchronization logic\"; Figure 24-6: ADATE stays set")]
	[TestCase ("m2560", Description = "ATmega2560 Table 26-1: \"Auto Triggered conversions\" 2 and 13.5; 26.4 \"the sample-and-hold takes place two ADC clock cycles after the rising edge on the trigger source signal. Three additional CPU clock cycles are used for synchronization logic\"; Figure 26-6: ADATE stays set")]
	public void Auto_Triggered_Conversion (string chip)
	{
		Use (chip);
		Cpu.WriteData (_config.ADMUX, REFS0);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (64 + 25 * Adck);
		Cpu.WriteData (_config.ADCSRB, 0x04); // Timer/Counter0 overflow
		Cpu.WriteData (_config.ADCSRA, ADEN | ADATE | ADIF | ADPS_128);
		RunTo (5000);
		Cpu.Mmio.Data[0x35] = 0; // TOV0 clear
		Cpu.SetInterruptFlag (new AVR8Sharp.Core.InterruptConfig (address: 0x2e, flagRegister: 0x35, flagMask: 0x01, enableRegister: 0x6e, enableMask: 0x01));
		Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.EqualTo (ADSC), "the rising edge of TOV0 started it");
		SampledAt (5003 + 2 * Adck);
		EndsAt (5003 + 27 * Adck / 2);
		Assert.That (Cpu.ReadData (_config.ADCSRA) & (ADATE | ADSC), Is.EqualTo (ADATE), "ADATE stays, ADSC cleared");
	}

	[TestCase ("m328", Description = "ATmega328P 24.4 \"In Free Running mode, a new conversion will be started immediately after the conversion completes, while ADSC remains high\"; Figure 24-7: sample-and-hold 1.5 ADC clocks after, complete at 13")]
	[TestCase ("m2560", Description = "ATmega2560 26.4 \"In Free Running mode, a new conversion will be started immediately after the conversion completes, while ADSC remains high\"; Figure 26-7: sample-and-hold 1.5 ADC clocks after, complete at 13 (single ended)")]
	public void Free_Running_Single_Ended (string chip)
	{
		Use (chip);
		Cpu.WriteData (_config.ADMUX, REFS0);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADSC | ADATE | ADPS_128); // ADTS = 000
		const ulong end = 64 + 25 * Adck;
		EndsAt (end);
		Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.EqualTo (ADSC), "ADSC remains high");
		Cpu.WriteData (_config.ADCSRA, ADEN | ADATE | ADIF | ADPS_128);
		SampledAt (end + 3 * Adck / 2);
		EndsAt (end + 13 * Adck);
	}

	[TestCase ("m328", Description = "ATmega328P 24.9.3 ADCL and ADCH: Read/Write R in all sixteen bits, ADLAR = 1: a write after a conversion changes neither byte of the result")]
	[TestCase ("m2560", Description = "ATmega2560 26.8.4 ADCL and ADCH: Read/Write R in all sixteen bits, ADLAR = 1: a write after a conversion changes neither byte of the result")]
	public void Data_Registers_Keep_A_Result_Left_Adjusted (string chip)
	{
		Use (chip);
		_adc.ChannelValues[0] = 1.5; // 307 = 0x133
		Cpu.WriteData (_config.ADMUX, REFS0 | ADLAR);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADSC | ADPS_128);
		RunTo (64 + 25 * Adck);
		foreach (var value in new byte[] { 0x00, 0xff }) {
			Cpu.WriteData (_config.ADCL, value);
			Cpu.WriteData (_config.ADCH, value);
			Assert.That (Cpu.ReadData (_config.ADCL), Is.EqualTo (0xc0), $"ADCL after a write of 0x{value:x2}: ADC1:0 in bits 7:6");
			Assert.That (Cpu.ReadData (_config.ADCH), Is.EqualTo (0x4c), $"ADCH after a write of 0x{value:x2}: ADC9:2");
		}
	}
}
