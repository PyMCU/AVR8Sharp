using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Third datasheet audit, the ADC chapters of the ATmega328P (chapter 24) and ATmega2560 (chapter 26): the rows of
/// the channel, reference and prescaler tables, the auto trigger logic of Figure 24-2, free running, the data
/// registers and the noise canceler.
/// </summary>
[TestFixture]
public class Audit3AdcMegaTests : AvrTestBase
{
	const int ADEN = 1 << 7;
	const int ADSC = 1 << 6;
	const int ADATE = 1 << 5;
	const int ADIF = 1 << 4;
	const int ADIE = 1 << 3;
	const int ADPS_128 = 7;
	const int Adck = 128;
	const ushort ADMUX = 0x7c, ADCSRA = 0x7a, ADCSRB = 0x7b, ADCL = 0x78, ADCH = 0x79;

	// TOV0, the flag behind ADTS = 100
	static readonly InterruptConfig Tov0 = new (address: 0x20, flagRegister: 0x35, flagMask: 0x01, enableRegister: 0x6e, enableMask: 0x01);

	private AdcPeripheral _adc;
	private readonly List<int> _asked = new ();

	private void Use (AdcConfig config)
	{
		_asked.Clear ();
		_adc = new AdcPeripheral (Cpu, config);
		_adc.ReadChannelVolts = channel => {
			_asked.Add (channel);
			return _adc.ChannelValues[channel];
		};
	}

	// One cycle at a time, so that an event a clock event schedules is served on time
	private void RunTo (ulong cycle)
	{
		while (Cpu.Cycles < cycle) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	private void Run (ulong cycles) => RunTo (Cpu.Cycles + cycles);

	private bool Done => (Cpu.Mmio.Data[ADCSRA] & ADIF) != 0;
	private bool Busy => (Cpu.ReadData (ADCSRA) & ADSC) != 0;
	private int Result => Cpu.Mmio.Data[ADCL] | (Cpu.Mmio.Data[ADCH] << 8);

	// One conversion with ADPS = 111, long enough for a first one; ADIF cleared afterwards
	private int Convert ()
	{
		Cpu.WriteData (ADCSRA, ADEN | ADSC | ADPS_128);
		Run (26 * Adck);
		Assert.That (Done, Is.True, "the conversion ended");
		Cpu.WriteData (ADCSRA, ADEN | ADIF | ADPS_128);
		return Result;
	}

	// Table 24-5 / 26-5

	[TestCase (0, 2, Description = "Table 24-5 / 26-5 ADC Prescaler Selections: ADPS 000, division factor 2")]
	[TestCase (1, 2, Description = "ADPS 001, division factor 2")]
	[TestCase (2, 4, Description = "ADPS 010, division factor 4")]
	[TestCase (3, 8, Description = "ADPS 011, division factor 8")]
	[TestCase (4, 16, Description = "ADPS 100, division factor 16")]
	[TestCase (5, 32, Description = "ADPS 101, division factor 32")]
	[TestCase (6, 64, Description = "ADPS 110, division factor 64")]
	[TestCase (7, 128, Description = "ADPS 111, division factor 128")]
	public void Prescaler_Row (int adps, int factor)
	{
		Use (AdcPeripheral.AdcConfig);
		var n = (ulong)factor;
		// ADEN and ADSC together at 0: the first rising edge, then 25 ADC clocks
		Cpu.WriteData (ADCSRA, (byte)(ADEN | ADSC | adps));
		var end = n / 2 + 25 * n;
		RunTo (end - 1);
		Assert.That (Done, Is.False);
		RunTo (end);
		Assert.That (Done, Is.True);
		// a normal conversion right after: 13 ADC clocks from the next rising edge
		Cpu.WriteData (ADCSRA, (byte)(ADEN | ADIF | ADSC | adps));
		var end2 = end + n + 13 * n;
		RunTo (end2 - 1);
		Assert.That (Done, Is.False);
		RunTo (end2);
		Assert.That (Done, Is.True);
	}

	// Table 24-4, ATmega328P

	[Test (Description = "ATmega328P Table 24-4 Input Channel Selections: MUX3..0 = 0000..0111 ADC0..ADC7, 1000 ADC8 (temperature sensor), 1110 1.1V (VBG), 1111 0V (GND)")]
	public void Mega328_Channel_Rows ()
	{
		Use (AdcPeripheral.AdcConfig);
		for (var k = 0; k < 8; k++) _adc.ChannelValues[k] = 0.25 + 0.5 * k;
		for (var mux = 0; mux < 16; mux++) {
			if (mux is >= 9 and <= 13) continue;
			Cpu.WriteData (ADMUX, (byte)(0x40 | mux));
			_asked.Clear ();
			var result = Convert ();
			var volts = mux switch { < 8 => 0.25 + 0.5 * mux, 8 => 0.314, 14 => 1.1, _ => 0.0 };
			Assert.That (result, Is.EqualTo ((int)Math.Floor (volts * 1024 / 5.0 + 0.5)), $"MUX {mux}");
			Assert.That (_asked, Is.EqualTo (mux < 8 ? new[] { mux } : Array.Empty<int> ()), $"pins read for MUX {mux}");
		}
	}

	[Test (Description = "ATmega328P Table 24-4: MUX 1001..1101 are reserved; the emulator converts 0 V there (choice)")]
	public void Mega328_Reserved_Channels_Read_Zero ()
	{
		Use (AdcPeripheral.AdcConfig);
		for (var k = 0; k < 8; k++) _adc.ChannelValues[k] = 3.0;
		for (var mux = 9; mux <= 13; mux++) {
			Cpu.WriteData (ADMUX, (byte)(0x40 | mux));
			Assert.That (Convert (), Is.Zero, $"MUX {mux}");
		}
	}

	// Table 24-3 / 26-3

	[TestCase (0x00, 4.0, Description = "ATmega328P Table 24-3: REFS 00, AREF")]
	[TestCase (0x40, 5.0, Description = "ATmega328P Table 24-3: REFS 01, AVCC")]
	[TestCase (0x80, 5.0, Description = "ATmega328P Table 24-3: REFS 10 is reserved; the emulator takes AVCC (choice)")]
	[TestCase (0xc0, 1.1, Description = "ATmega328P Table 24-3: REFS 11, internal 1.1 V")]
	public void Mega328_Reference_Rows (int refs, double vref)
	{
		Use (AdcPeripheral.AdcConfig);
		_adc.Aref = 4.0;
		_adc.ChannelValues[0] = 0.8;
		Cpu.WriteData (ADMUX, (byte)refs);
		Assert.That (Convert (), Is.EqualTo ((int)Math.Floor (0.8 / vref * 1024 + 0.5)));
	}

	[TestCase (0x00, 4.0, Description = "ATmega2560 Table 26-3: REFS 00, AREF")]
	[TestCase (0x40, 5.0, Description = "ATmega2560 Table 26-3: REFS 01, AVCC")]
	[TestCase (0x80, 1.1, Description = "ATmega2560 Table 26-3: REFS 10, internal 1.1 V")]
	[TestCase (0xc0, 2.56, Description = "ATmega2560 Table 26-3: REFS 11, internal 2.56 V")]
	public void Mega2560_Reference_Rows (int refs, double vref)
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		_adc.Aref = 4.0;
		_adc.ChannelValues[0] = 0.8;
		Cpu.WriteData (ADMUX, (byte)refs);
		Assert.That (Convert (), Is.EqualTo ((int)Math.Floor (0.8 / vref * 1024 + 0.5)));
	}

	// Table 26-4, ATmega2560, every row

	// (single ended channel or -1, positive, negative, gain); -2 VBG, -3 GND
	private static (int Single, int Pos, int Neg, int Gain) Row2560 (int mux)
	{
		var bank = (mux & 0x20) != 0 ? 8 : 0;
		var m = mux & 0x1f;
		if (m < 8) return (bank + m, 0, 0, 0);
		if (m < 16) {
			var neg = bank + ((m & 4) != 0 ? 2 : 0);
			return (-1, neg + (m & 1), neg, (m & 2) != 0 ? 200 : 10);
		}
		if (m < 24) return (-1, bank + (m - 16), bank + 1, 1);
		if (m < 30) return (-1, bank + (m - 24), bank + 2, 1);
		return bank == 0 ? (m == 30 ? -2 : -3, 0, 0, 0) : (-4, 0, 0, 0);
	}

	[Test (Description = "ATmega2560 Table 26-4 Input Channel Selections, all 62 defined rows of MUX5:0: the single ended input, or the positive and negative differential inputs with their gain; differential results are (VPOS - VNEG) GAIN 512 / VREF in two's complement")]
	public void Mega2560_Channel_Rows ()
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		for (var k = 0; k < 16; k++) _adc.ChannelValues[k] = 1.25 + k / 1024.0;
		for (var mux = 0; mux < 64; mux++) {
			var row = Row2560 (mux);
			if (row.Single == -4) continue;
			Cpu.WriteData (ADMUX, (byte)(0xc0 | (mux & 0x1f)));
			Cpu.WriteData (ADCSRB, (byte)((mux & 0x20) != 0 ? 0x08 : 0));
			_asked.Clear ();
			var result = Convert ();
			int expected;
			int[] pins;
			if (row.Single >= 0) {
				expected = (int)Math.Floor (_adc.ChannelValues[row.Single] / 2.56 * 1024 + 0.5);
				pins = [row.Single];
			}
			else if (row.Single == -1) {
				var d = (row.Pos - row.Neg) / 1024.0;
				expected = Math.Clamp ((int)Math.Floor (d * row.Gain * 512 / 2.56), -512, 511) & 0x3ff;
				pins = [row.Pos, row.Neg];
			}
			else {
				expected = row.Single == -2 ? (int)Math.Floor (1.1 / 2.56 * 1024 + 0.5) : 0;
				pins = [];
			}
			Assert.That (_asked, Is.EqualTo (pins), $"inputs of MUX5:0 = {System.Convert.ToString (mux, 2).PadLeft (6, '0')}");
			Assert.That (result, Is.EqualTo (expected), $"result of MUX5:0 = {System.Convert.ToString (mux, 2).PadLeft (6, '0')}");
		}
	}

	[Test (Description = "ATmega2560 Table 26-4: MUX5:0 = 111110 and 111111 are reserved; the emulator converts 0 V (choice)")]
	public void Mega2560_Reserved_Channels_Read_Zero ()
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		for (var k = 0; k < 16; k++) _adc.ChannelValues[k] = 2.0;
		Cpu.WriteData (ADCSRB, 0x08);
		foreach (var mux in new[] { 0x1e, 0x1f }) {
			Cpu.WriteData (ADMUX, (byte)(0x40 | mux));
			Assert.That (Convert (), Is.Zero);
		}
	}

	// Table 26-2 and the example

	[TestCase (1.0, 0x1ff, Description = "Table 26-2: VADCm + VREF/GAIN reads 0x1FF")]
	[TestCase (0.999, 0x1ff, Description = "Table 26-2: VADCm + 0.999 VREF/GAIN reads 0x1FF")]
	[TestCase (0.998, 0x1fe, Description = "Table 26-2: VADCm + 0.998 VREF/GAIN reads 0x1FE")]
	[TestCase (0.0, 0x000, Description = "Table 26-2: VADCm reads 0x000")]
	[TestCase (-0.001, 0x3ff, Description = "Table 26-2: VADCm - 0.001 VREF/GAIN reads 0x3FF")]
	[TestCase (-1.0, 0x200, Description = "Table 26-2: VADCm - VREF/GAIN reads 0x200")]
	[TestCase (0.001, 0x000, Description = "Table 26-2 gives 0x001 for VADCm + 0.001 VREF/GAIN, which no rounding of the formula's 0.512 reconciles with the 0.998 row: the emulator floors (choice)")]
	[TestCase (-0.999, 0x200, Description = "Table 26-2 gives 0x201 for VADCm - 0.999 VREF/GAIN, which flooring -511.488 does not give: the emulator floors, as the -0.001 row needs (choice)")]
	public void Mega2560_Output_Code_Rows (double fraction, int code)
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		// MUX 001001: ADC1 - ADC0, gain 10, internal 2.56 V
		Cpu.WriteData (ADMUX, 0xc9);
		_adc.ChannelValues[0] = 1.0;
		_adc.ChannelValues[1] = 1.0 + fraction * 2.56 / 10;
		Assert.That (Convert (), Is.EqualTo (code));
	}

	[Test (Description = "26.7 example: ADC3 - ADC2 with gain 10 and the 2.56 V reference, 300 mV and 500 mV, reads -400 = 0x270: ADCL 0x00 and ADCH 0x9C left adjusted, ADCL 0x70 and ADCH 0x02 once ADLAR is cleared. The example's ADMUX = 0xFB is ADC3 - ADC2 at gain 1 by Table 26-4, which wins (choice): 0xED selects gain 10")]
	public void Mega2560_Example ()
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		_adc.ChannelValues[3] = 0.3;
		_adc.ChannelValues[2] = 0.5;
		Cpu.WriteData (ADMUX, 0xed);
		Convert ();
		Assert.That ((Cpu.Mmio.Data[ADCL], Cpu.Mmio.Data[ADCH]), Is.EqualTo (((byte)0x00, (byte)0x9c)));
		Cpu.WriteData (ADMUX, 0xcd);
		Assert.That ((Cpu.Mmio.Data[ADCL], Cpu.Mmio.Data[ADCH]), Is.EqualTo (((byte)0x70, (byte)0x02)));

		Cpu.WriteData (ADMUX, 0xdb);
		Assert.That (Convert (), Is.EqualTo (-40 & 0x3ff), "MUX 11011 by Table 26-4: ADC3 - ADC2, gain 1");
	}

	[Test (Description = "26.7: \"Note that if the user wants to perform a quick polarity check of the result, it is sufficient to read the MSB of the result (ADC9 in ADCH). If the bit is one, the result is negative\"")]
	public void Mega2560_Adc9_Is_The_Sign ()
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		Cpu.WriteData (ADMUX, 0xd0); // ADC0 - ADC1, gain 1, 2.56 V
		_adc.ChannelValues[0] = 1.0;
		_adc.ChannelValues[1] = 1.5;
		Convert ();
		Assert.That (Cpu.Mmio.Data[ADCH] & 0x02, Is.EqualTo (0x02), "negative");
		_adc.ChannelValues[1] = 0.5;
		Convert ();
		Assert.That (Cpu.Mmio.Data[ADCH] & 0x02, Is.Zero, "positive");
	}

	// 24.7 single ended

	[TestCase (0.0, 0x000, Description = "24.7: \"0x000 represents analog ground\"")]
	[TestCase (5.0 - 5.0 / 1024, 0x3ff, Description = "24.7: \"0x3FF represents the selected reference voltage minus one LSB\"")]
	[TestCase (2.5, 512, Description = "24.7: ADC = VIN 1024 / VREF")]
	[TestCase (6.0, 0x3ff, Description = "24.5.2: \"Single ended channels that exceed VREF will result in codes close to 0x3FF\"")]
	public void Mega328_Single_Ended_Formula (double volts, int code)
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADMUX, 0x40);
		_adc.ChannelValues[0] = volts;
		Assert.That (Convert (), Is.EqualTo (code));
	}

	// Changing channel or reference

	[Test (Description = "24.9.1 REFS: \"If these bits are changed during a conversion, the change will not go in effect until this conversion is complete\"")]
	public void Mega328_Refs_Written_During_A_Conversion_Waits ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADMUX, 0x40);
		_adc.ChannelValues[0] = 0.8;
		Cpu.WriteData (ADCSRA, ADEN | ADSC | ADPS_128);
		Run (5 * Adck);
		Cpu.WriteData (ADMUX, 0xc0);
		Run (21 * Adck);
		Assert.That (Result, Is.EqualTo ((int)Math.Floor (0.8 / 5.0 * 1024 + 0.5)), "AVCC");
		Cpu.WriteData (ADCSRA, ADEN | ADIF | ADPS_128);
		Assert.That (Convert (), Is.EqualTo ((int)Math.Floor (0.8 / 1.1 * 1024 + 0.5)), "1.1 V for the next");
	}

	[Test (Description = "26.8.2 MUX5: \"If this bit is changed during a conversion, the change will not go in effect until this conversion is complete\"")]
	public void Mega2560_Mux5_Written_During_A_Conversion_Waits ()
	{
		Use (AdcPeripheral.Atmega2560AdcConfig);
		Cpu.WriteData (ADMUX, 0x40);
		Cpu.WriteData (ADCSRA, ADEN | ADSC | ADPS_128);
		Run (2 * Adck);
		Cpu.WriteData (ADCSRB, 0x08);
		Run (24 * Adck);
		Assert.That (_asked, Is.EqualTo (new[] { 0 }), "ADC0");
		Cpu.WriteData (ADCSRA, ADEN | ADIF | ADPS_128);
		Convert ();
		Assert.That (_asked, Is.EqualTo (new[] { 0, 8 }), "ADC8 for the next");
	}

	[Test (Description = "24.5.1: in Free Running mode \"wait for the first conversion to complete, and then change the channel selection. Since the next conversion has already started automatically, the next result will reflect the previous channel selection. Subsequent conversions will reflect the new channel selection\"")]
	public void Free_Running_Channel_Change_After_A_Completion ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADMUX, 0x40);
		Cpu.WriteData (ADCSRA, ADEN | ADSC | ADATE | ADPS_128);
		var end = (ulong)(Adck / 2 + 25 * Adck);
		RunTo (end);
		Assert.That (Done, Is.True);
		RunTo (end + 1);
		Cpu.WriteData (ADMUX, 0x41);
		RunTo (end + 26 * Adck + 1);
		Assert.That (_asked, Is.EqualTo (new[] { 0, 0, 1 }));
	}

	[Test (Description = "24.5: \"Continuous updating resumes in the last ADC clock cycle before the conversion completes\": in Free Running mode a write in that cycle selects the input of the conversion that starts at the completion")]
	public void Free_Running_Write_In_The_Last_Cycle_Selects_The_Next ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADMUX, 0x40);
		Cpu.WriteData (ADCSRA, ADEN | ADSC | ADATE | ADPS_128);
		var end = (ulong)(Adck / 2 + 25 * Adck);
		RunTo (end - Adck / 2);
		Cpu.WriteData (ADMUX, 0x41);
		RunTo (end + 2 * Adck);
		Assert.That (_asked, Is.EqualTo (new[] { 0, 1 }));
	}

	// Free running and completion

	[Test (Description = "24.3: \"In this mode the ADC will perform successive conversions independently of whether the ADC Interrupt Flag, ADIF is cleared or not\"; Figure 24-7: ADSC stays high")]
	public void Free_Running_Without_Clearing_Adif ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADCSRA, ADEN | ADSC | ADATE | ADPS_128);
		RunTo ((ulong)(Adck / 2 + 25 * Adck + 3 * 13 * Adck));
		Assert.That (_asked.Count, Is.EqualTo (4), "the first and three free running ones");
		Assert.That (Done, Is.True);
		Assert.That (Busy, Is.True);
	}

	[Test (Description = "24.4: \"When a conversion is complete, the result is written to the ADC Data Registers, and ADIF is set. In Single Conversion mode, ADSC is cleared simultaneously\" (Figure 24-5)")]
	public void Single_Conversion_Clears_Adsc_With_Adif ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADMUX, 0x40);
		_adc.ChannelValues[0] = 2.5;
		Cpu.WriteData (ADCSRA, ADEN | ADSC | ADPS_128);
		var end = (ulong)(Adck / 2 + 25 * Adck);
		RunTo (end - 1);
		Assert.That ((Busy, Done, Result), Is.EqualTo ((true, false, 0)));
		RunTo (end);
		Assert.That ((Busy, Done, Result), Is.EqualTo ((false, true, 512)));
	}

	[Test (Description = "24.4: \"In Free Running mode, a new conversion will be started immediately after the conversion completes, while ADSC remains high\" (Figure 24-7)")]
	public void Free_Running_Keeps_Adsc_At_The_Completion ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADCSRA, ADEN | ADSC | ADATE | ADPS_128);
		var end = (ulong)(Adck / 2 + 25 * Adck);
		RunTo (end);
		Assert.That ((Busy, Done), Is.EqualTo ((true, true)));
	}

	[Test (Description = "24.3: \"If Auto Triggering is enabled, single conversions can be started by writing ADSC in ADCSRA to one\": with a trigger source other than free running, one conversion")]
	public void Adsc_With_Auto_Trigger_Starts_One_Conversion ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADCSRB, 0x04);
		Cpu.WriteData (ADCSRA, ADEN | ADSC | ADATE | ADPS_128);
		Assert.That (Busy, Is.True);
		RunTo (60 * Adck);
		Assert.That (_asked.Count, Is.EqualTo (1));
		Assert.That (Busy, Is.False);
	}

	// Figure 24-2: the edge detector sits before the ADATE gate

	[Test (Description = "Figure 24-2 ADC Auto Trigger Logic: the edge detector comes before the ADATE gate, so writing ADATE while the selected flag is already set starts nothing")]
	public void Adate_Written_With_The_Flag_Set_Starts_Nothing ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADCSRA, ADEN | ADPS_128);
		Cpu.WriteData (ADCSRB, 0x04);
		Cpu.SetInterruptFlag (Tov0);
		Assert.That (Busy, Is.False, "ADATE clear: the edge is gated");
		Cpu.WriteData (ADCSRA, ADEN | ADATE | ADPS_128);
		Assert.That (Busy, Is.False, "no new edge");
	}

	[Test (Description = "24.9.4: \"If ADATE is cleared, the ADTS[2:0] settings will have no effect\": switching to a set source with ADATE clear starts nothing")]
	public void Switching_Source_Without_Adate_Starts_Nothing ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADCSRA, ADEN | ADPS_128);
		Cpu.Mmio.Data[0x35] |= 0x01;
		Cpu.WriteData (ADCSRB, 0x04);
		Assert.That (Busy, Is.False);
	}

	[Test (Description = "24.9.4: switching to a source that is set \"will generate a positive edge on the trigger signal. If ADEN in ADCSRA is set, this will start a conversion\": with ADEN clear it does not")]
	public void Switching_Source_Without_Aden_Starts_Nothing ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADCSRA, ADATE | ADPS_128);
		Cpu.Mmio.Data[0x35] |= 0x01;
		Cpu.WriteData (ADCSRB, 0x02);
		Cpu.WriteData (ADCSRB, 0x04);
		Run (30 * Adck);
		Assert.That ((Busy, Done, _asked.Count), Is.EqualTo ((false, false, 0)));
	}

	[Test (Description = "24.9.4: \"Switching to Free Running mode (ADTS[2:0]=0) will not cause a trigger event, even if the ADC Interrupt Flag is set\"")]
	public void Switching_To_Free_Running_With_Adif_Set_Starts_Nothing ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADCSRA, ADEN | ADSC | ADPS_128);
		Run (26 * Adck);
		Assert.That (Done, Is.True);
		Cpu.WriteData (ADCSRB, 0x04);
		Cpu.WriteData (ADCSRA, ADEN | ADATE | ADPS_128);
		Cpu.WriteData (ADCSRB, 0x00);
		Assert.That (Busy, Is.False);
	}

	[Test (Description = "24.3: \"If another positive edge occurs on the trigger signal during conversion, the edge will be ignored\"")]
	public void An_Edge_During_A_Conversion_Is_Ignored ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADCSRA, ADEN | ADSC | ADPS_128);
		Run (26 * Adck);
		Cpu.WriteData (ADCSRB, 0x04);
		Cpu.WriteData (ADCSRA, ADEN | ADIF | ADATE | ADPS_128);
		Cpu.SetInterruptFlag (Tov0);
		Assert.That (Busy, Is.True);
		Run (5 * Adck);
		Cpu.Mmio.Data[0x35] &= 0xfe;
		Cpu.SetInterruptFlag (Tov0);
		Run (30 * Adck);
		Assert.That (_asked.Count, Is.EqualTo (2), "the first conversion and the triggered one");
		Assert.That (Busy, Is.False);
	}

	// ADCSRA

	[Test (Description = "24.9.2 ADSC: \"Writing zero to this bit has no effect\"; ADEN: \"Writing this bit to one enables the ADC\" without starting a conversion")]
	public void Adsc_Zero_Starts_Nothing ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADCSRA, ADEN | ADPS_128);
		Run (40 * Adck);
		Assert.That ((Busy, Done, _asked.Count), Is.EqualTo ((false, false, 0)));
	}

	[Test (Description = "24.9.2 ADIF: \"Beware that if doing a Read-Modify-Write on ADCSRA, a pending interrupt can be disabled\"")]
	public void Read_Modify_Write_Clears_A_Pending_Adif ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADCSRA, ADEN | ADSC | ADPS_128);
		Run (26 * Adck);
		Assert.That (Done, Is.True);
		Cpu.WriteData (ADCSRA, (byte)(Cpu.ReadData (ADCSRA) | ADIE));
		Assert.That (Done, Is.False);
	}

	[TestCase ("m328", Description = "ATmega328P 24.9.2 ADIF: \"ADIF is cleared by hardware when executing the corresponding interrupt handling vector\"; ADC vector at word 0x002A")]
	[TestCase ("m2560", Description = "ATmega2560 26.8.3 ADIF, the same; ADC vector at word 0x003A")]
	public void Adif_Cleared_By_The_Vector (string chip)
	{
		var m2560 = chip == "m2560";
		Use (m2560 ? AdcPeripheral.Atmega2560AdcConfig : AdcPeripheral.AdcConfig);
		var program = new AsmProgram ($@"
        RJMP main
.org {(m2560 ? "0x74" : "0x54")}
        LDS r20, 0x7a
        INC r21
        RETI
main:   LDI r16, 0xcf   ; ADEN, ADSC, ADIE, clk/128
        STS 0x7a, r16
        SEI
wait:   TST r21
        BREQ wait
        LDS r22, 0x7a
        BREAK
").Compile ();
		Cpu.LoadProgram (program.Program);
		new TestProgramRunner (Cpu, _ => { }).RunToBreak ();
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[21], Is.EqualTo (1), "the vector ran");
			Assert.That (Cpu.Mmio.Data[20] & ADIF, Is.Zero, "cleared on entry");
			Assert.That (Cpu.Mmio.Data[22] & ADIF, Is.Zero);
		});
	}

	[Test (Description = "24.6 c: \"If another interrupt wakes up the CPU before the ADC conversion is complete, that interrupt will be executed, and an ADC Conversion Complete interrupt request will be generated when the ADC conversion completes. The CPU will remain in active mode\"")]
	public void Noise_Canceler_Woken_By_Another_Interrupt ()
	{
		Use (AdcPeripheral.AdcConfig);
		var portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		portD.SetPinValue (2, false);
		_adc.ChannelValues[0] = 2.5;
		var program = new AsmProgram (@"
        RJMP main
.org 0x04
        RJMP int0
.org 0x54
        RJMP adc
main:   LDI r16, 0x40   ; ADMUX: AVcc, ADC0
        STS 0x7c, r16
        LDI r16, 0x8f   ; ADCSRA: ADEN, ADIE, clk/128
        STS 0x7a, r16
        LDI r16, 0x03   ; SMCR: SE, ADC noise reduction
        OUT 0x33, r16
        LDI r16, 0x01   ; EIMSK: INT0, low level
        OUT 0x1d, r16
        SEI
        SLEEP
wait:   TST r22
        BREQ wait
        BREAK
int0:   OUT 0x1d, r1
        INC r21
        MOV r24, r22
        RETI
adc:    INC r22
        LDS r25, 0x78
        LDS r26, 0x79
        RETI
").Compile ();
		Cpu.LoadProgram (program.Program);
		new TestProgramRunner (Cpu, _ => { }).RunToBreak ();
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[21], Is.EqualTo (1), "INT0 served");
			Assert.That (Cpu.Mmio.Data[24], Is.Zero, "before the conversion ended");
			Assert.That (Cpu.Mmio.Data[22], Is.EqualTo (1), "then the ADC interrupt");
			Assert.That (Cpu.Mmio.Data[25] | Cpu.Mmio.Data[26] << 8, Is.EqualTo (512));
			Assert.That (Cpu.IsSleeping, Is.False);
		});
	}

	[Test (Description = "24.2 / 24.9.3: \"If the result is left adjusted and no more than 8-bit precision is required, it is sufficient to read ADCH\": reading ADCH alone locks nothing")]
	public void Reading_Adch_Alone_Locks_Nothing ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADMUX, 0x60); // AVCC, ADLAR, ADC0
		_adc.ChannelValues[0] = 2.5;
		Convert ();
		Assert.That (Cpu.ReadData (ADCH), Is.EqualTo (0x80));
		_adc.ChannelValues[0] = 1.25;
		Convert ();
		Assert.That (Cpu.ReadData (ADCH), Is.EqualTo (0x40));
	}

	[Test (Description = "24.6: \"Note that the ADC will not be automatically turned off when entering other sleep modes than Idle mode and ADC Noise Reduction mode\": ADEN stays set through power-down and the conversion ends after the wake-up")]
	public void Power_Down_Leaves_The_Adc_On ()
	{
		Use (AdcPeripheral.AdcConfig);
		var portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		portD.SetPinValue (2, false);
		_adc.ChannelValues[0] = 2.5;
		var program = new AsmProgram (@"
        RJMP main
.org 0x04
        OUT 0x1d, r1
        RETI
main:   LDI r16, 0x40   ; ADMUX: AVcc, ADC0
        STS 0x7c, r16
        LDI r16, 0xc7   ; ADCSRA: ADEN, ADSC, clk/128
        STS 0x7a, r16
        LDI r16, 0x05   ; SMCR: SE, power-down
        OUT 0x33, r16
        LDI r16, 0x01   ; EIMSK: INT0, low level
        OUT 0x1d, r16
        SEI
        SLEEP
        LDS r20, 0x7a
wait:   LDS r21, 0x7a
        SBRS r21, 4
        RJMP wait
        BREAK
").Compile ();
		Cpu.LoadProgram (program.Program);
		new TestProgramRunner (Cpu, _ => { }).RunToBreak ();
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[20] & ADEN, Is.EqualTo (ADEN), "ADEN after the wake-up");
			Assert.That (Cpu.Mmio.Data[21] & ADEN, Is.EqualTo (ADEN));
			Assert.That (Result, Is.EqualTo (512));
		});
	}

	[Test (Description = "24.9: Initial Value 0 of ADMUX, ADCSRA, ADCSRB, ADCL, ADCH and DIDR0 after a reset")]
	public void Registers_Reset_To_Zero ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (ADMUX, 0xc0);
		Cpu.WriteData (ADCSRB, 0x07);
		Cpu.WriteData (0x7e, 0x3f);
		_adc.ChannelValues[0] = 0.5;
		Convert ();
		Cpu.WriteData (ADCSRA, ADEN | ADATE | ADIE | ADPS_128);
		Assert.That (Result, Is.Not.Zero);
		Cpu.Reset ();
		foreach (var address in new ushort[] { ADMUX, ADCSRA, ADCSRB, ADCL, ADCH, 0x7e })
			Assert.That (Cpu.ReadData (address), Is.Zero, $"0x{address:x2}");
	}
}
