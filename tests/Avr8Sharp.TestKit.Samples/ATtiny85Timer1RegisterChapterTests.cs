using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Timer/Counter1 of the ATtiny85 on the preset, statement by statement: ATtiny25/45/85 datasheet (2586Q) chapters 12
/// "8-bit Timer/Counter1", 13 "8-bit Timer/Counter1 in ATtiny15 Mode" and 14 "Dead Time Generator", the lines the
/// earlier audits judged right by reading the code.
/// </summary>
[TestFixture]
public class ATtiny85Timer1RegisterChapterTests
{
    const ushort TCCR1 = 0x50, GTCCR = 0x4C, TCNT1 = 0x4F, OCR1A = 0x4E, OCR1B = 0x4B, OCR1C = 0x4D;
    const ushort TIFR = 0x58, TIMSK = 0x59, PLLCSR = 0x47, DTPS1 = 0x43, DT1A = 0x45, DT1B = 0x44;
    const ushort DDRB = 0x37, PORTB = 0x38, PRR = 0x40, CLKPR = 0x46, TCCR0B = 0x53, TCNT0 = 0x52;
    const int CTC1 = 0x80, PWM1A = 0x40, COM1A1 = 0x20, COM1A0 = 0x10;
    const int PWM1B = 0x40, COM1B1 = 0x20, COM1B0 = 0x10, FOC1B = 0x08, FOC1A = 0x04, PSR1 = 0x02, PSR0 = 0x01;
    const int OCF1A = 0x40, OCF1B = 0x20, TOV1 = 0x04;
    const int LSM = 0x80, PCKE = 0x04, PLLE = 0x02, PLOCK = 0x01;

    static ATtiny85Simulation New() => new();

    // The ATtiny15 compatibility mode: CKSEL = 0011 at the chip's 1.6 MHz
    static ATtiny85Simulation Tiny15()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithFrequency(1_600_000);
        tiny.SelfProgramming.LowFuse = 0xe3;
        return tiny;
    }

    static byte R(ATtiny85Simulation t, ushort a) => t.Cpu.ReadData(a);
    static void W(ATtiny85Simulation t, ushort a, int v) => t.Cpu.WriteData(a, (byte)v);
    static bool High(ATtiny85Simulation t, int pin) => t.PortB.GetPinState((byte)pin) == PinState.High;

    // Cycles from now until TCNT1 next reads another value
    static int CyclesToNextCount(ATtiny85Simulation t, ushort tcnt, int limit = 5000)
    {
        var start = R(t, tcnt);
        for (var i = 1; i <= limit; i++)
        {
            t.RunCycles(1);
            if (R(t, tcnt) != start) return i;
        }
        return -1;
    }

    // ── Register addresses, vectors and pins through firmware ─────────────────

    [Test(Description = "12.3.1 to 12.3.9 and 14.1.1 to 14.1.3: TCCR1 at 0x30, GTCCR 0x2C, TCNT1 0x2F, OCR1A 0x2E, " +
                        "OCR1B 0x2B, OCR1C 0x2D, TIMSK 0x39, TIFR 0x38, PLLCSR 0x27, DTPS1 0x23, DT1A 0x25, DT1B 0x24; " +
                        "12.3.7: OCIE1A \"interrupt at vector $003\", OCIE1B \"vector $009\", TOIE1 \"(at vector $004)\"; " +
                        "12.3.8: each flag \"is cleared by hardware when executing the corresponding interrupt handling " +
                        "vector\"; 12.2.2: \"This also applies to the Timer Output Compare flags and interrupts\" in PWM mode; " +
                        "Figure 12-3: OC1A PB1, inverted OC1A PB0, OC1B PB4, inverted OC1B PB3")]
    public void FirmwareReachesEveryRegisterAtItsIoAddress()
    {
        var t = New();
        t.WithAsm(@"
            rjmp main
            rjmp bad
            rjmp bad
            rjmp compa
            rjmp ovf
            rjmp bad
            rjmp bad
            rjmp bad
            rjmp bad
            rjmp compb
            rjmp bad
            rjmp bad
            rjmp bad
            rjmp bad
            rjmp bad
        main:
            ldi r16, 0x02
            out 0x27, r16      ; PLLCSR: PLLE
            ldi r16, 0x1F
            out 0x17, r16      ; DDRB
            ldi r16, 1
            out 0x23, r16      ; DTPS1: /2
            ldi r16, 0x21
            out 0x25, r16      ; DT1A: H = 2, L = 1
            ldi r16, 0x12
            out 0x24, r16      ; DT1B: H = 1, L = 2
            ldi r16, 99
            out 0x2D, r16      ; OCR1C
            ldi r16, 30
            out 0x2E, r16      ; OCR1A
            ldi r16, 60
            out 0x2B, r16      ; OCR1B
            ldi r16, 0x50
            out 0x2C, r16      ; GTCCR: PWM1B, COM1B0
            ldi r16, 0x64
            out 0x39, r16      ; TIMSK: OCIE1A, OCIE1B, TOIE1
            ldi r16, 0x51
            out 0x30, r16      ; TCCR1: PWM1A, COM1A0, CK
            sei
        loop:
            in r27, 0x2F       ; TCNT1
            in r28, 0x27       ; PLLCSR
            rjmp loop
        bad:
            ldi r25, 0xEE
            rjmp bad
        compa:
            in r20, 0x38
            inc r21
            reti
        ovf:
            in r22, 0x38
            inc r23
            reti
        compb:
            in r24, 0x38
            inc r26
            reti
        ");
        var pins = Enumerable.Range(0, 5).Select(p => new PinEdges(t, t.PortB, p)).ToArray();
        t.RunCycles(1500);
        var d = t.Cpu.Mmio.Data;

        Assert.Multiple(() =>
        {
            Assert.That(d[25], Is.Not.EqualTo(0xEE), "no other vector taken");
            Assert.That(d[21], Is.GreaterThan(5), "COMPA at vector 3");
            Assert.That(d[23], Is.GreaterThan(5), "OVF at vector 4");
            Assert.That(d[26], Is.GreaterThan(5), "COMPB at vector 9");
            Assert.That(d[20] & OCF1A, Is.Zero, "OCF1A cleared by the vector");
            Assert.That(d[22] & TOV1, Is.Zero, "TOV1 cleared by the vector");
            Assert.That(d[24] & OCF1B, Is.Zero, "OCF1B cleared by the vector");
            Assert.That(d[27], Is.LessThanOrEqualTo(99), "TCNT1 read at 0x2F");
            Assert.That(d[28], Is.EqualTo(PLLE | PLOCK), "PLLCSR read at 0x27");
            Assert.That(pins[1].Periods(300).Distinct(), Is.EqualTo(new[] { 100L }), "OC1A period OCR1C + 1");
        });
    }

    [Test(Description = "14.1.1 to 14.1.3: DTPS1 at 0x23, DT1A at 0x25, DT1B at 0x24, and TC1's registers at their I/O " +
                        "addresses, written by OUT; the program then runs into the erased flash (NOPs), so every pin edge " +
                        "is seen on its own cycle")]
    public void FirmwareSetsTheDeadTimeAtItsIoAddresses()
    {
        var t = New();
        t.WithAsm(@"
            ldi r16, 0x1F
            out 0x17, r16      ; DDRB
            ldi r16, 1
            out 0x23, r16      ; DTPS1: /2
            ldi r16, 0x21
            out 0x25, r16      ; DT1A: H = 2, L = 1
            ldi r16, 0x12
            out 0x24, r16      ; DT1B: H = 1, L = 2
            ldi r16, 99
            out 0x2D, r16      ; OCR1C
            ldi r16, 30
            out 0x2E, r16      ; OCR1A
            ldi r16, 60
            out 0x2B, r16      ; OCR1B
            ldi r16, 0x50
            out 0x2C, r16      ; GTCCR: PWM1B, COM1B0
            ldi r16, 0x51
            out 0x30, r16      ; TCCR1: PWM1A, COM1A0, CK
        ");
        var pins = Enumerable.Range(0, 5).Select(p => new PinEdges(t, t.PortB, p)).ToArray();
        t.RunCycles(1500);
        Assert.Multiple(() =>
        {
            Assert.That(R(t, TIFR) & (OCF1A | OCF1B | TOV1), Is.EqualTo(OCF1A | OCF1B | TOV1), "TIFR at 0x38");
            Assert.That(pins[1].Periods(300).Distinct(), Is.EqualTo(new[] { 100L }), "OC1A period OCR1C + 1");
            Assert.That(Gap(pins[1], pins[0]), Is.EqualTo(2), "DT1AL = 1 at /2: inverted OC1A rises two clocks late");
            Assert.That(Gap(pins[0], pins[1]), Is.EqualTo(4), "DT1AH = 2 at /2: OC1A rises four clocks late");
            Assert.That(Gap(pins[4], pins[3]), Is.EqualTo(4), "DT1BL = 2 at /2: inverted OC1B rises four clocks late");
            Assert.That(Gap(pins[3], pins[4]), Is.EqualTo(2), "DT1BH = 1 at /2: OC1B rises two clocks late");
        });
    }

    // Delay from each fall of one output to the next rise of the other, after the start: one value
    static long Gap(PinEdges fall, PinEdges rise) =>
        fall.Edges.Where(e => !e.High && e.Cycle > 300 && rise.Edges.Any(r => r.High && r.Cycle >= e.Cycle))
            .Select(f => (long)(rise.Edges.First(e => e.High && e.Cycle >= f.Cycle).Cycle - f.Cycle)).Distinct().Single();

    [Test(Description = "Initial values: TCCR1, GTCCR, TCNT1, OCR1A, OCR1B, TIMSK, TIFR, PLLCSR (PLLE 0 without the " +
                        "PLL as system clock), DTPS1, DT1A and DT1B 0; OCR1C \"Initial value 1 1 1 1 1 1 1 1\"")]
    public void ResetValues([Values] bool attiny15)
    {
        var t = attiny15 ? Tiny15() : New();
        W(t, PLLCSR, PLLE);
        W(t, OCR1C, 50);
        W(t, OCR1A, 7);
        W(t, OCR1B, 8);
        W(t, DTPS1, 3);
        W(t, DT1A, 0x55);
        W(t, DT1B, 0x66);
        W(t, TIMSK, 0x64);
        W(t, GTCCR, PWM1B | COM1B1);
        W(t, TCCR1, PWM1A | COM1A1 | 1);
        t.RunCycles(500);
        t.Reset();
        Assert.Multiple(() =>
        {
            foreach (var (a, name) in new[] { (TCCR1, "TCCR1"), (GTCCR, "GTCCR"), (TCNT1, "TCNT1"), (OCR1A, "OCR1A"),
                         (OCR1B, "OCR1B"), (TIMSK, "TIMSK"), (TIFR, "TIFR"), (DTPS1, "DTPS1"), (DT1A, "DT1A"), (DT1B, "DT1B") })
                Assert.That(R(t, a), Is.Zero, name);
            Assert.That(R(t, OCR1C), Is.EqualTo(0xFF), "OCR1C");
            // 13.3.8: "The bit PCKE is always set in the ATtiny15 compatibility mode", "The PLL is always enabled"
            Assert.That(R(t, PLLCSR) & ~PLOCK, Is.EqualTo(attiny15 ? PCKE | PLLE : 0), "PLLCSR");
        });
    }

    [Test(Description = "12.3.7/12.3.8: TIMSK and TIFR bits 7 and 0 \"always read as zero\"; 12.3.9: PLLCSR bits 6:3 " +
                        "\"always read as zero\"; 14.1.1: DTPS1 bits 7:2 read only, 0")]
    public void ReservedBitsReadZero()
    {
        var t = New();
        W(t, TIMSK, 0xFF);
        W(t, PLLCSR, PLLE);
        W(t, PLLCSR, 0xFF);
        W(t, DTPS1, 0xFF);
        // Every flag of both timers set: both overflow and match in normal mode
        W(t, TCCR1, 1);
        W(t, TCCR0B, 1);
        W(t, TIMSK, 0); // no interrupts (I is clear anyway)
        t.RunCycles(600);
        Assert.Multiple(() =>
        {
            Assert.That(R(t, PLLCSR) & 0x78, Is.Zero, "PLLCSR 6:3");
            Assert.That(R(t, DTPS1), Is.EqualTo(3), "DTPS1");
            Assert.That(R(t, TIFR), Is.EqualTo(0x7E), "TIFR: six flags set, 7 and 0 zero");
        });
        W(t, TIMSK, 0xFF);
        Assert.That(R(t, TIMSK), Is.EqualTo(0x7E), "TIMSK");
    }

    // ── Chapter 12 ────────────────────────────────────────────────────────────

    [Test(Description = "12: Timer/Counter1 \"has a separate prescaling selection from the separate prescaler\"; " +
                        "12.3.2 PSR1 resets \"the Timer/Counter prescaler\"; 11.9.1 PSR0 resets Timer/Counter0's: each " +
                        "leaves the other's phase")]
    public void Timer1AndTimer0PrescalersAreSeparate()
    {
        var t = New();
        W(t, TCCR0B, 5);  // clk/1024
        W(t, TCCR1, 11);  // CK/1024
        t.RunCycles(5000);
        W(t, GTCCR, PSR1);
        // Both counted together from the reset: Timer0's next count is less than a period away, Timer1's a whole one
        var t0 = CyclesToNextCount(t, TCNT0);
        Assert.That(t0, Is.LessThan(1000), "Timer0 keeps its phase after PSR1");
        t.RunCycles(5000);
        W(t, GTCCR, PSR0);
        var t1 = CyclesToNextCount(t, TCNT1);
        Assert.That(t1, Is.LessThan(1000), "Timer1 keeps its phase after PSR0");

        var u = New();
        W(u, TCCR0B, 5);
        W(u, TCCR1, 11);
        u.RunCycles(5000);
        W(u, GTCCR, PSR1);
        // The synchronisation and the cycle the prescaler holds zero in, as a written counter holds its value, come on top
        Assert.That(CyclesToNextCount(u, TCNT1), Is.InRange(1025, 1028), "PSR1 restarts Timer1's prescaler");
        W(u, GTCCR, PSR0);
        Assert.That(CyclesToNextCount(u, TCNT0), Is.InRange(1024, 1027), "PSR0 restarts Timer0's prescaler");
    }

    [Test(Description = "12.2: \"The registers TCCR1, GTCCR, OCR1A, OCR1B, and OCR1C can be read back right after " +
                        "writing the register\"; 13.2: \"The registers TCCR1, GTCCR, OCR1A and OCR1C can be read back right " +
                        "after writing the register\"")]
    public void ControlAndCompareRegistersReadBackAtOnce([Values] bool attiny15)
    {
        var t = attiny15 ? Tiny15() : New();
        W(t, TCCR1, 3);
        t.RunCycles(50);
        foreach (var (a, v) in new[] { (TCCR1, 0x9B), (GTCCR, 0x70), (OCR1A, 0x12), (OCR1B, 0x34), (OCR1C, 0x56), (TCCR1, 0x5E), (OCR1A, 0x21) })
        {
            if (attiny15 && a == OCR1B) continue;
            W(t, a, v);
            Assert.That(R(t, a), Is.EqualTo(v), $"0x{a:X2}");
        }
    }

    [Test(Description = "12.2: \"in the PWM mode the overflow interrupt is generated when Timer/Counter1 counts either " +
                        "from $FF to $00 or from OCR1C to $00\": with TCNT1 written above OCR1C, TOV1 at the wrap from $FF")]
    public void PwmTov1FromFfWhenWrittenAboveOcr1c([Values] bool attiny15)
    {
        var t = attiny15 ? Tiny15() : New();
        W(t, OCR1C, 50);
        W(t, TCNT1, 200);
        W(t, TCCR1, PWM1A | (attiny15 ? 5 : 1));
        t.RunCycles(4);
        var max = 0;
        for (var i = 0; i < 100; i++)
        {
            t.RunCycles(1);
            var n = R(t, TCNT1);
            if (n < 200) break;
            max = Math.Max(max, n);
            Assert.That(R(t, TIFR) & TOV1, Is.Zero, $"no TOV1 at {n}");
        }
        t.RunCycles(1);
        Assert.Multiple(() =>
        {
            Assert.That(max, Is.EqualTo(255), "up to $FF");
            Assert.That(R(t, TIFR) & TOV1, Is.EqualTo(TOV1), "TOV1 at the wrap");
        });
    }

    [Test(Description = "12.2: \"The inverted PWM outputs OC1A and OC1B are not connected in normal mode\"; 12.3.2: " +
                        "\"Note that OC1B is not connected in normal mode\" (the inverted one): PB0 and PB3 stay with PORTB")]
    public void NormalModeLeavesTheInvertedPinsToPortb()
    {
        var t = New();
        W(t, DDRB, 0x1F);
        W(t, PORTB, 0x09);
        var oc1a = new PinEdges(t, t.PortB, 1);
        var oc1b = new PinEdges(t, t.PortB, 4);
        W(t, OCR1C, 20);
        W(t, OCR1A, 10);
        W(t, OCR1B, 15);
        W(t, GTCCR, COM1B0);
        W(t, TCCR1, CTC1 | COM1A0 | 1);
        for (var i = 0; i < 300; i++)
        {
            t.RunCycles(1);
            Assert.That(High(t, 0) && High(t, 3), Is.True, $"cycle {i}");
        }
        Assert.Multiple(() =>
        {
            Assert.That(oc1a.Edges.Count, Is.GreaterThan(10), "OC1A toggles");
            Assert.That(oc1b.Edges.Count, Is.GreaterThan(10), "OC1B toggles");
        });
    }

    [Test(Description = "12.3.1: \"Since the output pin action is an alternative function to an I/O port, the " +
                        "corresponding direction control bit must be set (one) in order to control an output pin\"; 12.3.2 " +
                        "the same for OC1B")]
    public void OutputNeedsItsDirectionBit()
    {
        var t = New();
        W(t, OCR1C, 20);
        W(t, OCR1A, 5);
        W(t, OCR1B, 6);
        W(t, GTCCR, COM1B1 | COM1B0);
        W(t, TCCR1, CTC1 | COM1A1 | COM1A0 | 1);
        t.RunCycles(30);
        Assert.Multiple(() =>
        {
            Assert.That(t.PortB.GetPinState(1), Is.EqualTo(PinState.Input), "PB1 with DDB1 clear");
            Assert.That(t.PortB.GetPinState(4), Is.EqualTo(PinState.Input), "PB4 with DDB4 clear");
        });
        W(t, DDRB, 0x12);
        Assert.Multiple(() =>
        {
            Assert.That(t.PortB.GetPinState(1), Is.EqualTo(PinState.High), "PB1 shows OC1A, set by the match");
            Assert.That(t.PortB.GetPinState(4), Is.EqualTo(PinState.High), "PB4 shows OC1B, set by the match");
        });
    }

    // The level of OC1x after each of the first three matches, from a level the other action forced first
    static string LevelsAfterMatches(ATtiny85Simulation t, bool channelA, int com, int cs)
    {
        var pin = channelA ? 1 : 4;
        var start = com == 3 ? 2 : 3; // forced low for "set", high otherwise
        W(t, DDRB, 0x1F);
        W(t, OCR1C, 20);
        W(t, channelA ? OCR1A : OCR1B, 10);
        if (channelA) W(t, TCCR1, start << 4); else W(t, GTCCR, start << 4);
        W(t, GTCCR, (channelA ? 0 : start << 4) | (channelA ? FOC1A : FOC1B));
        t.RunCycles(5);
        var forced = High(t, pin) ? "H" : "L";
        if (channelA) W(t, TCCR1, CTC1 | com << 4 | cs);
        else
        {
            W(t, GTCCR, com << 4);
            W(t, TCCR1, CTC1 | cs);
        }
        var levels = forced + ":";
        t.RunCycles(18);
        for (var k = 0; k < 3; k++)
        {
            levels += High(t, pin) ? "H" : "L";
            t.RunCycles(21);
        }
        return levels;
    }

    [TestCase(true, 1, "H:LHL", Description = "Table 12-4, COM1A = 01: \"Toggle the OC1A output line\"")]
    [TestCase(true, 2, "H:LLL", Description = "Table 12-4, COM1A = 10: \"Clear the OC1A output line\"")]
    [TestCase(true, 3, "L:HHH", Description = "Table 12-4, COM1A = 11: \"Set the OC1A output line\"")]
    [TestCase(false, 1, "H:LHL", Description = "Table 12-6, COM1B = 01: \"Toggle the OC1B output line\"")]
    [TestCase(false, 2, "H:LLL", Description = "Table 12-6, COM1B = 10: \"Clear the OC1B output line\"")]
    [TestCase(false, 3, "L:HHH", Description = "Table 12-6, COM1B = 11: \"Set the OC1B output line\"")]
    public void NormalModeCompareOutput(bool channelA, int com, string levels) =>
        Assert.That(LevelsAfterMatches(New(), channelA, com, 1), Is.EqualTo(levels));

    [Test(Description = "12.3.2 FOC1B: \"The automatic action programmed in COM1B1 and COM1B0 takes place as if a " +
                        "compare match had occurred, but no interrupt is generated. The FOC1B bit always reads as zero. FOC1B " +
                        "is not in use if PWM1B bit is set.\"")]
    public void Foc1bStrobe()
    {
        var t = New();
        W(t, DDRB, 0x10);
        W(t, TIMSK, 0x20);
        W(t, GTCCR, COM1B0 | FOC1B);
        Assert.That(R(t, GTCCR), Is.EqualTo(COM1B0), "FOC1B reads zero");
        t.RunCycles(5);
        Assert.Multiple(() =>
        {
            Assert.That(High(t, 4), Is.True, "toggled");
            Assert.That(R(t, TIFR) & OCF1B, Is.Zero, "no OCF1B");
        });

        var p = New();
        W(p, DDRB, 0x10);
        W(p, OCR1C, 99);
        W(p, OCR1B, 50);
        W(p, GTCCR, PWM1B | COM1B1); // stopped at 0: OC1B set (Table 12-1)
        p.RunCycles(5);
        Assert.That(High(p, 4), Is.True);
        W(p, GTCCR, PWM1B | COM1B1 | FOC1B);
        p.RunCycles(5);
        Assert.That(High(p, 4), Is.True, "COM1B = 10 would clear it: FOC1B not in use with PWM1B");
    }

    [TestCase(PWM1A, Description = "12.3.6 OCR1C: \"This register has the same function in normal mode and PWM mode\": " +
                                   "unlike OCR1A in PWM mode, a write is not held until the counter reaches OCR1C")]
    [TestCase(CTC1, Description = "12.3.6 OCR1C in normal mode with CTC1")]
    public void Ocr1cIsNotBuffered(int mode)
    {
        var t = New();
        W(t, OCR1C, 99);
        W(t, TCCR1, mode | 1);
        t.RunCycles(12);
        W(t, OCR1C, 20);
        var max = 0;
        for (var i = 0; i < 40; i++)
        {
            t.RunCycles(1);
            max = Math.Max(max, R(t, TCNT1));
        }
        Assert.That(max, Is.EqualTo(20));
    }

    [Test(Description = "Power reduction: with PRTIM1 \"the current state of the peripheral is frozen and the I/O " +
                        "registers can not be read or written\": TCNT1 stands, and TCCR1 and the dead time registers keep " +
                        "their values")]
    public void PrtimFreezesTimer1AndItsDeadTimeRegisters()
    {
        var t = New();
        W(t, TCCR1, 1);
        t.RunCycles(20);
        W(t, PRR, 0x08);
        var frozen = R(t, TCNT1);
        W(t, DT1A, 0x55);
        W(t, DT1B, 0x55);
        W(t, DTPS1, 3);
        W(t, TCCR1, 0);
        t.RunCycles(100);
        Assert.Multiple(() =>
        {
            Assert.That(R(t, TCNT1), Is.EqualTo(frozen), "TCNT1");
            Assert.That(R(t, DT1A) | R(t, DT1B) | R(t, DTPS1), Is.Zero, "dead time registers");
        });
        W(t, PRR, 0);
        Assert.That(CyclesToNextCount(t, TCNT1), Is.LessThan(5), "TCCR1 kept CK: counting again");
    }

    [Test(Description = "12.2: \"Timer/Counter1 and the prescaler allow running the CPU from any clock source while the " +
                        "prescaler is operating on the fast 64 MHz ... PCK clock\": with CLKPR at /2 PCK/16 counts once per " +
                        "4 MHz CPU cycle, and CK follows the CPU clock")]
    public void PckStaysAt64MHzWhenClkprDividesTheCpuClock()
    {
        var t = New();
        W(t, PLLCSR, PLLE);
        t.RunCycles(1000);
        W(t, PLLCSR, PLLE | PCKE);
        W(t, TCCR1, 5); // PCK/16
        t.RunCycles(20);
        int Counts(int cycles) { var a = R(t, TCNT1); t.RunCycles(cycles); return (R(t, TCNT1) - a) & 0xFF; }
        Assert.That(Counts(100), Is.EqualTo(50), "8 MHz: half a count a cycle");
        W(t, CLKPR, 0x80);
        W(t, CLKPR, 0x01);
        t.RunCycles(20);
        Assert.That(Counts(100), Is.EqualTo(100), "4 MHz: one count a cycle");
        W(t, PLLCSR, PLLE);
        W(t, TCCR1, 1);
        t.RunCycles(20);
        Assert.That(Counts(100), Is.EqualTo(100), "CK: one count a CPU cycle");
    }

    // ── Chapter 13, the ATtiny15 compatibility mode ───────────────────────────

    [Test(Description = "13.1 Figure 13-1 and 13.3.2: PSR1 clears the 10-bit CK prescaler (\"the Timer/Counter " +
                        "prescaler (TCNT1 is unaffected) will be reset\")")]
    public void Attiny15Psr1ResetsThePrescaler()
    {
        var t = Tiny15();
        W(t, TCCR1, 15); // CK/1024
        t.RunCycles(5000);
        var before = R(t, TCNT1);
        W(t, GTCCR, PSR1);
        Assert.Multiple(() =>
        {
            Assert.That(R(t, TCNT1), Is.EqualTo(before), "TCNT1 unaffected");
            Assert.That(R(t, GTCCR), Is.Zero, "PSR1 reads zero");
        });
        Assert.That(CyclesToNextCount(t, TCNT1), Is.InRange(1024, 1027));
    }

    [Test(Description = "13.2 Figure 13-2, SYNC and ASYNC rows: \"1..2 PCK Delay\", \"1 PCK Delay\" in, \"~1 CK Delay\", " +
                        "\"No Delay\" out: a TCNT1 write is in the counter from W + 2 and reads back with no delay " +
                        "(the PCK numbers, rounded to whole cycles as the module documents)")]
    public void Attiny15TcntWriteTakesThePckDelays()
    {
        var t = Tiny15();
        W(t, TCNT1, 50);
        t.RunCycles(1);
        Assert.That(t.Timer1.DebugTCNT, Is.Zero, "W + 1");
        t.RunCycles(1);
        Assert.Multiple(() =>
        {
            Assert.That(t.Timer1.DebugTCNT, Is.EqualTo(50), "W + 2");
            Assert.That(R(t, TCNT1), Is.EqualTo(50), "read in W + 2");
        });
    }

    [Test(Description = "13.2: \"OCR1C holds the Timer/Counter maximum value, i.e. the clear on compare match value\"; " +
                        "13.3.5: \"If the CTC1 bit in TCCR1 is set, a compare match will clear TCNT1\"; 13.3.1 PWM1A: \"the " +
                        "counter value is reset to $00 in the CPU clock cycle after a compare match with OCR1C\"")]
    public void Attiny15Ocr1cIsTop([Values(CTC1, PWM1A)] int mode)
    {
        var t = Tiny15();
        W(t, OCR1C, 9);
        W(t, OCR1A, 5);
        W(t, TCCR1, mode | 5); // CK
        t.RunCycles(10);
        var seen = new HashSet<int>();
        for (var i = 0; i < 40; i++) { t.RunCycles(1); seen.Add(R(t, TCNT1)); }
        Assert.That(seen, Is.EquivalentTo(Enumerable.Range(0, 10)));
    }

    [Test(Description = "13.3.1 CTC1: \"If the control bit is cleared, Timer/Counter1 continues counting and is " +
                        "unaffected by a compare match\"; 13.2: \"In the normal mode an overflow interrupt (TOV1) is generated " +
                        "when Timer/Counter1 counts from $FF to $00\"")]
    public void Attiny15NormalModeCountsPastOcr1cAndOverflowsAtFf()
    {
        var t = Tiny15();
        W(t, OCR1C, 9);
        W(t, TCCR1, 5);
        t.RunCycles(10);
        var max = 0;
        for (var i = 0; i < 240; i++)
        {
            t.RunCycles(1);
            max = Math.Max(max, R(t, TCNT1));
            Assert.That(R(t, TIFR) & TOV1, Is.Zero, $"no TOV1 yet, cycle {i}");
        }
        Assert.That(max, Is.GreaterThan(240), "past OCR1C");
        t.RunCycles(30);
        Assert.That(R(t, TIFR) & TOV1, Is.EqualTo(TOV1), "TOV1 from $FF");
    }

    [Test(Description = "13.2.1: \"A compare match with OCR1C will set an overflow interrupt flag (TOV1) after a " +
                        "synchronization delay following the compare event\"; \"In PWM mode, the Timer Overflow Flag - TOV1 is " +
                        "set when the TCNT1 counts to the OCR1C value and the TCNT1 is reset to $00. The Timer Overflow " +
                        "Interrupt1 is executed when TOV1 is set\" (vector 4); and CTC1 alone sets no TOV1")]
    public void Attiny15PwmSetsTov1AtOcr1cAndInterrupts()
    {
        var c = Tiny15();
        W(c, OCR1C, 9);
        W(c, TCCR1, CTC1 | 5);
        c.RunCycles(200);
        Assert.That(R(c, TIFR) & TOV1, Is.Zero, "CTC1: the clear is no overflow");

        var t = Tiny15();
        t.WithAsm(@"
            rjmp main
            rjmp bad
            rjmp bad
            rjmp bad
            rjmp ovf
        main:
            ldi r16, 19
            out 0x2D, r16      ; OCR1C
            ldi r16, 0x04
            out 0x39, r16      ; TOIE1
            ldi r16, 0x45
            out 0x30, r16      ; PWM1A, CK
            sei
        loop: rjmp loop
        bad: ldi r25, 0xEE
            rjmp bad
        ovf: inc r21
            reti
        ");
        t.RunCycles(1000);
        var before = t.Cpu.Mmio.Data[21];
        t.RunCycles(2000);
        Assert.Multiple(() =>
        {
            Assert.That(t.Cpu.Mmio.Data[25], Is.Not.EqualTo(0xEE));
            Assert.That((t.Cpu.Mmio.Data[21] - before) & 0xFF, Is.InRange(99, 101), "one TOV1 interrupt every 20 cycles");
        });
    }

    [TestCase(0, Description = "Table 13-1, COM1A = 00: \"OC1A not connected\"")]
    [TestCase(1, Description = "Table 13-1, COM1A = 01: \"OC1A not connected\" (the emulator's reading of Tables 13-1 and 13-2)")]
    public void Attiny15PwmLeavesPb1ToPortb(int com)
    {
        var t = Tiny15();
        W(t, DDRB, 0x03);
        W(t, PORTB, 0x02);
        W(t, OCR1C, 20);
        W(t, OCR1A, 10);
        W(t, TCCR1, PWM1A | com << 4 | 5);
        for (var i = 0; i < 100; i++)
        {
            t.RunCycles(1);
            Assert.That(High(t, 1) && !High(t, 0), Is.True, $"cycle {i}");
        }
    }

    [Test(Description = "Table 13-1, COM1A = 11: \"OC1A set on compare match. Cleared when TCNT1 = $00\": the complement " +
                        "of COM1A = 10, low for (OCR1A + 1) timer clocks less one PCK (13.2.1)")]
    public void Attiny15PwmInvertingMode()
    {
        var t = Tiny15();
        W(t, DDRB, 0x02);
        W(t, OCR1C, 3);
        W(t, OCR1A, 1);
        W(t, TCCR1, PWM1A | COM1A1 | COM1A0 | 8); // CK/8: periods of 32 cycles
        t.RunCycles(1000);
        const int periods = 20;
        var high = 0;
        for (var i = 0; i < 32 * periods; i++)
        {
            t.RunCycles(1);
            if (High(t, 1)) high++;
        }
        Assert.That(high, Is.InRange(16 * periods, 17 * periods));
    }

    [Test(Description = "13.2.1: \"in PWM mode, writing to the Output Compare Register OCR1A, the data value is first " +
                        "transferred to a temporary location. The value is latched into OCR1A when the Timer/Counter reaches " +
                        "OCR1C\"; \"a read from OCR1A will read the contents of the temporary location\"")]
    public void Attiny15PwmOcr1aIsLatchedAtOcr1c()
    {
        var t = Tiny15();
        W(t, DDRB, 0x02);
        W(t, OCR1C, 99);
        W(t, OCR1A, 30);
        W(t, TCCR1, PWM1A | COM1A1 | 5);
        // To count 10 of the second period
        while (R(t, TCNT1) != 99) t.RunCycles(1);
        t.RunCycles(12);
        W(t, OCR1A, 70);
        Assert.That(R(t, OCR1A), Is.EqualTo(70), "the latest write reads back");
        while (R(t, TCNT1) != 50) t.RunCycles(1);
        Assert.That(High(t, 1), Is.False, "this period still ends its pulse at 30");
        while (R(t, TCNT1) != 99) t.RunCycles(1);
        while (R(t, TCNT1) != 50) t.RunCycles(1);
        Assert.That(High(t, 1), Is.True, "the next period runs to 70");
    }

    [TestCase(1, "H:LHL", Description = "Table 13-4, COM1A = 01: \"Toggle the OC1A output line\"")]
    [TestCase(2, "H:LLL", Description = "Table 13-4, COM1A = 10: \"Clear the OC1A output line\"")]
    [TestCase(3, "L:HHH", Description = "Table 13-4, COM1A = 11: \"Set the OC1A output line\"")]
    public void Attiny15NormalModeCompareOutput(int com, string levels) =>
        Assert.That(LevelsAfterMatches(Tiny15(), true, com, 5), Is.EqualTo(levels));

    [Test(Description = "13.3.2 FOC1A: forces OC1A \"according to the values already set in COM1A1 and COM1A0\", \"no " +
                        "interrupt is generated. The FOC1A bit always reads as zero. FOC1A is not in use if PWM1A bit is set\"")]
    public void Attiny15Foc1a()
    {
        var t = Tiny15();
        W(t, DDRB, 0x02);
        W(t, TCCR1, COM1A1 | COM1A0);
        W(t, GTCCR, FOC1A);
        Assert.That(R(t, GTCCR), Is.Zero, "reads zero");
        t.RunCycles(5);
        Assert.Multiple(() =>
        {
            Assert.That(High(t, 1), Is.True, "set by the COM1A of the write before");
            Assert.That(R(t, TIFR) & OCF1A, Is.Zero, "no OCF1A");
        });
        W(t, OCR1C, 99);
        W(t, OCR1A, 50);
        W(t, TCCR1, PWM1A | COM1A1); // stopped at 0: set
        t.RunCycles(5);
        W(t, TCCR1, PWM1A | COM1A1 | COM1A0); // stopped at 0, inverting: cleared
        t.RunCycles(5);
        Assert.That(High(t, 1), Is.False);
        W(t, GTCCR, FOC1A);
        t.RunCycles(5);
        Assert.That(High(t, 1), Is.False, "COM1A = 11 would set it: FOC1A not in use with PWM1A");
    }

    [TestCase(true, Description = "13.3.4 OCR1A: \"A software write that sets TCNT1 and OCR1A to the same value does not " +
                                  "generate a compare match\" (TCNT1 written last)")]
    [TestCase(false, Description = "13.3.4 OCR1A, OCR1A written last")]
    public void Attiny15WriteToOcr1aMatchesNothing(bool tcntLast)
    {
        var t = Tiny15();
        W(t, TCCR1, 8); // CK/8
        t.RunCycles(3);
        if (tcntLast) { W(t, OCR1A, 9); W(t, TCNT1, 9); }
        else { W(t, TCNT1, 9); t.RunCycles(4); W(t, OCR1A, 9); }
        t.RunCycles(7);
        Assert.That(R(t, TIFR) & OCF1A, Is.Zero);
        // and a count to OCR1A does match
        t.RunCycles(256 * 8);
        Assert.That(R(t, TIFR) & OCF1A, Is.EqualTo(OCF1A));
    }

    // ── Chapter 14, the dead time generator ───────────────────────────────────

    // Gaps between OC1x falling and its complement rising, and the complement falling and OC1x rising, on CK
    static (long, long) DeadTimes(bool channelA, int dt, int dtps1)
    {
        var t = New();
        var (pin, inv) = channelA ? (1, 0) : (4, 3);
        var oc = new PinEdges(t, t.PortB, pin);
        var ocn = new PinEdges(t, t.PortB, inv);
        W(t, DDRB, 0x1F);
        W(t, DTPS1, dtps1);
        W(t, channelA ? DT1A : DT1B, dt);
        W(t, OCR1C, 255);
        W(t, channelA ? OCR1A : OCR1B, 128);
        if (channelA) W(t, TCCR1, PWM1A | COM1A0 | 1);
        else { W(t, GTCCR, PWM1B | COM1B0); W(t, TCCR1, 1); }
        t.RunCycles(2000);
        return (Gap(oc, ocn), Gap(ocn, oc));
    }

    [TestCase(true, Description = "14.1.2 DT1AH and DT1AL: \"The minimum dead time is zero and the maximum dead time is " +
                                  "the prescaled time/counter clock period multiplied by 15\"; 14: \"4-bit down counters\"")]
    [TestCase(false, Description = "14.1.3 DT1BH and DT1BL: the same")]
    public void DeadTimeRunsFromZeroToFifteenClocks(bool channelA)
    {
        Assert.Multiple(() =>
        {
            Assert.That(DeadTimes(channelA, 0x00, 0), Is.EqualTo((0L, 0L)), "zero");
            Assert.That(DeadTimes(channelA, 0xFF, 0), Is.EqualTo((15L, 15L)), "fifteen");
            Assert.That(DeadTimes(channelA, 0xFF, 3), Is.EqualTo((120L, 120L)), "fifteen at /8");
        });
    }

    [TestCase(0, 1, Description = "Table 14-1, DTPS1 = 00: \"1x (no division)\"")]
    [TestCase(1, 2, Description = "Table 14-1, DTPS1 = 01: \"2x\"")]
    [TestCase(2, 4, Description = "Table 14-1, DTPS1 = 10: \"4x\"")]
    [TestCase(3, 8, Description = "Table 14-1, DTPS1 = 11: \"8x\"")]
    public void DeadTimePrescalerTable(int dtps1, int factor) =>
        Assert.That(DeadTimes(true, 0x11, dtps1), Is.EqualTo(((long)factor, (long)factor)));

    [Test(Description = "14.1.3: \"The register consists of two fields, DT1BH[3:0] and DT1BL[3:0], one for each " +
                        "complementary output\": DT1BH for the rise of OC1B (PB4), DT1BL for that of inverted OC1B (PB3), and " +
                        "DT1A does not act on channel B")]
    public void Dt1bFieldsActOnChannelB()
    {
        Assert.That(DeadTimes(false, 0x31, 0), Is.EqualTo((1L, 3L)));
    }

    [Test(Description = "14: \"Two Dead Time Generators are provided, one for each PWM output ... adjusted separately, and " +
                        "independently for both PWM outputs\": DT1B leaves channel A, DT1A leaves channel B")]
    public void DeadTimeGeneratorsAreIndependent()
    {
        var t = New();
        var a = new PinEdges(t, t.PortB, 0);
        var b = new PinEdges(t, t.PortB, 3);
        var oa = new PinEdges(t, t.PortB, 1);
        var ob = new PinEdges(t, t.PortB, 4);
        W(t, DDRB, 0x1F);
        W(t, DT1A, 0x22);
        W(t, DT1B, 0x55);
        W(t, OCR1C, 199);
        W(t, OCR1A, 100);
        W(t, OCR1B, 50);
        W(t, GTCCR, PWM1B | COM1B0);
        W(t, TCCR1, PWM1A | COM1A0 | 1);
        t.RunCycles(2000);
        Assert.Multiple(() =>
        {
            Assert.That(Gap(oa, a), Is.EqualTo(2), "A");
            Assert.That(Gap(ob, b), Is.EqualTo(5), "B");
        });
    }
}
