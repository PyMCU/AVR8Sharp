using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P (DS40002061B) 7.7.1, Interrupt Response Time, cycle by cycle: a request that arrives in any cycle of a
/// one-, two-, three- or four-cycle instruction is served when that instruction completes, the four cycles of the
/// response push the return address, and the vector's instruction starts four cycles after the instruction ended.
/// </summary>
[TestFixture(typeof(SwitchDecoder))]
[TestFixture(typeof(LutDecoder))]
[TestFixture(typeof(NativeLutDecoder))]
public class Mega328InterruptResponseCycleTests<TDecoder> where TDecoder : struct, IInstructionDecoder
{
    private const uint Here = 0x100, Vector = 0x20; // TIMER0 OVF, vector 17 at 0x0020 (Table 12-6)
    private static readonly InterruptConfig Request = new((byte)Vector, 0x6E, 1, 0x35, 1); // TOIE0 in TIMSK0, TOV0 in TIFR0

    // name, words at Here, clocks, the address the instruction leaves the PC at (the return address of the interrupt)
    public static IEnumerable<TestCaseData> Instructions()
    {
        yield return new TestCaseData("NOP", new ushort[] { 0x0000 }, 1, 0x101);
        yield return new TestCaseData("ADIW r24, 1", new ushort[] { 0x9601 }, 2, 0x101);
        yield return new TestCaseData("PUSH r0", new ushort[] { 0x920F }, 2, 0x101);
        yield return new TestCaseData("RJMP .+4", new ushort[] { 0xC002 }, 2, 0x103);
        yield return new TestCaseData("RCALL .+2", new ushort[] { 0xD001 }, 3, 0x102);
        yield return new TestCaseData("LPM", new ushort[] { 0x95C8 }, 3, 0x101);
        yield return new TestCaseData("JMP 0x200", new ushort[] { 0x940C, 0x0200 }, 3, 0x200);
        yield return new TestCaseData("SBRC r0, 0 over a JMP", new ushort[] { 0xFC00, 0x940C, 0x0200 }, 3, 0x103);
        yield return new TestCaseData("CALL 0x200", new ushort[] { 0x940E, 0x0200 }, 4, 0x200);
        yield return new TestCaseData("RET", new ushort[] { 0x9508 }, 4, 0x150);
    }

    private AvrCpu _cpu = null!;
    private TDecoder _decoder;

    private void Load(ushort[] words)
    {
        _cpu = new AvrCpu(new ushort[0x4000], 2048);
        _decoder = new TDecoder();
        for (var i = 0; i < words.Length; i++) _cpu.ProgramMemory[Here + i] = words[i];
        _cpu.Pc = Here;
        _cpu.Mmio.Data[0] = 0; // r0: SBRC skips
        _cpu.Mmio.Data[0x8FE] = 0x01; _cpu.Mmio.Data[0x8FF] = 0x50; // a return address 0x0150 for RET
        _cpu.SetReg16(93, 0x8FD);
        _cpu.Mmio.Data[0x6E] = 1;
        _cpu.PutSreg(0x80);
    }

    private void Step() { _decoder.Decode(_cpu); _cpu.Tick(); }

    private uint ReturnAddress => (uint)(_cpu.Mmio.Data[_cpu.Sp + 1] << 8 | _cpu.Mmio.Data[_cpu.Sp + 2]);

    [TestCaseSource(nameof(Instructions))]
    [Description("7.7.1: \"The interrupt execution response for all the enabled AVR interrupts is four clock cycles minimum. After four " +
                 "clock cycles the program vector address for the actual interrupt handling routine is executed. During this four clock " +
                 "cycle period, the Program Counter is pushed onto the Stack\"; \"If an interrupt occurs during execution of a multi-cycle " +
                 "instruction, this instruction is completed before the interrupt is served\": a request in each cycle of the instruction")]
    public void RequestInAnyCycleOfTheInstruction_VectorFourCyclesAfterItEnds(string name, ushort[] words, int clocks, int next)
    {
        for (var arrival = 1; arrival <= clocks; arrival++)
        {
            Load(words);
            _cpu.ScheduleClockEvent(() => _cpu.SetInterruptFlag(Request), arrival);
            Step();
            Assert.Multiple(() =>
            {
                Assert.That(_cpu.Pc, Is.EqualTo(Vector), $"{name}, request in cycle {arrival}: in the vector");
                Assert.That(_cpu.Cycles, Is.EqualTo((ulong)(clocks + 4)), $"{name}, request in cycle {arrival}: the instruction, then four");
                Assert.That(ReturnAddress, Is.EqualTo((uint)next), $"{name}, request in cycle {arrival}: the instruction completed");
                Assert.That(_cpu.Sreg & 0x80, Is.Zero, "I cleared");
            });
        }
    }

    [TestCaseSource(nameof(Instructions))]
    [Description("7.7.1: a request that arrives in the cycle after the instruction is served after the next one (a NOP): four cycles after it")]
    public void RequestAfterTheInstruction_WaitsForTheNextOne(string name, ushort[] words, int clocks, int next)
    {
        Load(words);
        _cpu.ProgramMemory[next] = 0x0000;
        _cpu.ScheduleClockEvent(() => _cpu.SetInterruptFlag(Request), clocks + 1);
        Step();
        Assert.That(_cpu.Pc, Is.EqualTo((uint)next), $"{name}: not yet served");
        Step();
        Assert.Multiple(() =>
        {
            Assert.That(_cpu.Pc, Is.EqualTo(Vector));
            Assert.That(_cpu.Cycles, Is.EqualTo((ulong)(clocks + 1 + 4)));
            Assert.That(ReturnAddress, Is.EqualTo((uint)next + 1));
        });
    }

    [Test(Description = "7.7.1: \"The vector is normally a jump to the interrupt routine, and this jump takes three clock cycles\": the " +
                        "routine's first instruction runs seven cycles after the interrupted instruction ended; RETI takes four and returns")]
    public void JumpInTheVector_RoutineSevenCyclesAfter_RetiFour()
    {
        Load([0x0000]);
        _cpu.ProgramMemory[Vector] = 0x940C; _cpu.ProgramMemory[Vector + 1] = 0x0300; // JMP 0x300
        _cpu.ProgramMemory[0x300] = 0x9518; // RETI
        _cpu.ScheduleClockEvent(() => _cpu.SetInterruptFlag(Request), 1);
        Step();
        Step();
        Assert.That((_cpu.Pc, _cpu.Cycles), Is.EqualTo((0x300u, 1UL + 4 + 3)));
        Step();
        Assert.That((_cpu.Pc, _cpu.Cycles, _cpu.Sp, _cpu.Sreg & 0x80), Is.EqualTo((0x101u, 1UL + 4 + 3 + 4, (ushort)0x8FD, 0x80)));
    }

    [TestCaseSource(nameof(Instructions))]
    [Description("7.7.1, through the run loop the presets use (NativeLutDecoder.RunUntil): the vector is reached four cycles after the instruction")]
    public void RunLoop_ServesTheRequestAtTheSameCycle(string name, ushort[] words, int clocks, int next)
    {
        if (typeof(TDecoder) != typeof(NativeLutDecoder)) Assert.Ignore("the run loop is NativeLutDecoder's");
        for (var arrival = 1; arrival <= clocks; arrival++)
        {
            Load(words);
            _cpu.ScheduleClockEvent(() => _cpu.SetInterruptFlag(Request), arrival);
            new NativeLutDecoder().RunUntil(_cpu, (ulong)(clocks + 4));
            Assert.That((_cpu.Pc, _cpu.Cycles, ReturnAddress), Is.EqualTo((Vector, (ulong)(clocks + 4), (uint)next)), $"{name}, cycle {arrival}");
        }
    }
}
