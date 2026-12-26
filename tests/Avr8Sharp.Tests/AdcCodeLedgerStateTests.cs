using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// States of the ADC's code that no earlier test reached: a second chip in the same process, a reset with the data
/// registers locked, the first differential conversion of the ATmega2560 started while CKADC2 is high, ADEN cleared
/// with ADSC written in the same byte, and a REFS change of the ATtiny25/45/85 while no conversion runs.
/// </summary>
[TestFixture]
public class AdcCodeLedgerState
{
	const int ADEN = 0x80;
	const int ADSC = 0x40;
	const int ADIF = 0x10;
	const int Adck = 128;

	static AvrCpu NopCpu ()
	{
		var flash = new ushort[0x400];
		flash[^1] = 0xcfff;   // RJMP .-2
		return new AvrCpu (flash);
	}

	static void RunTo (AvrCpu cpu, ulong cycle)
	{
		cpu.Cycles = cycle;
		cpu.Tick ();
	}

	static bool Done (AvrCpu cpu, AdcConfig config) => (cpu.Mmio.Data[config.ADCSRA] & ADIF) != 0;

	[Test (Description = "No state is shared between two chips: two ATmega328P in one process, built from the same AdcConfig, convert on their own grids, channels and references (ATmega328P 24.4: \"The prescaler starts counting from the moment the ADC is switched on by setting the ADEN bit in ADCSRA\")")]
	public void Two_Chips_Share_Nothing ()
	{
		var config = AdcPeripheral.AdcConfig;
		var a = NopCpu ();
		var b = NopCpu ();
		var adcA = new AdcPeripheral (a, config);
		var adcB = new AdcPeripheral (b, config);
		adcA.ChannelValues[0] = 2.5;
		adcB.ChannelValues[1] = 1.0;
		adcB.Avcc = 4.0;
		a.WriteData (config.ADMUX, 0x40);        // AVCC, ADC0
		b.WriteData (config.ADMUX, 0x41);        // AVCC, ADC1
		a.WriteData (config.ADCSRA, ADEN | ADSC | 7);   // clk/128 from cycle 0
		RunTo (b, 1000);
		b.WriteData (config.ADCSRA, ADEN | ADSC | 2);   // clk/4 from cycle 1000
		var endB = 1000UL + 2 + 25 * 4;
		RunTo (b, endB - 1);
		Assert.That (Done (b, config), Is.False);
		RunTo (b, endB);
		Assert.That (Done (b, config), Is.True, "B on its own grid");
		var endA = (ulong)(Adck / 2 + 25 * Adck);
		RunTo (a, endA - 1);
		Assert.That (Done (a, config), Is.False, "A not moved by B");
		RunTo (a, endA);
		Assert.Multiple (() => {
			Assert.That (Done (a, config), Is.True);
			Assert.That (a.Mmio.Data[config.ADCL] | (a.Mmio.Data[config.ADCH] << 8), Is.EqualTo (512), "2.5 V of 5 V");
			Assert.That (b.Mmio.Data[config.ADCL] | (b.Mmio.Data[config.ADCH] << 8), Is.EqualTo (256), "1.0 V of B's 4 V");
			Assert.That (AdcPeripheral.Atmega328Channels.Count, Is.EqualTo (11), "the shared table is untouched");
		});
	}

	[Test (Description = "A reset ends the lock that a read of ADCL set (ATmega328P 24.9.3: \"Once ADCL is read, ADC access to Data Registers is blocked\"; the registers return to their initial value 0): the first conversion after the reset updates ADCL and ADCH")]
	public void Reset_Releases_The_Adcl_Lock ()
	{
		var config = AdcPeripheral.AdcConfig;
		var cpu = NopCpu ();
		var adc = new AdcPeripheral (cpu, config);
		adc.ChannelValues[0] = 1.25;
		cpu.WriteData (config.ADMUX, 0x40);
		cpu.WriteData (config.ADCSRA, ADEN | ADSC | 7);
		RunTo (cpu, Adck / 2 + 25 * Adck);
		Assert.That (Done (cpu, config), Is.True, "precondition: the first result is in");
		cpu.ReadData (config.ADCL);              // locks the pair
		cpu.Reset ();
		var start = cpu.Cycles;
		cpu.WriteData (config.ADMUX, 0x40);
		cpu.WriteData (config.ADCSRA, ADEN | ADSC | 7);
		RunTo (cpu, start + Adck / 2 + 25 * Adck);
		Assert.Multiple (() => {
			Assert.That (Done (cpu, config), Is.True);
			Assert.That (cpu.Mmio.Data[config.ADCL] | (cpu.Mmio.Data[config.ADCH] << 8), Is.EqualTo (256), "updated: the lock went with the reset");
		});
	}

	[Test (Description = "ATmega2560 26.4.1: \"A conversion initiated by the user when CKADC2 is high will take 14 ADC clock cycles due to the synchronization mechanism\"; Table 26-1 gives no row for a differential first conversion. Pins the reading: the extended conversion started with CKADC2 high takes one ADC clock more, 26, and the one started with CKADC2 low 25")]
	public void Mega2560_First_Differential_Conversion_Follows_Ckadc2 ([Values (100, 200)] int adsc)
	{
		var config = AdcPeripheral.Atmega2560AdcConfig;
		var cpu = NopCpu ();
		var adc = new AdcPeripheral (cpu, config);
		cpu.WriteData (config.ADMUX, 0x50);            // AVCC, MUX 010000: ADC0 - ADC1, gain 1
		cpu.WriteData (config.ADCSRA, ADEN | 7);        // the prescaler is reset at cycle 0: edges at 64 + 128 k
		RunTo (cpu, (ulong)adsc);
		cpu.WriteData (config.ADCSRA, ADEN | ADSC | 7); // 100: CKADC2 high (after the edge at 64); 200: low (after 192)
		var start = adsc == 100 ? 192UL : 320UL;
		var clocks = adsc == 100 ? 26UL : 25UL;
		RunTo (cpu, start + clocks * Adck - 1);
		Assert.That (Done (cpu, config), Is.False);
		RunTo (cpu, start + clocks * Adck);
		Assert.That (Done (cpu, config), Is.True);
	}

	[Test (Description = "ATmega328P 24.9.2 ADEN: \"Turning the ADC off while a conversion is in progress, will terminate this conversion\"; ADSC: \"ADSC will read as one as long as a conversion is in progress\". A byte that clears ADEN and writes ADSC during a conversion terminates it, starts nothing and leaves ADSC zero")]
	public void Aden_Cleared_With_Adsc_Written_Starts_Nothing ()
	{
		var config = AdcPeripheral.AdcConfig;
		var cpu = NopCpu ();
		_ = new AdcPeripheral (cpu, config);
		cpu.WriteData (config.ADCSRA, ADEN | ADSC | 7);
		RunTo (cpu, 1000);
		cpu.WriteData (config.ADCSRA, ADSC | 7);
		Assert.That (cpu.Mmio.Data[config.ADCSRA] & ADSC, Is.Zero, "ADSC reads zero");
		RunTo (cpu, 60 * Adck);
		Assert.That (cpu.Mmio.Data[config.ADCSRA] & (ADIF | ADSC), Is.Zero, "nothing completes, nothing started");
	}

	[Test (Description = "ATtiny25/45/85 17.13.1 REFS2:0: \"Whenever these bits are changed, the next conversion will take 25 ADC clock cycles.\" A change made while no conversion runs extends the next conversion started by ADSC, and only that one")]
	public void Attiny85_Refs_Changed_While_Idle_Extends_The_Next ()
	{
		var config = AdcPeripheral.Attiny85AdcConfig;
		var cpu = NopCpu ();
		_ = new AdcPeripheral (cpu, config);
		cpu.WriteData (config.ADCSRA, ADEN | ADSC | 7);
		RunTo (cpu, Adck / 2 + 25 * Adck);
		Assert.That (Done (cpu, config), Is.True, "precondition: the first conversion is done");
		cpu.WriteData (config.ADCSRA, ADEN | ADIF | 7);
		cpu.WriteData (config.ADMUX, 0x80);               // REFS1: 1.1 V, no conversion running
		RunTo (cpu, 4000);
		cpu.WriteData (config.ADCSRA, ADEN | ADSC | 7);   // edges at 64 + 128 k: next after 4000 is 4032
		RunTo (cpu, 4032 + 25 * Adck - 1);
		Assert.That (Done (cpu, config), Is.False, "extended");
		RunTo (cpu, 4032 + 25 * Adck);
		Assert.That (Done (cpu, config), Is.True);
		cpu.WriteData (config.ADCSRA, ADEN | ADIF | 7);
		cpu.WriteData (config.ADCSRA, ADEN | ADSC | 7);   // next edge after 4032 + 3200 = 7232 is 7360
		RunTo (cpu, 7360 + 13 * Adck - 1);
		Assert.That (Done (cpu, config), Is.False);
		RunTo (cpu, 7360 + 13 * Adck);
		Assert.That (Done (cpu, config), Is.True, "the one after it is normal");
	}
}
