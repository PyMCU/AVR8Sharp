using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapters 5, 6, 18 and 19: the ledger lines whose cited tests did not pin the whole statement on
/// the preset (fifth audit, check of the citations). Run by firmware on the ATtiny24/44/84 presets.
/// </summary>
[TestFixture]
public class Audit5bAttiny84CitationBcTests
{
    static string Nops(int n) => string.Concat(Enumerable.Repeat("nop\n", n));
    static string Z(int value) => $"ldi r30, 0x{value & 0xFF:X2}\nldi r31, 0x{value >> 8:X2}\n";

    // Runs `count` instructions and returns the cycle at which the last of them started
    static ulong Step(AvrTestSimulation sim, int count)
    {
        sim.RunInstructions(count - 1);
        var start = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        return start;
    }

    [TestCase("ATtiny24", 1023u)]
    [TestCase("ATtiny44", 2047u)]
    [TestCase("ATtiny84", 4095u)]
    [Description("5.1: \"The ATtiny24/44/84 Program Counter (PC) is 10/11/12 bits wide, thus addressing the 1024/2048/4096 Program memory " +
                 "locations\"; 19.4 Table 19-8 PCMSB 9/10/11: an RJMP back from word 0 lands on the last word of each chip's flash")]
    public void ProgramCounterWidthFollowsTheVariant(string chip, uint lastWord)
    {
        var sim = chip switch { "ATtiny24" => ATtinyX4Simulation.ATtiny24(), "ATtiny44" => ATtinyX4Simulation.ATtiny44(), _ => ATtinyX4Simulation.ATtiny84() };
        sim.WithProgram([0xFE, 0xCF]);      // RJMP .-4
        sim.Cpu.SetProgramWord((int)lastWord, 0x9598);
        sim.RunInstructions(1);
        Assert.That(sim.Cpu.Pc, Is.EqualTo(lastWord));
    }

    [Test(Description = "18.2: \"set up the address in the Z-pointer and data in R1:R0, write \"00000001\" to SPMCSR and execute SPM within four " +
                        "clock cycles after writing SPMCSR\"; 18.9.1 SPMEN: \"This bit enables the SPM instruction for the next four clock cycles\": SPMCSR " +
                        "written by OUT, STS or ST in cycle C, an SPM in C + 3 or C + 4 loads R1:R0 into the buffer, one in C + 5 does not (seen through " +
                        "the page erase and write after it)")]
    public void PageLoadSpmUpToTheFourthCycle([Values("out", "sts", "st")] string write, [Values(3, 4, 5)] int offset)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.ExtendedFuse = 0xFE;
        var st = write == "st";
        var writeAsm = write switch { "out" => "out 0x37, r17", "sts" => "sts 0x57, r17", _ => "st Z, r17" };
        var nops = offset - 1 - (st ? 2 : 0);
        sim.WithAsm("ldi r16, 0x34\nmov r0, r16\nldi r16, 0x12\nmov r1, r16\n" + Z(0x1000) + (st ? Z(0x57) : "") + "ldi r17, 0x01\n" +
                    writeAsm + "\n" + (st ? Z(0x1000) : "") + Nops(nops) + "spm\n" +
                    Z(0x1000) + "ldi r17, 0x03\nout 0x37, r17\nspm\nldi r17, 0x05\nout 0x37, r17\nspm\nbreak");
        for (var i = 0; i < 32; i++) sim.Cpu.ProgramMemory[0x800 + i] = 0x0000;
        var before = 6 + (st ? 2 : 0) + 1;
        var c = Step(sim, before + 1) + (write == "out" ? 0UL : 1UL);
        var s = Step(sim, (st ? 2 : 0) + nops + 1);
        Assert.That(s, Is.EqualTo(c + (ulong)offset), "precondition: the SPM's cycle");
        sim.RunToBreak(1_000_000);
        Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo(offset <= 4 ? (ushort)0x1234 : (ushort)0xFFFF));
    }

    // Cycles from an INT0 low level, dated three cycles ahead as a clock event, to the start of its interrupt response, from power-down
    private static ulong PowerDownWakeUp(byte lowFuse)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = lowFuse;
        sim.WithAsm(@"
            rjmp main
            rjmp isr
        isr:
            ldi r21, 1
            break
        main:
            ldi r16, 0x40
            out 0x3B, r16       ; GIMSK: INT0, low level
            ldi r16, 0x30
            out 0x35, r16       ; SE, power-down
            sei
            sleep
            rjmp main");
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(200);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "asleep before the level");
        var dispatched = 0UL;
        sim.Cpu.OnInterruptDispatch += (_, _) => { if (dispatched == 0) dispatched = sim.Cpu.Cycles; };
        var request = sim.Cpu.Cycles + 3;
        sim.PortB.SetPinValue(2, false, request);
        sim.RunToBreak(1_000_000);
        Assert.That(sim.Data[21], Is.EqualTo(1));
        return dispatched - request;
    }

    [TestCase((byte)0xC0, 6)]
    [TestCase((byte)0xD0, 6)]
    [TestCase((byte)0xE0, 6)]
    [TestCase((byte)0xC2, 6)]
    [TestCase((byte)0xD2, 6)]
    [TestCase((byte)0xC4, 6)]
    [TestCase((byte)0xD4, 6)]
    [TestCase((byte)0xE4, 6)]
    [TestCase((byte)0xD6, 1024)]
    [Description("7.1: \"The MCU is then halted for four cycles in addition to the start-up time\"; Tables 6-3 (external clock), 6-5 (calibrated RC " +
                 "oscillator) and 6-6 (128 kHz oscillator): \"Start-up Time from Power-down\" 6 CK for SUT = 00, 01 and 10; Table 6-7 (32 kHz crystal) " +
                 "SUT = 01: 1K CK. On the preset the interrupt response starts the start-up time and four cycles after the INT0 level")]
    public void PowerDownStartUpOnTheRowsNotYetPinned(byte lowFuse, int startUp) =>
        Assert.That(PowerDownWakeUp(lowFuse), Is.EqualTo((ulong)startUp + 4));

    [TestCase((byte)0xF0, 6, 20)]
    [TestCase((byte)0xF2, 6, 20)]
    [TestCase((byte)0xF4, 6, 20)]
    [TestCase((byte)0xF6, 1024, 1024)]
    [Description("Tables 6-3, 6-5, 6-6 and 6-7: SUT1:0 = 11 \"Reserved\" (a choice: the longest additional delay of the table, 64 ms = 8K watchdog " +
                 "oscillator cycles, with the 6 CK or 1K CK start-up; SelfProgramming.cs TimeOutBySut and AttinyResetTimeOut): on the preset a reset " +
                 "holds the CK of the row plus 8K watchdog oscillator cycles (512,000 cycles at 8 MHz), and a power-down wake-up takes the start-up " +
                 "time and four cycles")]
    public void ReservedSutOnThePreset(byte lowFuse, int startUp, int resetCk)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = lowFuse;
        sim.WithAsm("loop: rjmp loop");
        var c = sim.Cpu.Cycles;
        sim.Reset();
        var hold = sim.Cpu.Cycles - c;
        Assert.Multiple(() =>
        {
            Assert.That(hold, Is.EqualTo((ulong)resetCk + 512_000), "reset hold");
            Assert.That(PowerDownWakeUp(lowFuse), Is.EqualTo((ulong)startUp + 4), "power-down wake-up");
        });
    }
}
