using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The waveform equations of ATmega328P 18.7.2 to 18.7.4 on Timer/Counter2 itself, on OC2A (PB3), with the prescale
/// factors only its prescaler has ("The N variable represents the prescale factor (1, 8, 32, 64, 128, 256, or 1024)").
/// </summary>
[TestFixture]
public class Timer2Equation : AvrTestBase
{
	const int DDRB = 0x24, TCCR2A = 0xb0, TCCR2B = 0xb1, OCR2A = 0xb3;

	private GpioPort _portB = null!;

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer2Config);
	}

	// Cycles between successive rising edges of OC2A over the given number of cycles
	private List<int> RisingEdgeGaps (int cycles)
	{
		var gaps = new List<int> ();
		var level = false;
		ulong last = 0;
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
			var now = _portB.GetPinState (3) == PinState.High;
			if (now && !level) {
				if (last != 0) gaps.Add ((int)(Cpu.Cycles - last));
				last = Cpu.Cycles;
			}
			level = now;
		}
		return gaps;
	}

	[TestCase (2, 9, 3, 32, 640, TestName = "CtcAtClk32")]
	[TestCase (2, 4, 5, 128, 1280, TestName = "CtcAtClk128")]
	[Description ("18.7.2: \"f_OCnx = f_clk_I/O / (2 N (1 + OCRnx))\", CTC with OC2A toggled (COM2A1:0 = 1)")]
	public void CtcToggleFrequency (int wgm, int ocr, int cs, int n, int period)
	{
		Cpu.WriteData (DDRB, 1 << 3);
		Cpu.WriteData (OCR2A, (byte)ocr);
		Cpu.WriteData (TCCR2A, (byte)(0x40 | wgm));
		Cpu.WriteData (TCCR2B, (byte)cs);
		var gaps = RisingEdgeGaps (period * 8);
		Assert.That (period, Is.EqualTo (2 * n * (1 + ocr)));
		Assert.That (gaps, Has.Count.GreaterThan (4).And.All.EqualTo (period));
	}

	[TestCase (3, 32, TestName = "FastPwmAtClk32")]
	[TestCase (5, 128, TestName = "FastPwmAtClk128")]
	[Description ("18.7.3: \"f_OCnxPWM = f_clk_I/O / (N 256)\", mode 3, non-inverting")]
	public void FastPwmFrequency (int cs, int n)
	{
		Cpu.WriteData (DDRB, 1 << 3);
		Cpu.WriteData (OCR2A, 50);
		Cpu.WriteData (TCCR2A, 0x80 | 3);
		Cpu.WriteData (TCCR2B, (byte)cs);
		Assert.That (RisingEdgeGaps (n * 256 * 5), Has.Count.GreaterThan (2).And.All.EqualTo (n * 256));
	}

	[TestCase (3, 32, TestName = "PhaseCorrectAtClk32")]
	[TestCase (5, 128, TestName = "PhaseCorrectAtClk128")]
	[Description ("18.7.4: \"f_OCnxPCPWM = f_clk_I/O / (N 510)\", mode 1, non-inverting")]
	public void PhaseCorrectFrequency (int cs, int n)
	{
		Cpu.WriteData (DDRB, 1 << 3);
		Cpu.WriteData (OCR2A, 50);
		Cpu.WriteData (TCCR2A, 0x80 | 1);
		Cpu.WriteData (TCCR2B, (byte)cs);
		Assert.That (RisingEdgeGaps (n * 510 * 5), Has.Count.GreaterThan (2).And.All.EqualTo (n * 510));
	}
}
