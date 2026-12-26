using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The wake-up from sleep on a CPU with the 22-bit program counter of the ATmega2560. Its datasheet says it three
/// times: 11.1 "The MCU is then halted for four cycles in addition to the start-up time, executes the interrupt
/// routine", 20.8 "After wake-up, the MCU is halted for four cycles, it executes the interrupt routine", and 7.8.1
/// "the interrupt execution response time is increased by five clock cycles"; the two that agree are followed,
/// with the five-cycle response of 7.8.1 after them.
/// </summary>
[TestFixture]
public class Audit4M2560A_WakeUpTests
{
	const int SMCR = 0x53;
	const int SE = 0x01;
	static readonly InterruptConfig HostInterrupt = new (0x10, 0x6e, 1, 0x35, 1);

	[Test (Description = "11.1: \"If an enabled interrupt occurs while the MCU is in a sleep mode, the MCU wakes up. The MCU is then halted for four cycles in addition to the start-up time, executes the interrupt routine\"; 7.8.1: \"The interrupt execution response for all the enabled AVR interrupts is five clock cycles minimum\" with the three-byte PC")]
	public void IdleWakeUpHaltsFourCyclesThenTheFiveCycleResponse ()
	{
		var program = new AsmProgram (@"
        RJMP main
.org 0x20
        RETI
main:   LDI r16, 0x01
        STS 0x6e, r16
        LDI r16, 0x21
        OUT 0x3E, r16
        LDI r16, 0xFF
        OUT 0x3D, r16
        SEI
loop:   SLEEP
        RJMP loop
").Compile ().Program;
		Array.Resize (ref program, 0x40000);
		var cpu = new AvrCpu (program, 0x2100);
		Assert.That (cpu.Pc22Bits, Is.True);
		cpu.Mmio.Data[SMCR] = SE;
		var decoder = new NativeLutDecoder ();
		void Step () { decoder.Decode (cpu); cpu.Tick (); }
		for (var i = 0; i < 50; i++) Step ();
		Assert.That (cpu.IsSleeping, Is.True);

		var raisedAt = cpu.Cycles;
		cpu.SetInterruptFlag (HostInterrupt);
		cpu.SleepLimit = ulong.MaxValue;
		for (var i = 0; cpu.IsSleeping && i < 100; i++) Step ();
		cpu.SleepLimit = 0;

		Assert.Multiple (() => {
			Assert.That (cpu.Pc, Is.EqualTo (0x10u), "in the vector");
			// one cycle in which the request is seen, four of halt, five of interrupt response (three bytes pushed)
			Assert.That (cpu.Cycles, Is.EqualTo (raisedAt + 1 + 4 + 5));
			Assert.That (cpu.Sp, Is.EqualTo (0x21FF - 3));
		});
	}
}
