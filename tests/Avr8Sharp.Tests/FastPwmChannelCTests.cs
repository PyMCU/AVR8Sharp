using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The third compare channel of the ATmega2560's 16-bit timers in fast PWM: set at BOTTOM,
/// cleared on the compare match, like channels A and B.
/// </summary>
[TestFixture]
public class FastPwmChannelC : AvrTestBase
{
	private const int DDRB = 0x24;
	private const int TCCR1A = 0x80;
	private const int TCCR1B = 0x81;
	private const int OCR1C = 0x8c;
	private const int OCR1CH = 0x8d;
	private const int COM1C1 = 0x08;
	private const int WGM10 = 0x01;
	private const int WGM12 = 0x08;
	private const int CS10 = 0x01;

	// Timer 1 with the channel C of the ATmega2560, its output on PB3 of this port B
	private static readonly TimerConfig Timer1WithChannelC = TimerPeripheral.Timer1Config.CreateNew (
		ocrc: OCR1C,
		ocfc: 8,
		ociec: 8,
		comparatorCInterrupt: 0x22,
		comparatorPortC: GpioPort.PortBConfig.PORT,
		comparatorPinC: 3
	);

	private GpioPort _portB = null!;

	protected override void SetupPeripherals ()
	{
		_ = new TimerPeripheral (Cpu, Timer1WithChannelC);
		_portB = new GpioPort (Cpu, GpioPort.PortBConfig);
	}

	[Test (Description = "OC1C in non-inverting fast PWM is high for OCR1C + 1 counts of every period")]
	[Explicit ("Expected to fail until PR #30 adds channel C to the fast PWM action at BOTTOM")]
	public void NonInvertingHighForOcrPlusOne ()
	{
		Cpu.WriteData (DDRB, 0x08); // PB3 (OC1C) as output
		Cpu.WriteData (OCR1CH, 0x00);
		Cpu.WriteData (OCR1C, 64);
		// WGM13:0 = 0101, fast PWM with TOP = 0x00ff
		Cpu.WriteData (TCCR1A, COM1C1 | WGM10);
		Cpu.WriteData (TCCR1B, WGM12 | CS10);

		// One count per cycle; the first period settles the waveform, the second is measured
		var high = 0;
		for (var count = 0; count < 2 * 256; count++) {
			Cpu.Cycles++;
			Cpu.Tick ();
			if (count >= 256 && _portB.GetPinState (3) == PinState.High) high++;
		}

		Assert.That (high, Is.EqualTo (65));
	}
}
