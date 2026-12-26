# Compatibility

Avr8Sharp runs real, unmodified AVR firmware images.

## Arduino (avr-gcc / Arduino IDE)

Sketches compiled with the standard Arduino toolchain (avr-gcc, arduino-cli, Arduino IDE)
run without modification. Load the `.hex` output directly:

```csharp
var uno = new ArduinoUnoSimulation();
uno.WithHex(File.ReadAllText("build/sketch.ino.hex"));
```

The Arduino targets with a preset and their arduino-cli FQBNs:

| Board | FQBN | Preset |
|---|---|---|
| Arduino Uno | `arduino:avr:uno` | `ArduinoUnoSimulation` |
| Arduino Mega 2560 | `arduino:avr:mega` | `ArduinoMegaSimulation` |
| ATtiny85 | `attiny:avr:ATtinyX5:cpu=attiny85,clock=internal8` | `ATtiny85Simulation` |

## Bare-metal (avr-gcc, PyMCU)

Any firmware built with a standard AVR-GCC toolchain runs directly. This is the primary
use case for [PyMCU](https://docs.pymcu.org), which compiles Python to AVR machine code and
uses Avr8Sharp as its ATmega/ATtiny integration testkit.

## Instruction set coverage

All instructions of the AVR Enhanced Architecture (ATmega328P / ATmega2560) are
emulated. The ATtiny85, ATtiny13 and ATtiny24/44/84 use the classic core without the
hardware multiplier and without `JMP` and `CALL` (`MOVW` is present), which is a subset.
The emulator does not check the chip: it runs `MUL`, `JMP` and `CALL` on a tiny instead
of rejecting them. It does reject `ELPM` on parts without RAMPZ, `EIJMP` and `EICALL` on
parts without EIND, and `XCH`, `LAC`, `LAS` and `LAT` on every classic core.

Known limitations:

- `SPM` (Store Program Memory) — not emulated; self-programming flash is not modelled.
- TWI and SPI slave modes work by bytes, with the host as the master. Arbitration between TWI
  masters, TWI bus errors and the SPI SS pin (mode fault included) are not modelled.
- USART, SPI and TWI do not drive or read their pins on the GPIO port: bytes go through the
  peripheral's API, and a pin listener does not see a TX line toggle.
- No analog comparator on any chip, and no PLL or USB controller. The ATmega32U4 is not
  supported.
- The ATtiny85 preset does not mount the USI, the ADC or the watchdog. The ATtiny13 and
  ATtiny x4 presets mount GPIO only (no timers, external or pin-change interrupts, ADC,
  USI, watchdog or EEPROM).
- The ATmega2560 external memory interface (XMCRA/XMCRB) is not modelled.
- Peripherals read the CPU frequency when they are created. A board preset creates them at
  its default clock, so calling `WithFrequency` on a preset afterwards changes run times
  but not baud rates or EEPROM write times.
- No ELF or `.eep` loading, and no state snapshot in C#.

## Accuracy fixes vs. avr8js

The following flag bugs present in the upstream avr8js TypeScript source have been
corrected in Avr8Sharp:

| Instruction | Bug | Fix |
|---|---|---|
| `ADC` | H flag computed from bit 0 instead of bit 3 | `8 &` instead of `1 &` |
| `CPI` | H flag computed from bit 0 instead of bit 3 | `8 &` instead of `1 &` |
| `NEG` | H flag computed from bit 0 instead of bit 3 | `8 &` instead of `1 &` |
| `SBIW` | H flag computed from bit 0 instead of bit 3 | `8 &` instead of `1 &` |
| `SUBI` | H flag computed from bit 0 instead of bit 3 | `8 &` instead of `1 &` |

The half-carry flag (H) is set when there is a carry out of bit 3 (nibble boundary). The
nibble-carry expression `(d&r)|(r&~R)|(~R&d)` computes carry at every bit position
simultaneously; extracting bit 3 with mask `8` gives the correct H flag. The upstream code
used mask `1` (bit 0), which produces the wrong result for any operand pair where the
nibble carry differs from the bit-0 carry.
