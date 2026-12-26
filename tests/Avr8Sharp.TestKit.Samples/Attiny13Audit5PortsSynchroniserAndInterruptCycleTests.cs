using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) chapters 9 and 10, the statements that give clock cycles, on the ATtiny13 preset and with
/// firmware: the synchroniser in front of PINB (Figures 10-3 and 10-4), the pin change flag two clocks after it
/// (Figure 9-1), INT0 pulses longer than one clock and a low level held to the end of the instruction (9.3.1). Each read
/// is placed at the cycle before, the cycle of and the cycle after the one the figure gives, by IN (a read in its only
/// cycle) and by LDS (a read in its second), and each write is made by OUT and by STS (a write in its second cycle).
/// </summary>
[TestFixture]
public class Attiny13Audit5PortsSynchroniserAndInterruptCycleTests
{
    const ushort PCMSK = 0x35, DDRB = 0x37, MCUCR = 0x55, GIMSK = 0x5B;

    // The registers r17, r18, ... a program read into, bit `bit` of each
    static int[] Bits(ATtiny13Simulation sim, int count, int bit) =>
        Enumerable.Range(17, count).Select(r => (sim.Data[r] >> bit) & 1).ToArray();

    static string Reads(string format, int count) =>
        string.Concat(Enumerable.Range(17, count).Select(r => string.Format(format, r) + "\n"));

    // ── Figure 10-4: a software assigned pin value ──────────────────────────

    [TestCase("out 0x18, r16", "in r17, 0x16\nin r18, 0x16", new[] { 0, 1 }, TestName = "OUT PORTB in c: IN in c + 1 reads the old value, in c + 2 the new")]
    [TestCase("sts 0x38, r16", "in r17, 0x16\nin r18, 0x16", new[] { 0, 1 }, TestName = "STS PORTB writing in c: IN in c + 1 old, c + 2 new")]
    [TestCase("sbi 0x18, 0", "in r17, 0x16\nin r18, 0x16", new[] { 0, 1 }, TestName = "SBI PORTB writing in c: IN in c + 1 old, c + 2 new")]
    [TestCase("out 0x18, r16", "lds r17, 0x36\nlds r18, 0x36", new[] { 1, 1 }, TestName = "OUT PORTB in c: LDS right after reads in c + 2, the new value")]
    [TestCase("sts 0x38, r16", "lds r17, 0x36", new[] { 1 }, TestName = "STS PORTB writing in c: LDS right after reads in c + 2, the new value")]
    [Description("10.2.4: \"When reading back a software assigned pin value, a nop instruction must be inserted as indicated in Figure " +
                 "10-4. The out instruction sets the \"SYNC LATCH\" signal at the positive edge of the clock. In this case, the delay " +
                 "tpd through the synchronizer is one system clock period.\" A write in cycle c lands at the end of c; PINB shows it " +
                 "from c + 2")]
    public void PinbShowsAWriteFromTheCycleAfterNext(string write, string reads, int[] expected)
    {
        var sim = new ATtiny13Simulation();
        sim.Cpu.WriteData(DDRB, 0x01);
        sim.WithAsm($"ldi r16, 1\n{write}\n{reads}\nbreak");
        sim.RunToBreak();
        Assert.That(Bits(sim, expected.Length, 0), Is.EqualTo(expected));
    }

    // ── Figure 10-3: an externally applied pin value ────────────────────────

    [TestCase("in r{0}, 0x16", 6, 2, new[] { 0, 0, 0, 1, 1, 1 }, TestName = "A level at cycle t: IN in t reads the old level, IN in t + 1 the new")]
    [TestCase("lds r{0}, 0x36", 3, 3, new[] { 0, 0, 1 }, TestName = "A level at cycle t: LDS reading in t the old level, in t + 2 the new")]
    [TestCase("lds r{0}, 0x36", 3, 2, new[] { 0, 1, 1 }, TestName = "A level at cycle t: LDS reading in t + 1 the new level")]
    [Description("10.2.4 Figure 10-3: \"The signal value is latched when the system clock goes low. It is clocked into the PINxn " +
                 "Register at the succeeding positive clock edge ... a single signal transition on the pin will be delayed between " +
                 "1/2 and 1 1/2 system clock period\" (half cycles rounded: a level at cycle t reads from t + 1). Reads start in " +
                 "cycle t0; IN reads in t0, t0 + 1, ...; LDS in t0 + 1, t0 + 3, ...")]
    public void PinbShowsAnOutsideLevelFromTheNextCycle(string read, int count, int at, int[] expected)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm($"{Reads(read, count)}break");
        var t0 = sim.Cpu.Cycles;
        sim.PortB.SetPinValue(0, false);
        sim.PortB.SetPinValue(0, true, t0 + (ulong)at);
        sim.RunToBreak();
        Assert.That(Bits(sim, count, 0), Is.EqualTo(expected));
    }

    // ── Figure 9-1: the pin change flag ─────────────────────────────────────

    [TestCase("out 0x18, r16", "in r{0}, 0x3A", 5, new[] { 0, 0, 0, 1, 1 }, TestName = "OUT PORTB in c: IN GIFR reads PCIF from c + 4")]
    [TestCase("sts 0x38, r16", "in r{0}, 0x3A", 5, new[] { 0, 0, 0, 1, 1 }, TestName = "STS PORTB writing in c: IN GIFR reads PCIF from c + 4")]
    [TestCase("out 0x18, r16", "lds r{0}, 0x5A", 2, new[] { 0, 1 }, TestName = "OUT PORTB in c: LDS GIFR reading in c + 2 and c + 4")]
    [TestCase("out 0x18, r16\nnop", "lds r{0}, 0x5A", 2, new[] { 0, 1 }, TestName = "OUT PORTB in c: LDS GIFR reading in c + 3 and c + 5")]
    [TestCase("sts 0x38, r16\nnop", "lds r{0}, 0x5A", 2, new[] { 0, 1 }, TestName = "STS PORTB writing in c: LDS GIFR reading in c + 3 and c + 5")]
    [Description("9.2.2 Figure 9-1, Timing of pin change interrupts: pin_sync rises at the clock edge PINB takes the level, " +
                 "pcint_syn one clock later, pcint_setflag one more and PCIF at the next edge: PCIF two clocks after pin_sync. " +
                 "9.2: \"the interrupts will trigger even if the INT0 or PCINT[5:0] pins are configured as outputs\"")]
    public void PinChangeFlagAfterAWrite(string write, string read, int count, int[] expected)
    {
        var sim = new ATtiny13Simulation();
        sim.Cpu.WriteData(PCMSK, 0x01);
        sim.Cpu.WriteData(DDRB, 0x01);
        sim.WithAsm($"ldi r16, 1\n{write}\n{Reads(read, count)}break");
        sim.RunToBreak();
        Assert.That(Bits(sim, count, 5), Is.EqualTo(expected));
    }

    [TestCase("in r{0}, 0x3A", 7, 1, new[] { 0, 0, 0, 0, 1, 1, 1 }, TestName = "A level at cycle t: IN GIFR reads PCIF from t + 3")]
    [TestCase("lds r{0}, 0x5A", 3, 0, new[] { 0, 1, 1 }, TestName = "A level at cycle t: LDS GIFR reading in t + 1 and t + 3")]
    [TestCase("lds r{0}, 0x5A", 3, 1, new[] { 0, 0, 1 }, TestName = "A level at cycle t: LDS GIFR reading in t + 2 and t + 4")]
    [Description("9.2.2 Figure 9-1: PCIF two clocks after pin_sync, which follows the pin as PINB does (Figure 10-3): a level " +
                 "at cycle t is in pin_sync from t + 1 and sets PCIF from t + 3. 9.2: \"Pin change interrupts PCI will trigger if " +
                 "any enabled PCINT[5:0] pin toggles\"")]
    public void PinChangeFlagAfterAnOutsideLevel(string read, int count, int at, int[] expected)
    {
        var sim = new ATtiny13Simulation();
        sim.Cpu.WriteData(PCMSK, 0x01);
        sim.WithAsm($"{Reads(read, count)}break");
        var t0 = sim.Cpu.Cycles;
        sim.PortB.SetPinValue(0, false);
        sim.PortB.SetPinValue(0, true, t0 + (ulong)at);
        sim.RunToBreak();
        Assert.That(Bits(sim, count, 5), Is.EqualTo(expected));
    }

    // ── 9.3.1: INT0 ─────────────────────────────────────────────────────────

    [TestCase(0x03, 0x00, "ldi r16, 2", "ldi r16, 0", TestName = "Rising edge: a high pulse of two clocks on INT0 sets INTF0")]
    [TestCase(0x02, 0x02, "ldi r16, 0", "ldi r16, 2", TestName = "Falling edge: a low pulse of two clocks on INT0 sets INTF0")]
    [TestCase(0x01, 0x00, "ldi r16, 2", "ldi r16, 0", TestName = "Any change: a pulse of two clocks on INT0 sets INTF0")]
    [Description("9.3.1: \"The value on the INT0 pin is sampled before detecting edges. If edge or toggle interrupt is selected, pulses " +
                 "that last longer than one clock period will generate an interrupt.\" 9.3.2: \"Activity on the pin will cause an " +
                 "interrupt request even if INT0 is configured as an output.\" The firmware drives PB1 for two clocks (OUT, NOP, OUT) " +
                 "and clears INTF0 first, so only the pulse can set it")]
    public void Int0PulseOfTwoClocksSetsIntf0(int isc, int idle, string first, string second)
    {
        var sim = new ATtiny13Simulation();
        sim.Cpu.WriteData(MCUCR, (byte)isc);
        sim.Cpu.WriteData(DDRB, 0x02);
        sim.WithAsm($"""
                ldi r16, {idle}
                out 0x18, r16
                nop
                nop
                ldi r16, 0x40
                out 0x3A, r16       ; clear INTF0, whatever the idle level set
                in r17, 0x3A
                {first}
                {second.Replace("ldi r16", "ldi r18")}
                out 0x18, r16       ; c: the pulse starts at the end of c
                nop
                out 0x18, r18       ; c + 2: two clocks
                nop
                nop
                nop
                in r19, 0x3A
                break
            """);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[17] & 0x40, Is.Zero, "INTF0 clear before the pulse");
            Assert.That(sim.Data[19] & 0x40, Is.EqualTo(0x40), "INTF0 set by the pulse");
        });
    }

    [Test(Description = "9.3.1: \"The value on the INT0 pin is sampled before detecting edges\" names no delay, and Table 10-2 has " +
                        "the alternate function \"use its own synchronizer\" without a count; Figure 9-1 is drawn for the pin change " +
                        "interrupt only. The reading the emulator takes (a choice, docs/peripherals/index.md, GPIO row): INTF0 is set " +
                        "where the edge reaches the pin, so OUT in c is read in GIFR from c + 1, one cycle before PINB shows it")]
    public void Int0EdgeFlagHasNoSynchroniserDelay()
    {
        var sim = new ATtiny13Simulation();
        sim.Cpu.WriteData(MCUCR, 0x03);
        sim.Cpu.WriteData(DDRB, 0x02);
        sim.WithAsm("ldi r16, 2\nout 0x18, r16\nin r17, 0x3A\nbreak");
        sim.RunToBreak();
        // PINB1 reads the old level in c + 1 (PinbShowsAWriteFromTheCycleAfterNext)
        Assert.That(sim.Data[17] & 0x40, Is.EqualTo(0x40), "INTF0 read in c + 1");
    }

    [Test(Description = "9.3.3 INTF0: \"If the I-bit in SREG and the INT0 bit in GIMSK are set (one), the MCU will jump to the " +
                        "corresponding Interrupt Vector. The flag is cleared when the interrupt routine is executed\"; PCIF: the same " +
                        "words. Both flags set while masked, then both enabled: each vector clears its own flag only")]
    public void EachVectorClearsItsOwnFlag()
    {
        var sim = new ATtiny13Simulation();
        sim.Cpu.WriteData(MCUCR, 0x03);          // INT0 on the rising edge
        sim.Cpu.WriteData(DDRB, 0x03);
        sim.Cpu.WriteData(PCMSK, 0x01);
        sim.WithAsm("""
                rjmp main
                rjmp int0
                rjmp pcint
            main:
                ldi r16, 0x03
                out 0x18, r16       ; PB1 rises (INTF0), PB0 changes (PCIF)
                nop
                nop
                nop
                nop
                in r17, 0x3A
                ldi r16, 0x60
                out 0x3B, r16       ; INT0 and PCIE
                sei
                nop
                nop
                in r18, 0x3A
                break
            int0:
                in r19, 0x3A
                reti
            pcint:
                in r20, 0x3A
                reti
            """);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[17], Is.EqualTo(0x60), "both flags set while masked");
            Assert.That(sim.Data[19], Is.EqualTo(0x20), "in the INT0 routine: INTF0 cleared, PCIF still set");
            Assert.That(sim.Data[20], Is.Zero, "in the PCINT0 routine: PCIF cleared");
            Assert.That(sim.Data[18], Is.Zero, "both cleared after the routines");
        });
    }

    [TestCase(2, 0, TestName = "A low level from the second to the third cycle of an LPM, gone before it completes: no interrupt")]
    [TestCase(10, 1, TestName = "A low level from the second cycle of an LPM held past its completion: the interrupt is served")]
    [Description("9.3.1: \"If low level interrupt is selected, the low level must be held until the completion of the currently " +
                 "executing instruction to generate an interrupt.\" INT0 enabled, ISC01:00 = 00, I set; the level is dated inside " +
                 "the three cycles of an LPM")]
    public void Int0LowLevelMustLastToTheEndOfTheInstruction(int highAt, int served)
    {
        var sim = new ATtiny13Simulation();
        sim.Cpu.WriteData(GIMSK, 0x40);
        sim.WithAsm("""
                rjmp main
                rjmp int0
            main:
                sei
                nop
                lpm r18, Z          ; t0, t0 + 1, t0 + 2
                nop
                nop
                break
            int0:
                inc r20
                ldi r16, 0
                out 0x3B, r16       ; mask INT0 again: served once
                reti
            """);
        sim.PortB.SetPinValue(1, true);
        sim.RunInstructions(3);
        var t0 = sim.Cpu.Cycles;
        sim.PortB.SetPinValue(1, false, t0 + 1);
        sim.PortB.SetPinValue(1, true, t0 + (ulong)highAt);
        sim.RunToBreak();
        Assert.That(sim.Data[20], Is.EqualTo(served));
    }
}
