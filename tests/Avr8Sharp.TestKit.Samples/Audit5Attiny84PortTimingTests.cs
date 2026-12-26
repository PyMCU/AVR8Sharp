using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapter 10, fifth audit: the synchroniser of Figures 10-3 and 10-4 at the cycle before, of and
/// after the change, for writes by OUT, STS and SBI and reads by IN, LDS and SBIC, under the model of time where a store and
/// SBI write in their second cycle and a load reads in its second.
/// </summary>
[TestFixture]
public class Audit5Attiny84PortTimingTests
{
    // A write that moves PA0 from low to high, with the setup that makes it do so: (setup, write, instruction cycles to the write)
    static readonly Dictionary<string, (string Setup, string Write, int WriteInSecondCycle)> Writers = new()
    {
        ["OUT PORTA"] = ("ldi r16, 0x01\n out 0x1A, r16\n ldi r16, 0x01", "out 0x1B, r16", 0),
        ["STS PORTA"] = ("ldi r16, 0x01\n out 0x1A, r16\n ldi r16, 0x01", "sts 0x3B, r16", 1),
        ["SBI PORTA"] = ("ldi r16, 0x01\n out 0x1A, r16\n nop", "sbi 0x1B, 0", 1),
        ["OUT PINA (toggle)"] = ("ldi r16, 0x01\n out 0x1A, r16\n ldi r16, 0x01", "out 0x19, r16", 0),
        ["STS PINA (toggle)"] = ("ldi r16, 0x01\n out 0x1A, r16\n ldi r16, 0x01", "sts 0x39, r16", 1),
        ["SBI PINA (toggle)"] = ("ldi r16, 0x01\n out 0x1A, r16\n nop", "sbi 0x19, 0", 1),
        // PORTA0 = 1 with PUD set, so PA0 floats low: DDA0 set drives it high
        ["OUT DDRA"] = ("ldi r16, 0x40\n out 0x35, r16\n ldi r16, 0x01\n out 0x1B, r16", "out 0x1A, r16", 0),
        ["STS DDRA"] = ("ldi r16, 0x40\n out 0x35, r16\n ldi r16, 0x01\n out 0x1B, r16", "sts 0x3A, r16", 1),
        // PA0 an input pulled up with PUD set: clearing PUD turns the pull-up on
        ["OUT MCUCR (PUD off)"] = ("ldi r16, 0x40\n out 0x35, r16\n ldi r16, 0x01\n out 0x1B, r16\n ldi r16, 0x00", "out 0x35, r16", 0),
        ["STS MCUCR (PUD off)"] = ("ldi r16, 0x40\n out 0x35, r16\n ldi r16, 0x01\n out 0x1B, r16\n ldi r16, 0x00", "sts 0x55, r16", 1),
        // PA0 driven high from outside with ADC0D set: clearing ADC0D turns the digital input on
        ["OUT DIDR0 (input on)"] = ("ldi r16, 0x01\n out 0x01, r16\n ldi r16, 0x00", "out 0x01, r16", 0),
        ["STS DIDR0 (input on)"] = ("ldi r16, 0x01\n out 0x01, r16\n ldi r16, 0x00", "sts 0x21, r16", 1),
    };

    static IEnumerable<string> WriterNames => Writers.Keys;

    static ATtinyX4Simulation Build(string writer, string readers, out int setupInstructions)
    {
        var (setup, write, _) = Writers[writer];
        var sim = ATtinyX4Simulation.ATtiny84();
        if (writer.Contains("DIDR0")) sim.PortA.SetPinValue(0, true);
        sim.WithAsm(setup + "\n" + write + "\n" + readers + "\n break");
        setupInstructions = setup.Split('\n').Length;
        return sim;
    }

    [TestCaseSource(nameof(WriterNames))]
    [Description("10.1.4 Figure 10-4: \"When reading back a software assigned pin value, a nop instruction must be inserted ... The out instruction " +
                 "sets the SYNC LATCH signal at the positive edge of the clock. In this case, the delay tpd through the synchronizer is one system " +
                 "clock period\"; Table 23 / 8.3.1 Figure 8-4: STS and SBI write in their second cycle. For a write that lands at the end of cycle C, " +
                 "IN reads PINA0 old in C + 1 (the cycle before the change), new in C + 2 (the cycle of it) and C + 3 (after); SBIC sees the old level in C + 1 and the new in C + 2")]
    public void InAndSbicReadTheChangeFromTheSecondCycleAfterTheWrite(string writer)
    {
        var sim = Build(writer, @"
            in r20, 0x19        ; C + 1
            in r21, 0x19        ; C + 2
            in r22, 0x19        ; C + 3", out _);
        sim.RunToBreak();
        // SBIC skips the LDI while it reads PINA0 clear: right after the write (C + 1), and after a NOP (C + 2)
        int Sbic(string gap)
        {
            var (setup, write, _) = Writers[writer];
            var sbic = ATtinyX4Simulation.ATtiny84();
            if (writer.Contains("DIDR0")) sbic.PortA.SetPinValue(0, true);
            sbic.WithAsm(setup + "\n ldi r23, 0\n" + write + "\n" + gap + "\n sbic 0x19, 0\n ldi r23, 1\n break");
            sbic.RunToBreak();
            return sbic.Data[23];
        }
        var sbicFirst = Sbic("");
        var sbicSecond = Sbic("nop");
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20] & 1, Is.Zero, "IN in C + 1");
            Assert.That(sim.Data[21] & 1, Is.EqualTo(1), "IN in C + 2");
            Assert.That(sim.Data[22] & 1, Is.EqualTo(1), "IN in C + 3");
            Assert.That(sbicFirst, Is.Zero, "SBIC in C + 1 reads PINA0 clear and skips");
            Assert.That(sbicSecond, Is.EqualTo(1), "SBIC in C + 2 reads PINA0 set and does not skip");
        });
    }

    [TestCaseSource(nameof(WriterNames))]
    [Description("10.1.4 Figure 10-4 with LDS, which reads in its second cycle (8.3.1 Figure 8-4: \"The internal data SRAM access is performed in " +
                 "two clkCPU cycles\"): an LDS right after the write reads in C + 2, the cycle the synchroniser shows the new level, and one after a " +
                 "NOP in C + 3; both read it")]
    public void LdsReadsTheChangeInItsSecondCycle(string writer)
    {
        var at = Build(writer, @"
            lds r20, 0x39       ; read in C + 2", out _);
        at.RunToBreak();
        var after = Build(writer, @"
            nop
            lds r20, 0x39       ; read in C + 3", out _);
        after.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(at.Data[20] & 1, Is.EqualTo(1), "LDS reading in C + 2");
            Assert.That(after.Data[20] & 1, Is.EqualTo(1), "LDS reading in C + 3");
        });
    }

    [TestCaseSource(nameof(WriterNames))]
    [Description("10.1.4: \"The out instruction sets the SYNC LATCH signal at the positive edge of the clock\", the edge that ends the cycle of the " +
                 "write: OUT writes in its only cycle and STS and SBI in their second (Figure 8-4), and the pin changes at the end of that cycle, which " +
                 "a listener reads as Cpu.EventCycle = C + 1")]
    public void ThePinMovesAtTheEndOfTheWritesCycle(string writer)
    {
        var sim = Build(writer, "nop", out var setupInstructions);
        sim.RunInstructions(setupInstructions);
        var start = sim.Cpu.Cycles;
        ulong hookCycle = 0, eventCycle = 0;
        var seen = 0;
        sim.PortA.AddPinInputListener(0, high =>
        {
            if (!high) return;
            seen++;
            hookCycle = sim.Cpu.Cycles;
            eventCycle = sim.Cpu.EventCycle;
        });
        sim.RunInstructions(1);
        var writeCycle = start + (ulong)Writers[writer].WriteInSecondCycle;
        Assert.Multiple(() =>
        {
            Assert.That(seen, Is.EqualTo(1), "one rising edge");
            Assert.That(hookCycle, Is.EqualTo(writeCycle), "the access in the instruction's write cycle");
            Assert.That(eventCycle, Is.EqualTo(writeCycle + 1), "the edge dated by the end of that cycle");
        });
    }

    [Test(Description = "10.1.4: \"a single signal transition on the pin will be delayed between ½ and 1½ system clock period depending upon the time of " +
                        "assertion\" (Figure 10-3): a level dated cycle T (the start of T) is latched in T and clocked into PINx at the start of T + 1, " +
                        "so IN reads it old in T - 1 and T and new in T + 1 and T + 2")]
    public void DatedExternalLevelReadByIn()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(string.Concat(Enumerable.Range(20, 6).Select(k => $"in r{k}, 0x19\n")) + "break");
        var c0 = sim.Cpu.Cycles;            // r20 is read in c0, r21 in c0 + 1, ...
        sim.PortA.SetPinValue(3, true, c0 + 2);
        sim.RunToBreak();
        Assert.That(Enumerable.Range(20, 6).Select(k => (sim.Data[k] >> 3) & 1), Is.EqualTo(new[] { 0, 0, 0, 1, 1, 1 }),
            "IN in c0 .. c0 + 5, the level at T = c0 + 2");
    }

    [TestCase(3, 0, Description = "LDS reading in T itself (its second cycle is the cycle of the level): old")]
    [TestCase(2, 1, Description = "LDS reading in T + 1: new")]
    [Description("10.1.4 Figure 10-3 with LDS: a level dated T is served before the access of a load in T (docs/compat/index.md, The model of time) " +
                 "but reaches PINx only at the start of T + 1, so an LDS whose read falls in T reads the old level and one whose read falls in T + 1 the new")]
    public void DatedExternalLevelReadByLds(int levelOffset, int expected)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("lds r20, 0x39\n lds r21, 0x39\n lds r22, 0x39\n break");
        var c0 = sim.Cpu.Cycles;            // r21 is read in c0 + 3
        sim.PortA.SetPinValue(3, true, c0 + (ulong)levelOffset);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That((sim.Data[20] >> 3) & 1, Is.Zero, "read in c0 + 1");
            Assert.That((sim.Data[21] >> 3) & 1, Is.EqualTo(expected), "read in c0 + 3");
            Assert.That((sim.Data[22] >> 3) & 1, Is.EqualTo(1), "read in c0 + 5");
        });
    }

    [Test(Description = "10.1.2: \"Note that the SBI instruction can be used to toggle one single bit in a port\": SBI PINA,1 on a port whose PINA reads " +
                        "0xFF (all outputs high, long settled) toggles PORTA1 only, in its second cycle C: PINA reads the old level in C + 1 and the new from C + 2 on, and PORTA shows the toggle")]
    public void SbiOnPinaTogglesOneBitWhateverPinaReads()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            ldi r16, 0xFF
            out 0x1A, r16
            out 0x1B, r16
            nop
            nop
            sbi 0x19, 1
            in r21, 0x19        ; C + 1
            in r20, 0x1B        ; C + 2
            in r22, 0x19        ; C + 3
            break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20], Is.EqualTo(0xFD), "PORTA after the SBI");
            Assert.That(sim.Data[21], Is.EqualTo(0xFF), "PINA in C + 1: still the old level");
            Assert.That(sim.Data[22], Is.EqualTo(0xFD), "PINA in C + 3");
        });
    }
}
