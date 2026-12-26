using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// "The PINxn Register bit and the preceding latch constitute a synchronizer" (ATmega328P datasheet, 14.2.4): "a
/// single signal transition on the pin will be delayed between ½ and 1½ system clock period", and "when reading
/// back a software assigned pin value, a nop instruction must be inserted ... The out instruction sets the SYNC
/// LATCH signal at the positive edge of the clock. In this case, the delay tpd through the synchronizer is 1 system
/// clock period" (Figure 14-4). A level reaching the pin at the start of cycle t reads from cycle t + 1. A write
/// lands at the end of the cycle that does it: the only cycle of OUT, the second of SBI, CBI, ST and STS ("The
/// internal data SRAM access is performed in two clkCPU cycles", Figure 8-4). A read is done in the only cycle of IN,
/// SBIC and SBIS and in the second of LD and LDS. The pin change interrupt takes its edge from the synchroniser.
/// </summary>
[TestFixture]
public class GpioSynchroniser : AvrTestBase
{
	const int PINB = 0x23;
	const int DDRB = 0x24;
	const int PORTB = 0x25;
	const int PIND = 0x29;
	const int DDRD = 0x2a;

	private GpioPort portB = null!;
	private GpioPort portC = null!;
	private GpioPort portD = null!;
	private TestProgramRunner runner = null!;

	protected override void SetupPeripherals ()
	{
		portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		portC = new GpioPort (Cpu, GpioPort.PortCConfig);
		portD = new GpioPort (Cpu, GpioPort.PortDConfig);
	}

	/// <summary>Assembles <paramref name="source"/>, with the I/O names of port B defined, and runs its <paramref name="instructions"/> first instructions.</summary>
	private void Run (string source, int instructions)
	{
		var program = new AsmProgram ($@"
			_REPLACE PINB, {PINB - 0x20}
			_REPLACE DDRB, {DDRB - 0x20}
			_REPLACE PORTB, {PORTB - 0x20}
			_REPLACE PIND, {PIND - 0x20}
			_REPLACE DDRD, {DDRD - 0x20}
			{source}
			break
		").Compile ();
		Cpu.LoadProgram (program.Program);
		runner = new TestProgramRunner (Cpu);
		runner.RunInstructions (instructions);
	}

	// PB0 is an output low before the program writes
	private const string Output = @"
		ldi r16, 0x01
		out DDRB, r16
		nop
		nop
	";

	[TestCase ("out PORTB, r16", Description = "Figure 14-4 without the nop: OUT, then IN in the next cycle")]
	[TestCase ("sbi PORTB, 0", Description = "SBI writes in its second cycle")]
	[TestCase ("sts 0x25, r16", Description = "STS writes in its second cycle")]
	[TestCase ("st X, r16", Description = "ST writes in its second cycle")]
	[TestCase ("out PINB, r16", Description = "A one written to PINx toggles PORTx, behind the same synchroniser")]
	public void InRightAfterTheWriteReadsTheOldLevel (string write)
	{
		Run ($@"{Output}
			ldi r26, 0x25
			ldi r27, 0
			{write}
			in r17, PINB
			nop
			in r18, PINB", 10);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[17] & 1, Is.Zero, "IN in the cycle after the write");
			Assert.That (Cpu.Mmio.Data[18] & 1, Is.EqualTo (1), "IN one cycle later");
		});
	}

	[Test (Description = "Figure 14-4: OUT, NOP, IN reads the new level")]
	public void OutNopInReadsTheNewLevel ()
	{
		Run ($@"{Output}
			out PORTB, r16
			nop
			in r17, PINB", 7);
		Assert.That (Cpu.Mmio.Data[17] & 1, Is.EqualTo (1));
	}

	[Test (Description = "CBI writes in its second cycle: IN right after it reads the old level")]
	public void CbiThenIn ()
	{
		Run ($@"{Output}
			out PORTB, r16
			nop
			nop
			cbi PORTB, 0
			in r17, PINB
			nop
			in r18, PINB", 11);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[17] & 1, Is.EqualTo (1), "IN right after CBI");
			Assert.That (Cpu.Mmio.Data[18] & 1, Is.Zero, "IN one cycle later");
		});
	}

	[Test (Description = "A write to DDRx goes through the synchroniser too: the pin turns from a driven input into an output low")]
	public void DdrWriteThenIn ()
	{
		portB.SetPinValue (0, true);
		Run (@"
			ldi r16, 0x01
			nop
			out DDRB, r16
			in r17, PINB
			nop
			in r18, PINB", 6);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[17] & 1, Is.EqualTo (1), "IN right after OUT DDRB");
			Assert.That (Cpu.Mmio.Data[18] & 1, Is.Zero, "IN one cycle later");
		});
	}

	[Test (Description = "STS to DIDR0 disables a digital input: IN right after it still reads the pin")]
	public void DidrWrittenByStsThenIn ()
	{
		portC.SetPinValue (0, true);
		Run (@"
			ldi r16, 0x01
			sts 0x7e, r16
			in r17, 0x06
			nop
			in r18, 0x06", 5);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[17] & 1, Is.EqualTo (1), "IN right after STS DIDR0");
			Assert.That (Cpu.Mmio.Data[18] & 1, Is.Zero, "IN one cycle later");
		});
	}

	[TestCase ("lds r17, 0x23", Description = "LDS reads in its second cycle, two after the OUT")]
	[TestCase ("ld r17, Y", Description = "LD reads in its second cycle, two after the OUT")]
	public void LoadRightAfterOutReadsTheNewLevel (string read)
	{
		Run ($@"{Output}
			ldi r28, 0x23
			ldi r29, 0
			out PORTB, r16
			{read}", 8);
		Assert.That (Cpu.Mmio.Data[17] & 1, Is.EqualTo (1));
	}

	[Test (Description = "STS then LDS: written at the end of cycle 2, read in cycle 4")]
	public void StsThenLdsReadsTheNewLevel ()
	{
		Run ($@"{Output}
			sts 0x25, r16
			lds r17, 0x23", 6);
		Assert.That (Cpu.Mmio.Data[17] & 1, Is.EqualTo (1));
	}

	[TestCase ("sbis PINB, 0", 1, Description = "SBIS right after OUT sees the old level and does not skip")]
	[TestCase ("sbic PINB, 0", 0, Description = "SBIC right after OUT sees the old level and skips")]
	public void SkipRightAfterOutSeesTheOldLevel (string skip, int notSkipped)
	{
		Run ($@"{Output}
			ldi r17, 0
			out PORTB, r16
			{skip}
			ldi r17, 1
			nop", 8);
		Assert.That (Cpu.Mmio.Data[17], Is.EqualTo (notSkipped));
	}

	[TestCase ("sbis PINB, 0", 0, Description = "SBIS one cycle later sees the new level and skips")]
	[TestCase ("sbic PINB, 0", 1, Description = "SBIC one cycle later sees the new level and does not skip")]
	public void SkipAfterOutNopSeesTheNewLevel (string skip, int notSkipped)
	{
		Run ($@"{Output}
			ldi r17, 0
			out PORTB, r16
			nop
			{skip}
			ldi r17, 1
			nop", 9);
		Assert.That (Cpu.Mmio.Data[17], Is.EqualTo (notSkipped));
	}

	// 32 consecutive INs: r<k> holds PIND as read in cycle start + k
	private static readonly string Train = string.Concat (Enumerable.Range (0, 32).Select (k => $"in r{k}, PIND\n"));

	/// <summary>The first register of the train that reads bit <paramref name="pin"/> of PIND as <paramref name="level"/>.</summary>
	private int FirstRead (int pin, bool level) =>
		Enumerable.Range (0, 32).First (k => ((Cpu.Mmio.Data[k] >> pin) & 1) == (level ? 1 : 0));

	[Test (Description = "A level set by the host between two instructions reads from the second of them")]
	public void HostLevelReadsOneCycleLater ()
	{
		Run (Train, 3);
		portD.SetPinValue (2, true);
		runner.RunInstructions (29);
		Assert.Multiple (() => {
			Assert.That (portD.GetPinState (2), Is.EqualTo (PinState.Input));
			Assert.That (FirstRead (2, true), Is.EqualTo (4), "the first IN that reads it");
			Assert.That (Cpu.Mmio.Data[PIND] & 4, Is.EqualTo (4), "the pin itself");
		});
	}

	[Test (Description = "A register written by the host between two instructions is no instruction's write: like a level from outside, it hides from the read of the next cycle only")]
	public void HostRegisterWriteReadsOneCycleLater ()
	{
		Run (Output + @"
			in r17, PINB
			in r18, PINB
			in r19, PINB
			in r20, PINB
		", 4);
		Cpu.WriteData (PORTB, 0x01);
		runner.RunInstructions (4);
		Assert.That (new[] { Cpu.Mmio.Data[17], Cpu.Mmio.Data[18], Cpu.Mmio.Data[19], Cpu.Mmio.Data[20] }.Select (v => v & 1),
			Is.EqualTo (new[] { 0, 1, 1, 1 }));
	}

	[Test (Description = "A register written by the host just before an instruction that writes a register is still the host's write: it reads from the next cycle, where the instruction's own write would read one later")]
	public void HostRegisterWriteBeforeAWritingInstruction ()
	{
		Run (Output + @"
			out DDRD, r16
			in r17, PINB
			in r18, PINB
		", 4);
		Cpu.WriteData (PORTB, 0x01);
		runner.RunInstructions (3);
		Assert.That (new[] { Cpu.Mmio.Data[17], Cpu.Mmio.Data[18] }.Select (v => v & 1), Is.EqualTo (new[] { 1, 1 }));
	}

	[Test (Description = "A level dated on cycle t reads from t + 1 whichever instruction reads: IN in its only cycle, a load in its second, " +
	                     "also when the clock event that brings the level is served inside the load, before its read")]
	public void DatedLevelReadsOneCycleAfterItsCycle_ByInAndByLoads (
		[Values ("in r17, PINB", "lds r17, 0x23", "ld r17, X", "ldd r17, Y+1")] string read,
		[Values (-2, -1, 0, 1)] int offset)
	{
		// The read is made in cycle 10
		var cycleOfTheRead = read.StartsWith ("in") ? 0 : 1;
		portB.SetPinValue (0, true, atCycle: (ulong)(10 + offset));
		Run ($@"
			ldi r26, {PINB}
			ldi r27, 0
			ldi r28, {PINB - 1}
			ldi r29, 0
			{string.Concat (Enumerable.Repeat ("nop\n", 6 - cycleOfTheRead))}
			{read}", 4 + 6 - cycleOfTheRead + 1);
		Assert.That (Cpu.Mmio.Data[17] & 1, Is.EqualTo (offset < 0 ? 1 : 0));
	}

	[Test (Description = "A level dated with a cycle reaches PINx one cycle after that cycle")]
	public void DatedHostLevelReadsOneCycleAfterItsCycle ()
	{
		Run (Train, 0);
		portD.SetPinValue (3, true, atCycle: 10);
		runner.RunInstructions (32);
		Assert.That (FirstRead (3, true), Is.EqualTo (11));
	}

	[Test (Description = "A timer's OC0A toggle reads back one cycle after the compare match that drives it")]
	public void TimerOutputReadsOneCycleLater ()
	{
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
		var edges = new List<ulong> ();
		portD.AddListener ((value, old) => {
			if (((value ^ old) & 0x40) != 0) edges.Add (Cpu.EventCycle);
		});
		// OC0A is PD6: CTC with OCR0A = 7, toggle on match, clk/1
		Run ($@"
			ldi r16, 0x40
			out DDRD, r16
			ldi r16, 7
			out 0x27, r16
			ldi r16, 0x42
			out 0x24, r16
			ldi r16, 1
			out 0x25, r16
			{Train}", 40);
		var start = Cpu.Cycles - 32;
		Assert.That (edges, Is.Not.Empty);
		var first = (int)(edges.First (e => e >= start) - start);
		Assert.That (FirstRead (6, true), Is.EqualTo (first + 1), "the first IN that reads OC0A high");
	}

	[Test (Description = "The pin, the listeners and GetPinState change in the cycle of the write; only PINx waits")]
	public void ListenersSeeThePinAtOnce ()
	{
		var levels = new List<byte> ();
		var inputs = new List<bool> ();
		portB.AddListener ((value, _) => levels.Add (value));
		portB.AddPinInputListener (0, inputs.Add);
		Run ($@"{Output}
			out PORTB, r16
			in r17, PINB", 4);
		levels.Clear ();
		runner.RunInstructions (1);
		Assert.Multiple (() => {
			Assert.That (levels, Is.EqualTo (new byte[] { 1 }), "AddListener");
			Assert.That (inputs, Is.EqualTo (new[] { true }), "AddPinInputListener");
			Assert.That (portB.GetPinState (0), Is.EqualTo (PinState.High), "GetPinState");
			Assert.That (Cpu.Mmio.Data[PINB] & 1, Is.EqualTo (1), "Mmio.Data holds the level at the pin");
		});
		runner.RunInstructions (1);
		Assert.That (Cpu.Mmio.Data[17] & 1, Is.Zero, "while IN reads the synchroniser");
	}

	// Data Memory Access Times (Figure 8-4): a store writes in its second cycle, as SBI and CBI do. The write lands at
	// the end of its cycle, whichever instruction makes it: the edge at the pin is dated with the cycle after
	// (Cpu.EventCycle), and PINx shows it to IN one cycle later still.
	[Test]
	public void EdgeIsDatedByTheEndOfTheCycleOfTheWrite (
		[Values ("out PORTB, r16", "sbi PORTB, 0", "sts 0x25, r16", "st X, r16", "st X+, r16", "st -X, r16", "std Y+1, r16", "out PINB, r16")] string write,
		[Values (0, 1)] int k,
		[Values (0, 1, 2)] int gap)
	{
		// OUT writes in its only cycle, the others in their second
		var cycleOfTheWrite = write.StartsWith ("out") ? 0 : 1;
		var before = 4 + k - cycleOfTheWrite;
		var edges = new List<ulong> ();
		portB.AddPinInputListener (0, _ => edges.Add (Cpu.EventCycle));
		// Six cycles of set-up, then the write in cycle 10 + k and IN gap + 1 cycles after it
		Run ($@"
			ldi r16, 0x01
			out DDRB, r16
			ldi r26, {(write.Contains ("-X") ? PORTB + 1 : PORTB)}
			ldi r27, 0
			ldi r28, {PORTB - 1}
			ldi r29, 0
			{string.Concat (Enumerable.Repeat ("nop\n", before))}
			{write}
			{string.Concat (Enumerable.Repeat ("nop\n", gap))}
			in r17, PINB", 6 + before + 1 + gap + 1);
		Assert.Multiple (() => {
			Assert.That (edges, Is.EqualTo (new[] { (ulong)(11 + k) }), "the edge, at the end of the cycle of the write");
			Assert.That (Cpu.Mmio.Data[17] & 1, Is.EqualTo (gap == 0 ? 0 : 1), $"IN {gap + 1} cycles after the write");
		});
	}

	// "Timing of pin change interrupts" (Figure 13-1): PCIF rises two clocks after pin_sync, the value PINx reads

	[Test (Description = "A pin change set by OUT raises PCIF0 two cycles after PINx shows it")]
	public void PinChangeFlagFollowsTheSynchroniser ()
	{
		Cpu.WriteData (0x6b, 0x01); // PCMSK0: PCINT0, the output PB0 ("a way of generating a software interrupt")
		var reads = string.Concat (Enumerable.Range (17, 6).Select (k => $"in r{k}, 0x1b\n"));
		Run ($@"{Output}
			out PORTB, r16
			{reads}", 11);
		// OUT in cycle c: PINx from c + 2, PCIF0 from c + 4; r17 is read in c + 1
		var flags = Enumerable.Range (17, 6).Select (k => Cpu.Mmio.Data[k] & 1).ToArray ();
		Assert.That (flags, Is.EqualTo (new[] { 0, 0, 0, 1, 1, 1 }));
	}

	[Test (Description = "A second pin change on its way when the first sets PCIF0 sets it again on its own cycle")]
	public void SecondPinChangeSetsTheFlagAgain ()
	{
		const int PCIFR = 0x3b;
		Cpu.WriteData (0x6b, 0x01);
		portB.SetPinValue (0, true);
		PassCycles (1);
		portB.SetPinValue (0, false);
		PassCycles (2);
		Assert.That (Cpu.Mmio.Data[PCIFR], Is.EqualTo (1), "the first change");
		Cpu.WriteData (PCIFR, 1);
		Assert.That (Cpu.Mmio.Data[PCIFR], Is.Zero, "cleared");
		PassCycles (1);
		Assert.That (Cpu.Mmio.Data[PCIFR], Is.EqualTo (1), "the second change");
	}

	[Test (Description = "Two writes in a row: each reaches PINx one cycle after its own write")]
	public void BackToBackWritesArriveInTurn ()
	{
		Run ($@"{Output}
			ldi r20, 0x00
			out PORTB, r16
			out PORTB, r20
			in r17, PINB
			in r18, PINB", 9);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[17] & 1, Is.EqualTo (1), "the first write, while the second is on its way");
			Assert.That (Cpu.Mmio.Data[18] & 1, Is.EqualTo (0), "the second write");
		});
	}
}
