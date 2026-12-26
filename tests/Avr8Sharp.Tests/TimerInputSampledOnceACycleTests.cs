using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.Tests;

/// <summary>
/// "The T1/T0 pin is sampled once every system clock cycle by the pin synchronization logic. The synchronized (sampled)
/// signal is then passed through the edge detector" (ATmega328P 17.3, ATmega2560 18.3), and "Both the Input Capture pin
/// (ICP1) and the Analog Comparator output (ACO) inputs are sampled using the same technique as for the T1 pin" (16.6.1):
/// a pulse that starts and ends between two samples is never seen, and changes on one cycle show the sampler one level.
/// Edges a cycle or more apart keep their delay: three clocks, seven with the noise canceller.
/// </summary>
[TestFixture]
public class TimerInputSampledOnceACycle
{
	private static void Run (AVR8Sharp.Core.Cpu cpu, int cycles)
	{
		for (var i = 0; i < cycles; i++) { cpu.Cycles++; cpu.Tick (); }
	}

	public static IEnumerable<TestCaseData> ExternalClocks ()
	{
		yield return new TestCaseData ("Uno T0 PD4", TimerPeripheral.Timer0Config, GpioPort.PortDConfig);
		yield return new TestCaseData ("Uno T1 PD5", TimerPeripheral.Timer1Config, GpioPort.PortDConfig);
		yield return new TestCaseData ("Mega T0 PD7", TimerPeripheral.Mega2560Timer0Config, GpioPort.Mega2560PortDConfig);
		yield return new TestCaseData ("Mega T5 PL2", TimerPeripheral.Mega2560Timer5Config, GpioPort.Mega2560PortLConfig);
	}

	[TestCaseSource (nameof (ExternalClocks))]
	public void PulsesWithinOneCycleOnTnAreNotCounted (string name, TimerConfig config, GpioPortConfig portConfig)
	{
		var cpu = new AVR8Sharp.Core.Cpu (new ushort[0x400], 8192);
		var port = new GpioPort (cpu, portConfig);
		_ = new TimerPeripheral (cpu, config);
		var pin = config.ExternalClockPin;
		cpu.WriteData (config.TCCRB, 7);
		Run (cpu, 5);
		port.SetPinValue (pin, true); port.SetPinValue (pin, false);   // one pulse between two samples
		Run (cpu, 5);
		port.SetPinValue (pin, true); port.SetPinValue (pin, false);   // two of them
		port.SetPinValue (pin, true); port.SetPinValue (pin, false);
		Run (cpu, 5);
		Assert.That (cpu.ReadData (config.TCNT), Is.Zero, $"{name}: no sample saw the pin high");

		port.SetPinValue (pin, true); port.SetPinValue (pin, false); port.SetPinValue (pin, true);   // high when sampled
		Run (cpu, 5);
		Assert.That (cpu.ReadData (config.TCNT), Is.EqualTo (1), $"{name}: three changes on a cycle are one");
		port.SetPinValue (pin, false); Run (cpu, 1); port.SetPinValue (pin, true);   // a cycle apart: an edge
		Run (cpu, 5);
		Assert.That (cpu.ReadData (config.TCNT), Is.EqualTo (2), $"{name}: a pulse of one cycle counts");
	}

	[TestCase (false, TestName = "PulseWithinOneCycleOnIcp1CapturesNothing")]
	[TestCase (true, TestName = "PulseWithinOneCycleOnIcp1CapturesNothingWithTheNoiseCanceller")]
	public void PulseWithinOneCycleOnIcp1 (bool noiseCanceller)
	{
		var cpu = new AVR8Sharp.Core.Cpu (new ushort[0x400], 8192);
		var portB = new GpioPort (cpu, GpioPort.PortBConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer1Config);
		cpu.WriteData (0x81, (byte)((noiseCanceller ? 0x80 : 0) | 0x40 | 1));   // TCCR1B: ICNC1, ICES1 (rising), clk/1
		Run (cpu, 20);
		portB.SetPinValue (0, true); portB.SetPinValue (0, false);
		Run (cpu, 20);
		Assert.That (cpu.Mmio.Data[0x36] & 0x20, Is.Zero, "no capture");
		portB.SetPinValue (0, true);   // held: captured three (seven) clocks later
		Run (cpu, noiseCanceller ? 6 : 2);
		Assert.That (cpu.Mmio.Data[0x36] & 0x20, Is.Zero, "not yet");
		Run (cpu, 1);
		Assert.That (cpu.Mmio.Data[0x36] & 0x20, Is.EqualTo (0x20), "captured with its delay");
	}
}
