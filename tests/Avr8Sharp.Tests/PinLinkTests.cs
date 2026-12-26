using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// What a host needs to wire a pin of one emulated chip to a pin of another when it steps them in slices:
/// the cycle an edge happened on (<see cref="AvrCpu.EventCycle"/>) and a way to hand it to the other chip
/// on that cycle (<see cref="GpioPort.SetPinValue(byte, bool, ulong)"/>).
/// </summary>
[TestFixture]
public class PinLinkTests
{
	const byte RXD = 0;
	const byte TXD = 1;

	// UBRR0 = 8: 16 cycles a sample, 144 a bit, the setting of 115200 baud at 16 MHz. Sends eight bytes.
	const string Sender = @"
        LDI r16, 8
        STS 0xc4, r16      ; UBRR0L
        LDI r16, 0x08      ; TXEN0
        STS 0xc1, r16
        LDI r17, 0x55
        LDI r18, 8
send:   LDS r16, 0xc0
        SBRS r16, 5        ; UDRE0
        RJMP send
        STS 0xc6, r17
        SUBI r17, 0xb3     ; the next byte: 0x4d more
        DEC r18
        BRNE send
done:   RJMP done
";

	// Stores what it receives from 0x0200 on
	const string Receiver = @"
        LDI r16, 8
        STS 0xc4, r16
        LDI r16, 0x10      ; RXEN0
        STS 0xc1, r16
        LDI r26, 0x00
        LDI r27, 0x02
recv:   LDS r16, 0xc0
        SBRS r16, 7        ; RXC0
        RJMP recv
        LDS r16, 0xc6
        ST X+, r16
        RJMP recv
";

	static readonly byte[] Sent = [0x55, 0xa2, 0xef, 0x3c, 0x89, 0xd6, 0x23, 0x70];

	sealed class Chip
	{
		public readonly AvrCpu Cpu;
		public readonly GpioPort PortD;
		readonly NativeLutDecoder _decoder = new ();

		public Chip (string source)
		{
			Cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 2048);
			PortD = new GpioPort (Cpu, GpioPort.PortDConfig);
			_ = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, 16_000_000);
		}

		public void RunTo (ulong cycle) => _decoder.RunUntil (Cpu, cycle);
	}

	// Steps the two chips one after the other, as a circuit simulator does, and wires TXD of the first to
	// RXD of the second
	static byte[] Link (int slice, bool dated)
	{
		var a = new Chip (Sender);
		var b = new Chip (Receiver);
		b.PortD.SetPinValue (RXD, true);
		var edges = new List<(ulong Cycle, bool Level)> ();
		a.PortD.AddPinInputListener (TXD, level => edges.Add ((a.Cpu.EventCycle, level)));

		for (var now = 0UL; now < 16_000;) {
			now += (ulong)slice;
			a.RunTo (now);
			foreach (var (cycle, level) in edges) {
				if (dated) b.PortD.SetPinValue (RXD, level, cycle);
				else b.PortD.SetPinValue (RXD, level);
			}
			edges.Clear ();
			b.RunTo (now);
		}

		return b.Cpu.Mmio.Data.AsSpan (0x200, Sent.Length).ToArray ();
	}

	[TestCase (363, TestName = "Two chips at 115200 baud in slices of 363 cycles, two and a half bits")]
	[TestCase (1000, TestName = "Two chips at 115200 baud in slices of 1000 cycles")]
	[TestCase (16, TestName = "Two chips at 115200 baud in slices of 16 cycles")]
	public void DatedEdgesCarryASerialLineAcrossSlices (int slice)
	{
		Assert.That (Link (slice, dated: true), Is.EqualTo (Sent));
	}

	[Test (Description = "What the dated form is for: edges applied at the start of the receiver's slice garble the line")]
	public void UndatedEdgesGarbleItOnceASliceIsLongerThanABit ()
	{
		Assert.That (Link (363, dated: false), Is.Not.EqualTo (Sent));
	}

	[Test (Description = "A dated level in the past takes effect at once, and levels are applied in the order of their cycles, whatever the order of the calls")]
	public void DatedLevelsApplyInOrder ()
	{
		var cpu = new AvrCpu (new ushort[0x100], 512);
		var port = new GpioPort (cpu, GpioPort.PortDConfig);
		var seen = new List<(ulong Cycle, bool Level)> ();
		port.AddPinInputListener (2, level => seen.Add ((cpu.EventCycle, level)));
		cpu.Cycles = 1000;

		port.SetPinValue (2, true, 900);
		port.SetPinValue (2, false, 1200);
		port.SetPinValue (2, true, 1300);
		port.SetPinValue (2, false, 1100);   // given after the others and due before them, as a second chip's edges are
		port.SetPinValue (2, true, 1150);
		for (var i = 0; i < 400; i++) {
			cpu.Cycles++;
			cpu.Tick ();
		}

		Assert.That (seen, Is.EqualTo (new[] { (1000UL, true), (1100UL, false), (1150UL, true), (1200UL, false), (1300UL, true) }));
	}

	[Test (Description = "Levels dated within one instruction, and levels of two pins dated on one cycle, each reach the pin on their own cycle")]
	public void DatedLevelsWithinOneInstructionKeepTheirCycles ()
	{
		var cpu = new AvrCpu (new ushort[0x100], 512);
		var port = new GpioPort (cpu, GpioPort.PortDConfig);
		var seen = new List<(int Pin, ulong Cycle, bool Level)> ();
		port.AddPinInputListener (2, level => seen.Add ((2, cpu.EventCycle, level)));
		port.AddPinInputListener (3, level => seen.Add ((3, cpu.EventCycle, level)));
		cpu.Cycles = 1000;

		port.SetPinValue (2, true, 1001);
		port.SetPinValue (3, true, 1001);
		port.SetPinValue (2, false, 1002);
		port.SetPinValue (2, true, 1003);
		// An instruction of four cycles (a call), served when it is over
		cpu.Cycles += 4;
		cpu.Tick ();

		Assert.That (seen, Is.EqualTo (new[] { (2, 1001UL, true), (3, 1001UL, true), (2, 1002UL, false), (2, 1003UL, true) }));
	}

	[Test (Description = "A listener that dates a level of its own while a dated level is applied (a delayed wire between two pins) gets one event, not two")]
	public void ListenerThatDatesALevelItself ()
	{
		var cpu = new AvrCpu (new ushort[0x100], 512);
		var port = new GpioPort (cpu, GpioPort.PortDConfig);
		port.AddPinInputListener (2, level => port.SetPinValue (3, level, cpu.EventCycle + 50));
		port.SetPinValue (2, true, 100);
		port.SetPinValue (2, false, 300);

		var pin3 = new List<(ulong Cycle, bool Level)> ();
		port.AddPinInputListener (3, level => pin3.Add ((cpu.EventCycle, level)));
		for (var i = 0; i < 1000; i++) {
			cpu.Cycles++;
			cpu.Tick ();
		}

		// Each copy 50 cycles after its original, though the second original was queued before the first copy
		Assert.That (pin3, Is.EqualTo (new[] { (150UL, true), (350UL, false) }));
	}

	[Test (Description = "A listener that resets the chip while dated levels are queued leaves one event serving them")]
	public void ListenerThatResetsTheChip ()
	{
		var cpu = new AvrCpu (new ushort[0x100], 512);
		var port = new GpioPort (cpu, GpioPort.PortDConfig);
		var resets = 0;
		port.AddPinInputListener (2, level => {
			if (level && resets++ == 0) cpu.Reset ();
		});
		port.SetPinValue (2, true, 100);
		port.SetPinValue (3, true, 200);
		port.SetPinValue (4, true, 300);

		for (var i = 0; i < 1000; i++) {
			cpu.Cycles++;
			cpu.Tick ();
		}

		Assert.That (cpu.Mmio.Data[0x29] & 0x1c, Is.EqualTo (0x1c), "PIND2, 3 and 4 took their levels");
	}

	[Test (Description = "A pin listener counts as watching the port until it is removed")]
	public void PinListenerWatchesThePortUntilRemoved ()
	{
		var cpu = new AvrCpu (new ushort[0x100], 512);
		var port = new GpioPort (cpu, GpioPort.PortDConfig);
		Action<bool> listener = _ => { };
		Assert.That (port.HasListeners, Is.False);

		port.AddPinInputListener (1, listener);
		Assert.That (port.HasListeners, Is.True);

		port.RemovePinInputListener (1, _ => { });   // not one that was added
		Assert.That (port.HasListeners, Is.True);
		port.RemovePinInputListener (1, listener);
		Assert.That (port.HasListeners, Is.False);
	}

	[Test (Description = "A reset of the chip does not lose the levels the outside world has dated")]
	public void DatedLevelsSurviveAReset ()
	{
		var cpu = new AvrCpu (new ushort[0x100], 512);
		var port = new GpioPort (cpu, GpioPort.PortDConfig);
		port.SetPinValue (2, true, 500);

		cpu.Reset ();
		for (var i = 0; i < 600; i++) {
			cpu.Cycles++;
			cpu.Tick ();
		}

		Assert.That (cpu.Mmio.Data[0x29] & 4, Is.EqualTo (4), "PIND2 reads the level");
	}

	[Test (Description = "EventCycle is the cycle an event was due on, which the cycle counter has passed by the rest of the instruction")]
	public void EventCycleIsExactWhereCyclesIsNot ()
	{
		// Fast PWM on OC0A (PD6), clk/1, OCR0A = 99: high for 100 cycles of every 256. The main loop is a
		// string of four-cycle instructions (RCALL to a RET is seven), so events are served late.
		var cpu = new AvrCpu (new AsmProgram (@"
        SBI 0x0a, 6        ; DDRD6
        LDI r16, 99
        OUT 0x27, r16      ; OCR0A
        LDI r16, 0x83      ; COM0A1, WGM01, WGM00
        OUT 0x24, r16
        LDI r16, 0x01      ; clk/1
        OUT 0x25, r16
loop:   RCALL sub
        RJMP loop
sub:    RET
").Compile ().Program, 2048);
		var port = new GpioPort (cpu, GpioPort.PortDConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config);
		var exact = new List<ulong> ();
		var late = new List<ulong> ();
		port.AddPinInputListener (6, _ => {
			exact.Add (cpu.EventCycle);
			late.Add (cpu.Cycles);
		});

		new NativeLutDecoder ().RunUntil (cpu, 10_000);

		var high = new List<ulong> ();
		var low = new List<ulong> ();
		for (var i = 2; i + 1 < exact.Count; i++) (i % 2 == 0 ? high : low).Add (exact[i + 1] - exact[i]);
		Assert.Multiple (() => {
			Assert.That (exact, Has.Count.GreaterThan (60));
			Assert.That (high.Concat (low).Distinct ().Order (), Is.EqualTo (new ulong[] { 100, 156 }), "every period alike");
			Assert.That (late.Zip (exact, (l, e) => l - e).Max (), Is.InRange (1UL, 6UL), "the counter is past the edge");
		});
	}
}
