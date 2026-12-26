using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) 9.3.1 and 9.2: an INT0 edge is recognised on the sampled pin, with the I/O clock, so INTF0 cannot be
/// set before the synchronised pin shows the new level (fifth audit, a finding: fails on cf17c36).
/// </summary>
[TestFixture]
public class Audit5Attiny84Int0SampledEdgeFindingTests
{
    static byte R(AvrTestSimulation sim, int reg) => sim.Cpu.Mmio.Data[reg];

    [TestCase(false), TestCase(true)]
    [Description("9.3.1: \"The value on the INT0 pin is sampled before detecting edges\"; 9.2 \"recognition of falling or rising edge interrupts on " +
                 "INT0 requires the presence of an I/O clock\"; 10.2 Table 10-2, DI: \"the module with the alternate function will use its own " +
                 "synchronizer\". PB2 an output, ISC01:00 = 11, PORTB2 written high in cycle C by OUT (or in the second cycle of STS): the pin " +
                 "changes where the write lands, at the end of C, and a sampled value shows it one clock later at the earliest, as PINB2 does " +
                 "(Figure 10-4: PINB2 reads 0 in C + 1). So the IN in C + 1 reads INTF0 clear; the emulator has it set already")]
    public void Intf0IsNotSetBeforeTheSampledPinShowsTheEdge(bool sts)
    {
        string Program(int io) => "ldi r16, 0x03\nout 0x35, r16\nldi r16, 0x04\nout 0x17, r16\n" +
                                  (sts ? "sts 0x38, r16\n" : "out 0x18, r16\n") + $"in r20, 0x{io:X2}\nin r21, 0x{io:X2}\nnop\nnop\nin r22, 0x{io:X2}\nbreak";
        var pin = ATtinyX4Simulation.ATtiny84();
        pin.WithAsm(Program(0x16)).RunToBreak();
        var flag = ATtinyX4Simulation.ATtiny84();
        flag.WithAsm(Program(0x3A)).RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(R(pin, 20) & 0x04, Is.Zero, "precondition: PINB2 still 0 in C + 1");
            Assert.That(R(pin, 21) & 0x04, Is.EqualTo(0x04), "precondition: PINB2 1 from C + 2");
            Assert.That(R(flag, 22) & 0x40, Is.EqualTo(0x40), "precondition: INTF0 set by C + 5");
            Assert.That(R(flag, 20) & 0x40, Is.Zero, "INTF0 in C + 1, before the sampled pin has the edge");
        });
    }

    [Test(Description = "9.3.1 and 9.2, the same with the interrupt enabled: the edge made by OUT PORTB in cycle C cannot be recognised before the " +
                        "sampled pin has it, in C + 2 at the earliest, so the instruction in C + 1 runs before the response; the emulator enters " +
                        "the routine straight after the OUT")]
    public void TheInstructionAfterTheEdgeRunsBeforeTheRoutine()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("rjmp main\nrjmp isr\nisr:\nmov r21, r20\nbreak\nmain:\nldi r16, 0x03\nout 0x35, r16\nldi r16, 0x40\nout 0x3B, r16\n" +
                    "ldi r16, 0x04\nout 0x17, r16\nsei\nnop\nout 0x18, r16\ninc r20\nnop\nnop\nnop\nnop\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Pc, Is.LessThan(5u), "precondition: in the routine");
            Assert.That(R(sim, 21), Is.EqualTo(1), "the INC after the OUT ran before the routine");
        });
    }
}
