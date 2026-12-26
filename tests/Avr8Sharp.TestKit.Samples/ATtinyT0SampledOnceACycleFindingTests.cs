using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) 12.3 and ATtiny25/45/85 (2586Q) 11.3.3: "The T0 pin is sampled once every
/// system clock cycle by the pin synchronization logic. The synchronized (sampled) signal is then passed through the
/// edge detector." A pulse on T0 that starts and ends between two samples is never in the synchroniser, so the edge
/// detector sees no edge (and two pulses within one cycle give at most one).
/// </summary>
public abstract class ATtinyT0SampledOnceACycleFinding
{
    const ushort TCCR0B = 0x53, TCNT0 = 0x52;
    protected abstract AvrTestSimulation New();
    // T0: PB2 on the ATtiny13A and ATtiny85 (DDRB, PORTB), PA3 on the ATtiny84 (DDRA, PORTA)
    protected virtual ushort Ddr => 0x37;
    protected virtual ushort Port => 0x38;
    protected virtual int T0 => 4;

    [TestCase(1, 0)]
    [TestCase(2, 0)]
    [Description("12.3 / 11.3.3: \"The T0 pin is sampled once every system clock cycle\": T0 driven high and back low within " +
                 "one cycle (no sample sees the high level), once or twice, with CS0 = 7: no count")]
    public void PulseBetweenTwoSamplesIsNotCounted(int pulses, int counts)
    {
        var s = New();
        s.Cpu.WriteData(Ddr, (byte)T0);
        s.Cpu.WriteData(TCCR0B, 7);
        s.RunCycles(5);
        for (var i = 0; i < pulses; i++) { s.Cpu.WriteData(Port, (byte)T0); s.Cpu.WriteData(Port, 0); }
        s.RunCycles(10);
        Assert.That(s.Cpu.ReadData(TCNT0), Is.EqualTo(counts));
    }
}

[TestFixture]
public class ATtiny13T0SampledOnceACycleFindingTests : ATtinyT0SampledOnceACycleFinding
{
    protected override AvrTestSimulation New() => new ATtiny13Simulation();
}

[TestFixture]
public class ATtiny85T0SampledOnceACycleFindingTests : ATtinyT0SampledOnceACycleFinding
{
    protected override AvrTestSimulation New() => new ATtiny85Simulation();
}

/// <summary>ATtiny24/44/84 (8006K) 13.2: "The Tn pin is sampled once every system clock cycle by the pin synchronization logic."</summary>
[TestFixture]
public class ATtiny84T0SampledOnceACycleFindingTests : ATtinyT0SampledOnceACycleFinding
{
    protected override AvrTestSimulation New() => ATtinyX4Simulation.ATtiny84();
    protected override ushort Ddr => 0x3A;
    protected override ushort Port => 0x3B;
    protected override int T0 => 8;
}
