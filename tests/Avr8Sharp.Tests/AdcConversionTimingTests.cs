using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The ADC clock on its grid: the prescaler starts with ADEN, a conversion started by ADSC begins at the next
/// rising edge, an auto trigger resets the prescaler, and the CKADC2 synchronisation of the ATmega2560's
/// differential conversions. The ADC clock is taken to rise n/2 CPU cycles after a reset of the prescaler and
/// every n cycles after that (n the division factor).
/// </summary>
[TestFixture]
public class AdcConversionTiming : AvrTestBase
{
	const int ADEN = 1 << 7;
	const int ADSC = 1 << 6;
	const int ADATE = 1 << 5;
	const int ADIF = 1 << 4;
	const int ADPS_128 = 7;
	const int REFS0 = 1 << 6;
	const int Adck = 128;

	private AdcPeripheral _adc;
	private AdcConfig _config;
	private readonly List<ulong> _sampled = new();

	private void Use (AdcConfig config)
	{
		_config = config;
		_sampled.Clear ();
		_adc = new AdcPeripheral (Cpu, config);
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

	private void WriteAt (ulong cycle, ushort address, int value)
	{
		RunTo (cycle);
		Cpu.WriteData (address, (byte)value);
	}

	private bool Done => (Cpu.Mmio.Data[_config.ADCSRA] & ADIF) != 0;

	private int Result => Cpu.Mmio.Data[_config.ADCL] | (Cpu.Mmio.Data[_config.ADCH] << 8);

	// Asserts that the conversion in flight ends at exactly `end`
	private void EndsAt (ulong end)
	{
		RunTo (end - 1);
		Assert.That (Done, Is.False, $"not done at {end - 1}");
		RunTo (end);
		Assert.That (Done, Is.True, $"done at {end}");
	}

	private void ClearAdif (int extra = 0) => Cpu.WriteData (_config.ADCSRA, (byte)(ADEN | ADIF | ADPS_128 | extra));

	// Item 1: the phase of the prescaler

	[TestCase (10UL, 64UL, Description = "ADSC 10 cycles after ADEN: the ADC clock first rises at 64")]
	[TestCase (63UL, 64UL)]
	[TestCase (64UL, 192UL, Description = "ADSC written on a rising edge waits for the following one")]
	[TestCase (65UL, 192UL)]
	public void Adsc_Starts_At_The_Next_Rising_Edge_After_Aden (ulong adsc, ulong start)
	{
		Use (AdcPeripheral.AdcConfig);
		WriteAt (0, _config.ADCSRA, ADEN | ADPS_128);
		WriteAt (adsc, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		RunTo (start + 27 * Adck / 2);
		Assert.That (_sampled, Is.EqualTo (new[] { start + 27 * Adck / 2 }), "sample-and-hold 13.5 ADC clocks after the start");
		EndsAt (start + 25 * Adck);
	}

	[Test (Description = "A normal conversion starts at the next edge of the grid laid down by ADEN")]
	public void Normal_Conversion_Keeps_The_Grid ()
	{
		Use (AdcPeripheral.AdcConfig);
		WriteAt (1000, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (1000 + Adck / 2 + 25 * Adck);
		ClearAdif ();
		// Edges at 1064 + 128 k; 5000 lies 3936 = 30.75 ADC clocks past 1064, so the next is at 1064 + 31 * 128
		WriteAt (5000, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		var start = 1064UL + 31 * Adck;
		_sampled.Clear ();
		RunTo (start + 3 * Adck / 2);
		Assert.That (_sampled, Is.EqualTo (new[] { start + 3 * Adck / 2 }));
		EndsAt (start + 13 * Adck);
	}

	[Test (Description = "\"The prescaler ... is continuously reset when ADEN is low\": enabling it again lays a new grid")]
	public void Aden_Restarts_The_Prescaler ()
	{
		Use (AdcPeripheral.AdcConfig);
		WriteAt (0, _config.ADCSRA, ADEN | ADPS_128);
		WriteAt (500, _config.ADCSRA, ADPS_128);
		WriteAt (1001, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (1001 + Adck / 2 + 25 * Adck);
	}

	[Test (Description = "The prescaler counts the ADC's clock: while PRADC stops it, the grid stands still")]
	public void The_Prescaler_Stands_Still_With_Its_Clock ()
	{
		Use (AdcPeripheral.AdcConfig);
		WriteAt (0, _config.ADCSRA, ADEN | ADPS_128);
		RunTo (10);
		_adc.ClockGate.PowerReduced = true;
		RunTo (110);
		_adc.ClockGate.PowerReduced = false;
		WriteAt (120, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		// 20 cycles of the ADC clock have passed: its first edge comes 44 later
		EndsAt (164 + 25 * Adck);
	}

	[Test (Description = "\"When Auto Triggering is used, the prescaler is reset when the trigger event occurs\": a later ADSC conversion follows the new grid")]
	public void Auto_Trigger_Resets_The_Prescaler ()
	{
		Use (AdcPeripheral.AdcConfig);
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (Adck / 2 + 25 * Adck);
		Cpu.WriteData (_config.ADCSRB, 0x04);
		ClearAdif (ADATE);
		RunTo (4000);
		_adc.Trigger (AdcTriggerSource.Timer0Overflow);
		// Reset three cycles after the trigger, at 4003; sample-and-hold 2 ADC clocks and end 13.5 after that
		_sampled.Clear ();
		RunTo (4003 + 2 * Adck);
		Assert.That (_sampled, Is.EqualTo (new[] { 4003UL + 2 * Adck }));
		EndsAt (4003 + 27 * Adck / 2);
		Cpu.WriteData (_config.ADCSRB, 0x00);
		ClearAdif ();
		// The new grid has edges at 4067 + 128 k: ADSC at 6000 starts at 4067 + 16 * 128
		WriteAt (6000, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (4067 + 16 * Adck + 13 * Adck);
	}

	[Test (Description = "ATtiny24/44/84: \"Free Running conversion 2.5 14\" (Table 16-1, sample-and-hold and conversion time)")]
	public void AttinyX4_Free_Running_Takes_14_Clocks ()
	{
		Use (AdcPeripheral.AttinyX4AdcConfig);
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADATE | ADPS_128);
		var end = (ulong)(Adck / 2 + 25 * Adck);
		EndsAt (end);
		ClearAdif (ADATE);
		_sampled.Clear ();
		RunTo (end + 5 * Adck / 2 - 1);
		Assert.That (_sampled, Is.Empty);
		RunTo (end + 5 * Adck / 2);
		Assert.That (_sampled, Is.EqualTo (new[] { end + 5 * Adck / 2 }));
		EndsAt (end + 14 * Adck);
	}

	[Test (Description = "ATtiny85: free running conversions take 13 ADC clocks and sample 1.5 in (Free Running Conversion figure)")]
	public void Attiny85_Free_Running_Takes_13_Clocks ()
	{
		Use (AdcPeripheral.Attiny85AdcConfig);
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADATE | ADPS_128);
		var end = (ulong)(Adck / 2 + 25 * Adck);
		EndsAt (end);
		ClearAdif (ADATE);
		_sampled.Clear ();
		RunTo (end + 3 * Adck / 2);
		Assert.That (_sampled, Is.EqualTo (new[] { end + 3 * Adck / 2 }));
		EndsAt (end + 13 * Adck);
	}

	[Test (Description = "\"The channel and reference selection is continuously updated until a conversion is started\": ADMUX written after ADSC but before the next edge selects the channel")]
	public void Admux_Before_The_Start_Edge_Selects_The_Channel ()
	{
		Use (AdcPeripheral.AdcConfig);
		_adc.ChannelValues[0] = 1.0;
		_adc.ChannelValues[1] = 2.5;
		Cpu.WriteData (_config.ADMUX, REFS0);
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		WriteAt (63, _config.ADMUX, REFS0 | 1);
		RunTo (Adck / 2 + 25 * Adck);
		Assert.That (Result, Is.EqualTo (512), "ADC1, selected before the start at 64");

		ClearAdif ();
		WriteAt (5000, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		WriteAt (5100, _config.ADMUX, REFS0);   // after the start at 5056: locked
		RunTo (5100 + 14 * Adck);
		Assert.That (Result, Is.EqualTo (512), "still ADC1");
	}

	// Item 2: CKADC2 on the ATmega2560

	private void FirstConversion2560 ()
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		_adc.ChannelValues[1] = 0.5;
		Cpu.WriteData (_config.ADMUX, REFS0 | 0x10);   // ADC0 - ADC1, gain 1
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		// Edge k (from 1) at 64 + 128 (k - 1); CKADC2 toggles on each, so it is high after an odd number of edges
		EndsAt (Adck / 2 + 25 * Adck);   // at 3264, edge 26: CKADC2 low
		ClearAdif ();
		_sampled.Clear ();
	}

	[Test (Description = "ATmega2560: \"A conversion initiated by the user ... when CKADC2 is low will take the same amount of time as a single ended conversion\"")]
	public void Mega2560_Differential_With_Ckadc2_Low_Takes_13 ()
	{
		FirstConversion2560 ();
		WriteAt (3300, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		const ulong start = 3392;
		RunTo (start + 3 * Adck / 2);
		Assert.That (_sampled, Is.EqualTo (new[] { start + 3 * Adck / 2, start + 3 * Adck / 2 }), "both sides at 1.5");
		EndsAt (start + 13 * Adck);
	}

	[Test (Description = "ATmega2560: \"A conversion initiated by the user when CKADC2 is high will take 14 ADC clock cycles\", sampled at 2.5 (Table 26-1)")]
	public void Mega2560_Differential_With_Ckadc2_High_Takes_14 ()
	{
		FirstConversion2560 ();
		WriteAt (3400, _config.ADCSRA, ADEN | ADSC | ADPS_128);   // after edge 27 at 3392: CKADC2 high
		const ulong start = 3520;
		RunTo (start + 5 * Adck / 2 - 1);
		Assert.That (_sampled, Is.Empty);
		RunTo (start + 5 * Adck / 2);
		Assert.That (_sampled, Has.Count.EqualTo (2));
		EndsAt (start + 14 * Adck);
	}

	[Test (Description = "ATmega2560: a single ended conversion takes 13 ADC clocks whatever CKADC2 is")]
	public void Mega2560_Single_Ended_Ignores_Ckadc2 ()
	{
		FirstConversion2560 ();
		Cpu.WriteData (_config.ADMUX, REFS0);
		WriteAt (3400, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (3520 + 13 * Adck);
	}

	[Test (Description = "ATmega2560: \"all automatically started (that is, all but the first) Free Running conversions will take 14 ADC clock cycles\"")]
	public void Mega2560_Differential_Free_Running_Takes_14 ()
	{
		FirstConversion2560 ();
		WriteAt (3300, _config.ADCSRA, ADEN | ADSC | ADATE | ADPS_128);
		const ulong end = 3392 + 13 * Adck;   // the first, user started with CKADC2 low
		EndsAt (end);
		ClearAdif (ADATE);
		_sampled.Clear ();
		RunTo (end + 5 * Adck / 2);
		Assert.That (_sampled, Is.EqualTo (new[] { end + 5 * Adck / 2, end + 5 * Adck / 2 }));
		EndsAt (end + 14 * Adck);
		ClearAdif (ADATE);
		EndsAt (end + 28 * Adck);
	}

	// Item 6: REFS on the ATtinies, ADLAR

	[Test (Description = "ATtiny25/45/85: \"Whenever these bits are changed, the next conversion will take 25 ADC clock cycles\" (REFS2:0)")]
	public void Attiny85_Refs_Change_Extends_The_Next_Conversion ()
	{
		Use (AdcPeripheral.Attiny85AdcConfig);
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (Adck / 2 + 25 * Adck);
		ClearAdif ();
		Cpu.WriteData (_config.ADMUX, 0x80);   // REFS1: 1.1 V
		WriteAt (3300, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (3392 + 25 * Adck);
		ClearAdif ();
		Cpu.WriteData (_config.ADMUX, 0x81);   // the channel alone: a normal conversion
		WriteAt (6600, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (6720 + 13 * Adck);
	}

	[Test (Description = "ATtiny24/44/84: REFS changed during a conversion takes effect after it, and the conversion after it is extended")]
	public void AttinyX4_Refs_Change_During_A_Conversion_Extends_The_One_After ()
	{
		Use (AdcPeripheral.AttinyX4AdcConfig);
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (Adck / 2 + 25 * Adck);
		ClearAdif ();
		WriteAt (3300, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		WriteAt (3500, _config.ADMUX, 0x80);   // REFS1 during the conversion that started at 3392
		EndsAt (3392 + 13 * Adck);
		ClearAdif ();
		WriteAt (6000, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (6080 + 25 * Adck);
	}

	[Test (Description = "ATmega328P: a change of REFS does not extend the next conversion; the datasheet says so only of the ATtinies")]
	public void Mega328_Refs_Change_Does_Not_Extend ()
	{
		Use (AdcPeripheral.AdcConfig);
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (Adck / 2 + 25 * Adck);
		ClearAdif ();
		Cpu.WriteData (_config.ADMUX, 0xc0);
		WriteAt (3300, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		EndsAt (3392 + 13 * Adck);
	}

	[Test (Description = "\"Changing the ADLAR bit will affect the ADC Data Register immediately, regardless of any ongoing conversions\"")]
	public void Adlar_Rearranges_The_Result_At_Once ()
	{
		Use (AdcPeripheral.AdcConfig);
		_adc.ChannelValues[0] = 3.0;   // 614 = 0x266
		Cpu.WriteData (_config.ADMUX, REFS0);
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		RunTo (Adck / 2 + 25 * Adck);
		Assert.That (Result, Is.EqualTo (0x266));
		Cpu.WriteData (_config.ADMUX, REFS0 | 0x20);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[_config.ADCH], Is.EqualTo (0x99), "ADC9:2");
			Assert.That (Cpu.Mmio.Data[_config.ADCL], Is.EqualTo (0x80), "ADC1:0 in bits 7:6");
		});
		Cpu.WriteData (_config.ADMUX, REFS0);
		Assert.That (Result, Is.EqualTo (0x266));
	}

	[Test (Description = "ATtiny24/44/84: ADLAR is in ADCSRB and rearranges the result as well")]
	public void AttinyX4_Adlar_In_Adcsrb_Rearranges_The_Result ()
	{
		Use (AdcPeripheral.AttinyX4AdcConfig);
		_adc.ChannelValues[0] = 3.0;
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		RunTo (Adck / 2 + 25 * Adck);
		Cpu.WriteData (_config.ADCSRB, 0x10);
		Assert.That (Cpu.Mmio.Data[_config.ADCH], Is.EqualTo (0x99));
	}
}
