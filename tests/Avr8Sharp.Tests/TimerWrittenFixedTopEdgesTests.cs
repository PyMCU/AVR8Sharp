using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The edges of "an 8-bit counter written to its fixed TOP gives OCnx the up-counting level there" (ATmega328P 15.7.4,
/// 18.7.4): written while counting down, with a prescaler, on Timer/Counter2 clocked synchronously and from TOSC1.
/// Each case uses the inverted output (COMnA = 3), whose register starts at 0, the level of the down-counting match,
/// so the up-counting level is high.
/// </summary>
[TestFixture]
public class TimerWrittenFixedTopEdges : AvrTestBase
{
	const int TCCR0A = 0x44, TCCR0B = 0x45, TCNT0 = 0x46, OCR0A = 0x47;
	const int TCCR2A = 0xb0, TCCR2B = 0xb1, TCNT2 = 0xb2, OCR2A = 0xb3, ASSR = 0xb6;
	const int DDRB = 0x24, DDRD = 0x2a;
	const int WGM00 = 1, COM_A_INVERTED = 0xC0, AS2 = 1 << 5;
	const byte OC0A = 6; // PD6
	const byte OC2A = 3; // PB3

	private GpioPort _portB = null!;
	private GpioPort _portD = null!;

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer2Config);
	}

	// Jumps from clock event to clock event, as in Timer2AsyncTests
	private void Run (ulong cycles)
	{
		var end = Cpu.Cycles + cycles;
		while (Cpu.Cycles < end) {
			Cpu.Cycles = Math.Min (end, Math.Max (Cpu.Cycles + 1, Cpu._nextEventCycle));
			Cpu.Tick ();
		}
	}

	private void RunUntil (int tcnt, int value, ulong step)
	{
		for (var i = 0; i < 2000 && Cpu.ReadData ((ushort)tcnt) != value; i++) Run (step);
		Assert.That (Cpu.ReadData ((ushort)tcnt), Is.EqualTo (value));
	}

	[TestCase (1, TestName = "Timer0Clk1")]
	[TestCase (3, TestName = "Timer0Clk64")]
	[Description ("ATmega328P 15.7.4: \"The timer starts counting from a value higher than the one in OCRnx, and for that " +
	              "reason misses the Compare Match and hence the OCnx change that would have happened on the way up\". " +
	              "Mode 1, OCR0A = 0x80, inverted, counting up at 0x20: TCNT0 = 0xFF written; counting down above OCR0A " +
	              "the output has the up-counting level (high)")]
	public void WrittenWhileCountingUp (int cs)
	{
		var step = cs == 1 ? 1UL : 64UL;
		Cpu.WriteData (DDRD, 1 << OC0A);
		Cpu.WriteData (OCR0A, 0x80);
		Cpu.WriteData (TCCR0A, COM_A_INVERTED | WGM00);
		Cpu.WriteData (TCCR0B, (byte)cs);
		RunUntil (TCNT0, 0x20, step);
		Assert.That (_portD.GetPinState (OC0A), Is.EqualTo (PinState.Low), "the register's reset value, the down-counting level");
		Cpu.WriteData (TCNT0, 0xFF);
		Run (20 * step);
		Assert.That (Cpu.ReadData (TCNT0), Is.InRange (0x81, 0xF0), "counting down from TOP, above OCR0A");
		Assert.That (_portD.GetPinState (OC0A), Is.EqualTo (PinState.High));
	}

	[Test (Description = "ATmega328P 15.7.4, the same case counting down: below OCR0A after the down-counting match " +
	                     "(low), TCNT0 = 0xFF written; the counter starts again from a value higher than OCR0A and the " +
	                     "output takes the up-counting level (high), then the down-counting match clears it again")]
	public void WrittenWhileCountingDown ()
	{
		Cpu.WriteData (DDRD, 1 << OC0A);
		Cpu.WriteData (OCR0A, 0x80);
		Cpu.WriteData (TCCR0A, COM_A_INVERTED | WGM00);
		Cpu.WriteData (TCCR0B, 1);
		RunUntil (TCNT0, 0x90, 1);  // up
		Run (300);                  // past TOP and down below OCR0A: 0x90 + 0x6F up, then 0xFF - 0xBD = 0x42
		Assert.That (Cpu.ReadData (TCNT0), Is.InRange (0x20, 0x7F));
		Assert.That (_portD.GetPinState (OC0A), Is.EqualTo (PinState.Low), "cleared by the down-counting match");
		Cpu.WriteData (TCNT0, 0xFF);
		Run (20);
		Assert.That (Cpu.ReadData (TCNT0), Is.InRange (0x81, 0xF0));
		Assert.That (_portD.GetPinState (OC0A), Is.EqualTo (PinState.High), "the up-counting level from TOP");
		Run (0x80);
		Assert.That (_portD.GetPinState (OC0A), Is.EqualTo (PinState.Low), "the next down-counting match");
	}

	[TestCase (false, TestName = "Timer2Synchronous")]
	[TestCase (true, TestName = "Timer2FromTosc1")]
	[Description ("ATmega328P 18.7.4, the Timer/Counter2 copy of 15.7.4: \"The timer starts counting from a value higher " +
	              "than the one in OCR2A, and for that reason misses the Compare Match\". Mode 1, OCR2A = 0x80, inverted, " +
	              "counting up at 0x20: TCNT2 = 0xFF written (latched after two TOSC1 edges when asynchronous)")]
	public void Timer2WrittenWhileCountingUp (bool async)
	{
		var step = async ? 489UL : 1UL;
		if (async) {
			Cpu.WriteData (ASSR, AS2);
			Run (2000);
		}
		Cpu.WriteData (DDRB, 1 << OC2A);
		Cpu.WriteData (OCR2A, 0x80);
		Cpu.WriteData (TCCR2A, COM_A_INVERTED | WGM00);
		Cpu.WriteData (TCCR2B, 1);
		Run (5 * step); // the asynchronous writes latched
		RunUntil (TCNT2, 0x20, step);
		Assert.That (_portB.GetPinState (OC2A), Is.EqualTo (PinState.Low));
		Cpu.WriteData (TCNT2, 0xFF);
		Run (20 * step);
		Assert.That (Cpu.ReadData (TCNT2), Is.InRange (0x81, 0xF0), "counting down from TOP, above OCR2A");
		Assert.That (_portB.GetPinState (OC2A), Is.EqualTo (PinState.High));
	}
}
