using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) 4.1 and 4.7, on the ATtiny84 preset: "RESET has the highest priority", shown by a watchdog reset that
/// falls on the cycle a pending, enabled interrupt (PCINT0, I set) becomes due.
/// </summary>
[TestFixture]
public class Audit5bAttiny84ResetPriorityTests
{
    const int Timeout16Ms = 128_000;    // WDP = 0000: 2K cycles of the 128 kHz watchdog oscillator at 8 MHz

    // PCINT0 enabled on PA0 (an output), I set, then WDE written by OUT in cycle W; the time-out is at T = W + 1 + 128,000 (the cycle WDIF
    // reads one, Audit5Attiny84ClockPowerResetTests.TimeOutCountsFromTheLanding). OUT PORTA in cycle C sets PCIF0 at the start of C + 4
    // (Figure 9-1). After a reset the code at 0x0000 finds WDRF set in MCUSR and stops with r20 = 1; the PCINT0 routine stops with r21 = 1.
    static (List<int> Vectors, byte R20, byte R21, byte Mcusr) Run(int outBeforeTimeOut)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = 0xC2;     // SUT = 00: a short reset time-out
        sim.WithAsm(@"
            rjmp main
            rjmp main           ; INT0, unused
            rjmp pcint0
        pcint0:
            ldi r21, 1
            break
        main:
            in r22, 0x34        ; MCUSR
            sbrc r22, 3         ; WDRF
            rjmp afterReset
            ldi r16, 0x01
            out 0x12, r16       ; PCMSK0: PCINT0
            out 0x1A, r16       ; DDRA: PA0 an output
            ldi r17, 0x10
            out 0x3B, r17       ; GIMSK: PCIE0
            sei
            ldi r18, 0x08
            out 0x21, r18       ; WDTCSR: WDE, 16 ms
            out 0x1B, r16       ; PORTA0 high: the pin change
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
        loop:
            rjmp loop
        afterReset:
            ldi r20, 1
            break");
        var vectors = new List<int>();
        sim.Cpu.OnInterruptDispatch += (address, _) => vectors.Add(address);
        sim.RunInstructions(10);                    // up to the WDE write
        var w = sim.Cpu.Cycles;
        sim.RunInstructions(1);                     // OUT WDTCSR in cycle W
        var t = w + 1 + Timeout16Ms;
        sim.Cpu.Cycles = t - (ulong)outBeforeTimeOut;   // the OUT PORTA runs in this cycle
        sim.Cpu.Tick();
        sim.RunToBreak(1_000_000);
        return (vectors, sim.Data[20], sim.Data[21], sim.Data[22]);
    }

    [Test(Description = "4.7: \"The lower the address the higher is the priority level. RESET has the highest priority, and next is INT0\"; 4.1 \"The " +
                        "interrupts have priority in accordance with their Interrupt Vector position\"; 8.2.4 \"When the Watchdog times out, it will " +
                        "generate a short reset pulse\". PCIF0 falls due on the cycle of the watchdog time-out, with PCIE0 and I set: the reset is taken, " +
                        "the next instruction is the one at 0x0000 after the reset time-out, MCUSR shows WDRF, and the PCINT0 vector never runs")]
    public void AWatchdogResetWinsOverAnInterruptDueOnTheSameCycle()
    {
        var (vectors, r20, r21, mcusr) = Run(4);
        Assert.Multiple(() =>
        {
            Assert.That(vectors, Is.Empty, "no interrupt vector dispatched");
            Assert.That(r21, Is.Zero, "the PCINT0 routine never ran");
            Assert.That(r20, Is.EqualTo(1), "the code from 0x0000 ran after the reset");
            Assert.That(mcusr & 0x08, Is.EqualTo(0x08), "WDRF");
        });
    }

    [Test(Description = "The control of the test above: the same pin change made well before the time-out (PCIF0 due ten cycles earlier) is served, so " +
                        "the set-up does request PCINT0")]
    public void ThePinChangeAloneIsServed()
    {
        var (vectors, r20, r21, _) = Run(14);
        Assert.Multiple(() =>
        {
            Assert.That(vectors, Is.EqualTo(new[] { 2 }), "PCINT0 dispatched");
            Assert.That(r21, Is.EqualTo(1), "the PCINT0 routine ran");
            Assert.That(r20, Is.Zero, "no reset first");
        });
    }

    [Test(Description = "The cycle before: PCIF0 due one cycle before the time-out is taken at the instruction boundary, so the vector is dispatched " +
                        "before the reset; it shows the first test's request falls on the time-out cycle itself, not after it")]
    public void APendingInterruptOneCycleEarlierIsDispatchedFirst()
    {
        var (vectors, r20, _, _) = Run(5);
        Assert.Multiple(() =>
        {
            Assert.That(vectors, Is.EqualTo(new[] { 2 }), "PCINT0 dispatched");
            Assert.That(r20, Is.EqualTo(1), "then the reset, in the response");
        });
    }
}
