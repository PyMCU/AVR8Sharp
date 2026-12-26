using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 datasheet (8006K), chapter 14 "USI", on the <see cref="ATtinyX4Simulation"/> preset (DI/SDA PA6, DO PA5,
/// USCK/SCL PA4): the statements that give a cycle, tested with firmware at the cycle before, the cycle of and the cycle
/// after, the write made by OUT and by STS (and SBI where it reaches the register), the read by IN and by LDS. A write in
/// cycle C lands at the start of C + 1; a level dated T is on the pin from the start of T and reads in PINx from T + 1
/// (docs/compat/index.md, "The model of time").
/// </summary>
[TestFixture]
public class Audit5UsiTiny84CycleTests
{
    const int USICR = 0x0D, USISR = 0x0E, USIDR = 0x0F, PINA = 0x19, PORTA = 0x1B;
    const int DDRA = 0x3A, OCR0A = 0x56, TCCR0A = 0x50, TCCR0B = 0x53, TIFR0 = 0x58;
    const byte DI = 6, DO = 5, USCK = 4;
    const int C = 12;

    // The write in cycle C: OUT in its only cycle, STS and SBI in their second (Figure 8-4 of the megas; the AVR core's
    // two-cycle data access). Then the reads: IN in cycles C + 1, C + 2, C + 3, or LDS reading in C + 2 and C + 4.
    static Dictionary<int, int> Run(ATtinyX4Simulation tiny, string writer, string reader, int io, int value, int readIo, int c = C)
    {
        var write = writer switch
        {
            "out" => $"out 0x{io:X2}, r16",
            "sts" => $"sts 0x{io + 0x20:X2}, r16",
            _ => $"sbi 0x{io:X2}, {value}",
        };
        var nops = c - 1 - (writer == "out" ? 0 : 1);
        Assert.That(nops, Is.GreaterThanOrEqualTo(0));
        var reads = reader == "in"
            ? $"in r20, 0x{readIo:X2}\nin r21, 0x{readIo:X2}\nin r22, 0x{readIo:X2}\n"
            : $"lds r20, 0x{readIo + 0x20:X2}\nlds r21, 0x{readIo + 0x20:X2}\n";
        tiny.WithAsm($"ldi r16, 0x{value:X2}\n" + string.Concat(Enumerable.Repeat("nop\n", nops)) + write + "\n" + reads +
                     "loop: rjmp loop\n");
        tiny.RunCycles(c + 10);
        return reader == "in"
            ? new() { [c + 1] = tiny.Data[20], [c + 2] = tiny.Data[21], [c + 3] = tiny.Data[22] }
            : new() { [c + 2] = tiny.Data[20], [c + 4] = tiny.Data[21] };
    }

    static IEnumerable<TestCaseData> WritersReaders(params int[] offsets)
    {
        foreach (var writer in new[] { "out", "sts" })
            foreach (var reader in new[] { "in", "lds" })
                foreach (var offset in offsets)
                    yield return new TestCaseData(writer, reader, offset);
    }

    static IEnumerable<TestCaseData> EdgeOffsets() => WritersReaders(-1, 0, 1, 2, 3);

    [TestCaseSource(nameof(EdgeOffsets))]
    [Description("ATtiny84 14.5.1 USIDR: \"If a serial clock occurs at the same cycle the register is written, the register will contain " +
                 "the value written and no shift is performed\": USICS1 = 1 (external, positive edge), USIDR = 0xA5 written in cycle C, " +
                 "a USCK rise dated C - 1 to C + 3. An edge up to the landing (C + 1) leaves 0xA5; one dated C + 2 or later shifts it to " +
                 "0x4A, read from its own cycle on")]
    public void UsidrWriteAgainstAnExternalEdge(string writer, string reader, int offset)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.PortA.SetPinValue(DI, false);
        tiny.PortA.SetPinValue(USCK, false);
        tiny.Cpu.WriteData(USICR + 0x20, 0x08);
        tiny.PortA.SetPinValue(USCK, true, (ulong)(C + offset));
        var reads = Run(tiny, writer, reader, USIDR, 0xA5, USIDR);
        foreach (var (cycle, value) in reads)
            Assert.That(value, Is.EqualTo(offset >= 2 && C + offset <= cycle ? 0x4A : 0xA5), $"read in cycle {cycle}");
    }

    // The cycle of the first Timer/Counter0 compare match A with OCR0A = 20, CTC and clk/1 set by the host at cycle 0, as
    // the USI sees it: the first IN of a chain that reads USICNT = 1
    static int CompareMatchCycle(int readIo, int mask)
    {
        var tiny = CompareMatchChip();
        tiny.WithAsm(string.Concat(Enumerable.Repeat($"in r0, 0x{readIo:X2}\n", 44)) + "loop: rjmp loop\n");
        // The IN of cycle k has read when cycle k is over
        for (var cycle = 0; cycle < 44; cycle++)
        {
            tiny.RunCycles(1);
            if ((tiny.Data[0] & mask) != 0) return cycle;
        }

        Assert.Fail("no compare match within 44 cycles");
        return -1;
    }

    static ATtinyX4Simulation CompareMatchChip()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.PortA.SetPinValue(DI, false);
        tiny.Cpu.WriteData(USICR + 0x20, 0x04);   // USICS0: Timer/Counter0 Compare Match
        tiny.Cpu.WriteData(OCR0A, 20);
        tiny.Cpu.WriteData(TCCR0A, 0x02);         // CTC
        tiny.Cpu.WriteData(TCCR0B, 0x01);         // clk/1
        return tiny;
    }

    static IEnumerable<TestCaseData> MatchOffsets() => WritersReaders(-1, 0, 1, 2, 3);

    [TestCaseSource(nameof(MatchOffsets))]
    [Description("ATtiny84 14.5.1 USIDR, the same sentence for the clock from \"a Timer/Counter0 Compare Match\" (Table 14-2 row 0 1 X): " +
                 "USIDR = 0xA5 written in cycle C with the compare match dated C - 1 to C + 3. Up to the landing the value written stays; " +
                 "a match dated C + 2 or later shifts it")]
    public void UsidrWriteAgainstACompareMatch(string writer, string reader, int offset)
    {
        var match = CompareMatchCycle(USISR, 0x0F);
        var c = match - offset;
        var tiny = CompareMatchChip();
        var reads = Run(tiny, writer, reader, USIDR, 0xA5, USIDR, c);
        foreach (var (cycle, value) in reads)
            Assert.That(value, Is.EqualTo(offset >= 2 && match <= cycle ? 0x4A : 0xA5), $"match in {match}, write in {c}, read in cycle {cycle}");
    }

    [Test(Description = "ATtiny84 14.2 / Table 14-2 row 0 1 X: the USI is clocked by the compare match itself: USICNT and OCF0A read set " +
                        "from the same cycle")]
    public void CompareMatchClocksTheUsiOnTheCycleOfOcf0a()
    {
        Assert.That(CompareMatchCycle(USISR, 0x0F), Is.EqualTo(CompareMatchCycle(TIFR0 - 0x20, 0x02)));
    }

    static IEnumerable<TestCaseData> StrobeOffsets()
    {
        foreach (var writer in new[] { "out", "sts", "sbi" })
            foreach (var offset in new[] { -2, -1, 0, 1 })
                yield return new TestCaseData(writer, offset);
    }

    [TestCaseSource(nameof(StrobeOffsets))]
    [Description("ATtiny84 14.5.4 USICLK: \"The value shifted into the USI Data Register is sampled the previous instruction cycle\": " +
                 "USICS1:0 = 00, USICLK written in cycle C by OUT, STS or SBI, DI rising at a date C - 2 to C + 1. A level in place in " +
                 "cycle C - 1 (dated up to C - 1) is shifted in; one that arrives at the start of C or later is not. USIDR reads the " +
                 "shifted value, and USICNT 1, from C + 1 (IN)")]
    public void UsiclkSamplesThePreviousCycle(string writer, int offset)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.PortA.SetPinValue(DI, false);
        tiny.PortA.SetPinValue(DI, true, (ulong)(C + offset));
        var reads = Run(tiny, writer, "in", USICR, writer == "sbi" ? 1 : 0x02, USIDR);
        var bit = offset <= -1 ? 1 : 0;
        Assert.Multiple(() =>
        {
            foreach (var (cycle, value) in reads)
                Assert.That(value, Is.EqualTo(bit), $"USIDR read in cycle {cycle}");
            Assert.That(tiny.Data[USISR + 0x20] & 0x0F, Is.EqualTo(1));
        });
    }

    static IEnumerable<TestCaseData> StrobeWritersReaders()
    {
        foreach (var writer in new[] { "out", "sts", "sbi" })
            foreach (var reader in new[] { "in", "lds" })
                yield return new TestCaseData(writer, reader);
    }

    [TestCaseSource(nameof(StrobeWritersReaders))]
    [Description("ATtiny84 14.5.4 USICLK: \"The output will change immediately when the clock strobe is executed, i.e., during the same " +
                 "instruction cycle\"; 14.5.1 the latch is \"constantly open when an internal clock source is used\": three-wire mode, " +
                 "DDA5 set, USIDR = 0x40, a strobe in cycle C makes bit 7 a one and DO high at the landing, so PINA5 reads 0 in C + 1 " +
                 "and 1 from C + 2, as after an OUT to PORTA (Figure 10-4: one system clock period through the synchroniser)")]
    public void UsiclkMovesDoAtTheLanding(string writer, string reader)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.Cpu.WriteData(DDRA, 1 << DO);
        tiny.Cpu.WriteData(USIDR + 0x20, 0x40);
        tiny.Cpu.WriteData(USICR + 0x20, 0x10);   // USIWM0
        var reads = Run(tiny, writer, reader, USICR, writer == "sbi" ? 1 : 0x12, PINA);
        foreach (var (cycle, value) in reads)
            Assert.That(value & (1 << DO), Is.EqualTo(cycle >= C + 2 ? 1 << DO : 0), $"PINA read in cycle {cycle}");
        Assert.That(tiny.Data[USIDR + 0x20], Is.EqualTo(0x80));
    }

    [TestCaseSource(nameof(StrobeWritersReaders))]
    [Description("ATtiny84 14.5.1: \"The output will be changed immediately when a new MSB is written as long as the latch is open\": " +
                 "three-wire mode, USICS1:0 = 00, DDA5 set, USIDR = 0x80 written in cycle C (SBI USIDR,7 for the bit write): DO high at " +
                 "the landing, PINA5 reads 0 in C + 1 and 1 from C + 2")]
    public void UsidrWriteMovesDoAtTheLanding(string writer, string reader)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.Cpu.WriteData(DDRA, 1 << DO);
        tiny.Cpu.WriteData(USICR + 0x20, 0x10);
        var reads = Run(tiny, writer, reader, USIDR, writer == "sbi" ? 7 : 0x80, PINA);
        foreach (var (cycle, value) in reads)
            Assert.That(value & (1 << DO), Is.EqualTo(cycle >= C + 2 ? 1 << DO : 0), $"PINA read in cycle {cycle}");
    }

    static IEnumerable<TestCaseData> UsitcCases()
    {
        foreach (var writer in new[] { "out", "sts", "sbi" })
            foreach (var reader in new[] { "in", "lds" })
                foreach (var usiclk in new[] { true, false })
                    yield return new TestCaseData(writer, reader, usiclk);
    }

    [TestCaseSource(nameof(UsitcCases))]
    [Description("ATtiny84 14.5.4 USITC: \"Writing a one to this bit location toggles the USCK/SCL value\", and with USICS1 and USICLK " +
                 "set \"writing to the USITC strobe bit will directly clock the 4-bit counter\" (Table 14-2 row 1 0 1); with USICLK " +
                 "clear the toggled pin is the external clock, both edges counted (row 1 0 0). USITC written in cycle C (SBI USICR,0 " +
                 "with USICS1 and USICLK already written): PORTA4 and USICNT read the change from C + 1, PINA4 from C + 2")]
    public void UsitcTogglesAndCountsAtTheLanding(string writer, string reader, bool usiclk)
    {
        foreach (var (readIo, mask, from) in new[] { (PORTA, 1 << USCK, C + 1), (USISR, 0x0F, C + 1), (PINA, 1 << USCK, C + 2) })
        {
            var tiny = ATtinyX4Simulation.ATtiny84();
            tiny.Cpu.WriteData(DDRA, 1 << USCK);
            var select = 0x08 | (usiclk ? 0x02 : 0);
            tiny.Cpu.WriteData(USICR + 0x20, (byte)select);
            var reads = Run(tiny, writer, reader, USICR, writer == "sbi" ? 0 : select | 0x01, readIo);
            var one = readIo == USISR ? 1 : mask;
            foreach (var (cycle, value) in reads)
                Assert.That(value & mask, Is.EqualTo(cycle >= from ? one : 0), $"register 0x{readIo:X2} read in cycle {cycle}");
        }
    }

    [Test(Description = "ATtiny84 14.3.2 SPITransfer_Fast, \"SPI master with maximum speed (fSCK = fCK/2)\", as printed, with DDA4 and " +
                        "DDA5 set: USCK toggles in every cycle, and each USICLK strobe shifts in DI as it was in the cycle before it " +
                        "(14.5.4), so the byte a slave puts on DI at the rising USCK edges comes back in r16")]
    public void SpiTransferFastAtHalfTheCpuClock()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        const byte sent = 0x3C, received = 0xA6;
        tiny.WithAsm(@"
            ldi r16, 0x30
            out 0x1A, r16          ; DDRA: DO and USCK
            ldi r16, 0x3C
            out 0x0F, r16          ; USIDR
            ldi r16, 0x11          ; USIWM0 | USITC
            ldi r17, 0x13          ; USIWM0 | USITC | USICLK
            out 0x0D, r16          ; MSB, cycle 6
            out 0x0D, r17
            out 0x0D, r16
            out 0x0D, r17
            out 0x0D, r16
            out 0x0D, r17
            out 0x0D, r16
            out 0x0D, r17
            out 0x0D, r16
            out 0x0D, r17
            out 0x0D, r16
            out 0x0D, r17
            out 0x0D, r16
            out 0x0D, r17
            out 0x0D, r16          ; LSB
            out 0x0D, r17
            in r16, 0x0F
        loop:
            rjmp loop
        ");
        const int first = 6;
        // Bit k (MSB first) is on DI from the cycle of the k-th rising USCK write, the one before its strobe
        tiny.PortA.SetPinValue(DI, false);
        for (var k = 0; k < 8; k++)
            tiny.PortA.SetPinValue(DI, ((received >> (7 - k)) & 1) != 0, (ulong)(first + 2 * k));
        var usck = new List<int>();
        var dout = new List<int>();
        tiny.RunCycles(first + 1);
        for (var i = 0; i < 16; i++)
        {
            usck.Add(tiny.PortA.GetPinState(USCK) == AVR8Sharp.Core.Peripherals.PinState.High ? 1 : 0);
            dout.Add(tiny.PortA.GetPinState(DO) == AVR8Sharp.Core.Peripherals.PinState.High ? 1 : 0);
            tiny.RunCycles(1);
        }

        tiny.RunCycles(10);
        Assert.Multiple(() =>
        {
            Assert.That(usck, Is.EqualTo(Enumerable.Range(0, 16).Select(i => i % 2 == 0 ? 1 : 0)), "USCK from the start of each cycle");
            Assert.That(dout, Is.EqualTo(Enumerable.Range(0, 16).Select(i => (((sent << ((i + 1) / 2)) | (received >> (8 - (i + 1) / 2))) >> 7) & 1)), "DO moves at each strobe");
            Assert.That(tiny.Data[16], Is.EqualTo(received));
            Assert.That(tiny.Data[USISR + 0x20] & 0x0F, Is.EqualTo(8), "the eight USICLK strobes counted");
        });
    }
}
