# Quickstart

## Run a firmware image and capture its serial output

The lowest-level entry point is `AvrRunner`. Load an Intel HEX file and run cycles directly:

```csharp
using AVR8Sharp.Core.Peripherals;
using AVR8Sharp.Core.Utils;

var runner = new AvrRunner(new byte[0x8000], 2048);   // flash image, SRAM bytes
runner.SetSpeed(16_000_000);
runner.LoadHex(File.ReadAllText("firmware.hex"));

// Add a USART and capture its output
var usart = new UsartPeripheral(runner.Cpu, UsartPeripheral.Usart0Config, runner.Speed);
usart.OnByteTransmit = b => Console.Write((char)b);

// Run 16 000 cycles (1 ms at 16 MHz)
runner.Run(16_000);
```

`Run(cycles)` runs whole instructions until that many more cycles have passed, and
`RunUntil(cycle)` runs to an absolute value of `Cpu.Cycles`. Both carry the overshoot of
the last instruction into the next call, so many small slices do not drift. `Execute()`
runs one work unit: 500,000 cycles unless `SetWorkUnitCycles` changed it.

`LoadHex` is lenient: it skips malformed lines and drops bytes beyond the end of flash.
`TryLoadHex` loads the image only if it is clean and fits, and leaves flash untouched
otherwise:

```csharp
if (!runner.TryLoadHex(File.ReadAllText("firmware.hex"), out var info))
    throw new InvalidDataException(string.Join("\n", info.Errors));
```

`AvrRunner` does not reset the CPU when it loads a new image. Call `runner.Cpu.Reset()`
after a reload.

## Use a board preset (recommended)

Board presets wire up the chip's peripherals automatically:

```csharp
using Avr8Sharp.TestKit.Boards;

var uno = new ArduinoUnoSimulation();
uno.WithHex(File.ReadAllText("sketch.hex"));
uno.RunMilliseconds(500);

Console.WriteLine(uno.Serial.Text);     // all bytes sent via USART0
```

Available presets:

| Class | Chip | Flash | SRAM | Ports | Timers | Serial |
|---|---|---|---|---|---|---|
| `ArduinoUnoSimulation` | ATmega328P | 32 KB | 2 KB | B, C, D | 0–2 | 1 (USART0) |
| `ArduinoMegaSimulation` | ATmega2560 | 256 KB | 8 KB | A–L | 0–5 | 4 (USART0–3) |
| `ATtiny85Simulation` | ATtiny85 | 8 KB | 512 B | B | 0, 1 | USI |
| `ATtiny13Simulation` | ATtiny13 | 1 KB | 64 B | B | 0 | none |
| `ATtinyX4Simulation.ATtiny84()` | ATtiny84 | 8 KB | 512 B | A, B | 0, 1 | USI |
| `ATtinyX4Simulation.ATtiny44()` | ATtiny44 | 4 KB | 256 B | A, B | 0, 1 | USI |
| `ATtinyX4Simulation.ATtiny24()` | ATtiny24 | 2 KB | 128 B | A, B | 0, 1 | USI |

Every preset also mounts the EEPROM, the ADC, the analog comparator, the watchdog, CLKPR
and PRR; [Peripherals](../peripherals/index.md) lists the rest. The ATtiny x4 variants share
one class and are created with the static methods:

```csharp
var tiny84 = ATtinyX4Simulation.ATtiny84();
tiny84.WithHex(File.ReadAllText("firmware.hex"));
tiny84.RunMilliseconds(100);
tiny84.PortA.Should().HavePinHigh(0);
```

## Drive a test with the TestKit

The TestKit wraps the simulation in a fluent harness with probes and assertions:

```csharp
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

var uno = new ArduinoUnoSimulation();
uno.WithHex(File.ReadAllText("blink.hex"));

// Wait up to 2 s of simulated time for "Hello" to appear on Serial
uno.RunUntilSerial(uno.Serial, "Hello");

uno.Serial.Should().Contain("Hello");
uno.PortB.Should().HavePinHigh(5);     // LED_BUILTIN on Arduino Uno
```

For bounded, never-hanging runs and CPU-health checks, see
[Firmware testing with the TestKit](../guides/testkit.md).

## Load raw assembly inline

The TestKit can assemble and load AVR assembly directly in tests:

```csharp
var sim = AvrTestSimulation.Create()
    .WithAsm(@"
        ldi r16, 42
        out 0x05, r16    ; write 42 to PORTB
        break
    ");

sim.RunToBreak();
Assert.That(sim.Data[0x25], Is.EqualTo(42));
```
