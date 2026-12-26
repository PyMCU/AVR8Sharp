# Changelog

All notable changes to this project will be documented in this file.

---

## [v1.1.0] - 2026-10-07

### Bug Fixes

Two of these change what an existing test reads (the pull-up and the TWI timing), so a suite
that pinned the old values will need updating.

- **Backward RCALL on 22-bit-PC parts** (#21). `RCALL` added its signed offset as an unsigned
  16-bit value, so on an ATmega2560 every backward `rcall` landed 0x10000 words too high and
  the firmware never came back. The ATmega328P hid it because its flash length divides
  0x10000. `RET`/`RETI` had a second bug on the same parts: a return address whose low 16
  bits are zero (a call at word 0xFFFF) lost its high byte. Both now do the arithmetic on the
  full address.
- **PINx reads the internal pull-up** (#22). An input pin whose PORT bit is set reads 1 while
  nothing drives it, as the datasheet says, and enabling the pull-up on a floating pin raises
  the same pin-change edge as on the chip. A pin is driven from the first `SetPinValue` until
  the new `AvrIoPort.ReleasePin` lets it float again, so an embedder that injects every input
  on every step sees no change. Tests that read a floating pull-up as 0 now read 1.
- **TWI transfers take their wire time** (#24). START and STOP take one SCL period and an
  address or data byte nine (8 bits plus ACK), at `16 + 2 * TWBR * prescaler` CPU cycles per
  period, before TWINT is raised. The time counts from the moment the event reaches the
  `ITwiEventHandler`, so a handler that completes later than that adds no extra delay.
  `AvrTwi.EmulateBusTiming = false` brings back the old next-cycle completion.
- **ADC reference selection on the ATmega328P.** REFS1:0 mapped to AVCC, AREF, 1.1 V, 2.56 V;
  the datasheet order is AREF, AVCC, reserved, 1.1 V, so `analogReference(INTERNAL)`
  converted against 2.56 V instead of 1.1 V.
- **`RunUntilSerial` no longer slows down as output accumulates** (#25). The predicate ran on
  every instruction against a string rebuilt from all the bytes received so far, so long runs
  that print were quadratic. The text is now cached and the predicate runs only when a byte
  arrives. The core was checked across the 2^31 and 2^32 cycle boundaries and was not the
  cause; tests now cover both.
- **MCUSR reports the reset cause** (#27). `AvrWatchdog` owns MCUSR: it starts with PORF set,
  a CPU reset other than the watchdog's sets EXTRF, a watchdog reset sets WDRF, and firmware
  clears a flag by writing a zero to it (writing a one never sets it).

### New: complete Uno and Mega presets (#27)

- `ArduinoUnoSimulation` and `ArduinoMegaSimulation` mount SPI, TWI, ADC and the watchdog,
  exposed as `Spi`/`SpiBus`, `Twi`/`TwiBus`, `Adc` and `Watchdog`. With no device configured a
  SPI transfer reads 0xFF, an I2C address is NACKed, and every ADC input reads 0 V. The
  `SpiDeviceStub` and `TwiDeviceStub` behind them are now public, in `Avr8Sharp.TestKit.Probes`.
- `AvrAdc.Atmega2560AdcConfig` covers the 16 channels of the ATmega2560 (MUX5 selects ADC8 to
  ADC15) with its reference order. MUX5 is ignored on 8-channel configs, as on the 328P.

### New: strict mode for unmounted ports (#26)

- **TestKit**: `UnmountedAccess` (`Ignore` by default, `Warn`, `Throw`) and the `WithStrict()`
  shortcut. A read or write of PINx, DDRx or PORTx of a port that was never added throws
  `UnmountedIoAccessException` ("PIND (0x29) read but port D is not mounted") or adds one
  entry per register to `Warnings`. The hooks are installed only when the mode leaves
  `Ignore`, so the default run costs nothing.
- **C ABI**: `a8s_set_strict`, `a8s_read_warnings` and `a8s_gpio_release_pin`.
- **Python**: `Simulation.with_strict(True | "warn" | False)`, `Simulation.warnings`,
  `Port.release(pin)`, and `.adc`/`.spi`/`.twi` on `ArduinoMega`.

---

## [v2.0.0-beta1] — unreleased

### Renamed: the TestKit is now `SiliconTwin.AVR`

The TestKits across the portfolio were named three different ways — `RP2040Sharp.TestKit`,
`RP2350.TestKit`, `Avr8Sharp.TestKit`. They now share one prefix:

| Old | New |
|---|---|
| `Avr8Sharp.TestKit` | `SiliconTwin.AVR` |
| `Avr8Sharp.TestKit.Core` | `SiliconTwin.AVR.Core` |

The old ids are unlisted. Update the `PackageReference`.

`Avr8Sharp` — the emulator core — is *not* renamed. It is what embedders integrate, and it
carries no entitlement check.

For the whole portfolio in one dependency, there is now a `SiliconTwin` metapackage.

### Breaking: the TestKit checks entitlement in CI

Building a simulation now calls `SiliconTwin.Licensing.Entitlement.Require("avr")`.
This is what the BUSL-1.1 licence has said since the relicensing; it is now enforced
rather than only written down.

Who is affected:

- **Local development — nothing changes.** No CI environment detected means free, always.
  An expired or missing licence never stops anyone debugging on their own machine.
- **Public repositories — nothing changes.** Free, and verified against the
  `repository_visibility` claim of a GitHub-signed OIDC token, so nothing has to be
  taken on trust and nothing is sent anywhere.
- **Private CI — needs a licence.** Put the key in the `SILICONTWIN_LICENSE` secret, or
  at `~/.silicontwin/license.key` on a self-hosted runner.
  See <https://silicontwin.co/licensing>.

Every 1.x release stays on NuGet, unchanged and unlisted by nobody. Staying on 1.x is a
supported choice.

Verification is entirely local: an RSA signature check plus GitHub's public keys. Firmware,
test data and results never leave the runner, and air-gapped runners work.

On GitHub Actions the job needs an identity token, since a licence that is bound to no
organisation would work in any of them:

```yaml
permissions:
  contents: read
  id-token: write
```

### Breaking: peripheral and helper types lose the `Avr` prefix

Everything in the library is AVR, so the prefix said nothing. Peripherals now end in
`Peripheral`, the I/O port is `GpioPort`, and the other types drop the prefix.

| Old | New |
|---|---|
| `AvrTimer`, `AvrUsart`, `AvrSpi`, `AvrTwi`, `AvrAdc` | `TimerPeripheral`, `UsartPeripheral`, `SpiPeripheral`, `TwiPeripheral`, `AdcPeripheral` |
| `AvrEeprom`, `AvrWatchdog`, `AvrUsi`, `AvrClock` | `EepromPeripheral`, `WatchdogPeripheral`, `UsiPeripheral`, `ClockPeripheral` |
| `AvrIoPort`, `AvrPortConfig` | `GpioPort`, `GpioPortConfig` |
| `AvrTimerConfig`, `AvrUsartConfig`, `AvrSpiConfig`, `AvrTwiConfig`, `AvrAdcConfig`, `AvrEepromConfig`, `AvrWatchdogConfig`, `AvrClockConfig` | the same name without `Avr` |
| `AvrInterruptConfig`, `AvrExternalInterrupt`, `AvrPinChangeInterrupt` | `InterruptConfig`, `ExternalInterrupt`, `PinChangeInterrupt` |
| `AvrAttinyTimer1`, `AvrAttinyTimer1Config` (new in this release, see below) | `AttinyTimer1Peripheral`, `AttinyTimer1Config` |
| `AvrInterrupt.DoAvrInterrupt` | `Interrupt.DoInterrupt` |
| field `AvrPinChangeInterrupt.PinChangeInterrupt` | `PinChangeInterrupt.Interrupt` |
| TestKit: `AvrCpuAssertions`, `AvrGpioAssertions`, `AvrMemoryAssertions`, `AvrMemoryView` | `CpuAssertions`, `GpioAssertions`, `MemoryAssertions`, `MemoryView` |

Members keep their names (`TimerPeripheral.Timer0Config`, `GpioPort.PortBConfig`), apart from
the one field in the table: C# does not allow a member named like its type. `AvrRunner`,
`AvrBuilder`, `AvrAssembler`, `AvrCore`, `AvrTestSimulation` and the `Avr...Exception` types
are unchanged, and so are the C ABI and the Python package.

### Breaking: opcode handlers take the CPU and the opcode by value

The handlers in `Opcodes` and the `OpcodeAction` delegate were
`(ref Cpu cpu, ref ushort opcode)` and are now `(Cpu cpu, ushort opcode)`. Code that calls a
handler directly or builds its own `OpcodeAction` table drops the two `ref`s. The decoders and
`IInstructionDecoder` are unchanged.

### Breaking: `Cpu.ProgBytes` is a view, flash is stored once

`Cpu.ProgBytes` was a `byte[]` copy of `ProgramMemory` that every write had to keep in step, and a
direct write to either array did not. It is now a `Span<byte>` view over `ProgramMemory`, so a write
through either one is seen by the opcode fetch and by LPM and ELPM alike. Indexing, assigning
through the indexer and `.Length` compile as before. Code that stores `ProgBytes` in a `byte[]`,
passes it to array APIs (`Array.Copy`, `Buffer.BlockCopy`, LINQ) or captures it in a lambda no
longer compiles: use `cpu.ProgBytes.ToArray()` for a copy, the span APIs (`CopyTo`, `Slice`) to work
in place, or `ProgramMemory` for words.

A `Cpu` built from a `byte[]` of odd length rounds up to whole words, so `ProgBytes.Length` is
always even and the last byte is no longer missing from the fetch path. Each `Cpu` allocates half
as much for flash.

### Deprecated: clock events by delegate

`Cpu.ScheduleClockEvent(callback, cycles)` returns a `ClockEventHandle` that names that one
occurrence. `Cpu.CancelClockEvent(handle)` removes it, and `Cpu.IsClockEventPending(handle)` is
false once it has run, was cancelled or a reset dropped it. Two occurrences of one delegate can now
be told apart, and the peripherals no longer keep "event queued" flags of their own that a reset
could leave stale. Timing and order are unchanged.

`Cpu.AddClockEvent`, `Cpu.UpdateClockEvent` and `Cpu.ClearClockEvent(Action)` are obsolete and will
be removed in the release after this one. Until then they behave as before, on the same queue.

```csharp
// before
cpu.ClearClockEvent(callback);
cpu.AddClockEvent(callback, cycles);

// after
cpu.CancelClockEvent(_event);
_event = cpu.ScheduleClockEvent(callback, cycles);
```

### Bug Fixes: emulator fidelity

Fidelity fixes from an audit of the CPU, the peripherals and the iCircuit integration.
Several change cycle counts or register values that a test may have pinned; each entry says so.

- **Intel HEX above 64 KB.** `AvrRunner.LoadHex` ignored the extended segment (02) and
  extended linear (04) records, so a Mega sketch larger than 64 KB wrote its upper half over
  the start of flash, vectors included. A shared `IntelHex` parser now handles 00/01/02/04,
  skips 03/05 and verifies checksums. `LoadHex` stays lenient; the new
  `TryLoadHex(hex, out HexInfo)` is strict and leaves flash untouched when the image has
  errors or does not fit.
- **`Cpu.Reset()` is a real reset.** It only reset SP, SREG and PC, so I/O registers and
  peripheral state survived: after a firmware reload `Serial.write` could hang (TXEN was still
  set, so UDRE never came back) and pins stayed outputs. The I/O space from 0x20 to the new
  `Cpu.RamStart` now returns to its reset values (UCSRnA 0x20, UCSRnC 0x06, TWSR 0xF8, the rest
  0), every peripheral resets its internal state, and port listeners see the pins go back to
  input. A SPI transfer, TWI bus event or EEPROM write in progress is dropped with the clock
  events, and the peripheral takes the next one as usual. SRAM and r0-r31 are kept, as on the
  chip. `RamStart` defaults to 0x200 on 22-bit-PC parts and 0x100 otherwise;
  `AvrBuilder.WithRamStart` and the TestKit boards set it.
- **Interrupt response time.** Entry cost 3 cycles; the datasheet gives 4, and 5 on parts with
  a 22-bit PC. Every ISR timing moves by one cycle (two on the Mega).
- **One instruction after SEI and RETI.** A pending interrupt was served right after `sei`,
  `reti` or a write that set I, so `sei; sleep` raced and an always-pending interrupt starved
  the main loop. The next instruction now always runs first, in every decoder.
- **USART loses a received byte while transmitting.** Any UCSRnB write with RXEN set cleared
  RXC; Arduino's HardwareSerial toggles UDRIE on every byte it sends. RXC and the receive
  buffer are now flushed only when RXEN goes from 1 to 0. Inherited from avr8js.
- **Write-one-to-clear flags.** TIFRn stored the written value, so clearing one flag wiped
  the others; ADIF was stored instead of cleared by a written one; SPIF and WCOL were
  writable, and SPIF did not clear on SPSR-then-SPDR. TWINT, WDIF and EEPE were lost on
  writes that left them at 0. All now follow the datasheet.
- **ATmega2560 configs.** Timer0/1/2 drove the 328P compare-output pins, so `analogWrite` on
  Mega pins 4, 9, 10, 11, 12 and 13 hit the wrong pin or none. Timer1 had no channel C, and
  Timer3/4 had no input capture. INT0-7 did not exist and the pin-change interrupts went to
  328P vectors, so `attachInterrupt` and SoftwareSerial RX were dead on the Mega.
- **Channel C in fast PWM** never set its pin at BOTTOM, so OCnC PWM did not toggle.
- **ATtiny85 EEPROM.** EEARH was mapped to address 0x00 (r0), so `eeprom_write_byte` with
  interrupts enabled threw. It is now 0x3F, and the memory backend wraps addresses beyond the
  EEPROM size, as the chip does.
- **ATtiny85 Timer1** used the generic ATmega timer: TOV1 on the wrong bit, TCCR1 read r0 as
  TCCRA (PB1 froze high), no CTC1, PWM1A/B, OCR1C or prescalers above /64.
  `ATtiny85Simulation.Timer1` is now an `AttinyTimer1Peripheral`, ported from avr8js
  `timer-attiny.ts`. It schedules a clock event per count, as avr8js does.
- **EEPROM write time** was fixed in 16 MHz cycles; it now scales with the CPU frequency
  (3.4 ms erase and write, 1.8 ms either alone).

### Bug Fixes: latent defects

Found while reading the hot path and the timers for the performance work. Each fix has a test
that fails without it.

- **`Cpu.SetProgramByte` at an odd address** paired the byte with the one after it instead of
  the one before, so the word the CPU fetches held the wrong bytes, and writing the last byte
  of flash threw. It now rebuilds the word that contains the address.
- **EICALL had no stack check.** PUSH, CALL, RCALL, ICALL and interrupt entry throw
  `AvrStackOverflowException` below `StackLowLimit`; EICALL pushed its three bytes without
  looking.
- **INTn stayed a level interrupt.** Once an external interrupt had been used in low-level
  mode, its request was never cleared automatically again: after a switch to an edge mode the
  flag stayed set when the vector ran, and the handler was entered over and over. The request
  now follows the mode in EICRx on every pin change and on every write to EICRx, EIMSK or
  EIFR, and a pending level request is withdrawn when the mode leaves low level. Changing the
  mode raises no interrupt of its own.
- **Pin listeners saw the same edge twice.** A port told its listeners about a change before
  it recorded the new pin state. A listener that drove a pin in response (a timer clocked from
  T0 with a compare output on the same port) came back into the port, found the edge again and
  counted it twice. With a compare output that changes on every count the recursion had no
  end and the process died with a stack overflow.
- **Timer counts longer than a period.** A count that spans a whole period never matched a
  compare value. With TOP = 0 every count is one, so the compare flag never set and OCnx never
  toggled, where the datasheet gives a match on every clock: GRBL 1.1h starts its stepper timer
  that way and produced no step pulses at all. The other cases need a host that advances
  `Cycles` between ticks: a phase-correct count dropped multiples of 256 clocks, its two code
  paths disagreed above 0xFF, and `Reset()` left the cached TOP stale, which also made CTC and
  fast PWM count to the old TOP.
- **ELPM, EIJMP and EICALL on a part that lacks them.** ELPM needs RAMPZ (more than 64 KB of
  flash) and EIJMP and EICALL need EIND (more than 128 KB). On smaller parts the opcodes are
  undefined, but the emulator ran them: ELPM read like LPM or threw a bare
  `IndexOutOfRangeException`, and EICALL pushed three bytes for a RET that pops two. They now
  throw `AvrUnsupportedInstructionException`, as XCH, LAC, LAS and LAT do on a classic core.
- **POP on an empty stack** moved SP past the end of memory and threw a bare
  `IndexOutOfRangeException`. It now throws `AvrStackUnderflowException` before it changes SP,
  as RET and RETI do.
- **A CPU reset raised pin edges.** When a pin that was high read low after the reset, the port
  told the timers about a falling edge, so an input capture flag (ICFn) or a count on T0/T1
  survived the reset. The pins now take their reset level without an edge; `OnGpioChange`
  listeners are still told.
- **EEPROM.** A write in progress when the CPU resets is completed instead of lost (datasheet
  8.4.2). The EEPROM Ready interrupt is no longer taken while a write is in progress, and a read
  no longer clears EEPE or cancels that interrupt (8.6.3). A read attempted during a write is
  ignored.
- **INTFn in level mode** reads 0, as the datasheet says (13.2.3); the low level still requests
  the interrupt.
- **A counter above TOP** in CTC and fast PWM (after OCRnA or ICRn is lowered below TCNTn, or
  TCNTn is written above TOP) counts on to MAX and wraps before it can match TOP (15.7.2),
  instead of jumping back into range.
- **Fast PWM across BOTTOM.** When one count passed both BOTTOM and a compare match, the BOTTOM
  level was applied last whatever the real order, so at prescaler 1 a small OCRnx left the
  output high for a whole period. Events are now taken in clock order. A compare register above
  TOP no longer sets its flag at every wrap (15.5).
- **`TimerPeripheral.Reset()`** left a phase-correct timer counting down from BOTTOM
  (0, 255, 254). It now counts up.
- **The ATtiny timer 1 queued two count events** when a register was written between a TCCR1
  write and its first count. The counts stayed right, but every timer clock ran two events from
  then on. It keeps one.
- **USART: UDRE was cleared when its interrupt was taken.** The Data Register Empty interrupt
  is a level: it "will be executed as long as UDREn is set", and "UDREn is cleared by writing
  UDRn" (datasheet 19.6.3). A transmit handler that finds its queue empty turns UDRIE off and
  returns without writing UDR; after that UDRE stayed clear for ever and the transmitter never
  started again. The FreeRTOS serial driver and the usual ring-buffer UART drivers work that
  way: the FreeRTOS demo for the Mega 2560 printed 24 characters and stopped. The Arduino core
  is not affected.
- **USART: the transmitter had no transmit buffer.** A write to UDR while a frame is on the wire
  now waits in the buffer and goes out the moment that frame ends, so back-to-back bytes leave
  exactly one frame time apart (19.6.1). UDRE stays set after a write to an idle transmitter,
  and a write while UDRE is clear is ignored (19.10.1). Before, every byte was late by the
  latency of the handler that sent it: 50 bytes at 9600 baud took 52236 us instead of 52000.
  Serial output arrives earlier by about 75 cycles per byte with the Arduino core; its text is
  unchanged.
- **SPI: a slave that wrote SPDR clocked a transfer of its own.** With MSTR clear, a write to
  SPDR started a transfer as if the device were the master, so SPIF came back eight bit times
  later with a byte nobody had sent. A slave that answers from its interrupt loads the next
  reply into SPDR there, so it never stopped receiving zeros. The write now only loads the
  shift register, and in a slave SPIF is cleared by the SPSR-then-SPDR sequence alone.
- **TWI: a slave transmitter sent its first byte for ever.** Statuses 0xB8, 0xC0 and 0xC8 did
  not exist, so nothing told the firmware that its byte had gone out: a `Wire.onRequest` that
  writes four bytes gave the master the first one four times. The STOP after a read also
  raised 0xA0, a slave receiver status, and Wire called `onReceive` with no bytes. 0xA0 is now
  raised only for a device addressed as a receiver; for the rest see `SimulateIncomingAck`
  below.
- **TWI: address recognition ignored TWEN and TWEA.** A device answered its address with the
  TWI disabled or with TWEA clear, where "by writing the TWEA bit to zero, the device can be
  virtually disconnected from the 2-wire Serial Bus" (datasheet, TWCR). A test that addresses
  the device has to set TWEA first, as `Wire.begin(address)` does.
- **TWI: slave receiver details.** Data after a general call reports 0x90 and 0x98 instead of
  0x80 and 0x88. After a NACK the device is no longer addressed, so the STOP raises nothing.
  A data byte for a device that was never addressed is ignored. Address 0 is answered only as
  a general call with TWGCE set: a device that never wrote TWAR, as after a plain
  `Wire.begin()`, took it for its own address.
- **TWI: a slave transfer left its last status in TWSR.** After 0x88, 0x98, 0xA0, 0xC0 or 0xC8
  the register kept that value once the firmware had cleared TWINT, so the device's next START
  as a master was reported as a repeated START (0x10 instead of 0x08). TWSR now reads 0xF8
  there, as it does on the chip when the TWI is not involved in a transfer.
- **TWI: bus events while the slave holds SCL.** An address, data byte, acknowledge bit or
  STOP sent while a status was still waiting for the firmware overwrote that status, which the
  firmware then never saw. No master can clock an event in that time, so they are now ignored
  until `IsClockStretched` is false. An address sent to a device that is still addressed is a
  repeated START: the receiver gets 0xA0 first, the call returns false, and the host sends the
  address again. Clearing TWEN ends the transfer in progress.

### Bug Fixes: an audit against the datasheets

Found by reading every peripheral against its datasheet and reproduced with firmware built by
avr-gcc before each fix. A host or a test may notice these changes of behaviour:

- SLEEP stops the CPU, and `OnSleep` is raised only when SE is set.
- After a STOP in master mode TWINT is not set: wait for TWSTO to clear. `TwiPeripheral.SlaveAddress`
  reads 0x7F after reset, not 0.
- After a watchdog reset the watchdog stays on until the firmware clears WDRF and then WDE.
- `UsartPeripheral.WriteByte` returns true for a frame lost to an overrun (the frame was taken).
- A timer enabled with a prescaler counts on the next tick of the shared prescaler, not N cycles
  after the write, so cycle stamps of timer events move by less than one prescaler period.
- With its transmitter enabled a USART takes TXD from the port, and an enabled SPI takes its pins,
  as the alternate function tables of the datasheet say: `GetPinState` and listeners on those pins
  see the peripheral, not PORT and DDR.
- In the sleep modes below idle the timers, the USART, the SPI and the ADC stand still.
- Waking from power-down takes the start-up time of the oscillator (16,384 cycles on the Uno and
  Mega presets), and not every interrupt wakes the chip from the deeper modes: see Core below.
- A compare match sets its flag one timer clock later than before, on the clock after TCNTn
  equals OCRnx. At clk/64 that is 64 cycles.
- Flash that no image programmed reads 0xFF, not 0, and a hex load erases the chip first.
- `SpiPeripheral.SpiMode` returned 2 for mode 1 and 1 for mode 2.
- SPM Z+ (0x95F8) throws on the classic core, as the other AVRxm-only instructions do; it ran as a
  NOP.

**Core**

- **ATtiny13 and ATtiny24 crashed on the first call.** `Reset()` put SP at the end of the data
  array, which is RAMEND only when SRAM starts at 0x100. Both chips have an 8-bit stack pointer,
  and avr-gcc's startup code for them writes SPL only, so SPH kept a wrong 1 and the first push
  landed outside the data space. SP now resets to `Cpu.RamEnd`, the last SRAM address for the
  RAMSTART the board declares (0x9F and 0xDF for these two).
- **SLEEP did not stop the CPU.** It called `OnSleep`, also with SE clear, and went on, so
  `sleep_mode()` returned at once and firmware that sleeps between events ran flat out. On the
  ATtinies the mode was read from 0x53, which is TCCR0B there. With SE set the CPU now stops
  until an enabled interrupt wakes it: four cycles, the start-up time of the mode, the ISR, and
  then the instruction after SLEEP. With I clear nothing wakes it; a reset does. The modes below
  idle stop the clocks the datasheet stops: in power-down the Timer0 tick behind `millis()` no
  longer wakes the chip, and Timer/Counter2 on its crystal keeps running in power-save.
- **PRR did nothing**, so `power_timer0_disable()` and its siblings had no effect, and
  `LowPower.idle()` with the timers off was woken by Timer0 every millisecond.
- **SPM ran as a NOP and LPM always read flash.** Flash self-programming works, and code that
  reads the signature, the calibration byte, the fuses or the lock bits gets the values of the
  chip instead of flash bytes. Interrupts always went to the application vectors; IVSEL moves
  them to the boot section. Optiboot programs and starts a sketch over the USART.
- **Too many things woke the chip.** The analog comparator wakes it from idle only, EEPROM ready
  and SPM ready from idle and ADC noise reduction, the USI counter overflow from idle, and an
  edge on INT0 of an ATtiny or on INT7:4 of the ATmega2560 from idle, because those edges are
  detected with the I/O clock. The low level of INTn, the pin changes, the TWI address match, the
  USI start condition and the watchdog wake it from every mode, and so do the edges of INT0 and
  INT1 on the ATmega328P: its older datasheets say they need the clock, which Atmel's support
  called an error of the datasheet and the 2020 edition no longer says
  (`ExternalInterrupt.EdgeNeedsIoClock` decides, one flag per interrupt).
- **A wake-up was one jump of the cycle counter.** The request now starts the oscillator, the
  start-up time passes like the sleep itself, and the interrupt is served after it, if it is
  still there: a low level on INTn that ends during the start-up time wakes the chip without an
  interrupt. A run no longer overshoots its target by the start-up time, and the watchdog keeps
  time through it.
- **Only one run loop passed a sleep in one step.** The Lut and Switch decoders of the runner and
  every TestKit run that counts instructions executed one SLEEP per cycle, so asleep
  `RunUntil(predicate)` spent its 100,000 instructions on 6 ms. Every loop passes a sleep now.
- **A page erase or write in the NRWW section added 4.1 ms to the cycle counter at once**, and
  every timer event of that time ran in a burst at its end. The CPU halt passes in time.
- **The boot lock bits did not disable interrupts or refuse LPM.** With BLB12 programmed, as on
  an Uno with its bootloader, code in the boot section takes no interrupt while the vectors are
  in the application section, and the application reads 0xFF from the boot section; BLB02 is
  the mirror image. The lock bits of the presets start unprogrammed, as BOOTRST does.
- **LPM and ELPM past the end of flash threw.** The address wraps, as the datasheets say of the
  Z pointer ("Z15: always ignored" on the ATmega328P).
- **Unprogrammed flash read 0x00.** It reads 0xFF, which bootloaders look for to tell whether an
  application is there, and which a page written through SPM without an erase is ANDed with.

**Ports and external interrupts**

- **Writing PCICR (GIMSK on the ATtinies) did nothing to pending requests.** A pin change flag
  set while its group was off never ran its vector when the group was turned on, and turning a
  group off left a queued request in place.
- **An INTn edge was ignored while EIMSK masked it.** The edge sets INTFn whatever the mask, so
  the stale-edge interrupt right after `attachInterrupt` now happens, as on the chip. Level
  mode still sets no flag.
- **The PUD bit of MCUCR was ignored**, so pulled-up inputs read 1 with every pull-up disabled.
  It is bit 4 on the megas and bit 6 on the ATtinies.
- **DIDR0, DIDR1 and DIDR2 were ignored.** A disabled digital input now reads 0 and its edges
  reach nothing, unless the pin change interrupt of that pin is enabled, which keeps the input
  on as the alternate function tables say.
- **An open-drain output read its own latch.** A line that a two-wire peripheral has released
  reads what the bus holds, so a USI I2C slave sees the clock its master pulls low.

- **PINx followed the pin in the same instruction.** It is read through the input synchroniser:
  a value written to PORTx or DDRx reaches PINx one clock after the next instruction starts
  ("when reading back a software assigned pin value, a nop instruction must be inserted"), a
  level from outside one clock later, and the pin change flag three clocks after the pin.
  Listeners, `GetPinState` and `Data[PINx]` still show the pin at once. It costs nothing unless
  the next instruction reads that PINx.

**Timers**

- **ICRn lost its high byte in the 8, 9 and 10-bit modes.** ICRnH was masked like OCRnxH, so
  `ICR1 = 39999` written while Timer1 was in the Arduino core's mode 1 read back 63. Only the
  OCRnx registers are masked.
- **ICP1 was not wired on the ATmega328P.** An edge on PB0 (Arduino pin 8) captured nothing.
- **Input capture overwrote TOP.** In modes 8, 10, 12 and 14 ICRn is TOP and the capture input
  is disconnected; an edge changed the period. ICFn is set at TOP there.
- **FOCnx with COMnx = 0 took the pin away from the port**, for good.
- **ICNCn was ignored.** With the noise canceller on the capture comes four system clocks after
  the edge and a shorter pulse is filtered.
- **A write of TCNTn = OCRnx still changed the fast PWM pin** on the next timer clock; the
  compare match after a TCNTn write is blocked for the pin as it was for the flag.
- **Each timer had a prescaler of its own that restarted with TCCRnB.** The prescaler is one
  free-running counter shared by the synchronous timers, so the first count comes 1 to N cycles
  after enabling. GTCCR is modelled: PSRSYNC and PSRASY restart it, TSM holds the timers halted.
- **ATtiny85 Timer1: TOV1 was set by the CTC1 clear.** It is set by an overflow from 0xFF in
  normal mode and at OCR1C in PWM mode only.
- **ATtiny85 Timer1: PWM details.** A write to OCR1A or OCR1B waits until the counter reaches
  OCR1C; a compare value equal to OCR1C holds the output instead of pulsing it for one clock; a
  counter written above OCR1C still matches on its way to 0xFF; a GTCCR write with TSM set keeps
  PSR0; and a write to TCCR1 or GTCCR no longer takes PB1 away from Timer0.
- **PLLCSR did nothing on the ATtiny85**, so firmware that waits for PLOCK hung (ATTinyCore with
  Timer1 on the PLL). PLOCK reads 1 from 100 us after PLLE is set, and PCKE clocks Timer1 from
  the 64 MHz PCK, or 32 MHz with LSM.
- **ATtiny85 Timer1: every write to TCCR1 restarted the prescaler.** `analogWrite` writes it
  again with the same clock select, and the PWM period in which it did came out longer. The
  prescaler runs free and only PSR1 resets it.
- **Timer2 ignored ASSR.** With AS2 set it counts on the crystal at TOSC1 (32,768 Hz by default)
  with no drift over long runs. Writes to TCNT2, OCR2x and TCCR2x take effect on the second
  TOSC1 edge, with the update busy flags set until then, and the interrupt flags arrive one
  timer clock and three CPU cycles late.
- **Timer/Counter2 on the I/O clock stood still in power-save.** "If Timer/Counter2 is enabled,
  it will keep running during sleep": it runs in power-save and extended standby whether it is
  on its crystal or not, and wakes the chip; in ADC noise reduction only the crystal keeps it
  going. On its crystal, a compare flag came two timer clocks after the match; it comes one.
- **Compare matches came one timer clock early.** The datasheet sets OCFnx "at the next timer
  clock cycle", on the clock that takes TCNTn past OCRnx, and in CTC mode on the clock that
  clears it. The model did it when the counter reached OCRnx, so at clk/64 the interrupt came 64
  cycles early and a CTC handler read TOP in TCNTn where the chip has BOTTOM. The flags, OCnx in
  the non-PWM modes and `OnTimerEvent` come one clock later; periods and duty cycles are
  unchanged. OCRnx = 0 matches on the first clock after the timer starts.
- **Phase correct PWM: TOVn, ICFn and the buffered OCRnx came one clock early.** They act on the
  clock that leaves TOP or BOTTOM, as figure 15-12 of the datasheet draws them.
- **A TCNTn write blocked only the fast PWM pin.** It blocks the compare match of the next timer
  clock in every mode, flags included, and written equal to an OCRnA or ICRn that is TOP it
  makes the counter miss TOP and run on to MAX.
- **GTCCR did nothing to Timer/Counter0 of the ATtiny85**: TSM with PSR0 now holds it.
- **An edge on Tn or ICPn acted in the instruction it arrived in.** "The synchronization and edge
  detector logic introduces a delay of 2.5 to 3.5 system clock cycles": the counter counts, and
  the capture is taken, three clocks after the edge, seven with the noise canceller. Edges closer
  together than that each count on their own cycle.
- **OC0A and OC1C of the ATmega2560 fought over PB7.** With both enabled the pin carried the
  waveform of whichever timer wrote last. They go through the output compare modulator: the pin
  is their AND with PORTB7 at 0 and their OR with PORTB7 at 1.

**USART**

- **The receive buffer held one byte.** The chip keeps two frames in a FIFO and a third in the
  shift register, and a Data OverRun happens only when all three are full and another start bit
  arrives. Firmware that stops reading for two or three frame times lost bytes it keeps on the
  chip. FE, UPE, DOR and RXB8 now follow the frame at the head of the buffer.
- **A write to UDR with the transmitter disabled was sent.** The byte waits in the buffer and
  goes out when TXEN is set. Turning TXEN off and on with the buffer full no longer sets UDRE.
- **MPCM had no effect.** Frames without the address mark are ignored while it is set.
- **Master SPI mode (UMSEL = 11) was timed as an asynchronous frame and received nothing.**
- **TXD and RXD did nothing.** TXD carries each frame bit by bit while something listens to the
  port. A falling edge on RXD starts a frame that is sampled as the chip samples it (the three
  middle samples of 16, or of 8 with U2X, by majority; a start bit that reads high is rejected),
  with parity and framing errors. Two emulated chips whose TXD and RXD a host forwards to each
  other can talk.
- **A frame was received with the USART's clock stopped** (PRUSART0, or a sleep mode below idle).
- **The start bit was taken on the exact cycle of its edge.** The receiver sees it on the next
  tick of the baud rate generator, up to one sample late, which is what decides whether a sender
  a few percent fast is still received.
- **`BaudRate` ignored CLKPR**, as `SpiPeripheral.SpiFrequency` did: both follow the clock on
  the presets.
- **XCK did nothing, and the synchronous mode was the asynchronous one with another divisor.**
  In synchronous mode the direction of XCK selects master or slave and UCPOL the edges; in
  master SPI mode XCK, TXD and RXD carry the transfer with UCPOL, UCPHA and UDORD, and the byte
  is read from RXD when no handler supplies it.

**SPI**

- **A master cleared SPIF and WCOL on any SPDR write.** They need the SPSR read with the flag
  set first; SPIF is also cleared by its vector.
- **Clearing SPE during a transfer still completed it.**
- **SCK, MOSI, MISO and SS were plain port pins.** In master mode SCK idles at CPOL and SCK and
  MOSI move for every bit when something listens to the port; with no byte-level handler the
  byte is shifted in from MISO. SS as an input driven low clears MSTR and sets SPIF. In slave
  mode a high SS drops a partial byte and releases MISO, and clock edges from outside shift a
  byte in and out.
- **`SpiMode` had modes 1 and 2 the wrong way round** (CPHA as the high bit).
- **A slave took a write to SPDR in the middle of a byte.** The write is refused and WCOL set.

**USI**

- **The USI drove nothing.** Its output bit went into DDRB, and on DI instead of DO. Three-wire
  mode drives DO through the output latch; two-wire mode pulls SDA low or releases it; PORTB
  and DDRB keep their values. ATTinyCore's `SPI.transfer` and Wire on the USI exchange the
  right bytes.
- **The start detector watched only writes of the firmware.** It watches the pins, whoever
  drives them, and holds SCL low after a start condition until USISIF is cleared, and after a
  counter overflow in the mode that asks for it.
- **The external clock and the Timer/Counter0 compare match did not clock it**, and taking a
  USI vector cleared its flag, which only a written one does.

**TWI**

- **Firmware could write the status bits of TWSR.** `TWSR = 0;` cleared the status and the next
  START read 0x10 instead of 0x08. Only TWPS1:0 are writable.
- **Clearing TWEN during a transfer stopped the TWI for good.** The event stayed busy, so after
  a disable and re-enable no START was sent; Wire's timeout with reset does exactly this.
- **The master hung after a NACK.** A data byte loaded after 0x20 or 0x30 was never sent.
- **TWSTA with TWSTO sent only the START.** The host now sees a STOP and then a START.
- **No write collision.** A TWDR write while TWINT is low is ignored and sets TWWC.
- **A STOP set TWINT.** On the chip TWSTO clears itself once the STOP is sent and TWINT stays
  clear. TWSTO outside master mode releases the bus without a STOP.
- **The core cleared TWINT when it took the vector.** The flag stays set until the firmware
  writes a one to it, and an ISR that returns without doing so is entered again.
- **Reset values.** TWAR resets to 0xFE and TWDR to 0xFF, and TWCR no longer starts with TWINT
  set.
- **SDA and SCL did nothing.** With TWEN set they are open-drain pins of the TWI. A master with
  no byte-level handler runs the bus on them, with the period of the bit rate generator, clock
  stretching, ACK and data read from SDA, and lost arbitration; a slave listens to them, holds
  SCL while TWINT is set, and is woken by its address from every sleep mode. Arduino Wire
  master and slave sketches talk pin to pin between two Unos.

**ADC**

- **No ATtiny could have an ADC**: where REFS2, ADLAR and MUX5 live was fixed to the megas, and
  `analogRead` on an ATtiny85 waited for ever. The layout is configuration data now.
- **The differential channels of the ATmega2560 read 0 V.** They convert at gain 1, 10 and 200
  to a two's complement result.
- **The input was read when the conversion started.** It is sampled at the sample-and-hold: 1.5
  ADC clocks in, 13.5 on the first conversion, 2 when auto-triggered, 2.5 when free running.
- **Auto-triggered conversions took 13 clocks**; they take 13.5, and the trigger source comes
  from the ADTS table of the chip.
- **The ADCL/ADCH lock was missing**: a conversion that completes between the two reads is lost.
- **Clearing ADEN did not stop a conversion.**
- **Auto trigger sources other than free running did nothing.** A conversion now starts on the
  rising edge of the interrupt flag ADTS selects (a timer compare match or overflow, INT0, a
  pin change, the analog comparator), with the interrupt of that flag enabled or not. The flag
  has to be cleared before it can trigger again, as on the chip.
- **Entering ADC noise reduction or idle did not start a conversion.** With the ADC enabled in
  single conversion mode it does, and with ADIE set the end of it wakes the CPU.
- **ADSC written with ADEN clear started a conversion** that ended with a result of 0, and cut
  short a real one started in the meantime.
- **The temperature sensor read the wrong temperature by default.** On the ATtinies it read 77 °C;
  their default is the 300 LSB that the datasheets give for 25 °C. On the ATmega328P the default
  was 0.378 V, which the datasheet's table has at 85 °C; it is now the 314 mV of 25 °C, 292 with
  the 1.1 V reference.

**Watchdog**

- **A watchdog reset left the watchdog off.** WDE is held set while WDRF is set, so firmware
  that never clears WDRF resets every 16 ms on the chip and restarted once here.
- **The timeout was short by up to 10%**: an integer division made a 1 s timeout at 1 MHz fire
  after 918 ms.
- **WDE could not be set without the timed sequence.** Only clearing WDE or changing the
  prescaler needs it.

**EEPROM**

- **EEMPE and EEPE written in one write to EECR started a write.** The chip needs EEMPE first
  and EEPE within four cycles after it.

**Board presets**

- **The ATtiny13 and ATtiny24/44/84 presets had ports and nothing else**, so `delay()` never
  returned on them. They have Timer/Counter0 with its PWM pins, INT0, the pin change interrupts,
  the ADC, the EEPROM, the watchdog and CLKPR; the x4 also has the 16-bit Timer/Counter1 and the
  USI.
- **The ATtiny85 preset had no ADC, USI, watchdog or clock prescaler**: `analogRead` hung and
  `wdt_enable` never reset the chip.
- **CLKPR did not change the run time.** `RunMilliseconds` and the waits built on it used the
  frequency set at construction, so firmware that halved its clock ran for twice the simulated
  time. `WithFrequency` called after construction did not reach the watchdog or the EEPROM.
- **The ATtiny13 and ATtiny24/44/84 presets had no fuses or signature.** `boot.h` reads them, and
  SPM works with SELFPRGEN programmed. The ATtiny13A has no way to read its signature.
- **The fuses were only values to read.** CKDIV8 sets the reset value of CLKPR, WDTON keeps the
  watchdog on in reset mode, and SUT and CKSEL set the start-up time from power-down. The
  presets keep CKDIV8 and WDTON unprogrammed. OSCCAL holds the calibration byte after a reset.

- **Code in a blocked RWW section ran.** "When the RWWSB bit is set, the RWW section cannot be
  accessed": after a page erase or write the application section now reads 0xFFFF to the fetch
  as it read 0xFF to LPM, until RWWSRE, a page load or a reset. A boot loader that jumps to the
  application without `boot_rww_enable()` fails here as it does on the chip. While the bit is
  set `Cpu.ProgramMemory` shows the section blank.
- **An EEPROM write did not disturb a page load.** "If the EEPROM is written in the middle of an
  SPM Page Load operation, all data loaded will be lost."
- **The ATtinies multiplied.** `MUL`, `MULS`, `MULSU`, `FMUL`, `FMULS` and `FMULSU` are no-ops on
  the chips without the hardware multiplier (measured with a debugWIRE debugger; the manual only
  lists them as not available). `Cpu.HasMultiplier` is false on the ATtiny presets. The same
  measurements found that the two-word `JMP` and `CALL` work on those chips, as they do here.
- **SPH had eight bits on every chip.** The ATtiny25/45/85 and ATtiny24/44/84 have SP9 and SP8
  only and the ATtiny13 has no SPH; the missing bits read as zero (`Cpu.StackPointerBits`).
- **No brown-out reset.** `WatchdogPeripheral.BrownOutReset()` resets the CPU with BORF set in
  MCUSR; every reset by the host used to be an external one.
- **A peripheral stopped by PRR still took writes.** "The current state of the peripheral is
  frozen and the I/O registers can not be read or written": while its power reduction bit is
  set, a write to a register of a timer, the USART, the SPI, the TWI, the ADC or the USI changes
  nothing, a one written to a flag does not clear it, and a read has no side effect. In a
  shared register only the stopped peripheral's bits are frozen. What reaches a stopped
  peripheral on its pins waits for its clock too. PRTIM2 does not stop Timer/Counter2 on its
  crystal: it "shuts down the Timer/Counter2 module in synchronous mode (AS2 is 0)".
- **A write to UDRn cleared TXCn.** "The TXCn Flag bit is automatically cleared when a transmit
  complete interrupt is executed, or it can be cleared by writing a one to its bit location",
  and "the TXCn Flag must be cleared before each transmission (before UDRn is written) if it is
  used for this purpose": the flag stays set across a write to UDRn, which is why the Arduino
  core clears it by hand before each byte.
- **UPE could be set with parity checking off.** "If Parity Check is not enabled the UPEn bit
  will always be read zero."
- **TWSR kept its last status after TWINT was cleared.** "The TWSR only contains relevant status
  information when the TWI Interrupt Flag is asserted": it reads 0xF8 from the write of a one to
  TWINT until the next status, and `TwiPeripheral.Status` with it.
- **TWDR did not hold the slave's own address.** "TWDR always contains the last byte present on
  the bus": after 0x60, 0x70 and 0xA8 it holds SLA+W, SLA+R or the general call byte, and after
  arbitration lost in the address the winner's.
- **TWI on the pins:** a START or STOP inside an address byte or its acknowledge is a bus error,
  as inside a data byte; TWSTO written in slave mode leaves the slave unaddressed with both
  lines released; a master receiver's 0x50 or 0x58 reports the acknowledge it sent; and on the
  ATmega2560 "if another interrupt occurs during TWI Power-down address match and wakes up the
  CPU, the TWI aborts operation".
- **XCK stood still between frames.** In synchronous master mode XCK is the baud rate generator
  and runs for as long as the mode is on (the clock generation figure has no gate on it), so a
  master now receives without transmitting, and a frame starts on the next leading edge.
- **A synchronous slave acted on an XCK edge at once.** "This process introduces a two CPU clock
  period delay": TXD changes and the receiver takes its bit two clocks after the edge reaches
  the pin.
- **Two TWI masters of different speeds did not synchronise their clocks.** "All masters listen
  to the SCL line, effectively starting to count their SCL high and low time-out periods when
  the combined SCL line goes high or low": a master whose SCL is pulled low by another starts
  its low period then. Two STARTs on the same cycle both go ahead.
- **Reserved bits of UBRRnH (15:12), TWCR (bit 1) and TWAMR (bit 0) took what was written**;
  they read as zero.
- **Timer/Counter2 on its crystal compared during a write.** "The Output Compare function is
  disabled during writing to OCR2x or TCNT2": no compare match while the busy flag of TCNT2 or
  of that channel's OCR2x is set. "TCNT2 will read as the previous value (before entering sleep)
  until the next rising TOSC1 edge" after a wake-up, and "if re-entering sleep mode within the
  TOSC1 cycle, the interrupt will immediately occur and the device wake up again".
- **ADC conversions were timed from the write to ADSC.** "The prescaler starts counting from the
  moment the ADC is switched on ... the conversion starts at the following rising edge of the ADC
  clock cycle": conversions now run on the grid of the ADC clock, an auto trigger resets the
  prescaler after the "three additional CPU clock cycles" of its synchronisation, and
  free-running conversions sample 1.5 clocks after the one before (they sampled at 2.5; the
  ATtiny24/44/84 alone has 2.5 and 14 clocks, from its own table). The channel is latched when
  the conversion starts, not at the write to ADSC.
- **Differential conversions of the ATmega2560 ignored CKADC2**: started while it is high, one
  takes 14 ADC clocks, as every free-running one after the first does.
- **REFS and ADLAR.** On the ATtiny85 and ATtiny24/44/84 "whenever these bits are changed, the
  next conversion will take 25 ADC clock cycles", and on every chip "changing the ADLAR bit will
  affect the ADC Data Register immediately".
- **A reset restarted the chip at once.** "The start-up sequence for the clock includes both the
  time-out delay and the start-up time when the device starts up from reset": a reset now holds
  the chip for the time its clock fuses select (16K CK + 14 CK + 65 ms on the Uno and Mega
  presets), with every time base starting at the release. `Cpu.ResetDelayCycles`, `Cpu.InReset`;
  `AvrTestSimulation.Reset()` returns after the hold.
- **Reserved bits stored what was written.** Each preset now carries the bits of every I/O
  register that exist, taken row by row from the Register Summary of its datasheet (86
  registers on the ATmega328P, 183 on the ATmega2560, 51, 59 and 35 on the ATtinies), and a
  write never stores or hands to a peripheral a bit that does not exist. PORTC of an Uno has
  no bit 7, RAMPZ of a Mega two bits, OSCCAL of the ATtiny13A seven.
  `MmioController.SetImplementedBits`, `ReservedBits`, `AvrBuilder.WithReservedBits`.
- **The start-up time after a wake-up ignored CLKPR.** The tables count cycles of the clock
  source: with the clock divided by 8, the 16K CK of a crystal last 2,048 CPU cycles.
- **The AREF pin of the ATtinies stayed a port pin.** "Pullup and output driver are disabled on
  PA0 when the pin is used as an external reference" (PB0 on the ATtiny85): selecting the
  external reference in ADMUX takes the driver and the pull-up of that pin.
- **RESET, XTAL1 and XTAL2 were ordinary port pins.** "If PB7 is used as a clock pin, DDB7,
  PORTB7 and PINB7 will all read 0", and the same for PB6 and, with RSTDISBL unprogrammed, PC6:
  the fuses now take these pins from the ports of the ATmega328P, and on the ATtinies the RESET
  and clock pins are not driven and read 0 in PINx. A programmed CKOUT fuse takes the clock
  output pin "regardless of the PORTB0 and DDB0 settings". Changing a fuse from the host gives
  the pins back. AS2 takes the oscillator pins of Timer/Counter2 (PB6 and PB7, PG4 and PG3), and
  a programmed JTAGEN takes PF4 to PF7 of the ATmega2560 until JTD is set, which needs "this bit
  to the desired value twice within four cycles".
- **BODS was an ordinary bit.** It is set only by its timed sequence and "is automatically
  cleared after three clock cycles".
- **Timer/Counter1 of the ATtiny85 acted on a write at once.** Its registers, TCNT1 and its
  flags pass through the synchronisation registers of the datasheet's figure (½ + 1 CK in,
  1 + ½ CK out): a write is in the counter three cycles later, and "the read back values are
  delayed for the Timer/Counter1 (TCNT1) register and flags".
- **The 16-bit timers had no shared TEMP register.** "The same temporary register is shared
  between all 16-bit registers": a write of a high byte goes to TEMP alone and the write of the
  low byte stores both; a read of TCNTnL or ICRnL loads TEMP, which the read of the high byte
  returns; OCRnx is read directly. An interrupt routine that touches a 16-bit register between
  the two halves of an access in the main program corrupts it, as on the chip.
- **ICRn could be written in any mode.** "The ICR1 Register can only be written when using a
  Waveform Generation mode that utilizes the ICR1 Register for defining the counter's TOP
  value": in the other modes the write is lost, so the mode has to be selected before ICRn is
  written.
- **A timer output took the PORT bit when it was connected.** Each channel has its OCnx
  register: "If a system reset occur, the OC0x Register is reset to 0", and it keeps its value
  through mode changes and while COMnx is 0. Setting COMnx shows that register on the pin.
- **The FOCnx bits of TCCRnC read back as written**; they "are always read as zero".
- **ATmega2560: sleeping again within one TOSC1 cycle** of a Timer/Counter2 wake-up now loses
  the interrupt ("the interrupt will not occur, and the device will fail to wake up"), where
  the ATmega328P's datasheet has it occur at once.
- **CLKPCE and WDCE read zero during their windows.** Each reads one until hardware clears it
  four cycles after it was written (CLKPCE also when CLKPS is written), and "rewriting the
  CLKPCE bit within this time-out period does neither extend the time-out period, nor clear the
  CLKPCE bit". SIGRD and SPMEN "auto-clear" after three cycles on the ATmega328P, ATmega2560 and
  ATtiny84.
- **The ATtiny15 compatibility mode of the ATtiny85 was missing.** "The ATtiny15 compatibility
  mode is selected by writing the code "0011" to the CKSEL fuses": Timer/Counter1 then has the
  ATtiny15's prescaler and clock select table, PCKE and PLLE are always set, OCR1B is replaced
  with OCR1C, and "neither writing to CLKPR, nor programming the CKDIV8 fuse has any effect on
  the system clock". In this mode the PWM duty cycle follows "D = ((OCR1A + 1) x TTCK1 - TPCK) /
  ((OCR1C + 1) x TTCK1)", and CKDIV8 does not shorten the reset time-out either.
- **PLLCSR with the PLL as the ATtiny85's system clock.** With CKSEL = 0001 PLLE read 0 and LSM
  could be set: "If PLL is selected as a system clock source the value for this bit is always
  1" and "LSM can not be set if PLLCLK is used as system clock". PLLE and PLOCK now read 1 and
  LSM stays clear.
- **A TC1 interrupt enabled while its flag was in the output synchronisation was lost.** On the
  ATtiny85, OCIE1A written in the cycle of the match found OCF1A not yet in TIFR and the flag
  then came in without a request: "When the I-bit in SREG, OCIE1A, and OCF1A are set (one), the
  Timer/Counter1 A compare match interrupt is executed".
- **OCR1A and OCR1B were never latched in PWM mode with OCR1C = $00.** "The value is latched into
  OCR1A or OCR1B when the Timer/Counter reaches OCR1C": with OCR1C at $00 the counter reaches it
  on every clock.
- **Phase correct PWM lost its symmetry when OCRnx left MAX.** "OCnx has a transition from high
  to low even though there is no Compare Match. The point of this transition is to guarantee
  symmetry around BOTTOM": the 8-bit timers take the up-counting level at TOP in the two cases
  the datasheet names.
- **SBI and CBI on EIFR, PCIFR and TIFRn cleared other flags.** "The CBI and SBI instructions will
  only operate on the specified bit, and can therefore be used on registers containing such
  Status Flags": SBI clears the addressed flag alone and CBI clears none.
- **EEPROM during a write.** "While EEPE is set, any write to EEPMn will be ignored", and "it is
  neither possible to read the EEPROM, nor to change the EEAR Register": both keep their value.
  "If a reset occurs while a write operation is in progress, the write operation will be
  completed": a reset used to end the write at once; it now takes its programming time, with
  EEPE set after the reset.
- **WDIE was cleared at the time-out on every chip.** On the megas and the ATtiny13A "executing
  the corresponding interrupt vector will clear WDIE and WDIF automatically by hardware"; only
  the ATtiny85 and ATtiny24/44/84 clear it at the time-out (`WatchdogConfig.ClearsWdieAtTimeout`).
- **The clamp of a masked INTn pin in the deep sleep modes was missing.** "If a logic high level
  is present on an asynchronous external interrupt pin ... while the external interrupt is not
  enabled, the corresponding External Interrupt Flag will be set when resuming from the above
  mentioned Sleep mode."
- **The USI kept its pull-ups in two-wire mode.** "Pull-ups on the SDA and SCL port pin are
  disabled in Two-wire mode": a released line that is an input reads what the host puts on it.
- **USICLK shifted in DI as it was at the strobe.** "The value shifted into the USI Data Register
  is sampled the previous instruction cycle."
- **A USIDR write and a clock on the same cycle both took effect.** "If a serial clock occurs at
  the same cycle the register is written, the register will contain the value written and no
  shift is performed."
- **CPC cleared Z when its eight-bit result was zero after a borrow.** The instruction set
  manual gives Z of CPC as "Previous value remains unchanged when the result is zero; cleared
  otherwise", the result being eight bits: 0x00 - 0xFF - 1 is 0x00 and keeps Z, as SBC already
  did. The handler came that way from the parent emulator.
- **The EEPROM could be programmed during a flash write.** "The EEPROM can not be programmed
  during a CPU write to the Flash memory": EEPE set during a page erase or page write starts
  nothing. And EE READY was served during it: "The interrupt will not be generated during
  EEPROM write or SPM" (the ATmega2560's text has no such exception and keeps serving it).
- **A write of WDTCSR restarted the watchdog counter.** "The system uses the WDR - Watchdog
  Timer Reset - instruction to restart the counter", and "a change in the WDP bits can result
  in a time-out when switching to a shorter time-out period": a write now starts the count only
  when the watchdog was stopped, and a shorter prescaler whose time has passed times out at
  once.
- **The timed sequences counted their four cycles in two ways.** IVCE, WDCE, EEMPE, BODSE and
  JTD refused a second write in the fourth cycle after the first, which CLKPCE and SPMEN took.
  All take it now, and the enable bit reads one through that cycle ("cleared by hardware four
  cycles after it is written").
- **Reserved watchdog prescaler values gave time-outs of up to 512 s on the ATtiny85 and
  ATtiny24/44/84.** "If selected, one of the valid settings below 0b1010 will be used": they
  select the longest valid one. The megas and the ATtiny13A only call the values reserved and
  are unchanged.
- **WDTON locked WDIE at zero on every chip.** The megas, the ATtiny13A and the ATtiny24/44/84
  say so; the ATtiny85's datasheet only has WDE read as one, so its WDIE stays writable
  (`WatchdogConfig.WdtonLocksWdie`).
- **The comparator kept using the ADC multiplexer under PRADC.** "The analog comparator cannot
  use the ADC input MUX when the ADC is shut down": the megas' negative input is AIN1 then. On
  the ATtinies the comparator "cannot be used when the ADC is shut down": ACO and ACI stand
  still.
- **The sleep clamp left the pin change pins out.** Their override rows read DIEOE = PCINTn •
  PCIEx: in power-down, power-save and standby a pin in PCMSK whose group interrupt is off is
  clamped like the masked INTn pins, an edge sets no PCIFn, and the clamp going on and off is
  the change the logic sees.
- **A listener of a port was not told when a fuse, AS2 or JTD changed the pull-up of a pin it
  took.**
- **The TWI let SCL go after a lost arbitration and after a bus error.** "As long as the TWINT
  Flag is set, the SCL line is held low", in status 0x38 and 0x00 as in every other.
- **The USART transmitter started a frame on the cycle UDR was written.** "The Transmitter
  divides the baud rate generator clock output by 2, 8 or 16 depending on mode": a byte written
  to an idle transmitter waits, UDRE clear, for the next tick of that clock. The datasheet does
  not give the divider's phase; it counts from the last UBRRnL write here.
- **A byte given by the host arrived a whole frame later, both stop bits included.** "The
  Receiver ignores this setting" (USBS), and "when the first stop bit is received ... the
  contents of the Shift Register will be moved into the receive buffer": it arrives at the
  third sample of the first stop bit, as it already did on the pins.
- **A phase and frequency correct timer started with TOP at zero never ran.** "The Timer/Counter
  Overflow Flag (TOV1) is set at the same timer clock cycle as the OCR1x Registers are updated
  with the double buffer value (at BOTTOM)": with TOP at zero the counter stays at BOTTOM, sets
  TOVn each timer clock and loads the buffered OCRnx. A sketch that selects mode 9 and then
  writes OCR1A blinks on a real Uno and now does here.
- **A TCNTn write turned a down-counting phase correct counter round.** The datasheet's "do not
  write the TCNT0 value equal to BOTTOM when the counter is downcounting" has the direction
  survive a write. Two cases measured on an ATmega328P stay: a counter written to BOTTOM counts
  up, and a write that lands on the update point loads the buffered OCRnx.
- **The ATtiny24/44/84 did not toggle OC1A in modes 8 and 10.** Its table gives COM1A1:0 = 01
  as "WGM13=1: Toggle OC1A on Compare Match" for the phase correct modes; the megas' tables
  name modes 9 and 11 and are unchanged (`TimerConfig.Wgm13TogglesOcaInDualSlopeModes`).
- **On the ATtiny85 a TCNT1 written equal to OCR1C cleared the counter.** "A software write
  that sets TCNT1 and OCR1C to the same value does not generate a compare match": the counter
  runs on to $FF, and in PWM mode sets TOV1 there.
- **The ATtiny85's OC1x outputs took the PORTB bit when connected.** The timer keeps the level
  of OC1A, OC1B and their inverted outputs, low after a reset and moved only by the actions
  COM1x selects.
- **A pin with several alternate functions had one override slot.** The port tables give the
  value of such a pin as a combination of its sources: "PVOV = SPI MSTR OUTPUT + OC2A" for PB3
  of the ATmega328P, "OC0B + OC1A + DO" for PB1 of the ATtiny85, and for PA5 of the
  ATtiny24/44/84 DO in three-wire mode and OC1B otherwise. The last writer used to win; each
  source now keeps its own enable and level and the port combines them as the table says.
- **The sleep clamp was worked out per function, not per pin.** A pin has one digital input
  with one enable, the OR of the terms of its row ("DIEOE = INT0 ENABLE + PCINT18 • PCIE2"):
  an enabled INT0 keeps the pin change logic of its pin listening, an enabled pin change
  interrupt keeps a masked INTn's input from being clamped, and the USI hears its pins in
  sleep only while USISIE or a pin change interrupt keeps them on. DIDR follows the same row.
- **Extended standby did not clamp the inputs.** "This mode is identical to Power-save mode
  with the exception that the Oscillator is kept running", and "in sleep modes where both the
  I/O clock and the ADC clock are stopped, the input buffers of the device will be disabled".
- **An SPI mode fault needed an edge on SS.** "If the SS pin is driven low by peripheral
  circuitry when the SPI is configured as a Master with the SS pin defined as an input", MSTR
  is cleared and SPIF set: also when the outside starts driving an SS that already read low,
  or when DDRx makes an externally driven SS an input.
- **TWDR of a TWI that was not addressed kept its old value.** "TWDR always contains the last
  byte present on the bus": an enabled TWI with TWEA set now takes every address byte it
  compares.
- **ADCL and ADCH could be written.** Their sixteen bits are read-only on all five chips.
- **A TCNTn write to a fixed TOP left OCnx at its down-counting level** on the 8-bit timers:
  "the OCnx value at MAX must correspond to the result of an up-counting Compare Match".
- **An EEPROM write in progress did not stop an SPM that came after it.** "An EEPROM write
  operation will block all software programming to Flash".
- **The ATtiny85 and ATtiny24/44/84 needed the timed sequence to change the watchdog
  time-out.** Their Table 8-1 gives, with WDTON unprogrammed, "How to Change Time-out: No
  limitations", and "a timed sequence is needed when disabling an enabled Watchdog Timer":
  `WDTCR = _BV(WDIE) | _BV(WDP2) | _BV(WDP1)` left the time-out at 16 ms and now sets one
  second. The megas and the ATtiny13A ask for the sequence whatever the fuse and are unchanged
  (`WatchdogConfig.TimeoutFreeAtSafetyLevel1`).
- **EEPE stayed set for good after EECR was written with EERE and EEPE together.** "If EEMPE is
  zero, setting EEPE will have no effect": firmware that polled EEPE hung. EEPE now reads one
  only while a write is in progress.
- **OSCCAL did not move the megas' EEPROM and flash write times.** "This oscillator is used to
  time EEPROM and Flash write accesses, and these write times will be affected accordingly",
  whatever clocks the CPU: the ATmega328P and ATmega2560 follow the typical curve of their
  datasheets, as the ATtinies already did. The system clock stays on the crystal.
- **Fuse and lock bits that do not exist read as stored.** They read one, as the tables'
  default values give: a lock byte of 0x0F set by the host reads 0xCF on the megas.
- **On the ATtinies the data space went on for 160 bytes past RAMEND.** Their SRAM starts at
  0x60, so the array that holds the registers and the RAM ends at RAMEND now, and an address
  past it stops the run as it does on the megas.
- **A single-ended ADC conversion was floored.** The datasheets define the ideal converter by
  its transitions, "the first transition (0x000 to 0x001) compared to the ideal transition (at
  0.5 LSB)", with a quantisation error "always ±0.5 LSB": the result is the nearest code, so
  1.0 V against 5 V reads 205, not 204. Differential conversions are still floored.
- **Entering idle or ADC noise reduction with ADATE set started no conversion.** "If the ADC is
  enabled, a conversion starts automatically when this mode is entered", whatever ADATE is.
- **A write of UBRRnH alone moved txclk.** The down-counter "is loaded with the UBRRn value each
  time the counter has counted down to zero or when the UBRRnL Register is written": the count
  in progress runs out at the old value.
- **In master SPI mode TXD stayed at the last bit sent.** "The communication line can be set to
  an idle (high) state": it returns high when no frame follows.
- **TWSR changed in the cycle TWINT rose.** "The TWI Interrupt Flag (TWINT) is asserted. In the
  next clock cycle, the TWI Status Register (TWSR) is updated."
- **TSM did not halt a timer that counts edges on Tn**, though "this ensures that the
  corresponding Timer/Counters are halted"; and a pulse on Tn or ICPn shorter than a clock was
  counted, though the pin "is sampled once every system clock cycle".
- **The ATmega2560's TOSC1 cycle after a Timer/Counter2 wake-up was counted from the flag.** "If
  the time between wake-up and re-entering sleep mode is less than one TOSC1 cycle, the
  interrupt will not occur": the wake-up is the end of the oscillator's start-up, so with a
  crystal the rule never applied.
- **A flag of the ATtiny85's Timer/Counter1 read back as cleared at once.** "The read back
  values are delayed for the Timer/Counter1 (TCNT1) register and flags (OCF1A, OCF1B, and TOV1),
  because of the input and output synchronization": it reads clear from the fourth cycle after
  the write on the system clock. And OSCCAL now moves PCK: "adjusting the RC oscillator via
  OSCCAL register will adjust the fast peripheral clock at the same time".
- **One mask stood for the three override signals of a pin a fuse or a register takes.** The
  driver, the pull-up and the digital input each follow their own row: the ATmega2560's PG4
  with AS2 and EXCLK reads the external clock on the pin, the ATmega328P's PB7 is taken by AS2
  with or without EXCLK, the ATtiny85's clock pins keep their input and their pull-up.
- **A call in the last words of flash stored an address the program counter cannot hold**, and
  a two-word instruction in the last word threw. "The Program Counter (PC) is 14 bits wide":
  the word after the last one is word 0, for the return address and for the second word.
- **`ST`, `STD` and `STS` wrote in their first cycle.** "The internal data SRAM access is
  performed in two clkCPU cycles" (Data Memory Access Times): a store writes in its second
  cycle, as a load reads in its second. A register written by a store took effect one cycle
  too early against an `OUT` in the same place, so on the megas, where only stores reach the
  registers above 0x5F, every USART, TWI, 16-bit timer, Timer2 and ADC write did. `SBI` and
  `CBI` read in their first cycle and write in their second for every register, not only for
  PINx.
- **A clock event due on the second cycle of a load or store ran after its access**, where it
  runs before the access of `IN` or `OUT` in that cycle: `LDS` on a flag read it one loop
  iteration later than `IN` at one alignment in every period, and a store's hook ran before
  the timer clock or the pin edge of its own cycle. The register access of a second cycle now
  comes after the events due by it. An event that resets the chip or moves the program counter
  there ends the instruction without its access.
- **Dated pin levels came out one clock event apart.** Several levels given to
  `GpioPort.SetPinValue` with cycles inside one instruction, or two pins dated on one cycle,
  reached the pins a cycle apart, and a level dated before one already queued waited behind
  it. Each is now applied on its own cycle, in the order of the cycles.
- **What a write started was counted from the start of the write's cycle.** "A write lands at
  the end of its cycle" is the reading for half clocks, and the timers and the TWI followed
  it; the SPI, the USART, the watchdog, the EEPROM, the comparator, the prescaler resets, the
  PLL lock, PRR and OSCCAL counted from the cycle before. All count from the landing now. For
  the SPI a chip has been measured: at fosc/2 a master that writes SPDR every 16 cycles loses
  every byte after the first, and one that writes every 17 sends them all (J. Levine, 2015,
  oscilloscope captures on an ATmega328P); with the old origin 16 cycles were enough.
- **`Cpu.EventCycle` dated an edge made by an instruction's write one cycle early**, against
  the same edge made by a clock event: it is the cycle after the write in the hooks and
  listeners of an instruction's write. The port and the USI no longer look at the opcode at
  the program counter to tell an instruction's write from the host's, which they got wrong
  for a host write just before an instruction that writes a register.
- **A pin moved by a peripheral's register read back in PINx one cycle early** (TXEN, the SPI,
  TWEN, a COM bit, the USI's wire mode, SRE, AS2): it reads back from the second cycle after
  the write, as a PORTx write does (Figure 14-4).
- **A dated pin level that was due could be overtaken** by a level set without a date, or by
  `ReleasePin`, when the host acted before the clock event that serves it; and a level dated
  in the past waited behind later ones instead of taking effect at once.
- **Two tests of the USI's start condition in sleep checked nothing.** Their precondition did
  not hold and was an assumption, which the test runner reports as inconclusive and leaves
  out of its summary. Every assumption in the tests is an assertion now.
- **Clock events due during an interrupt entry ran after the routine's first instruction.** They
  run when the entry is over, so that instruction, and a host reading the registers, see them.
- **A read of TCNTn by the host on the cycle of a TCCRnB write moved the first count.** A read
  changes nothing: every timer register of the Uno can be read after any cycle without moving
  an overflow, a match or a pin edge.

### New: fidelity additions

- `ExternalMemoryPeripheral`: the external memory interface of the ATmega640/1280/2560. XMCRA
  and XMCRB, the two sectors with their wait states (an external byte costs 1 + SRW cycles more
  than an internal one), XMM releasing the top address pins, a 64 KB memory a host can preload
  or two callbacks for a host that models the device, the pins the interface owns, and a stack
  placed in external memory, with its extra cycles. The Mega preset mounts it as
  `ExternalMemory`. The bus cycle is on the pins as the timing figures draw it, at whole-cycle
  resolution: the address with ALE, then RD or WR with the data, one cycle longer per wait
  state, the bus keeper of XMBK, and the address with an ALE pulse for an access to the internal
  SRAM, the bytes of the stack included. A read takes what a host drives on AD7:0 while RD is
  low, so a latch and a memory can be modelled from the pins alone.
- `TwiPinBus` in the TestKit wires SDA and SCL of several chips as the bus does, low while any
  of them pulls a line low.
- `UsartConfig.XckPort` and `XckPin`; `TwiConfig` names SDA and SCL. `TwiPeripheral.BusOnPins`
  says whether the bus is on the pins or played by the host: an `EventHandler` or a
  `SimulateIncoming` call takes it over, as before.

- `Mega2560<Peripheral>Config` in the core: `TimerPeripheral.Mega2560Timer0Config` to
  `Timer5Config`, `UsartPeripheral.Mega2560Usart0Config` to `Usart3Config`, `SpiPeripheral`,
  `TwiPeripheral`, `EepromPeripheral`, `WatchdogPeripheral` and `AdcPeripheral.Mega2560*Config`,
  and `GpioPort.Mega2560PortAConfig` to `PortLConfig` with INT0-7 and PCINT0-2.
  `ArduinoMegaSimulation` uses them.
- Timers sample their ICPn pin when the config names one (Mega Timer1/3/4/5), on the edge
  selected by ICESn.
- `TimerConfig.CreateNew` takes nullable arguments, so an explicit 0 can be set.
- `AdcPeripheral.Avcc` and `Aref` are settable (5 V by default).
- `Cpu.OnInterruptDispatch`, `OnBreakpoint` and `OnSleep` are per-CPU events; the static
  `Interrupt` hooks still work but are obsolete, because they fire for every CPU in the
  process.
- `AvrRunner.Run(budget)`, `RunUntil(cycle)` and `RunCycles(budget)` carry the target across
  calls, so stepping in small slices no longer drifts. `Execute()` uses the same target. On the
  native decoder all four run through `NativeLutDecoder.RunUntil`.
- SPI slave by bytes: `SpiPeripheral.SimulateMasterTransfer(masterByte, out slaveByte)` is one
  byte clocked by an external master. It returns what the firmware loaded in SPDR (with
  nothing loaded, the byte received before), stores the master's byte and sets SPIF. The host
  models the SS pin: it calls only while the slave is selected. `SimulateIncomingMasterByte`
  is the same call without the reply.
- TWI slave transmitter: after `ReadSlaveTransmitByte()` the host answers with
  `TwiPeripheral.SimulateIncomingAck(ack)`, which raises 0xB8, 0xC0 or 0xC8.
  `IsClockStretched` is true from a status until the firmware writes a one to TWINT; the host
  waits for it before its next bus event, as a master waits for SCL. `SimulateIncomingData`
  returns the slave's acknowledge bit, and `ReadSlaveTransmitByte` reads 0xFF from a device
  that is not transmitting.
- Sleep: `Cpu.IsSleeping`, `Cpu.SleepMode` and `Cpu.SleepConfig` (where the chip keeps SE and
  the mode bits: `SleepConfig.Smcr`, `McucrTiny`, `McucrTinyX4`), and
  `Cpu.OscillatorStartUpCycles` for the wake-up time from power-down. Every run passes a sleep
  in one step and stops on its target; a loop of the host's own sets `Cpu.SleepLimit` for that.
  `InterruptConfig.WakesFromIdleAndAdcOnly` and `WakesFromIdleOnly` limit what a request wakes
  the chip from, and `ExternalInterrupt.EdgeNeedsIoClock` says how an INTn detects its edges.
- Two chips wired pin to pin: `Cpu.EventCycle` is the cycle an edge happened on, whatever the
  instruction boundary it is reported at, and `GpioPort.SetPinValue(pin, value, atCycle)` gives
  it to the other chip on that cycle. A host that steps both in slices can carry a serial line
  at 115200 baud across slices of 1000 cycles. A pin listener now counts as watching the port.
- Flash images: `LoadHex`, `TryLoadHex` and `WithHex` take `erase: false` to put an image beside
  what flash holds (a bootloader and a sketch); `AvrRunner.ErasedFlash` is a blank chip.
- Clock gates: `Cpu.CreateClockGate(kind)` gives a peripheral a clock that the sleep modes stop
  according to its kind (I/O, ADC, asynchronous). While it is stopped `ClockGate.Cycles` stand
  still and events scheduled with `ScheduleClockEvent(callback, cycles, clock)` wait.
- `PowerReductionPeripheral` models PRR: each bit stops the clock gate of one peripheral.
- `Cpu.InterruptFlagRaised` reports every interrupt flag that goes from clear to set.
- `AvrBuilder.AddClock` adds the clock prescaler and makes `AvrRunner.Speed` follow it.
- `AnalogComparatorPeripheral`: ACSR with the band gap, the ADC multiplexer on the negative
  input, the output two cycles after a change, its interrupt on toggle, falling or rising edge,
  and ACIC, which makes it the input capture source of Timer1. The host sets `Ain0Volts` and
  `Ain1Volts`. Configurations for the ATmega328P, ATmega2560 and the three ATtiny families.
- `SelfProgrammingPeripheral`: SPMCSR and SPM (page buffer, erase, write, RWW section, boot lock
  bits, with the programming time of the datasheet), the fuses, lock bits, signature and
  calibration byte behind LPM, BOOTSZ, BOOTRST and IVSEL. Fuses are those of an Arduino, with
  BOOTRST unprogrammed until the host programs it. Configurations for the five chip families;
  CKDIV8 and WDTON act (`WatchdogPeripheral.AlwaysOn`).
- Pin-level serial: `UsartConfig` names RXD and TXD and `SpiConfig` names SS, SCK, MOSI and
  MISO; the built-in configurations of the ATmega328P and ATmega2560 carry them.
  `SpiPeripheral.OnSlaveSelect` is raised. `SerialProbe.Usart` gives the USART behind a probe.
- `UsiConfig` with configurations for the ATtiny25/45/85 and ATtiny24/44/84, and an
  `AvrBuilder.AddUsi` overload that takes one.
- `TimerPeripheral.ClockFrequency`, `CrystalFrequency` and `TimerConfig.Assr` for Timer/Counter2
  on a crystal; `OnTimerEvent` reports every overflow, compare match and capture.
- Every peripheral has a `ClockGate`. The board presets wire the power reduction register, the
  analog comparator, self-programming and, on the ATtinies, the USI; they expose `Comparator`,
  `SelfProgramming`, `Usi`, `Adc`, `Watchdog`, `Eeprom` and the timers where they were missing,
  and `AvrTestSimulation.AddClock` and `Clock`.
- `GpioPort.AddPinInputListener(pin, listener)` reports every change of the level a pin reads
  as an input, from any cause, to any number of listeners. `GpioPortConfig` takes the PUD bit
  and the DIDR register of the port.
- `TimerConfig.Gtccr` and `AsyncPrescaler` place a timer on a shared prescaler; `GtccrShared`
  is for the ATtiny85, where Timer/Counter1 owns the rest of the register.
- OSCCAL on the ATtinies: `ClockPeripheral.Attiny85ClockConfig`, `AttinyX4ClockConfig` and
  `Attiny13ClockConfig` carry the typical curve of the RC oscillator from each datasheet's figure,
  and a write to OSCCAL moves `Frequency` along it, relative to `OscillatorCalibration`, while
  `InternalOscillator` is set (the low fuse decides). `FrequencyChanged` is raised.
- `UsartPeripheral.FrequencyHz` and `SpiPeripheral.FrequencyHz` are settable;
  `AdcConfig.TemperatureVoltage` is the temperature sensor's default per chip.
- `AttinyTimer1Peripheral` takes the CPU clock in Hz (`ClockFrequency`), drives the inverted
  outputs on PB0 and PB3 with their dead time, and owns PLLCSR.
- USART: `OnFrameTransmit` carries the data bits of a frame with TXB8; `OnSpiTransfer` supplies
  the byte received in master SPI mode; `MasterSpiMode`, `SpiDataOrder` and `SpiMode`.
- TWI: `CompleteArbitrationLost()` raises 0x38, `CompleteArbitrationLost(address, isWrite)`
  raises 0x68, 0x78 or 0xB0 when the winning master addresses this device, and
  `SimulateBusError()` raises 0x00, from which the firmware recovers with TWSTO.
- ADC: `Attiny85AdcConfig`, `AttinyX4AdcConfig` and `Attiny13AdcConfig` with their channel,
  reference and trigger tables. `ReadChannelVolts` lets the host supply a voltage at the moment
  it is sampled.
- Clock: `ClockPeripheral.FrequencyChanged`, a settable `BaseFrequency`, the `Ckdiv8` fuse and
  `AttinyClockConfig`.
- Watchdog: `Tiny85WatchdogConfig`, `Tiny13WatchdogConfig`, `TinyX4WatchdogConfig`, and
  `BootloaderClearsReset` for a board whose bootloader clears MCUSR and turns the watchdog off
  before the sketch starts, as Optiboot does.
- EEPROM: `EepromPeripheral.Backend` is public; `EepromMemoryBackend` takes a `byte[]` and has
  `ToArray()` and `Load()`; `IntelHex.ParseEeprom` reads an `.eep` file. With
  `EepromPeripheral.Clock` set the write time follows CLKPR.

### Performance

The core runs about twice as fast. Native decoder, millions of emulated instructions per
second, on an Apple M5 Pro with .NET 10 (arm64 is the only architecture measured):

| Firmware | Before | After | |
|---|---|---|---|
| `blink` | 224 | 460 | 2.1x |
| `led_chaser` | 294 | 538 | 1.8x |
| `serial_hello` | 246 | 529 | 2.2x |
| NOP sled (dispatch only) | 419 | 805 | 1.9x |

On `blink` the `lut` decoder goes from 191 to 391 MIPS and `switch` from 152 to 387. One
emulated instruction of `blink` costs 60 host instructions, down from 123. These figures were
measured before the fidelity fixes above, which add 1.5 host instructions per emulated
instruction on `blink`, 1.0 on `led_chaser` and none on `serial_hello` or the NOP sled: most
of it is the `Tick` that ends the interrupt hold after SEI, RETI or a write that sets I.
`AvrTestSimulation.RunCycles` goes from about 215 to about 595 million cycles per second on
the same firmware, which the Python package runs on too.

- **Pinned memory and pointers.** `Mmio.Data` and `ProgramMemory` live on the Pinned Object
  Heap, and the handlers reach the register file and the fixed I/O addresses through raw
  pointers, with no bounds check. Anything the guest addresses (SP, X/Y/Z, absolute
  addresses) still goes through the managed array, so a wild stack pointer throws instead of
  corrupting memory.
- **MMIO fast path.** `ReadData`/`WriteData` skip the hook tables above the highest hooked
  address, and the tables grow on registration. Constructing a `Cpu` allocates about 90 KB
  instead of 3.2 MB.
- **Handlers by value** (above): the CPU and the opcode stay in registers across the call.
- **Lazy timers.** A running timer scheduled one clock event per count. With the three timers
  of the Arduino core at /64 that was one event every 21 CPU cycles. The event is now
  scheduled for the next count on which a flag, a compare output or the counting direction
  changes, and the counts in between are added to TCNT in one step. Over 32 million cycles of
  `blink`, events per timer drop from about 500,000 to about 2,000.
- **No allocation per event.** SPI, TWI, EEPROM, the watchdog and low-level external
  interrupts reuse their delegates instead of creating a closure for each event.
- **A run loop for the native decoder.** `NativeLutDecoder.RunUntil(cpu, targetCycles)` does
  what `Decode` and `Tick` in a loop do, with the table, the flash and its length held in
  registers, and it calls `Tick` only when a clock event is due or an interrupt is pending.
  `AvrRunner.Execute` and the TestKit use it.
- **Flags from shifts and masks.** The 23 ALU handlers build SREG with shifts and masks
  instead of one conditional per flag. A test runs them against the previous code over every
  operand and every flag state, 75.8 million cases.
- **The native decoder on Mono.** On Mono the address of a method that has not run yet is a
  trampoline that looks the method up again on every call, and an entry in the decoder's
  table is never patched the way a call site or a delegate is. Under AOT that made one
  emulated instruction cost about 1,900 host instructions: on an iPad Air (M3), built the way
  an iOS Release build is (Mono full AOT with LLVM), the default decoder ran `blink` at
  10 MIPS, 0.8 times real time for a 16 MHz part. On Mono the table now holds the compiled
  code of each handler, which gives 71 host instructions and 254 MIPS on the same iPad, 21
  times real time. CoreCLR and NativeAOT never had the problem and run the same code as
  before; NativeAOT on that iPad gives 313 MIPS. The Mono interpreter is unchanged (about 800
  host instructions per emulated instruction). Android was not measured.

What an embedder can observe:

- Timers match the old per-count schedule when no more than 64 CPU cycles pass between two
  `Tick()` calls. One instruction plus an interrupt entry is under 16, and `RunUntil` only
  skips a `Tick()` that would do nothing.
- A write to TCCRnA, TCCRnB, ICRn or an immediate OCRnx issued right after an interrupt
  entry, before the next `Tick()`, counts the elapsed clocks under the old configuration.
- Callbacks of different timers that are due in the same `Tick()` can run in a different
  order.
- A negative `sramBytes` throws `ArgumentOutOfRangeException` instead of building a truncated
  data space.

---

## [v1.1.0-beta10] - 2026-09-26

### Bug Fixes

The first two are timing divergences found by putting the emulator and an Arduino Uno on
the same oscilloscope, 2026-09-14. Both change what a cycle-accurate or waveform test reads, so a
suite that pinned the old numbers will need updating.

- **Fast PWM pulse width** (#17). The compare output was held for `OCRnx` counts; the chip
  holds it for `OCRnx + 1`, because the waveform generator updates `OCnx` on the timer clock
  after the match. `OCR0A = 128` at 16 MHz now reads 129 of 256 counts, as the scope does.
  Both extremes the datasheet names come out right too: `OCRnx` at BOTTOM is a one-count
  spike per period rather than a constant high, and `OCRnx` at MAX is constantly high. The
  compare interrupt flag still fires on the match itself, and phase correct PWM, which was
  already correct, is unchanged.
- **CBI cycle cost** (#18). `CBI` was charged one cycle, the reduced-core timing. On the
  classic AVR core it takes two, like `SBI`. Tight bit-banging loops ran fast by the
  difference; an `SBI`/`CBI`/`RJMP` toggle loop now takes the 6 cycles the board takes.
- **A write to UCSRA no longer clears the read-only status bits.** RXC, TXC, UDRE, FE, DOR
  and UPE are read-only to firmware (datasheet 19.10.2) and a write to UCSRA now leaves them
  as they were. TXC still clears when a one is written to it, which is the only way the chip
  clears it. The old behaviour cleared all six, which is the cause of wokwi/avr8js#158: a
  second `Serial.begin()` writes UCSRA to select double speed, UDRE goes to zero, and the
  UCSRB write that follows does not put it back because TXEN is already set, so every later
  `while (!(UCSRA & UDRE))` spins forever. The same write also stranded a received byte by
  clearing RXC while the byte stayed in the receive buffer.
- **XCH, LAC, LAS and LAT are refused on the classic core** (#19). They are XMEGA-only
  instructions and their opcodes are undefined on the ATmega and ATtiny parts, yet the
  emulator executed them for one cycle. They now raise `AvrUnsupportedInstructionException`
  naming the PC, opcode and mnemonic, unless the new `Cpu.Core` is `AvrCore.Xmega`, where
  they cost the manual's two cycles. `Cpu.Core` defaults to `AvrCore.Classic`. All three
  decoders agree.

### New: instruction-level execution counters

`CountingDecoder`, a struct twin of `NativeLutDecoder`, records a full run's counters
with no per-instruction callback: executions and cycle totals per PC (`ExecutionCounts.PcCount`,
`PcCycles`), and taken/not-taken counts for the conditional instructions (the BRBS/BRBC
family, SBRC/SBRS, SBIC/SBIS, CPSE; RJMP/JMP/CALL/RET count as executed only). "Taken" is
decided by comparing the post-instruction PC with the fall-through address, so a branch to
its own fall-through reads as not-taken. Measured on 16M-cycle runs of the bundled
firmwares it costs ~1.3x the plain native decoder, within ~10% of a `ProfilingDecoder`
whose callback only increments `counts[pc]`, while carrying cycle and branch data the
callback does not, and it is reachable from the native library, where a per-instruction
round trip is not viable.

- **TestKit**: `EnableCounting()`/`DisableCounting()` make every `Run*` collect;
  `RunCyclesCounted`/`RunUntilCounted` return the `ExecutionCounts` directly. `Counts`
  stays readable after disabling, and `ExecutionCounts.ToJson()` dumps the non-zero
  counters as JSON.
- **C ABI**: `a8s_counting_enable`/`a8s_counting_disable`, `a8s_counts_len`, and
  `a8s_counts_read` (two-pass, raw little-endian u32/u64 arrays).
- **Python**: `sim.enable_counting()` / `sim.disable_counting()` /
  `sim.counts() -> (pc_count, pc_cycles, branch_taken, branch_not_taken)` as
  `array.array`s indexed by word PC.

### New: external stimulus and bus probes

- **TestKit**: `RunMicroseconds`, the microsecond sibling of `RunMilliseconds`, for driving a
  pin pulse or a sensor's response delay between writes.
- **C ABI**: `a8s_gpio_set_pin` drives a pin the firmware reads as an input (no effect on an
  output, as on the chip), `a8s_run_us` steps in microseconds, and `a8s_serial_inject_bytes`
  injects several USART RX bytes in one call. The I2C slave stub answers a set of addresses
  and journals its transactions, and the SPI and TWI response queues can be shared on demand.
- **Python**: `Port.set`/`set_high`/`set_low`, `Simulation.run_us` and
  `Serial.inject_bytes`; timed-response helpers `wait_for_rise`/`wait_for_fall`,
  `respond_to_rise` and `hc_sr04_echo`; `twi.events` and `twi.reads` probes; and
  `sim.share_bus_responses()`.

---

## [v1.1.0-beta3] — 2026-06-10

### Performance

- **PC advance: drop the per-instruction modulo.** Each decoder advanced the
  program counter with `Pc = (Pc + 1) % ProgramMemory.Length`, paying a division
  on *every* instruction. It is now a branch that only divides on the rare wrap
  path (end of flash, or a jump/branch that left `Pc` out of range via uint
  under/overflow), which is exactly equivalent for any program length — power of
  two or not. Measured **+19%** end-to-end throughput in a host harness
  (~163 → ~193 MIPS on the native decoder).

### New: stack diagnostics

- **Stack underflow** on `RET`/`RETI` now throws `AvrStackUnderflowException`
  instead of surfacing as an opaque `IndexOutOfRangeException`.
- **Stack overflow** on `PUSH`/`CALL`/`RCALL`/`ICALL` and interrupt dispatch now
  throws `AvrStackOverflowException` when the write would drop below
  `Cpu.StackLowLimit` (a chip's RAMSTART). The limit defaults to `0`, which
  disables the check, so raw cores and unit tests that park SP low are
  unaffected; boards set it to the chip's SRAM start to catch the condition.

---

## [v1.1.0-beta1] — 2026-04-11

### Packages

| Package | NuGet |
|---|---|
| `Avr8Sharp` | Core AVR simulator |
| `Avr8Sharp.TestKit` | FluentAssertions-based test harness *(new)* |

---

### Breaking Changes

#### Namespace restructure (from v1.0.2)

All types have been reorganised under `AVR8Sharp.Core.*`. The CPU sub-namespace has been eliminated — `Cpu` and all related types live directly in `AVR8Sharp.Core`:

| Before (v1.0.2) | After (v1.1.0-beta1) |
|---|---|
| `using AVR8Sharp;` | `using AVR8Sharp.Core;` |
| `using AVR8Sharp.Cpu;` | `using AVR8Sharp.Core;` |
| `using AVR8Sharp.Peripherals;` | `using AVR8Sharp.Core.Peripherals;` |
| `using AVR8Sharp.Utils;` | `using AVR8Sharp.Core.Utils;` |
| `new AVR8Sharp.Cpu.Cpu(...)` | `new AVR8Sharp.Core.Cpu(...)` |

Affected types now in `AVR8Sharp.Core`: `Cpu`, `AvrInterruptConfig`, `ClockEventEntry`, `AvrInterrupt`, `Opcodes`.

#### Target framework

Multi-targeting (`netstandard1.2`, `netstandard2.0`, `net6.0`, `net8.0`) is dropped. The library now targets **net10.0** exclusively.

#### CPU API

`Cpu.Data` and `Cpu.DataView` are replaced by `Cpu.Mmio`. Direct SRAM reads and writes go through `Cpu.Mmio.Data[]`; I/O register hooks are registered via `Cpu.Mmio.RegisterWrite()`.

---

### New: Avr8Sharp.TestKit

`Avr8Sharp.TestKit` is a new companion package for integration-testing compiled AVR firmware. It wraps `Avr8Sharp` and provides a fluent, FluentAssertions-compatible API.

```csharp
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

var sim = new ArduinoUnoSimulation()
    .WithHex(File.ReadAllText("blink.hex"))
    .AddUsart(AvrUsart.Usart0Config, out var serial);

sim.RunMilliseconds(500);

serial.Should().Contain("Hello, world!");
sim.Cpu.Should().HaveRegister(16, 0x01);
```

#### Board presets

| Board | MCU | Clock | Peripherals |
|---|---|---|---|
| `ArduinoUnoSimulation` | ATmega328P | 16 MHz | Timers 0–2, USART0, SPI, TWI, ADC, GPIO B/C/D |
| `ArduinoMegaSimulation` | ATmega2560 | 16 MHz | Timers 0–5, USART0–3, SPI, TWI, ADC, GPIO A–L |
| `ATtiny85Simulation` | ATtiny85 | 8 MHz | Timers 0/1, USI, GPIO B |

#### Assertions

| Subject | Examples |
|---|---|
| `Cpu` | `.HaveRegister(n, v)`, `.HavePC(addr)`, `.HaveSP(addr)`, `.HaveCycles(n)`, `.HaveZeroFlag()`, `.HaveInterruptsEnabled()` |
| `AvrIoPort` | `.HavePinHigh(n)`, `.HavePinLow(n)`, `.HavePinState(n, state)`, `.HaveOutputValue(v)` |
| `AvrMemoryView` | `.HaveByteAt(addr, v)`, `.HaveWordAt(addr, v)`, `.HaveBytesAt(addr, bytes)` |
| `SerialProbe` | `.Contain(str)`, `.StartWith(str)`, `.Be(str)`, `.HaveLineCount(n)`, `.ContainByte(b)` |

#### Execution control

`AvrTestSimulation` exposes: `RunCycles`, `RunMilliseconds`, `RunInstructions`, `RunToBreak`, `RunToAddress`, `RunUntil`, `RunUntilSerial`.

---

### New Features

#### ATmega2560 Timer5 and USART3
`ArduinoMegaSimulation` now includes Timer5 (registers at `0x120`–`0x12C`) and USART3 (registers at `0x130`–`0x136`). Register-address fields in `AvrTimerConfig` and `AvrUsartConfig` were promoted from `byte` to `ushort`, and the internal interrupt-vector table was raised from 128 to 256 entries.

#### Pluggable instruction decoders

Three decoders are available, selectable via `AvrBuilder`:

| Decoder | Builder method | Notes |
|---|---|---|
| `NativeLutDecoder` | `.UseNativeDecoder()` | Unsafe function-pointer LUT — **default** |
| `LutDecoder` | `.UseLutDecoder()` | Delegate-based LUT |
| `SwitchDecoder` | `.UseSwitchDecoder()` | Switch/case |

#### SLEEP instruction
Executing `SLEEP` now invokes `AvrInterrupt.OnSleep` (if set) with the SM2:SM1:SM0 mode bits from SMCR. Previously it was a silent NOP.

#### SPI slave mode
`AvrSpi.SimulateIncomingMasterByte(byte)` lets external code drive a byte as an SPI master when the device is in slave mode (MSTR=0). The `OnSlaveTransfer` callback fires on each received byte.

#### TWI (I²C) slave mode

New methods on `AvrTwi`:

- `SimulateIncomingAddress(byte address, bool isWrite)` — matches TWAR (respecting the TWAMR address mask and general-call flag); sets TWSR to `0x60` (SLA+W), `0xA8` (SLA+R), or `0x70` (general call), and raises TWINT.
- `SimulateIncomingData(byte data)` — delivers a data byte in slave-receive mode; sets TWSR to `0x80`/`0x88` per TWEA.
- `ReadSlaveTransmitByte()` — reads the byte firmware placed in TWDR for slave-transmit.

#### ADC temperature sensor configurability
`AvrAdc.TemperatureVoltage` (default `0.378125 V` ≈ 25 °C) replaces the previously hardcoded value returned by the internal temperature sensor channel (mux 8 on ATmega328P).

#### USI start/stop condition callbacks
`AvrUsi` exposes `OnStartCondition` and `OnStopCondition` callbacks that fire when the two-wire mode port listener detects an I²C start or stop event on the correct SCL/SDA edge transitions.

---

### Bug Fixes

#### Nine datasheet accuracy corrections

Verified against ATmega328P, ATmega2560, and ATtiny85 datasheets:

- **Interrupt latency** — vector-fetch cycle was missing; ISR entry now takes the spec-required 4 cycles.
- **SREG on Reset** — the Global Interrupt Enable bit could survive a mid-execution reset; `SREG` is now cleared in `Reset()`.
- **BREAK instruction** — previously a silent NOP; now invokes `AvrInterrupt.OnBreakpoint`.
- **USART 9-bit RX** — data mask was `0xFF` instead of `0x1FF`, silently discarding the 9th bit.
- **PCMSK write scope** — a PCMSK write was re-evaluating all port groups instead of only the owning one.
- **Timer OC-C** — OCFC flag-clear and OCIE-C enable were not wired in the TIFR/TIMSK write hooks.
- **Timer input capture** — ICF/ICIE fields added to `AvrTimerConfig`; new public `TriggerCapture()` method latches TCNT into ICR and raises the capture interrupt.
- **ADC free-running mode** — `CompleteAdcRead()` now automatically restarts conversion when `ADATE=1` and `ADTS=000`.
- **MmioController hook chaining** — `RegisterWrite()` now chains hooks instead of overwriting, allowing multiple peripherals to share the same I/O register address.

#### EEPROM: realistic timing and register latching
The EEPROM peripheral now models the multi-cycle write timing specified in the datasheet. Register values are latched at the start of a write operation and held until it completes, preventing mid-write corruption from concurrent register access.

#### EEPROM: EEPM=11 (reserved mode)
Writing with `EEPM0=1` and `EEPM1=1` simultaneously is undefined per the datasheet. It is now treated as a no-op.

#### USI: clockSrc/mode bit extraction
`DelegateWriteHookUsicr` had an operator-precedence bug (`value & (MASK >> N)` instead of `(value & MASK) >> N`) that caused the wrong bits to be read for USICS and USIWM, making software-clocked shifts non-functional.

#### USI: pin masking
The output-pin bit mask in `UpdateOutput` was computed incorrectly, causing writes to the wrong DATA port bit on some pin configurations.

#### USART: 9-bit mode data mask
The RX data mask for 9-bit frames was using the wrong bit width after the initial datasheet fix, potentially still producing incorrect values when the 9th bit was set.

#### ATtiny85 Timer1 (TC1)
`ATtiny85Simulation` now includes Timer1: 8-bit, single `TCCR1` register at `0x30`, prescalers /1–/64, sharing TIFR/TIMSK with Timer0 via hook chaining.

#### MmioController: respects write bit-mask
`MmioController.Write()` now honours the register's bit mask before committing the value, preventing reserved bits from being set by peripheral write hooks.

#### Hex loader: variable flash sizes and bounds checks
`AvrRunner.LoadHex()` now correctly handles programs targeting devices with flash sizes other than the default, and skips record data that falls outside the allocated flash buffer.

#### Watchdog: no duplicate timeout events
Reloading the watchdog timer while a timeout event was already queued could schedule a second event. The redundant event is now cancelled before rescheduling.

#### SPI: ignore incoming bytes when disabled or in master mode
`AvrSpi` no longer processes `SimulateIncomingMasterByte` calls when the peripheral is disabled or configured as a master, matching hardware behaviour.

#### TWI: interrupt gating for slave mode simulation
`SimulateIncomingAddress` and `SimulateIncomingData` no longer raise TWINT when the TWI interrupt enable bit (TWIE) is clear, preventing unexpected handler invocations in polling-mode firmware.

#### TWI: NACK when TWEA is cleared in slave-receive mode
Clearing TWEA mid-transfer now correctly causes the slave to NACK the next incoming byte (TWSR → `0x88`), consistent with the datasheet slave-receive state machine.

---

### Performance

- **`MmioController`** replaces dictionary-based hook lookups with a flat array indexed by address, eliminating per-access allocation and hash overhead.
- **Direct register access** — all peripherals now read/write `Cpu.Mmio.Data[]` directly instead of routing through the hook dispatch path for non-hooked registers.
- **`[AggressiveInlining]`** applied to `Cpu.Tick()`, hot-path peripheral methods, and `NativeLutDecoder`.
- **Clock event queue** — `AvrClockEventEntry` linked list replaced with a compact array-based queue.
- **`NativeLutDecoder`** uses unsafe function pointers (`delegate*<ref Cpu, ref ushort, void>`) for maximum dispatch throughput.
- **ADC peripheral** caches reference voltage and sample cycles to avoid recomputing them on every conversion.

---

### Tests

- Added unit tests for `MmioController` write masking and hook-chaining behaviour.
- Added TWI slave NACK test (TWEA cleared during receive).
- Added TWI slave interrupt-gating tests for `SimulateIncomingAddress`/`Data`.
- Restructured test base classes to reduce per-fixture boilerplate.

---

**Full diff:** [`v1.0.2...v1.1.0-beta1`](https://github.com/begeistert/avr8sharp/compare/v1.0.2...v1.1.0-beta1)
