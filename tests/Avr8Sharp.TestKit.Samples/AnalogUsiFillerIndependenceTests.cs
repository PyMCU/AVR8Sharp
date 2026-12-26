using System.Text;
using AVR8Sharp.Core;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// What the ADC, the analog comparator and the USI do is a function of their own clocks, of the cycles their registers are
/// written in and of the cycles their pins and inputs change in, not of the instructions that run meanwhile. A clock event
/// is served after the instruction that was running when it fell due (up to three cycles late after RET, more after an
/// interrupt entry), so each scenario is run with the same register writes on the same cycles, the same edges and voltages
/// from outside dated on the same cycles, and filler of each kind between and after the writes: NOPs, RJMP .+0, LPM,
/// RCALL and RET, interrupt entries and RETI, a load and a store of a register, SLEEP in idle and in ADC noise reduction.
/// Every dated event (the ADC's sample-and-hold as ReadChannelVolts sees it, every interrupt flag with the result or the
/// captured count it comes with, every pin edge) must be the same for every filler.
/// </summary>
[TestFixture]
public class AnalogUsiFillerIndependenceTests
{
    const int Gap = 84; // cycles between two writes: a whole number of every filler's unit (1, 2, 3, 7)
    const ulong End = 3000;

    enum Chip { Uno, Tiny85 }

    static readonly string[] Plain = ["nop", "rjmp", "lpm", "rcall", "load", "store", "interrupt"];
    static readonly string[] WithIdle = [.. Plain, "idle"];
    static readonly string[] WithSleeps = [.. Plain, "idle", "adcnr"];

    static string Unit(string filler, Chip chip, ref int label) => filler switch
    {
        "rjmp" => $"rjmp f{label}\nf{label++}:\n",
        "lpm" => "lpm\n",
        "rcall" => "rcall sub\n",
        "load" => chip == Chip.Uno ? "lds r0, 0x3e\n" : "lds r0, 0x31\n",   // GPIOR0
        "store" => chip == Chip.Uno ? "sts 0x3e, r0\n" : "sts 0x31, r0\n",
        _ => "nop\n",
    };

    static int UnitCycles(string filler) => filler switch { "rjmp" or "load" or "store" => 2, "lpm" => 3, "rcall" => 7, _ => 1 };

    static string Fill(string filler, Chip chip, int cycles, ref int label)
    {
        var sb = new StringBuilder();
        var deterministic = filler is not ("interrupt" or "idle" or "adcnr");
        var unit = deterministic ? UnitCycles(filler) : 1;
        Assert.That(cycles % unit, Is.Zero);
        for (var i = 0; i < cycles / unit; i++) sb.Append(Unit(deterministic ? filler : "nop", chip, ref label));
        return sb.ToString();
    }

    // The writes (each "register, value", STS) with the gap filler between them, then the filler for good
    static string Program(Chip chip, string filler, (int Address, int Value)[] writes)
    {
        var label = 0;
        var sb = new StringBuilder("rjmp main\n");
        var vectors = chip == Chip.Uno ? 51 : 14;
        for (var i = 0; i < vectors; i++) sb.Append("reti\n");
        sb.Append("sub: ret\nmain:\n");
        foreach (var (address, value) in writes)
        {
            sb.Append($"ldi r16, {value}\nsts {address}, r16\n");
            sb.Append(Fill(filler, chip, Gap, ref label));
        }

        switch (filler)
        {
            case "interrupt":
                // A compare interrupt every few cycles, its routine a RETI, on a timer none of the scenarios uses
                sb.Append(chip == Chip.Uno
                    ? "ldi r16, 2\nsts 0xb0, r16\nldi r16, 6\nsts 0xb3, r16\nldi r16, 2\nsts 0x70, r16\nldi r16, 1\nsts 0xb1, r16\n"
                    : "ldi r16, 6\nsts 0x4d, r16\nldi r16, 3\nsts 0x4e, r16\nldi r16, 0x40\nsts 0x59, r16\nldi r16, 0x81\nsts 0x50, r16\n");
                sb.Append("sei\nloop:\n");
                for (var i = 0; i < 500; i++) sb.Append("nop\n");
                sb.Append("rjmp loop\n");
                break;
            case "idle" or "adcnr":
                var mode = chip == Chip.Uno ? (filler == "idle" ? "0x01" : "0x03") : (filler == "idle" ? "0x20" : "0x28");
                sb.Append($"ldi r16, {mode}\nsts {(chip == Chip.Uno ? "0x53" : "0x55")}, r16\nloop: sleep\nrjmp loop\n");
                break;
            default:
                sb.Append("loop:\n");
                sb.Append(Fill(filler, chip, UnitCycles(filler) * (chip == Chip.Uno ? 1000 : 300), ref label));
                sb.Append("rjmp loop\n");
                break;
        }

        return sb.ToString();
    }

    // The cycle the write of the i-th entry lands on: RJMP, then LDI and STS and the gap for each
    static ulong WriteCycle(int i) => 5 + (ulong)(i * (Gap + 3));

    sealed class Run
    {
        public readonly List<string> Trace = [];
        public Cpu Cpu = null!;
        public AvrTestSimulation Sim = null!;
        public int Writes;

        public void Flags(Func<InterruptConfig, string?> extra)
        {
            Cpu.InterruptFlagRaised += flag =>
            {
                // The interrupt filler's own timer (Timer/Counter2 on the Uno, Timer/Counter1 on the ATtiny85)
                if (flag.FlagRegister == 0x37 || flag.FlagRegister == 0x58 && flag.FlagMask == 0x40) return;
                Trace.Add($"flag {flag.FlagRegister:x2}/{flag.FlagMask:x2} at {Cpu.EventCycle} {extra(flag)}");
                // Cleared at once, so that each rising edge of the flag is seen (and triggers the ADC again)
                Cpu.Mmio.Data[flag.FlagRegister] &= (byte)~flag.FlagMask;
            };
        }

        public List<string> Until(ulong end) => Trace.Where(e => ulong.Parse(e.Split(" at ")[1].Split(' ')[0]) < end).ToList();
    }

    static Run Uno(string filler, (int, int)[] writes, Action<Run>? before = null, bool fixedVolts = false)
    {
        var uno = new ArduinoUnoSimulation();
        var run = new Run { Cpu = uno.Cpu, Sim = uno };
        uno.Adc.ReadChannelVolts = channel =>
        {
            run.Trace.Add($"sample {channel} at {run.Cpu.EventCycle}");
            // The result tells the sample's cycle, unless it is dated from a timer's event
            return fixedVolts ? 2.0 : (run.Cpu.EventCycle % 997) / 200.0;
        };
        run.Flags(flag => flag.FlagRegister switch
        {
            0x7a => $"adc {run.Cpu.Mmio.Data[0x78] | run.Cpu.Mmio.Data[0x79] << 8}",
            0x36 when flag.FlagMask == 0x20 => $"icr1 {run.Cpu.Mmio.Data[0x86] | run.Cpu.Mmio.Data[0x87] << 8}",
            _ => null,
        });
        before?.Invoke(run);
        run.Writes = writes.Length;
        uno.WithAsm(Program(Chip.Uno, filler, writes));
        uno.RunCycles((long)End);
        return run;
    }

    static ulong Date(string entry) => ulong.Parse(entry.Split(" at ")[1].Split(' ')[0]);

    // The events of a timer (its flags, its captured count) belong to Timer.cs, whose dates do not yet hold under every
    // filler: with `timer` they are taken as given (Timer.Drop) and each other event is dated from the last of the flags
    // that clock or trigger the peripheral (Timer.Trigger)
    enum Timer { None, Drop, Trigger }

    // The timers' dates hold under every filler: every event is compared as it is
    const bool Strict = true;

    static List<string> View(Run run, ulong end, Func<string, Timer>? timer)
    {
        var trace = run.Until(end);
        if (Strict || timer == null) return trace;
        var view = new List<string>();
        ulong anchor = 0;
        var count = 0;
        var write = 0;
        foreach (var entry in trace)
        {
            // A write is a trigger too: what it starts is dated from it
            for (; write < run.Writes && WriteCycle(write) <= Date(entry); write++)
            {
                anchor = Math.Max(anchor, WriteCycle(write));
                count++;
            }

            var kind = timer(entry);
            if (kind == Timer.Drop) continue;
            if (kind == Timer.Trigger)
            {
                anchor = Date(entry);
                count++;
                continue;
            }

            var parts = entry.Split(" at ");
            var rest = parts[1].Contains(' ') ? parts[1][parts[1].IndexOf(' ')..] : "";
            view.Add($"{parts[0]} {(long)Date(entry) - (long)anchor:+0;-0} after timer event {count}{rest}");
        }

        return view;
    }

    static void Same(Func<string, Run> scenario, string[] fillers, Func<string, Timer>? timer = null, ulong end = End - 20)
    {
        var reference = View(scenario("nop"), end, timer);
        Assert.That(reference, Is.Not.Empty);
        Assert.Multiple(() =>
        {
            foreach (var filler in fillers.Skip(1))
                Assert.That(View(scenario(filler), end, timer), Is.EqualTo(reference), filler);
        });
    }

    static Func<string, Timer> TimerFlags(string trigger, params string[] timers) =>
        entry => entry.StartsWith(trigger) ? Timer.Trigger : timers.Any(entry.StartsWith) ? Timer.Drop : Timer.None;

    const int ADMUX = 0x7c, ADCSRA = 0x7a, ADCSRB = 0x7b;

    [Test(Description = "A single conversion (ADSC at clk/4): its sample-and-hold, its ADIF and its result")]
    public void Single_Conversion() =>
        Same(f => Uno(f, [(ADMUX, 0x40), (ADCSRA, 0xc2)]), WithSleeps);

    [TestCase(2)]
    [TestCase(4)]
    [Test(Description = "A free running series: every sample-and-hold, every ADIF and every result")]
    public void Free_Running(int prescaler) =>
        Same(f => Uno(f, [(ADMUX, 0x40), (ADCSRB, 0), (ADCSRA, 0xe0 | (prescaler == 2 ? 1 : 2))]), WithSleeps);

    static readonly (int Address, int Value)[] Timer0Ctc = [(0x44, 0x02), (0x47, 99), (0x45, 0x01)];        // compare every 100
    static readonly (int Address, int Value)[] Timer0Normal = [(0x45, 0x01)];                               // overflow every 256
    static readonly (int Address, int Value)[] Timer1Ctc = [(0x89, 0), (0x88, 119), (0x8b, 0), (0x8a, 59), (0x81, 0x09)];
    static readonly (int Address, int Value)[] Timer1Pwm = [(0x80, 0x02), (0x81, 0x18), (0x87, 0), (0x86, 109), (0x81, 0x19)];

    [TestCase(1, TestName = "Auto_Trigger_Analog_Comparator")]
    [TestCase(2, TestName = "Auto_Trigger_INT0")]
    [TestCase(3, TestName = "Auto_Trigger_Timer0_Compare_A")]
    [TestCase(4, TestName = "Auto_Trigger_Timer0_Overflow")]
    [TestCase(5, TestName = "Auto_Trigger_Timer1_Compare_B")]
    [TestCase(6, TestName = "Auto_Trigger_Timer1_Overflow")]
    [TestCase(7, TestName = "Auto_Trigger_Timer1_Capture")]
    [Test(Description = "Auto triggered conversions at clk/2 from each source of ADTS: every trigger flag, sample-and-hold, ADIF and result")]
    public void Auto_Trigger(int adts)
    {
        (int, int)[] source = adts switch
        {
            2 => [(0x69, 0x03)],     // INT0 on a rising edge
            3 => Timer0Ctc,
            4 => Timer0Normal,
            5 => Timer1Ctc,
            6 => Timer1Pwm,
            7 => [(0x81, 0x41)],     // ICES1, clk/1
            _ => [],
        };
        (int, int)[] writes = [(ADMUX, 0x40), .. source, (ADCSRB, adts), (ADCSRA, 0xa1)];
        Same(f => Uno(f, writes, run =>
        {
            var uno = (ArduinoUnoSimulation)run.Sim;
            // Edges from outside on cycles of their own, odd and even, a few cycles apart and far apart
            ulong[] edges = [701, 713, 760, 1003, 1010, 1302, 1361, 1700, 1705, 2101, 2160, 2403, 2501];
            for (var i = 0; i < edges.Length; i++)
            {
                var high = i % 2 == 0;
                var at = edges[i];
                switch (adts)
                {
                    case 1:
                        uno.Comparator.Ain1Volts = 2.5;
                        run.Cpu.ScheduleClockEvent(() =>
                        {
                            uno.Comparator.Ain0Volts = high ? 3.0 : 2.0;
                            uno.Comparator.Update();
                        }, (int)at);
                        break;
                    case 2:
                        uno.PortD.SetPinValue(2, high, at);
                        break;
                    case 7:
                        uno.PortB.SetPinValue(0, high, at);
                        break;
                }
            }
        }, fixedVolts: !Strict && adts >= 3), Plain, adts switch
        {
            3 => TimerFlags("flag 35/02", "flag 35/", "flag 36/"),
            4 => TimerFlags("flag 35/01", "flag 35/", "flag 36/"),
            5 => TimerFlags("flag 36/04", "flag 35/", "flag 36/"),
            6 => TimerFlags("flag 36/01", "flag 35/", "flag 36/"),
            7 => TimerFlags("flag 36/20", "flag 35/", "flag 36/"),
            _ => null,
        });
    }

    [Test(Description = "The comparator: ACI (on toggle) after every change of AIN0, a short pulse among them, and the input capture of Timer/Counter1 it drives (ACIC)")]
    public void Comparator_Output_Interrupt_And_Capture() =>
        Same(f => Uno(f, [(0x81, 0x01), (0x50, 0x04)], run =>
        {
            var uno = (ArduinoUnoSimulation)run.Sim;
            uno.Comparator.Ain1Volts = 2.5;
            uno.Comparator.Ain0Volts = 2.0;
            ulong[] changes = [601, 602, 640, 703, 705, 900, 1001, 1003, 1250, 1499, 1500, 1501, 2000, 2333];
            for (var i = 0; i < changes.Length; i++)
            {
                var high = i % 2 == 0;
                run.Cpu.ScheduleClockEvent(() =>
                {
                    uno.Comparator.Ain0Volts = high ? 3.0 : 2.0;
                    uno.Comparator.Update();
                }, (int)changes[i]);
            }
        }), WithIdle, entry => entry.StartsWith("flag 36/") ? Timer.Drop : Timer.None);

    // ATtiny85 USI: three-wire mode, DO on PB1 (output), USCK on PB2
    static Run Tiny85(string filler, (int, int)[] writes, ulong[] usck)
    {
        var tiny = new ATtiny85Simulation();
        var run = new Run { Cpu = tiny.Cpu, Sim = tiny };
        run.Flags(flag => flag.FlagRegister == 0x2e ? $"usidr {run.Cpu.Mmio.Data[0x2f]}" : null);
        var last = -1;
        tiny.PortB.AddListener((value, _) =>
        {
            var level = value >> 1 & 1;
            if (level == last) return;
            last = level;
            run.Trace.Add($"do {level} at {run.Cpu.EventCycle}");
        });
        for (var i = 0; i < usck.Length; i++) tiny.PortB.SetPinValue(2, i % 2 == 0, usck[i]);
        run.Writes = writes.Length;
        tiny.WithAsm(Program(Chip.Tiny85, filler, writes));
        tiny.RunCycles((long)End);
        return run;
    }

    const int USIDR = 0x2f, USISR = 0x2e, USICR = 0x2d, DDRB = 0x37;

    static ulong[] Usck()
    {
        var edges = new List<ulong>();
        for (ulong t = 600; t < 2700; t += 37) edges.Add(t + t % 3);
        return [.. edges];
    }

    [TestCase(0x18, TestName = "Usi_External_Positive_Edge")]
    [TestCase(0x1c, TestName = "Usi_External_Negative_Edge")]
    [Test(Description = "The USI on USCK edges from outside: every DO edge, USIOIF and the data register at each overflow")]
    public void Usi_External_Clock(int usicr) =>
        Same(f => Tiny85(f, [(DDRB, 0x02), (USIDR, 0xa5), (USICR, usicr)], Usck()), WithIdle);

    [Test(Description = "The USI clocked by Timer/Counter0's compare match: every DO edge, USIOIF and the data register at each overflow")]
    public void Usi_Timer0_Compare() =>
        Same(f => Tiny85(f, [(DDRB, 0x02), (USIDR, 0xa5), (0x4a, 0x02), (0x49, 29), (0x53, 0x01), (USICR, 0x14)], []), WithIdle, TimerFlags("flag 58/10", "flag 58/"));

    [Test(Description = "The USI under software strobes, USICLK (shift and count) and USITC with an external clock (count): every DO edge, USIOIF and the data register")]
    public void Usi_Software_Strobes()
    {
        var writes = new List<(int, int)> { (DDRB, 0x06), (USIDR, 0xa5), (USICR, 0x10) };
        for (var i = 0; i < 9; i++) writes.Add((USICR, 0x12));                // USICLK: shift and count
        writes.Add((USICR, 0x1a));                                           // external clock, USICLK set
        for (var i = 0; i < 9; i++) writes.Add((USICR, 0x1b));                // USITC: toggles USCK, the counter counts
        Same(f => Tiny85(f, [.. writes], []), WithIdle);
    }
}
