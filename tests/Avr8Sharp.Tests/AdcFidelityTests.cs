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

	// A first conversion ends 25 ADC clocks after the first rising edge of the ADC clock, which follows the write
	private int Convert ()
	{
		var start = Cpu.Cycles;
		Start ();
		RunTo (start + 26 * Adck);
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

	[TestCase ("Attiny85", 0x8f, Description = "ATtiny85: the temperature sensor with the 1.1 V reference reads 300 LSB, +25 °C, unless the host sets it (datasheet table 17-2)")]
	[TestCase ("AttinyX4", 0xa2, Description = "ATtiny84: the temperature sensor with the 1.1 V reference reads 300 LSB, +25 °C, unless the host sets it (datasheet table 16-2)")]
	public void Attiny_Temperature_Default_Is_25C (string chip, int admux)
	{
		Use (chip == "Attiny85" ? AdcPeripheral.Attiny85AdcConfig : AdcPeripheral.AttinyX4AdcConfig);
		Cpu.WriteData (0x27, (byte)admux);
		Assert.That (Convert (), Is.EqualTo (300));
	}

	[Test (Description = "ATmega328P: the temperature sensor gives the 314 mV of the datasheet's table of typical values at +25 °C, 292 with the 1.1 V reference, unless the host sets it")]
	public void Mega328_Temperature_Default_Is_25C ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (_config.ADMUX, 0xc8);   // REFS1:0 = 11, the 1.1 V reference; MUX = 1000, the sensor
		Assert.That (Convert (), Is.EqualTo (292));
	}

	[Test (Description = "ADSC written while ADEN is clear starts nothing: it reads zero, and a conversion started after ADEN runs its full 25 ADC clocks")]
	public void Adsc_Without_Aden_Starts_Nothing ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (_config.ADMUX, REFS0);
		_adc.ChannelValues[0] = 2.5;
		Cpu.WriteData (_config.ADCSRA, (byte)(ADSC | ADPS_128));
		Assert.That (Cpu.Mmio.Data[_config.ADCSRA] & ADSC, Is.Zero, "no conversion in progress");

		RunTo (100);
		Start ();
		RunTo (25 * Adck);
		Assert.That (Done, Is.False, "the conversion is not cut short");
		// The prescaler starts with ADEN at 100; its clock first rises half an ADC clock later
		RunTo (100 + Adck / 2 + 25 * Adck);
		Assert.That (Done, Is.True);
		Assert.That (Result, Is.EqualTo (512));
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

	[Test (Description = "The first conversion samples 13.5 ADC clocks after it starts, at the first rising edge of the ADC clock after ADEN")]
	public void First_Conversion_Samples_At_13_5_Clocks ()
	{
		Use (AdcPeripheral.AdcConfig);
		AskThroughHook ();
		var start = Cpu.Cycles + Adck / 2;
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
		// Convert left the clock at 26 ADC clocks from ADEN, half an ADC clock before a rising edge
		var start = Cpu.Cycles + Adck / 2;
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
		RunTo (start + 26 * Adck);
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

	[Test (Description = "\"In Free Running mode, a new conversion will be started immediately after the conversion completes\": it samples 1.5 ADC clocks later and takes 13 (Free Running Conversion figure)")]
	public void Free_Running_Samples_At_1_5_Clocks ()
	{
		Use (AdcPeripheral.AdcConfig);
		Convert ();
		AskThroughHook ();
		var start = Cpu.Cycles + Adck / 2;
		Start (ADATE); // ADTS = 000
		RunTo (start + 13 * Adck);
		_asked.Clear ();
		RunTo (start + 13 * Adck + 3 * Adck / 2 - 1);
		Assert.That (_asked, Is.Empty);
		RunTo (start + 13 * Adck + 3 * Adck / 2);
		Assert.That (_asked, Is.EqualTo (new[] { (start + 13 * Adck + 3 * Adck / 2, 0) }));
		Cpu.WriteData (_config.ADCSRA, ADEN | ADATE | ADIF | ADPS_128);
		RunTo (start + 26 * Adck - 1);
		Assert.That (Done, Is.False);
		RunTo (start + 26 * Adck);
		Assert.That (Done, Is.True);
	}

	// Auto trigger

	[Test (Description = "An auto-triggered conversion samples after 2 ADC clocks, ends after 13.5 and holds ADSC meanwhile; \"Three additional CPU clock cycles are used for synchronization logic\"")]
	public void Auto_Triggered_Conversion_Takes_13_5_Clocks ()
	{
		Use (AdcPeripheral.AdcConfig);
		Convert ();
		AskThroughHook ();
		Cpu.WriteData (0x7b, 0x04); // Timer0 overflow
		Cpu.WriteData (_config.ADCSRA, ADEN | ADATE | ADPS_128);
		var start = Cpu.Cycles + 3;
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

	// Sleep

	[Test (Description = "\"Enter ADC Noise Reduction mode (or Idle mode). The ADC will start a conversion once the CPU has been halted\"")]
	public void Entering_Adc_Noise_Reduction_Starts_A_Conversion ()
	{
		Use (AdcPeripheral.AdcConfig);
		_adc.ChannelValues[0] = 2.5;
		var program = new AsmProgram (@"
        RJMP main
.org 0x54               ; ADC conversion complete
        LDS r22, 0x78   ; ADCL, then ADCH
        LDS r23, 0x79
        RETI
main:   LDI r16, 0x40   ; ADMUX: AVcc, ADC0
        STS 0x7c, r16
        LDI r16, 0x8f   ; ADCSRA: ADEN, ADIE, clk/128
        STS 0x7a, r16
        LDI r16, 0x03   ; SMCR: SE, ADC noise reduction
        OUT 0x33, r16
        SEI
        SLEEP
        INC r20
        BREAK
").Compile ();
		Cpu.LoadProgram (program.Program);
		var runner = new TestProgramRunner (Cpu, _ => { });
		var slept = 0UL;
		Cpu.OnSleep += _ => slept = Cpu.Cycles;

		runner.RunToBreak ();

		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[20], Is.EqualTo (1), "woken by the conversion complete interrupt");
			Assert.That (Cpu.Mmio.Data[22] | Cpu.Mmio.Data[23] << 8, Is.EqualTo (512));
			// the first conversion after ADEN takes 25 ADC clocks from the first rising edge of the ADC clock after the SLEEP
			Assert.That (Cpu.Cycles, Is.GreaterThan (slept + 25 * Adck));
			Assert.That (Cpu.Cycles, Is.LessThan (slept + 26 * Adck + 40));
		});
	}

	[Test (Description = "\"If the ADC is enabled, a conversion starts automatically when this mode is entered\" (Idle Mode): without ADIE it wakes nothing")]
	public void Entering_Idle_Starts_A_Conversion_Without_The_Interrupt ()
	{
		Use (AdcPeripheral.AdcConfig);
		_adc.ChannelValues[0] = 2.5;
		var program = new AsmProgram (@"
        LDI r16, 0x40   ; ADMUX: AVcc, ADC0
        STS 0x7c, r16
        LDI r16, 0x87   ; ADCSRA: ADEN, clk/128
        STS 0x7a, r16
        LDI r16, 0x01   ; SMCR: SE, idle
        OUT 0x33, r16
        SEI
        SLEEP
        INC r20
").Compile ();
		Cpu.LoadProgram (program.Program);
		var decoder = new AVR8Sharp.Core.Decoders.NativeLutDecoder ();
		decoder.RunUntil (Cpu, 100);
		Assert.That (Cpu.IsSleeping, Is.True);
		Assert.That (Cpu.Mmio.Data[_config.ADCSRA] & ADIF, Is.Zero);

		decoder.RunUntil (Cpu, 100 + 26 * (ulong)Adck);

		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[_config.ADCSRA] & ADIF, Is.EqualTo (ADIF), "converted");
			Assert.That (Cpu.Mmio.Data[_config.ADCL] | Cpu.Mmio.Data[_config.ADCH] << 8, Is.EqualTo (512));
			Assert.That (Cpu.IsSleeping, Is.True, "no interrupt, no wake-up");
		});
	}

	// Auto trigger from the interrupt flags themselves

	private void WaitFor (int register, int mask)
	{
		for (var i = 0; (Cpu.Mmio.Data[register] & mask) == 0; i++) {
			Assert.That (i, Is.LessThan (100_000), "the flag never came");
			RunTo (Cpu.Cycles + 1);
		}
	}

	[Test (Description = "\"A conversion will be triggered by the rising edge of the selected Interrupt Flag\": Timer0 overflow with its interrupt disabled")]
	public void Timer0_Overflow_Flag_Starts_A_Conversion ()
	{
		Use (AdcPeripheral.AdcConfig);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
		Convert ();
		Cpu.WriteData (0x7b, 0x04); // ADTS = Timer/Counter0 overflow
		Cpu.WriteData (_config.ADCSRA, ADEN | ADATE | ADPS_128);
		Cpu.WriteData (0x45, 0x01); // TCCR0B: clk/1

		WaitFor (0x35, 0x01); // TOV0
		var start = Cpu.Cycles;
		Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.EqualTo (ADSC), "started with the flag");
		// 13.5 ADC clocks and the three CPU cycles of the synchronisation logic
		RunTo (start + 3 + 27 * Adck / 2 - 1);
		Assert.That (Done, Is.False);
		RunTo (start + 3 + 27 * Adck / 2);
		Assert.That (Done, Is.True);
	}

	[Test (Description = "\"The Interrupt Flag must be cleared in order to trigger a new conversion at the next interrupt event\"")]
	public void A_Flag_Left_Set_Triggers_Nothing_More ()
	{
		Use (AdcPeripheral.AdcConfig);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
		Convert ();
		Cpu.WriteData (0x7b, 0x04);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADATE | ADPS_128);
		Cpu.WriteData (0x45, 0x01);
		WaitFor (0x35, 0x01);
		RunTo (Cpu.Cycles + 14 * Adck);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADATE | ADIF | ADPS_128); // ADIF cleared, TOV0 left set

		RunTo (Cpu.Cycles + 3 * 256 + 14 * Adck);
		Assert.That (Done, Is.False, "TOV0 stayed set: no rising edge");

		Cpu.WriteData (0x35, 0x01); // TOV0 cleared
		WaitFor (0x35, 0x01);
		Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.EqualTo (ADSC));
	}

	[Test (Description = "INT0 as the trigger: the edge sets INTF0 and starts the conversion with the interrupt masked")]
	public void Int0_Flag_Starts_A_Conversion ()
	{
		Use (AdcPeripheral.AdcConfig);
		var portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		Convert ();
		Cpu.WriteData (0x69, 0x03); // EICRA: rising edge on INT0
		Cpu.WriteData (0x7b, 0x02); // ADTS = external interrupt request 0
		Cpu.WriteData (_config.ADCSRA, ADEN | ADATE | ADPS_128);

		portD.SetPinValue (2, true);

		Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.EqualTo (ADSC));
	}

	[Test (Description = "\"Switching from a trigger source that is cleared to a trigger source that is set, will generate a positive edge\"")]
	public void Switching_To_A_Source_That_Is_Set_Triggers ()
	{
		Use (AdcPeripheral.AdcConfig);
		Convert ();
		Cpu.Mmio.Data[0x35] |= 0x01; // TOV0 is set, INTF0 and OCF0A are clear
		Cpu.WriteData (0x7b, 0x02);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADATE | ADPS_128);
		Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.Zero);

		Cpu.WriteData (0x7b, 0x03); // to Timer0 compare match A, which is clear
		Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.Zero);
		Cpu.WriteData (0x7b, 0x04); // to Timer0 overflow, which is set
		Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.EqualTo (ADSC));
	}

	[Test (Description = "ATtiny85: a pin change starts the conversion when ADTS selects it")]
	public void Attiny85_Pin_Change_Flag_Starts_A_Conversion ()
	{
		Use (AdcPeripheral.Attiny85AdcConfig);
		var portB = new GpioPort (Cpu, new GpioPortConfig (pin: 0x36, ddr: 0x37, port: 0x38,
			pinChange: new PinChangeInterrupt (pcie: 5, pcicr: 0x5b, pcifr: 0x5a, pcmsk: 0x35, pinChangeInterrupt: 2, mask: 0x3f, offset: 0)));
		Convert ();
		Cpu.WriteData (0x35, 0x01); // PCMSK: PCINT0
		Cpu.WriteData (0x23, 0x06); // ADTS = pin change interrupt request
		Cpu.WriteData (_config.ADCSRA, ADEN | ADATE | ADPS_128);

		portB.SetPinValue (0, true);
		PassCycles (HostLevelToPcif);

		Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.EqualTo (ADSC));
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
		RunTo (start + 14 * Adck);
		Assert.That (Done, Is.True, "ADIF is set even though the result is lost");
		Assert.That (Result, Is.EqualTo (512));

		Cpu.ReadData (0x79);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADIF | ADPS_128);
		start = Cpu.Cycles;
		Start ();
		RunTo (start + 14 * Adck);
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
