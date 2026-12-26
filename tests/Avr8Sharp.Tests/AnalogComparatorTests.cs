using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AVR8Sharp.Core.Utils;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The analog comparator, checked against the "Analog Comparator" chapters of the ATmega328P,
/// ATmega2560, ATtiny25/45/85, ATtiny13 and ATtiny24/44/84 datasheets.
/// </summary>
[TestFixture]
public class AnalogComparatorTests : AvrTestBase
{
	const int ACSR = 0x50;
	const int ADCSRA = 0x7a;
	const int ADCSRB = 0x7b;
	const int ADMUX = 0x7c;
	const int TIFR1 = 0x36;
	const int TCCR1B = 0x81;
	const int ICR1 = 0x86;
	const int GPIOR0 = 0x3e;
	const int GPIOR1 = 0x4a;
	const int GPIOR2 = 0x4b;

	const int ACD = 1 << 7;
	const int ACBG = 1 << 6;
	const int ACO = 1 << 5;
	const int ACI = 1 << 4;
	const int ACIE = 1 << 3;
	const int ACIC = 1 << 2;
	const int ACIS1 = 1 << 1;
	const int ACIS0 = 1 << 0;
	const int ACME = 1 << 6;
	const int ADEN = 1 << 7;
	const int ICF1 = 1 << 5;
	const int ICES1 = 1 << 6;
	const int ICNC1 = 1 << 7;
	const int CS10 = 1;

	private GpioPort _portB;
	private TimerPeripheral _timer1;
	private AdcPeripheral _adc;
	private AnalogComparatorPeripheral _comparator;

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		_timer1 = new TimerPeripheral (Cpu, TimerPeripheral.Timer1Config);
		_adc = new AdcPeripheral (Cpu, AdcPeripheral.AdcConfig);
		_comparator = new AnalogComparatorPeripheral (Cpu, AnalogComparatorPeripheral.Atmega328Config, _adc, _timer1);
	}

	private void RunTo (ulong cycle)
	{
		while (Cpu.Cycles < cycle) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	private int Acsr => Cpu.Mmio.Data[ACSR];

	private ushort Icr1 => Cpu.Mmio.DataView.GetUint16 (ICR1, true);

	[Test (Description = "ACO is set when AIN0 is above AIN1, two cycles after the change (synchronisation of 1 - 2 cycles)")]
	public void AcoFollowsAin0AboveAin1AfterSynchronisation ()
	{
		_comparator.Ain1Volts = 1.0;
		RunTo (100);
		_comparator.Ain0Volts = 2.0;
		RunTo (101);
		Assert.That (Acsr & ACO, Is.Zero);
		RunTo (102);
		Assert.Multiple (() =>
		{
			Assert.That (Acsr & ACO, Is.EqualTo (ACO));
			Assert.That (_comparator.Output, Is.True);
		});

		_comparator.Ain0Volts = 1.0; // equal is not higher
		RunTo (104);
		Assert.That (Acsr & ACO, Is.Zero);
	}

	[Test (Description = "\"The synchronization introduces a delay of 1 - 2 clock cycles\": a change undone on the same cycle never reaches ACO or ACI; one held for a cycle is delayed, not lost")]
	public void ChangeShorterThanSynchronisationIsLost ()
	{
		_comparator.Ain0Volts = 2.0;
		_comparator.Ain0Volts = 0;
		RunTo (10);
		Assert.That (Acsr & (ACO | ACI), Is.Zero, "changed and changed back on the same cycle");

		_comparator.Ain0Volts = 2.0;
		Cpu.Cycles++;
		Cpu.Tick ();
		_comparator.Ain0Volts = 0;
		RunTo (20);
		Assert.That (Acsr & (ACO | ACI), Is.EqualTo (ACI), "held for a cycle: ACO pulses two cycles later and ACI (toggle) is set");
	}

	[Test (Description = "ACO is read-only and ACI is cleared by writing a one, not a zero")]
	public void AcoReadOnlyAndAciWriteOneToClear ()
	{
		Cpu.WriteData (ACSR, ACO);
		Assert.That (Acsr & ACO, Is.Zero);

		_comparator.Ain0Volts = 1.0;
		RunTo (2);
		Assert.That (Acsr & ACI, Is.EqualTo (ACI));
		Cpu.WriteData (ACSR, 0);
		Assert.That (Acsr & (ACO | ACI), Is.EqualTo (ACO | ACI));
		Cpu.WriteData (ACSR, ACI);
		Assert.That (Acsr & (ACO | ACI), Is.EqualTo (ACO));
	}

	[TestCase (0, 2, TestName = "AcisToggleSetsAciOnBothEdges")]
	[TestCase (ACIS0, 0, TestName = "AcisReservedSetsNoAci")]
	[TestCase (ACIS1, 1, TestName = "AcisFallingSetsAciOnFallingEdge")]
	[TestCase (ACIS1 | ACIS0, 1, TestName = "AcisRisingSetsAciOnRisingEdge")]
	public void InterruptModeSelectsEdges (int acis, int expected)
	{
		var raised = 0;
		Cpu.WriteData (ACSR, (byte)acis);
		_comparator.Ain0Volts = 1.0;
		RunTo (10);
		var rising = (Acsr & ACI) != 0;
		if (rising) raised++;
		Cpu.WriteData (ACSR, (byte)(acis | ACI));
		_comparator.Ain0Volts = 0;
		RunTo (20);
		if ((Acsr & ACI) != 0) raised++;
		Assert.That (raised, Is.EqualTo (expected));
		if (acis == (ACIS1 | ACIS0)) Assert.That (rising, Is.True);
	}

	[Test (Description = "With ACIE and I set the comparator vector runs and clears ACI")]
	public void VectorClearsAci ()
	{
		Cpu.WriteData (ACSR, ACIE);
		Cpu.WriteData (SREG, SREG_I);
		_comparator.Ain0Volts = 1.0;
		RunTo (2);
		Assert.Multiple (() =>
		{
			Assert.That (Cpu.Pc, Is.EqualTo (0x2e), "ANALOG_COMP_vect, vector 23");
			Assert.That (Acsr & ACI, Is.Zero);
		});
	}

	[Test (Description = "ACBG puts the band gap reference on the positive input in place of AIN0")]
	public void BandgapReplacesAin0 ()
	{
		_comparator.Ain1Volts = 1.0;
		Cpu.WriteData (ACSR, ACBG);
		RunTo (2);
		Assert.That (Acsr & ACO, Is.EqualTo (ACO), "1.1 V > 1.0 V");
		_comparator.BandgapVolts = 0.9;
		RunTo (4);
		Assert.That (Acsr & ACO, Is.Zero);
		_comparator.Ain0Volts = 5.0; // AIN0 is not connected
		RunTo (6);
		Assert.That (Acsr & ACO, Is.Zero);
	}

	[Test (Description = "ACME with ADEN clear puts the ADC channel MUX2:0 selects on the negative input; ADEN set restores AIN1")]
	public void AcmeSelectsAdcMultiplexerWhileAdcIsOff ()
	{
		_comparator.Ain0Volts = 2.0;
		_comparator.Ain1Volts = 3.0;
		_adc.ChannelValues[5] = 1.0;
		_adc.ChannelValues[6] = 4.0;
		Cpu.WriteData (ADMUX, 5);
		Cpu.WriteData (ADCSRB, ACME);
		RunTo (2);
		Assert.That (Acsr & ACO, Is.EqualTo (ACO), "2 V > ADC5 at 1 V");

		Cpu.WriteData (ADMUX, 6);
		RunTo (4);
		Assert.That (Acsr & ACO, Is.Zero, "the ADMUX write compares again: ADC6 at 4 V");

		Cpu.WriteData (ADMUX, 5);
		Cpu.WriteData (ADCSRA, ADEN);
		RunTo (6);
		Assert.That (Acsr & ACO, Is.Zero, "the ADC is on: AIN1 at 3 V");
	}

	[Test (Description = "The voltage callbacks are asked at each comparison, and Update compares after a channel value changes")]
	public void CallbacksAndUpdate ()
	{
		var ain0 = 0.0;
		_comparator.ReadAin0Volts = () => ain0;
		ain0 = 1.0;
		_comparator.Update ();
		RunTo (2);
		Assert.That (Acsr & ACO, Is.EqualTo (ACO));

		Cpu.WriteData (ADCSRB, ACME); // ADC0 at 0 V
		_adc.ReadChannelVolts = channel => channel == 0 ? 2.0 : 0;
		_comparator.Update ();
		RunTo (4);
		Assert.That (Acsr & ACO, Is.Zero);
	}

	[Test (Description = "ATmega2560: MUX5 in ADCSRB selects ADC8..ADC15 for the negative input")]
	public void Mega2560Mux5SelectsUpperChannels ()
	{
		var adc = new AdcPeripheral (Cpu, AdcPeripheral.Atmega2560AdcConfig);
		var comparator = new AnalogComparatorPeripheral (Cpu, AnalogComparatorPeripheral.Mega2560Config, adc);
		comparator.Ain0Volts = 2.0;
		adc.ChannelValues[3] = 1.0;
		adc.ChannelValues[11] = 3.0;
		Cpu.WriteData (ADMUX, 3);
		Cpu.WriteData (ADCSRB, ACME);
		RunTo (4);
		Assert.That (comparator.Output, Is.True, "ADC3");
		Cpu.WriteData (ADCSRB, ACME | 0x08);
		RunTo (8);
		Assert.That (comparator.Output, Is.False, "ADC11");
	}

	[Test (Description = "ACD switches the comparator off: no comparison and no flag until it is cleared")]
	public void AcdStopsComparisons ()
	{
		Cpu.WriteData (ACSR, ACD);
		_comparator.Ain0Volts = 1.0;
		RunTo (10);
		Assert.That (Acsr & (ACO | ACI), Is.Zero);
		Cpu.WriteData (ACSR, 0);
		RunTo (12);
		Assert.That (Acsr & (ACO | ACI), Is.EqualTo (ACO | ACI));
	}

	[Test (Description = "ATtiny85: no ACIC bit, and SBI on ACSR leaves ACI set")]
	public void Attiny85AcsrHasNoAcicAndSbiKeepsAci ()
	{
		var comparator = new AnalogComparatorPeripheral (Cpu, AnalogComparatorPeripheral.Attiny85Config);
		comparator.Ain0Volts = 1.0;
		RunTo (2);
		Assert.That (Cpu.Mmio.Data[0x28] & ACI, Is.EqualTo (ACI));
		Cpu.WriteData (0x28, (byte)(Cpu.ReadData (0x28) | ACIE), ACIE); // sbi ACSR, ACIE
		Cpu.WriteData (0x28, ACIC);
		Assert.Multiple (() =>
		{
			Assert.That (Cpu.Mmio.Data[0x28] & (ACI | ACIC), Is.EqualTo (ACI));
		});
	}

	[Test (Description = "A CPU reset clears ACSR but for ACO, which follows the inputs")]
	public void ResetKeepsAcoFromInputs ()
	{
		_comparator.Ain0Volts = 1.0;
		Cpu.WriteData (ACSR, ACIE | ACIS1);
		RunTo (5);
		Cpu.Reset ();
		Assert.That (Acsr, Is.EqualTo (ACO));
	}

	// Input capture

	// ACO "inputs are sampled using the same technique as for the T1 pin. The edge detector is also identical". ACO
	// has been through the comparator's own synchroniser, which stands for the pin synchroniser; the edge detector and
	// the capture take two more cycles
	[Test (Description = "ACIC: the comparator output captures TCNT1 through the edge select, two cycles after ACO changes")]
	public void AcicCapturesTimer1 ()
	{
		Cpu.WriteData (TCCR1B, ICES1 | CS10);
		Cpu.WriteData (ACSR, ACIC);
		RunTo (100);
		var tcnt = _timer1.DebugTCNT;
		_comparator.Ain0Volts = 1.0;
		RunTo (103);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.Zero);
		RunTo (104);
		Assert.Multiple (() =>
		{
			Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1));
			Assert.That (Icr1, Is.EqualTo (tcnt + 4));
		});

		// The falling edge is not selected
		Cpu.WriteData (TIFR1, ICF1);
		_comparator.Ain0Volts = 0;
		RunTo (110);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.Zero);
	}

	[Test (Description = "ACIC with ICNC1: the capture comes four cycles later than without")]
	public void AcicUsesNoiseCanceller ()
	{
		Cpu.WriteData (TCCR1B, ICNC1 | ICES1 | CS10);
		Cpu.WriteData (ACSR, ACIC);
		RunTo (100);
		_comparator.Ain0Volts = 1.0;
		RunTo (107);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.Zero);
		RunTo (108);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1));
	}

	[Test (Description = "With ACIC set ICP1 is ignored; changing the trigger source can trigger a capture")]
	public void AcicReplacesIcp1AndSwitchingCanCapture ()
	{
		Cpu.WriteData (TCCR1B, ICES1 | CS10);
		_comparator.Ain0Volts = 1.0;
		RunTo (10);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.Zero, "ACIC clear: ACO is not connected");

		Cpu.WriteData (ACSR, ACIC);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1), "ICP1 low to ACO high is a rising edge");

		Cpu.WriteData (TIFR1, ICF1);
		_portB.SetPinValue (0, true);
		_portB.SetPinValue (0, false);
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.Zero, "ICP1 is disconnected");
	}

	[Test (Description = "Firmware built by avr-gcc: a rising comparator edge runs ANALOG_COMP_vect and captures Timer1 in TIMER1_CAPT_vect")]
	public void FirmwareComparatorInterruptAndCapture ()
	{
		// TCCR1B = ICES1 | CS10; TIFR1 = ICF1; TIMSK1 = ICIE1; ACSR = ACIE | ACIC | ACIS1 | ACIS0; sei;
		// ISR(ANALOG_COMP_vect) GPIOR0++; ISR(TIMER1_CAPT_vect) GPIOR1 = ICR1L, GPIOR2 = ICR1H
		const string hex =
			":100000000C9434000C943E000C943E000C943E0082\n" +
			":100010000C943E000C943E000C943E000C943E0068\n" +
			":100020000C943E000C943E000C944A000C943E004C\n" +
			":100030000C943E000C943E000C943E000C943E0048\n" +
			":100040000C943E000C943E000C943E000C943E0038\n" +
			":100050000C943E000C943E000C943E000C94400026\n" +
			":100060000C943E000C943E0011241FBECFEFD8E04C\n" +
			":10007000DEBFCDBF0E9453000C945E000C940000C4\n" +
			":100080008F938FB78F938EB38F5F8EBB8F918FBF00\n" +
			":100090008F9118958F93809186008ABD80918700FB\n" +
			":1000A0008BBD8F91189581E48093810080E286BB9F\n" +
			":1000B00080936F008FE080BF7894FFCFF894FFCFDC\n" +
			":00000001FF\n";
		var flash = new byte[Cpu.ProgBytes.Length];
		IntelHex.Parse (hex, flash);
		Cpu.LoadProgram (flash);
		_comparator.Ain1Volts = 2.5;
		var decoder = new NativeLutDecoder ();
		decoder.RunUntil (Cpu, 1000);
		var tcnt = _timer1.DebugTCNT;
		_comparator.Ain0Volts = 3.0;
		decoder.RunUntil (Cpu, 2000);

		Assert.Multiple (() =>
		{
			Assert.That (Cpu.Mmio.Data[GPIOR0], Is.EqualTo (1), "ANALOG_COMP_vect ran once");
			var captured = Cpu.Mmio.Data[GPIOR1] | (Cpu.Mmio.Data[GPIOR2] << 8);
			// Two cycles of ACO synchronisation, two of the edge detector, and up to five more for the event to be
			// served after what is in progress: here the entry into ANALOG_COMP_vect, raised by the same edge
			Assert.That (captured, Is.InRange (tcnt + 4, tcnt + 9), "ICR1 holds TCNT1 at the synchronised edge");
		});
	}

	[Test (Description = "Comparator edges that set ACI and capture Timer1 do not allocate")]
	public void ComparatorEdgesDoNotAllocate ()
	{
		Cpu.WriteData (TCCR1B, ICES1 | CS10);
		Cpu.WriteData (ACSR, ACIC);
		var high = false;
		Allocations.AssertNoAllocations (() => {
			high = !high;
			_comparator.Ain0Volts = high ? 1.0 : 0;
			Cpu.Cycles += 2;
			Cpu.Tick ();
			Cpu.WriteData (ACSR, ACIC | ACI);
		});
		Assert.That (Cpu.Mmio.Data[TIFR1] & ICF1, Is.EqualTo (ICF1));
	}
}
