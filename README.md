# Avr8Sharp

![Build Status](https://github.com/PyMCU/avr8sharp/actions/workflows/ci.yml/badge.svg)
[![NuGet](https://img.shields.io/nuget/v/Avr8Sharp.svg)](https://www.nuget.org/packages/Avr8Sharp)
![License](https://img.shields.io/badge/license-BUSL--1.1-blue.svg)
![.NET Version](https://img.shields.io/badge/.NET-10.0-purple)

**Avr8Sharp** is a high-performance emulator for the **AVR 8-bit microcontroller** family,
written entirely in modern **C# (.NET 10)**. It runs real, unmodified Arduino and AVR
firmware — and is designed as a deterministic **firmware testkit** for validating the output
of the [PyMCU](https://docs.pymcu.org) compiler in CI.

It is a C# port and re-imagination of [avr8js](https://github.com/wokwi/avr8js) by
Uri Shaked, with accuracy fixes and .NET-specific optimizations.

```bash
dotnet add package Avr8Sharp
dotnet add package Avr8Sharp.TestKit   # fluent harness for firmware tests
```

```csharp
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

var uno = new ArduinoUnoSimulation();
uno.WithHex(File.ReadAllText("sketch.hex"));
uno.RunMilliseconds(500);

uno.PortB.Should().HavePinHigh(5);    // LED_BUILTIN
uno.Serial.Should().Contain("Hello");
```

---

## Supported chips

| Board preset | Chip | Flash | SRAM | Timers | Serial |
|---|---|---|---|---|---|
| `ArduinoUnoSimulation` | ATmega328P | 32 KB | 2 KB | 0–2 | USART0 |
| `ArduinoMegaSimulation` | ATmega2560 | 256 KB | 8 KB | 0–5 | USART0–3 |
| `ATtiny85Simulation` | ATtiny85 | 8 KB | 512 B | TC0, TC1 (with PLL) | USI |
| `ATtiny13Simulation` | ATtiny13 | 1 KB | 64 B | TC0 | none |
| `ATtinyX4Simulation` | ATtiny24/44/84 | 2/4/8 KB | 128/256/512 B | TC0, TC1 (16-bit) | USI |

Every preset also mounts the EEPROM, the ADC, the analog comparator, the watchdog, the clock
prescaler (CLKPR) and the power reduction register. The Uno and Mega add SPI and TWI. Flash
self-programming (SPM, fuses, signature, boot section) is on the Uno, the Mega and the
ATtiny85. The ATtinies have no USART; their serial interface is the USI, played through the
pins.

Other AVR 8-bit devices can be modelled with `AvrTestSimulation.Create()` and custom
peripheral configs, within the limits listed on the
[compatibility page](docs/compat/index.md).

## Features

- **Full AVR Enhanced instruction set** — all ATmega328P / ATmega2560 instructions
- **Datasheet-accurate flags** — half-carry, overflow, sign, and carry verified against
  Microchip datasheets; accuracy bugs from avr8js corrected
- **Board presets** — Uno, Mega 2560, ATtiny85, ATtiny13 and ATtiny24/44/84 with their
  peripherals wired up
- **Peripherals** — GPIO, USART, Timers (8/16-bit, Timer2 on a watch crystal), SPI, TWI (I²C),
  ADC, analog comparator, EEPROM, USI, Watchdog, clock prescaler, power reduction, SPM
- **Sleep modes**: `SLEEP` stops the CPU, each mode stops the clocks the chip stops, and an
  interrupt wakes it
- **Serial on the pins**: the USART, SPI and USI drive and read their pins, so two emulated
  chips can be wired to each other
- **Bootloaders**: flash self-programming, fuses, lock bits and signature; Optiboot runs
- **Fluent TestKit** — `RunUntilSerial`, `RunToBreak`, `RunUntilMs` with bounded,
  never-hanging runs
- **FluentAssertions extensions** — CPU, GPIO, memory, and serial probe assertions
- **Inline assembly** — load and run short assembly snippets without an external toolchain
- **AOT-friendly** — trimmable and NativeAOT-compatible

## Getting Started

```bash
git clone https://github.com/PyMCU/avr8sharp.git
cd avr8sharp
dotnet restore
dotnet build
```

**Run the tests:**

```bash
dotnet test
```

## TestKit

```csharp
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

var uno = new ArduinoUnoSimulation();
uno.WithHex(File.ReadAllText("blink.hex"));

// Blocks until "PASS" appears on Serial, or throws TimeoutException after 5 s
uno.RunUntilSerial(uno.Serial, "PASS", maxMs: 5000);

uno.Serial.Should().Contain("PASS");
uno.PortB.Should().HavePinHigh(5);
```

### Validating firmware in CI

```csharp
[Test]
public void Firmware_output_matches_expected()
{
    var mega = new ArduinoMegaSimulation();
    mega.WithHex(File.ReadAllText("firmware.hex"));

    mega.RunUntilSerial(mega.Serial0, "done", maxMs: 3000);

    mega.Serial0.Should().Contain("done");
    // Cycle-count regression guard — deterministic across machines
    Assert.That(mega.Cpu.Cycles, Is.LessThanOrEqualTo(1_000_000));
}
```

## Solution structure

| Project | Description |
|---|---|
| `src/Avr8Sharp` | Core library — CPU, instruction decoders, peripherals |
| `src/Avr8Sharp.TestKit.Core` | Test harness (`AvrTestSimulation`), board presets, probes; no FluentAssertions dependency |
| `src/Avr8Sharp.TestKit` | FluentAssertions `.Should()` extensions on top of TestKit.Core |
| `src/Avr8Sharp.Native` | C ABI over the TestKit, built with NativeAOT |
| `bindings/python` | Python package over the C ABI (see its README) |
| `tests/Avr8Sharp.Tests` | Unit and integration tests |

## Architecture notes

- **Instruction decoder:** 65 536-entry flat LUT of `delegate*` function pointers —
  O(1) dispatch with no opcode branch (`NativeLutDecoder`)
- **SREG lazy evaluation:** arithmetic flags written to a split field (`_sregArith`);
  I/T flags always accurate in `_ram[95]` — avoids redundant flag computation
- **ProcessClockEvents O(1):** circular deque with `_clockHead` pointer; no array shift
  on timer reprogramming
- **MmioController inline chains:** up to 4 write hooks per address stored inline in a
  value struct — no closure allocations

## Roadmap

### Core / CPU
- [x] Full AVR Enhanced instruction set (ATmega328P / ATmega2560)
- [x] ATtiny85, ATtiny13, ATtiny24/44/84 (classic core without MUL, JMP and CALL; the
  emulator does not reject those instructions on them)
- [x] Interrupts, SREG, SP, cycle-accurate timing
- [x] Accuracy fixes: half-carry in ADC, CPI, NEG, SBIW, SUBI
- [x] Sleep modes and the clock domains they stop
- [x] `SPM` (self-programming flash), fuses, lock bits, signature, boot section

### Peripherals
- [x] GPIO with pin-change and external interrupts
- [x] USART (multiple channels on Mega), TXD and RXD on the port
- [x] Timers 0–5 (8-bit and 16-bit), Timer2 asynchronous on a watch crystal
- [x] SPI, master and slave, on its pins or by bytes
- [x] TWI / I²C (master mode, and slave mode by bytes; arbitration and bus errors as host calls)
- [ ] TWI on SCL and SDA
- [x] ADC (ATmega and ATtiny layouts, differential channels, auto trigger)
- [x] Analog comparator
- [x] EEPROM (read/write/erase, `.eep` images)
- [x] USI on its pins
- [x] Watchdog
- [x] Clock prescaler (CLKPR) and power reduction register (PRR)
- [x] ATtiny85 TC1 (Normal, CTC1, PWM1A/PWM1B, PLL, dead time)

### Ecosystem
- [x] Board presets: Uno, Mega 2560, ATtiny85, ATtiny13, ATtiny24/44/84
- [x] FluentAssertions extensions
- [x] Inline AVR assembler
- [ ] DocFX API reference

## Contributing

1. Fork the repository.
2. Create a feature branch (`git checkout -b feature/my-feature`).
3. Ensure all tests pass (`dotnet test`).
4. Commit following [Conventional Commits](https://www.conventionalcommits.org/).
5. Open a Pull Request against `main`.

## License

The entire project — the simulator core included — is licensed under the
**Business Source License 1.1 (BUSL-1.1)**; see [LICENSE](LICENSE) and
[LICENSE-BUSL.txt](LICENSE-BUSL.txt) for the full text and parameters.

Non-commercial, personal, hobby, educational, academic, evaluation and open-source
use is free of charge. Commercial Use requires a separate commercial license — see
the Additional Use Grant in [LICENSE-BUSL.txt](LICENSE-BUSL.txt) for what counts as
Commercial Use.

On the Change Date (**2030-07-11**), the project converts automatically to the
**MIT License** (the Change License). Each published version gets its own Change
Date, four years after its release.

Based on the original work from [avr8js](https://github.com/wokwi/avr8js) © 2019–present Uri Shaked,
distributed under the MIT License; that notice is retained in [LICENSE](LICENSE) and
[NOTICE.txt](NOTICE.txt), which lists the third-party attribution that must accompany
every redistribution.  
C# Port © 2025–present Iván Montiel Cardona.
