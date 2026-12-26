using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AVR8Sharp.Core.Utils;
using Avr8Sharp.TestKit.Probes;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.TestKit;

/// <summary>
/// A fluent simulation harness for integration testing compiled AVR programs.
/// Supports loading Intel HEX files, raw assembly, or binary bytes and provides
/// execution control and FluentAssertions-based assertions.
/// <para>
/// For common boards (Arduino Uno, Mega, ATtiny85) use the pre-configured
/// subclasses: <see cref="Boards.ArduinoUnoSimulation"/>,
/// <see cref="Boards.ArduinoMegaSimulation"/>, <see cref="Boards.ATtiny85Simulation"/>.
/// </para>
/// </summary>
/// <example>
/// <code>
/// var sim = AvrTestSimulation.Create()
///     .WithFrequency(16_000_000)
///     .WithHex(File.ReadAllText("blink.hex"))
///     .AddGpio(GpioPort.PortBConfig, out var portB)
///     .AddUsart(UsartPeripheral.Usart0Config, out var serial)
///     .AddTimer(TimerPeripheral.Timer0Config);
///
/// sim.RunMilliseconds(500);
///
/// portB.Should().HavePinHigh(5);
/// serial.Should().Contain("Hello");
/// </code>
/// </example>
public class AvrTestSimulation
{
    private const ushort BreakOpcode = 0x9598;

    internal readonly AvrRunner Runner;

    public AvrCpu Cpu => Runner.Cpu;

    private NativeLutDecoder _decoder;

    private ClockPeripheral? _clock;

    // Cycle at which the current time-based run ends; FrequencyChanged rescales it when CLKPR changes mid-run
    private long _runTarget;

    // PORT register addresses of the GPIO ports mounted through AddGpio.
    private readonly HashSet<ushort> _mountedPorts = new();
    private UnmountedAccessMode _unmountedAccess = UnmountedAccessMode.Ignore;
    private bool _unmountedHooksInstalled;
    private readonly List<string> _warnings = new();

    // Low-I/O ports whose registers never overlap another peripheral on the ATmega parts.
    private static readonly (char Letter, GpioPortConfig Config)[] KnownPorts =
    [
        ('A', GpioPort.PortAConfig), ('B', GpioPort.PortBConfig), ('C', GpioPort.PortCConfig),
        ('D', GpioPort.PortDConfig), ('E', GpioPort.PortEConfig), ('F', GpioPort.PortFConfig),
        ('G', GpioPort.PortGConfig),
    ];

    /// <summary>
    /// Whether <see cref="UnmountedAccess"/> checks the GPIO register block of the ATmega ports. Boards
    /// whose low I/O space holds other peripherals (ATtiny) turn it off, since an address in that
    /// range is not necessarily a missing port there.
    /// </summary>
    protected virtual bool ChecksUnmountedPorts => true;

    /// <summary>
    /// What happens when firmware reads or writes PIN/DDR/PORT of a port that was never mounted with
    /// <see cref="AddGpio"/>. Defaults to <see cref="UnmountedAccessMode.Ignore"/>, which leaves the core
    /// untouched; the checking hooks are only installed once the mode is changed.
    /// </summary>
    public UnmountedAccessMode UnmountedAccess
    {
        get => _unmountedAccess;
        set
        {
            _unmountedAccess = value;
            if (value != UnmountedAccessMode.Ignore) InstallUnmountedHooks();
        }
    }

    /// <summary>Messages recorded in <see cref="UnmountedAccessMode.Warn"/> mode, one per distinct register and access kind.</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>
    /// Strict mode: accessing a register of an unmounted GPIO port throws
    /// <see cref="UnmountedIoAccessException"/> naming the register and address. Pass <c>false</c> to turn it off.
    /// </summary>
    public AvrTestSimulation WithStrict(bool strict = true)
    {
        UnmountedAccess = strict ? UnmountedAccessMode.Throw : UnmountedAccessMode.Ignore;
        return this;
    }

    /// <summary>The system clock (CLKPR), or <c>null</c> until <see cref="AddClock"/> or <see cref="AddWatchdog"/> adds one.</summary>
    public ClockPeripheral? Clock => _clock;

    public byte[] Data => Runner.Cpu.Mmio.Data;
    public MemoryView Memory => new(Runner.Cpu.Mmio.Data);

    /// <param name="flashSize">The flash in bytes.</param>
    /// <param name="sramBytes">The internal SRAM in bytes.</param>
    /// <param name="ramStart">The first SRAM address; given, the data space ends at the last SRAM byte, so an access beyond it stops the run.</param>
    protected AvrTestSimulation(int flashSize, int sramBytes, int ramStart = -1)
    {
        Runner = new AvrRunner(AvrRunner.ErasedFlash(flashSize), sramBytes, ramStart);
        _decoder = new NativeLutDecoder();
    }

    /// <summary>Creates a new blank simulation with the given flash and SRAM sizes.</summary>
    public static AvrTestSimulation Create(int flashSize = 0x8000, int sramBytes = 8192)
        => new(flashSize, sramBytes);

    // ── Program loading ──────────────────────────────────────────────────────

    /// <summary>
    /// Sets the CPU clock frequency (default: 16 MHz). With a <see cref="Clock"/> this is its
    /// <see cref="ClockPeripheral.BaseFrequency"/>, which the CLKPR prescaler then divides.
    /// </summary>
    public AvrTestSimulation WithFrequency(uint hz)
    {
        if (_clock != null) _clock.BaseFrequency = hz;
        else Runner.SetSpeed(hz);
        return this;
    }

    /// <summary>Loads a program from an Intel HEX string (output of gcc, avra, avr-objcopy, PyMCU, etc.).</summary>
    /// <param name="hexContent">The Intel HEX text.</param>
    /// <param name="erase">
    /// True, the default, erases the chip first: what the image does not name reads 0xFF, and an earlier
    /// image is gone. False writes the image over what flash holds: <c>WithHex(sketch).WithHex(bootloader, erase: false)</c>
    /// leaves both in flash.
    /// </param>
    public AvrTestSimulation WithHex(string hexContent, bool erase = true)
    {
        Runner.LoadHex(hexContent, erase);
        return this;
    }

    /// <summary>Assembles inline AVR assembly source and loads the result.</summary>
    public AvrTestSimulation WithAsm(string asmSource)
    {
        // The data segment starts at the chip's first SRAM address: 0x60 on the ATtinies
        var assembler = new AvrAssembler { DataStart = Runner.Cpu.RamStart };
        var bytes = assembler.Assemble(asmSource);
        if (assembler.Errors.Count > 0)
            throw new InvalidOperationException(
                "Assembly failed:\n  " + string.Join("\n  ", assembler.Errors));
        Runner.LoadProgram(bytes);
        return this;
    }

    /// <summary>Loads a raw program byte array (e.g. extracted from an ELF binary).</summary>
    public AvrTestSimulation WithProgram(byte[] bytes)
    {
        Runner.LoadProgram(bytes);
        return this;
    }

    /// <summary>
    /// Resets the CPU as the RESET pin would: PC=0, SP=RAMEND, SREG=0, pending interrupts cleared.
    /// Does not clear the loaded program. With a watchdog mounted, MCUSR keeps its flags and EXTRF is set.
    /// On a preset the reset then holds the chip for the time-out its clock fuses select (14 CK + 65 ms and
    /// the 16K CK of the crystal on an Arduino Uno or Mega, 14 CK + 64 ms on the ATtinies' internal oscillator):
    /// that time passes before this returns, so the cycle counter and the clock show it, and a run that follows
    /// starts at the first instruction. A watchdog reset during a run is held inside the run; a run that ends
    /// in the hold leaves the rest of it to the next run.
    /// Returns <c>this</c> for chaining.
    /// </summary>
    public AvrTestSimulation Reset()
    {
        Runner.Cpu.Reset();
        if (Runner.Cpu.InReset)
        {
            // No limit: the setter passes the whole hold
            Runner.Cpu.SleepLimit = NoSleepLimit;
            Runner.Cpu.SleepLimit = 0;
        }
        return this;
    }

    // ── Peripheral setup ─────────────────────────────────────────────────────

    /// <summary>Adds a GPIO port and returns an <see cref="GpioPort"/> for assertions and pin driving.</summary>
    public AvrTestSimulation AddGpio(GpioPortConfig config, out GpioPort port)
    {
        port = new GpioPort(Runner.Cpu, config);
        _mountedPorts.Add(config.PORT);
        return this;
    }

    /// <summary>Adds a USART and attaches a <see cref="SerialProbe"/> that captures all transmitted bytes.</summary>
    public AvrTestSimulation AddUsart(UsartConfig config, out SerialProbe serial)
    {
        var usart = new UsartPeripheral(Runner.Cpu, config, Runner.Speed);
        serial = new SerialProbe(usart);
        return this;
    }

    /// <summary>Adds a USART without a capture probe (use when you only need RX injection).</summary>
    public AvrTestSimulation AddUsart(UsartConfig config)
    {
        _ = new UsartPeripheral(Runner.Cpu, config, Runner.Speed);
        return this;
    }

    /// <summary>Adds a timer peripheral.</summary>
    public AvrTestSimulation AddTimer(TimerConfig config)
    {
        _ = new TimerPeripheral(Runner.Cpu, config);
        return this;
    }

    /// <summary>Adds a timer peripheral and returns the instance for further configuration.</summary>
    public AvrTestSimulation AddTimer(TimerConfig config, out TimerPeripheral timer)
    {
        timer = new TimerPeripheral(Runner.Cpu, config);
        return this;
    }

    /// <summary>Adds an EEPROM peripheral with a volatile in-memory backend.</summary>
    public AvrTestSimulation AddEeprom(EepromConfig config, out EepromPeripheral eeprom, uint eepromSize = 1024)
    {
        var backend = new EepromMemoryBackend(eepromSize);
        eeprom = new EepromPeripheral(Runner.Cpu, backend, config, Runner.Speed) { Clock = _clock };
        return this;
    }

    /// <summary>Adds an EEPROM peripheral (no out handle).</summary>
    public AvrTestSimulation AddEeprom(EepromConfig config, uint eepromSize = 1024)
    {
        var backend = new EepromMemoryBackend(eepromSize);
        _ = new EepromPeripheral(Runner.Cpu, backend, config, Runner.Speed) { Clock = _clock };
        return this;
    }

    /// <summary>Adds an SPI peripheral.</summary>
    public AvrTestSimulation AddSpi(SpiConfig config, out SpiPeripheral spi)
    {
        spi = new SpiPeripheral(Runner.Cpu, config, Runner.Speed);
        return this;
    }

    /// <summary>Adds a TWI (I²C) peripheral.</summary>
    public AvrTestSimulation AddTwi(TwiConfig config, out TwiPeripheral twi)
    {
        twi = new TwiPeripheral(Runner.Cpu, config, Runner.Speed);
        return this;
    }

    /// <summary>Adds an ADC peripheral.</summary>
    public AvrTestSimulation AddAdc(AdcConfig config, out AdcPeripheral adc)
    {
        adc = new AdcPeripheral(Runner.Cpu, config);
        return this;
    }

    /// <summary>
    /// Adds the system clock prescaler (CLKPR) at the current frequency. From then on the runner's speed
    /// and the time-based <c>Run*</c> methods follow the effective CPU frequency, and an EEPROM added
    /// later times its writes by it.
    /// </summary>
    public AvrTestSimulation AddClock(ClockConfig config, out ClockPeripheral clock)
    {
        var created = new ClockPeripheral(Runner.Cpu, Runner.Speed, config);
        clock = created;
        created.FrequencyChanged += hz =>
        {
            var old = Runner.Speed;
            Runner.SetSpeed(hz);
            // From the cycle the new frequency counts from: a CLKPS switch is active a cycle after its write
            var now = (long)Math.Min(created.FrequencyChangedAt, Runner.Cpu.Cycles);
            if (_runTarget > now) _runTarget = now + (long)((_runTarget - now) * (double)hz / old);
        };
        _clock = clock;
        return this;
    }

    /// <summary>
    /// Adds the watchdog together with its system clock. The peripheral owns MCUSR, so MCUSR reads
    /// PORF after this call and a CPU reset sets EXTRF (a watchdog reset sets WDRF).
    /// </summary>
    public AvrTestSimulation AddWatchdog(WatchdogConfig config, out WatchdogPeripheral watchdog)
    {
        var clock = _clock;
        if (clock == null) AddClock(ClockPeripheral.ClockConfig, out clock);
        watchdog = new WatchdogPeripheral(Runner.Cpu, config, clock);
        return this;
    }

    private void InstallUnmountedHooks()
    {
        if (_unmountedHooksInstalled || !ChecksUnmountedPorts) return;
        _unmountedHooksInstalled = true;
        var mmio = Runner.Cpu.Mmio;
        foreach (var (letter, config) in KnownPorts)
        {
            if (_mountedPorts.Contains(config.PORT)) continue;
            foreach (var (reg, address) in new[] { ("PIN", config.PIN), ("DDR", config.DDR), ("PORT", config.PORT) })
            {
                var name = $"{reg}{letter}";
                var portAddress = config.PORT;
                var portLetter = letter;
                // A port mounted later replaces the read hook and is skipped by the write hook.
                mmio.RegisterRead(address, a =>
                {
                    CheckUnmounted(portAddress, name, a, false, portLetter);
                    return mmio.Data[a];
                });
                mmio.RegisterWrite(address, (_, _, a, _) =>
                {
                    CheckUnmounted(portAddress, name, a, true, portLetter);
                    return false;
                });
            }
        }
    }

    private void CheckUnmounted(ushort portAddress, string name, ushort address, bool isWrite, char letter)
    {
        if (_unmountedAccess == UnmountedAccessMode.Ignore || _mountedPorts.Contains(portAddress)) return;
        var message = $"{name} (0x{address:X2}) {(isWrite ? "written" : "read")} but port {letter} is not mounted (use AddGpio)";
        if (_unmountedAccess == UnmountedAccessMode.Throw)
            throw new UnmountedIoAccessException(message, address, isWrite);
        if (!_warnings.Contains(message)) _warnings.Add(message);
    }

    // ── Execution ────────────────────────────────────────────────────────────

    // A loop that counts instructions has no target cycle: a sleeping CPU passes to its next clock event in
    // one step there, however far it is. The limit goes back to 0 afterwards, the safe value for any loop.
    private const ulong NoSleepLimit = ulong.MaxValue;

    /// <summary>
    /// Executes one decoded instruction and one CPU tick.
    /// Converts a raw <see cref="IndexOutOfRangeException"/> (PC out of flash) into an
    /// <see cref="InvalidOperationException"/> with diagnostic context.
    /// </summary>
    private void Step()
    {
        try
        {
            _decoder.Decode(Runner.Cpu);
            Runner.Cpu.Tick();
        }
        catch (IndexOutOfRangeException) when (OutOfFlashCrash() is { } crash)
        {
            throw crash;
        }
    }

    /// <summary>
    /// The diagnostic for an <see cref="IndexOutOfRangeException"/> raised with PC out of
    /// flash, or <c>null</c> when PC is in range and the exception is something else.
    /// </summary>
    private InvalidOperationException? OutOfFlashCrash()
    {
        var pc = Runner.Cpu.Pc;
        if (pc < Runner.Cpu.ProgramMemory.Length) return null;
        var flash = Runner.Cpu.ProgramMemory.Length * 2;
        return new InvalidOperationException(
            $"Simulation crashed: PC=0x{pc:X4} (byte addr 0x{pc * 2:X5}) is out of flash " +
            $"(flash={flash} bytes, 0x{flash:X}). " +
            $"Cycles={Runner.Cpu.Cycles}, SREG=0x{Runner.Cpu.Sreg:X2}, SP=0x{Runner.Cpu.Sp:X4}.");
    }

    /// <summary>
    /// <see cref="Step()"/> repeated until the cycle counter reaches <paramref name="target"/>,
    /// with one try/catch around the loop instead of one per instruction.
    /// </summary>
    private void StepUntilCycle(long target)
    {
        var cpu = Runner.Cpu;
        try
        {
            if (target > 0) _decoder.RunUntil(cpu, (ulong)target);
        }
        catch (IndexOutOfRangeException) when (OutOfFlashCrash() is { } crash)
        {
            throw crash;
        }
    }

    /// <summary>
    /// Runs the simulation for exactly <paramref name="cycles"/> CPU cycles.
    /// Returns <c>this</c> for chaining.
    /// </summary>
    public AvrTestSimulation RunCycles(long cycles)
    {
        var target = (long)Runner.Cpu.Cycles + cycles;
        if (!_counting)
            StepUntilCycle(target);
        else
        {
            if (target > 0) Runner.Cpu.SleepLimit = (ulong)target;
            while ((long)Runner.Cpu.Cycles < target)
                StepCounted();
        }
        return this;
    }

    /// <summary>
    /// Runs the simulation for <paramref name="ms"/> simulated milliseconds at the configured frequency.
    /// Returns <c>this</c> for chaining.
    /// </summary>
    public AvrTestSimulation RunMilliseconds(double ms)
        => RunSeconds(ms / 1000.0);

    /// <summary>
    /// Runs the simulation for <paramref name="us"/> simulated microseconds at the configured
    /// frequency. Fine-grained sibling of <see cref="RunMilliseconds"/>, for driving external
    /// stimuli with microsecond timing (a pin pulse, a sensor's response delay) between steps.
    /// Returns <c>this</c> for chaining.
    /// </summary>
    public AvrTestSimulation RunMicroseconds(double us)
        => RunSeconds(us / 1_000_000.0);

    private AvrTestSimulation RunSeconds(double seconds)
    {
        _runTarget = (long)Runner.Cpu.Cycles + (long)(seconds * Runner.Speed);
        while ((long)Runner.Cpu.Cycles < _runTarget)
        {
            // shortcut: a CLKPR change inside the last slice overshoots by up to one slice (100 us at the old clock); exact would need the decoder to stop on request
            var slice = _clock == null ? long.MaxValue : Math.Max(1, Runner.Speed / 10_000);
            // A CLKPS write still to take effect: run up to it, so that the rest of the run is counted at the new frequency
            if (_clock?.PendingSwitchAt is { } switchAt) slice = Math.Max(1, Math.Min(slice, (long)switchAt - (long)Runner.Cpu.Cycles));
            RunCycles(Math.Min(_runTarget - (long)Runner.Cpu.Cycles, slice));
        }
        return this;
    }

    /// <summary>
    /// Executes exactly <paramref name="count"/> instructions.
    /// Returns <c>this</c> for chaining.
    /// </summary>
    public AvrTestSimulation RunInstructions(int count)
    {
        Runner.Cpu.SleepLimit = NoSleepLimit;
        try
        {
            if (!_counting)
                for (var i = 0; i < count; i++)
                    Step();
            else
                for (var i = 0; i < count; i++)
                    StepCounted();
        }
        finally
        {
            Runner.Cpu.SleepLimit = 0;
        }
        return this;
    }

    /// <summary>
    /// Runs instructions until <paramref name="predicate"/> returns <c>true</c>,
    /// evaluated before each instruction.
    /// Throws <see cref="TimeoutException"/> if <paramref name="maxInstructions"/> is reached.
    /// Returns <c>this</c> for chaining.
    /// </summary>
    public AvrTestSimulation RunUntil(
        Func<AvrTestSimulation, bool> predicate,
        int maxInstructions = 100_000)
    {
        Runner.Cpu.SleepLimit = NoSleepLimit;
        try
        {
            for (var i = 0; i < maxInstructions; i++)
            {
                if (predicate(this))
                    return this;
                if (!_counting) Step(); else StepCounted();
            }
        }
        finally
        {
            Runner.Cpu.SleepLimit = 0;
        }
        throw new TimeoutException(
            $"RunUntil: predicate was not satisfied within {maxInstructions} instructions.");
    }

    /// <summary>
    /// Runs until a <c>BREAK</c> (0x9598) instruction is reached without executing it.
    /// Throws <see cref="TimeoutException"/> if <paramref name="maxInstructions"/> is reached.
    /// Returns <c>this</c> for chaining.
    /// </summary>
    public AvrTestSimulation RunToBreak(int maxInstructions = 100_000)
    {
        Runner.Cpu.SleepLimit = NoSleepLimit;
        try
        {
            for (var i = 0; i < maxInstructions; i++)
            {
                var pc = Runner.Cpu.Pc;
                if (Runner.Cpu.ProgramMemory[(int)pc] == BreakOpcode)
                    return this;
                if (!_counting) Step(); else StepCounted();
            }
        }
        finally
        {
            Runner.Cpu.SleepLimit = 0;
        }
        throw new TimeoutException(
            $"RunToBreak: BREAK instruction not reached within {maxInstructions} instructions.");
    }

    /// <summary>
    /// Runs until the program counter reaches <paramref name="byteAddress"/>.
    /// <para>
    /// <paramref name="byteAddress"/> is the byte offset into flash, as shown in
    /// <c>avr-objdump</c> / disassembly output (= <c>PC × 2</c>).
    /// Use <see cref="RunToWordAddress"/> if you prefer the word-index convention
    /// used by timer and interrupt vector configurations.
    /// </para>
    /// Returns <c>this</c> for chaining.
    /// </summary>
    public AvrTestSimulation RunToAddress(int byteAddress, int maxInstructions = 100_000)
        => RunUntil(s => (int)(s.Cpu.Pc * 2) == byteAddress, maxInstructions);

    /// <summary>
    /// Runs until the program counter equals <paramref name="wordAddress"/>.
    /// <para>
    /// <paramref name="wordAddress"/> is the word index into program memory — the same
    /// convention used by timer configs, interrupt vector addresses, and <c>cpu.Pc</c>.
    /// Use <see cref="RunToAddress"/> if you prefer the byte-offset convention from disassembly.
    /// </para>
    /// Returns <c>this</c> for chaining.
    /// </summary>
    public AvrTestSimulation RunToWordAddress(uint wordAddress, int maxInstructions = 100_000)
        => RunUntil(s => s.Cpu.Pc == wordAddress, maxInstructions);

    // ── Cycle-based helpers ───────────────────────────────────────────────────

    /// <summary>
    /// Runs instructions until <paramref name="predicate"/> returns <c>true</c>,
    /// evaluated before each instruction. Unlike <see cref="RunUntil(Func{AvrTestSimulation,bool},int)"/>
    /// the timeout is expressed in <paramref name="maxMs"/> of simulated time, making
    /// it easier to reason about firmware timing.
    /// </summary>
    public AvrTestSimulation RunUntilMs(
        Func<AvrTestSimulation, bool> predicate,
        double maxMs = 1000)
    {
        _runTarget = (long)Runner.Cpu.Cycles + (long)(maxMs / 1000.0 * Runner.Speed);
        if (_runTarget > 0) Runner.Cpu.SleepLimit = (ulong)_runTarget;
        try
        {
            while ((long)Runner.Cpu.Cycles < _runTarget)
            {
                if (predicate(this)) return this;
                if (!_counting) Step(); else StepCounted();
            }
            // The last step can pass a whole sleep: what it made true counts
            if (predicate(this)) return this;
        }
        finally
        {
            Runner.Cpu.SleepLimit = 0;
        }
        throw new TimeoutException(
            $"RunUntilMs: predicate was not satisfied within {maxMs} ms of simulated time " +
            $"({Runner.Cpu.Cycles} cycles elapsed).");
    }

    /// <summary>
    /// Wraps a text predicate so it is evaluated only when the captured output changed
    /// since the last call. The step loop polls the predicate once per instruction;
    /// rebuilding and scanning the whole text each time made long runs quadratic.
    /// </summary>
    private static Func<AvrTestSimulation, bool> OnSerialChange(
        Probes.SerialProbe serial, Func<string, bool> predicate)
    {
        var version = -1;
        var result = false;
        return _ =>
        {
            if (serial.Version != version)
            {
                version = serial.Version;
                result = predicate(serial.Text);
            }
            return result;
        };
    }

    /// <summary>
    /// Runs until the captured <paramref name="serial"/> text satisfies <paramref name="predicate"/>,
    /// or until <paramref name="maxMs"/> of simulated time elapses.
    /// </summary>
    public AvrTestSimulation RunUntilSerial(
        Probes.SerialProbe serial,
        Func<string, bool> predicate,
        double maxMs = 2000)
        => RunUntilMs(OnSerialChange(serial, predicate), maxMs);

    /// <summary>
    /// Runs until <paramref name="serial"/> contains the given <paramref name="text"/> as a substring,
    /// or until <paramref name="maxMs"/> of simulated time elapses.
    /// </summary>
    public AvrTestSimulation RunUntilSerial(
        Probes.SerialProbe serial,
        string text,
        double maxMs = 2000)
        => RunUntilMs(OnSerialChange(serial, t => t.Contains(text)), maxMs);

    /// <summary>
    /// Runs until <paramref name="serial"/> has received at least <paramref name="byteCount"/> bytes,
    /// or until <paramref name="maxMs"/> of simulated time elapses.
    /// </summary>
    public AvrTestSimulation RunUntilSerialBytes(
        Probes.SerialProbe serial,
        int byteCount,
        double maxMs = 2000)
        => RunUntilMs(_ => serial.ByteCount >= byteCount, maxMs);

    // ── Counting (full-run counters, fast path) ────────────────────────────────

    private ExecutionCounts? _counts;
    private bool _counting;
    private CountingDecoder _countingDecoder;

    /// <summary>
    /// The most recent <see cref="ExecutionCounts"/> produced by <see cref="EnableCounting"/>;
    /// stays readable after <see cref="DisableCounting"/>. <c>null</c> if counting was never on.
    /// </summary>
    public ExecutionCounts? Counts => _counts;

    /// <summary>
    /// Enables per-PC execution/cycle counting and branch taken/not-taken tracking on every
    /// subsequent <c>Run*</c> call, through <see cref="CountingDecoder"/>, a struct twin of
    /// the native LUT decoder, so it costs roughly a third of throughput rather than paying a
    /// per-instruction callback like <see cref="ProfilingDecoder"/>. Returns the live counters;
    /// calling again starts fresh arrays.
    /// </summary>
    public ExecutionCounts EnableCounting()
    {
        _counts = new ExecutionCounts(Runner.Cpu.ProgramMemory.Length);
        _countingDecoder = new CountingDecoder(_counts);
        _counting = true;
        return _counts;
    }

    /// <summary>Disables counting; later <c>Run*</c> calls take the plain fast path again.
    /// The collected counters remain readable through <see cref="Counts"/>.</summary>
    public AvrTestSimulation DisableCounting()
    {
        _counting = false;
        return this;
    }

    /// <summary>
    /// Runs exactly <paramref name="cycles"/> CPU cycles with counting on and returns the
    /// counters. If counting was already enabled the existing counters keep accumulating;
    /// otherwise a fresh set is enabled (and stays enabled, call <see cref="DisableCounting"/>
    /// to return to the plain path).
    /// </summary>
    public ExecutionCounts RunCyclesCounted(long cycles)
    {
        var counts = _counting ? _counts! : EnableCounting();
        RunCycles(cycles);
        return counts;
    }

    /// <summary>
    /// Counting twin of <see cref="RunUntil(Func{AvrTestSimulation,bool},int)"/>: enables
    /// counting if needed, runs until <paramref name="predicate"/> holds, and returns the
    /// counters. Throws <see cref="TimeoutException"/> if <paramref name="maxInstructions"/>
    /// is reached.
    /// </summary>
    public ExecutionCounts RunUntilCounted(
        Func<AvrTestSimulation, bool> predicate,
        int maxInstructions = 100_000)
    {
        var counts = _counting ? _counts! : EnableCounting();
        RunUntil(predicate, maxInstructions);
        return counts;
    }

    /// <summary>
    /// One counted instruction + tick; the <see cref="Step()"/> twin used while
    /// counting is enabled. Same crash diagnostics as the plain path.
    /// </summary>
    private void StepCounted()
    {
        try
        {
            _countingDecoder.Decode(Runner.Cpu);
            Runner.Cpu.Tick();
        }
        catch (IndexOutOfRangeException) when (OutOfFlashCrash() is { } crash)
        {
            throw crash;
        }
    }

    // ── Profiling (slow path) ─────────────────────────────────────────────────

    /// <summary>
    /// Slow-path step using a <see cref="ProfilingDecoder"/> that fires a callback before each instruction.
    /// The hot-path <see cref="Step()"/> is completely unaffected.
    /// </summary>
    private void StepProfiling(ProfilingDecoder decoder)
    {
        try
        {
            decoder.Decode(Runner.Cpu);
            Runner.Cpu.Tick();
        }
        catch (IndexOutOfRangeException) when (OutOfFlashCrash() is { } crash)
        {
            throw crash;
        }
    }

    /// <summary>Runs exactly <paramref name="cycles"/> CPU cycles through the profiling slow path.</summary>
    public AvrTestSimulation RunCyclesProfiled(long cycles, ProfilingDecoder decoder)
    {
        var target = (long)Runner.Cpu.Cycles + cycles;
        if (target > 0) Runner.Cpu.SleepLimit = (ulong)target;
        while ((long)Runner.Cpu.Cycles < target)
            StepProfiling(decoder);
        return this;
    }

    /// <summary>Runs <paramref name="ms"/> simulated milliseconds through the profiling slow path.</summary>
    public AvrTestSimulation RunMillisecondsProfiled(double ms, ProfilingDecoder decoder)
    {
        _runTarget = (long)Runner.Cpu.Cycles + (long)(ms / 1000.0 * Runner.Speed);
        if (_runTarget > 0) Runner.Cpu.SleepLimit = (ulong)_runTarget;
        while ((long)Runner.Cpu.Cycles < _runTarget)
            StepProfiling(decoder);
        return this;
    }

    /// <summary>Runs exactly <paramref name="count"/> instructions through the profiling slow path.</summary>
    public AvrTestSimulation RunInstructionsProfiled(int count, ProfilingDecoder decoder)
    {
        Runner.Cpu.SleepLimit = NoSleepLimit;
        try
        {
            for (var i = 0; i < count; i++)
                StepProfiling(decoder);
        }
        finally
        {
            Runner.Cpu.SleepLimit = 0;
        }
        return this;
    }

    /// <summary>
    /// Runs until <paramref name="predicate"/> returns <c>true</c> through the profiling slow path.
    /// Throws <see cref="TimeoutException"/> if <paramref name="maxInstructions"/> is reached.
    /// </summary>
    public AvrTestSimulation RunUntilProfiled(
        Func<AvrTestSimulation, bool> predicate,
        ProfilingDecoder decoder,
        int maxInstructions = 100_000)
    {
        Runner.Cpu.SleepLimit = NoSleepLimit;
        try
        {
            for (var i = 0; i < maxInstructions; i++)
            {
                if (predicate(this)) return this;
                StepProfiling(decoder);
            }
        }
        finally
        {
            Runner.Cpu.SleepLimit = 0;
        }
        throw new TimeoutException(
            $"RunUntilProfiled: predicate was not satisfied within {maxInstructions} instructions.");
    }
}
