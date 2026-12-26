using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 datasheet (2549Q), 7.8.1 Interrupt Response Time and 7.6, with firmware on the Mega preset: a Timer/Counter0
/// overflow interrupts a run of NOPs. T/InterruptTests.InterruptLatency_FiveCyclesOn22BitPc calls the entry routine from
/// the host; this is the same count from firmware.
/// </summary>
[TestFixture]
public class Audit5M2560A_InterruptResponseTests
{
    private const int Timer0OverflowVector = 0x2E;
    private const int Start = 0x72;

    [Test]
    [Description("7.8.1: \"The interrupt execution response for all the enabled AVR interrupts is five clock cycles minimum. After five " +
                 "clock cycles the program vector address for the actual interrupt handling routine is executed. During these five clock " +
                 "cycle period, the Program Counter is pushed onto the Stack\"; 7.6: \"decremented ... by three for ATmega2560/2561 when " +
                 "the return address is pushed onto the Stack with subroutine call or interrupt\"")]
    public void TheVectorRunsFiveCyclesAfterTheLastMainInstruction()
    {
        var lines = new List<string> { "jmp 0xE4" }; // byte address of word 0x72, after the 57 vectors
        for (var word = 2; word < Start; word++) lines.Add(word == Timer0OverflowVector ? "break" : "nop");
        lines.AddRange(["ldi r16, 1", "sts 0x6E, r16", "sei", "out 0x25, r16"]); // TOIE0, then clk/1
        const int sled = Start + 5;
        lines.AddRange(Enumerable.Repeat("nop", 400));
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(string.Join("\n", lines));
        mega.RunToWordAddress(sled);
        var sledStart = mega.Cpu.Cycles;
        mega.RunToBreak();
        var data = mega.Data;
        var sp = data[0x5D] | data[0x5E] << 8;
        var ret = data[0x21FD] << 16 | data[0x21FE] << 8 | data[0x21FF];
        Assert.That(ret, Is.InRange(sled + 1, sled + 400), "interrupted inside the NOPs");
        var lastMainEnd = sledStart + (ulong)(ret - sled);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Cpu.Pc, Is.EqualTo((uint)Timer0OverflowVector));
            Assert.That(mega.Cpu.Cycles - lastMainEnd, Is.EqualTo(5UL));
            Assert.That(sp, Is.EqualTo(0x21FF - 3));
            Assert.That(data[0x5F] & 0x80, Is.Zero, "I cleared on entry");
        });
    }
}
