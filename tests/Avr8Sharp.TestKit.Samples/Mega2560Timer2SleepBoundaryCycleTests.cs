using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 20.8, on the Mega preset with its 16K CK start-up from power-save, at the cycle: "The interrupt logic
/// needs one TOSC1 cycle to be reset. If the time between wake-up and re-entering sleep mode is less than one TOSC1
/// cycle, the interrupt will not occur, and the device will fail to wake up." The wake-up is the end of the start-up
/// ("After wake-up, the MCU is halted for four cycles, it executes the interrupt routine"), so it is the start of the
/// cycle W = V - 9, V the cycle the vector runs from (the four cycles of the halt and the five of the interrupt
/// response). SLEEP in cycle S puts the chip to sleep at the end of S, by the rule that what an instruction does lands
/// at the end of its cycle: the time between them is S + 1 - W cycles, and a TOSC1 cycle is 488.28 of them at 16 MHz.
/// So SLEEP in W + 487 (488 cycles) loses the interrupt and SLEEP in W + 488 (489 cycles) does not.
/// </summary>
[TestFixture]
public class Mega2560Timer2SleepBoundaryCycleTests
{
	const ushort Sleep = 0x9588;

	// The overflow wakes the chip; the main line spends 3 n + k cycles more before SLEEP
	private static string Loop (int n, int k) => $@"
        .org 0
        jmp main
        .org 0x3c
        inc r21
        reti
main:   ldi r16, 0x20
        sts 0xb6, r16       ; ASSR = AS2
        ldi r16, 0x01
        sts 0xb1, r16       ; TCCR2B: the crystal undivided, an overflow every 125,000 cycles
        sts 0x70, r16       ; TIMSK2 = TOIE2
wait:   lds r17, 0xb6
        andi r17, 0x1f
        brne wait
        ldi r16, 0x07
        out 0x33, r16       ; SMCR: power-save, SE
        sei
loop:   sleep
        inc r20
        ldi r24, {n}
d:      dec r24
        brne d
" + string.Concat (Enumerable.Repeat ("        nop\n", k)) + @"        rjmp loop
";

	// S - W of the first wake-up, and the interrupts taken in the first 1.1 million cycles (eight overflows)
	internal static (long SleepAfterWake, int Interrupts) Run (int k)
	{
		var mega = new ArduinoMegaSimulation ();
		mega.WithAsm (Loop (156, k));
		mega.RunUntil (s => s.Cpu.Pc == 0x3c / 2, 1_000_000);
		var wake = (long)mega.Cpu.Cycles - 9;
		mega.RunUntil (s => s.Cpu.ProgramMemory[s.Cpu.Pc] == Sleep, 10_000);
		var sleep = (long)mega.Cpu.Cycles - wake;
		mega.RunCycles (1_100_000 - (long)mega.Cpu.Cycles);
		return (sleep, mega.Data[21]);
	}

	[TestCase (0, 486L, 1, TestName = "SleepInWPlus486LosesTheInterrupt")]
	[TestCase (1, 487L, 1, TestName = "SleepInWPlus487LosesTheInterrupt")]
	[TestCase (3, 489L, 8, TestName = "SleepInWPlus489IsWokenByEveryOverflow")]
	[Description ("ATmega2560 20.8: \"If the time between wake-up and re-entering sleep mode is less than one TOSC1 cycle, the " +
	              "interrupt will not occur, and the device will fail to wake up\": SLEEP in cycle W + 486 or W + 487 is asleep 487 " +
	              "or 488 cycles after the wake-up, less than 488.28, and only the first overflow wakes the chip; SLEEP in W + 489 " +
	              "is asleep 490 cycles after it and every overflow does. W + 488, the cycle between, has a test of its own")]
	public void Tosc1CycleFromTheWakeUpToTheSleep (int k, long sleepAfterWake, int interrupts)
	{
		var (s, n) = Run (k);
		Assert.That (s, Is.EqualTo (sleepAfterWake), "the cycle of SLEEP after the wake-up");
		Assert.That (n, Is.EqualTo (interrupts));
	}
}
