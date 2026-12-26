using System.Text;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATtiny25/45/85 Timer/Counter1 against the datasheet, and the record of its observable
/// behaviour (the cycle of every flag, interrupt and pin edge) over a spread of configurations.
/// </summary>
[TestFixture]
public class TimerAttinyFidelity : AvrTestBase
{
    const int PINB = 0x36;
    const int DDRB = 0x37;
    const int PORTB = 0x38;

    const int TCCR1 = 0x50;
    const int GTCCR = 0x4c;
    const int TCNT1 = 0x4f;
    const int OCR1A = 0x4e;
    const int OCR1B = 0x4b;
    const int OCR1C = 0x4d;
    const int TIFR = 0x58;
    const int TIMSK = 0x59;

    const int TC1Flags = (1 << 6) | (1 << 5) | (1 << 2);

    const int CTC1 = 1 << 7;
    const int PWM1A = 1 << 6;
    const int COM1A1 = 1 << 5;
    const int COM1A0 = 1 << 4;
    const int PWM1B = 1 << 6;
    const int COM1B1 = 1 << 5;
    const int COM1B0 = 1 << 4;

    private GpioPort _portB = null!;
    private AttinyTimer1Peripheral _timer = null!;

    protected override int FlashByteCount => 0x1000;

    protected override void SetupPeripherals()
    {
        _portB = new GpioPort(Cpu, new GpioPortConfig(pin: PINB, ddr: DDRB, port: PORTB));
        _timer = new AttinyTimer1Peripheral(Cpu);
    }

    // ── Record of flags, interrupts and pins ──────────────────────────────────

    public record RecordCase(string Mode, int Cs, int OcrC, int OcrA, int OcrB, int Step)
    {
        public override string ToString() => $"{Mode} CS={Cs} C={OcrC} A={OcrA} B={OcrB} step={Step}";
    }

    private static IEnumerable<RecordCase> RecordCases()
    {
        string[] modes = ["Normal", "CTC1", "PWM1A", "PWM1B", "PWM1A+PWM1B"];
        int[][] ocrs = [[255, 0, 128], [99, 25, 99], [9, 9, 0], [99, 150, 1]];
        foreach (var mode in modes)
        foreach (var cs in new[] { 1, 3 })
        foreach (var o in ocrs)
        foreach (var step in new[] { 1, 3 })
        {
            yield return new RecordCase(mode, cs, o[0], o[1], o[2], step);
        }
    }

    /// <summary>
    /// Runs one configuration for 3000 cycles and writes down, cycle by cycle, every TC1 flag
    /// that sets (then clears it), every interrupt taken, every change on port B and, every
    /// seventh step, TCNT1. With step 3 the interrupts are enabled and the CPU moves three
    /// cycles between ticks, so counts that span several timer clocks are covered.
    /// </summary>
    private string Record(RecordCase c)
    {
        var log = new StringBuilder();
        var pwmA = c.Mode.Contains("PWM1A");
        var pwmB = c.Mode.Contains("PWM1B");
        var pwm = pwmA || pwmB;
        Cpu.WriteData(DDRB, 0x1f);
        Cpu.WriteData(OCR1C, (byte)c.OcrC);
        Cpu.WriteData(OCR1A, (byte)c.OcrA);
        Cpu.WriteData(OCR1B, (byte)c.OcrB);
        var comA = pwm ? COM1A1 : COM1A0;
        var comB = pwm ? COM1B1 | COM1B0 : COM1B1;
        Cpu.WriteData(GTCCR, (byte)((pwmB ? PWM1B : 0) | comB));
        Cpu.WriteData(TCCR1, (byte)((c.Mode == "CTC1" ? CTC1 : 0) | (pwmA ? PWM1A : 0) | comA | c.Cs));
        if (c.Step > 1)
        {
            Cpu.WriteData(TIMSK, TC1Flags);
            Cpu.Mmio.Data[SREG] = 0x80;
        }

        Cpu.Cycles = 1;
        Cpu.Tick();
        var pins = Cpu.Mmio.Data[PINB];
        log.Append($"start pins={pins:x2};");
        var steps = 0;
        // Per TIFR bit, the cycle from which the clear this loop wrote reads back
        var clearing = new ulong[8];
        while (Cpu.Cycles < 3000)
        {
            Cpu.Cycles += (ulong)c.Step;
            Cpu.Tick();
            if (c.Step > 1 && (Cpu.Mmio.Data[SREG] & 0x80) == 0)
            {
                log.Append($"{Cpu.Cycles}:int{Cpu.Pc};");
                Cpu.Pc = 0;
                Cpu.Mmio.Data[SREG] = 0x80;
                Cpu.Mmio.Data[SP] = 0xff;
                Cpu.Mmio.Data[SPH] = 0x10;
            }

            // "The read back values are delayed for the Timer/Counter1 (TCNT1) register and flags (OCF1A, OCF1B, and
            // TOV1), because of the input and output synchronization" (12.2): a flag this loop clears reads set until
            // the clear has come through, four cycles after the write on CK as a TCNT1 write does. It is not logged
            // again before then, so the log keeps the cycle at which each flag first appears
            var flags = Cpu.Mmio.Data[TIFR] & TC1Flags & ~ClearingFlags(clearing, Cpu.Cycles);
            if (flags != 0)
            {
                log.Append($"{Cpu.Cycles}:f{flags:x2};");
                Cpu.WriteData(TIFR, (byte)flags);
                for (var bit = 0; bit < 8; bit++)
                {
                    if ((flags & (1 << bit)) != 0) clearing[bit] = Cpu.Cycles + 4;
                }
            }

            if (Cpu.Mmio.Data[PINB] != pins)
            {
                pins = Cpu.Mmio.Data[PINB];
                log.Append($"{Cpu.Cycles}:p{pins:x2};");
            }

            if (++steps % 7 == 0)
            {
                log.Append($"{Cpu.Cycles}:t{Cpu.ReadData(TCNT1)};");
            }
        }

        return log.ToString();
    }

    private static int ClearingFlags(ulong[] clearing, ulong now)
    {
        var mask = 0;
        for (var bit = 0; bit < 8; bit++)
        {
            if (clearing[bit] > now) mask |= 1 << bit;
        }
        return mask;
    }

    private static string Digest(string text)
    {
        var hash = 14695981039346656037UL;
        foreach (var ch in text)
        {
            hash = (hash ^ ch) * 1099511628211UL;
        }

        return hash.ToString("x16");
    }

    // Regenerated with the synchronisation of Figure 12-2. With step 1 each new record is the old one moved: at CK/1
    // the pins two cycles later (the input synchronisation), the flags in TIFR three and TCNT1 the count of three
    // cycles before (input and output); at CK/4 the free-running prescaler keeps the counts on its ticks, so the pins
    // are where they were, and the flags and TCNT1 one cycle later (output)
    private static readonly Dictionary<string, string> ExpectedRecords = new()
    {
        ["Normal CS=1 C=255 A=0 B=128 step=1"] = "74dfb2af5abaaced",
        ["Normal CS=1 C=255 A=0 B=128 step=3"] = "69ea0cb18e1da4cb",
        ["Normal CS=1 C=99 A=25 B=99 step=1"] = "0fe907c27b0f0f47",
        ["Normal CS=1 C=99 A=25 B=99 step=3"] = "a87656162a06b73d",
        ["Normal CS=1 C=9 A=9 B=0 step=1"] = "3515a639473f7a4a",
        ["Normal CS=1 C=9 A=9 B=0 step=3"] = "16d7f3e7e6159d48",
        ["Normal CS=1 C=99 A=150 B=1 step=1"] = "6b97313ecb6761ff",
        ["Normal CS=1 C=99 A=150 B=1 step=3"] = "5209970e130f10de",
        ["Normal CS=3 C=255 A=0 B=128 step=1"] = "059e21cba9185529",
        ["Normal CS=3 C=255 A=0 B=128 step=3"] = "e2a8b1292890ad2f",
        ["Normal CS=3 C=99 A=25 B=99 step=1"] = "c8dfcc9fff0c453e",
        ["Normal CS=3 C=99 A=25 B=99 step=3"] = "48a8e90f60ddf44d",
        ["Normal CS=3 C=9 A=9 B=0 step=1"] = "b6f9841e7ef439eb",
        ["Normal CS=3 C=9 A=9 B=0 step=3"] = "e926a95d9ad72cf4",
        ["Normal CS=3 C=99 A=150 B=1 step=1"] = "82a7ceed1c5dd5bd",
        ["Normal CS=3 C=99 A=150 B=1 step=3"] = "d94391dadfd0a786",
        ["CTC1 CS=1 C=255 A=0 B=128 step=1"] = "74dfb2af5abaaced",
        ["CTC1 CS=1 C=255 A=0 B=128 step=3"] = "69ea0cb18e1da4cb",
        ["CTC1 CS=1 C=99 A=25 B=99 step=1"] = "7d9ea028f3080bea",
        ["CTC1 CS=1 C=99 A=25 B=99 step=3"] = "3236647296b0b6d5",
        ["CTC1 CS=1 C=9 A=9 B=0 step=1"] = "6eb1c4aaf7f80e68",
        ["CTC1 CS=1 C=9 A=9 B=0 step=3"] = "87cf9f696e935e7d",
        ["CTC1 CS=1 C=99 A=150 B=1 step=1"] = "0cccd16ef608b34e",
        ["CTC1 CS=1 C=99 A=150 B=1 step=3"] = "732ab00256b32da6",
        ["CTC1 CS=3 C=255 A=0 B=128 step=1"] = "059e21cba9185529",
        ["CTC1 CS=3 C=255 A=0 B=128 step=3"] = "e2a8b1292890ad2f",
        ["CTC1 CS=3 C=99 A=25 B=99 step=1"] = "68a77a1572b489dc",
        ["CTC1 CS=3 C=99 A=25 B=99 step=3"] = "e20065ad79f32a47",
        ["CTC1 CS=3 C=9 A=9 B=0 step=1"] = "e578b92395498cc6",
        ["CTC1 CS=3 C=9 A=9 B=0 step=3"] = "ab6a3d5f1225faa0",
        ["CTC1 CS=3 C=99 A=150 B=1 step=1"] = "51441dab87df1c0b",
        ["CTC1 CS=3 C=99 A=150 B=1 step=3"] = "2fb7670ada5bf8ca",
        ["PWM1A CS=1 C=255 A=0 B=128 step=1"] = "ce2aa1f1387ff0cf",
        ["PWM1A CS=1 C=255 A=0 B=128 step=3"] = "9f6e7a961415d1c4",
        ["PWM1A CS=1 C=99 A=25 B=99 step=1"] = "41e31ea714f4e50f",
        ["PWM1A CS=1 C=99 A=25 B=99 step=3"] = "99c32dd8399fe657",
        ["PWM1A CS=1 C=9 A=9 B=0 step=1"] = "73ee02c6ef8323fa",
        ["PWM1A CS=1 C=9 A=9 B=0 step=3"] = "e00ee469dd83bf2c",
        ["PWM1A CS=1 C=99 A=150 B=1 step=1"] = "430b3c7333aa5465",
        ["PWM1A CS=1 C=99 A=150 B=1 step=3"] = "c48404ee05e75946",
        ["PWM1A CS=3 C=255 A=0 B=128 step=1"] = "2979db635d106c4a",
        ["PWM1A CS=3 C=255 A=0 B=128 step=3"] = "508eaf33462bd1b4",
        ["PWM1A CS=3 C=99 A=25 B=99 step=1"] = "7edf99e0cf387406",
        ["PWM1A CS=3 C=99 A=25 B=99 step=3"] = "cd29be0a35adeb4a",
        ["PWM1A CS=3 C=9 A=9 B=0 step=1"] = "5efa6e0384990073",
        ["PWM1A CS=3 C=9 A=9 B=0 step=3"] = "778f687c99dcd837",
        ["PWM1A CS=3 C=99 A=150 B=1 step=1"] = "3a3df19f4eddc1a6",
        ["PWM1A CS=3 C=99 A=150 B=1 step=3"] = "8be4efb68da6b204",
        ["PWM1B CS=1 C=255 A=0 B=128 step=1"] = "668de0b5a52d8e36",
        ["PWM1B CS=1 C=255 A=0 B=128 step=3"] = "bc2170c895db7eb7",
        ["PWM1B CS=1 C=99 A=25 B=99 step=1"] = "b4dcd5162510e22d",
        ["PWM1B CS=1 C=99 A=25 B=99 step=3"] = "081389625603ff0c",
        ["PWM1B CS=1 C=9 A=9 B=0 step=1"] = "5f58295be088ac57",
        ["PWM1B CS=1 C=9 A=9 B=0 step=3"] = "823b4268f97c82c9",
        ["PWM1B CS=1 C=99 A=150 B=1 step=1"] = "c585a00b1f537844",
        ["PWM1B CS=1 C=99 A=150 B=1 step=3"] = "e52b27d5c13ef6b7",
        ["PWM1B CS=3 C=255 A=0 B=128 step=1"] = "6b10bcf2ed65bf29",
        ["PWM1B CS=3 C=255 A=0 B=128 step=3"] = "6f9ef7ceae029ce9",
        ["PWM1B CS=3 C=99 A=25 B=99 step=1"] = "b00e4fdf199defaa",
        ["PWM1B CS=3 C=99 A=25 B=99 step=3"] = "3a3c73cf04dbeffe",
        ["PWM1B CS=3 C=9 A=9 B=0 step=1"] = "3706ab286245d9e6",
        ["PWM1B CS=3 C=9 A=9 B=0 step=3"] = "55a91546e7d36cd0",
        ["PWM1B CS=3 C=99 A=150 B=1 step=1"] = "ceef33292ff3c5e0",
        ["PWM1B CS=3 C=99 A=150 B=1 step=3"] = "17ae59c4cf08a590",
        ["PWM1A+PWM1B CS=1 C=255 A=0 B=128 step=1"] = "668de0b5a52d8e36",
        ["PWM1A+PWM1B CS=1 C=255 A=0 B=128 step=3"] = "bc2170c895db7eb7",
        ["PWM1A+PWM1B CS=1 C=99 A=25 B=99 step=1"] = "d283fde6c630f7e6",
        ["PWM1A+PWM1B CS=1 C=99 A=25 B=99 step=3"] = "323005196d5aa5f3",
        ["PWM1A+PWM1B CS=1 C=9 A=9 B=0 step=1"] = "e42e469e151753f1",
        ["PWM1A+PWM1B CS=1 C=9 A=9 B=0 step=3"] = "15e0196ea4d6c87b",
        ["PWM1A+PWM1B CS=1 C=99 A=150 B=1 step=1"] = "3fe753060b414629",
        ["PWM1A+PWM1B CS=1 C=99 A=150 B=1 step=3"] = "2ed0d9cf00f69d59",
        ["PWM1A+PWM1B CS=3 C=255 A=0 B=128 step=1"] = "6b10bcf2ed65bf29",
        ["PWM1A+PWM1B CS=3 C=255 A=0 B=128 step=3"] = "6f9ef7ceae029ce9",
        ["PWM1A+PWM1B CS=3 C=99 A=25 B=99 step=1"] = "56a0351b106c7c46",
        ["PWM1A+PWM1B CS=3 C=99 A=25 B=99 step=3"] = "19aa05cbaa2d23e4",
        ["PWM1A+PWM1B CS=3 C=9 A=9 B=0 step=1"] = "c2932b9ec2fc30d8",
        ["PWM1A+PWM1B CS=3 C=9 A=9 B=0 step=3"] = "27ede7b95e0bd43a",
        ["PWM1A+PWM1B CS=3 C=99 A=150 B=1 step=1"] = "ec7337beed49adc9",
        ["PWM1A+PWM1B CS=3 C=99 A=150 B=1 step=3"] = "6c6b2aa7c95a7312",
    };

    [TestCaseSource(nameof(RecordCases))]
    public void RecordedCyclesStayTheSame(RecordCase c)
    {
        var log = Record(c);
        var name = c.ToString();
        TestContext.Out.WriteLine($"[\"{name}\"] = \"{Digest(log)}\",");
        TestContext.Out.WriteLine(log);
        Assert.That(Digest(log), Is.EqualTo(ExpectedRecords.GetValueOrDefault(name)), name);
    }

    // ── Lazy scheduling against the per-clock schedule ────────────────────────

    private sealed class Board
    {
        public readonly AVR8Sharp.Core.Cpu Cpu = new(new ushort[0x1000], 512);
        public readonly GpioPort Port;
        public readonly AttinyTimer1Peripheral Timer;

        public Board(bool eager, bool attiny15 = false)
        {
            Port = new GpioPort(Cpu, new GpioPortConfig(pin: PINB, ddr: DDRB, port: PORTB));
            Timer = new AttinyTimer1Peripheral(Cpu) { EagerScheduling = eager, Attiny15Mode = attiny15 };
            Cpu.WriteData(DDRB, 0x1f);
            Cpu.WriteData(SP, 0xff);
            Cpu.WriteData(SPH, 0x01);
        }

        public string State() =>
            $"cycle={Cpu.Cycles} pc={Cpu.Pc} tifr={Cpu.Mmio.Data[TIFR]:x2} pins={Cpu.Mmio.Data[PINB]:x2} tcnt={Timer.DebugTCNT}";
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    // The ATtiny15 compatibility mode (CKSEL = 0011): its clock select table and synchronisation
    [TestCase(11)]
    [TestCase(12)]
    [TestCase(13)]
    public void LazyScheduleEqualsPerClockSchedule(int seed)
    {
        var rng = new Random(seed);
        var attiny15 = seed > 10;
        var lazy = new Board(false, attiny15);
        var eager = new Board(true, attiny15);
        ushort[] registers = [TCCR1, GTCCR, OCR1A, OCR1B, OCR1C, TCNT1, TIFR, TIMSK, SREG, PLLCSR, DTPS1, DT1A, DT1B];
        var tifrReads = 0;
        for (var step = 0; step < 50_000; step++)
        {
            var cycles = (ulong)(rng.Next(8) == 0 ? rng.Next(1, 40) : rng.Next(1, 4));
            if (rng.Next(40) == 0)
            {
                var register = registers[rng.Next(registers.Length)];
                var value = (byte)rng.Next(256);
                // Small prescalers and TOP values keep the interesting clocks close together
                if (register == TCCR1) value = (byte)((value & 0xf0) | rng.Next(5));
                if (register == OCR1C && rng.Next(2) == 0) value = (byte)rng.Next(20);
                // "A software write that sets TCNT1 and OCR1C to the same value": OCR1C rewritten with its value, TCNT1
                // written to OCR1C
                if (register == OCR1C && rng.Next(4) == 0) value = lazy.Cpu.Mmio.Data[OCR1C];
                if (register == TCNT1 && rng.Next(4) == 0) value = lazy.Cpu.Mmio.Data[OCR1C];
                if ((register == OCR1A || register == OCR1B) && rng.Next(2) == 0) value = (byte)rng.Next(20);
                lazy.Cpu.WriteData(register, value);
                eager.Cpu.WriteData(register, value);
                // Then TIFR is read in this cycle and one, two and three cycles later
                if (register == TIFR) tifrReads = 4;
            }

            if (rng.Next(10) == 0)
            {
                Assert.That(lazy.Cpu.ReadData(TCNT1), Is.EqualTo(eager.Cpu.ReadData(TCNT1)), $"TCNT1 read at step {step}");
            }
            // TIFR read through its hook in the steps after a write of it, while a clear may be on its way
            if (tifrReads > 0)
            {
                tifrReads--;
                Assert.That(lazy.Cpu.ReadData(TIFR), Is.EqualTo(eager.Cpu.ReadData(TIFR)), $"TIFR read at step {step}");
            }

            foreach (var board in new[] { lazy, eager })
            {
                board.Cpu.Cycles += tifrReads > 0 ? 1 : cycles;
                board.Cpu.Tick();
                if ((board.Cpu.Mmio.Data[SREG] & 0x80) == 0 && board.Cpu.Pc != 0)
                {
                    board.Cpu.Pc = 0;
                    board.Cpu.WriteData(SP, 0xff);
                    board.Cpu.WriteData(SPH, 0x01);
                }
            }

            Assert.That(lazy.State(), Is.EqualTo(eager.State()), $"step {step}");
        }
    }

    // ── PLL and the asynchronous clock ────────────────────────────────────────

    const int PLLCSR = 0x47;
    const int LSM = 1 << 7;
    const int PCKE = 1 << 2;
    const int PLLE = 1 << 1;
    const int PLOCK = 1 << 0;

    // Figure 12-2, "Timer/Counter 1 Synchronization Register Block Diagram": a write reaches the counter through the
    // input synchronisation registers, two cycles later than its I/O register on CK and one on PCK, and TCNT1 and the
    // flags come back through the output ones, a cycle late on CK. These tests count in the counter's time: Start
    // waits for the set-up to reach the counter, RunTo looks at TCNT1, TIFR and the pins that much later.
    private bool PckClock => (Cpu.Mmio.Data[0x47] & (1 << 2)) != 0;
    private ulong InputSynchronisation => PckClock ? 1UL : 2UL;
    private ulong OutputSynchronisation => PckClock ? 0UL : 1UL;

    // A write made after Start has to reach the counter as well
    private void PassInputSynchronisation() => Step(Cpu.Cycles + InputSynchronisation);

    // An interrupt request is taken on the clock edge after the flag is readable
    private void PassInterruptRequest() => Step(Cpu.Cycles + 1);

    private void Step(ulong cycle)
    {
        while (Cpu.Cycles < cycle)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
    }

    private void RunTo(ulong cycle) => Step(cycle + InputSynchronisation + OutputSynchronisation);

    // The pins leave the counter without the output synchronisation (Figure 12-2 has only TCNT1 and the flags there)
    private void RunPinsTo(ulong cycle) => Step(cycle + InputSynchronisation);

    private void EnablePck(int lsm = 0)
    {
        Cpu.WriteData(PLLCSR, (byte)(PLLE | lsm));
        Cpu.WriteData(PLLCSR, (byte)(PLLE | PCKE | lsm));
    }

    [Test(Description = "PLOCK reads 1 once 100 us have gone by after PLLE is set, and reads 0 again when PLLE is cleared")]
    public void PllLocksAfter100Microseconds()
    {
        // PLLCSR is not one of Timer/Counter1's synchronised registers: counted in CPU cycles
        Cpu.WriteData(PLLCSR, PLLE);
        Step(799);
        Assert.That(Cpu.ReadData(PLLCSR), Is.EqualTo(PLLE), "before the lock");
        Step(800);
        Assert.That(Cpu.ReadData(PLLCSR), Is.EqualTo(PLLE | PLOCK), "locked");
        Cpu.WriteData(PLLCSR, 0);
        Assert.That(Cpu.ReadData(PLLCSR), Is.Zero, "stopped");
    }

    // PLLCSR = 1 << PLLE; while (!(PLLCSR & 1 << PLOCK)); PLLCSR |= 1 << PCKE; DDRB = PORTB = 1 << PB2; for (;;);
    const string PllLockHex =
        ":1000000082E087BD07B400FEFDCF87B5846087BD61\n" +
        ":0800100084E087BB88BBFFCF31\n" +
        ":00000001FF\n";

    [Test(Description = "Firmware that waits for PLOCK, as ATTinyCore does for the PLL Timer1 clock, gets past the wait")]
    public void FirmwareWaitingForPlockGetsPastTheWait()
    {
        var runner = new AVR8Sharp.Core.Utils.AvrRunner(new byte[0x2000], 512);
        var port = new GpioPort(runner.Cpu, new GpioPortConfig(pin: PINB, ddr: DDRB, port: PORTB));
        _ = new AttinyTimer1Peripheral(runner.Cpu);
        runner.LoadHex(PllLockHex);
        runner.RunCycles(2000);
        Assert.Multiple(() =>
        {
            Assert.That(port.GetPinState(2), Is.EqualTo(PinState.High));
            Assert.That(runner.Cpu.ReadData(PLLCSR), Is.EqualTo(PLLE | PCKE | PLOCK));
        });
    }

    [Test(Description = "PCKE is ignored unless PLLE was set by an earlier write")]
    public void PckeNeedsThePllEnabledEarlier()
    {
        Cpu.WriteData(PLLCSR, PLLE | PCKE);
        Assert.That(Cpu.ReadData(PLLCSR) & PCKE, Is.Zero);
        Cpu.WriteData(PLLCSR, PLLE | PCKE);
        Assert.That(Cpu.ReadData(PLLCSR) & PCKE, Is.EqualTo(PCKE));
    }

    [TestCase(1, 0, 8, Description = "PCK/1 at 64 MHz: eight counts per 8 MHz CPU cycle")]
    [TestCase(1, LSM, 4, Description = "PCK/1 at 32 MHz in low speed mode: four counts per CPU cycle")]
    [TestCase(2, 0, 4, Description = "PCK/2: four counts per CPU cycle")]
    [TestCase(4, 0, 1, Description = "PCK/8: one count per CPU cycle")]
    public void PckClocksTheTimer(int cs, int lsm, int countsPerCycle)
    {
        EnablePck(lsm);
        Cpu.WriteData(TCCR1, (byte)cs);
        Start(1);
        RunTo(1 + 10);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(10 * countsPerCycle));
    }

    [Test(Description = "PCK/16 counts once every two CPU cycles, and PSR1 restarts its prescaler")]
    public void PckPrescaler()
    {
        EnablePck();
        Cpu.WriteData(TCCR1, 5);
        Start(1);
        RunTo(21);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(10), "counts on the even cycles, from the reset of the prescaler");
        Cpu.WriteData(GTCCR, PSR1);
        // PSR1 reaches the prescaler at the end of the cycle after the write on PCK, and the first PCK edge after it
        // starts the count: sixteen PCK edges, two cycles, from there
        RunTo(24);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(10), "the half count before PSR1 is lost");
        RunTo(25);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(11));
    }

    [Test(Description = "The prescaler runs free: writing TCCR1 again with the same clock select does not restart it")]
    public void RewritingTccr1KeepsThePrescalerPhase()
    {
        // The prescaler runs from the reset, whatever the synchronisation: counted here in CPU cycles, and a count
        // reads a cycle after it
        Cpu.WriteData(TCCR1, 7); // CK/64
        Step(64 * 5 + 40);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(5));

        Cpu.WriteData(TCCR1, 7); // as analogWrite does when it sets the mode bits again
        Step(64 * 6);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(5));
        Step(64 * 6 + 1);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(6), "the count still comes on the prescaler tick, 24 cycles after the write");
    }

    [Test(Description = "A timer enabled between two prescaler ticks takes its first count on the next tick, not a full period later")]
    public void FirstCountComesOnThePrescalerTick()
    {
        // The prescaler runs from the reset, whatever the synchronisation: counted here in CPU cycles
        Step(100);
        Cpu.WriteData(TCCR1, 7); // CK/64, written 36 cycles into a prescaler period
        Step(128);
        Assert.That(Cpu.ReadData(TCNT1), Is.Zero, "the count of cycle 128 reads a cycle later");
        Step(129);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(1));
    }

    [Test(Description = "With a 16 MHz CPU clock (the PLL as system clock) PCK/1 gives four counts per CPU cycle")]
    public void PckWithAFasterCpuClock()
    {
        Cpu = new AVR8Sharp.Core.Cpu(new ushort[0x1000], SramByteCount);
        _timer = new AttinyTimer1Peripheral(Cpu, clockFrequency: 16_000_000);
        EnablePck();
        Cpu.WriteData(TCCR1, 1);
        Start(1);
        RunTo(1 + 10);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(40));
    }

    [Test(Description = "A CPU clock that is no divisor of PCK: 64 MHz over 20 MHz is 3.2 counts per cycle")]
    public void PckWithAnUnevenCpuClock()
    {
        _timer.ClockFrequency = 20_000_000;

        EnablePck();
        Cpu.WriteData(TCCR1, 1);
        Start(1);
        RunTo(1 + 5);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(16));
        RunTo(1 + 6);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(19));
    }

    [Test(Description = "PWM at PCK/1 with OCR1C = 7 runs a full period every CPU cycle: every flag sets on every cycle")]
    public void PckPwmSeveralPeriodsPerCycle()
    {
        // The PLL first: the writes after it take the PCK synchronisation (Figure 12-2), the ones before it the CK one
        EnablePck();
        Cpu.WriteData(DDRB, 1 << 1);
        Cpu.WriteData(OCR1C, 7);
        Cpu.WriteData(OCR1A, 3);
        Cpu.WriteData(OCR1B, 5);
        Cpu.WriteData(TCCR1, PWM1A | COM1A1 | 1);
        Start(1);
        for (var cycle = 2UL; cycle < 10; cycle++)
        {
            RunTo(cycle);
            Assert.That(Cpu.Mmio.Data[TIFR] & TC1Flags, Is.EqualTo(TC1Flags), $"cycle {cycle}");
            Cpu.WriteData(TIFR, TC1Flags);
        }
    }

    [Test(Description = "PCK PWM toggles the pin at the right fraction of the CPU cycles: OCR1C = 255, OCR1A = 64 at PCK/1 is 8 cycles high in 32")]
    public void PckPwmDutyCycle()
    {
        Cpu.WriteData(DDRB, 1 << 1);
        Cpu.WriteData(OCR1C, 255);
        Cpu.WriteData(OCR1A, 64);
        EnablePck();
        Cpu.WriteData(TCCR1, PWM1A | COM1A1 | 1);
        Start(1);
        var high = 0;
        for (var cycle = 2UL; cycle < 2 + 32 * 10; cycle++)
        {
            RunTo(cycle);
            if (_portB.GetPinState(1) == PinState.High) high++;
        }

        Assert.That(high, Is.EqualTo(80));
    }

    private void Start(ulong atCycle = 1) => Step(atCycle + InputSynchronisation);

    const int PSR1 = 1 << 1;

    // ── Complementary outputs and dead time ───────────────────────────────────

    const int DTPS1 = 0x43;
    const int DT1A = 0x45;
    const int DT1B = 0x44;

    private string PinsAB() =>
        $"{(_portB.GetPinState(1) == PinState.High ? 1 : 0)}{(_portB.GetPinState(0) == PinState.High ? 1 : 0)}";

    private void StartPwmA(int com, int dt1a = 0, int dtps1 = 0)
    {
        Cpu.WriteData(DDRB, 0x1f);
        Cpu.WriteData(DTPS1, (byte)dtps1);
        Cpu.WriteData(DT1A, (byte)dt1a);
        Cpu.WriteData(OCR1C, 99);
        Cpu.WriteData(OCR1A, 25);
        Cpu.WriteData(TCCR1, (byte)(PWM1A | com | 1));
        Start(1);
    }

    [Test(Description = "PWM with COM1A = 01 drives OC1A on PB1 and its inverse on PB0")]
    public void ComplementaryOutputA()
    {
        StartPwmA(COM1A0);
        RunTo(10);
        Assert.That(PinsAB(), Is.EqualTo("10"), "before the match");
        RunTo(26);
        Assert.That(PinsAB(), Is.EqualTo("01"), "after the match");
        RunTo(101);
        Assert.That(PinsAB(), Is.EqualTo("10"), "next period");
    }

    [Test(Description = "PWM1B with COM1B = 01 drives OC1B on PB4 and its inverse on PB3")]
    public void ComplementaryOutputB()
    {
        Cpu.WriteData(DDRB, 0x1f);
        Cpu.WriteData(OCR1C, 99);
        Cpu.WriteData(OCR1B, 40);
        Cpu.WriteData(GTCCR, PWM1B | COM1B0);
        Cpu.WriteData(TCCR1, 1);
        Start(1);
        RunTo(10);
        Assert.Multiple(() =>
        {
            Assert.That(_portB.GetPinState(4), Is.EqualTo(PinState.High));
            Assert.That(_portB.GetPinState(3), Is.EqualTo(PinState.Low));
        });
        RunTo(41);
        Assert.Multiple(() =>
        {
            Assert.That(_portB.GetPinState(4), Is.EqualTo(PinState.Low));
            Assert.That(_portB.GetPinState(3), Is.EqualTo(PinState.High));
        });
    }

    [Test(Description = "COM1A = 10 leaves PB0 to PORTB, and leaving COM1A = 01 hands PB0 back")]
    public void InvertedOutputOnlyWithCom01()
    {
        Cpu.WriteData(PORTB, 1 << 0);
        StartPwmA(COM1A1);
        RunTo(30);
        Assert.That(PinsAB(), Is.EqualTo("01"), "COM1A = 10: PB0 follows PORTB");
        Cpu.WriteData(PORTB, 0);
        Cpu.WriteData(TCCR1, PWM1A | COM1A0 | 1);
        RunTo(40);
        Assert.That(PinsAB(), Is.EqualTo("01"), "COM1A = 01: PB0 is the inverse of OC1A");
        Cpu.WriteData(TCCR1, PWM1A | COM1A1 | 1);
        PassInputSynchronisation();
        Assert.That(PinsAB(), Is.EqualTo("00"), "back to COM1A = 10: PB0 follows PORTB again");
    }

    [Test(Description = "Dead time: DT1AH delays the rising edge of OC1A and DT1AL that of the inverted output, in TC1 clocks")]
    public void DeadTimeDelaysRisingEdges()
    {
        StartPwmA(COM1A0, dt1a: 0x32);
        RunPinsTo(26);
        Assert.That(PinsAB(), Is.EqualTo("00"), "OC1A falls at the match, the inverse waits");
        RunPinsTo(27);
        Assert.That(PinsAB(), Is.EqualTo("00"), "one TC1 clock later");
        RunPinsTo(28);
        Assert.That(PinsAB(), Is.EqualTo("01"), "DT1AL = 2 clocks later");
        RunPinsTo(101);
        Assert.That(PinsAB(), Is.EqualTo("00"), "the inverse falls at BOTTOM, OC1A waits");
        RunPinsTo(103);
        Assert.That(PinsAB(), Is.EqualTo("00"));
        RunPinsTo(104);
        Assert.That(PinsAB(), Is.EqualTo("10"), "DT1AH = 3 clocks later");
    }

    [Test(Description = "DTPS1 divides the dead time clock: DT1AH = 1 at /4 is four TC1 clocks")]
    public void DeadTimePrescaler()
    {
        StartPwmA(COM1A0, dt1a: 0x10, dtps1: 2);
        RunPinsTo(104);
        Assert.That(PinsAB(), Is.EqualTo("00"));
        RunPinsTo(105);
        Assert.That(PinsAB(), Is.EqualTo("10"));
    }

    [Test(Description = "A dead time longer than the pulse swallows it: OC1A stays low")]
    public void DeadTimeLongerThanThePulse()
    {
        Cpu.WriteData(DDRB, 0x1f);
        Cpu.WriteData(DT1A, 0xf0);
        Cpu.WriteData(OCR1C, 99);
        Cpu.WriteData(OCR1A, 10);
        Cpu.WriteData(TCCR1, PWM1A | COM1A0 | 1);
        Start(1);
        var high = false;
        for (var cycle = 12UL; cycle < 400; cycle++)
        {
            RunTo(cycle);
            high |= _portB.GetPinState(1) == PinState.High;
        }

        Assert.That(high, Is.False);
    }

    [Test(Description = "With the PLL as clock the dead time counts PCK clocks: DT1AH = 8 at 64 MHz is one 8 MHz CPU cycle")]
    public void DeadTimeInPckClocks()
    {
        // The PLL first: the writes after it take the PCK synchronisation (Figure 12-2), the ones before it the CK one
        EnablePck();
        Cpu.WriteData(DDRB, 0x1f);
        Cpu.WriteData(DT1A, 0x80);
        Cpu.WriteData(OCR1C, 255);
        Cpu.WriteData(OCR1A, 128);
        Cpu.WriteData(TCCR1, PWM1A | COM1A0 | 4); // PCK/8: one count per CPU cycle
        Start(1);
        RunPinsTo(1 + 256);
        Assert.That(PinsAB(), Is.EqualTo("00"), "BOTTOM: the inverse fell, OC1A waits");
        RunPinsTo(1 + 257);
        Assert.That(PinsAB(), Is.EqualTo("10"));
    }

    [Test(Description = "A GTCCR write does not reset the OC1A level that a compare match left in normal mode")]
    public void GtccrWriteKeepsTheOutputLevel()
    {
        Cpu.WriteData(DDRB, 1 << 1);
        Cpu.WriteData(OCR1A, 5);
        Cpu.WriteData(TCCR1, COM1A0 | 1);
        Start(1);
        RunTo(1 + 5);
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.High), "toggled by the match");
        Cpu.WriteData(GTCCR, PSR1);
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.High));
    }

    // ── Datasheet details ─────────────────────────────────────────────────────

    [Test(Description = "In PWM mode an OCR1A write waits until the counter reaches OCR1C, and reads back at once")]
    public void PwmOcrWriteIsLatchedAtOcr1c()
    {
        Cpu.WriteData(DDRB, 1 << 1);
        Cpu.WriteData(OCR1C, 99);
        Cpu.WriteData(OCR1A, 50);
        Cpu.WriteData(TCCR1, PWM1A | COM1A1 | 1);
        Start(1);
        RunPinsTo(1 + 30);
        Cpu.WriteData(OCR1A, 20);
        Assert.That(Cpu.ReadData(OCR1A), Is.EqualTo(20), "reads the value written last");
        RunPinsTo(1 + 49);
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.High), "the old value still holds");
        RunPinsTo(1 + 50);
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.Low), "matched at the old value");
        RunPinsTo(1 + 100 + 19);
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.High));
        RunPinsTo(1 + 100 + 20);
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.Low), "the new value took over at OCR1C");
    }

    [Test(Description = "With OCR1C = $00 the counter is at OCR1C after every clock: \"The value is latched into OCR1A or OCR1B when the Timer/Counter reaches OCR1C\"")]
    public void PwmOcrWriteIsLatchedWithOcr1cZero()
    {
        Cpu.WriteData(DDRB, 1 << 1);
        Cpu.WriteData(OCR1C, 0);
        Cpu.WriteData(OCR1A, 0);
        Cpu.WriteData(TCCR1, PWM1A | COM1A1 | 1);
        Start(1);
        // OCR1C written to the count of the stopped counter, $00, is no compare match: the counter first runs on to
        // 0xFF and wraps there, and from then on is at OCR1C after every clock
        RunPinsTo(1 + 300);
        // OCR1A = $00 holds OC1A low with COM1A = 10 (Table 12-2)
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.Low), "OCR1A = $00");
        Cpu.WriteData(OCR1A, 1);
        // Two cycles to reach the counter, latched on the next clock and used from the one after: OC1A set at $00,
        // and the counter never counts to 1
        RunPinsTo(1 + 300 + 3);
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.Low), "not yet latched");
        RunPinsTo(1 + 300 + 4);
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.High), "OCR1A = 1, latched");
    }

    [Test(Description = "An OCR1A write still waiting for OCR1C takes effect when PWM1A is cleared")]
    public void PendingOcrTakesEffectWhenLeavingPwm()
    {
        Cpu.WriteData(OCR1C, 99);
        Cpu.WriteData(TCCR1, PWM1A | 1);
        Start(1);
        RunTo(1 + 10);
        Cpu.WriteData(OCR1A, 40);
        Cpu.WriteData(TCCR1, 1);
        RunTo(1 + 39);
        Cpu.WriteData(TIFR, TC1Flags);
        RunTo(1 + 41);
        Assert.That(Cpu.Mmio.Data[TIFR] & OCF1A, Is.EqualTo(OCF1A));
    }

    [TestCase(COM1A1, PinState.High, Description = "COM1A = 10 with OCR1A = OCR1C holds OC1A high")]
    [TestCase(COM1A1 | COM1A0, PinState.Low, Description = "COM1A = 11 with OCR1A = OCR1C holds OC1A low")]
    public void PwmOcrAtTopHoldsTheOutput(int com, PinState held)
    {
        Cpu.WriteData(DDRB, 1 << 1);
        Cpu.WriteData(OCR1C, 99);
        Cpu.WriteData(OCR1A, 99);
        Cpu.WriteData(TCCR1, (byte)(PWM1A | com | 1));
        Start(1);
        for (var cycle = 2UL; cycle < 400; cycle++)
        {
            RunTo(cycle);
            Assert.That(_portB.GetPinState(1), Is.EqualTo(held), $"cycle {cycle}");
        }
    }

    [TestCase(COM1A1, PinState.Low, Description = "COM1A = 10 with OCR1A = 0 holds OC1A low")]
    [TestCase(COM1A1 | COM1A0, PinState.High, Description = "COM1A = 11 with OCR1A = 0 holds OC1A high")]
    public void PwmOcrAtZeroHoldsTheOutput(int com, PinState held)
    {
        Cpu.WriteData(DDRB, 1 << 1);
        Cpu.WriteData(OCR1C, 99);
        Cpu.WriteData(TCCR1, (byte)(PWM1A | com | 1));
        Start(1);
        for (var cycle = 2UL; cycle < 400; cycle++)
        {
            RunTo(cycle);
            Assert.That(_portB.GetPinState(1), Is.EqualTo(held), $"cycle {cycle}");
        }
    }

    [Test(Description = "A counter written above OCR1C that counts to OCR1A on its way to 0xFF sets OCF1A")]
    public void CompareMatchAboveTop()
    {
        Cpu.WriteData(OCR1C, 9);
        Cpu.WriteData(OCR1A, 252);
        Cpu.WriteData(TCNT1, 250);
        Cpu.WriteData(TCCR1, CTC1 | 1);
        Start(1);
        RunTo(1 + 1);
        Assert.That(Cpu.Mmio.Data[TIFR] & OCF1A, Is.Zero);
        RunTo(1 + 2);
        Assert.That(Cpu.Mmio.Data[TIFR] & OCF1A, Is.EqualTo(OCF1A));
    }

    [Test(Description = "FOC1B uses the COM1B bits written in the same GTCCR write, and sets no flag")]
    public void Foc1bUsesTheNewCom1b()
    {
        Cpu.WriteData(DDRB, 1 << 4);
        Cpu.WriteData(GTCCR, COM1B1 | COM1B0 | FOC1B);
        PassInputSynchronisation();
        Assert.Multiple(() =>
        {
            Assert.That(_portB.GetPinState(4), Is.EqualTo(PinState.High));
            Assert.That(Cpu.Mmio.Data[TIFR], Is.Zero);
            Assert.That(Cpu.Mmio.Data[GTCCR] & FOC1B, Is.Zero);
        });
    }

    [Test(Description = "FOC1A does nothing in PWM mode")]
    public void Foc1aIsIgnoredInPwm()
    {
        Cpu.WriteData(DDRB, 1 << 1);
        Cpu.WriteData(OCR1A, 50);
        Cpu.WriteData(TCCR1, PWM1A | COM1A1);
        PassInputSynchronisation();
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.High));
        Cpu.WriteData(GTCCR, FOC1A);
        PassInputSynchronisation();
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.High));
    }

    // The OC1A level is the timer's, not PORTB1's: the port shows "OC1A" from the timer while "OC1A Enable" is set
    // (Table 10-5, PVOV), and the timer drives OC1A only through COM1A ("Toggle the OC1A output line", Table 12-4;
    // FOC1A acts "according to the values already set in COM1A1 and COM1A0")

    [Test(Description = "After a reset OC1A is low: with PORTB1 set, COM1A = 11 and no match yet the pin is low")]
    public void Oc1aStartsLowNotFromPortb()
    {
        Cpu.WriteData(PORTB, 1 << 1);
        Cpu.WriteData(DDRB, 1 << 1);
        Cpu.WriteData(TCCR1, COM1A1 | COM1A0);
        PassInputSynchronisation();
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.Low));
    }

    [Test(Description = "A level FOC1A gave OC1A is kept while COM1A is 0 and shown again when COM1A is set")]
    public void Oc1aKeepsAForcedLevelWhileDisconnected()
    {
        Cpu.WriteData(DDRB, 1 << 1);
        Cpu.WriteData(TCCR1, COM1A1 | COM1A0);
        Cpu.WriteData(GTCCR, FOC1A);
        PassInputSynchronisation();
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.High), "forced high");
        Cpu.WriteData(TCCR1, 0);
        PassInputSynchronisation();
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.Low), "PORTB1");
        Cpu.WriteData(TCCR1, COM1A1);
        PassInputSynchronisation();
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.High), "OC1A again, no match yet");
    }

    [Test(Description = "A match toggles OC1A while PB1 is an input; with COM1A = 0 a match does nothing; OC1A shows when COM1A is set again")]
    public void Oc1aMovedByAMatchWhilePb1IsAnInput()
    {
        Cpu.WriteData(OCR1A, 10);
        Cpu.WriteData(TCCR1, COM1A0 | 1);
        Start(1);
        RunPinsTo(1 + 20);
        Cpu.WriteData(TCCR1, 1);
        PassInputSynchronisation();
        RunPinsTo(1 + 256 + 20);
        Cpu.WriteData(DDRB, 1 << 1);
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.Low), "PORTB1");
        Cpu.WriteData(TCCR1, COM1A1 | 1);
        PassInputSynchronisation();
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.High), "toggled once, by the match while COM1A was 01");
    }

    [Test(Description = "PSR1 reads as zero, but with TSM set the PSR0 bit Timer0 owns stays set")]
    public void TsmKeepsPsr0()
    {
        Cpu.WriteData(GTCCR, TSM | PSR1 | PSR0);
        Assert.That(Cpu.Mmio.Data[GTCCR], Is.EqualTo(TSM | PSR0));
        Cpu.WriteData(GTCCR, PSR1 | PSR0);
        Assert.That(Cpu.Mmio.Data[GTCCR], Is.Zero);
    }

    const int TOV1 = 1 << 2;
    const int OCF1A = 1 << 6;
    const int FOC1A = 1 << 2;
    const int FOC1B = 1 << 3;
    const int PSR0 = 1 << 0;
    const int TSM = 1 << 7;
}
