using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// OC0B and OC2B of the ATmega328P and the ATmega2560 with COMnB1:0 = 01 in fast PWM and phase correct PWM, a row the
/// tables call only "Reserved" (ATmega328P Tables 15-6, 15-7, 18-6, 18-7; ATmega2560 Tables 16-6, 16-7, 20-6, 20-7). The
/// row names no waveform and says nothing of the pin. Two statements do: the bit description, "If one or both of the
/// COM0B1:0 bits are set, the OC0B output overrides the normal port functionality of the I/O pin it is connected to"
/// (15.9.1, 18.11.1; 16.9.1, 20.10.1), and the output unit, "The general I/O port function is overridden by the Output
/// Compare (OC0x) from the Waveform Generator if either of the COM0x1:0 bits are set ... The port override function is
/// independent of the Waveform Generation mode" (15.6, 18.6; 16.6, 20.6), unlike 16.8 of the 16-bit timer, which names its
/// tables as exceptions. Figure 15-4 (18-4) draws the multiplexer driven by COMnx1 OR COMnx0. So the pin shows the OCnB
/// register. With the timer stopped nothing changes OCnB: it is set to one by FOCnB in normal mode with COMnB1:0 = 11, then
/// COMnB1:0 = 01 and a PWM mode are selected with PORTxn = 0; the pin stays high.
/// </summary>
[TestFixture]
public class MegaComnB01ReservedOverrideFinding
{
	[TestCase ("ATmega328P", 0, 1)]
	[TestCase ("ATmega328P", 0, 3)]
	[TestCase ("ATmega328P", 0, 5)]
	[TestCase ("ATmega328P", 0, 7)]
	[TestCase ("ATmega328P", 2, 1)]
	[TestCase ("ATmega328P", 2, 3)]
	[TestCase ("ATmega328P", 2, 5)]
	[TestCase ("ATmega328P", 2, 7)]
	[TestCase ("ATmega2560", 0, 1)]
	[TestCase ("ATmega2560", 0, 3)]
	[TestCase ("ATmega2560", 0, 5)]
	[TestCase ("ATmega2560", 0, 7)]
	[TestCase ("ATmega2560", 2, 1)]
	[TestCase ("ATmega2560", 2, 3)]
	[TestCase ("ATmega2560", 2, 5)]
	[TestCase ("ATmega2560", 2, 7)]
	[Description ("15.9.1 (ATmega2560 16.9.1; Timer/Counter2 18.11.1, 20.10.1): \"If one or both of the COM0B1:0 bits are set, the OC0B " +
	              "output overrides the normal port functionality\", and 15.6: \"The port override function is independent of the " +
	              "Waveform Generation mode\"; Tables 15-6/15-7 call COM0B1:0 = 01 \"Reserved\" and name no pin state. OCnB = 1 by " +
	              "FOCnB (normal mode, COMnB1:0 = 11), then COMnB1:0 = 01 in PWM mode 1, 3, 5 or 7 with the timer stopped and " +
	              "PORTxn = 0: the pin keeps showing OCnB, high")]
	public void ComnB01InThePwmModesStillOverridesThePin (string chip, int n, int mode)
	{
		var mega = chip == "ATmega2560";
		var c = MegaComRowsDisconnectedLeaveThePort.Config (mega, n);
		var (port, pin, _, _, _) = MegaComRowsDisconnectedLeaveThePort.Channel (c, 'B');
		string Sts (int a, int v) => MegaComRowsDisconnectedLeaveThePort.Sts (a, v);
		var body = Sts (port - 1, 1 << pin) + Sts (port, 0) + Sts (c.TCCRA, 0x30) + Sts (c.TCCRB, 0x40) +
		           "        nop\n" + $"        lds r20, 0x{port - 2:x3}\n" +
		           Sts (c.TCCRA, 0x10 | mode & 3) + Sts (c.TCCRB, (mode & 4) << 1);
		var (cpu, samples) = MegaComRowsDisconnectedLeaveThePort.Run (mega, c, port, pin, body, 200);
		Assert.That (cpu.Mmio.Data[20] & 1 << pin, Is.EqualTo (1 << pin), "precondition: FOCnB with COMnB1:0 = 11 drives the pin high");
		Assert.That (samples, Is.All.EqualTo (AVR8Sharp.Core.Peripherals.PinState.High), "COMnB1:0 = 01: the pin shows OCnB, not PORTxn");
	}
}
