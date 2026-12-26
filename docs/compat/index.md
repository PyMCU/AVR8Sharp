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
  does. The data space ends at RAMEND on every preset, on the ATtinies too, whose SRAM starts at
  0x60 (0x9F on the ATtiny13A); a custom `Cpu` given its first SRAM address ends there as well.
- Levels change on whole CPU clocks. What the datasheets give in nanoseconds has nothing to
  act on at that resolution: the 50 ns spike filter and the slew-rate limiter of the TWI, the
  delay on SDA in front of the USI's start detector, the set-up and hold times of the buses.
- The fuses that act are BOOTRST, BOOTSZ, the boot lock bits, SELFPRGEN, CKDIV8, WDTON, SUT
  with CKSEL for the start-up time after a sleep and the time-out after a reset, and RSTDISBL,
  CKSEL and CKOUT for the pins they take from the ports. The frequency of the clock is the
  board's (`WithFrequency`) whatever crystal or external clock CKSEL selects; with the
  calibrated RC oscillator selected it is the frequency at the calibration value, and OSCCAL
  moves it.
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

## Readings where a datasheet leaves room

Every behaviour is taken from the chip's own datasheet. Where that text is silent, loose or
at odds with itself, the emulator follows the rules below, so that the same question always
gets the same answer.

- **Half clock cycles** are rounded one way: a write lands at the end of its cycle, and a read
  samples at the end of its cycle. Whatever a register write starts counts from that landing:
  a time-out, a prescaler it resets, a transfer and its clock edges, the pin it moves (which
  PINx shows one cycle later still). A counter that a write loads or clears holds the written
  value through the cycle after the write, as TCNTn does on a chip; so do the prescalers that
  PSRSYNC, PSR10 and PSR1 clear. "The model of time" below has the whole of it.
- **A register's own description wins over a summary table or a figure** of the same
  datasheet. So SPH of the megas keeps the bits its description shows, an SPI slave whose SS
  is high has MISO tri-stated (the SPI chapter) though the port's override table has no SS
  term, and the ATtiny85's OC0A toggles with COM0A1:0 = 01 and WGM02 set (its text) though
  its tables call that setting reserved.
- **A pin's override row is the pad's logic**, and it is followed where a register description
  words the common case: a DIDR bit turns a pin's digital input off unless another term of
  the pin's row keeps it (its pin change interrupt, its external interrupt, USISIE on the
  USI's pins), although the DIDR description has the PIN bit "always read as zero". Rows that
  are plainly misprinted are read in the form the other datasheets print: the ATtiny25/45/85's
  and ATtiny13A's tables give DIEOV without the bar it needs.
- **Two statements outweigh one list or row that leaves a term out.** The inputs are clamped
  in power-down, power-save, standby and, on the megas, extended standby: the section that
  defines the SLEEP signal lists three modes, but the sleep chapter calls extended standby
  identical to power-save and disables the input buffers wherever the I/O and ADC clocks both
  stop. An enabled INT0 keeps its pin's input on in sleep on the ATtiny85 and ATtiny13A,
  whose rows leave the term out while the text and the wake-up table have it. A TWI with TWGCE
  set answers the general call address with the read bit and becomes a slave transmitter (0xA8),
  as the Slave Transmitter section and the Address Match Unit say, though Table 22-5 has no row
  of its own for it.
- **Each chip follows its own tables**, also where another chip with the same peripheral
  reads differently: OC1A of the ATtiny24/44/84 toggles in modes 8 to 11 and that of the megas
  in 9 and 11; the ATtiny25/45/85 and ATtiny24/44/84 change the watchdog time-out without a
  timed sequence while WDTON is unprogrammed, and the megas and the ATtiny13A do not; a
  programmed WDTON locks WDIE on every chip but the ATtiny85; the reserved watchdog prescaler
  values select the longest valid time-out on the ATtiny85 and ATtiny24/44/84 and keep
  doubling elsewhere; the ATmega2560 serves EE READY during a page operation and the others
  do not.
- **"Within four clock cycles"** takes the second write up to the fourth cycle after the
  first, for every timed sequence, and the enable bit reads one through that cycle.
- **What was measured on a chip stands** where the text is silent or wrong: the
  multiplication opcodes do nothing and `JMP` and `CALL` work on the ATtinies; INT0 and INT1
  of the ATmega328P detect edges without the I/O clock (the datasheets up to 2015 said
  otherwise, which Atmel's support called a datasheet bug); a peripheral stopped by PRR takes
  no register write; in mode 9 a counter written to BOTTOM counts up and the write loads a
  double-buffered OCR1A (an ATmega328P read 1, 3, 5, 3); an SPI master at fosc/2 loses bytes
  when SPDR is written every 16 cycles and sends them all at every 17 (oscilloscope captures
  on an ATmega328P), which is a transfer that starts where the write lands.
- **ICRn is written only in the modes where it is TOP**, as the datasheet says, though
  tutorials that write it before selecting the mode are common and no measurement was found
  either way.
- **The ATtiny85's Timer/Counter1 stays at OCR1C for a whole timer clock** before it is
  cleared, as the PWM frequency fTCK1 / (OCR1C + 1) and the worked values of its table need,
  though the descriptions of CTC1 and PWM1A have it "reset to $00 in the CPU clock cycle after
  a compare match".
- **Where the text names no value**, the choice is the one that changes least: with PRADC set
  the megas' comparator takes AIN1 and the ATtinies' ACO keeps its value; EEPE reads zero
  after a write refused during a page operation; a blocked RWW section and a refused LPM read
  0xFF; the divider behind txclk counts from the last UBRRnL write; with TOP at zero a phase
  correct counter sets TOVn on every timer clock; a pin change flag is set by the sleep clamp
  going on or off under a high pin, as the figure's wiring gives; a reserved timer mode counts
  as normal mode, a reserved ADC channel converts 0 V and a reserved reference selects AVCC;
  registers whose reset value the datasheet calls undefined start at zero; and the interrupt
  request of a Timer/Counter1 flag of the ATtiny85 goes at once when a one is written to the
  flag, while the flag reads back cleared only after the synchronisation, since the text
  gives the request no timing: for those cycles TIFR reads a flag that requests nothing.

## The model of time

The emulator counts CPU clock cycles, and everything that happens is on one of three places
in a cycle. Knowing them is what a host needs to date an edge, and what a test needs to
predict the cycle of a flag.

- **An access is in one cycle.** `IN`, `OUT`, `SBIC` and `SBIS` read or write in their only
  cycle. `LD`, `LDD`, `LDS`, `ST`, `STD` and `STS` take two and make their access in the
  second ("The internal data SRAM access is performed in two clkCPU cycles"); `SBI` and `CBI`
  read in their first and write in their second.
- **A read samples at the end of its cycle, and a write lands at the end of its cycle.** What
  a write in cycle C does is in place from the start of cycle C + 1.
- **A clock event is at the start of its cycle.** A timer clock, a baud rate tick, the end of
  a transfer, a pin level a host has dated: each has a cycle T, and is served before any
  access made in cycle T. So a read in cycle T sees what the event did, and a write in
  cycle T comes after it. Events are served between instructions, and inside a load or a
  store before its access.

Three things follow.

- A write in cycle C and a clock event on C + 1 are the same instant, and the write is first.
  A flag that a firmware clears in cycle C while its event is due on C + 1 ends up set.
- `Cpu.EventCycle` is the cycle from whose start what is happening is in effect: the event's
  cycle in a clock event, C + 1 in the hooks and listeners of an instruction's write in
  cycle C, and `Cpu.Cycles` when the host acts between two instructions. A pin edge has the
  same date whether a timer made it or an `OUT` did.
- What a write starts is counted from C + 1: after `OUT SPDR` in cycle C at fosc/2 the
  transfer ends, and SPIF reads set, in cycle C + 17.

Nothing happens between two cycle boundaries. The one signal of the chip that does, the
system clock on the CLKO pin with its two edges in every CPU cycle, is given as a frequency
(`ClockPeripheral.Frequency`) and not as edges.

A host's own write to a register, between two instructions, lands at once. The timers, the
clock prescaler and the timed sequences (WDCE, CLKPCE, EEMPE and the like) are the exception
that hosts and tests rely on: they take a host's write as one made by the instruction about
to run, and count from the end of that instruction's cycle.

## Accuracy fixes vs. avr8js

The following flag bugs present in the upstream avr8js TypeScript source have been
corrected in Avr8Sharp:

| Instruction | Bug | Fix |
|---|---|---|
| `ADC` | H flag computed from bit 0 instead of bit 3 | `8 &` instead of `1 &` |
| `CPC` | Z cleared when the eight-bit result is zero after a borrow (0x00 - 0xFF - C) | the result is tested as a byte, as in `SBC` |
| `CPI` | H flag computed from bit 0 instead of bit 3 | `8 &` instead of `1 &` |
| `NEG` | H flag computed from bit 0 instead of bit 3 | `8 &` instead of `1 &` |
| `SBIW` | H flag computed from bit 0 instead of bit 3 | `8 &` instead of `1 &` |
| `SUBI` | H flag computed from bit 0 instead of bit 3 | `8 &` instead of `1 &` |

The half-carry flag (H) is set when there is a carry out of bit 3 (nibble boundary). The
nibble-carry expression `(d&r)|(r&~R)|(~R&d)` computes carry at every bit position
simultaneously; extracting bit 3 with mask `8` gives the correct H flag. The upstream code
used mask `1` (bit 0), which produces the wrong result for any operand pair where the
nibble carry differs from the bit-0 carry.
