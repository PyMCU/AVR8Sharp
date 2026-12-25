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
	// Timer 0 overflows every 256 cycles, and its compare match A comes one clock before each overflow:
	// both go to one ISR, which saves SREG. Each pass of the main loop runs a busy loop with interrupts on
	// and two with interrupts off, and re-enables them once with SEI and once with a write to SREG. An
	// interrupt raised while they are off is taken one instruction after either, with no clock event due;
	// one raised in the ISR is taken one main-line instruction after its RETI.
	private const string Firmware = @"
        RJMP main
.org 0x38               ; TIMER0 COMPA
        RJMP isr
.org 0x40               ; TIMER0 OVF
        RJMP isr
isr:    PUSH r16
        IN r16, 0x3f
        INC r17
        OUT 0x3f, r16
        POP r16
        RETI
main:   LDI r16, 0x01   ; TCCR0B = CS00: timer 0 at the CPU clock
        OUT 0x25, r16
        LDI r16, 0xff   ; OCR0A = 0xff
        OUT 0x27, r16
        LDI r16, 0x03   ; TIMSK0 = OCIE0A | TOIE0
        STS 0x6e, r16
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
        CLI
        LDI r24, 0x37
spin3:  SBIW r24, 1
        BRNE spin3
        IN r16, 0x3f    ; I set again through SREG
        ORI r16, 0x80
        OUT 0x3f, r16
        RJMP loop
sub:    ADD r18, r17
        RET
";

	[Test (Description = "RunUntil leaves the CPU where Decode + Tick does, for any target, and counts the same instructions")]
	public void Matches_Decode_And_Tick ()
	{
		var compiled = new AsmProgram (Firmware).Compile ();
		var expected = Build (compiled.Program);
		var actual = Build (compiled.Program);
		var decoder = new NativeLutDecoder ();
		var rng = new Random (1);

		// What the PC pushed by an interrupt entry says about where it was taken
		var afterSei = (uint)compiled.Labels["sub"] / 2; // the RCALL after SEI ran
		var afterSregWrite = (uint)compiled.Labels["loop"] / 2; // the RJMP after OUT SREG ran
		int interrupts = 0, takenAfterSei = 0, takenAfterSregWrite = 0, takenAfterReti = 0;
		var lastEntry = 0UL;
		var lastPc = uint.MaxValue;
		expected.OnInterruptDispatch += (_, pc) => {
			interrupts++;
			if (pc == afterSei) takenAfterSei++;
			if (pc == afterSregWrite) takenAfterSregWrite++;
			// Right after the ISR of the previous entry (17 cycles), and the main line moved on in between
			if (expected.Cycles - lastEntry < 30 && pc != lastPc) takenAfterReti++;
			lastEntry = expected.Cycles;
			lastPc = pc;
		};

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
		TestContext.Out.WriteLine ($"{interrupts} interrupts: {takenAfterSei} after SEI, {takenAfterSregWrite} after OUT SREG, {takenAfterReti} after RETI");
		Assert.Multiple (() => {
			Assert.That (takenAfterSei, Is.GreaterThan (1000), "interrupts taken one instruction after SEI");
			Assert.That (takenAfterSregWrite, Is.GreaterThan (1000), "interrupts taken one instruction after a write to SREG");
			Assert.That (takenAfterReti, Is.GreaterThan (1000), "interrupts taken one instruction after RETI");
		});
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
