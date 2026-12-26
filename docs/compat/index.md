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
hardware multiplier and, by the manual, without `JMP` and `CALL` (`MOVW` is present). The
manual does not say what those opcodes do on such a chip; measured on ATtinies with a
debugWIRE debugger, the six multiplication opcodes are no-ops and the two-word `JMP` and
`CALL` work, and that is what the ATtiny presets do (`Cpu.HasMultiplier` is false on them).
The emulator rejects `ELPM` on parts without RAMPZ, `EIJMP` and `EICALL` on parts without
EIND, and `XCH`, `LAC`, `LAS` and `LAT` on every classic core.

`SPM Z+` (0x95F8), an AVRxm and AVRxt instruction, is rejected on the classic core too.

Known limitations:

- No USB controller. The ATmega32U4 is not supported.
- Where no datasheet says what the chip does, the emulator has a rule of its own and says
  so: a reserved opcode and `DES` do nothing, and a data address beyond the internal RAM,
  without external memory, stops the run with an exception, as a stack that leaves the RAM
  does.
- Levels change on whole CPU clocks. What the datasheets give in nanoseconds has nothing to
  act on at that resolution: the 50 ns spike filter and the slew-rate limiter of the TWI, the
  delay on SDA in front of the USI's start detector, the set-up and hold times of the buses.
- The fuses that act are BOOTRST, BOOTSZ, the boot lock bits, SELFPRGEN, CKDIV8, WDTON, SUT
  with CKSEL for the start-up time after a sleep and the time-out after a reset, and RSTDISBL,
  CKSEL and CKOUT for the pins they take from the ports; the frequency of the clock is the
  board's (`WithFrequency`), whatever CKSEL says.
- Reserved bits read as zero: each preset declares, from the Register Summary of its
  datasheet, which bits of every I/O register exist, and a write never stores a bit that does
  not exist or passes it to a peripheral. A custom board does the same with
  `AvrBuilder.WithReservedBits(ReservedBits.ATmega328P)` or `ReservedBits.Apply(cpu.Mmio, table)`.
  The addresses the summaries mark as reserved are left as plain memory.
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
