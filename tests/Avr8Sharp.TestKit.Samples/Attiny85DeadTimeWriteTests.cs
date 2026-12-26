namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Chapter 14 of the ATtiny25/45/85, "Dead Time Generator": a rising edge the generator holds back comes when "the
/// counter has counted to zero", whatever the CPU runs or writes meanwhile. The program and the dating of edges are those of DeadTimeFirmware
/// (Attiny85DeadTimeByFirmwareTests.cs): OUT TCCR1 = PWM1A | COM1A0 | CK/1 in S, compare match with OCR1A dated
/// M = S + 3 + OCR1A, wrap dated S + 4 + OCR1C.
/// </summary>
[TestFixture]
public class Attiny85DeadTimeWriteTests
{
    const int Ocr1c = 99, Ocr = 43;

    static int Setup(DeadTimeFirmware.Program p, int dt)
    {
        p.Write(DeadTimeFirmware.DDRB, 0x1B);
        p.Write(DeadTimeFirmware.DT1A, dt);
        p.Write(DeadTimeFirmware.OCR1C, Ocr1c);
        p.Write(DeadTimeFirmware.OCR1A, Ocr);
        return p.Write(DeadTimeFirmware.TCCR1, 0x51);
    }

    [Test, Description("14.1.2: DT1AL \"The dead time delay is set as a number of the prescaled timer/counter clocks\"; 14: " +
                       "inverted OC1A \"is delayed until the counter has counted to zero\"; 14: \"The dead time is adjusted as " +
                       "the number of prescaled dead time generator clock cycles\". DT1AL = 1 at DTPS1 = 00 on CK: inverted " +
                       "OC1A rises one CK after the compare match M, dated M + 1, and IN PINB in M + 1 still reads PB0 low, " +
                       "whatever instruction the CPU runs across M. Here an RJMP .+0 runs in M - 1 and M")]
    public void OneClockOfDeadTimeAfterTheMatchSurvivesATwoCycleInstruction()
    {
        var p = new DeadTimeFirmware.Program();
        var s = Setup(p, 0x01);
        var m = s + 3 + Ocr;
        p.PadTo(m - 1).Asm("rjmp .+0", 2).Asm($"in r20, {DeadTimeFirmware.PINB}", 1).Asm($"in r21, {DeadTimeFirmware.PINB}", 1);
        var edges = DeadTimeFirmware.Run(p, m + 20, out var sim);
        Assert.Multiple(() =>
        {
            Assert.That(DeadTimeFirmware.Window(edges, [0, 1], m - 5, m + 5), Is.EqualTo(new[]
            {
                new DeadTimeFirmware.Edge((ulong)m, 1, false), new DeadTimeFirmware.Edge((ulong)(m + 1), 0, true),
            }), "OC1A falls at M, inverted OC1A rises at M + 1");
            Assert.That(sim.Cpu.Mmio.Data[20] & 0x03, Is.EqualTo(0x00), "IN PINB in M + 1: both low");
            Assert.That(sim.Cpu.Mmio.Data[21] & 0x03, Is.EqualTo(0x01), "IN PINB in M + 2: inverted OC1A high");
        });
    }

    [Test, Description("14.1.2: DT1AH \"The dead time delay is set as a number of the prescaled timer/counter clocks\". " +
                       "DT1AH = 1 at DTPS1 = 00 on CK: OC1A rises one CK after the wrap B, dated B + 1, and IN PINB in B + 1 " +
                       "still reads PB1 low. Here an RJMP .+0 runs in B - 1 and B")]
    public void OneClockOfDeadTimeAfterTheWrapSurvivesATwoCycleInstruction()
    {
        var p = new DeadTimeFirmware.Program();
        var s = Setup(p, 0x10);
        var b = s + 4 + Ocr1c;
        p.PadTo(b - 1).Asm("rjmp .+0", 2).Asm($"in r20, {DeadTimeFirmware.PINB}", 1).Asm($"in r21, {DeadTimeFirmware.PINB}", 1);
        var edges = DeadTimeFirmware.Run(p, b + 20, out var sim);
        Assert.Multiple(() =>
        {
            Assert.That(DeadTimeFirmware.Window(edges, [0, 1], b - 5, b + 5), Is.EqualTo(new[]
            {
                new DeadTimeFirmware.Edge((ulong)b, 0, false), new DeadTimeFirmware.Edge((ulong)(b + 1), 1, true),
            }), "inverted OC1A falls at B, OC1A rises at B + 1");
            Assert.That(sim.Cpu.Mmio.Data[20] & 0x03, Is.EqualTo(0x00), "IN PINB in B + 1: both low");
            Assert.That(sim.Cpu.Mmio.Data[21] & 0x03, Is.EqualTo(0x02), "IN PINB in B + 2: OC1A high");
        });
    }

    [Test, Description("14: inverted OC1A \"is delayed until the counter has counted to zero\", the counter loaded with DT1AL " +
                       "at the edge and clocked by the dead time prescaler from the Timer/Counter1 clock (Figure 14-2); " +
                       "nothing in GTCCR reaches the generator. DT1AL = 15 at /1: inverted OC1A rises at M + 15 though GTCCR " +
                       "is written by OUT or STS in M + 3, with 0 (TSM, PWM1B, COM1B, FOC1x, PSR1, PSR0 all zero, as they " +
                       "were), with PSR0 (Timer/Counter0's prescaler reset, 11.9.2 / 15.4.1) or with PSR1, which resets \"the Timer/Counter " +
                       "prescaler\" (12.3.2), not the dead time prescaler ahead of it")]
    public void GtccrWrittenDuringTheDeadTimeLeavesIt([Values(0x00, 0x01, 0x02)] int gtccr, [Values(false, true)] bool sts)
    {
        var p = new DeadTimeFirmware.Program();
        var s = Setup(p, 0x0F);
        var m = s + 3 + Ocr;
        p.PadTo(m + 3 - (sts ? 2 : 1));
        Assert.That(p.Write(DeadTimeFirmware.GTCCR, gtccr, sts, "r17"), Is.EqualTo(m + 3));
        var edges = DeadTimeFirmware.Run(p, m + 40, out _);
        var rise = edges.First(e => e.Pin == 0 && e.High && (long)e.Cycle >= m);
        Assert.That((long)rise.Cycle - m, Is.EqualTo(15));
    }

    [Test, Description("14: inverted OC1A \"is delayed until the counter has counted to zero\"; 14.1.1: the dead time " +
                       "prescaler divides \"the Timer/Counter1 clock (PCK or CK)\", ahead of the CS13:0 prescaler. DT1AL = 15 " +
                       "at /1 on CK: inverted OC1A rises at M + 15 though TCCR1 is written by OUT or STS in M + 3, with the " +
                       "value it holds (0x51) or with CK/2 in place of CK/1 (0x52): neither changes the clock the generator " +
                       "counts nor its counter")]
    public void Tccr1WrittenDuringTheDeadTimeLeavesIt([Values(0x51, 0x52)] int tccr1, [Values(false, true)] bool sts)
    {
        var p = new DeadTimeFirmware.Program();
        var s = Setup(p, 0x0F);
        var m = s + 3 + Ocr;
        p.PadTo(m + 3 - (sts ? 2 : 1));
        Assert.That(p.Write(DeadTimeFirmware.TCCR1, tccr1, sts, "r17"), Is.EqualTo(m + 3));
        var edges = DeadTimeFirmware.Run(p, m + 40, out _);
        var rise = edges.First(e => e.Pin == 0 && e.High && (long)e.Cycle >= m);
        Assert.That((long)rise.Cycle - m, Is.EqualTo(15));
    }
}
