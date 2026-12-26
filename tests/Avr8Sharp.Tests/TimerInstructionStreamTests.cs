using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// What a timer does is a function of its own clock and of the cycles its registers are written in, not of the
/// instructions that run meanwhile. The same setup, written at the same cycles, followed by loops of different
/// instructions (NOPs, RJMP .+0, LPM, RCALL and RET, a load and a store of RAM, LDS of TCNT0, SLEEP in idle), with the
/// timers' interrupts taken and returned from: the same compare output edges with the same dates and the same timer
/// events (overflow, compare match) on the same cycles. A clock event that falls on the second cycle of an instruction is
/// served at the boundary after it, late; what its clock moves must still carry the clock's own cycle.
/// </summary>
[TestFixture]
public class TimerInstructionStream
{
	private const string Setup = @"
        rjmp main
.org 0x0e
        reti            ; TIMER2 COMPA
.org 0x12
        reti            ; TIMER2 OVF
.org 0x16
        reti            ; TIMER1 COMPA
.org 0x1a
        reti            ; TIMER1 OVF
.org 0x1c
        reti            ; TIMER0 COMPA
.org 0x20
        reti            ; TIMER0 OVF
.org 0x68
main:   ldi r16, 0xff
        out 0x04, r16           ; DDRB
        out 0x0a, r16           ; DDRD
        ldi r16, 0x01
        out 0x33, r16           ; SMCR: idle, SE
        ldi r16, 37
        out 0x27, r16           ; OCR0A
        ldi r16, 0x42
        out 0x24, r16           ; TCCR0A: CTC, toggle OC0A
        ldi r16, 0x03
        sts 0x6e, r16           ; TIMSK0: OCIE0A, TOIE0
        ldi r16, 0x01
        out 0x25, r16           ; TCCR0B: clk/1
        ldi r16, 0
        sts 0x89, r16
        ldi r16, 90
        sts 0x88, r16           ; OCR1A
        ldi r16, 0x81
        sts 0x80, r16           ; TCCR1A: COM1A1, phase correct 8-bit
        ldi r16, 0x03
        sts 0x6f, r16           ; TIMSK1
        ldi r16, 0x02
        sts 0x81, r16           ; TCCR1B: clk/8
        ldi r16, 77
        sts 0xb3, r16           ; OCR2A
        ldi r16, 0x83
        sts 0xb0, r16           ; TCCR2A: COM2A1, fast PWM
        ldi r16, 0x03
        sts 0x70, r16           ; TIMSK2
        ldi r16, 0x01
        sts 0xb1, r16           ; TCCR2B: clk/1
        ldi r30, 0
        ldi r31, 0
        sei
";

	public static readonly (string Name, string Loop)[] Fillers = [
		("Nops", "loop:   nop\n        nop\n        nop\n        rjmp loop\n"),
		("Rjmp", "loop:   rjmp .+0\n        rjmp .+0\n        rjmp loop\n"),
		("Lpm", "loop:   lpm r0, Z\n        rjmp loop\n"),
		("RcallRet", "loop:   rcall sub\n        rjmp loop\nsub:    ret\n"),
		("LdsSts", "loop:   lds r0, 0x100\n        sts 0x101, r0\n        rjmp loop\n"),
		("LdsTcnt0", "loop:   lds r0, 0x46\n        rjmp loop\n"),
		("SleepIdle", "loop:   sleep\n        rjmp loop\n"),
	];

	private static List<string> Run (string loop)
	{
		var cpu = new AvrCpu (new AsmProgram (Setup + loop).Compile ().Program, 2048);
		var log = new List<string> ();
		var portB = new GpioPort (cpu, GpioPort.PortBConfig);
		var portD = new GpioPort (cpu, GpioPort.PortDConfig);
		portB.AddListener ((v, _) => log.Add ($"{cpu.EventCycle} PORTB {v:X2}"));
		portD.AddListener ((v, _) => log.Add ($"{cpu.EventCycle} PORTD {v:X2}"));
		var timers = new[] { TimerPeripheral.Timer0Config, TimerPeripheral.Timer1Config, TimerPeripheral.Timer2Config }
			.Select (c => new TimerPeripheral (cpu, c)).ToArray ();
		for (var i = 0; i < 3; i++) {
			var n = i;
			timers[i].OnTimerEvent = e => log.Add ($"{cpu.EventCycle} T{n} {e}");
		}
		new NativeLutDecoder ().RunUntil (cpu, 20_000);
		// Things on one cycle in any order: the timers are served in the order their events were queued
		return log.OrderBy (l => ulong.Parse (l[..l.IndexOf (' ')])).ThenBy (l => l, StringComparer.Ordinal).ToList ();
	}

	[TestCaseSource (nameof (Names))]
	public void TimerEventsAndEdgesKeepTheirCyclesWhateverRunsMeanwhile (string name)
	{
		var reference = Run (Fillers[0].Loop);
		var other = Run (Fillers.First (f => f.Name == name).Loop);
		Assert.That (reference.Count, Is.GreaterThan (100));
		// Both runs start their logs at the end of the same setup; compare from the first event to the last of the shorter
		var n = Math.Min (reference.Count, other.Count) - 5;
		Assert.That (other.Take (n), Is.EqualTo (reference.Take (n)));
	}

	public static IEnumerable<string> Names () => Fillers.Skip (1).Select (f => f.Name);
}
