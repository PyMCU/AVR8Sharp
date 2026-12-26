using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K), fourth audit: 18.7, a reset in the middle of a page write.
/// </summary>
[TestFixture]
public class Audit4Attiny84SelfProgrammingResetTests
{
    [Test(Description = "18.7: \"If a reset occurs while a write operation is in progress, the write operation will be completed provided that the " +
                        "power supply voltage is sufficient\": a reset during the page write's halt leaves the page written")]
    public void ResetDuringAPageWriteCompletesIt()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.ExtendedFuse = 0xFE;    // SELFPRGEN
        sim.WithAsm("""
                ldi r30, 0x00
                ldi r31, 0x10
                ldi r16, 0x5A
                mov r0, r16
                mov r1, r16
                ldi r17, 0x01       ; SPMEN: page load
                out 0x37, r17
                spm
                ldi r17, 0x05       ; PGWRT
                out 0x37, r17
                spm
                break
            """);
        for (var i = 0; i < 32; i++) sim.Cpu.ProgramMemory[0x800 + i] = 0xFFFF;
        sim.RunInstructions(10);
        sim.RunCycles(1000);                         // halted in the page write
        var during = sim.Cpu.ProgramMemory[0x800];
        sim.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(during, Is.EqualTo(0xFFFF), "not yet written");
            Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo(0x5A5A), "completed at the reset");
        });
    }
}
