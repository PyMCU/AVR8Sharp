using Avr8Sharp.TestKit.Boards;
using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// PRTIM0 and PRTIM1 of the ATtiny25/45/85, ATtiny24/44/84 and ATtiny13A against their timers, by firmware. 7.3 of each
/// datasheet: "The current state of the peripheral is frozen and the I/O registers can not be read or written ... Waking
/// up a module, which is done by clearing the bit in PRR, puts the module in the same state as before shutdown"; PRR:
/// "Writing a logic one to this bit shuts down the Timer/Countern module. When the Timer/Countern is enabled, operation
/// will continue like before the shutdown". No cycle count is given, so the edges follow the rule of the landing
/// (docs/compat/index.md, "The model of time"; commit 9382201): the clock runs through the cycle of the write and stands
/// from the next, and runs again from the landing of the write that clears the bit.
/// </summary>
[TestFixture]
public class AttinyTimerPowerReductionEdgeTests
{
    private static (AvrTestSimulation Sim, int Prr, int Bit, int Tccr, int Tcnt) Timer(string timer) => timer switch
    {
        "t85 TC0" => (new ATtiny85Simulation(), 0x20, 0x04, 0x33, 0x32),
        "t85 TC1" => (new ATtiny85Simulation(), 0x20, 0x08, 0x30, 0x2F),
        "t84 TC0" => (ATtinyX4Simulation.ATtiny84(), 0x00, 0x04, 0x33, 0x32),
        "t84 TC1" => (ATtinyX4Simulation.ATtiny84(), 0x00, 0x08, 0x2E, 0x2C),
        _ => (new ATtiny13Simulation(), 0x25, 0x02, 0x33, 0x32),
    };

    // The timer at clk/1; TCNTn read before the write that sets PRTIMn (r20), after it (r21, r22), before the write
    // that clears it (r23) and after that (r24 to r26). IN reads in its only cycle, LDS in its second; OUT writes in its
    // only cycle, STS in its second, so the write lands at the same point after r20 either way but r20 is one cycle
    // earlier before an STS
    private static int[] Run(string timer, bool stop, bool start, bool sts, bool lds)
    {
        var (sim, prr, bit, tccr, tcnt) = Timer(timer);
        string R(int r) => lds ? $"lds r{r}, {tcnt + 0x20}" : $"in r{r}, {tcnt}";
        string W(string reg, bool on) => on ? (sts ? $"sts {prr + 0x20}, {reg}" : $"out {prr}, {reg}") : (sts ? "nop\nnop" : "nop");
        sim.WithAsm($@"
            ldi r16, 1
            out {tccr}, r16
            ldi r16, {bit}
            clr r1
            nop
            {R(20)}
            {W("r16", stop)}
            {R(21)}
            {R(22)}
            nop
            nop
            {R(23)}
            {W("r1", start)}
            {R(24)}
            {R(25)}
            {R(26)}
            break");
        sim.RunToBreak();
        return Enumerable.Range(20, 7).Select(i => (int)sim.Data[i]).ToArray();
    }

    public static readonly object[] Timers = ["t85 TC0", "t85 TC1", "t84 TC0", "t84 TC1", "t13A TC0"];

    [Test(Description = "PRTIMn set by a write in cycle C (OUT, or STS in its second cycle): the timer counts through C, so a read " +
                        "in C + 1 gives what it gives without the write, a read in C - 1 two counts less (three before an STS, whose " +
                        "first cycle is between), and every read after C + 1 the same value: frozen from the landing")]
    public void PrtimStopsTheCounterAtTheLanding([ValueSource(nameof(Timers))] string timer, [Values(false, true)] bool sts,
        [Values(false, true)] bool lds)
    {
        var running = Run(timer, false, false, sts, lds);
        var stopped = Run(timer, true, false, sts, lds);
        // The frozen count is a running timer's count in C + 1: an IN in C + 1 reads it, an LDS (read in C + 2) one more
        var frozen = lds ? running[1] - 1 : running[1];
        Assert.Multiple(() =>
        {
            Assert.That(stopped[0], Is.EqualTo(running[0]), "the cycle before the write: unaffected");
            Assert.That(frozen - stopped[0], Is.EqualTo(sts ? 3 : 2), "counted through the cycle of the write");
            Assert.That(stopped[1], Is.EqualTo(frozen), "the read after the write: the count of C + 1");
            Assert.That(stopped.Skip(2), Is.All.EqualTo(frozen), "frozen while PRTIMn is set");
            Assert.That(running[2], Is.Not.EqualTo(running[1]), "control: a running timer counts on");
        });
    }

    [Test(Description = "PRTIMn cleared by a write in cycle C: the timer counts again from the landing, so a read in C + 1 gives the " +
                        "frozen count and a read in C + k (k > 0) the frozen count plus k - 1: \"operation will continue like before " +
                        "the shutdown\", from the count it had")]
    public void ClearingPrtimStartsTheCounterAtTheLanding([ValueSource(nameof(Timers))] string timer, [Values(false, true)] bool sts,
        [Values(false, true)] bool lds)
    {
        var r = Run(timer, true, true, sts, lds);
        var frozen = r[3];
        // Cycles after C of the reads r24, r25, r26
        int[] k = lds ? [2, 4, 6] : [1, 2, 3];
        Assert.Multiple(() =>
        {
            Assert.That(r[1], Is.EqualTo(frozen), "frozen before the write");
            for (var i = 0; i < 3; i++) Assert.That(r[4 + i], Is.EqualTo(frozen + k[i] - 1), $"read in C + {k[i]}");
        });
    }

    [TestCase("t85 TC0")]
    [TestCase("t84 TC0")]
    [TestCase("t13A TC0")]
    [Description("11.7.1 Normal mode (t84 11.7.1, t13A 11.7.1): \"the Timer/Counter Overflow Flag (TOV0) will be set in the same timer " +
                 "clock cycle as the TCNT0 becomes zero\"; PRTIM0 set on each cycle around the overflow: the frozen state never has TCNT0 " +
                 "at zero without TOV0, and TOV0 comes once the counter wraps, frozen or released")]
    public void PrtimOnTheOverflowEdgeFreezesACoherentState(string timer)
    {
        var tov = timer.StartsWith("t84") ? 0x01 : 0x02;
        var (_, prr, bit, _, _) = Timer(timer);
        var seen = new List<(int Tcnt, bool Tov)>();
        for (var pad = 0; pad < 8; pad++)
        {
            var (sim, _, _, _, _) = Timer(timer);
            sim.WithAsm($@"
                ldi r16, 0xFA
                out 0x32, r16
                ldi r16, 1
                out 0x33, r16
                ldi r16, {bit}
                {string.Concat(Enumerable.Repeat("nop\n", pad))}
                out {prr}, r16
                in r21, 0x32
                in r22, 0x38
                nop
                nop
                in r23, 0x32
                in r24, 0x38
                clr r1
                out {prr}, r1
                in r25, 0x32
                in r26, 0x38
                nop
                in r27, 0x38
                break");
            sim.RunToBreak();
            var d = sim.Data;
            seen.Add((d[21], (d[22] & tov) != 0));
            Assert.Multiple(() =>
            {
                Assert.That(d[23], Is.EqualTo(d[21]), $"pad {pad}: frozen count");
                Assert.That((d[22] & tov) != 0, Is.EqualTo(d[21] < 0xFA), $"pad {pad}: TOV0 set exactly when the frozen count has wrapped");
                Assert.That(d[24] & tov, Is.EqualTo(d[22] & tov), $"pad {pad}: TOV0 frozen");
                // r27 is read in C + 4 after the release: three counts on, so a frozen 0xFD to 0xFF has wrapped by then
                Assert.That((d[27] & tov) != 0, Is.EqualTo(d[21] >= 0xFD || d[21] < 0xFA), $"pad {pad}: after the release");
            });
        }
        Assert.That(seen.Select(s => s.Tcnt), Does.Contain(0xFF).And.Contain(0x00), "the sweep covers the cycles on both sides of the overflow");
    }

    [Test(Description = "ATtiny85 11.9.7 / 12.3.7 TIFR and 11.9.6 / 12.3.6 TIMSK are shared by Timer/Counter0 and Timer/Counter1: with " +
                        "PRTIM0 set a one written to TOV1 still clears it and TOV0 is kept, with PRTIM1 set the other way round " +
                        "(7.3: the I/O registers of the frozen peripheral only)")]
    public void Attiny85SharedTifrClearsTheFlagOfTheRunningTimer()
    {
        byte Run(int prr, int clear)
        {
            var sim = new ATtiny85Simulation();
            sim.WithAsm($@"
                ldi r16, 1
                out 0x33, r16
                out 0x30, r16
                ldi r17, 0
            wait: dec r17
                brne wait
                clr r1
                out 0x33, r1
                out 0x30, r1
                in r21, 0x38
                ldi r16, {prr}
                out 0x20, r16
                ldi r16, {clear}
                out 0x38, r16
                nop
                nop
                nop
                nop
                nop
                nop
                in r20, 0x38
                break");
            sim.RunToBreak();
            Assert.That(sim.Data[21] & 0x06, Is.EqualTo(0x06), "both overflow flags set before");
            return sim.Data[20];
        }
        Assert.Multiple(() =>
        {
            Assert.That(Run(0x04, 0x04) & 0x06, Is.EqualTo(0x02), "PRTIM0: TOV1 cleared, TOV0 kept");
            Assert.That(Run(0x08, 0x02) & 0x06, Is.EqualTo(0x04), "PRTIM1: TOV0 cleared, TOV1 kept");
        });
    }

    [Test(Description = "ATtiny85 TIMSK, shared: with PRTIM0 set a write takes TOIE1 and not TOIE0, with PRTIM1 set TOIE0 and not TOIE1")]
    public void Attiny85SharedTimskTakesTheBitsOfTheRunningTimer()
    {
        byte Run(int prr)
        {
            var sim = new ATtiny85Simulation();
            sim.WithAsm($@"
                ldi r16, {prr}
                out 0x20, r16
                ldi r16, 0x06
                out 0x39, r16
                in r20, 0x39
                break");
            sim.RunToBreak();
            return sim.Data[20];
        }
        Assert.Multiple(() =>
        {
            Assert.That(Run(0x04), Is.EqualTo(0x04), "PRTIM0");
            Assert.That(Run(0x08), Is.EqualTo(0x02), "PRTIM1");
        });
    }

    [Test(Description = "7.3: \"Resources used by the peripheral when stopping the clock will remain occupied\": on the ATtiny85 OC0A (PB0) " +
                        "and OC1A (PB1), and on the ATtiny13A OC0A (PB0), keep driving their pins high under PRTIMn whatever TCCR0A, " +
                        "TCCR1 and PORTB are then written; once the bit is cleared a write of the COM bits releases them")]
    public void OutputComparePinsStayOccupiedWhileFrozen()
    {
        var t85 = new ATtiny85Simulation();
        var c = t85.Cpu;
        c.WriteData(0x37, 0x03);                                              // DDRB: PB0, PB1 out
        c.WriteData(0x49, 10); c.WriteData(0x4A, 0xC0); c.WriteData(0x53, 1); // OCR0A, COM0A = set, clk/1
        c.WriteData(0x4E, 10); c.WriteData(0x50, 0x31);                       // OCR1A, COM1A = set, CK
        t85.RunCycles(50);
        Assert.That((t85.PortB.GetPinState(0), t85.PortB.GetPinState(1)), Is.EqualTo((PinState.High, PinState.High)), "set by the matches");
        c.WriteData(0x40, 0x0C);
        c.WriteData(0x4A, 0); c.WriteData(0x50, 0); c.WriteData(0x38, 0);
        t85.RunCycles(50);
        var frozen85 = (t85.PortB.GetPinState(0), t85.PortB.GetPinState(1));
        c.WriteData(0x40, 0);
        c.WriteData(0x4A, 0); c.WriteData(0x50, 0);
        t85.RunCycles(10);
        var released85 = (t85.PortB.GetPinState(0), t85.PortB.GetPinState(1));

        var t13 = new ATtiny13Simulation();
        var d = t13.Cpu;
        d.WriteData(0x37, 0x01);
        d.WriteData(0x56, 10); d.WriteData(0x4F, 0xC0); d.WriteData(0x53, 1);
        t13.RunCycles(50);
        Assert.That(t13.PortB.GetPinState(0), Is.EqualTo(PinState.High), "ATtiny13A: set by the match");
        d.WriteData(0x45, 0x02);
        d.WriteData(0x4F, 0); d.WriteData(0x38, 0);
        t13.RunCycles(50);
        var frozen13 = t13.PortB.GetPinState(0);
        Assert.Multiple(() =>
        {
            Assert.That(frozen85, Is.EqualTo((PinState.High, PinState.High)), "ATtiny85: held while frozen");
            Assert.That(released85, Is.EqualTo((PinState.Low, PinState.Low)), "ATtiny85: released, the COM write gives PORTB back");
            Assert.That(frozen13, Is.EqualTo(PinState.High), "ATtiny13A: held while frozen");
        });
    }

    [TestCase("t85 TC0")]
    [TestCase("t84 TC0")]
    [TestCase("t13A TC0")]
    [Description("7.1.1 idle with PRTIM0 set: the timer is shut down (PRR), so its overflow interrupt never wakes the MCU and TCNT0 stands")]
    public void IdleWithPrtimSetIsNotWokenByTheTimer(string timer)
    {
        var (sim, prr, bit, _, _) = Timer(timer);
        var (vector, toie) = timer switch { "t85 TC0" => (5, 2), "t84 TC0" => (11, 1), _ => (3, 2) };
        sim.WithAsm($@"
            rjmp main
            .org {vector * 2}
            reti
        main:
            ldi r16, {toie}
            out 0x39, r16
            ldi r16, 1
            out 0x33, r16
            ldi r16, {bit}
            out {prr}, r16
            ldi r16, 0x20
            out 0x35, r16
            sei
            sleep
            ldi r17, 1
        loop: rjmp loop");
        sim.RunUntil(s => s.Cpu.IsSleeping, 1000);
        var a = sim.Cpu.ReadData(0x52);
        sim.RunCycles(2000);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.IsSleeping, Is.True, "still asleep");
            Assert.That(sim.Data[17], Is.Zero, "not woken");
            Assert.That(sim.Cpu.ReadData(0x52), Is.EqualTo(a), "TCNT0 stands");
        });
    }

    [TestCase("t85 TC0")]
    [TestCase("t84 TC0")]
    [TestCase("t13A TC0")]
    [Description("Choice (7.3 gives no rule for interrupt requests): an overflow flag set before PRTIM0 keeps its request; with TOIE0 set " +
                 "the interrupt is taken while the timer is frozen, and entering the vector clears TOV0")]
    public void APendingOverflowIsServedWhileFrozen(string timer)
    {
        var (sim, prr, bit, _, _) = Timer(timer);
        var (vector, toie, tov) = timer switch { "t85 TC0" => (5, 2, 2), "t84 TC0" => (11, 1, 1), _ => (3, 2, 2) };
        sim.WithAsm($@"
            rjmp main
            .org {vector * 2}
            rjmp isr
        isr:
            ldi r19, 1
            reti
        main:
            ldi r16, {toie}
            out 0x39, r16
            ldi r16, 1
            out 0x33, r16
            ldi r18, 200
        w: dec r18
            brne w
            clr r1
            out 0x33, r1
            in r20, 0x38
            ldi r16, {bit}
            out {prr}, r16
            sei
            nop
            nop
            in r22, 0x38
            break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[20] & tov, Is.EqualTo(tov), "TOV0 set before");
            Assert.That(sim.Data[19], Is.EqualTo(1), "the interrupt was taken");
            Assert.That(sim.Data[22] & tov, Is.Zero, "TOV0 cleared by the vector");
        });
    }
}
