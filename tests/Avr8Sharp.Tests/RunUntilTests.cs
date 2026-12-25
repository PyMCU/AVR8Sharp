using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// <see cref="NativeLutDecoder.RunUntil"/> against the loop it replaces: <c>Decode</c> then
/// <c>Tick</c>, one instruction at a time.
/// </summary>
[TestFixture]
public class RunUntilTests
{
	// Timer 0 overflows every 256 cycles into an ISR, around two busy loops and a call. The second loop
	// runs with interrupts off: an overflow in it stays pending and is taken after the SEI, with no
	// clock event due.
	private const string Firmware = @"
        RJMP main
.org 0x40               ; TIMER0 OVF
        RJMP isr
isr:    INC r17
        RETI
main:   LDI r16, 0x01   ; TCCR0B = CS00: timer 0 at the CPU clock
        OUT 0x25, r16
        STS 0x6e, r16   ; TIMSK0 = TOIE0
        SEI
loop:   LDI r24, 0x37
        LDI r25, 0x00
spin:   SBIW r24, 1
        BRNE spin
        CLI
        LDI r24, 0x37
spin2:  SBIW r24, 1
        BRNE spin2
        SEI
        RCALL sub
        RJMP loop
sub:    ADD r18, r17
        RET
";

	[Test (Description = "RunUntil leaves the CPU where Decode + Tick does, for any target, and counts the same instructions")]
	public void Matches_Decode_And_Tick ()
	{
		var program = new AsmProgram (Firmware).Compile ().Program;
		var expected = Build (program);
		var actual = Build (program);
		var decoder = new NativeLutDecoder ();
		var rng = new Random (1);
		var interrupts = 0;
		expected.OnInterruptDispatch += (_, _) => interrupts++;

		for (var chunk = 0; chunk < 50_000; chunk++) {
			var target = expected.Cycles + (ulong)rng.Next (0, 300);
			var instructions = 0L;
			while (expected.Cycles < target) {
				decoder.Decode (expected);
				expected.Tick ();
				instructions++;
			}
			var executed = decoder.RunUntil (actual, target);

			if (executed != instructions || actual.Pc != expected.Pc || actual.Cycles != expected.Cycles ||
			    actual.Sreg != expected.Sreg || !actual.Mmio.Data.AsSpan ().SequenceEqual (expected.Mmio.Data))
				Assert.Fail ($"Chunk {chunk} up to cycle {target}: RunUntil ran {executed} instructions to PC {actual.Pc}, " +
				             $"cycle {actual.Cycles}; Decode + Tick ran {instructions} to PC {expected.Pc}, cycle {expected.Cycles}.");
		}
		// Counted by dispatch, not by r17: that 8-bit counter can wrap to 0 for any timing
		Assert.That (interrupts, Is.Not.Zero, "the timer interrupt ran");
	}

	[Test (Description = "Out of flash RunUntil throws where Decode + Tick throws, and not at all once the target is reached")]
	public void Throws_Where_Decode_Throws ()
	{
		// The flash ends before the timer 0 overflow vector, so taking the interrupt leaves it
		var program = new AsmProgram (@"
        LDI r16, 0x01   ; TCCR0B = CS00
        OUT 0x25, r16
        STS 0x6e, r16   ; TIMSK0 = TOIE0
        SEI
loop:   RJMP loop
").Compile ().Program;
		var expected = Build (program);
		var oneCall = Build (program);
		var stopped = Build (program);
		var decoder = new NativeLutDecoder ();

		Assert.Throws<IndexOutOfRangeException> (() => {
			while (true) {
				decoder.Decode (expected);
				expected.Tick ();
			}
		});
		Assert.That (expected.Pc, Is.EqualTo (0x20), "PC at the vector");

		Assert.Throws<IndexOutOfRangeException> (() => decoder.RunUntil (oneCall, expected.Cycles + 1000));
		Assert.That ((oneCall.Pc, oneCall.Cycles), Is.EqualTo ((expected.Pc, expected.Cycles)), "thrown at the fetch from the vector");

		Assert.That (decoder.RunUntil (stopped, expected.Cycles), Is.GreaterThan (0));
		Assert.That (stopped.Pc, Is.EqualTo (expected.Pc), "target reached right after the interrupt entry: no fetch, no exception");
		Assert.That (decoder.RunUntil (stopped, expected.Cycles), Is.Zero, "nothing to run");
		Assert.Throws<IndexOutOfRangeException> (() => decoder.RunUntil (stopped, ulong.MaxValue));
		Assert.That (stopped.Cycles, Is.EqualTo (expected.Cycles));
	}

	private static AvrCpu Build (byte[] program)
	{
		var cpu = new AvrCpu (program, 256);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config);
		return cpu;
	}
}
