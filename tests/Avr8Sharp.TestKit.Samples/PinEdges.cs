using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>Records the cycle of every level change of one pin, for rates and duty cycles measured in simulated time.</summary>
internal sealed class PinEdges
{
    private readonly List<(ulong Cycle, bool High)> _edges = new();

    public PinEdges(AvrTestSimulation sim, GpioPort port, int pin)
    {
        var mask = 1 << pin;
        port.AddListener((value, old) =>
        {
            if (((value ^ old) & mask) != 0) _edges.Add((sim.Cpu.Cycles, (value & mask) != 0));
        });
    }

    public IReadOnlyList<(ulong Cycle, bool High)> Edges => _edges;

    /// <summary>Cycles of the rising edges.</summary>
    public List<ulong> Rises => _edges.Where(e => e.High).Select(e => e.Cycle).ToList();

    /// <summary>Cycles between consecutive rising edges recorded after <paramref name="from"/>.</summary>
    public List<long> Periods(ulong from = 0)
    {
        var rises = Rises.Where(c => c >= from).ToList();
        return rises.Zip(rises.Skip(1), (a, b) => (long)(b - a)).ToList();
    }

    /// <summary>Cycles between consecutive edges of either direction recorded after <paramref name="from"/>.</summary>
    public List<long> Intervals(ulong from = 0)
    {
        var cycles = _edges.Where(e => e.Cycle >= from).Select(e => e.Cycle).ToList();
        return cycles.Zip(cycles.Skip(1), (a, b) => (long)(b - a)).ToList();
    }

    /// <summary>The fraction of the cycles from the first rising edge after <paramref name="from"/> to the last one that the pin was high.</summary>
    public double Duty(ulong from)
    {
        var edges = _edges.SkipWhile(e => e.Cycle < from || !e.High).ToList();
        var lastRise = edges.FindLastIndex(e => e.High);
        ulong high = 0;
        for (var i = 0; i < lastRise; i++)
            if (edges[i].High) high += edges[i + 1].Cycle - edges[i].Cycle;
        return (double)high / (edges[lastRise].Cycle - edges[0].Cycle);
    }
}
