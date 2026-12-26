using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Third datasheet audit: the ADC chapters of the ATtiny25/45/85 (17) and the ATtiny24/44/84 (16), on each chip's
/// own configuration. Timing, the register bits and the conversion results by the chapters' formulas.
/// </summary>
public abstract class Audit3AdcTinyConversion : AvrTestBase
{
	protected const int ADEN = 1 << 7, ADSC = 1 << 6, ADATE = 1 << 5, ADIF = 1 << 4, ADIE = 1 << 3;
	protected const ushort ADMUX = 0x27, ADCSRA = 0x26, ADCSRB = 0x23, ADCL = 0x24, ADCH = 0x25;

	private readonly string _chip;
	protected AdcPeripheral _adc = null!;
	private AdcConfig _config = null!;
	protected readonly List<ulong> _sampled = new ();
	private int _adps = 7;

	protected Audit3AdcTinyConversion (string chip) => _chip = chip;

	protected bool T85 => _chip == "t85";
	private ulong N => _adps switch { 0 or 1 => 2UL, _ => 1UL << _adps };

	protected override void SetupPeripherals ()
	{
		_config = T85 ? AdcPeripheral.Attiny85AdcConfig : AdcPeripheral.AttinyX4AdcConfig;
		_adc = new AdcPeripheral (Cpu, _config);
		_sampled.Clear ();
		_adc.ReadChannelVolts = channel => {
			_sampled.Add (Cpu.EventCycle);
			return _adc.ChannelValues[channel];
		};
		_adps = 7;
	}

	protected void RunTo (ulong cycle)
	{
		Cpu.Cycles = cycle;
		Cpu.Tick ();
	}

	protected void WriteAt (ulong cycle, ushort address, int value)
	{
		RunTo (cycle);
		Cpu.WriteData (address, (byte)value);
	}

	protected void Csra (int bits) => Cpu.WriteData (ADCSRA, (byte)(bits | _adps));
	protected bool Done => (Cpu.Mmio.Data[ADCSRA] & ADIF) != 0;
	protected bool Busy => (Cpu.ReadData (ADCSRA) & ADSC) != 0;
	protected int Result => Cpu.Mmio.Data[ADCL] | (Cpu.Mmio.Data[ADCH] << 8);

	// The ADC clock rises n/2 cycles after the prescaler reset (ADEN at cycle 0 here) and every n after
	protected ulong NextEdge (ulong now, ulong origin = 0) =>
		now < origin + N / 2 ? origin + N / 2 : origin + N / 2 + ((now - origin - N / 2) / N + 1) * N;

	protected void EndsAt (ulong end)
	{
		RunTo (end - 1);
		Assert.That (Done, Is.False, $"not done at {end - 1}");
		Assert.That (Busy, Is.True, $"ADSC reads one at {end - 1}");
		RunTo (end);
		Assert.That (Done, Is.True, $"done at {end}");
	}

	// ADLAR: ADMUX bit 5 on the ATtiny85, ADCSRB bit 4 on the ATtiny84
	private void Adlar (bool on)
	{
		if (T85) Cpu.WriteData (ADMUX, (byte)((Cpu.Mmio.Data[ADMUX] & ~0x20) | (on ? 0x20 : 0)));
		else Cpu.WriteData (ADCSRB, (byte)((Cpu.Mmio.Data[ADCSRB] & ~0x10) | (on ? 0x10 : 0)));
	}

	// A single conversion, the first after ADEN or not, waited for and acknowledged
	protected int Convert ()
	{
		var start = Cpu.Cycles;
		Csra (ADEN | ADSC);
		RunTo (start + 27 * 128);
		Assert.That (Done, Is.True);
		Csra (ADEN | ADIF);
		return Result;
	}

	[Test (Description = "17.13 / 16.13 Register Description: ADMUX, ADCSRA, ADCSRB, ADCH, ADCL and the result all have the initial value 0")]
	public void Initial_Values_Are_Zero ()
	{
		foreach (var address in new[] { ADMUX, ADCSRA, ADCSRB, ADCL, ADCH })
			Assert.That (Cpu.ReadData (address), Is.Zero, $"0x{address:x2}");
	}

	[TestCase (0, 2)]
	[TestCase (1, 2)]
	[TestCase (2, 4)]
	[TestCase (3, 8)]
	[TestCase (4, 16)]
	[TestCase (5, 32)]
	[TestCase (6, 64)]
	[TestCase (7, 128)]
	[Description ("Table 17-5 / 16-6, ADPS2:0 and the division factor; Table 17-1 / 16-1: first conversion sample-and-hold 13.5 and " +
	              "25 cycles, normal conversion 1.5 and 13; \"The prescaler starts counting from the moment the ADC is switched on\"; " +
	              "\"the conversion starts at the following rising edge of the ADC clock cycle\"; Figures 17-4/17-5 and 16-4/16-5: " +
	              "ADSC clears, ADIF sets and ADCH/ADCL take the result together")]
	public void Prescaler_And_Conversion_Times (int adps, int factor)
	{
		_adps = adps;
		Assert.That (N, Is.EqualTo ((ulong)factor));
		Cpu.WriteData (ADMUX, 0x01);
		_adc.ChannelValues[1] = 1.25;
		WriteAt (0, ADCSRA, ADEN | ADSC | adps);
		var first = N / 2;
		EndsAt (first + 25 * N);
		Assert.That (_sampled, Is.EqualTo (new[] { first + 27 * N / 2 }), "sample-and-hold 13.5 ADC clocks in");
		Assert.That (Busy, Is.False, "ADSC cleared with ADIF");
		Assert.That (Result, Is.EqualTo (256));

		Csra (ADEN | ADIF);
		_adc.ChannelValues[1] = 2.5;
		_sampled.Clear ();
		var write = first + 25 * N + 3 * N + 1;
		WriteAt (write, ADCSRA, ADEN | ADSC | adps);
		var start = NextEdge (write);
		RunTo (start + 13 * N - 1);
		Assert.That (Result, Is.EqualTo (256), "the old result until the conversion completes");
		EndsAt (start + 13 * N);
		Assert.That (_sampled, Is.EqualTo (new[] { start + 3 * N / 2 }), "sample-and-hold 1.5 ADC clocks in");
		Assert.That (Result, Is.EqualTo (512));
	}

	[Test (Description = "17.13.2 / 16.13.2 ADSC: \"The first conversion after ADSC has been written after the ADC has been enabled ... will take 25 ADC clock cycles\"")]
	public void Adsc_Written_Later_Than_Aden_Is_Still_The_First ()
	{
		WriteAt (0, ADCSRA, ADEN | 7);
		WriteAt (1000, ADCSRA, ADEN | ADSC | 7);
		EndsAt (NextEdge (1000) + 25 * 128);
	}

	[Test (Description = "17.13.2 / 16.13.2 ADSC: \"Writing zero to this bit has no effect\"")]
	public void Writing_Zero_To_Adsc_Has_No_Effect ()
	{
		WriteAt (0, ADCSRA, ADEN | ADSC | 7);
		WriteAt (1000, ADCSRA, ADEN | 7);
		Assert.That (Busy, Is.True);
		EndsAt (64 + 25 * 128);
	}

	[Test (Description = "17.13.2 / 16.13.2 ADIF: \"ADIF is cleared by writing a logical one to the flag. Beware that if doing a Read-Modify-Write on ADCSRA, a pending interrupt can be disabled\"; a zero written leaves it")]
	public void Adif_Write_One_And_Read_Modify_Write ()
	{
		Convert ();
		WriteAt (Cpu.Cycles, ADCSRA, ADEN | ADSC | 7);
		RunTo (Cpu.Cycles + 14 * 128);
		Assert.That (Done, Is.True);
		Csra (ADEN);
		Assert.That (Done, Is.True, "a zero written to ADIF leaves it");
		Cpu.WriteData (ADCSRA, (byte)(Cpu.ReadData (ADCSRA) | ADIE)); // what sbi ADCSRA, ADIE does
		Assert.That (Done, Is.False, "the read-modify-write cleared the pending flag");
	}

	[Test (Description = "17.13.2 / 16.13.2 ADEN: \"Turning the ADC off while a conversion is in progress, will terminate this conversion\"; " +
	                     "17.5 / 16.5: the prescaler \"is continuously reset when ADEN is low\", and the next conversion is a first one again")]
	public void Aden_Off_Terminates_And_On_Starts_Again ()
	{
		WriteAt (0, ADCSRA, ADEN | ADSC | 7);
		WriteAt (2000, ADCSRA, 7);
		RunTo (5000);
		Assert.That (Done, Is.False);
		Assert.That (Busy, Is.False);
		WriteAt (5003, ADCSRA, ADEN | ADSC | 7);
		EndsAt (5003 + 64 + 25 * 128);
	}

	protected void OneConversion ()
	{
		WriteAt (0, ADCSRA, ADEN | ADSC | 7);
		RunTo (64 + 25 * 128);
		Csra (ADEN | ADIF);
	}

	[Test (Description = "Table 17-1 / 16-1 Auto Triggered conversions, sample-and-hold 2 and 13.5 cycles; 17.5 / 16.5: \"the sample-and-hold takes place two ADC clock " +
	                     "cycles after the rising edge on the trigger source signal. Three additional CPU clock cycles are used for synchronization logic\"; " +
	                     "\"the prescaler is reset when the trigger event occurs\" (Figures 17-6 / 16-6)")]
	public void Auto_Triggered_Timing_And_Prescaler_Reset ()
	{
		OneConversion ();
		Cpu.WriteData (ADCSRB, 0x04); // Timer/Counter0 Overflow in both tables
		Csra (ADEN | ADATE);
		_sampled.Clear ();
		RunTo (4001);
		_adc.Trigger (AdcTriggerSource.Timer0Overflow);
		Assert.That (Busy, Is.True, "ADSC reads one, however the conversion was started");
		EndsAt (4001 + 3 + 27 * 64);
		Assert.That (_sampled, Is.EqualTo (new[] { 4001UL + 3 + 2 * 128 }));

		// The grid now runs from the reset: a later single conversion starts on it
		Csra (ADEN | ADIF);
		var origin = 4001UL + 3;
		WriteAt (8000, ADCSRA, ADEN | ADSC | 7);
		EndsAt (NextEdge (8000, origin) + 13 * 128);
	}

	[Test (Description = "17.4 / 16.4: \"If another positive edge occurs on the trigger signal during conversion, the edge will be ignored\"")]
	public void Edge_During_A_Conversion_Is_Ignored ()
	{
		OneConversion ();
		Cpu.WriteData (ADCSRB, 0x04);
		Csra (ADEN | ADATE);
		RunTo (4001);
		_adc.Trigger (AdcTriggerSource.Timer0Overflow);
		RunTo (4001 + 5 * 128);
		_adc.Trigger (AdcTriggerSource.Timer0Overflow);
		EndsAt (4001 + 3 + 27 * 64);
		RunTo (4001 + 3 + 27 * 64 + 1);
		Assert.That (Busy, Is.False, "nothing more was started");
	}

	[Test (Description = "17.4 / 16.4: \"If Auto Triggering is enabled, single conversions can be started by writing ADSC in ADCSRA to one\"")]
	public void Adsc_Starts_A_Single_Conversion_With_Adate ()
	{
		OneConversion ();
		Cpu.WriteData (ADCSRB, 0x04);
		WriteAt (4001, ADCSRA, ADEN | ADATE | ADSC | 7);
		Assert.That (Busy, Is.True);
		EndsAt (NextEdge (4001) + 13 * 128);
		RunTo (NextEdge (4001) + 13 * 128 + 1);
		Assert.That (Busy, Is.False, "no free running with ADTS = 100");
	}

	[Test (Description = "17.4 / 16.4 Free Running: \"The first conversion must be started by writing a logical one to the ADSC bit\"; \"the ADC will perform successive " +
	                     "conversions independently of whether the ADC Interrupt Flag, ADIF is cleared or not\"; 17.5 / 16.5: \"a new conversion will be started immediately after the " +
	                     "conversion completes, while ADSC remains high\"")]
	public void Free_Running ()
	{
		WriteAt (0, ADCSRA, ADEN | ADATE | 7);
		RunTo (10_000);
		Assert.That (Busy, Is.False, "ADATE with ADTS = 000 starts nothing by itself");

		Cpu.WriteData (ADMUX, 0x01);
		_adc.ChannelValues[1] = 1.25;
		WriteAt (10_001, ADCSRA, ADEN | ADATE | ADSC | 7);
		var end = NextEdge (10_001) + 25 * 128;
		var period = (T85 ? 13UL : 14UL) * 128;
		RunTo (end);
		Assert.That (Done && Busy, Is.True, "ADIF set and ADSC still high");
		Assert.That (Result, Is.EqualTo (256));
		_adc.ChannelValues[1] = 2.5;
		RunTo (end + period - 1);
		Assert.That (Result, Is.EqualTo (256));
		RunTo (end + period);
		Assert.That (Result, Is.EqualTo (512), "the next result, with ADIF never cleared");
		Assert.That (Busy, Is.True);
	}

	[Test (Description = "17.13.4 / 16.13.4 ADTS: \"Switching to Free Running mode (ADTS[2:0]=0) will not cause a trigger event, even if the ADC Interrupt Flag is set\"")]
	public void Switching_To_Free_Running_Is_No_Trigger ()
	{
		OneConversion ();
		WriteAt (4000, ADCSRA, ADEN | ADSC | 7);
		RunTo (4000 + 15 * 128);
		Assert.That (Done, Is.True);
		Cpu.WriteData (ADCSRB, 0x04);
		Csra (ADEN | ADATE);
		Cpu.WriteData (ADCSRB, 0x00);
		Assert.That (Busy, Is.False);
	}

	[Test (Description = "17.4 / 16.4: \"If a different data channel is selected while a conversion is in progress, the ADC will finish the current conversion before " +
	                     "performing the channel change\"; 17.6 / 16.6: \"Once the conversion starts, the channel and voltage reference selection is locked\"")]
	public void Channel_And_Reference_Written_During_A_Conversion_Wait ()
	{
		OneConversion ();
		Cpu.WriteData (ADMUX, 0x01);
		_adc.ChannelValues[1] = 1.25;
		_adc.ChannelValues[2] = 2.5;
		WriteAt (4001, ADCSRA, ADEN | ADSC | 7);
		var start = NextEdge (4001);
		WriteAt (start + 128, ADMUX, 0x02);
		RunTo (start + 13 * 128);
		Assert.That (Result, Is.EqualTo (256), "ADC1, the channel latched at the start");
		Csra (ADEN | ADIF);
		WriteAt (start + 14 * 128, ADCSRA, ADEN | ADSC | 7);
		RunTo (start + 30 * 128);
		Assert.That (Result, Is.EqualTo (512), "ADC2 on the next conversion");

		// The reference too: 1.1 V written during the conversion is not used by it
		Csra (ADEN | ADIF);
		_adc.ChannelValues[2] = 0.55;
		var write = start + 31 * 128;
		WriteAt (write, ADCSRA, ADEN | ADSC | 7);
		var s2 = NextEdge (write);
		WriteAt (s2 + 128, ADMUX, 0x82);
		RunTo (s2 + 13 * 128);
		Assert.That (Result, Is.EqualTo (113), "0.55 V against Vcc, 5 V: 112.64 LSB, the nearest code");
	}

	[Test (Description = "17.6.1 / 16.6.1 Free Running: \"wait for the first conversion to complete, and then change the channel selection. Since the next conversion has already " +
	                     "started automatically, the next result will reflect the previous channel selection. Subsequent conversions will reflect the new channel selection\"")]
	public void Free_Running_Channel_Change_After_The_First ()
	{
		Cpu.WriteData (ADMUX, 0x01);
		_adc.ChannelValues[1] = 1.25;
		_adc.ChannelValues[2] = 2.5;
		WriteAt (0, ADCSRA, ADEN | ADATE | ADSC | 7);
		var end = 64UL + 25 * 128;
		var period = (T85 ? 13UL : 14UL) * 128;
		WriteAt (end + 1, ADMUX, 0x02);
		RunTo (end + period);
		Assert.That (Result, Is.EqualTo (256), "the next result: ADC1");
		RunTo (end + 2 * period);
		Assert.That (Result, Is.EqualTo (512), "the one after: ADC2");
	}

	[Test (Description = "17.3 / 16.3: \"Once ADCL is read, ADC access to data registers is blocked ... the result from the conversion is lost. When ADCH is read, ADC access ... is " +
	                     "re-enabled\"; \"the interrupt will trigger even if the result is lost\"")]
	public void Reading_Adcl_Blocks_The_Data_Registers ()
	{
		Cpu.WriteData (ADMUX, 0x01);
		_adc.ChannelValues[1] = 1.25;
		Assert.That (Convert (), Is.EqualTo (256));
		Cpu.ReadData (ADCL);
		_adc.ChannelValues[1] = 2.5;
		var t = Cpu.Cycles;
		Csra (ADEN | ADSC);
		RunTo (t + 15 * 128);
		Assert.That (Done, Is.True, "ADIF set although the result is lost");
		Assert.That (Result, Is.EqualTo (256));
		Cpu.ReadData (ADCH);
		Csra (ADEN | ADIF);
		Assert.That (Convert (), Is.EqualTo (512));
	}

	[Test (Description = "17.13.2 / 16.13.2 ADCSRA: ADEN, ADATE, ADIE and ADPS2:0 are R/W and read back as written")]
	public void Adcsra_Reads_Back ()
	{
		Cpu.WriteData (ADCSRA, 0xaf);
		Assert.That (Cpu.ReadData (ADCSRA), Is.EqualTo (0xaf));
		Cpu.WriteData (ADCSRA, 0x00);
		Assert.That (Cpu.ReadData (ADCSRA), Is.Zero);
	}

	[Test (Description = "17.6 / 16.6: ADMUX \"can be safely updated ... b. During conversion, minimum one ADC clock cycle after the trigger event. c. After a conversion, " +
	                     "before the Interrupt Flag used as trigger source is cleared. When updating ADMUX in one of these conditions, the new settings will affect the next ADC conversion\"")]
	public void Admux_Updated_During_And_After_An_Auto_Triggered_Conversion ()
	{
		OneConversion ();
		Cpu.WriteData (ADMUX, 0x01);
		_adc.ChannelValues[1] = 1.25;
		_adc.ChannelValues[2] = 2.5;
		_adc.ChannelValues[3] = 3.75;
		Cpu.WriteData (ADCSRB, 0x04);
		Csra (ADEN | ADATE);
		RunTo (4001);
		_adc.Trigger (AdcTriggerSource.Timer0Overflow);
		WriteAt (4001 + 3 + 2 * 128 + 128, ADMUX, 0x02);
		RunTo (4001 + 3 + 27 * 64);
		Assert.That (Result, Is.EqualTo (256), "b: the conversion in progress keeps ADC1");
		Cpu.WriteData (ADMUX, 0x03);   // c: after the conversion, before the trigger comes again
		Csra (ADEN | ADATE | ADIF);
		RunTo (8001);
		_adc.Trigger (AdcTriggerSource.Timer0Overflow);
		RunTo (8001 + 3 + 27 * 64);
		Assert.That (Result, Is.EqualTo (768), "the next conversion: ADC3");
	}

	[Test (Description = "17.13.3 / 16.13.3 ADLAR = 0 and 1: the layout of ADC9:0 in ADCH and ADCL, unused bits zero; \"Changing the ADLAR bit will affect the ADC Data Register immediately\"")]
	public void Adlar_Layouts ()
	{
		Cpu.WriteData (ADMUX, 0x01);
		_adc.ChannelValues[1] = 5.0 * 0x2b5 / 1024;
		Assert.That (Convert (), Is.EqualTo (0x2b5));
		Assert.That ((Cpu.ReadData (ADCH), Cpu.ReadData (ADCL)), Is.EqualTo (((byte)0x02, (byte)0xb5)));
		Adlar (true);
		Assert.That ((Cpu.ReadData (ADCH), Cpu.ReadData (ADCL)), Is.EqualTo (((byte)0xad, (byte)0x40)));
		Adlar (false);
		Assert.That ((Cpu.ReadData (ADCH), Cpu.ReadData (ADCL)), Is.EqualTo (((byte)0x02, (byte)0xb5)));
	}

	[TestCase (0x00, 2.5, 512, Description = "Table 17-3 X00 / 16-3 00: VCC as the reference")]
	[TestCase (0x40, 1.0, 512, Description = "Table 17-3 X01 / 16-3 01: the external reference at AREF (2 V here)")]
	[TestCase (0x80, 0.55, 512, Description = "Table 17-3 010 / 16-3 10: internal 1.1 V")]
	[TestCase (0x00, 6.0, 0x3ff, Description = "17.6.2 / 16.6.2: \"Single ended channels that exceed VREF will result in codes close to 0x3FF\"")]
	[TestCase (0x00, 0.0, 0, Description = "17.11.1 / 16.11.1: \"0x000 represents analog ground\"")]
	public void Single_Ended_Against_Each_Reference (int refs, double volts, int expected)
	{
		_adc.Aref = 2.0;
		Cpu.WriteData (ADMUX, (byte)(refs | 0x01));
		_adc.ChannelValues[1] = volts;
		Assert.That (Convert (), Is.EqualTo (expected), "ADC = VIN * 1024 / VREF");
	}

	[Test (Description = "Table 17-4 1100 / 16-4 100001: the bandgap VBG (1.1 V); 1101 / 100000: GND")]
	public void Bandgap_And_Ground_Channels ()
	{
		Cpu.WriteData (ADMUX, (byte)(T85 ? 0x0c : 0x21));
		Assert.That (Convert (), Is.EqualTo (225), "1.1 V * 1024 / 5 V");
		Cpu.WriteData (ADMUX, (byte)(T85 ? 0x8c : 0xa1));
		Assert.That (Convert (), Is.EqualTo (1023), "against itself: the top code");
		_adc.ChannelValues[0] = 3;
		Cpu.WriteData (ADMUX, (byte)(T85 ? 0x0d : 0x20));
		Assert.That (Convert (), Is.Zero);
	}

	// Each channel gets its own voltage, so the result names the pair; differences chosen to be exact in binary
	protected void CheckRow (int mux, int positive, int negative, int gain)
	{
		var channels = T85 ? 4 : 8;
		for (var i = 0; i < channels; i++) _adc.ChannelValues[i] = 0.5 + i * 0.25;
		if (negative >= 0 && positive != negative) {
			_adc.ChannelValues[negative] = 1.0;
			_adc.ChannelValues[positive] = 1.0 + (gain == 1 ? 0.3125 : 0.03125);
		}
		Cpu.WriteData (ADMUX, (byte)mux);
		var expected = negative < 0
			? (int)Math.Floor (_adc.ChannelValues[positive] * 1024 / 5 + 0.5)
			: positive == negative ? 0 : gain == 1 ? 64 : 128;
		Assert.That (Convert (), Is.EqualTo (expected));
	}

	[Test (Description = "17.11.3 / 16.11.3 Bipolar: \"ADC = (VPOS - VNEG)*512/VREF*GAIN ... presented in two's complement form, from 0x200 (-512d) through 0x000 (+0d) to 0x1FF (+511d)\"; " +
	                     "\"it is sufficient to read the MSB of the result (ADC9 in ADCH). If the bit is one, the result is negative\"")]
	public void Bipolar_Twos_Complement ()
	{
		Cpu.WriteData (ADCSRB, 0x80); // BIN
		var mux = T85 ? 0x0a : 0x08;   // ADC0 - ADC1, gain 1
		Cpu.WriteData (ADMUX, (byte)mux);
		_adc.ChannelValues[0] = 1.0;
		_adc.ChannelValues[1] = 1.3125;
		Assert.That (Convert (), Is.EqualTo (0x3e0), "-0.3125 V * 512 / 5 V = -32");
		Assert.That (Cpu.ReadData (ADCH) & 0x02, Is.EqualTo (0x02), "ADC9, the sign");
		_adc.ChannelValues[0] = 1.3125;
		_adc.ChannelValues[1] = 1.0;
		Assert.That (Convert (), Is.EqualTo (32));
		_adc.ChannelValues[0] = 0;
		_adc.ChannelValues[1] = 5;
		Assert.That (Convert (), Is.EqualTo (0x200), "the lowest code");
		_adc.ChannelValues[0] = 5;
		_adc.ChannelValues[1] = 0;
		Assert.That (Convert (), Is.EqualTo (0x1ff), "the highest code");
		Cpu.WriteData (ADMUX, (byte)(mux | 1)); // gain 20
		_adc.ChannelValues[0] = 1.0;
		_adc.ChannelValues[1] = 1.03125;
		Assert.That (Convert (), Is.EqualTo (-64 & 0x3ff), "-0.03125 V * 20 * 512 / 5 V");
	}

	[Test (Description = "17.11.2 / 16.11.2 Unipolar: the result is \"presented in one-sided form, from 0x000 (0d) to 0x3FF (+1023d)\"")]
	public void Unipolar_Top_Code ()
	{
		Cpu.WriteData (ADMUX, (byte)(T85 ? 0x0b : 0x09)); // ADC0 - ADC1, gain 20
		_adc.ChannelValues[0] = 2;
		_adc.ChannelValues[1] = 1;
		Assert.That (Convert (), Is.EqualTo (0x3ff));
	}
}

[TestFixture]
public class Audit3AdcTiny85Conversion : Audit3AdcTinyConversion
{
	public Audit3AdcTiny85Conversion () : base ("t85") { }

	[TestCase (0x90, Description = "Table 17-3 110: internal 2.56 V without the capacitor")]
	[TestCase (0xd0, Description = "Table 17-3 111: internal 2.56 V with the capacitor at AREF")]
	public void Attiny85_The_2V56_Reference (int admux)
	{
		Cpu.WriteData (ADMUX, (byte)(admux | 0x01));
		_adc.ChannelValues[1] = 1.28;
		Assert.That (Convert (), Is.EqualTo (512));
	}

	[Test (Description = "ATtiny85 17.13.1 REFS[2:0]: \"Whenever these bits are changed, the next conversion will take 25 ADC clock cycles\": REFS2 alone")]
	public void Attiny85_Refs2_Alone_Extends_The_Next ()
	{
		Cpu.WriteData (ADMUX, 0x80);
		OneConversion ();
		Cpu.WriteData (ADMUX, 0x90);
		WriteAt (4001, ADCSRA, ADEN | ADSC | 7);
		EndsAt (NextEdge (4001) + 25 * 128);
	}

	// ATtiny85 Table 17-4, read from the PDF: MUX[3:0], single ended input or positive, negative and gain
	[TestCase (0b0000, 0, -1, 1)]
	[TestCase (0b0001, 1, -1, 1)]
	[TestCase (0b0010, 2, -1, 1)]
	[TestCase (0b0011, 3, -1, 1)]
	[TestCase (0b0100, 2, 2, 1)]
	[TestCase (0b0101, 2, 2, 20)]
	[TestCase (0b0110, 2, 3, 1)]
	[TestCase (0b0111, 2, 3, 20)]
	[TestCase (0b1000, 0, 0, 1)]
	[TestCase (0b1001, 0, 0, 20)]
	[TestCase (0b1010, 0, 1, 1)]
	[TestCase (0b1011, 0, 1, 20)]
	[Description ("ATtiny85 Table 17-4 Input Channel Selections, row by row; 17.11.1 ADC = VIN*1024/VREF; 17.11.2 unipolar ADC = (VPOS - VNEG)*1024/VREF*GAIN")]
	public void Attiny85_Channel_Table (int mux, int positive, int negative, int gain)
	{
		CheckRow (mux, positive, negative, gain);
	}

	[Test (Description = "ATtiny85 17.13.4 IPR: \"The Input Polarity mode allows software selectable differential input pairs\": a single ended channel is not reversed")]
	public void Attiny85_Ipr_Leaves_Single_Ended_Alone ()
	{
		Cpu.WriteData (ADCSRB, 0x20);
		Cpu.WriteData (ADMUX, 0x01);
		_adc.ChannelValues[1] = 2.5;
		Assert.That (Convert (), Is.EqualTo (512));
	}
}

[TestFixture]
public class Audit3AdcTiny84Conversion : Audit3AdcTinyConversion
{
	public Audit3AdcTiny84Conversion () : base ("t84") { }

	// ATtiny24/44/84 Tables 16-4 and 16-5, read from the PDF
	[TestCase (0b000000, 0, -1, 1)] [TestCase (0b000001, 1, -1, 1)] [TestCase (0b000010, 2, -1, 1)] [TestCase (0b000011, 3, -1, 1)]
	[TestCase (0b000100, 4, -1, 1)] [TestCase (0b000101, 5, -1, 1)] [TestCase (0b000110, 6, -1, 1)] [TestCase (0b000111, 7, -1, 1)]
	[TestCase (0b100011, 0, 0, 20)]
	[TestCase (0b001000, 0, 1, 1)] [TestCase (0b001001, 0, 1, 20)]
	[TestCase (0b001010, 0, 3, 1)] [TestCase (0b001011, 0, 3, 20)]
	[TestCase (0b101000, 1, 0, 1)] [TestCase (0b101001, 1, 0, 20)]
	[TestCase (0b001100, 1, 2, 1)] [TestCase (0b001101, 1, 2, 20)]
	[TestCase (0b001110, 1, 3, 1)] [TestCase (0b001111, 1, 3, 20)]
	[TestCase (0b101100, 2, 1, 1)] [TestCase (0b101101, 2, 1, 20)]
	[TestCase (0b010000, 2, 3, 1)] [TestCase (0b010001, 2, 3, 20)]
	[TestCase (0b101010, 3, 0, 1)] [TestCase (0b101011, 3, 0, 20)]
	[TestCase (0b101110, 3, 1, 1)] [TestCase (0b101111, 3, 1, 20)]
	[TestCase (0b110000, 3, 2, 1)] [TestCase (0b110001, 3, 2, 20)]
	[TestCase (0b100100, 3, 3, 1)] [TestCase (0b100101, 3, 3, 20)]
	[TestCase (0b010010, 3, 4, 1)] [TestCase (0b010011, 3, 4, 20)]
	[TestCase (0b010100, 3, 5, 1)] [TestCase (0b010101, 3, 5, 20)]
	[TestCase (0b010110, 3, 6, 1)] [TestCase (0b010111, 3, 6, 20)]
	[TestCase (0b011000, 3, 7, 1)] [TestCase (0b011001, 3, 7, 20)]
	[TestCase (0b110010, 4, 3, 1)] [TestCase (0b110011, 4, 3, 20)]
	[TestCase (0b011010, 4, 5, 1)] [TestCase (0b011011, 4, 5, 20)]
	[TestCase (0b110100, 5, 3, 1)] [TestCase (0b110101, 5, 3, 20)]
	[TestCase (0b111010, 5, 4, 1)] [TestCase (0b111011, 5, 4, 20)]
	[TestCase (0b011100, 5, 6, 1)] [TestCase (0b011101, 5, 6, 20)]
	[TestCase (0b110110, 6, 3, 1)] [TestCase (0b110111, 6, 3, 20)]
	[TestCase (0b111100, 6, 5, 1)] [TestCase (0b111101, 6, 5, 20)]
	[TestCase (0b011110, 6, 7, 1)] [TestCase (0b011111, 6, 7, 20)]
	[TestCase (0b111000, 7, 3, 1)] [TestCase (0b111001, 7, 3, 20)]
	[TestCase (0b111110, 7, 6, 1)] [TestCase (0b111111, 7, 6, 20)]
	[TestCase (0b100110, 7, 7, 1)] [TestCase (0b100111, 7, 7, 20)]
	[Description ("ATtiny24/44/84 Table 16-4 single ended channels and Table 16-5 differential pairs, gain 1x and 20x, row by row; 16.11.1 and 16.11.2")]
	public void AttinyX4_Channel_Table (int mux, int positive, int negative, int gain)
	{
		CheckRow (mux, positive, negative, gain);
	}
}
