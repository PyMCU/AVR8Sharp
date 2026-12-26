# Self-programming and bootloaders

`SelfProgrammingPeripheral` models the SPM instruction, SPMCSR, the configuration memory that
LPM reads after SIGRD or BLBSET (fuses, lock bits, signature and calibration byte), and the
boot section. With it a bootloader such as Optiboot runs, firmware can write its own flash,
and code that reads its signature or fuses gets the values a chip would return.

Every preset mounts it as `SelfProgramming`. A custom
board creates it with `new SelfProgrammingPeripheral(cpu, config, frequencyHz)`, using
`Atmega328PConfig`, `Atmega2560Config`, `Attiny85Config`, `Attiny13Config`, `Attiny24Config`,
`Attiny44Config` or `Attiny84Config`.

## SPM

- Writing SPMEN with a command bit enables SPM for the next four cycles. Within them SPM fills
  the temporary page buffer from R1:R0 (each address once until the buffer is erased), erases
  or writes a page, re-enables the RWW section, or sets the boot lock bits.
- A page erase or write takes 4.1 ms, scaled to the CPU clock, and SPMEN stays set until it
  ends. While a page of the RWW section is programmed the CPU runs on from the NRWW section and
  RWWSB is set; for a page of the NRWW section the CPU is halted. The halt passes in time: the
  timers and the other peripherals run through it, no interrupt is served, and a run that ends
  in the middle of it stops on its target. The SPM ready interrupt is a level.
- On the megas SPM programs only when it runs from the boot loader section. On the ATtinies it
  works from anywhere once SELFPRGEN is programmed, and halts the CPU. The presets start with
  SELFPRGEN unprogrammed; program it with `ExtendedFuse = 0xFE` on the ATtiny85 and the
  ATtiny24/44/84, and with `HighFuse = 0xEF` on the ATtiny13.
- The ATmega2560 addresses the page with RAMPZ:Z.
- The boot lock bits protect the sections they name, and a write to SPMCSR is ignored while an
  EEPROM write is in progress, and so is an SPM that would erase or write a page or the lock bits
  when the EEPROM write started after SPMCSR was written (a page load still fills the buffer); the other way round, an EEPROM write started while a page
  operation of the RWW section is in progress programs nothing and leaves EEPE at zero. While a page operation is in progress the EE READY interrupt waits for
  its end, except on the ATmega2560, whose datasheet makes no such exception. With BLB12 programmed, code in the application section cannot
  read the boot section with LPM (it reads 0xFF), and code in the boot section takes no
  interrupt while the vectors are in the application section; BLB02 is the mirror image of
  both.
- `SPM Z+` (0x95F8) belongs to the AVRxm and AVRxt cores and throws
  `AvrUnsupportedInstructionException` on the classic core.

`Busy` is true while an erase or write is in progress.

While RWWSB is set "the RWW section cannot be accessed": an LPM from it reads 0xFF and code
there is not fetched (the CPU finds 0xFFFF words, which do nothing, and runs on into the boot
section), so a boot loader has to write RWWSRE before it jumps to the application, as on the
chip. The datasheet only says that such software "might end up in an unknown state"; 0xFF is
what the emulator gives. Until RWWSRE, a page load or a reset clears the bit,
`Cpu.ProgramMemory` shows the section blank as well: read the flash after the boot loader has
re-enabled it. An EEPROM write in the middle of a page load loses the loaded data, as the
datasheets of the ATmega328P and the ATtinies warn; on the ATmega2560 "all data loaded is still
buffered" (`SelfProgrammingConfig.EepromWriteClearsBuffer`). No datasheet says what an LPM refused by a boot lock bit returns: 0xFF is
the one report found.

## Fuses, lock bits and signature

`LowFuse`, `HighFuse`, `ExtendedFuse`, `LockBits` and `SignatureRow` are what LPM reads, and a
host can set them before a run. The defaults are those of the board:

| Preset | Signature | Low | High | Extended | Lock bits |
|---|---|---|---|---|---|
| `ArduinoUnoSimulation` | 1E 95 0F | 0xFF | 0xDF | 0xFD | 0xFF |
| `ArduinoMegaSimulation` | 1E 98 01 | 0xFF | 0xD9 | 0xFD | 0xFF |
| `ATtiny85Simulation` | 1E 93 0B | 0xE2 | 0xDF | 0xFF | 0xFF |
| `ATtinyX4Simulation` | 1E 91 0B, 1E 92 07 or 1E 93 0C | 0xE2 | 0xDF | 0xFF | 0xFF |
| `ATtiny13Simulation` | not readable by firmware | 0x7A | 0xFF | | 0xFF |

There are two deliberate differences from a real Uno or Mega, because a preset normally runs a
sketch with no bootloader: BOOTRST starts unprogrammed (high fuse 0xDF and 0xD9 instead of 0xDE
and 0xD8), so that the chip starts at address 0, and the lock bits start unprogrammed (0xFF
instead of 0xCF), so that the last 512 bytes of the Uno's flash, which are its boot section,
are ordinary flash for a program that fills the chip. The calibration byte is a placeholder,
0x80; real chips differ from one another.

The ATtiny presets have CKDIV8 unprogrammed, as a board set up for its nominal frequency; the
chips leave the factory with it programmed (low fuse 0x62, or 0x6A on the ATtiny13).

Some fuse bits change what the emulator does: BOOTRST and BOOTSZ in the high fuse of the megas,
the boot lock bits, SELFPRGEN on the ATtinies, CKDIV8, which makes CLKPR start at divide by 8,
WDTON, which keeps the watchdog on in reset mode, and SUT and CKSEL in the low fuse, which set
the start-up time from power-down (`Cpu.OscillatorStartUpCycles`) by the tables of each
datasheet: 16K CK for the crystal of an Uno, 6 CK for an internal oscillator. The others only
describe the chip to the firmware: the frequency of the clock comes from `WithFrequency`. After
a reset OSCCAL holds the calibration byte (on the ATtiny85 in ATtiny15 compatibility mode, the
6.4 MHz one at address 0x03 of the signature row), and on the ATtinies, while the low fuse selects the
internal oscillator, a write to OSCCAL moves the clock (see
[Sleep, clocks and power](power.md#clock-prescaler)).

```csharp
var uno = new ArduinoUnoSimulation();
uno.SelfProgramming.LockBits = 0xCC;   // LB2:LB1 programmed, as after a lock
uno.WithHex(File.ReadAllText("fuse_report.hex"));
uno.RunUntilSerial(uno.Serial, "\n", maxMs: 1000);
```

## Boot section and interrupt vectors

BOOTSZ in the high fuse sets the size of the boot section, and `BootStart` gives its word
address. With BOOTRST programmed (`BootReset` is true) a reset starts there. A new BOOTRST
applies from the next reset. IVSEL in MCUCR moves the interrupt vectors to the boot section,
behind the timed sequence with IVCE.

## Running a bootloader

To run a bootloader in front of a sketch, as on a real board:

1. Load the sketch, then the bootloader with `erase: false`, so that the sketch stays.
2. Program BOOTRST: high fuse 0xDE on the Uno, 0xD8 on the Mega (the boards' own values). For
   the protections of a board with its bootloader, also set `LockBits = 0xCF`.
3. Reset. The CPU starts in the boot section.

```csharp
var uno = new ArduinoUnoSimulation();
uno.WithHex(File.ReadAllText("blink.hex"));
uno.WithHex(File.ReadAllText("optiboot_atmega328.hex"), erase: false);   // at 0x7E00

uno.SelfProgramming.HighFuse = 0xDE;   // BOOTRST programmed, 256-word boot section
uno.Reset();                           // PC is now 0x3F00, the boot section

uno.RunMilliseconds(1500);             // Optiboot waits for avrdude, times out, starts the sketch
```

`AvrTestSimulation.Reset()` resets the CPU as the RESET pin does and sets EXTRF, which is what
Optiboot looks for before it waits for avrdude. With no traffic it times out after about a
second and starts the sketch through a watchdog reset. Leave
`Watchdog.BootloaderClearsReset` off here: the bootloader clears MCUSR and the watchdog itself.

To program a sketch through the bootloader, the test plays avrdude's side of the STK500
protocol over the USART, with `SerialProbe.InjectByte` (or `UsartPeripheral.WriteByte`) to send
and the probe to read the replies. `tests/Avr8Sharp.Tests/BootloaderTests.cs` does the whole
procedure with Optiboot on an ATmega328P: it gets in sync, reads the signature, programs two
pages of a blink program, reads them back, leaves programming mode, and checks that the
sketch then runs.
