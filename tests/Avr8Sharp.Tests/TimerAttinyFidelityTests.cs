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

            var flags = Cpu.Mmio.Data[TIFR] & TC1Flags;
            if (flags != 0)
            {
                log.Append($"{Cpu.Cycles}:f{flags:x2};");
                Cpu.WriteData(TIFR, (byte)flags);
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

    private static string Digest(string text)
    {
        var hash = 14695981039346656037UL;
        foreach (var ch in text)
        {
            hash = (hash ^ ch) * 1099511628211UL;
        }

        return hash.ToString("x16");
    }

    private static readonly Dictionary<string, string> ExpectedRecords = new()
    {
        ["Normal CS=1 C=255 A=0 B=128 step=1"] = "cae021295eccc62a",
        ["Normal CS=1 C=255 A=0 B=128 step=3"] = "61af842ba4f360b0",
        ["Normal CS=1 C=99 A=25 B=99 step=1"] = "cf0255cf637e1c3c",
        ["Normal CS=1 C=99 A=25 B=99 step=3"] = "1fb38c6a1535c4a4",
        ["Normal CS=1 C=9 A=9 B=0 step=1"] = "134e383b83c328b7",
        ["Normal CS=1 C=9 A=9 B=0 step=3"] = "5a9788c93c7d1e3a",
        ["Normal CS=1 C=99 A=150 B=1 step=1"] = "a0a7f264c6f93322",
        ["Normal CS=1 C=99 A=150 B=1 step=3"] = "1152f588f11c1567",
        ["Normal CS=3 C=255 A=0 B=128 step=1"] = "667810c7b94aa9af",
        ["Normal CS=3 C=255 A=0 B=128 step=3"] = "e1889a1fb04c73c6",
        ["Normal CS=3 C=99 A=25 B=99 step=1"] = "7c2079bd6bfb71fd",
        ["Normal CS=3 C=99 A=25 B=99 step=3"] = "67cbf81faf620501",
        ["Normal CS=3 C=9 A=9 B=0 step=1"] = "c07e9a44a2fe68c1",
        ["Normal CS=3 C=9 A=9 B=0 step=3"] = "17de8a83be21f917",
        ["Normal CS=3 C=99 A=150 B=1 step=1"] = "9e59acb3c1b673c0",
        ["Normal CS=3 C=99 A=150 B=1 step=3"] = "f8b41b24234f78df",
        ["CTC1 CS=1 C=255 A=0 B=128 step=1"] = "cae021295eccc62a",
        ["CTC1 CS=1 C=255 A=0 B=128 step=3"] = "61af842ba4f360b0",
        ["CTC1 CS=1 C=99 A=25 B=99 step=1"] = "4cecb1f962a7ce3b",
        ["CTC1 CS=1 C=99 A=25 B=99 step=3"] = "4e4918dc67be0258",
        ["CTC1 CS=1 C=9 A=9 B=0 step=1"] = "0da36fe3720b085c",
        ["CTC1 CS=1 C=9 A=9 B=0 step=3"] = "14584123d82cee3f",
        ["CTC1 CS=1 C=99 A=150 B=1 step=1"] = "219c97ce343e4806",
        ["CTC1 CS=1 C=99 A=150 B=1 step=3"] = "79d33e7b2105ae3d",
        ["CTC1 CS=3 C=255 A=0 B=128 step=1"] = "667810c7b94aa9af",
        ["CTC1 CS=3 C=255 A=0 B=128 step=3"] = "e1889a1fb04c73c6",
        ["CTC1 CS=3 C=99 A=25 B=99 step=1"] = "5e4fd7f7376e57ef",
        ["CTC1 CS=3 C=99 A=25 B=99 step=3"] = "170f2726e86d6000",
        ["CTC1 CS=3 C=9 A=9 B=0 step=1"] = "2c41269a92d66384",
        ["CTC1 CS=3 C=9 A=9 B=0 step=3"] = "c73807f3c7a8e2a8",
        ["CTC1 CS=3 C=99 A=150 B=1 step=1"] = "9d6f7460f7fbf59b",
        ["CTC1 CS=3 C=99 A=150 B=1 step=3"] = "05076c206edf2383",
        ["PWM1A CS=1 C=255 A=0 B=128 step=1"] = "fe1b3235a62f8081",
        ["PWM1A CS=1 C=255 A=0 B=128 step=3"] = "4ae284cf8e0b26d7",
        ["PWM1A CS=1 C=99 A=25 B=99 step=1"] = "bdc4775885c47e86",
        ["PWM1A CS=1 C=99 A=25 B=99 step=3"] = "2af06eed5eee2ea2",
        ["PWM1A CS=1 C=9 A=9 B=0 step=1"] = "370a6e0377cf6401",
        ["PWM1A CS=1 C=9 A=9 B=0 step=3"] = "5350b0acae25c614",
        ["PWM1A CS=1 C=99 A=150 B=1 step=1"] = "590f3523e70c482f",
        ["PWM1A CS=1 C=99 A=150 B=1 step=3"] = "71ecd51fdb14f804",
        ["PWM1A CS=3 C=255 A=0 B=128 step=1"] = "5fe2e6982817ecdc",
        ["PWM1A CS=3 C=255 A=0 B=128 step=3"] = "96746f6c8fa5bed5",
        ["PWM1A CS=3 C=99 A=25 B=99 step=1"] = "0415079098cbf87f",
        ["PWM1A CS=3 C=99 A=25 B=99 step=3"] = "33ff9c9f4dd415f1",
        ["PWM1A CS=3 C=9 A=9 B=0 step=1"] = "7cc7d5ce953bb892",
        ["PWM1A CS=3 C=9 A=9 B=0 step=3"] = "491dc89ed97fc1bc",
        ["PWM1A CS=3 C=99 A=150 B=1 step=1"] = "323e4ce222b0fa48",
        ["PWM1A CS=3 C=99 A=150 B=1 step=3"] = "f4f098b2225a2d26",
        ["PWM1B CS=1 C=255 A=0 B=128 step=1"] = "9c3fa5f50ba13f34",
        ["PWM1B CS=1 C=255 A=0 B=128 step=3"] = "c55e32392eb8e3de",
        ["PWM1B CS=1 C=99 A=25 B=99 step=1"] = "1a26b107d2d30615",
        ["PWM1B CS=1 C=99 A=25 B=99 step=3"] = "ed78649ca71b4777",
        ["PWM1B CS=1 C=9 A=9 B=0 step=1"] = "b87dd50ffe2dde84",
        ["PWM1B CS=1 C=9 A=9 B=0 step=3"] = "5a3bbcdf66a97802",
        ["PWM1B CS=1 C=99 A=150 B=1 step=1"] = "d0d1e958ac7c01c9",
        ["PWM1B CS=1 C=99 A=150 B=1 step=3"] = "d964e31500e51821",
        ["PWM1B CS=3 C=255 A=0 B=128 step=1"] = "8f74f8128b594865",
        ["PWM1B CS=3 C=255 A=0 B=128 step=3"] = "e36a933befb1b74e",
        ["PWM1B CS=3 C=99 A=25 B=99 step=1"] = "4576f69cba7e5a94",
        ["PWM1B CS=3 C=99 A=25 B=99 step=3"] = "d3af7a13dae1445f",
        ["PWM1B CS=3 C=9 A=9 B=0 step=1"] = "4f7a3cf2b95c30ef",
        ["PWM1B CS=3 C=9 A=9 B=0 step=3"] = "5b71932d675faf8d",
        ["PWM1B CS=3 C=99 A=150 B=1 step=1"] = "fe5d2e8de403ad7b",
        ["PWM1B CS=3 C=99 A=150 B=1 step=3"] = "3aa0c6a5e9eb0951",
        ["PWM1A+PWM1B CS=1 C=255 A=0 B=128 step=1"] = "9c3fa5f50ba13f34",
        ["PWM1A+PWM1B CS=1 C=255 A=0 B=128 step=3"] = "c55e32392eb8e3de",
        ["PWM1A+PWM1B CS=1 C=99 A=25 B=99 step=1"] = "16a83e9e7f0cc173",
        ["PWM1A+PWM1B CS=1 C=99 A=25 B=99 step=3"] = "53fd4320aa183819",
        ["PWM1A+PWM1B CS=1 C=9 A=9 B=0 step=1"] = "b5c4fd78b257d756",
        ["PWM1A+PWM1B CS=1 C=9 A=9 B=0 step=3"] = "35b7fc08b3857164",
        ["PWM1A+PWM1B CS=1 C=99 A=150 B=1 step=1"] = "42b35c8dbf56d455",
        ["PWM1A+PWM1B CS=1 C=99 A=150 B=1 step=3"] = "c9a217a40d61b791",
        ["PWM1A+PWM1B CS=3 C=255 A=0 B=128 step=1"] = "8f74f8128b594865",
        ["PWM1A+PWM1B CS=3 C=255 A=0 B=128 step=3"] = "e36a933befb1b74e",
        ["PWM1A+PWM1B CS=3 C=99 A=25 B=99 step=1"] = "99cf6025a3801ce7",
        ["PWM1A+PWM1B CS=3 C=99 A=25 B=99 step=3"] = "e792732dbafbc3a9",
        ["PWM1A+PWM1B CS=3 C=9 A=9 B=0 step=1"] = "921324fa47edc935",
        ["PWM1A+PWM1B CS=3 C=9 A=9 B=0 step=3"] = "a19c882b0a8016fb",
        ["PWM1A+PWM1B CS=3 C=99 A=150 B=1 step=1"] = "b2471aa3daa6b00b",
        ["PWM1A+PWM1B CS=3 C=99 A=150 B=1 step=3"] = "3dfac425ee9ee271",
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

        public Board(bool eager)
        {
            Port = new GpioPort(Cpu, new GpioPortConfig(pin: PINB, ddr: DDRB, port: PORTB));
            Timer = new AttinyTimer1Peripheral(Cpu) { EagerScheduling = eager };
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
    public void LazyScheduleEqualsPerClockSchedule(int seed)
    {
        var rng = new Random(seed);
        var lazy = new Board(false);
        var eager = new Board(true);
        ushort[] registers = [TCCR1, GTCCR, OCR1A, OCR1B, OCR1C, TCNT1, TIFR, TIMSK, SREG, PLLCSR, DTPS1, DT1A, DT1B];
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
                if ((register == OCR1A || register == OCR1B) && rng.Next(2) == 0) value = (byte)rng.Next(20);
                lazy.Cpu.WriteData(register, value);
                eager.Cpu.WriteData(register, value);
            }

            if (rng.Next(10) == 0)
            {
                Assert.That(lazy.Cpu.ReadData(TCNT1), Is.EqualTo(eager.Cpu.ReadData(TCNT1)), $"TCNT1 read at step {step}");
            }

            foreach (var board in new[] { lazy, eager })
            {
                board.Cpu.Cycles += cycles;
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

    private void RunTo(ulong cycle)
    {
        while (Cpu.Cycles < cycle)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
    }

    private void EnablePck(int lsm = 0)
    {
        Cpu.WriteData(PLLCSR, (byte)(PLLE | lsm));
        Cpu.WriteData(PLLCSR, (byte)(PLLE | PCKE | lsm));
    }

    [Test(Description = "PLOCK reads 1 once 100 us have gone by after PLLE is set, and reads 0 again when PLLE is cleared")]
    public void PllLocksAfter100Microseconds()
    {
        Cpu.WriteData(PLLCSR, PLLE);
        RunTo(799);
        Assert.That(Cpu.ReadData(PLLCSR), Is.EqualTo(PLLE), "before the lock");
        RunTo(800);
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
        RunTo(22);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(10), "the half count before PSR1 is lost");
        RunTo(23);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(11));
    }

    [Test(Description = "The prescaler runs free: writing TCCR1 again with the same clock select does not restart it")]
    public void RewritingTccr1KeepsThePrescalerPhase()
    {
        Cpu.WriteData(TCCR1, 7); // CK/64
        Start(1);
        RunTo(64 * 5 + 40);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(5));

        Cpu.WriteData(TCCR1, 7); // as analogWrite does when it sets the mode bits again
        RunTo(64 * 6 - 1);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(5));
        RunTo(64 * 6);
        Assert.That(Cpu.ReadData(TCNT1), Is.EqualTo(6), "the count still comes on the prescaler tick, 24 cycles after the write");
    }

    [Test(Description = "A timer enabled between two prescaler ticks takes its first count on the next tick, not a full period later")]
    public void FirstCountComesOnThePrescalerTick()
    {
        Start(1);
        RunTo(100);
        Cpu.WriteData(TCCR1, 7); // CK/64, written 36 cycles into a prescaler period
        RunTo(127);
        Assert.That(Cpu.ReadData(TCNT1), Is.Zero);
        RunTo(128);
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
        Cpu.WriteData(DDRB, 1 << 1);
        Cpu.WriteData(OCR1C, 7);
        Cpu.WriteData(OCR1A, 3);
        Cpu.WriteData(OCR1B, 5);
        EnablePck();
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

    private void Start(ulong atCycle = 1)
    {
        Cpu.Cycles = atCycle;
        Cpu.Tick();
    }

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
        Assert.That(PinsAB(), Is.EqualTo("00"), "back to COM1A = 10: PB0 follows PORTB again");
    }

    [Test(Description = "Dead time: DT1AH delays the rising edge of OC1A and DT1AL that of the inverted output, in TC1 clocks")]
    public void DeadTimeDelaysRisingEdges()
    {
        StartPwmA(COM1A0, dt1a: 0x32);
        RunTo(26);
        Assert.That(PinsAB(), Is.EqualTo("00"), "OC1A falls at the match, the inverse waits");
        RunTo(27);
        Assert.That(PinsAB(), Is.EqualTo("00"), "one TC1 clock later");
        RunTo(28);
        Assert.That(PinsAB(), Is.EqualTo("01"), "DT1AL = 2 clocks later");
        RunTo(101);
        Assert.That(PinsAB(), Is.EqualTo("00"), "the inverse falls at BOTTOM, OC1A waits");
        RunTo(103);
        Assert.That(PinsAB(), Is.EqualTo("00"));
        RunTo(104);
        Assert.That(PinsAB(), Is.EqualTo("10"), "DT1AH = 3 clocks later");
    }

    [Test(Description = "DTPS1 divides the dead time clock: DT1AH = 1 at /4 is four TC1 clocks")]
    public void DeadTimePrescaler()
    {
        StartPwmA(COM1A0, dt1a: 0x10, dtps1: 2);
        RunTo(104);
        Assert.That(PinsAB(), Is.EqualTo("00"));
        RunTo(105);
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
        Cpu.WriteData(DDRB, 0x1f);
        Cpu.WriteData(DT1A, 0x80);
        Cpu.WriteData(OCR1C, 255);
        Cpu.WriteData(OCR1A, 128);
        EnablePck();
        Cpu.WriteData(TCCR1, PWM1A | COM1A0 | 4); // PCK/8: one count per CPU cycle
        Start(1);
        RunTo(1 + 256);
        Assert.That(PinsAB(), Is.EqualTo("00"), "BOTTOM: the inverse fell, OC1A waits");
        RunTo(1 + 257);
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
        RunTo(1 + 30);
        Cpu.WriteData(OCR1A, 20);
        Assert.That(Cpu.ReadData(OCR1A), Is.EqualTo(20), "reads the value written last");
        RunTo(1 + 49);
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.High), "the old value still holds");
        RunTo(1 + 50);
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.Low), "matched at the old value");
        RunTo(1 + 100 + 19);
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.High));
        RunTo(1 + 100 + 20);
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.Low), "the new value took over at OCR1C");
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
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.High));
        Cpu.WriteData(GTCCR, FOC1A);
        Assert.That(_portB.GetPinState(1), Is.EqualTo(PinState.High));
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
