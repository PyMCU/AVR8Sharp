using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) 4.7 and 4.7.1, the cycles of an interrupt, measured by the firmware: Timer/Counter0 runs at clk/1
/// and the routine reads TCNT0. With TCNT0 counting from BOTTOM at the overflow, the value read by the routine's first
/// instruction is the number of cycles from the overflow to that read.
/// </summary>
[TestFixture]
public class Attiny13Audit5CpuInterruptCyclesByTimer0Tests
{
    // TIM0_OVF is vector 3 (9.1, one word per vector): its own word holds the routine's first instruction
    static string OverflowProgram(string vector, string main, string tail = "") => $@"
            rjmp main
            nop
            nop
            {vector}
            break
        {tail}
        main:
            ldi r16, 0x02
            out 0x39, r16       ; TIMSK0: TOIE0
            ldi r16, 0xF0
            out 0x32, r16       ; TCNT0
            sei
            ldi r16, 0x01
            out 0x33, r16       ; TCCR0B: clk/1
            {main}
            break";

    static readonly string Nops = string.Concat(Enumerable.Repeat("nop\n", 40));

    [TestCase("in r21, 0x32", 4, TestName = "ResponseIsFourCycles_ReadByInInTheVector")]
    [TestCase("lds r21, 0x52", 5, TestName = "ResponseIsFourCycles_ReadByLdsInTheVector")]
    [Description("4.7.1: \"The interrupt execution response for all the enabled AVR interrupts is four clock cycles minimum. After four clock " +
                 "cycles the Program Vector address for the actual interrupt handling routine is executed\": TOV0 set between two NOPs, the " +
                 "instruction at the vector reads TCNT0 four cycles later (IN), or five (LDS, which reads in its second cycle)")]
    public void ResponseFromAnInstructionBoundary(string read, int expected)
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(OverflowProgram(read, Nops));
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Pc, Is.LessThan(8), "stopped in the vector");
            Assert.That(sim.Data[21], Is.EqualTo(expected));
        });
    }

    [Test(Description = "4.7.1: \"The vector is normally a jump to the interrupt routine, and this jump takes three clock cycles\" against 21: " +
                        "RJMP 2 clocks, and the vectors of 9.1 are RJMPs. The emulator follows the RJMP row: the routine's first " +
                        "instruction reads TCNT0 4 + 2 cycles after the overflow")]
    public void TheVectorsRjmpTakesTwoCycles()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(OverflowProgram("rjmp ovf", Nops, "ovf:\nin r21, 0x32\nbreak"));
        sim.RunToBreak();
        Assert.That(sim.Data[21], Is.EqualTo(4 + 2));
    }

    [Test(Description = "4.7.1: \"If an interrupt occurs during execution of a multi-cycle instruction, this instruction is completed before the " +
                        "interrupt is served\": TOV0 set in each of the three cycles of an LPM; the vector runs 4, 5 or 6 cycles after the " +
                        "overflow (the rest of the LPM, then four), and the address pushed is that of the instruction after an LPM")]
    public void MultiCycleInstructionCompletesFirst()
    {
        var reads = new HashSet<int>();
        for (var phase = 0; phase < 3; phase++)
        {
            var sim = new ATtiny13Simulation();
            sim.WithAsm(OverflowProgram("in r21, 0x32", string.Concat(Enumerable.Repeat("nop\n", phase)) +
                                                        string.Concat(Enumerable.Repeat("lpm\n", 30))));
            sim.RunToBreak();
            var sp = sim.Data[0x5D];
            var returnAddress = sim.Data[sp + 1] << 8 | sim.Data[sp + 2];
            Assert.That(sim.Cpu.ProgramMemory[returnAddress - 1], Is.EqualTo(0x95C8), $"phase {phase}: returns after an LPM");
            reads.Add(sim.Data[21]);
        }
        Assert.That(reads, Is.EquivalentTo(new[] { 4, 5, 6 }));
    }

    [Test(Description = "4.7: \"When using the SEI instruction to enable interrupts, the instruction following SEI will be executed before any " +
                        "pending interrupts\"; \"When the AVR exits from an interrupt, it will always return to the main program and execute " +
                        "one more instruction before any pending interrupt is served\"; 4.7.1: response four cycles, RETI four. EE_RDY is " +
                        "constant (5.5.3): after SEI the IN runs (TCNT0 = t), the routine at the vector reads t + 5; then IN, ST, RETI (7), " +
                        "one NOP of the main program, four of response: the second entry reads t + 17")]
    public void SeiThenOneInstructionAfterEachReti()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(@"
                rjmp main
                nop
                nop
                nop
                in r23, 0x32        ; word 4: EE_RDY
                st X+, r23
                reti
            main:
                ldi r26, 0x60
                ldi r27, 0
                ldi r16, 0x01
                out 0x33, r16       ; TCCR0B: clk/1
                ldi r16, 0x08
                out 0x1C, r16       ; EERIE: the request is there, I is clear
                sei
                in r22, 0x32
                nop
                break");
        sim.RunToBreak();
        var t = sim.Data[22];
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[26], Is.EqualTo(0x62), "two entries before the BREAK: one after the IN, one after the NOP");
            Assert.That((byte)(sim.Data[0x60] - t), Is.EqualTo(1 + 4), "the IN after SEI, then the response");
            Assert.That((byte)(sim.Data[0x61] - t), Is.EqualTo(1 + 4 + 1 + 2 + 4 + 1 + 4), "RETI, one main instruction, the response");
        });
    }

    [Test(Description = "4.7.1: \"If an interrupt occurs when the MCU is in sleep mode, the interrupt execution response time is increased by " +
                        "four clock cycles. This increase comes in addition to the start-up time from the selected sleep mode\": idle, where " +
                        "the clocks run and there is no start-up time; TOV0 wakes the CPU and the vector reads TCNT0 4 + 4 cycles after the overflow")]
    public void WakeUpFromIdleAddsFourCycles()
    {
        var sim = new ATtiny13Simulation();
        sim.WithAsm(OverflowProgram("in r21, 0x32", "ldi r16, 0x20\nout 0x35, r16\nsleep"));
        sim.RunToBreak();
        Assert.That(sim.Data[21], Is.EqualTo(4 + 4));
    }

    [Test(Description = "4.7: the example \"sei ; set Global Interrupt Enable / sleep ; enter sleep, waiting for interrupt / ; note: will enter " +
                        "sleep before any pending interrupt(s)\", with 4.7.1's four cycles of wake-up and four of response: EE_RDY pending, " +
                        "idle; SEI, SLEEP (one cycle each), then 4 + 4: the routine reads TCNT0 1 + 1 + 1 + 4 + 4 after the IN before SEI")]
    public void SeiThenSleepSleepsFirst()
    {
        var sim = new ATtiny13Simulation();
        var slept = 0;
        sim.Cpu.OnSleep += _ => slept++;
        sim.WithAsm(@"
                rjmp main
                nop
                nop
                nop
                in r23, 0x32        ; word 4: EE_RDY
                break
            main:
                ldi r16, 0x01
                out 0x33, r16       ; TCCR0B: clk/1
                ldi r16, 0x20
                out 0x35, r16       ; MCUCR: SE, idle
                ldi r16, 0x08
                out 0x1C, r16       ; EERIE: pending, I clear
                in r22, 0x32
                sei
                sleep
                break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(slept, Is.EqualTo(1), "the SLEEP after SEI is executed");
            Assert.That((byte)(sim.Data[23] - sim.Data[22]), Is.EqualTo(1 + 1 + 1 + 4 + 4));
        });
    }
}
