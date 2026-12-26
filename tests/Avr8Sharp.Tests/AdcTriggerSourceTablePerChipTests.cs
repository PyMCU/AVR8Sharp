using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.Tests;

/// <summary>
/// The host's entry point <see cref="AdcPeripheral.Trigger"/> maps each ADTS2:0 value to the source of the chip's own
/// table: AdcConfig.TriggerSources where it is set (ATtiny25/45/85, ATtiny13A) and the enum's ATmega328P numbering
/// where it is null (ATmega328P, ATmega2560, ATtiny24/44/84, whose tables have the same seven sources).
/// </summary>
[TestFixture]
public class AdcTriggerSourceTablePerChip
{
	const int ADEN = 0x80, ADSC = 0x40, ADATE = 0x20, ADPS_128 = 7;

	private static readonly AdcTriggerSource?[] MegaTable =
	[
		null, AdcTriggerSource.AnalogComparator, AdcTriggerSource.ExternalInterrupt0, AdcTriggerSource.Timer0CompareMatchA,
		AdcTriggerSource.Timer0Overflow, AdcTriggerSource.Timer1CompareMatchB, AdcTriggerSource.Timer1Overflow,
		AdcTriggerSource.Timer1CaptureEvent
	];

	private static readonly AdcTriggerSource?[] TinyTable =
	[
		null, AdcTriggerSource.AnalogComparator, AdcTriggerSource.ExternalInterrupt0, AdcTriggerSource.Timer0CompareMatchA,
		AdcTriggerSource.Timer0Overflow, AdcTriggerSource.Timer0CompareMatchB, AdcTriggerSource.PinChange, null
	];

	private static (AdcConfig Config, AdcTriggerSource?[] Table) Chip (string chip) => chip switch {
		"m328" => (AdcPeripheral.AdcConfig, MegaTable),
		"m2560" => (AdcPeripheral.Atmega2560AdcConfig, MegaTable),
		"t84" => (AdcPeripheral.AttinyX4AdcConfig, MegaTable),
		"t85" => (AdcPeripheral.Attiny85AdcConfig, TinyTable),
		_ => (AdcPeripheral.Attiny13AdcConfig, TinyTable),
	};

	[TestCase ("m328", Description = "ATmega328P Table 24-6: 001 Analog Comparator, 010 External Interrupt Request 0, 011 Timer/Counter0 Compare Match A, 100 Timer/Counter0 Overflow, 101 Timer/Counter1 Compare Match B, 110 Timer/Counter1 Overflow, 111 Timer/Counter1 Capture Event")]
	[TestCase ("m2560", Description = "ATmega2560 Table 26-6: the same seven sources as the ATmega328P")]
	[TestCase ("t84", Description = "ATtiny24/44/84 Table 16-7: 001 Analog Comparator, 010 External Interrupt Request 0, 011 Timer/Counter0 Compare Match A, 100 Timer/Counter0 Overflow, 101 Timer/Counter1 Compare Match B, 110 Timer/Counter1 Overflow, 111 Timer/Counter1 Capture Event")]
	[TestCase ("t85", Description = "ATtiny25/45/85 Table 17-6: 001 Analog Comparator, 010 External Interrupt Request 0, 011 Timer/Counter0 Compare Match A, 100 Timer/Counter0 Overflow, 101 Timer/Counter0 Compare Match B, 110 Pin Change Interrupt Request; 111 has no row")]
	[TestCase ("t13", Description = "ATtiny13A Table 14-5: 001 Analog Comparator, 010 External Interrupt Request 0, 011 Timer/Counter Compare Match A, 100 Timer/Counter Overflow, 101 Timer/Counter Compare Match B, 110 Pin Change Interrupt Request; 111 has no row")]
	public void Each_Adts_Value_Answers_Its_Own_Source_Only (string chip)
	{
		var (config, table) = Chip (chip);
		for (var adts = 1; adts < 8; adts++) {
			foreach (var source in Enum.GetValues<AdcTriggerSource> ()) {
				if (source == AdcTriggerSource.FreeRunning) continue;
				var cpu = new AVR8Sharp.Core.Cpu (new ushort[0x400], 0x900);
				var adc = new AdcPeripheral (cpu, config);
				cpu.WriteData (config.ADCSRB, (byte)adts);
				cpu.WriteData (config.ADCSRA, ADEN | ADATE | ADPS_128);
				Assert.That (cpu.ReadData (config.ADCSRA) & ADSC, Is.Zero, $"{chip}: precondition, nothing started by the writes");
				adc.Trigger (source);
				var started = (cpu.ReadData (config.ADCSRA) & ADSC) != 0;
				Assert.That (started, Is.EqualTo (table[adts] == source), $"{chip}: ADTS {adts}, {source}");
			}
		}
	}
}
