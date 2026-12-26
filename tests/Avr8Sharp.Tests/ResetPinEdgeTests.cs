using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// A reset returns the pins to inputs, so a pin that was high can read low afterwards. That
/// is a reset value, not an edge seen by a running peripheral: "During reset, all I/O
/// Registers are set to their initial values" (ATmega2560 datasheet 12.1), and the initial
/// value of every flag is 0 (17.11.37 TIFR1, 15.2.4 EIFR, 15.2.6 PCIFR; ATmega328P 15.9.7 TIFR0).
/// </summary>
[TestFixture]
public class ResetPinEdges
{
	private const ushort PIND = 0x29;
	private const ushort DDRD = 0x2a;
	private const ushort PORTD = 0x2b;
	private const ushort DDRE = 0x2d;
	private const ushort PORTE = 0x2e;
	private const ushort PCIFR = 0x3b;
	private const ushort EIFR = 0x3c;
	private const ushort EIMSK = 0x3d;
	private const ushort PCICR = 0x68;
	private const ushort EICRB = 0x6a;
	private const ushort PCMSK1 = 0x6c;
	private const ushort TIFR0 = 0x35;
	private const ushort TCCR0B = 0x45;
	private const ushort TCNT0 = 0x46;
	private const ushort TIFR1 = 0x36;

	[TestCase (true, TestName = "Icp1HighAsOutputAtResetLeavesIcf1Clear")]
	[TestCase (false, TestName = "Icp1HighThroughPullUpAtResetLeavesIcf1Clear")]
	public void Icp1HighAtResetLeavesIcf1Clear (bool output)
	{
		var cpu = new AvrCpu (new ushort[0x400]);
		var portD = new GpioPort (cpu, GpioPort.Mega2560PortDConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer1Config);
		cpu.WriteData (DDRD, (byte)(output ? 0x10 : 0)); // ICP1 is PD4
		cpu.WriteData (PORTD, 0x10);
		cpu.WriteData (TIFR1, 0xff);
		Assert.That (cpu.Mmio.Data[TIFR1], Is.Zero, "TIFR1 before the reset");

		cpu.Reset ();

		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[TIFR1], Is.Zero, "TIFR1 after the reset");
			Assert.That (cpu.Mmio.Data[PIND] & 0x10, Is.Zero, "PD4 floats low after the reset");
		});

		// The port still sees edges after the reset: ICES1 = 0 selects the falling one
		// A pulse of one cycle: the pin is "sampled once every system clock cycle", so it must last until a sample
		portD.SetPinValue (4, true);
		cpu.Cycles += 1;
		cpu.Tick ();
		portD.SetPinValue (4, false);
		// ICP1 is "sampled using the same technique as for the T1 pin": three cycles to the capture
		cpu.Cycles += 3;
		cpu.Tick ();
		Assert.That (cpu.Mmio.Data[TIFR1] & 0x20, Is.EqualTo (0x20), "ICF1 on a falling edge after the reset");
	}

	[Test]
	public void T0HighAtResetDoesNotClockTimer0 ()
	{
		var cpu = new AvrCpu (new ushort[0x400]);
		// Created before the timer, so the port resets first and the timer still listens to T0 (PD4)
		_ = new GpioPort (cpu, GpioPort.PortDConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config);
		cpu.WriteData (PORTD, 0x10); // Pull-up: T0 reads high
		cpu.WriteData (TCCR0B, 6); // External clock on T0, falling edge
		cpu.Cycles++;
		cpu.Tick ();
		cpu.WriteData (TCNT0, 0xff); // The next clock overflows
		cpu.Cycles++;
		cpu.Tick ();
		cpu.WriteData (TIFR0, 0xff);

		cpu.Reset ();

		Assert.That (cpu.Mmio.Data[TIFR0], Is.Zero, "TIFR0 after the reset");
	}

	[Test]
	public void PinsHighAtResetLeaveEifrAndPcifrClear ()
	{
		var cpu = new AvrCpu (new ushort[0x400]);
		_ = new GpioPort (cpu, GpioPort.Mega2560PortEConfig);
		cpu.WriteData (EICRB, 0x02); // INT4 on a falling edge
		cpu.WriteData (EIMSK, 0x10);
		cpu.WriteData (PCMSK1, 0x01); // PCINT8 is PE0
		cpu.WriteData (PCICR, 0x02);
		cpu.WriteData (DDRE, 0x01);
		cpu.WriteData (PORTE, 0x11); // PE0 output high, PE4 (INT4) pulled up
		cpu.WriteData (EIFR, 0xff);
		cpu.WriteData (PCIFR, 0xff);

		cpu.Reset ();

		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[EIFR], Is.Zero, "EIFR after the reset");
			Assert.That (cpu.Mmio.Data[PCIFR], Is.Zero, "PCIFR after the reset");
		});
	}
}
