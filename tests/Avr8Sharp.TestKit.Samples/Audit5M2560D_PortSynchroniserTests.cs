using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q), 13.2.4 Reading the Pin Value, Figures 13-3 and 13-4, on the Mega preset with firmware. "The
/// PINxn Register bit and the preceding latch constitute a synchronizer"; "a single signal transition on the pin will
/// be delayed between ½ and 1½ system clock period depending upon the time of assertion" (Figure 13-3); "When reading
/// back a software assigned pin value, a nop instruction must be inserted ... The out instruction sets the SYNC LATCH
/// signal at the positive edge of the clock. In this case, the delay tpd through the synchronizer is 1 system clock
/// period" (Figure 13-4). A write in cycle C (the only cycle of OUT, the second of STS, ST and SBI) reads back from
/// C + 2: IN in C + 1 reads the old level, IN in C + 2 and a load right after (its read in its second cycle, C + 2) the
/// new one. A level dated on cycle T reads from T + 1. Ports H to L are reached by loads and stores only.
/// </summary>
[TestFixture]
public class Audit5M2560D_PortSynchroniserTests
{
    // PB0 an output low; X = PORTB, Y = PINB
    private const string PortBOutput = @"
        ldi r16, 0x01
        out 0x04, r16
        ldi r26, 0x25
        ldi r27, 0x00
        ldi r28, 0x23
        ldi r29, 0x00
        nop
    ";

    private static ArduinoMegaSimulation Run(string source)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(source + "\nbreak");
        mega.RunToBreak();
        return mega;
    }

    [TestCase("out 0x05, r16", Description = "13.2.4 Figure 13-4: OUT PORTB in cycle C; IN in C + 1 reads the old level, IN in C + 2 the new")]
    [TestCase("sts 0x25, r16", Description = "13.2.4 Figure 13-4 with STS, which writes in its second cycle (Figure 8-4)")]
    [TestCase("st X, r16", Description = "13.2.4 Figure 13-4 with ST, which writes in its second cycle")]
    [TestCase("sbi 0x05, 0", Description = "13.2.4 Figure 13-4 with SBI, which writes in its second cycle")]
    [TestCase("out 0x03, r16", Description = "13.2.2: \"Writing a logic one to PINxn toggles the value of PORTxn\": by OUT, behind the same synchroniser")]
    [TestCase("sts 0x23, r16", Description = "13.2.2 the PINB toggle by STS")]
    [TestCase("sbi 0x03, 0", Description = "13.2.2: \"the SBI instruction can be used to toggle one single bit in a port\"")]
    public void PortB_InstructionWrite_ReadBackByIn(string write)
    {
        var mega = Run(PortBOutput + $@"
            in r20, 0x03
            {write}
            in r17, 0x03
            in r18, 0x03
            in r19, 0x03");
        Assert.That(new[] { mega.Data[20], mega.Data[17], mega.Data[18], mega.Data[19] }.Select(v => v & 1),
            Is.EqualTo(new[] { 0, 0, 1, 1 }), "IN before the write, in C + 1, C + 2, C + 3");
    }

    [TestCase("out 0x05, r16", "lds r17, 0x23", Description = "13.2.4 Figure 13-4: LDS right after OUT reads in its second cycle, C + 2: the new level")]
    [TestCase("sts 0x25, r16", "lds r17, 0x23", Description = "13.2.4 Figure 13-4: STS then LDS, read in C + 2")]
    [TestCase("out 0x05, r16", "ld r17, Y", Description = "13.2.4 Figure 13-4: LD right after OUT, read in C + 2")]
    [TestCase("sbi 0x05, 0", "ldd r17, Y+0", Description = "13.2.4 Figure 13-4: SBI then LDD, read in C + 2")]
    public void PortB_InstructionWrite_ReadBackByLoad(string write, string read)
    {
        var mega = Run(PortBOutput + $@"
            lds r20, 0x23
            {write}
            {read}");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20] & 1, Is.Zero, "LDS before the write");
            Assert.That(mega.Data[17] & 1, Is.EqualTo(1), "the load right after the write");
        });
    }

    [TestCase("sbis 0x03, 0", 1, Description = "13.2.4 Figure 13-4: SBIS right after OUT reads PINB in C + 1, the old level: no skip")]
    [TestCase("sbic 0x03, 0", 0, Description = "13.2.4 Figure 13-4: SBIC right after OUT reads the old level: skip")]
    public void PortB_SkipRightAfterOut(string skip, int notSkipped)
    {
        var mega = Run(PortBOutput + $@"
            ldi r17, 0
            out 0x05, r16
            {skip}
            ldi r17, 1
            nop");
        Assert.That(mega.Data[17], Is.EqualTo(notSkipped));
    }

    [TestCase("out 0x04, r16", Description = "13.2.4: a DDRB write is behind the same synchroniser: a pin driven high from outside turns into an output low, IN in C + 1 still reads it high")]
    [TestCase("sts 0x24, r16", Description = "13.2.4: the DDRB write by STS")]
    public void PortB_DirectionWrite_ReadBackByIn(string write)
    {
        var mega = new ArduinoMegaSimulation();
        mega.PortB.SetPinValue(0, true);
        mega.WithAsm($@"
            ldi r16, 0x01
            nop
            {write}
            in r17, 0x03
            in r18, 0x03
            break");
        mega.RunToBreak();
        Assert.That(new[] { mega.Data[17], mega.Data[18] }.Select(v => v & 1), Is.EqualTo(new[] { 1, 0 }));
    }

    [Test(Description = "13.2.4 Figure 13-4: MCUCR's PUD written by OUT takes an input's pull-up away; IN in C + 1 still reads the pulled-up level")]
    public void PudWrite_ReadBackByIn()
    {
        var mega = Run(@"
            ldi r16, 0x01
            out 0x05, r16
            ldi r16, 0x10
            nop
            nop
            out 0x35, r16
            in r17, 0x03
            in r18, 0x03");
        Assert.That(new[] { mega.Data[17], mega.Data[18] }.Select(v => v & 1), Is.EqualTo(new[] { 1, 0 }));
    }

    [TestCase("sts 0x102, r16", Description = "13.2.4 Figure 13-4 on port H (extended I/O, 13.4.23): STS PORTH then LDS PINH, read in C + 2: the new level")]
    [TestCase("st X, r16", Description = "13.2.4 Figure 13-4 on port H with ST")]
    [TestCase("sts 0x100, r16", Description = "13.2.2 the PINH toggle by STS, read back by LDS in C + 2")]
    public void PortH_InstructionWrite_ReadBackByLds(string write)
    {
        var mega = Run($@"
            ldi r16, 0x01
            sts 0x101, r16
            ldi r26, 0x02
            ldi r27, 0x01
            nop
            lds r20, 0x100
            {write}
            lds r17, 0x100");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20] & 1, Is.Zero, "before the write");
            Assert.That(mega.Data[17] & 1, Is.EqualTo(1), "LDS right after the write");
        });
    }

    [Test(Description = "13.2.4 Figure 13-4 through an alternate function: FOC3A written by STS to TCCR3C (0x92) toggles OC3A on PE3 " +
                        "(Table 13-15) in the cycle of the write; IN PINE in C + 1 reads the old level, in C + 2 the new")]
    public void PortE3_ForcedCompareByStsThenIn()
    {
        var mega = Run(@"
            ldi r16, 0x08
            out 0x0D, r16
            ldi r16, 0x40
            sts 0x90, r16
            ldi r16, 0x80
            nop
            sts 0x92, r16
            in r17, 0x0C
            in r18, 0x0C");
        Assert.That(new[] { mega.Data[17], mega.Data[18] }.Select(v => (v >> 3) & 1), Is.EqualTo(new[] { 0, 1 }));
    }

    [Test(Description = "13.2.4 Figure 13-4 through an override: TXEN0 written by STS to UCSR0B (0xC1) takes PE1 as an output high (Table 13-17, " +
                          "DDOE = PVOE = TXEN0); IN PINE in C + 1 reads the old level, in C + 2 the new")]
    public void PortE1_TxenByStsThenIn()
    {
        var mega = Run(@"
            ldi r16, 0x08
            nop
            sts 0xC1, r16
            in r17, 0x0C
            in r18, 0x0C");
        Assert.That(new[] { mega.Data[17], mega.Data[18] }.Select(v => (v >> 1) & 1), Is.EqualTo(new[] { 0, 1 }));
    }

    [Test(Description = "13.2.4 Figure 13-4 through an override: SPE and MSTR written by OUT to SPCR make PB3 (MISO) an input whatever DDB3 " +
                          "(Table 13-8); the output low gives way to the level driven from outside, IN PINB in C + 1 still reads the low output")]
    public void PortB3_SpiMasterByOutThenIn()
    {
        var mega = new ArduinoMegaSimulation();
        mega.PortB.SetPinValue(3, true);
        mega.WithAsm(@"
            ldi r16, 0x09
            out 0x04, r16       ; DDB3, DDB0
            ldi r16, 0x50
            nop
            out 0x2C, r16
            in r17, 0x03
            in r18, 0x03
            break");
        mega.RunToBreak();
        Assert.That(new[] { mega.Data[17], mega.Data[18] }.Select(v => (v >> 3) & 1), Is.EqualTo(new[] { 0, 1 }));
    }

    // 16 INs of PINB: r<k> read in cycle start + k
    private static readonly string InTrain = string.Concat(Enumerable.Range(0, 16).Select(k => $"in r{k}, 0x03\n"));

    [Description("13.2.4 Figure 13-3: \"a single signal transition on the pin will be delayed between ½ and 1½ system clock period\": " +
                 "a level dated on cycle T (a host's SetPinValue with a cycle) is read by IN in T + 1 and after, not in T")]
    [TestCase(-1)]
    [TestCase(0)]
    [TestCase(3)]
    [TestCase(8)]
    public void PortB_DatedLevel_ReadByInTrain(int offset)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(InTrain + "break");
        var start = mega.Cpu.Cycles;
        // "delayed between ½ and 1½ system clock period": a level at the pin from the start of cycle T reads from T + 1
        mega.PortB.SetPinValue(0, true, start + (ulong)(offset + 1));
        mega.RunToBreak();
        var first = Enumerable.Range(0, 16).First(k => (mega.Data[k] & 1) == 1);
        Assert.That(first, Is.EqualTo(Math.Max(0, offset + 2)), "13.2.4 Figure 13-3: the first IN to read a level dated on start + offset + 1");
    }

    // 8 LDS of PIN<addr>: r<16 + k> read in cycle start + 2k + 1
    private static string LdsTrain(int address) => string.Concat(Enumerable.Range(0, 8).Select(k => $"lds r{16 + k}, 0x{address:X}\n"));

    [Description("13.2.4 Figure 13-3 read by LDS, whose read is in its second cycle (Figure 8-4): a level dated on T reads from T + 1, " +
                 "on port B (I/O space) and port K (extended I/O, 13.4.29 to 13.4.31)")]
    [TestCase(0x23, 2)]
    [TestCase(0x23, 3)]
    [TestCase(0x23, 4)]
    [TestCase(0x106, 2)]
    [TestCase(0x106, 3)]
    [TestCase(0x106, 4)]
    public void DatedLevel_ReadByLdsTrain(int pinAddress, int levelCycle)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(LdsTrain(pinAddress) + "break");
        var start = mega.Cpu.Cycles;
        var port = pinAddress == 0x23 ? mega.PortB : mega.PortK;
        port.SetPinValue(0, true, start + (ulong)levelCycle);
        mega.RunToBreak();
        var first = Enumerable.Range(0, 8).First(k => (mega.Data[16 + k] & 1) == 1);
        // The first k with read cycle 2k + 1 >= levelCycle + 1
        Assert.That(first, Is.EqualTo((levelCycle + 1) / 2),
            "13.2.4 Figure 13-3: a level dated on T reads from T + 1, also by a load, whose read is in its second cycle (port B and port K)");
    }

    [Test(Description = "13.2.4 Figure 13-3: a level set by the host between two instructions reaches PINB for the second of them")]
    public void PortB_HostLevelBetweenInstructions()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(InTrain + "break");
        mega.RunInstructions(3);
        mega.PortB.SetPinValue(0, true);
        mega.RunToBreak();
        Assert.That(Enumerable.Range(0, 16).First(k => (mega.Data[k] & 1) == 1), Is.EqualTo(4));
    }
}
