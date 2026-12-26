using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using AVR8Sharp.Core.Utils;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

[TestFixture]
public class AdcFidelity : AvrTestBase
{
	const int ADEN = 1 << 7;
	const int ADSC = 1 << 6;
	const int ADATE = 1 << 5;
	const int ADIF = 1 << 4;
	const int ADPS_128 = 7;
	const int REFS0 = 1 << 6;
	const int Adck = 128; // CPU cycles per ADC clock with ADPS = 111

	private AdcPeripheral _adc;
	private AdcConfig _config;
	private readonly List<(ulong Cycle, int Channel)> _asked = new();

	private void Use (AdcConfig config)
	{
		_config = config;
		_asked.Clear ();
		_adc = new AdcPeripheral (Cpu, config);
	}

	private void AskThroughHook () =>
		_adc.ReadChannelVolts = channel => {
			_asked.Add ((Cpu.Cycles, channel));
			return _adc.ChannelValues[channel];
		};

	private void Start (int extra = 0) => Cpu.WriteData (_config.ADCSRA, (byte)(ADEN | ADSC | ADPS_128 | extra));

	private void RunTo (ulong cycle)
	{
		Cpu.Cycles = cycle;
		Cpu.Tick ();
	}

	private bool Done => (Cpu.Mmio.Data[_config.ADCSRA] & ADIF) != 0;

	private int Result => Cpu.Mmio.Data[_config.ADCL] | (Cpu.Mmio.Data[_config.ADCH] << 8);

	private int Convert ()
	{
		var start = Cpu.Cycles;
		Start ();
		RunTo (start + 25 * Adck);
		Cpu.WriteData (_config.ADCSRA, (byte)(ADEN | ADIF | ADPS_128));
		return Result;
	}

	// Register layout of the ATtiny configurations

	[Test (Description = "ATtiny85: REFS2 is ADMUX bit 4 and MUX3 is bit 3 (datasheet 17.13.1)")]
	public void Attiny85_Refs2_Is_Admux_Bit_4 ()
	{
		Use (AdcPeripheral.Attiny85AdcConfig);
		Cpu.WriteData (0x27, 0x90); // REFS1 | REFS2
		Assert.That (_adc.ReferenceVoltageType, Is.EqualTo (AdcReference.Internal2V56));
		Cpu.WriteData (0x27, 0x88); // REFS1 | MUX3
		Assert.That (_adc.ReferenceVoltageType, Is.EqualTo (AdcReference.Internal1V1));
	}

	[Test (Description = "ATtiny85: unipolar differential saturates at zero, IPR swaps the inputs, BIN gives two's complement")]
	public void Attiny85_Differential_Unipolar_Ipr_And_Bipolar ()
	{
		Use (AdcPeripheral.Attiny85AdcConfig);
		Cpu.WriteData (0x27, 0x0b); // ADC0 - ADC1, gain 20, Vcc reference
		_adc.ChannelValues[0] = 0.1;
		Assert.That (Convert (), Is.EqualTo (409), "0.1 V * 20 * 1024 / 5 V");

		Cpu.WriteData (0x23, 0x20); // IPR
		Assert.That (Convert (), Is.EqualTo (0), "reversed, the difference is negative and saturates at zero");

		Cpu.WriteData (0x23, 0x80); // BIN
		_adc.ChannelValues[0] = 0;
		_adc.ChannelValues[1] = 0.1;
		Assert.That (Convert (), Is.EqualTo (-205 & 0x3ff), "-0.1 V * 20 * 512 / 5 V in two's complement");
	}

	[Test (Description = "ATtiny85: analogRead built by avr-gcc finishes and reads ADC1")]
	public void Attiny85_Firmware_AnalogRead ()
	{
		// ADMUX = 1; ADCSRA = ADEN | ADPS2 | ADPS1; ADCSRA |= ADSC; while (ADCSRA & ADSC); GPIOR0 = ADCL; GPIOR1 = ADCH;
		const string hex = ":1000000081E087B986E886B9369A3699FECF84B101\n:0800100081BB85B182BBFFCF6B\n:00000001FF\n";
		var flash = new byte[Cpu.ProgBytes.Length];
		IntelHex.Parse (hex, flash);
		Cpu.LoadProgram (flash);
		Use (AdcPeripheral.Attiny85AdcConfig);
		_adc.ChannelValues[1] = 2.5;

		new TestProgramRunner (Cpu).RunInstructions (5000);

		Assert.That (Cpu.Pc * 2, Is.EqualTo (0x16), "past the ADSC loop");
		Assert.That (Cpu.Mmio.Data[0x31] | (Cpu.Mmio.Data[0x32] << 8), Is.EqualTo (512));
	}

	[Test (Description = "ATtiny84: MUX5 is in ADMUX (100010 selects the temperature sensor) and ADLAR is ADCSRB bit 4")]
	public void AttinyX4_Mux5_In_Admux_And_Adlar_In_Adcsrb ()
	{
		Use (AdcPeripheral.AttinyX4AdcConfig);
		_adc.TemperatureVoltage = 0.5;
		Cpu.WriteData (0x23, 0x10); // ADLAR
		Cpu.WriteData (0x27, 0x22); // ADC8, Vcc reference
		Convert ();
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[0x25], Is.EqualTo (102 >> 2), "ADCH left adjusted");
			Assert.That (Cpu.Mmio.Data[0x24], Is.EqualTo ((102 << 6) & 0xff), "ADCL left adjusted");
		});
	}

	[Test (Description = "ATtiny84: MUX5 reverses a differential pair (datasheet table 16-5)")]
	public void AttinyX4_Mux5_Reverses_The_Pair ()
	{
		Use (AdcPeripheral.AttinyX4AdcConfig);
		_adc.ChannelValues[3] = 0.5;
		Cpu.WriteData (0x27, 0x0a); // ADC0 - ADC3, gain 1
		Assert.That (Convert (), Is.EqualTo (0));
		Cpu.WriteData (0x27, 0x2a); // ADC3 - ADC0, gain 1
		Assert.That (Convert (), Is.EqualTo (102));
	}

	[Test (Description = "ATtiny13: REFS0 alone selects the reference; ADMUX bit 7 is reserved")]
	public void Attiny13_Refs0_Selects_The_Internal_Reference ()
	{
		Use (AdcPeripheral.Attiny13AdcConfig);
		_adc.ChannelValues[3] = 0.55;
		Cpu.WriteData (0x27, 0xc3); // reserved bit 7, REFS0, ADC3
		Assert.That (_adc.ReferenceVoltageType, Is.EqualTo (AdcReference.Internal1V1));
		Assert.That (Convert (), Is.EqualTo (512));
	}

	// ATmega2560 differential channels

	[Test (Description = "ATmega2560: MUX 001001 is ADC1 - ADC0 with gain 10, scaled by 512")]
	public void Mega2560_Differential_Gain_10 ()
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		_adc.ChannelValues[0] = 0.1;
		_adc.ChannelValues[1] = 0.2;
		Cpu.WriteData (0x7c, REFS0 | 0x09);
		Assert.That (Convert (), Is.EqualTo (102));
	}

	[Test (Description = "ATmega2560: a negative difference reads in two's complement")]
	public void Mega2560_Differential_Negative_Is_Twos_Complement ()
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		_adc.ChannelValues[1] = 1.0;
		Cpu.WriteData (0x7c, REFS0 | 0x10); // ADC0 - ADC1, gain 1
		Assert.That (Convert (), Is.EqualTo (-103 & 0x3ff));
	}

	[Test (Description = "ATmega2560: MUX5 with 001011 is ADC9 - ADC8 with gain 200")]
	public void Mega2560_Differential_Upper_Bank_Gain_200 ()
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		_adc.ChannelValues[9] = 0.005;
		Cpu.WriteData (0x7b, 0x08);
		Cpu.WriteData (0x7c, REFS0 | 0x0b);
		Assert.That (Convert (), Is.EqualTo (102));
	}

	// The moment of the sample-and-hold

	[Test (Description = "The first conversion samples 13.5 ADC clocks after it starts")]
	public void First_Conversion_Samples_At_13_5_Clocks ()
	{
		Use (AdcPeripheral.AdcConfig);
		AskThroughHook ();
		var start = Cpu.Cycles;
		Start ();
		RunTo (start + 27 * Adck / 2 - 1);
		Assert.That (_asked, Is.Empty);
		RunTo (start + 27 * Adck / 2);
		Assert.That (_asked, Is.EqualTo (new[] { (start + 27 * Adck / 2, 0) }));
	}

	[Test (Description = "A normal conversion samples 1.5 ADC clocks after it starts and ends after 13")]
	public void Normal_Conversion_Samples_At_1_5_Clocks ()
	{
		Use (AdcPeripheral.AdcConfig);
		Convert ();
		AskThroughHook ();
		var start = Cpu.Cycles;
		Start ();
		RunTo (start + 3 * Adck / 2);
		Assert.That (_asked, Is.EqualTo (new[] { (start + 3 * Adck / 2, 0) }));
		RunTo (start + 13 * Adck - 1);
		Assert.That (Done, Is.False);
		RunTo (start + 13 * Adck);
		Assert.That (Done, Is.True);
	}

	[Test (Description = "The voltage converted is the one present at the sample-and-hold, not at the start")]
	public void Voltage_Is_Taken_At_The_Sample ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (0x7c, REFS0);
		var start = Cpu.Cycles;
		Start ();
		RunTo (start + 10 * Adck);
		_adc.ChannelValues[0] = 2.5;
		RunTo (start + 25 * Adck);
		Assert.That (Result, Is.EqualTo (512));
	}

	[Test (Description = "A differential input asks the hook once per side, positive first")]
	public void Differential_Asks_Once_Per_Side ()
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		AskThroughHook ();
		Cpu.WriteData (0x7c, REFS0 | 0x09); // ADC1 - ADC0
		Convert ();
		Assert.That (_asked.Select (a => a.Channel), Is.EqualTo (new[] { 1, 0 }));
	}

	[Test (Description = "Free running conversions sample 2.5 ADC clocks after the previous one ends and take 13")]
	public void Free_Running_Samples_At_2_5_Clocks ()
	{
		Use (AdcPeripheral.AdcConfig);
		Convert ();
		AskThroughHook ();
		var start = Cpu.Cycles;
		Start (ADATE); // ADTS = 000
		RunTo (start + 13 * Adck);
		_asked.Clear ();
		RunTo (start + 13 * Adck + 5 * Adck / 2);
		Assert.That (_asked, Is.EqualTo (new[] { (start + 13 * Adck + 5 * Adck / 2, 0) }));
		Cpu.WriteData (_config.ADCSRA, ADEN | ADATE | ADIF | ADPS_128);
		RunTo (start + 26 * Adck - 1);
		Assert.That (Done, Is.False);
		RunTo (start + 26 * Adck);
		Assert.That (Done, Is.True);
	}

	// Auto trigger

	[Test (Description = "An auto-triggered conversion samples after 2 ADC clocks, ends after 13.5 and holds ADSC meanwhile")]
	public void Auto_Triggered_Conversion_Takes_13_5_Clocks ()
	{
		Use (AdcPeripheral.AdcConfig);
		Convert ();
		AskThroughHook ();
		Cpu.WriteData (0x7b, 0x04); // Timer0 overflow
		Cpu.WriteData (_config.ADCSRA, ADEN | ADATE | ADPS_128);
		var start = Cpu.Cycles;
		_adc.Trigger (AdcTriggerSource.Timer0Overflow);
		Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.EqualTo (ADSC));
		_adc.Trigger (AdcTriggerSource.Timer0Overflow); // ignored while converting
		RunTo (start + 2 * Adck);
		Assert.That (_asked, Is.EqualTo (new[] { (start + 2 * Adck, 0) }));
		RunTo (start + 27 * Adck / 2 - 1);
		Assert.That (Done, Is.False);
		RunTo (start + 27 * Adck / 2);
		Assert.That (Done, Is.True);
		Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.Zero);
	}

	[Test (Description = "ATtiny85: ADTS 110 is the pin change interrupt, not Timer1 overflow (datasheet table 17-6)")]
	public void Attiny85_Has_Its_Own_Trigger_Table ()
	{
		Use (AdcPeripheral.Attiny85AdcConfig);
		Cpu.WriteData (0x23, 0x06);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADATE | ADPS_128);
		_adc.Trigger (AdcTriggerSource.Timer1Overflow);
		Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.Zero, "Timer1 overflow is not a source on the ATtiny85");
		_adc.Trigger (AdcTriggerSource.PinChange);
		Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.EqualTo (ADSC));
	}

	// Data register lock and ADEN

	[Test (Description = "After ADCL is read the data registers keep their value until ADCH is read; a result in between is lost")]
	public void Reading_Adcl_Locks_The_Data_Registers ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (0x7c, REFS0);
		_adc.ChannelValues[0] = 2.5;
		Assert.That (Convert (), Is.EqualTo (512));

		Cpu.ReadData (0x78);
		_adc.ChannelValues[0] = 1.25;
		var start = Cpu.Cycles;
		Start ();
		RunTo (start + 13 * Adck);
		Assert.That (Done, Is.True, "ADIF is set even though the result is lost");
		Assert.That (Result, Is.EqualTo (512));

		Cpu.ReadData (0x79);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADIF | ADPS_128);
		start = Cpu.Cycles;
		Start ();
		RunTo (start + 13 * Adck);
		Assert.That (Result, Is.EqualTo (256));
	}

	[Test (Description = "Clearing ADEN during a conversion terminates it: no result, no ADIF, ADSC reads zero")]
	public void Clearing_Aden_Terminates_The_Conversion ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (0x7c, REFS0);
		_adc.ChannelValues[0] = 2.5;
		var start = Cpu.Cycles;
		Start ();
		RunTo (start + 20 * Adck);
		Cpu.WriteData (_config.ADCSRA, (byte)(Cpu.ReadData (_config.ADCSRA) & ~ADEN)); // what cbi does
		RunTo (start + 50 * Adck);
		Assert.Multiple (() => {
			Assert.That (Done, Is.False);
			Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.Zero);
			Assert.That (Result, Is.Zero);
		});
	}

	[Test (Description = "Enabled conversions, triggered and free running, with data register reads, allocate nothing")]
	public void Conversions_Do_Not_Allocate ()
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		_adc.ReadChannelVolts = channel => 1.0;
		Cpu.WriteData (0x7c, REFS0 | 0x09);
		Cpu.WriteData (0x7b, 0x04);
		void Repetition ()
		{
			Cpu.WriteData (_config.ADCSRA, ADEN | ADATE | ADIF | ADPS_128);
			_adc.Trigger (AdcTriggerSource.Timer0Overflow);
			RunTo (Cpu.Cycles + 30 * Adck);
			Cpu.ReadData (0x78);
			Cpu.ReadData (0x79);
		}
		for (var i = 0; i < 100; i++) Repetition ();
		GC.Collect ();
		var before = GC.GetAllocatedBytesForCurrentThread ();
		for (var i = 0; i < 1000; i++) Repetition ();
		Assert.That (GC.GetAllocatedBytesForCurrentThread () - before, Is.Zero);
	}
}
