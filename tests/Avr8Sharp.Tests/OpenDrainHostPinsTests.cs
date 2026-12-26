using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The public GpioPort.OpenCollector on a pin whose value an alternate function or a timer drives.
/// docs/peripherals/index.md: "A high output releases the line ... PINx reads what the bus holds".
/// </summary>
[TestFixture]
public class OpenDrainHostPins : AvrTestBase
{
	const int PIND = 0x29, DDRD = 0x2a, PORTD = 0x2b;
	const int UCSR0B = 0xc1, TXEN = 0x08;
	const int TCCR0A = 0x44, TCCR0B = 0x45;

	private GpioPort _portD = null!;

	protected override void SetupPeripherals ()
	{
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_ = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
	}

	[Test (Description = "An idle TXD (the USART drives 1) on an open-drain pin releases the line whatever PORTD1 holds")]
	public void OpenDrainTxdIdleReleasesTheLine ()
	{
		_portD.OpenCollector = 1 << 1;
		Cpu.WriteData (UCSR0B, TXEN);
		Assert.That (Cpu.Mmio.Data[PIND] & 0x02, Is.EqualTo (0x02), "TXD idle high: released, the bus reads 1");
		Assert.That (_portD.GetPinState (1), Is.EqualTo (PinState.Input), "released, not pulling low");
	}

	[Test (Description = "OC0A cleared by a compare match pulls an open-drain PD6 low whatever PORTD6 holds")]
	public void OpenDrainTimerLowPullsTheLine ()
	{
		_portD.OpenCollector = 1 << 6;
		Cpu.WriteData (DDRD, 1 << 6);
		Cpu.WriteData (PORTD, 1 << 6);
		// Timer 0 stopped, COM0A = 10 (clear on match), FOC0A: OC0A = 0
		Cpu.WriteData (TCCR0A, 0x80);
		Cpu.WriteData (TCCR0B, 0x80);
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.Low), "OC0A = 0 drives the pin low");
		Assert.That (Cpu.Mmio.Data[PIND] & 0x40, Is.Zero);
	}
}
