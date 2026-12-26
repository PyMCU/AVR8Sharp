using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q) chapter 37, Errata: the only erratum of any revision that bears on the timers is 37.12 (rev. A) item
/// 5, "IN/OUT instructions may be executed twice when Stack is in external RAM", through the timers' flag registers. The
/// emulator models a later revision (37.8, rev. E: "No known errata"; 37.7, rev. F: an ADC erratum only), where the
/// instruction runs once.
/// </summary>
[TestFixture]
public class Mega2560ErrataRevAInOutTwiceNotModelledTests
{
	[TestCase (false, TestName = "InOfTifr1BeforeAnInterruptWithTheStackInExternalRamRunsOnce")]
	[TestCase (true, TestName = "OutToPinbBeforeAnInterruptWithTheStackInExternalRamRunsOnce")]
	[Description ("37.12 item 5 (rev. A only): \"If either an IN or an OUT instruction is executed directly before an interrupt " +
	              "occurs and the stack pointer is located in external ram, the instruction will be executed twice ... If writing " +
	              "to the PIN registers, the port will toggle twice. If reading registers with interrupt flags, the flags will appear " +
	              "to be cleared\". With SRE set, SP = 0x8000 in external RAM and TOV1 pending with TOIE1, the instruction after SEI " +
	              "runs directly before the TIMER1 OVF interrupt: IN of TIFR1 reads TOV1 set, and OUT to PINB toggles PORTB0 once, " +
	              "as revisions E and F do")]
	public void InOrOutBeforeAnInterruptRunsOnce (bool outToPin)
	{
		var mega = new ArduinoMegaSimulation ();
		mega.WithAsm (@"
        .org 0
        jmp main
        .org 0x50
        jmp isr
main:   ldi r16, 0x80
        sts 0x74, r16
        out 0x3E, r16
        ldi r16, 0
        out 0x3D, r16
        ldi r16, 1
        out 0x04, r16
        sts 0x6F, r16
        ldi r17, 0xFF
        sts 0x85, r17
        sts 0x84, r17
        sts 0x81, r16
        nop
        nop
        nop
        nop
        nop
        nop
        sei
" + (outToPin ? "        out 0x03, r16\n" : "        in r20, 0x16\n") + @"
        nop
        break
isr:    inc r21
        reti
");
		mega.RunToBreak ();
		Assert.Multiple (() => {
			Assert.That (mega.Data[0x5E] << 8 | mega.Data[0x5D], Is.EqualTo (0x8000), "the stack in external RAM, balanced");
			Assert.That (mega.Data[21], Is.EqualTo (1), "the interrupt ran once");
			if (outToPin) Assert.That (mega.Data[0x25] & 1, Is.EqualTo (1), "PORTB0 toggled once");
			else Assert.That (mega.Data[20] & 1, Is.EqualTo (1), "TOV1 read set");
		});
	}
}
