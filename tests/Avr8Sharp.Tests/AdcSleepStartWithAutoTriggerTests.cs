using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The sleep chapters of both megas say, of Idle and of ADC Noise Reduction mode,
/// "If the ADC is enabled, a conversion starts automatically when this mode is entered", with no exception for
/// ADATE. The ADC chapter's noise canceler procedure ("Single Conversion mode must be selected") tells the user what
/// to do; it does not say that nothing starts otherwise.
/// </summary>
[TestFixture]
public class AdcSleepStartWithAutoTrigger : AvrTestBase
{
	const int Adck = 128;

	[TestCase ("m328", 0x01, Description = "ATmega328P 10.3 Idle Mode: \"If the ADC is enabled, a conversion starts automatically when this mode is entered.\" ADEN and ADATE set, the trigger (TOV0) idle")]
	[TestCase ("m328", 0x03, Description = "ATmega328P 10.4 ADC Noise Reduction Mode: \"If the ADC is enabled, a conversion starts automatically when this mode is entered.\" ADEN and ADATE set, the trigger (TOV0) idle")]
	[TestCase ("m2560", 0x01, Description = "ATmega2560 11.2 Idle Mode: \"If the ADC is enabled, a conversion starts automatically when this mode is entered.\" ADEN and ADATE set, the trigger (TOV0) idle")]
	[TestCase ("m2560", 0x03, Description = "ATmega2560 11.3 ADC Noise Reduction Mode: \"If the ADC is enabled, a conversion starts automatically when this mode is entered.\" ADEN and ADATE set, the trigger (TOV0) idle")]
	public void Entering_The_Mode_With_Adate_Set_Starts_A_Conversion (string chip, int smcr)
	{
		var config = chip == "m328" ? AdcPeripheral.AdcConfig : AdcPeripheral.Atmega2560AdcConfig;
		var adc = new AdcPeripheral (Cpu, config);
		adc.ChannelValues[0] = 2.5;
		var program = new AsmProgram ($@"
        LDI r16, 0x40   ; ADMUX: AVcc, ADC0
        STS 0x7c, r16
        LDI r16, 0x04   ; ADCSRB: ADTS = Timer/Counter0 overflow
        STS 0x7b, r16
        LDI r16, 0xa7   ; ADCSRA: ADEN, ADATE, clk/128
        STS 0x7a, r16
        LDI r16, {smcr}
        OUT 0x33, r16   ; SMCR: SE and the mode
        SLEEP
        INC r20
").Compile ();
		Cpu.LoadProgram (program.Program);
		var decoder = new AVR8Sharp.Core.Decoders.NativeLutDecoder ();
		decoder.RunUntil (Cpu, 100);
		Assert.That (Cpu.IsSleeping, Is.True);

		decoder.RunUntil (Cpu, 100 + 26 * (ulong)Adck);

		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[config.ADCSRA] & 0x10, Is.EqualTo (0x10), "ADIF: a conversion ran");
			Assert.That (Cpu.Mmio.Data[config.ADCL] | Cpu.Mmio.Data[config.ADCH] << 8, Is.EqualTo (512));
		});
	}

	[Test (Description = "Free running (ADTS = 000): entering idle starts the first conversion, timed as one started by ADSC (25 ADC clocks from the next edge), and the chain goes on; a conversion already running is not started twice")]
	public void Free_Running_Started_By_Sleep_Goes_On ()
	{
		var adc = new AdcPeripheral (Cpu, AdcPeripheral.AdcConfig);
		adc.ChannelValues[0] = 2.5;
		var program = new AsmProgram (@"
        LDI r16, 0x40   ; ADMUX: AVcc, ADC0
        STS 0x7c, r16
        LDI r16, 0xa7   ; ADCSRA: ADEN, ADATE, clk/128; ADTS = 000
        STS 0x7a, r16
        LDI r16, 0x01
        OUT 0x33, r16   ; SMCR: SE, idle
        SLEEP
        SLEEP
").Compile ();
		Cpu.LoadProgram (program.Program);
		var samples = new List<ulong> ();
		adc.ReadChannelVolts = channel => { samples.Add (Cpu.EventCycle); return 2.5; };
		var decoder = new AVR8Sharp.Core.Decoders.NativeLutDecoder ();
		decoder.RunUntil (Cpu, 100 + 25 * (ulong)Adck + 3 * 13 * (ulong)Adck);
		// The STS that writes ADCSRA runs in cycles 4 and 5 (LDI 0, STS 1 and 2, LDI 3, STS 4 and 5) and writes in its second
		// ("The internal data SRAM access is performed in two clkCPU cycles", Figure 8-4); the write lands at the end of
		// cycle 5, and "The prescaler starts counting from the moment the ADC is switched on by setting the ADEN bit": from 6.
		// SLEEP runs in cycle 8 and the mode is entered at its end, 9. The first rising edge after it is at 6 + 64, the
		// sample-and-hold 13.5 ADC clocks later; the free running ones 1.5 clocks into each next conversion
		const ulong start = 6 + Adck / 2;
		Assert.That (samples, Is.EqualTo (new[] {
			start + 27 * Adck / 2,
			start + 25 * Adck + 3 * Adck / 2,
			start + 38 * Adck + 3 * Adck / 2,
			start + 51 * Adck + 3 * Adck / 2,
		}));
	}
}
