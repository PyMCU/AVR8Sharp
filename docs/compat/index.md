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

`SPM Z+` (0x95F8), an AVRxm and AVRxt instruction, is rejected on the classic core too.

Known limitations:

- TWI slave mode works by bytes, with the host as the master, and the TWI does not drive or
  read SCL and SDA. Lost arbitration and bus errors are statuses the host raises, not an
  electrical model of the bus. The USART drives TXD and RXD and the SPI its four pins; see
  [Serial interfaces on the pins](../peripherals/serial-pins.md). XCK and the pins of the
  USART in master SPI mode are not driven.
- No USB controller. The ATmega32U4 is not supported.
- Self-programming exists on the Uno, Mega and ATtiny85 presets only; on the ATtiny13 and
  ATtiny24/44/84 presets SPM runs as a NOP. The read protection of the boot lock bits is not
  modelled.
- The fuses are values the firmware reads. Apart from BOOTRST, BOOTSZ, the boot lock bits and
  SELFPRGEN, they do not configure the emulator: the clock is set with `WithFrequency` and the
  wake-up time with `Cpu.OscillatorStartUpCycles`.
- The ATmega2560 external memory interface (XMCRA/XMCRB) is not modelled.
- The USART, SPI and TWI report `BaudRate`, `SpiFrequency` and `SclFrequency` from the
  frequency they were created with; their timing in cycles does not depend on it. Everything
  else on the presets follows `WithFrequency` and CLKPR.
- Each peripheral section of the [Peripherals](../peripherals/index.md) page lists what it
  does not model.
- No ELF loading, and no state snapshot in C#. The EEPROM image of an `.eep` file loads through
  `IntelHex.ParseEeprom` (see [EEPROM](../peripherals/index.md#eeprom)).

Upgrading from 1.x: [Behaviour changes in 2.0](behaviour-changes.md) lists what a test
written for 1.x will notice.

```{toctree}
:hidden:

behaviour-changes
```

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
