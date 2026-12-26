# Self-programming and bootloaders

`SelfProgrammingPeripheral` models the SPM instruction, SPMCSR, the configuration memory that
LPM reads after SIGRD or BLBSET (fuses, lock bits, signature and calibration byte), and the
boot section. With it a bootloader such as Optiboot runs, firmware can write its own flash,
and code that reads its signature or fuses gets the values a chip would return.

The Uno, Mega and ATtiny85 presets mount it as `SelfProgramming`. The ATtiny13 and
ATtiny24/44/84 presets do not: there SPM runs as a NOP and LPM always reads flash. A custom
board creates it with `new SelfProgrammingPeripheral(cpu, config, frequencyHz)`, using
`Atmega328PConfig`, `Atmega2560Config` or `Attiny85Config`.

## SPM

- Writing SPMEN with a command bit enables SPM for the next four cycles. Within them SPM fills
  the temporary page buffer from R1:R0 (each address once until the buffer is erased), erases
  or writes a page, re-enables the RWW section, or sets the boot lock bits.
- A page erase or write takes 4.1 ms, scaled to the CPU clock, and SPMEN stays set until it
  ends. While a page of the RWW section is programmed the CPU runs on from the NRWW section and
  RWWSB is set; for a page of the NRWW section the CPU is halted. The SPM ready interrupt is a
  level.
- On the megas SPM programs only when it runs from the boot loader section. On the ATtiny85 it
  works from anywhere once SELFPRGEN is programmed, and halts the CPU. The preset starts with
  SELFPRGEN unprogrammed; set `tiny.SelfProgramming.ExtendedFuse = 0xFE` to program it.
- The ATmega2560 addresses the page with RAMPZ:Z.
- The boot lock bits protect the sections they name, and a write to SPMCSR is ignored while an
  EEPROM write is in progress.
- `SPM Z+` (0x95F8) belongs to the AVRxm and AVRxt cores and throws
  `AvrUnsupportedInstructionException` on the classic core.

`Busy` is true while an erase or write is in progress.

Not modelled: the read protection of the boot lock bits, a fetch from an RWW section that is
busy (on the chip a read returns 0xFF), and the loss of the page buffer when the EEPROM is
written in the middle of a page load.

## Fuses, lock bits and signature

`LowFuse`, `HighFuse`, `ExtendedFuse`, `LockBits` and `SignatureRow` are what LPM reads, and a
host can set them before a run. The defaults are those of the board:

| Preset | Signature | Low | High | Extended | Lock bits |
|---|---|---|---|---|---|
| `ArduinoUnoSimulation` | 1E 95 0F | 0xFF | 0xDF | 0xFD | 0xCF |
| `ArduinoMegaSimulation` | 1E 98 01 | 0xFF | 0xD9 | 0xFD | 0xCF |
| `ATtiny85Simulation` | 1E 93 0B | 0xE2 | 0xDF | 0xFF | 0xFF |

There is one deliberate difference from a real Uno or Mega: BOOTRST starts unprogrammed (high
fuse 0xDF and 0xD9 instead of 0xDE and 0xD8), because a preset normally runs a sketch with no
bootloader and starts at address 0. The calibration byte is a placeholder, 0x80; real chips
differ from one another.

The fuses describe the chip to the firmware; they do not reconfigure the emulator. The clock
comes from `WithFrequency` and `ClockPeripheral.Ckdiv8`, the wake-up time from
`Cpu.OscillatorStartUpCycles`. Only BOOTRST and BOOTSZ in the high fuse of the megas, the boot
lock bits, and SELFPRGEN on the ATtiny85 change what the emulator does.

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

1. Load the sketch, then parse the bootloader into a copy of flash so the sketch stays, and
   load the copy.
2. Program BOOTRST: high fuse 0xDE on the Uno, 0xD8 on the Mega (the boards' own values).
3. Reset. The CPU starts in the boot section.

```csharp
var uno = new ArduinoUnoSimulation();
uno.WithHex(File.ReadAllText("blink.hex"));

var image = uno.Cpu.ProgBytes.ToArray();
IntelHex.Parse(File.ReadAllText("optiboot_atmega328.hex"), image);   // at 0x7E00
uno.Cpu.LoadProgram(image);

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
