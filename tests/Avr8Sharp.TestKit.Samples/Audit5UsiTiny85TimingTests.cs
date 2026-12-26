using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 datasheet (2586Q), chapter 15 "USI", the statements that give a cycle, checked with firmware on the
/// <see cref="ATtiny85Simulation"/> preset: the write by OUT and by STS (which writes in its second cycle), the read by
/// IN and by LDS (which reads in its second cycle). I/O addresses: USICR 0x0D, USISR 0x0E, USIDR 0x0F, PINB 0x16,
/// DDRB 0x17, PORTB 0x18, PRR 0x20, OCR0A 0x29, TCCR0A 0x2A, TCCR0B 0x33, TIFR 0x38 (data address = I/O + 0x20).
/// </summary>
[TestFixture]
public class Audit5UsiTiny85TimingTests
{
    const int USISR = 0x2E, USIDR = 0x2F;
    const byte DI = 0, USCK = 2;

    // The program as one instruction a line; the index of the write instruction is returned
    static ATtiny85Simulation Load(IEnumerable<string> lines)
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(string.Join("\n", lines) + "\nhalt: rjmp halt\n");
        return tiny;
    }

    static string Write(string instruction, int io, string reg) =>
        instruction == "OUT" ? $"out 0x{io:X2}, {reg}" : $"sts 0x{io + 0x20:X2}, {reg}";

    static string Read(string instruction, int io, string reg) =>
        instruction == "IN" ? $"in {reg}, 0x{io:X2}" : $"lds {reg}, 0x{io + 0x20:X2}";

    // The cycle the write instruction makes its access in, once the instructions before it have run
    static ulong WriteCycle(ATtiny85Simulation tiny, int before, string instruction)
    {
        tiny.RunInstructions(before);
        return tiny.Cpu.Cycles + (instruction == "OUT" ? 0UL : 1UL);
    }

    [TestCase("USICLK", "OUT", "IN", 0, false, Description = "OUT USICR in cycle C, IN PINB in C + 1: DO not yet read back")]
    [TestCase("USICLK", "OUT", "IN", 1, true, Description = "OUT USICR in cycle C, IN PINB in C + 2: DO read back")]
    [TestCase("USICLK", "OUT", "LDS", 0, true, Description = "OUT USICR in cycle C, LDS PINB reading in C + 2")]
    [TestCase("USICLK", "STS", "IN", 0, false, Description = "STS USICR writing in cycle C, IN PINB in C + 1")]
    [TestCase("USICLK", "STS", "IN", 1, true, Description = "STS USICR writing in cycle C, IN PINB in C + 2")]
    [TestCase("USICLK", "STS", "LDS", 0, true, Description = "STS USICR writing in cycle C, LDS PINB reading in C + 2")]
    [TestCase("USITC", "OUT", "IN", 0, false, Description = "USITC by OUT in cycle C, IN PINB in C + 1: USCK not yet read back")]
    [TestCase("USITC", "OUT", "IN", 1, true, Description = "USITC by OUT in cycle C, IN PINB in C + 2")]
    [TestCase("USITC", "STS", "IN", 0, false)]
    [TestCase("USITC", "STS", "IN", 1, true)]
    [TestCase("USITC", "OUT", "LDS", 0, true)]
    [TestCase("USITC", "STS", "LDS", 0, true)]
    [Description("15.5.4 USICLK: \"The output will change immediately when the clock strobe is executed, i.e., during the same instruction cycle\"; USITC: \"Writing a one to this bit location toggles the USCK/SCL value\" (Table 10-5 PB2 PTOE = USITC). The pin changes at the end of the write's cycle C, as an OUT PORTB would, and PINB shows it from C + 2 (Figure 10-4)")]
    public void StrobeChangesThePinInTheCycleOfItsWrite(string strobe, string write, string read, int nops, bool seen)
    {
        var pin = strobe == "USICLK" ? 1 : USCK;
        var lines = new List<string>
        {
            $"ldi r16, 0x{1 << pin:X2}",
            "out 0x17, r16",           // DDRB: the pin an output
            "ldi r16, 0x10",
            "out 0x0D, r16",           // USICR: three-wire, USICS = 00
            "ldi r16, 0x40",
            "out 0x0F, r16",           // USIDR: DO low, the strobe brings bit 6 up to DO
            $"ldi r17, {(strobe == "USICLK" ? "0x12" : "0x11")}",
            "nop",
        };
        var before = lines.Count;
        lines.Add(Write(write, 0x0D, "r17"));
        lines.AddRange(Enumerable.Repeat("nop", nops));
        lines.Add(Read(read, 0x16, "r20"));
        var tiny = Load(lines);
        tiny.RunInstructions(before);
        Assert.That(tiny.Data[0x36] & (1 << pin), Is.Zero, "the pin low before the strobe");
        tiny.RunInstructions(nops + 2);
        Assert.That(tiny.Data[20] & (1 << pin), Is.EqualTo(seen ? 1 << pin : 0));
    }

    [TestCase("OUT", "IN", Description = "OUT USICR in C, IN in C + 1")]
    [TestCase("STS", "IN", Description = "STS USICR writing in C, IN in C + 1")]
    [TestCase("OUT", "LDS", Description = "OUT USICR in C, LDS reading in C + 2")]
    [TestCase("STS", "LDS", Description = "STS USICR writing in C, LDS reading in C + 2")]
    [Description("15.5.4 USICLK: \"Writing a one to this bit location strobes the USI Data Register to shift one step and the counter to increment by one ... during the same instruction cycle\": the next read sees USIDR shifted and USICNT at 1")]
    public void StrobeShiftsAndCountsForTheNextRead(string write, string read)
    {
        var lines = new List<string>
        {
            "ldi r16, 0x40",
            "out 0x0F, r16",
            "ldi r17, 0x02",           // USICLK, USICS = 00
            "nop",
            Write(write, 0x0D, "r17"),
            Read(read, 0x0F, "r20"),
            Read(read, 0x0E, "r21"),
        };
        var tiny = Load(lines);
        tiny.RunInstructions(lines.Count);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[20], Is.EqualTo(0x80), "USIDR shifted, DI low");
            Assert.That(tiny.Data[21] & 0x0F, Is.EqualTo(1), "USICNT");
        });
    }

    [TestCase("OUT", -2, 1), TestCase("OUT", -1, 1), TestCase("OUT", 0, 0)]
    [TestCase("STS", -2, 1), TestCase("STS", -1, 1), TestCase("STS", 0, 0)]
    [Description("15.5.4 USICLK: \"The value shifted into the USI Data Register is sampled the previous instruction cycle\": DI rising at the start of cycle C + r, for the strobe written in cycle C, is shifted in when it was there in cycle C - 1")]
    public void StrobeSamplesDiInThePreviousCycle(string write, int r, int bit)
    {
        var lines = new List<string> { "ldi r17, 0x02", "nop", "nop", "nop", "nop" };
        var before = lines.Count;
        lines.Add(Write(write, 0x0D, "r17"));
        lines.Add("in r20, 0x0F");
        var tiny = Load(lines);
        tiny.PortB.SetPinValue(DI, false);
        tiny.RunInstructions(1);
        var writeCycle = tiny.Cpu.Cycles + (ulong)(before - 1) + (write == "OUT" ? 0UL : 1UL);
        tiny.PortB.SetPinValue(DI, true, (ulong)((long)writeCycle + r));
        tiny.RunInstructions(lines.Count - 1);
        Assert.That(tiny.Data[20], Is.EqualTo(bit));
    }

    static List<string> TimerProgram(int usicr, int nops, string write, out int before)
    {
        var lines = new List<string>
        {
            $"ldi r16, 0x{usicr:X2}",
            "out 0x0D, r16",
            "ldi r16, 39",
            "out 0x29, r16",           // OCR0A
            "ldi r16, 2",
            "out 0x2A, r16",           // TCCR0A: CTC
            "ldi r17, 0xA5",
            "ldi r16, 1",
            "out 0x33, r16",           // TCCR0B: clkI/O / 1
        };
        lines.AddRange(Enumerable.Repeat("nop", nops));
        before = lines.Count;
        lines.Add(write);
        lines.AddRange(Enumerable.Repeat("nop", 3));
        lines.Add("in r20, 0x0F");
        // one-cycle instructions to the end: a compare match due after a two-cycle one is dated a cycle early (see Audit5UsiTiny85FindingTests)
        lines.AddRange(Enumerable.Repeat("nop", 100));
        return lines;
    }

    static (ulong match, ulong baseCycle) Calibrate(string write)
    {
        var lines = TimerProgram(0x04, 0, write, out var before);
        var tiny = Load(lines);
        var matches = new List<ulong>();
        tiny.Timer0.OnTimerEvent += e => { if (e == TimerEvent.CompareA) matches.Add(tiny.Cpu.EventCycle); };
        var baseCycle = WriteCycle(tiny, before, write.StartsWith("out") ? "OUT" : "STS");
        tiny.RunCycles(100);
        Assert.That(matches, Is.Not.Empty, "Timer/Counter0 matched");
        return (matches[0], baseCycle);
    }

    [TestCase("TIMER0", "OUT", -1, 0xA5, Description = "the compare match in the cycle of OUT USIDR, before its access: the write replaces the shifted value")]
    [TestCase("TIMER0", "OUT", 0, 0xA5, Description = "the compare match on the landing of OUT USIDR: no shift")]
    [TestCase("TIMER0", "OUT", 1, 0x4A, Description = "the compare match one cycle after the landing shifts the value written")]
    [TestCase("TIMER0", "STS", -1, 0xA5, Description = "the compare match in the second cycle of STS USIDR, before its access")]
    [TestCase("TIMER0", "STS", 0, 0xA5, Description = "the compare match on the landing of STS USIDR: no shift")]
    [TestCase("TIMER0", "STS", 1, 0x4A)]
    [TestCase("USCK", "OUT", -1, 0xA5, Description = "an external positive edge in the cycle of OUT USIDR")]
    [TestCase("USCK", "OUT", 0, 0xA5, Description = "an external positive edge on the landing of OUT USIDR: no shift")]
    [TestCase("USCK", "OUT", 1, 0x4A)]
    [TestCase("USCK", "STS", -1, 0xA5)]
    [TestCase("USCK", "STS", 0, 0xA5, Description = "an external positive edge on the landing of STS USIDR: no shift")]
    [TestCase("USCK", "STS", 1, 0x4A)]
    [Description("15.5.1 USIDR: \"If a serial clock occurs at the same cycle the register is written, the register will contain the value written and no shift is performed\". The clock is due on C + 1 + d for a write in cycle C; DI is low, so a shift of 0xA5 gives 0x4A")]
    public void SerialClockOnTheCycleOfAUsidrWrite(string source, string write, int d, int usidr)
    {
        var instruction = Write(write, 0x0F, "r17");
        ulong writeCycle;
        ATtiny85Simulation tiny;
        if (source == "TIMER0")
        {
            var (match, baseCycle) = Calibrate(instruction);
            var nops = (int)((long)match - 1 - d - (long)baseCycle);
            Assert.That(nops, Is.GreaterThanOrEqualTo(0));
            var lines = TimerProgram(0x04, nops, instruction, out var before);
            tiny = Load(lines);
            var matches = new List<ulong>();
            tiny.Timer0.OnTimerEvent += e => { if (e == TimerEvent.CompareA) matches.Add(tiny.Cpu.EventCycle); };
            writeCycle = WriteCycle(tiny, before, write);
            tiny.RunInstructions(5);
            Assert.That(matches, Is.EqualTo(new[] { (ulong)((long)writeCycle + 1 + d) }), "one compare match, where planned");
        }
        else
        {
            var lines = TimerProgram(0x08, 0, instruction, out var before);   // USICS1: external, positive edge
            tiny = Load(lines);
            tiny.PortB.SetPinValue(DI, false);
            tiny.PortB.SetPinValue(USCK, false);
            writeCycle = WriteCycle(tiny, before, write);
            tiny.PortB.SetPinValue(USCK, true, (ulong)((long)writeCycle + 1 + d));
            tiny.RunInstructions(5);
        }

        Assert.That(tiny.Data[20], Is.EqualTo(usidr));
    }

    [TestCase("IN", -1, false), TestCase("IN", 0, true), TestCase("IN", 1, true)]
    [TestCase("LDS", -1, false), TestCase("LDS", 0, true), TestCase("LDS", 1, true)]
    [Description("Table 15-2, USICS = 01: \"Timer/Counter0 Compare Match\" clocks USIDR and the counter: the counter steps in the cycle the compare match sets OCF0A, read in cycle M + r for the match due on M")]
    public void CompareMatchClocksTheCounterWithItsFlag(string read, int r, bool after)
    {
        var (match, baseCycle) = Calibrate("out 0x0F, r17");
        var observed = new List<int>();
        foreach (var (io, mask) in new[] { (0x0E, 0x0F), (0x38, 0x10) })   // USISR's counter, TIFR's OCF0A
        {
            var readInstruction = Read(read, io, "r21");
            // the read takes the place of the write in the program; LDS reads in its second cycle
            var nops = (int)((long)match + r - (long)baseCycle - (read == "IN" ? 0 : 1));
            var lines = TimerProgram(0x04, nops, readInstruction, out var before);
            var tiny = Load(lines);
            tiny.RunInstructions(before + 1);
            observed.Add(tiny.Data[21] & mask);
        }

        Assert.Multiple(() =>
        {
            Assert.That(observed[0], Is.EqualTo(after ? 1 : 0), "USICNT");
            Assert.That(observed[1], Is.EqualTo(after ? 0x10 : 0), "OCF0A");
        });
    }

    [Test(Description = "15.3.2 SPITransfer_Fast, \"SPI master with maximum speed (fSCK = fCK/2)\": sixteen one-cycle OUTs toggle USCK in every cycle, a period of two CPU cycles, and each OUT with USICLK moves the next bit to DO in its own cycle, with the falling edge of USCK (SPI mode 0)")]
    public void FastMasterClocksAtHalfTheCpuClock()
    {
        var lines = new List<string>
        {
            "ldi r18, 0x06",
            "out 0x17, r18",           // DDRB: DO and USCK
            "ldi r16, 0xA5",
            "out 0x0F, r16",
            "ldi r16, 0x11",           // USIWM0 | USITC
            "ldi r17, 0x13",           // USIWM0 | USITC | USICLK
        };
        var before = lines.Count;
        for (var i = 0; i < 8; i++) lines.AddRange(new[] { "out 0x0D, r16", "out 0x0D, r17" });
        var tiny = Load(lines);
        tiny.PortB.SetPinValue(DI, false);
        tiny.RunInstructions(before);
        var start = tiny.Cpu.Cycles;
        var usck = new List<bool>();
        var dout = new List<bool>();
        for (var i = 0; i < 16; i++)
        {
            tiny.RunInstructions(1);
            usck.Add(tiny.PortB.GetPinState(USCK) == PinState.High);
            dout.Add(tiny.PortB.GetPinState(1) == PinState.High);
        }

        Assert.Multiple(() =>
        {
            Assert.That(tiny.Cpu.Cycles - start, Is.EqualTo(16UL), "one cycle each");
            Assert.That(usck, Is.EqualTo(Enumerable.Range(0, 16).Select(i => i % 2 == 0)), "USCK high after each OUT r16, low after each OUT r17");
            Assert.That(dout, Is.EqualTo(Enumerable.Range(0, 16).Select(i => ((0xA5 << ((i + 1) / 2)) & 0x80) != 0)), "DO moves on the falling edges only");
        });
    }

    [TestCase("OUT", "IN", 0, false), TestCase("OUT", "IN", 1, true), TestCase("OUT", "LDS", 0, true)]
    [TestCase("STS", "IN", 0, false), TestCase("STS", "IN", 1, true), TestCase("STS", "LDS", 0, true)]
    [Description("15.5.3 USISIF: \"Clearing this bit will release the start detection hold of USCL in two-wire mode\": SCL released at the end of the write's cycle C, read back in PINB from C + 2")]
    public void ClearingUsisifReleasesScl(string write, string read, int nops, bool high)
    {
        var lines = new List<string>
        {
            "ldi r16, 0xFF",
            "out 0x0F, r16",           // USIDR: SDA released
            "ldi r16, 0x05",
            "out 0x18, r16",           // PORTB0, PORTB2
            "out 0x17, r16",           // DDRB0, DDRB2
            "ldi r16, 0x20",
            "out 0x0D, r16",           // USIWM = 10
            "ldi r16, 0xF0",
            "out 0x0E, r16",           // clear the flags
        };
        var setup = lines.Count;
        lines.AddRange(new[]
        {
            "ldi r16, 0x01",
            "out 0x18, r16",           // SCL low
            "ldi r16, 0x05",
            "out 0x18, r16",           // SCL released by the port, held by the detector
            "ldi r17, 0x80",
            "nop",
        });
        var before = lines.Count;
        lines.Add(Write(write, 0x0E, "r17"));
        lines.AddRange(Enumerable.Repeat("nop", nops));
        lines.Add(Read(read, 0x16, "r20"));
        var tiny = Load(lines);
        tiny.PortB.SetPinValue(DI, true);
        tiny.RunInstructions(setup);
        tiny.PortB.SetPinValue(DI, false);   // start condition: SDA falls while SCL is high
        tiny.RunInstructions(before - setup);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USISR] & 0x80, Is.EqualTo(0x80), "USISIF");
            Assert.That(tiny.PortB.GetPinState(USCK), Is.EqualTo(PinState.Low), "SCL held");
        });
        tiny.RunInstructions(nops + 2);
        Assert.That(tiny.Data[20] & (1 << USCK), Is.EqualTo(high ? 1 << USCK : 0));
    }

    [TestCase("OUT", true, -1, false, Description = "PRUSI written by OUT in cycle C, a USCK edge in C before the access: counted")]
    [TestCase("OUT", true, 0, true, Description = "PRUSI written by OUT in cycle C, a USCK edge on C + 1: the USI is stopped")]
    [TestCase("STS", true, -1, false)]
    [TestCase("STS", true, 0, true)]
    [TestCase("OUT", false, -1, true, Description = "PRUSI cleared by OUT in cycle C, a USCK edge in C: still stopped")]
    [TestCase("OUT", false, 0, false, Description = "PRUSI cleared by OUT in cycle C, a USCK edge on C + 1: counted")]
    [TestCase("STS", false, -1, true)]
    [TestCase("STS", false, 0, false)]
    [Description("7.5.2 PRR, PRUSI: \"Writing a logic one to this bit shuts down the USI by stopping the clock to the module\": from the landing of the write (the rule of docs/compat/index.md, \"The model of time\"), an external clock edge neither shifts nor counts")]
    public void PrusiStopsTheUsiFromTheLandingOfItsWrite(string write, bool set, int d, bool stopped)
    {
        var lines = new List<string>
        {
            "ldi r16, 0x18",
            "out 0x0D, r16",           // three-wire, external clock, positive edge
            "ldi r16, 0xF0",
            "out 0x0E, r16",
            set ? "ldi r16, 0x00" : "ldi r16, 0x02",
            "out 0x20, r16",           // PRR before
            set ? "ldi r17, 0x02" : "ldi r17, 0x00",
            "nop",
        };
        var before = lines.Count;
        lines.Add(Write(write, 0x20, "r17"));
        lines.AddRange(Enumerable.Repeat("nop", 3));
        var tiny = Load(lines);
        tiny.PortB.SetPinValue(DI, true);
        tiny.PortB.SetPinValue(USCK, false);
        var writeCycle = WriteCycle(tiny, before, write);
        tiny.PortB.SetPinValue(USCK, true, (ulong)((long)writeCycle + 1 + d));
        tiny.RunInstructions(4);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[USISR] & 0x0F, Is.EqualTo(stopped ? 0 : 1), "USICNT");
            Assert.That(tiny.Data[USIDR], Is.EqualTo(stopped ? 0 : 1), "USIDR");
        });
    }
}
