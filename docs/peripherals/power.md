# Sleep, clocks and power

This page covers what stops and starts the CPU and the peripheral clocks: the sleep modes, the
power reduction register, the clock prescaler and the watchdog. The board presets wire all of
them; a custom board adds them as shown at the end of each section.

## Sleep

`SLEEP` with the SE bit set stops the CPU until an interrupt wakes it, as on the chip. With SE
clear it does nothing. This matters to any firmware that calls `sleep_mode()`, `sleep_cpu()` or
a low-power library between events: before 2.0 the instruction returned at once and the main
loop ran flat out.

While the CPU sleeps, its program counter stays on the `SLEEP` and no instruction runs.
Simulated time still passes and the peripherals whose clocks are running carry on. The host
sees the state on the CPU:

- `Cpu.IsSleeping` is true from the `SLEEP` until the wake-up.
- `Cpu.SleepMode` is the mode of the current sleep, or of the last one (`SleepMode.Idle`,
  `AdcNoiseReduction`, `PowerDown`, `PowerSave`, `Standby`, `ExtendedStandby`).
- `Cpu.OnSleep` is raised once on entry, with the raw value of the mode bits.

```csharp
var uno = new ArduinoUnoSimulation();
uno.WithHex(File.ReadAllText("sleep.hex"));   // enables PCINT0 on PB0, then sleeps in power-down
uno.Cpu.OnSleep += modeBits => Console.WriteLine($"SLEEP, SM = {modeBits}, cycle {uno.Cpu.Cycles}");

uno.RunMilliseconds(10);
Assert.That(uno.Cpu.IsSleeping, Is.True);
Assert.That(uno.Cpu.SleepMode, Is.EqualTo(SleepMode.PowerDown));

uno.PortB.SetPinValue(0, true);   // a pin change on PB0 wakes it; the ISR runs
uno.RunMilliseconds(2);
```

The presets set where the chip keeps SE and the mode bits (`Cpu.SleepConfig`): SMCR on the
megas, which is the default, and MCUCR on the ATtinies (`SleepConfig.McucrTiny`,
`SleepConfig.McucrTinyX4`). A custom ATtiny board sets it too.

### What each mode stops

Each peripheral runs on one of three clocks, and each mode stops some of them, after the
datasheet's table of active clock domains:

| Mode | Stopped | Still running |
|---|---|---|
| Idle | the CPU | every peripheral |
| ADC noise reduction | the CPU and clkI/O: the timers, USART, SPI, TWI, USI | the ADC, Timer/Counter2 on its crystal, the watchdog |
| Power-down, standby | every peripheral clock | the watchdog |
| Power-save, extended standby | every peripheral clock but Timer/Counter2's | Timer/Counter2, on its crystal or on the I/O clock, and the watchdog |

A stopped peripheral freezes: its counters stand still, it sets no flag and it wakes nothing.
So in power-down the Timer0 overflow behind `millis()` no longer wakes the chip every
millisecond, and the analog comparator, whose output is clocked by clkI/O, wakes it from idle
only. Some functions need no clock and work in every mode: the pin change interrupts, the low
level of the external interrupts, the TWI address match (stopped only by PRTWI) and the USI
start condition detector.

Two sources follow rules of their own:

- **Edges on INTn.** Where the chip detects them with the I/O clock, an edge does nothing in the
  modes that stop that clock: INT7:4 of the ATmega2560 and INT0 of the ATtinies. INT3:0 of the
  ATmega2560 detect edges without a clock and wake the chip from every mode, and so do INT0
  and INT1 of the ATmega328P. The older datasheets of that chip say its edges need the clock;
  Atmel's support called that an error of the datasheet in 2013 and again in 2015, people have
  measured the wake-up, and the 2020 edition says "the edge interrupt ... detected
  asynchronously". `ExternalInterrupt.EdgeNeedsIoClock` is the switch, one per interrupt.
- **EEPROM ready and SPM ready** wake the chip from idle and ADC noise reduction only. In the
  deeper modes the request waits and is served once something else has woken the chip.
- **The USI counter overflow** wakes the chip from idle only: in ADC noise reduction and
  power-down the USI's clock is stopped, so its counter and data register stand still and a
  master's USCK edges neither count nor shift; only the start condition detector, which is
  asynchronous, works there and wakes the chip.

Entering ADC noise reduction or idle starts a conversion when the ADC is enabled in single
conversion mode. With ADIE set, the end of that conversion wakes the CPU.

### Waking up

An enabled interrupt wakes the CPU when the I bit is set. The request starts the oscillator:
the start-up time passes first (in power-down and power-save; six cycles in standby and
extended standby; none in idle and ADC noise reduction), then the CPU stays halted for four
more cycles, runs the interrupt routine and resumes after the `SLEEP`. `IsSleeping` is true
until the start-up time is over, and the clocks of the peripherals come back at that moment.
With I clear nothing wakes it; a reset does.

A low level on INTn that ends before the start-up time is over still wakes the chip, but no
interrupt is served, as on the chip: the request is looked at again once the oscillator runs.

In the deep sleep modes the digital input of a pin is clamped low unless something keeps
it on, and there is one answer per pin: the input stays on while any term of the pin's row
in the port tables holds, which is its external interrupt enabled, its pin change bit set
together with the group's PCIE bit, or USISIE on the USI's pins. Every user of the pin sees
the same clamped or live signal.

So the input of an asynchronous INTn pin whose interrupt is not enabled, and which no pin
change interrupt keeps on, is clamped (INT0 and INT1 of the ATmega328P, INT3:0 of the
ATmega2560): edges on the pin are not seen, and on waking the release of the clamp sets INTFn
as the edge mode selects, when the pin is high in rising mode, when it was high as the sleep
began in falling mode. Firmware that enables the interrupt after waking finds a flag it did
not expect, as the datasheet warns.

A pin change pin whose input is clamped (its PCMSK bit set, the group's PCIE bit clear, no
INTn enabled on it) hears no edge during the sleep, and the clamp itself is a change the pin
change logic sees, so PCIFn is set if the pin was high as the sleep began or is high as it
ends. The USI's start detector hears SDA and SCL in sleep only while USISIE is set or a pin
change interrupt keeps the pins on.

The inputs are clamped in power-down, power-save, standby and, on the megas, extended
standby: the section that defines the clamp names three modes, but the sleep chapter calls
extended standby identical to power-save and disables the input buffers in every mode that
stops both the I/O and the ADC clocks, and the two statements win over the list.

`Cpu.OscillatorStartUpCycles` is that start-up time, from the clock fuses, in cycles of the
clock source as the datasheets give it: the Uno and Mega presets set 16,384 (their 16 MHz
crystal), the ATtiny presets 6 (the internal RC oscillator). It is divided by the CLKPR
setting in force when the chip wakes, so with CLKPR at 8 the 16K CK of an Uno last 2,048 CPU
cycles. It is 0 on a custom board until set.

### Running a sleeping chip

A run passes a sleep in one step, up to the next clock event or the end of the run, so a chip
that sleeps most of the time costs little host time. That holds for every run of `AvrRunner`,
with any decoder, and for every run of the TestKit. A run never goes past its target because
of a sleep or of a wake-up.

The TestKit runs that count instructions (`RunInstructions`, `RunUntil`, `RunToBreak` and
their profiled twins) have no target, so a sleeping chip passes to its next clock event in
one instruction, however far that is: a second asleep costs a handful of instructions of the
`maxInstructions` limit, not sixteen million.

A loop of your own that calls `Decode` and `Tick` sets `Cpu.SleepLimit` first: the cycle the
loop stops at, or `ulong.MaxValue` to let a sleep pass to the next clock event whatever the
distance. At 0, the default, a sleeping CPU advances one cycle per `Decode`, which is always
correct and slow.

## Reset

A reset puts every register and pin in its reset state at once and then holds the chip for
the time-out its clock fuses select: the start-up time of the clock source and 14 clocks, plus
0, 4.1 or 65 ms counted on the watchdog oscillator ("the start-up sequence for the clock
includes both the time-out delay and the start-up time when the device starts up from
reset"). An Uno or a Mega with its crystal waits 16,384 + 14 clocks and 65 ms, 1,040,398
cycles at 16 MHz; the ATtiny presets wait 64 ms. No instruction runs and no peripheral counts
meanwhile, and every time base starts at the release: the timers' prescaler, the watchdog,
the ADC clock.

`Cpu.InReset` is true while the chip is held and `Cpu.ResetDelayCycles` is the length of the
hold (0 on a custom board without fuses, so a bare `Cpu` restarts at once). A loop that sets
`Cpu.SleepLimit` passes the hold up to its limit and never overshoots; with no limit `Cycles`
jumps by the delay. `AvrTestSimulation.Reset()` returns after the hold, so `Reset()` followed
by `RunMilliseconds(50)` is still 50 ms of execution, and the clock shows the time-out that
went by. A watchdog reset in the middle of a run is passed inside the run: firmware that
resets itself every 16 ms restarts every 80 ms on an ATtiny preset, as the chip does.
Building a simulation is the power-on, with time zero at the release.

The reset cause is in MCUSR: a reset by the host is an external one (EXTRF), the watchdog's
own sets WDRF, and `WatchdogPeripheral.BrownOutReset()` raises a brown-out reset (BORF) for a
host that models the supply. Each counts its time-out from where its datasheet paragraph does: a host's
`Reset()` is the moment the RESET pin is released, `BrownOutReset()` the moment VCC rises above
the trigger level again, and the watchdog's own reset adds the "short reset pulse of one CK
cycle duration" on whose falling edge the time-out starts.

BODS, the bit that switches the brown-out detector off for a sleep, can only be set by its
timed sequence (BODS and BODSE together, then BODS alone within four cycles) and reads as one
for three cycles after that. Every timed sequence counts the same way (CLKPCE, IVCE, WDCE,
EEMPE, BODSE, JTD, SPMEN): the second write is taken up to the fourth cycle after the first,
and the enable bit reads one until the end of that cycle. A sleep entered while BODS is active, with the BODLEVEL fuses
enabling the detector and in a mode where BODS acts, wakes more slowly: in 60 µs on the
ATmega328P, ATtiny24/44/84 and ATtiny13A ("approximately 60 µs"), or the start-up time where
that is longer, and in the time of a reset on the ATtiny25/45/85 ("the same as that for wakeing
up from RESET"). The ATmega2560 has no BODS.

## Clock gates and the power reduction register

The power reduction register (PRR; PRR0 and PRR1 on the ATmega2560) stops the clock of single
peripherals. `power_timer0_disable()` and its siblings now work, which matters beyond power
figures: `LowPower.idle()` with the timers switched off relies on PRR to keep Timer0 from waking
the CPU every millisecond. A set bit freezes the peripheral, as a sleep mode does; clearing it
lets it carry on, and a reset clears the register. "The current state of the peripheral is
frozen and the I/O registers can not be read or written": while the bit is set a write to a
register of the peripheral changes nothing (a one written to a flag does not clear it), and a
read returns what the register holds without a side effect (UDR does not advance, the 16-bit
TEMP latch and the ADCL lock do not move). So set a peripheral up after `power_xxx_enable()`,
not before. In a register that two peripherals share only the bits of the stopped one are
frozen: TIMSK and TIFR of the ATtiny85, ACME in ADCSRB, and GTCCR, whose prescaler bits are not
part of a timer. What happens on the pins of a stopped peripheral waits for its clock as well:
an SS level is looked at when PRSPI is cleared, a TWI master waiting for SCL takes the rise
then, and a START that waited for the bus goes out if the bus is free. PRTIM2 does not stop
Timer/Counter2 on its crystal: it "shuts down the Timer/Counter2 module in synchronous mode".

Both mechanisms work through `ClockGate`, the clock of one peripheral. A host that writes a
peripheral of its own uses it to get the same behaviour without code of its own:

- `Cpu.CreateClockGate(kind)` gives the peripheral a clock. The kind says which sleep modes
  stop it: `ClockKind.Io`, `ClockKind.Adc` or `ClockKind.Asynchronous`.
- `ClockGate.Cycles` counts the cycles this clock has run: the CPU's cycles less the time it
  was stopped. Count elapsed time in it instead of `Cpu.Cycles`.
- `Cpu.ScheduleClockEvent(callback, cycles, clock)` schedules an event in cycles of that clock.
  While the clock is stopped the event waits and keeps the cycles it had left, and its
  `ClockEventHandle` stays valid.
- `ClockGate.PowerReduced` is the peripheral's bit in a power reduction register.
  `PowerReductionPeripheral` sets it from the register the firmware writes.

```csharp
public sealed class TickCounter
{
    private readonly Cpu _cpu;
    private readonly Action _tick;

    public ClockGate Clock { get; }
    public int Ticks { get; private set; }

    public TickCounter(Cpu cpu)
    {
        _cpu = cpu;
        _tick = Tick;
        Clock = cpu.CreateClockGate(ClockKind.Io);   // stops in every mode below idle
        cpu.OnPeripheralReset += Start;               // a reset drops the events that were waiting
        Start();
    }

    private void Start() => _cpu.ScheduleClockEvent(_tick, 1000, Clock);

    private void Tick()
    {
        Ticks++;
        _cpu.ScheduleClockEvent(_tick, 1000, Clock);
    }
}
```

To put it behind a PRR bit on a custom board, pass its gate to the register with the others.
Each argument is the gate behind one bit, from bit 0 up, and `null` marks a bit with no model:

```csharp
var sim = AvrTestSimulation.Create(0x8000, 2048)
    .AddTimer(TimerPeripheral.Timer0Config, out var timer0);
var counter = new TickCounter(sim.Cpu);

// ATmega328P PRR: PRADC, PRUSART0, PRSPI, PRTIM1, -, PRTIM0, PRTIM2, PRTWI. Bit 4 is unused
// on the chip, so a custom peripheral can take it here.
_ = new PowerReductionPeripheral(sim.Cpu, PowerReductionPeripheral.MegaPrr,
    null, null, null, null, counter.Clock, timer0.ClockGate);
```

The built-in peripherals expose their gate as `ClockGate` (`TimerPeripheral`,
`UsartPeripheral`, `SpiPeripheral`, `TwiPeripheral`, `AdcPeripheral`, `UsiPeripheral`,
`AttinyTimer1Peripheral`). The register addresses of the supported chips are constants on
`PowerReductionPeripheral`: `MegaPrr`, `Mega2560Prr1`, `Attiny85Prr`, `AttinyX4Prr` and
`Attiny13Prr`.

## Clock prescaler

`ClockPeripheral` models CLKPR, through which firmware divides its clock
(`clock_prescale_set`, or the CKDIV8 fuse that ATtinies ship with). `Frequency` is the
effective CPU clock, `BaseFrequency` the oscillator before the prescaler, and
`FrequencyChanged` is raised with the new CPU frequency whenever CLKPR, a reset or
`BaseFrequency` changes it. The elapsed time stays continuous: the cycles counted so far ran
at the old frequency. A CLKPS write takes the switching time of the datasheets ("it takes
between T1 + T2 and T1 + 2*T2 before the new clock frequency is active"), at its lower bound:
the cycle after the write keeps the old period, and the new division is active, and
`FrequencyChanged` raised, from the end of that cycle (`FrequencyChangedAt`). `Prescaler`
reports the division CLKPS selects as soon as it is written; `Frequency` the CPU clock's.

Everything that converts time to cycles has to follow it. On the presets this is done: the
TestKit's `RunMilliseconds`, `RunMicroseconds` and the waits built on them, the EEPROM write
time, the watchdog timeout, the self-programming time, the ATtiny85 Timer1 and the Uno and Mega
Timer2 all follow the effective frequency, and a timed run that is in progress rescales the
cycles it has left. A host that steps a fixed number of cycles per sample follows it the same
way:

```csharp
var tiny = new ATtiny85Simulation();
tiny.Clock!.Ckdiv8 = true;   // the fuse as the chip ships: CLKPR resets to divide by 8
tiny.Clock.FrequencyChanged += hz => Console.WriteLine($"CPU clock now {hz} Hz");

tiny.WithHex(File.ReadAllText("firmware.hex"));
tiny.RunMilliseconds(100);   // 100 ms at whatever clock the firmware selects
```

`Ckdiv8` is off by default, as on an Arduino. On a preset the low fuse sets it too:
`tiny.SelfProgramming.LowFuse = 0x62` is the chip as it leaves the factory. `WithFrequency` on
a preset sets `BaseFrequency`. A CLKPR write inside the last 100 microseconds of a timed run can
make the run overshoot by up to that much.

**OSCCAL.** While the low fuse selects the calibrated RC oscillator (the ATtinies' factory
setting, CKSEL = 0010 on the megas), a write to OSCCAL moves its frequency and the CPU clock's: the model follows the typical curve of each datasheet's figure, with its two
overlapping ranges, relative to the frequency at the calibration byte
(`ClockPeripheral.OscillatorCalibration`, which OSCCAL holds after a reset). `Frequency` and
`FrequencyChanged` report the result, and timed runs follow it. With a crystal or an external
clock selected by the low fuse (the Uno and Mega presets' crystal), or `InternalOscillator`
cleared, OSCCAL does not move the CPU clock. The frequency a host gives with `WithFrequency` is
the clock's at the calibration value. Every chip times its EEPROM and flash writes with the RC oscillator,
whatever the clock is ("these write times will be affected accordingly"): on the oscillator a
write lasts the same number of CPU cycles at any OSCCAL, and on a crystal or an external clock
it lasts longer as OSCCAL slows the oscillator (`ClockPeripheral.RcOscillatorFactor`, from each
chip's typical curve, the megas' included).

`UsartPeripheral.BaudRate`, `SpiPeripheral.SpiFrequency` and `TwiPeripheral.SclFrequency` follow
the clock on the presets; the timing of all three is in cycles and does not depend on it.

Without the TestKit, `AvrBuilder.AddClock` creates the prescaler at the runner's speed and
makes `AvrRunner.Speed` follow it. Give the clock to the watchdog and to the EEPROM:

```csharp
var runner = AvrBuilder.Create(0x8000, 2048)
    .SetSpeed(16_000_000)
    .AddClock(ClockPeripheral.ClockConfig, out var clock)
    .AddWatchdog(WatchdogPeripheral.WatchdogConfig, clock, out var watchdog)
    .AddEeprom(EepromPeripheral.EepromConfig, new EepromMemoryBackend(1024), out var eeprom)
    .Build();
eeprom.Clock = clock;   // write times follow CLKPR
```

`ClockPeripheral.AttinyClockConfig` places CLKPR where the ATtiny13, ATtiny25/45/85 and
ATtiny24/44/84 have it; `ClockConfig` is the megas'.

## Watchdog

The watchdog counts periods of its 128 kHz oscillator, so its timeout is exact at any CPU
clock and follows CLKPR. Setting WDE needs no timed sequence; clearing it does, and so does
changing the prescaler on the megas and the ATtiny13A. On the ATtiny85 and ATtiny24/44/84 the
prescaler is written freely while WDTON is unprogrammed ("How to Change Time-out: No
limitations", Table 8-1), so `WDTCR = _BV(WDIE) | _BV(WDP2) | _BV(WDP1)` sets one second; with
WDTON programmed it needs the timed sequence. Only WDR restarts the count: a write of WDTCSR starts it when the
watchdog was stopped and otherwise leaves it where it is, with the time-out moved to the
prescaler now selected, so a shorter one whose time has already passed times out at once. On the
ATtiny85 and ATtiny24/44/84 the reserved prescaler values 1010 to 1111 select the longest valid
one, 1024K cycles, as their note "one of the valid settings below 0b1010 will be used" allows;
on the megas and the ATtiny13A, whose tables only say "Reserved", the time-out goes on doubling.

In interrupt and system reset mode (WDIE and WDE both set) the first time-out raises the
interrupt and the next one resets. On the ATmega328P, ATmega2560 and ATtiny13A WDIE stays set
until the WDT vector runs, which clears it, and a second time-out before that resets the chip;
on the ATtiny85 and ATtiny24/44/84 the time-out itself clears WDIE, as their datasheets say. A
programmed WDTON keeps WDE at one and, on every chip but the ATtiny85, WDIE at zero; the
ATtiny85's datasheet only keeps the watchdog enabled, so there WDIE can still be set and the
first time-out interrupts before the next one resets.

After a watchdog reset, or any reset with WDRF still set in MCUSR, the watchdog stays on: WDE
reads 1 with the prescaler at its reset value until the firmware clears WDRF and then WDE.
Firmware that never clears WDRF therefore resets every 16 ms, as on the chip.

A real Uno hides this from a sketch, because Optiboot runs first after every reset, clears
MCUSR and turns the watchdog off (the Mega 2560's bootloader does the same). A preset runs the
sketch without a bootloader, so it shows the chip's behaviour. `BootloaderClearsReset` models
the board instead: the sketch then finds MCUSR at 0 and the watchdog off after every reset.

```csharp
var uno = new ArduinoUnoSimulation();
uno.Watchdog.BootloaderClearsReset = true;   // behave like a Uno with Optiboot
uno.WithHex(File.ReadAllText("sketch.hex"));
uno.RunMilliseconds(500);
```

It is off by default. Leave it off when the bootloader itself runs in the emulator (see
[Self-programming and bootloaders](self-programming.md)), since that code clears MCUSR on its
own. `Tiny85WatchdogConfig`, `Tiny13WatchdogConfig` and `TinyX4WatchdogConfig` are the ATtiny
configurations; the presets use them.
