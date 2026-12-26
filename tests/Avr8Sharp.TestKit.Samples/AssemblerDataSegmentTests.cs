using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The inline assembler placed .dseg at 0x100 whatever the target, which is past RAMEND on the
/// ATtiny13A (SRAM 0x0060 - 0x009F) and the ATtiny24 (0x0060 - 0x00DF). Now that the data space ends at RAMEND, a WithAsm
/// program that declares a variable stops the run on those boards; it ran before the change.
/// </summary>
[TestFixture]
public class AssemblerDataSegmentTests
{
    public static IEnumerable<TestCaseData> Boards()
    {
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ATtiny13Simulation())).SetName("ATtiny13A");
        yield return new TestCaseData(new Func<AvrTestSimulation>(ATtinyX4Simulation.ATtiny24)).SetName("ATtiny24");
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ArduinoMegaSimulation())).SetName("ATmega2560");
    }

    [TestCaseSource(nameof(Boards))]
    public void DataSegmentVariableIsInSram(Func<AvrTestSimulation> create)
    {
        var sim = create();
        sim.WithAsm(".dseg\nvar: .byte 1\n.cseg\nldi r16, 0x42\nsts var, r16\nlds r17, var\nbreak");
        sim.RunToBreak();
        Assert.That(sim.Data[17], Is.EqualTo(0x42));
    }

    [TestCase(null, null, 0x100, TestName = "No target: 0x100")]
    [TestCase("ATtiny85", null, 0x60, TestName = "Device ATtiny85: its first SRAM address")]
    [TestCase("ATmega2560", null, 0x200, TestName = "Device ATmega2560: its first SRAM address")]
    [TestCase(null, 0x60, 0x60, TestName = "DataStart given")]
    public void DataSegmentStartsAtTheFirstSramAddress(string? device, int? dataStart, int expected)
    {
        var assembler = new AVR8Sharp.Core.Utils.AvrAssembler(null, device) { DataStart = dataStart };
        // LDS r16, var: the second word is the address
        var bytes = assembler.Assemble(".dseg\nvar: .byte 1\n.cseg\nlds r16, var");
        Assert.That(assembler.Errors, Is.Empty);
        Assert.That(bytes[2] | bytes[3] << 8, Is.EqualTo(expected));
    }
}
