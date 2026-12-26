using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>What clearing ADEN, PRADC and a sleep do to the state of a conversion.</summary>
[TestFixture]
public class AdcState : AvrTestBase
{
	const int ADEN = 1 << 7;
	const int ADSC = 1 << 6;
	const int ADATE = 1 << 5;
	const int ADIF = 1 << 4;
	const int ADPS_128 = 7;
	const int Adck = 128;

	private AdcPeripheral _adc = null!;
	private AdcConfig _config = null!;

	private void Use (AdcConfig config)
	{
		_config = config;
		_adc = new AdcPeripheral (Cpu, config);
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

	private void EndsAt (ulong end)
	{
		RunTo (end - 1);
		Assert.That (Done, Is.False, $"not done at {end - 1}");
		RunTo (end);
		Assert.That (Done, Is.True, $"done at {end}");
	}

	// From the review, as written there
	[Test (Description = "REFS changed during a conversion that ADEN then terminates: the 25-clock conversion after ADEN is set again is that next one; the one after it takes 13")]
	public void Attiny85_LongNext_Does_Not_Survive_Aden_Off ()
	{
		Use (AdcPeripheral.Attiny85AdcConfig);
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		RunTo (Adck / 2 + 25 * Adck);
		Assert.That (Done, Is.True);
		Cpu.WriteData (_config.ADCSRA, ADEN | ADIF | ADPS_128);
		WriteAt (3300, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		WriteAt (3500, _config.ADMUX, 0x80);           // after the start edge: the next one is extended
		WriteAt (3600, _config.ADCSRA, ADPS_128);      // ADEN off terminates it
		WriteAt (4000, _config.ADCSRA, ADEN | ADSC | ADPS_128); // ADEN on: first conversion, 25 clocks
		RunTo (4000 + Adck / 2 + 25 * Adck);
		Assert.That (Done, Is.True, "first after ADEN");
		Cpu.WriteData (_config.ADCSRA, ADEN | ADIF | ADPS_128);
		WriteAt (10000, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		// edges at 4000 + 64 + 128k: next edge after 10000
		var start = 4064UL + ((10000UL - 4064) / Adck + 1) * Adck;
		RunTo (start + 13 * Adck);
		Assert.That (Done, Is.True, "a normal 13-clock conversion");
	}

	[Test (Description = "\"Turning the ADC off while a conversion is in progress, will terminate this conversion\": also one written with ADSC whose start edge has not come")]
	public void Aden_Off_Before_The_Start_Edge_Terminates ()
	{
		Use (AdcPeripheral.AdcConfig);
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		WriteAt (30, _config.ADCSRA, ADPS_128);   // before the start edge at 64
		RunTo (30 * Adck);
		Assert.Multiple (() => {
			Assert.That (Done, Is.False);
			Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.Zero);
		});
	}

	[Test (Description = "ADEN off ends a free running chain and the auto trigger's pending start; ADEN on lays a new grid")]
	public void Aden_Off_Ends_Free_Running ()
	{
		Use (AdcPeripheral.AdcConfig);
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADATE | ADPS_128);   // ADTS = 000
		EndsAt (Adck / 2 + 25 * Adck);
		Cpu.WriteData (_config.ADCSRA, ADPS_128);
		RunTo (60 * Adck);
		Assert.That (Done, Is.True, "ADIF stays from the first");
		Cpu.WriteData (_config.ADCSRA, ADIF | ADPS_128);
		RunTo (90 * Adck);
		Assert.That (Done, Is.False, "no conversion after ADEN went off");

		Cpu.WriteData (_config.ADCSRB, 0x04);
		WriteAt (90 * Adck, _config.ADCSRA, ADEN | ADATE | ADPS_128);
		RunTo (90 * Adck + 100);
		_adc.Trigger (AdcTriggerSource.Timer0Overflow);   // prescaler reset at +103, start at +167
		WriteAt (90 * Adck + 110, _config.ADCSRA, ADATE | ADPS_128);
		RunTo (130 * Adck);
		Assert.That (Done, Is.False, "the pending auto-triggered conversion went with ADEN");
	}

	[Test (Description = "\"The current state of the peripheral is frozen\": PRADC holds a conversion in flight, which ends as late as it was held")]
	public void Pradc_Holds_A_Conversion ()
	{
		Use (AdcPeripheral.AdcConfig);
		WriteAt (0, _config.ADCSRA, ADEN | ADSC | ADPS_128);
		RunTo (1000);
		_adc.ClockGate.PowerReduced = true;
		RunTo (3000);
		_adc.ClockGate.PowerReduced = false;
		EndsAt (Adck / 2 + 25 * Adck + 2000);
	}

	[Test (Description = "With PRADC set a trigger edge starts nothing")]
	public void Pradc_Ignores_A_Trigger ()
	{
		Use (AdcPeripheral.AdcConfig);
		Cpu.WriteData (_config.ADCSRB, 0x04);
		WriteAt (0, _config.ADCSRA, ADEN | ADATE | ADPS_128);
		_adc.ClockGate.PowerReduced = true;
		_adc.Trigger (AdcTriggerSource.Timer0Overflow);
		Assert.That (Cpu.ReadData (_config.ADCSRA) & ADSC, Is.Zero);
	}

	[Test (Description = "Entering idle with a conversion already running leaves it alone: it completes when it would have, and wakes the CPU")]
	public void Sleep_During_A_Conversion_Starts_Nothing_More ()
	{
		Use (AdcPeripheral.AdcConfig);
		var program = new AsmProgram (@"
        RJMP main
.org 0x54               ; ADC conversion complete
        INC r21
        RETI
main:   LDI r16, 0xcf   ; ADCSRA: ADEN, ADSC, ADIE, clk/128
        STS 0x7a, r16
        LDI r16, 0x01   ; SMCR: SE, idle
        OUT 0x33, r16
        SEI
        SLEEP
        INC r20
        SLEEP
        INC r20
        BREAK
").Compile ();
		Cpu.LoadProgram (program.Program);
		var runner = new TestProgramRunner (Cpu, _ => { });
		var decoder = new AVR8Sharp.Core.Decoders.NativeLutDecoder ();
		// STS ADCSRA at cycle 3: the conversion runs from the edge at 67 to 67 + 25 ADC clocks, through the SLEEP
		decoder.RunUntil (Cpu, 67 + 25 * (ulong)Adck + 40);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[21], Is.EqualTo (1), "the conversion started by ADSC completed on time");
			Assert.That (Cpu.Mmio.Data[20], Is.EqualTo (1), "woken by it, then asleep again");
			Assert.That (Cpu.IsSleeping, Is.True);
		});
		GC.KeepAlive (runner);
	}
}
