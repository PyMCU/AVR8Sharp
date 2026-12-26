using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The waveform equations of ATmega2560 20.4.2 to 20.4.4 on its own Timer/Counter2, on OC2A (PB4) and OC2B (PH6), with
/// the prescale factors only that prescaler has ("The N variable represents the prescale factor (1, 8, 32, 64, 128, 256,
/// or 1024)"). Timer2EquationTests has the ATmega328P.
/// </summary>
[TestFixture]
public class Timer2EquationMega2560 : AvrTestBase
{
	const int DDRB = 0x24, DDRH = 0x101, TCCR2A = 0xb0, TCCR2B = 0xb1, OCR2A = 0xb3, OCR2B = 0xb4;

	private GpioPort _portB = null!, _portH = null!;

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, GpioPort.Mega2560PortBConfig);
		_portH = new GpioPort (Cpu, GpioPort.Mega2560PortHConfig);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Mega2560Timer2Config);
	}

	// Cycles between successive rising edges of OC2A or OC2B over the given number of cycles
	private List<int> RisingEdgeGaps (char channel, int cycles)
	{
		var gaps = new List<int> ();
		var level = false;
		ulong last = 0;
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
			var now = (channel == 'A' ? _portB.GetPinState (4) : _portH.GetPinState (6)) == PinState.High;
			if (now && !level) {
				if (last != 0) gaps.Add ((int)(Cpu.Cycles - last));
				last = Cpu.Cycles;
			}
			level = now;
		}
		return gaps;
	}

	private void Outputs ()
	{
		Cpu.WriteData (DDRB, 1 << 4);
		Cpu.WriteData (DDRH, 1 << 6);
	}

	[TestCase (9, 1, 1, 20, TestName = "CtcAtClk1")]
	[TestCase (9, 3, 32, 640, TestName = "CtcAtClk32")]
	[TestCase (4, 5, 128, 1280, TestName = "CtcAtClk128")]
	[TestCase (0, 7, 1024, 2048, TestName = "CtcAtClk1024")]
	[Description ("20.4.2: \"The waveform frequency is defined by the following equation: f_OCnx = f_clk_I/O / (2 N (1 + OCRnx))\", " +
	              "CTC (WGM22:0 = 2) with OC2A toggled (COM2A1:0 = 1)")]
	public void CtcToggleFrequency (int ocr, int cs, int n, int period)
	{
		Outputs ();
		Cpu.WriteData (OCR2A, (byte)ocr);
		Cpu.WriteData (TCCR2A, 0x40 | 2);
		Cpu.WriteData (TCCR2B, (byte)cs);
		var gaps = RisingEdgeGaps ('A', period * 8);
		Assert.That (period, Is.EqualTo (2 * n * (1 + ocr)));
		Assert.That (gaps, Has.Count.GreaterThan (4).And.All.EqualTo (period));
	}

	[TestCase ('A', 3, 32, TestName = "FastPwmOc2aAtClk32")]
	[TestCase ('A', 5, 128, TestName = "FastPwmOc2aAtClk128")]
	[TestCase ('B', 2, 8, TestName = "FastPwmOc2bAtClk8")]
	[TestCase ('B', 6, 256, TestName = "FastPwmOc2bAtClk256")]
	[Description ("20.4.3: \"The PWM frequency for the output can be calculated by the following equation: f_OCnxPWM = f_clk_I/O / " +
	              "(N 256)\", mode 3, non-inverting (COM2x1:0 = 2), OCR2x = 50")]
	public void FastPwmFrequency (char channel, int cs, int n)
	{
		Outputs ();
		Cpu.WriteData (OCR2A, 50);
		Cpu.WriteData (OCR2B, 50);
		Cpu.WriteData (TCCR2A, (byte)((channel == 'A' ? 0x80 : 0x20) | 3));
		Cpu.WriteData (TCCR2B, (byte)cs);
		Assert.That (RisingEdgeGaps (channel, n * 256 * 5), Has.Count.GreaterThan (2).And.All.EqualTo (n * 256));
	}

	[TestCase ('A', 3, 32, TestName = "PhaseCorrectOc2aAtClk32")]
	[TestCase ('A', 5, 128, TestName = "PhaseCorrectOc2aAtClk128")]
	[TestCase ('B', 2, 8, TestName = "PhaseCorrectOc2bAtClk8")]
	[TestCase ('B', 4, 64, TestName = "PhaseCorrectOc2bAtClk64")]
	[Description ("20.4.4: \"The PWM frequency for the output when using phase correct PWM can be calculated by the following " +
	              "equation: f_OCnxPCPWM = f_clk_I/O / (N 510)\", mode 1, non-inverting (COM2x1:0 = 2), OCR2x = 50")]
	public void PhaseCorrectFrequency (char channel, int cs, int n)
	{
		Outputs ();
		Cpu.WriteData (OCR2A, 50);
		Cpu.WriteData (OCR2B, 50);
		Cpu.WriteData (TCCR2A, (byte)((channel == 'A' ? 0x80 : 0x20) | 1));
		Cpu.WriteData (TCCR2B, (byte)cs);
		Assert.That (RisingEdgeGaps (channel, n * 510 * 5), Has.Count.GreaterThan (2).And.All.EqualTo (n * 510));
	}
}
