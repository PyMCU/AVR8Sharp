using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// "The current state of the peripheral is frozen and the I/O registers can not be read or written" (ATmega328P
/// 10.9; ATmega2560 11.8: "The associated registers can not be read or written"). With PRADC or PRUSI set a write
/// changes nothing and a read moves nothing.
/// </summary>
[TestFixture]
public class PowerReducedAdcRegisters : AvrTestBase
{
	const int PRR = 0x64;
	const int PRADC = 1 << 0;
	const int ADMUX = 0x7c;
	const int ADCSRA = 0x7a;
	const int ADCSRB = 0x7b;
	const int ADCL = 0x78;
	const int ADCH = 0x79;
	const int ACSR = 0x50;
	const int ADEN = 1 << 7;
	const int ADSC = 1 << 6;
	const int ADIF = 1 << 4;
	const int ADPS_128 = 7;
	const int REFS0 = 1 << 6;
	const int ACME = 1 << 6;
	const int ACO = 1 << 5;
	const int Adck = 128;

	private AdcPeripheral _adc;

	protected override void SetupPeripherals ()
	{
		_adc = new AdcPeripheral (Cpu, AdcPeripheral.AdcConfig);
		_ = new PowerReductionPeripheral (Cpu, PRR, _adc.ClockGate);
	}

	private void RunTo (ulong cycle)
	{
		Cpu.Cycles = cycle;
		Cpu.Tick ();
	}

	private int Result => Cpu.Mmio.Data[ADCL] | (Cpu.Mmio.Data[ADCH] << 8);

	private void Convert (double volts)
	{
		_adc.ChannelValues[0] = volts;
		Cpu.WriteData (ADCSRA, ADEN | ADIF | ADSC | ADPS_128);
		RunTo (Cpu.Cycles + 26 * Adck);
	}

	[Test (Description = "With PRADC set, writes to ADMUX and ADCSRA change nothing, and a one written to ADIF does not clear it")]
	public void Writes_Change_Nothing ()
	{
		Cpu.WriteData (ADMUX, REFS0);
		Convert (2.5);
		Assert.That (Cpu.Mmio.Data[ADCSRA] & ADIF, Is.EqualTo (ADIF));
		Cpu.WriteData (PRR, PRADC);

		Cpu.WriteData (ADMUX, 0xc3);
		Cpu.WriteData (ADCSRA, ADIF | ADSC);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (ADMUX), Is.EqualTo (REFS0));
			Assert.That (Cpu.ReadData (ADCSRA), Is.EqualTo (ADEN | ADIF | ADPS_128), "ADEN kept, ADIF still set, no ADSC");
		});

		Cpu.WriteData (PRR, 0);
		Cpu.WriteData (ADCSRA, ADEN | ADIF | ADPS_128);
		Assert.That (Cpu.ReadData (ADCSRA) & ADIF, Is.Zero, "written again once PRADC is cleared");
	}

	[Test (Description = "With PRADC set only ACME, the analog comparator's bit, is written in ADCSRB; the ADC's ADTS keep their value")]
	public void Adcsrb_Keeps_The_Adc_Bits ()
	{
		Cpu.WriteData (ADCSRB, 0x02);
		Cpu.WriteData (PRR, PRADC);
		Cpu.WriteData (ADCSRB, ACME | 0x05);
		Assert.That (Cpu.ReadData (ADCSRB), Is.EqualTo (ACME | 0x02));
	}

	[Test (Description = "A read of ADCL with PRADC set does not lock the data registers")]
	public void Reading_Adcl_Does_Not_Lock ()
	{
		Cpu.WriteData (ADMUX, REFS0);
		Convert (2.5);
		Cpu.WriteData (PRR, PRADC);
		Assert.That (Cpu.ReadData (ADCL), Is.EqualTo (0));
		Cpu.WriteData (PRR, 0);
		Convert (1.25);
		Assert.That (Result, Is.EqualTo (256), "the next result is written");
	}

	[Test (Description = "A read of ADCH with PRADC set does not release the lock that ADCL set")]
	public void Reading_Adch_Does_Not_Unlock ()
	{
		Cpu.WriteData (ADMUX, REFS0);
		Convert (2.5);
		Cpu.ReadData (ADCL);
		Cpu.WriteData (PRR, PRADC);
		Assert.That (Cpu.ReadData (ADCH), Is.EqualTo (2));
		Cpu.WriteData (PRR, 0);
		Convert (1.25);
		Assert.That (Result, Is.EqualTo (512), "still locked: the result is lost");
	}

	[Test (Description = "\"The analog comparator cannot use the ADC input MUX when the ADC is shut down\": with PRADC set the negative input is AIN1, and the ADMUX write is ignored")]
	public void Comparator_Takes_Ain1_While_The_Adc_Is_Shut_Down ()
	{
		var comparator = new AnalogComparatorPeripheral (Cpu, AnalogComparatorPeripheral.Atmega328Config, _adc);
		_adc.ChannelValues[0] = 1.0;
		_adc.ChannelValues[1] = 3.0;
		comparator.Ain1Volts = 2.5;
		Cpu.WriteData (ADCSRB, ACME);
		comparator.Ain0Volts = 2.0;
		RunTo (Cpu.Cycles + 4);
		Assert.That (Cpu.ReadData (ACSR) & ACO, Is.EqualTo (ACO), "2 V above ADC0");
		Cpu.WriteData (PRR, PRADC);
		Cpu.WriteData (ADMUX, 1);
		RunTo (Cpu.Cycles + 4);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (ADMUX), Is.Zero, "ADMUX keeps its value while the ADC is shut down");
			Assert.That (Cpu.ReadData (ACSR) & ACO, Is.Zero, "2 V below AIN1, not the multiplexed ADC0");
		});
	}
}

[TestFixture]
public class PowerReducedUsiRegisters : AvrTestBase
{
	const int PRR = 0x40;     // ATtiny85
	const int PRUSI = 1 << 1;
	const int USICR = 0x2d;
	const int USISR = 0x2e;
	const int USIDR = 0x2f;
	const int PINB = 0x36;
	const int DDRB = 0x37;
	const int PORTB = 0x38;
	const int USIOIF = 1 << 6;
	const int USITC = 1 << 0;
	const int USICLK = 1 << 1;
	const int USIWM0 = 1 << 4;

	private UsiPeripheral _usi;

	protected override void SetupPeripherals ()
	{
		_ = new GpioPort (Cpu, new GpioPortConfig (pin: PINB, ddr: DDRB, port: PORTB));
		_usi = new UsiPeripheral (Cpu, UsiPeripheral.Attiny85UsiConfig);
		_ = new PowerReductionPeripheral (Cpu, PRR, null, _usi.ClockGate);
	}

	[Test (Description = "With PRUSI set, writes to USIDR, USISR and USICR change nothing: no data, no flag cleared, no strobe")]
	public void Writes_Change_Nothing ()
	{
		Cpu.WriteData (USIDR, 0x5a);
		Cpu.Mmio.Data[USISR] = USIOIF | 3;
		Cpu.WriteData (PRR, PRUSI);

		Cpu.WriteData (USIDR, 0xff);
		Cpu.WriteData (USISR, USIOIF | 9);
		Cpu.WriteData (USICR, USIWM0 | USICLK | USITC);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (USIDR), Is.EqualTo (0x5a));
			Assert.That (Cpu.ReadData (USISR) & 0xcf, Is.EqualTo (USIOIF | 3));
			Assert.That (Cpu.ReadData (USICR), Is.Zero);
			Assert.That (Cpu.ReadData (PORTB), Is.Zero, "USITC toggled nothing");
		});

		Cpu.WriteData (PRR, 0);
		Cpu.WriteData (USIDR, 0xff);
		Assert.That (Cpu.ReadData (USIDR), Is.EqualTo (0xff));
	}
}
