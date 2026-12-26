using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The ideal ADC of the accuracy definitions (ATmega328P 24.6.3, ATmega2560 26.6.4,
/// ATtiny25/45/85 17.10, ATtiny24/44/84 16.10, ATtiny13A 14.10) puts the first transition at 0.5 LSB and the last
/// at 1.5 LSB below the reference, so an input of 0.75 LSB reads 1 and one of 1022.75 LSB reads 0x3FF.
/// </summary>
[TestFixture]
public class AdcIdealTransitionTests : AvrTestBase
{
	const int ADEN = 1 << 7;
	const int ADSC = 1 << 6;
	const int ADPS_128 = 7;

	private static IEnumerable<TestCaseData> Chips ()
	{
		// config, ADMUX, ADCSRA, ADCL, ADCH, ADMUX value selecting AVCC/VCC and ADC0
		foreach (var lsb in new[] { (0.25, 0), (0.75, 1), (1022.25, 0x3FE), (1022.75, 0x3FF) }) {
			yield return new TestCaseData ("m328", AdcPeripheral.AdcConfig, (ushort)0x7c, (ushort)0x7a, (ushort)0x78, (ushort)0x79, (byte)0x40, lsb.Item1, lsb.Item2);
			yield return new TestCaseData ("m2560", AdcPeripheral.Atmega2560AdcConfig, (ushort)0x7c, (ushort)0x7a, (ushort)0x78, (ushort)0x79, (byte)0x40, lsb.Item1, lsb.Item2);
			yield return new TestCaseData ("t85", AdcPeripheral.Attiny85AdcConfig, (ushort)0x27, (ushort)0x26, (ushort)0x24, (ushort)0x25, (byte)0x00, lsb.Item1, lsb.Item2);
			yield return new TestCaseData ("t84", AdcPeripheral.AttinyX4AdcConfig, (ushort)0x27, (ushort)0x26, (ushort)0x24, (ushort)0x25, (byte)0x00, lsb.Item1, lsb.Item2);
			yield return new TestCaseData ("t13a", AdcPeripheral.Attiny13AdcConfig, (ushort)0x27, (ushort)0x26, (ushort)0x24, (ushort)0x25, (byte)0x00, lsb.Item1, lsb.Item2);
		}
	}

	[TestCaseSource (nameof (Chips))]
	[Description ("ADC Accuracy Definitions (m328 24.6.3 p254-256, m2560 26.6.4 p277-279, t85 17.10 p130, t84 16.10 p140-141, t13a 14.10 p95-96): \"Offset: The deviation of the first transition (0x000 to 0x001) compared to the ideal transition (at 0.5 LSB). Ideal value: 0 LSB.\" \"Gain error: ... the deviation of the last transition (0x3FE to 0x3FF) compared to the ideal transition (at 1.5 LSB below maximum). Ideal value: 0 LSB\" \"Quantization Error: ... Always ±0.5 LSB.\"")]
	public void Ideal_Transitions_Are_Half_An_Lsb_From_The_Codes (string chip, AdcConfig config, ushort admux, ushort adcsra, ushort adcl, ushort adch, byte refs, double lsb, int code)
	{
		var adc = new AdcPeripheral (Cpu, config);
		Cpu.WriteData (admux, refs);
		adc.ChannelValues[0] = lsb * adc.Avcc / 1024;
		Cpu.WriteData (adcsra, ADEN | ADSC | ADPS_128);
		var end = Cpu.Cycles + 26 * 128;
		while (Cpu.Cycles < end) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
		Assert.That ((Cpu.ReadData (adcsra) & ADSC), Is.Zero, "the conversion ended");
		var result = Cpu.ReadData (adcl) | (Cpu.ReadData (adch) << 8);
		Assert.That (result, Is.EqualTo (code), $"{chip}: {lsb} LSB");
	}
}
