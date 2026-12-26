using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.Tests;

/// <summary>
/// The reserved modes of the WGM tables (8-bit modes 4 and 6, 16-bit mode 13) give no TOP, update or TOV row; the emulator
/// runs them as normal mode, and for the outputs too: a compare match acts by the non-PWM rows of the COM tables (toggle,
/// clear, set) and FOCnx forces it, as "The FOC0A bit is only active when the WGM bits specify a non-PWM mode".
/// </summary>
[TestFixture]
public class TimerReservedModeOutputs
{
	[TestCase (0x00, 0x08, TestName = "Timer0Mode4")]
	[TestCase (0x02, 0x08, TestName = "Timer0Mode6")]
	public void Timer0ReservedModeTogglesAndForces (int tccra, int tccrb)
	{
		var cpu = new AVR8Sharp.Core.Cpu (new ushort[0x400], 8192);
		var portD = new GpioPort (cpu, GpioPort.PortDConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config);
		void Run (int n) { for (var i = 0; i < n; i++) { cpu.Cycles++; cpu.Tick (); } }
		cpu.WriteData (0x2a, 1 << 6);                        // DDRD6: OC0A
		cpu.WriteData (0x47, 10);                            // OCR0A
		cpu.WriteData (0x44, (byte)(0x40 | tccra));          // COM0A = 01, toggle
		cpu.WriteData (0x45, (byte)(0x80 | tccrb));          // FOC0A, the reserved mode, stopped
		Assert.That (portD.GetPinState (6), Is.EqualTo (PinState.High), "FOC0A toggles OC0A");
		cpu.WriteData (0x45, (byte)(tccrb | 1));             // clk/1
		Run (20);
		Assert.That (portD.GetPinState (6), Is.EqualTo (PinState.Low), "the match on 10 toggles it back");
	}

	[Test]
	public void Timer1Mode13SetsOnTheMatchAndForces ()
	{
		var cpu = new AVR8Sharp.Core.Cpu (new ushort[0x400], 8192);
		var portB = new GpioPort (cpu, GpioPort.PortBConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer1Config);
		void Run (int n) { for (var i = 0; i < n; i++) { cpu.Cycles++; cpu.Tick (); } }
		cpu.WriteData (0x24, 1 << 1);                        // DDRB1: OC1A
		cpu.WriteData (0x89, 0);
		cpu.WriteData (0x88, 10);                            // OCR1A
		cpu.WriteData (0x80, 0xc1);                          // COM1A = 11 (set), WGM11:10 = 01
		cpu.WriteData (0x81, 0x18);                          // WGM13:12 = 11: mode 13, stopped
		cpu.WriteData (0x82, 0x80);                          // FOC1A: set
		Assert.That (portB.GetPinState (1), Is.EqualTo (PinState.High), "FOC1A sets OC1A");
		cpu.WriteData (0x80, 0x81);                          // COM1A = 10: clear on the match
		cpu.WriteData (0x81, 0x19);                          // clk/1
		Run (20);
		Assert.That (portB.GetPinState (1), Is.EqualTo (PinState.Low), "the match on 10 clears it");
	}
}
