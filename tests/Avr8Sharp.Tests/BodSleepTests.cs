using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// "Writing to the BODS bit is controlled by a timed sequence and an enable bit, BODSE in MCUCR. To disable BOD in
/// relevant sleep modes, both BODS and BODSE must first be set to one. Then, to set the BODS bit, BODS must be set to
/// one and BODSE must be set to zero within four clock cycles. The BODS bit is active three clock cycles after it is
/// set. A sleep instruction must be executed while BODS is active in order to turn off the BOD for the actual sleep
/// mode. The BODS bit is automatically cleared after three clock cycles." (ATmega328P, MCUCR; ATtiny25/45/85 and
/// ATtiny24/44/84, MCUCR; ATtiny13A, BODCR)
/// </summary>
[TestFixture]
public class BodSleep
{
	const int MCUCR = 0x55;

	static (AvrCpu Cpu, int Register, int Bods, int Bodse) Chip (string chip)
	{
		switch (chip) {
			case "m328": {
				var cpu = new AvrCpu (new ushort[0x4000]);
				_ = new GpioPort (cpu, GpioPort.PortDConfig);
				_ = new SelfProgrammingPeripheral (cpu, SelfProgrammingPeripheral.Atmega328PConfig);
				return (cpu, MCUCR, 0x40, 0x20);
			}
			case "t85": {
				var cpu = new AvrCpu (new ushort[0x1000], 512);
				// Port B of the ATtiny85: PUD and INT0's sense bits share MCUCR with the sleep bits and BODS
				_ = new GpioPort (cpu, new GpioPortConfig (pin: 0x36, ddr: 0x37, port: 0x38,
					externalInterrupts: [null, null, new ExternalInterrupt (eicr: 0x55, iscOffset: 0, eimsk: 0x5B, eifr: 0x5A, index: 6, interrupt: 1)],
					pullUpDisable: 1 << 6));
				_ = new SelfProgrammingPeripheral (cpu, SelfProgrammingPeripheral.Attiny85Config);
				return (cpu, MCUCR, 0x80, 0x04);
			}
			case "t84": {
				var cpu = new AvrCpu (new ushort[0x1000], 512);
				_ = new SelfProgrammingPeripheral (cpu, SelfProgrammingPeripheral.Attiny84Config);
				return (cpu, MCUCR, 0x80, 0x04);
			}
			default: {
				var cpu = new AvrCpu (new ushort[0x200], 64);
				_ = new SelfProgrammingPeripheral (cpu, SelfProgrammingPeripheral.Attiny13Config);
				return (cpu, 0x50, 0x02, 0x01);
			}
		}
	}

	static void Pass (AvrCpu cpu, int cycles)
	{
		cpu.Cycles += (ulong)cycles;
		cpu.Tick ();
	}

	[TestCase ("m328")]
	[TestCase ("t85")]
	[TestCase ("t84")]
	[TestCase ("t13")]
	public void TimedSequenceSetsBodsForThreeCycles (string chip)
	{
		var (cpu, register, bods, bodse) = Chip (chip);
		cpu.WriteData ((ushort)register, (byte)(bods | bodse));
		Assert.That (cpu.ReadData ((ushort)register) & (bods | bodse), Is.EqualTo (bodse), "after the first write: BODSE set, BODS not yet");
		Pass (cpu, 4);
		cpu.WriteData ((ushort)register, (byte)bods);
		Assert.That (cpu.ReadData ((ushort)register) & (bods | bodse), Is.EqualTo (bods), "BODS set by the second write, in the fourth cycle");
		Pass (cpu, 3);
		Assert.That (cpu.ReadData ((ushort)register) & bods, Is.EqualTo (bods), "through the third cycle after it was set");
		Pass (cpu, 1);
		Assert.That (cpu.ReadData ((ushort)register) & bods, Is.Zero, "cleared at the end of the third cycle");
	}

	[TestCase ("m328")]
	[TestCase ("t13")]
	public void BodsWithoutTheSequenceIsIgnored (string chip)
	{
		var (cpu, register, bods, bodse) = Chip (chip);
		cpu.WriteData ((ushort)register, (byte)bods);
		Assert.That (cpu.ReadData ((ushort)register) & bods, Is.Zero, "BODS alone");

		cpu.WriteData ((ushort)register, (byte)(bods | bodse));
		Pass (cpu, 5);
		cpu.WriteData ((ushort)register, (byte)bods);
		Assert.That (cpu.ReadData ((ushort)register) & (bods | bodse), Is.Zero, "BODS five cycles after BODS and BODSE");
	}

	[Test (Description = "ATmega328P: PUD and IVSEL keep their own rules beside the sequence")]
	public void Mega328OtherBitsUnaffected ()
	{
		var (cpu, _, bods, bodse) = Chip ("m328");
		cpu.WriteData (MCUCR, (byte)(0x10 | bods | bodse)); // PUD
		cpu.WriteData (MCUCR, (byte)(0x10 | bods));
		Assert.That (cpu.ReadData (MCUCR), Is.EqualTo (0x10 | bods));
		cpu.WriteData (MCUCR, 0x01); // IVCE
		cpu.WriteData (MCUCR, 0x02); // IVSEL
		Assert.That (cpu.ReadData (MCUCR), Is.EqualTo (0x02), "IVSEL set by its own timed sequence, PUD written as zero, BODS cleared by the zero");
	}

	[Test (Description = "ATtiny85: the sleep and interrupt sense bits of MCUCR are stored as written beside the sequence")]
	public void Tiny85SleepBitsUnaffected ()
	{
		var (cpu, _, bods, bodse) = Chip ("t85");
		const int se = 0x20, powerDown = 0x10, isc = 0x03;
		cpu.WriteData (MCUCR, (byte)(bods | bodse | se | powerDown | isc));
		cpu.WriteData (MCUCR, (byte)(bods | se | powerDown | isc));
		Assert.That (cpu.ReadData (MCUCR), Is.EqualTo (bods | se | powerDown | isc));
		Pass (cpu, 4);
		Assert.That (cpu.ReadData (MCUCR), Is.EqualTo (se | powerDown | isc));
	}
}
