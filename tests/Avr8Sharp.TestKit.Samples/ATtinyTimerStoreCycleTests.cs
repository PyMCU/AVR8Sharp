using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// "The internal data SRAM access is performed in two clkCPU cycles" (Data Memory Access Times: ATtiny84 5.3.1, ATtiny85
/// 5.2.3, ATtiny13A 5.2.3, Figure "On-chip Data SRAM Access Cycles"): a store writes in its second cycle and a load reads
/// in its second, OUT and IN in their only one. Every timer register of the ATtinies is in the I/O space, so a program
/// that writes a register by OUT and one that writes the same value by STS one cycle earlier make their writes on the
/// same cycle and must then behave alike, cycle for cycle: the count read back after every instruction, the flags, the
/// interrupts taken and the pin edges. The same for IN against LDS. Pinned for Timer/Counter0 of the ATtiny84, ATtiny85 and
/// ATtiny13A, Timer/Counter1 of the ATtiny84 and the ATtiny85's Timer/Counter1, a model of its own with its
/// synchronisation registers.
/// </summary>
[TestFixture]
public class ATtinyTimerStoreCycleTests
{
    public sealed record Register(string Name, int Io, int Value);

    // A timer of a preset: its registers, the setup that starts it (pairs of I/O address and value, in order), the
    // counter and flag registers logged, and how to build the preset
    public sealed record Timer(string Name, Func<AvrTestSimulation> New, int Vectors, (int Io, int Value)[] Setup,
        Register[] Registers, int Tcnt, int Tifr, GpioPort[] Ports);

    private static (string Name, Func<AvrTestSimulation> New, int Vectors) T84 = ("ATtiny84", () => ATtinyX4Simulation.ATtiny84(), 17);
    private static (string Name, Func<AvrTestSimulation> New, int Vectors) T85 = ("ATtiny85", () => new ATtiny85Simulation(), 15);
    private static (string Name, Func<AvrTestSimulation> New, int Vectors) T13 = ("ATtiny13A", () => new ATtiny13Simulation(), 10);

    // name, preset, families of setups, registers, TCNT and TIFR data addresses
    public static IEnumerable<TestCaseData> Cases()
    {
        // Timer/Counter0 of the three: TCCR0A, TCCR0B, TCNT0, OCR0A, OCR0B, TIMSK, TIFR, GTCCR by I/O address
        var t0 = new[] {
            (T84, new[] { 0x30, 0x33, 0x32, 0x36, 0x3c, 0x39, 0x38, 0x23 }, 0x17, 0x1a),
            (T85, new[] { 0x2a, 0x33, 0x32, 0x29, 0x28, 0x39, 0x38, 0x2c }, 0x17, 0),
            (T13, new[] { 0x2f, 0x33, 0x32, 0x36, 0x29, 0x39, 0x38, 0x28 }, 0x17, 0),
        };
        var t0Families = new (string Name, int A, int B, int OcrA, int OcrB)[] {
            ("Normal", 0x00, 0x01, 0x01, 0x04), ("Ctc", 0x42, 0x01, 0x03, 0x01), ("FastPwm", 0xa3, 0x01, 0x01, 0x04),
            ("PhaseCorrect", 0xa1, 0x01, 0xfd, 0x02), ("FastPwmOcrTop", 0x23, 0x09, 0x05, 0x02), ("NormalClk8", 0x00, 0x02, 0xfb, 0xfc),
        };
        foreach (var (chip, io, ddrb, ddra) in t0)
        foreach (var f in t0Families)
        {
            var setup = new List<(int, int)> { (ddrb, 0xff) };
            if (ddra != 0) setup.Add((ddra, 0xff));
            setup.AddRange([(io[3], f.OcrA), (io[4], f.OcrB), (io[0], f.A), (io[2], 0xfa), (io[5], 0x07), (io[1], f.B)]);
            // On the ATtiny85 TIMSK and TIFR hold Timer/Counter1's bits too; Timer/Counter0's are OCIE0A, OCIE0B, TOIE0
            if (chip.Name == "ATtiny85") setup[^2] = (io[5], 0x1a);
            var registers = new[] {
                new Register("TCCR0A", io[0], f.A ^ 0xc0), new Register("TCCR0B", io[1], (f.B & ~7) | ((f.B & 7) == 1 ? 2 : 1)),
                new Register("TCNT0", io[2], 0xf0), new Register("OCR0A", io[3], 0x20), new Register("OCR0B", io[4], 0x30),
                new Register("TIMSK", io[5], 0x00), new Register("TIFR", io[6], 0xff), new Register("GTCCR", io[7], 0x01),
            };
            foreach (var r in registers)
                yield return new TestCaseData(chip.Name, chip.Vectors, setup.ToArray(), r.Io, r.Value, io[2] + 0x20, io[6] + 0x20)
                    .SetName($"{chip.Name}_Timer0_{f.Name}_{r.Name}");
        }

        // Timer/Counter1 of the ATtiny84: TCCR1A 0x2F, TCCR1B 0x2E, TCNT1 0x2C, OCR1A 0x2A, OCR1B 0x28, ICR1 0x24, TIMSK1 0x0C,
        // TIFR1 0x0B, GTCCR 0x23; the high bytes are 0 through TEMP, TCNT1 starts at 0x00FA
        var t1Families = new (string Name, int A, int B, int OcrA, int OcrB)[] {
            ("Normal", 0x00, 0x01, 0x01, 0x04), ("Ctc", 0x40, 0x09, 0x03, 0x01), ("FastPwm8", 0xa1, 0x09, 0x01, 0x04),
            ("PhaseCorrect8", 0xa1, 0x01, 0xfd, 0x02), ("NormalClk8", 0x00, 0x02, 0xfb, 0xfc),
        };
        foreach (var f in t1Families)
        {
            var setup = new (int, int)[] { (0x1a, 0xff), (0x2a, f.OcrA), (0x28, f.OcrB), (0x2f, f.A), (0x2c, 0xfa), (0x0c, 0x27), (0x2e, f.B) };
            var registers = new[] {
                new Register("TCCR1A", 0x2f, f.A ^ 0xc0), new Register("TCCR1B", 0x2e, (f.B & ~7) | ((f.B & 7) == 1 ? 2 : 1)),
                new Register("TCNT1L", 0x2c, 0xf0), new Register("OCR1AL", 0x2a, 0x20), new Register("OCR1BL", 0x28, 0x30),
                new Register("ICR1L", 0x24, 0x40), new Register("TIMSK1", 0x0c, 0x00), new Register("TIFR1", 0x0b, 0xff),
                new Register("GTCCR", 0x23, 0x01),
            };
            foreach (var r in registers)
                yield return new TestCaseData("ATtiny84", 17, setup, r.Io, r.Value, 0x4c, 0x2b)
                    .SetName($"ATtiny84_Timer1_{f.Name}_{r.Name}");
        }
    }

    // Timer/Counter1 of the ATtiny85 (its own model, with its synchronisation registers): TCCR1 0x30, GTCCR 0x2C, TCNT1
    // 0x2F, OCR1A 0x2E, OCR1B 0x2B, OCR1C 0x2D, TIMSK 0x39, TIFR 0x38, PLLCSR 0x27
    public static IEnumerable<TestCaseData> Tiny85Timer1Cases()
    {
        var families = new (string Name, int Tccr1, int OcrA, int OcrB, int OcrC)[] {
            ("Normal", 0x01, 0x01, 0x04, 0xff), ("Ctc1", 0x81, 0x03, 0x01, 0x03), ("Pwm1A", 0x61, 0x02, 0x04, 0x05),
            ("NormalClk8", 0x04, 0xfb, 0xfc, 0xff),
        };
        foreach (var f in families)
        {
            var setup = new (int, int)[] { (0x17, 0xff), (0x2e, f.OcrA), (0x2b, f.OcrB), (0x2d, f.OcrC), (0x2f, 0xfa), (0x39, 0x64), (0x30, f.Tccr1) };
            var registers = new[] {
                new Register("TCCR1", 0x30, f.Tccr1 ^ 0x30), new Register("GTCCR", 0x2c, 0x02), new Register("TCNT1", 0x2f, 0xf0),
                new Register("OCR1A", 0x2e, 0x20), new Register("OCR1B", 0x2b, 0x30), new Register("OCR1C", 0x2d, 0x08),
                new Register("TIMSK", 0x39, 0x00), new Register("TIFR", 0x38, 0xff), new Register("PLLCSR", 0x27, 0x02),
            };
            foreach (var r in registers)
                yield return new TestCaseData("ATtiny85", 15, setup, r.Io, r.Value, 0x4f, 0x58).SetName($"ATtiny85_Timer1_{f.Name}_{r.Name}");
        }
    }

    [TestCaseSource(nameof(Tiny85Timer1Cases))]
    public void OutAndStsOneCycleEarlierBehaveAlikeOnTheAttiny85Timer1(string chip, int vectors, (int Io, int Value)[] setup, int io,
        int value, int tcnt, int tifr) => OutAndStsOneCycleEarlierBehaveAlike(chip, vectors, setup, io, value, tcnt, tifr);

    private const int Mark = 0x70;   // a byte of SRAM the program sets once the pair is over, on every preset

    private static string Program(int vectors, (int Io, int Value)[] setup, int phase, string pair, int value)
    {
        var source = new System.Text.StringBuilder("        rjmp main\n");
        for (var vector = 1; vector < vectors; vector++) source.Append($".org {vector * 2}\n        reti\n");
        source.Append("main:   ldi r18, 0x5a\n");
        foreach (var (io, v) in setup) source.Append($"        ldi r16, {v}\n        out 0x{io:x2}, r16\n");
        source.Append($"        ldi r16, {value}\n");
        for (var i = 0; i < phase; i++) source.Append("        nop\n");
        source.Append(pair);
        source.Append($"        sts 0x{Mark:x2}, r18\n        sei\n");
        for (var i = 0; i < 300; i++) source.Append("        nop\n");
        source.Append("hang:   rjmp hang\n");
        return source.ToString();
    }

    private static List<string> Run(Func<AvrTestSimulation> create, string source, int tcnt, int tifr)
    {
        var sim = create();
        sim.WithAsm(source);
        var log = new List<string>();
        var logging = false;
        foreach (var port in sim switch { ATtinyX4Simulation x => new[] { x.PortA, x.PortB }, ATtiny85Simulation t => [t.PortB],
                     ATtiny13Simulation t => [t.PortB], _ => [] })
            port.AddListener((v, _) => { if (logging) log.Add($"{sim.Cpu.Cycles} port {v:X2}"); });
        while (sim.Cpu.Cycles < 400)
        {
            var pc = sim.Cpu.Pc;
            sim.RunCycles(1);
            if (!logging) { logging = sim.Data[Mark] == 0x5a; continue; }
            log.Add($"{sim.Cpu.Cycles} TCNT {sim.Cpu.ReadData((ushort)tcnt):X2} TIFR {sim.Data[tifr]:X2} r17 {sim.Data[17]:X2} pc {sim.Cpu.Pc}");
        }
        return log;
    }

    [TestCaseSource(nameof(Cases))]
    public void OutAndStsOneCycleEarlierBehaveAlike(string chip, int vectors, (int Io, int Value)[] setup, int io, int value, int tcnt, int tifr)
    {
        var create = chip switch {
            "ATtiny84" => T84.New, "ATtiny85" => T85.New, _ => T13.New,
        };
        for (var phase = 0; phase < 9; phase++)
        {
            var viaOut = Run(create, Program(vectors, setup, phase, $"        nop\n        out 0x{io:x2}, r16\n", value), tcnt, tifr);
            var viaSts = Run(create, Program(vectors, setup, phase, $"        sts 0x{io + 0x20:x2}, r16\n", value), tcnt, tifr);
            Assert.That(viaSts, Is.EqualTo(viaOut), $"write, phase {phase}");
            var viaIn = Run(create, Program(vectors, setup, phase, $"        nop\n        in r17, 0x{io:x2}\n", value), tcnt, tifr);
            var viaLds = Run(create, Program(vectors, setup, phase, $"        lds r17, 0x{io + 0x20:x2}\n", value), tcnt, tifr);
            Assert.That(viaLds, Is.EqualTo(viaIn), $"read, phase {phase}");
        }
    }
}
