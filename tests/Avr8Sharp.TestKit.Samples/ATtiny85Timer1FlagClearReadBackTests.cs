using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 datasheet (2586Q) 12.2: "The registers TCCR1, GTCCR, OCR1A, OCR1B, and OCR1C can be read back right
/// after writing the register. The read back values are delayed for the Timer/Counter1 (TCNT1) register and flags
/// (OCF1A, OCF1B, and TOV1), because of the input and output synchronization." Figure 12-2 draws OCF1A_SI, OCF1B_SI and
/// TOV1_SI in the input synchronisation column (1/2 CK and 1 CK on CK, 1..2 PCK and 1 PCK on PCK) and the flags come
/// back through OCF1A_SO, OCF1B_SO and TOV1_SO (1 CK and 1/2 CK; about 1 CK). 12.3.8: each flag "is cleared, after
/// synchronization clock cycle, by writing a logic one to the flag". 13.2 says the same of OCF1A and TOV1 in the
/// ATtiny15 mode. So a one written to TOV1 is not read back as a cleared flag by the IN that follows the OUT.
/// </summary>
[TestFixture]
public class ATtiny85Timer1FlagClearReadBackTests
{
    const string SetTov1 = @"
            ldi r16, 0xFF
            out 0x2F, r16      ; TCNT1 = $FF
            ldi r16, 1
            out 0x30, r16      ; TCCR1: CS1 = 0001
            nop
            nop
            nop
            nop
            nop
            nop
            ldi r16, 0
            out 0x30, r16      ; stopped: no flag set again
            nop
            nop
            nop
            nop
            nop
            nop
            in r20, 0x38       ; TIFR: TOV1 set
            ldi r16, 0x04
            out 0x38, r16      ; write one to TOV1 (cycle W)
            in r21, 0x38       ; W + 1
            in r22, 0x38       ; W + 2
            in r23, 0x38       ; W + 3
            in r24, 0x38       ; W + 4
            in r25, 0x38       ; W + 5
            nop
            nop
            in r26, 0x38       ; W + 8
        loop:
            rjmp loop
        ";

    [Test(Description = "12.2: \"The read back values are delayed for the Timer/Counter1 (TCNT1) register and flags (OCF1A, " +
                        "OCF1B, and TOV1), because of the input and output synchronization\"; 12.3.8 TOV1: \"cleared, after " +
                        "synchronization clock cycle, by writing a logical one to the flag\". Synchronous mode (CK): the IN " +
                        "right after OUT TIFR still reads TOV1 set; it reads clear a few cycles later")]
    public void ClearedTov1IsReadBackLateOnCk()
    {
        var t = new ATtiny85Simulation();
        t.WithAsm(SetTov1);
        t.RunCycles(200);
        var d = t.Cpu.Mmio.Data;
        Assert.Multiple(() =>
        {
            Assert.That(d[20] & 0x04, Is.EqualTo(0x04), "TOV1 set before the write");
            Assert.That(d[21] & 0x04, Is.EqualTo(0x04), "the read back is delayed: still set in W + 1");
            Assert.That(d[26] & 0x04, Is.Zero, "cleared by W + 8");
        });
    }

    [Test(Description = "12.2, the same sentence, asynchronous mode (PCK at 64 MHz, 8 MHz CPU): the write passes 1..2 PCK " +
                        "and 1 PCK of input synchronisation and comes back in about 1 CK, more than the one CPU cycle between " +
                        "OUT TIFR and the IN after it: that IN still reads TOV1 set")]
    public void ClearedTov1IsReadBackLateOnPck()
    {
        var t = new ATtiny85Simulation();
        t.WithAsm(@"
            ldi r16, 0x02
            out 0x27, r16      ; PLLCSR: PLLE
        wait:
            in r17, 0x27
            sbrs r17, 0        ; PLOCK
            rjmp wait
            ldi r16, 0x06
            out 0x27, r16      ; PCKE
        " + SetTov1);
        t.RunCycles(3000);
        AssertDelayed(t);
    }

    [Test(Description = "13.2 (ATtiny15 mode): \"The read back values are delayed for the Timer/Counter1 (TCNT1) register and " +
                        "flags (OCF1A and TOV1), because of the input and output synchronization\"; 13.3.7 TOV1: \"cleared, " +
                        "after synchronization clock cycle, by writing a logical one to the flag\". CKSEL = 0011, CS1 = 0101 (CK)")]
    public void ClearedTov1IsReadBackLateInTheAttiny15Mode()
    {
        var t = new ATtiny85Simulation();
        t.WithFrequency(1_600_000);
        t.SelfProgramming.LowFuse = 0xe3;
        t.WithAsm(SetTov1.Replace("ldi r16, 1", "ldi r16, 5"));
        t.RunCycles(400);
        AssertDelayed(t);
    }

    static void AssertDelayed(ATtiny85Simulation t)
    {
        var d = t.Cpu.Mmio.Data;
        Assert.Multiple(() =>
        {
            Assert.That(d[20] & 0x04, Is.EqualTo(0x04), "TOV1 set before the write");
            Assert.That(d[21] & 0x04, Is.EqualTo(0x04), "the read back is delayed: still set in W + 1");
            Assert.That(d[26] & 0x04, Is.Zero, "cleared by W + 8");
        });
    }

    // SetTov1 up to the IN that reads TOV1 set, then what follows
    static string Prefix => SetTov1[..(SetTov1.IndexOf("in r20, 0x38", StringComparison.Ordinal) + "in r20, 0x38       ; TIFR: TOV1 set".Length)];

    // No SBI or CBI test: they reach I/O 0x00 to 0x1F, and TIFR of the ATtiny25/45/85 is at I/O 0x38

    [Test(Description = "PRTIM1 set while the clear is on its way: \"the current state of the peripheral is frozen\", the clear with it; cleared once PRTIM1 is cleared and the rest of the delay has gone by")]
    public void Prtim1FreezesTheClearOnItsWay()
    {
        var t = new ATtiny85Simulation();
        t.WithAsm(Prefix + @"
            ldi r16, 0x04
            out 0x38, r16      ; W: write one to TOV1
            ldi r17, 0x08
            out 0x20, r17      ; PRR: PRTIM1
            nop
            nop
            nop
            nop
            nop
            nop
            in r21, 0x38       ; frozen
            ldi r17, 0
            out 0x20, r17      ; PRR: running again
            nop
            nop
            nop
            nop
            nop
            in r22, 0x38
        loop:
            rjmp loop
        ");
        t.RunCycles(200);
        var d = t.Cpu.Mmio.Data;
        Assert.Multiple(() =>
        {
            Assert.That(d[21] & 0x04, Is.EqualTo(0x04), "frozen: still set");
            Assert.That(d[22] & 0x04, Is.Zero, "cleared once running again");
        });
    }
}
