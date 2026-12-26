using AVR8Sharp.Core;

namespace Avr8Sharp.Tests;

/// <summary>
/// The data space ends at RAMEND when the chip's first SRAM address is given, through AvrBuilder too: WithRamStart(0x60)
/// right after Create ends it at 0x25F for an ATtiny85, where the array used to run on to 0x2FF ("a data address beyond the internal RAM, without
/// external memory, stops the run with an exception", docs/compat/index.md).
/// </summary>
[TestFixture]
public class BuilderDataSpaceTests
{
    [Test]
    public void BuilderAttiny85StopsPastRamEnd()
    {
        var cpu = AvrBuilder.Create(0x2000, 512).WithRamStart(0x60).Build().Cpu;
        Assert.Multiple(() =>
        {
            Assert.That(cpu.RamEnd, Is.EqualTo(0x25F));
            Assert.That(() => cpu.WriteData(0x260, 1), Throws.InstanceOf<IndexOutOfRangeException>());
        });
    }

    [Test(Description = "WithRamStart after the runner has been used keeps the array as it was, as before")]
    public void LateWithRamStartKeepsTheArray()
    {
        var cpu = AvrBuilder.Create(0x2000, 512).SetSpeed(8_000_000).WithRamStart(0x60).Build().Cpu;
        Assert.Multiple(() =>
        {
            Assert.That(cpu.RamEnd, Is.EqualTo(0x25F));
            Assert.That(() => cpu.WriteData(0x260, 1), Throws.Nothing);
        });
    }
}
