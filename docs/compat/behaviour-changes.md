# Behaviour changes in 2.0

Version 2.0 corrects many peripherals against their datasheets and adds the ones that were
missing. Firmware behaves more as it does on the chip, so a host or a test written for 1.x
can see different results. This page lists what such a test will notice. The renamed types
and the other API changes are in `CHANGELOG.md`.

## Timing that a test may have pinned

- **Interrupt entry** takes 4 cycles, 5 on parts with a 22-bit PC (the Mega), instead of 3.
  Every ISR timing moves by one cycle, two on the Mega.
- **A store writes in its second cycle.** What `ST`, `STD` and `STS` write to a register takes
  effect one cycle later against the instruction stream than it did: the pin edge of a PORTx
  write, the start bit of a UDRn write, the START of a TWCR write, the new division of a CLKPR
  write. That is every write to the megas' registers above 0x5F (the USART, the TWI, the
  16-bit timers, Timer2, the ADC), which only these instructions reach. `OUT` is where it was;
  `SBI` and `CBI` already wrote in their second cycle for PINx, and now do for every register.
- **What a register write starts counts from the end of the write's cycle**, one cycle later
  than before for a write by an instruction. An SPI master's edges and SPIF after an SPDR
  write (at fosc/2 SPIF reads set 17 cycles after the `OUT`, and a second write 16 cycles
  after the first is a write collision, as on the chip); txclk after a UBRRnL write and the
  frame after a UDRn write (a write in the cycle of a tick goes with the next tick); the
  watchdog's time-out after a WDTCSR write or a `WDR`; the EEPROM's programming time; the
  ADC's prescaler after ADEN and a conversion started by entering sleep; the comparator's
  output after its inputs are switched; the first prescaled count after PSRSYNC, PSR10, PSR1
  or the release of TSM; PLOCK after PLLE; a clock stopped or started by PRR; OSCCAL.
- **`Cpu.EventCycle` in a listener called from an instruction's write is the cycle after the
  write.** It was the cycle of the write, one less than the date of the same edge made by a
  clock event. A host that forwards edges between chips needs no change; one that compared
  the date with `Cpu.Cycles` inside the listener finds it one ahead.
- **A pin moved by another register than PORTx, DDRx or PINx reads back in PINx one cycle
  later**, from the second cycle after the write, like a PORTx write: TXD taken by TXEN, MISO
  by the SPI, SDA and SCL by TWEN, OCnx by a COM bit, DO by the USI, the bus pins by SRE.
- **A register written by the host just before an instruction that itself writes a register**
  reads back from the next cycle. It was taken for that instruction's write and read back one
  cycle later.
- **A clock event due on the second cycle of a load or store comes before its access.** `LDS`
  on a flag reads it set on the cycle it is set, as `IN` does, where it read it one loop
  iteration later at one alignment in every period. A host's own clock event may therefore run
  inside such an instruction, before its access; `Cpu.Pc` is then still on that instruction.
  An event that calls `Cpu.Reset()` or moves `Cpu.Pc` there ends the instruction without its
  access.
- **One instruction after SEI and RETI** always runs before a pending interrupt is served.
- **A compare match acts one timer clock later**: OCFnx is set, and OCnx moves in the non-PWM
  modes, on the clock that takes the counter past OCRnx, and in CTC mode on the clock that
  clears it. At clk/64 a compare interrupt comes 64 cycles later than before, and a CTC handler
  that reads TCNTn finds BOTTOM, not TOP. In the phase correct modes TOVn, ICFn and the update
  of the buffered OCRnx moved the same way. Periods and duty cycles are unchanged.
- **An edge on a timer's Tn or ICPn pin acts three clocks later** (seven with the noise
  canceller), as the synchroniser and edge detector of the chip delay it; ICRn holds the counter
  of that later cycle.
- **A write to TCNTn blocks the compare match of the next timer clock** in every mode. Written
  equal to an OCRnA or ICRn that is TOP, the counter misses TOP and runs on to MAX.
- **Timers share one free-running prescaler** that starts at CPU reset. A timer enabled with a
  prescaler of N counts first on the next tick of that prescaler, 1 to N cycles after the
  write, not N cycles after it. Cycle stamps of timer events move by less than one prescaler
  period, and two timers enabled a few instructions apart now count in step.
- **ATtiny85 Timer1 goes through its synchronisation registers**: a written TCNT1, OCR1x or
  TCCR1 acts from the third cycle after the `OUT`, TCNT1 and the flags read one cycle late, and
  the interrupt request comes two cycles after the counter clock.
- **Phase correct PWM on the 8-bit timers** is symmetric around BOTTOM after OCRnx leaves MAX:
  the first pulse is no longer a long one.
- **ATtiny85 Timer1** uses the same rule: a write to TCCR1 no longer restarts its prescaler,
  only PSR1 and a CPU reset do. Its events move by the phase of the write.
- **USART transmit buffer.** Back-to-back bytes leave exactly one frame time apart; Arduino
  serial output arrives about 75 cycles per byte earlier.
- **The USART transmitter runs on txclk.** A byte written to an idle transmitter starts on the
  next tick of the baud rate divider, up to one bit time after the write, and UDRE reads clear
  until then. `OnByteTransmit`, `OnFrameTransmit` and `SerialProbe` report it at that tick; the
  bytes are the same.
- **A byte given by the host arrives at its first stop bit**, as on the pins: 15,912 cycles
  after `InjectByte` or `WriteByte` for 8N1 at UBRR = 103, where it took the whole frame
  (16,640, and 18,304 with two stop bits). A synchronous slave takes it at once.
- **The first tick of txclk comes one period after a write of UBRRnL**, so a byte written on
  the cycle of the baud rate write starts one bit time later. A write of UBRRnH alone takes
  effect when the count in progress runs out.
- **In master SPI mode TXD returns high after the last frame.**
- **TSM halts a timer clocked from Tn too**, and Tn and ICPn are sampled once a cycle: a host
  that pulsed the pin within one cycle to count an edge has to hold the level for a cycle.
- **The ATmega2560 loses Timer/Counter2's interrupts** when it goes back to power-save within
  one TOSC1 cycle (488 cycles at 16 MHz) of waking, as its datasheet warns: wait for a busy
  flag of ASSR first.
- **ADC.** The input is read at the sample-and-hold moment, not when the conversion starts. An
  auto-triggered conversion takes 13.5 ADC clocks, not 13. The first conversion after the ADC
  is enabled takes 25.
- **An ADC conversion starts on the ADC clock**, whose prescaler starts with ADEN, not at the
  write to ADSC: it begins up to one ADC clock after the write. Free-running conversions sample
  1.5 ADC clocks after the one before (2.5 before), and an auto-triggered one ends three CPU
  cycles later than it did.
- **Synchronous USART.** As a master XCK runs all the time, a frame starts on its next leading
  edge and TXC comes on the edge after the stop bit; as a slave the USART acts on an XCK edge
  two CPU clocks after it reaches the pin.
- **Watchdog.** The timeout is exact; it was short by up to 10%. A write of WDTCSR no longer
  restarts the count: only WDR does, so a routine that sets WDIE again in its interrupt gets
  its next time-out one period after the last, not one period after the write. A shorter
  prescaler whose time has already passed times out at once.
- **The timed sequences take the second write up to the fourth cycle** after the first (WDCE,
  EEMPE, IVCE, BODSE and JTD stopped at the third, CLKPCE and SPMEN already took the fourth),
  and the enable bit reads one through that cycle.
- **A TCNTn write in a phase correct mode keeps the direction of the count**, except at BOTTOM
  (it counts up from there) and at a fixed TOP (down). It used to turn the counter up.
- **With TOP at zero a phase and frequency correct timer runs**: it stays at BOTTOM setting
  TOVn on every timer clock and takes the OCRnA written next, where it used to stall.
- **ATtiny85 Timer1.** TCNT1 written equal to OCR1C is no compare match: the counter runs on to
  $FF instead of clearing on the next clock.
- **EEPROM.** The write time scales with the CPU clock and, on the presets, follows CLKPR.
- **Timed runs follow CLKPR.** `RunMilliseconds`, `RunMicroseconds` and the waits built on
  them run for simulated time at the effective clock. Firmware that halves its clock now runs
  half as many cycles in the same time. `WithFrequency` on a preset after construction now
  reaches the clock, the EEPROM, Timer2 and the self-programming unit.

## Sleep and power

- **SLEEP stops the CPU** until an interrupt wakes it, and `OnSleep` is raised only when SE is
  set. Firmware that sleeps between events no longer runs its main loop flat out, and a test
  that ran SLEEP with SE clear no longer sees the callback. Every run passes a sleep in one
  step; see [Sleep, clocks and power](../peripherals/power.md).
- **Waking takes the start-up time of the mode**: 16,384 cycles from power-down on the Uno and
  Mega presets, 6 on the ATtinies, then four cycles more, then the interrupt.
- **Not everything wakes the chip from the deeper modes.** The analog comparator wakes it from
  idle only, EEPROM ready and SPM ready from idle and ADC noise reduction, and an edge on INT0
  of an ATtiny or on INT7:4 of the Mega from idle only (the low level wakes it from any mode).
- **The deeper sleep modes stop the peripheral clocks.** In power-down the timers stand still
  and the Timer0 overflow no longer wakes the chip.
- **A reset takes the time-out of the clock fuses**: 65 ms and 16K clocks on the Uno and Mega
  presets, 64 ms on the ATtinies. `AvrTestSimulation.Reset()` returns after it; a watchdog
  reset during a run restarts the firmware that much later; a loop of your own sees
  `Cpu.InReset` and no instruction until the hold is over. A bare `Cpu` has no delay.
- **A peripheral stopped by PRR takes no register write** and a read of its registers changes
  nothing: set it up after `power_xxx_enable()`, not before.
- **Timer/Counter2 on its crystal** does not compare while a write of TCNT2 or OCR2x is in
  transfer, and sleeping again within one crystal period of its interrupt wakes the chip again:
  write a register and wait for its busy flag before the next SLEEP, as the datasheet says.
- **PRR stops peripherals.** `power_timer0_disable()` and the other PRR bits freeze the
  peripheral they name.

## Pins

- **An enabled USART takes its pins from the port.** With TXEN set, TXD is an output driven
  high at idle whatever DDR and PORT say; with RXEN set, RXD is an input. `GetPinState` and
  PINx report that, and port listeners see the TXD level change.
- **An enabled SPI takes its pins** as the datasheet's override table says: MISO is an input
  in master mode; MOSI, SCK and SS are inputs in slave mode. A low drive on SS while it is an
  input of a master is a mode fault, which clears MSTR. In slave mode SS high resets the shift
  logic.
- **PINx is read through the input synchroniser.** A value written to PORTx or DDRx reaches
  PINx one clock after the next instruction starts: `out` followed at once by `in` reads the
  old level, as the datasheet's figure shows, and a pin change flag rises three clocks after
  the pin. A test that wrote a port and read PINx or PCIFR in the same step waits a cycle or
  reads `Data[PINx]`, which is the pin itself.
- **An enabled TWI takes SDA and SCL** as open-drain pins. A master with no byte-level handler
  runs the bus on them, where it used to get a NACK at once: the lines have to be pulled up,
  which `Wire.begin()` does. A host that installs an `EventHandler` or calls a `SimulateIncoming`
  method has the bus as before (`BusOnPins` is then false), and the presets attach a handler,
  so they are not affected.
- **The USART in master SPI mode** shifts its byte in from RXD when no `OnSpiTransfer` handler is
  set; it read 0xFF.
- **The USI drives DO, SDA and SCL** through the port, and PORTB and DDRB keep their values.
  In two-wire mode SDA and SCL have no pull-up: a host that plays the bus drives a released
  line high instead of releasing the pin.
  Before, the outgoing bit was written into DDRB.
- **The fuses take the RESET and clock pins from the ports.** On the Uno preset (a crystal,
  RSTDISBL unprogrammed) bits 7 and 6 of DDRB, PORTB and PINB and bit 6 of DDRC, PORTC and PINC
  read 0 whatever is written; on the ATtiny presets the RESET pin (PB5, PB3 on the x4) is not
  driven and reads 0 in PINx. A test that used one of them as an ordinary pin programs the fuse
  that frees it, as the hardware needs. A level a host sets on a pin the chip does not have is
  not seen. With AS2 set, PG3 and PG4 of a Mega (PB6 and PB7 of an ATmega328P on its internal
  oscillator) belong to the crystal of Timer/Counter2. JTD in MCUCR of the ATmega2560 needs its
  double write.
- **An INTn edge sets INTFn while EIMSK masks it**, so the stale-edge interrupt right after
  `attachInterrupt` now happens, as on the chip.
- **A write to PCICR (GIMSK on the ATtinies)** runs a pin change vector whose flag was already
  set, and turning a group off withdraws its request.
- **PUD in MCUCR** disables every pull-up, and **a pin disabled in DIDRn reads 0**.
- **ICP1 is wired on the Uno**: an edge on PB0 (Arduino pin 8) now captures. In modes 8, 10, 12
  and 14, where ICRn is TOP, the capture input is ignored.
- **FOCnx with COMnx = 0** no longer takes the pin from the port.
- **A pin that several functions drive shows their combination**, as its override table says,
  where it showed whichever wrote last: MOSI or OC2A on PB3 of the Uno, OC0B or OC1A or DO on
  PB1 of the ATtiny85, DO over OC1B on PA5 of the ATtiny24/44/84. The USI drives DO, SDA and
  SCL through the port's alternate slot, so a host that wraps `GpioPort.TimerOverridePin` no
  longer sees them there.
- **A DIDR bit no longer silences a pin whose external interrupt or USISIE is on**, as it
  already did not for an enabled pin change interrupt.
- **Extended standby clamps the inputs** like power-save, and the clamp is decided per pin: an
  enabled INTn keeps the pin change input of the same pin on, and the other way round.
- **An SPI master faults whenever SS is driven low from outside**, also without an edge.
- **The ATtiny85's OC1A and OC1B start low**, from the timer's own level, when COM1x connects
  them; they took the PORTB bit.
- **A pin change pin whose interrupt is off is clamped in power-down, power-save and standby**:
  an edge during the sleep sets no PCIFn, and the flag is set on waking if the pin was high as
  the sleep began or is high as it ends.
- **The TWI holds SCL low after a lost arbitration (0x38) and after a bus error (0x00)** until
  the firmware writes TWINT, as in every other state. With two chips on a bus the winner waits
  for the loser's interrupt routine.

## Registers and flags

- **TWI.** After a STOP in master mode TWINT is not set: wait for TWSTO to clear. The core no
  longer clears TWINT when it takes the vector, so an ISR that returns without writing a one to
  TWINT is entered again. The status bits of TWSR are read-only, so `TWSR = 0;` no longer
  clears the status. TWAR resets to 0xFE and TWDR to 0xFF, TWCR no longer starts with TWINT
  set, and `SlaveAddress` reads 0x7F after reset, not 0. A TWDR write while TWINT is low is
  ignored and sets TWWC.
- **USART.** TXCn is no longer cleared by a write to UDRn: only its interrupt vector or a one
  written to it clears it, so code that polls TXCn clears it before each transmission, as on
  the chip. UPEn reads zero unless parity checking is on, also for
  `WriteByte(value, parityError: true)`.
- **TWI.** TWSR reads 0xF8 while TWINT is clear, and TWDR holds the address byte after the
  slave is addressed (firmware that loaded TWDR before the address arrived loads it on 0xA8).
  With TWEA set it also takes the address bytes meant for other devices.
- **USART.** The receiver keeps two frames in its buffer and a third in the shift register
  before an overrun; `UsartPeripheral.WriteByte` returns true for a frame lost to an overrun,
  since the frame was taken. A UDR write with the transmitter disabled waits for TXEN instead of
  being sent. MPCM ignores frames without the address mark.
- **SPI master.** SPIF and WCOL are cleared by reading SPSR with the flag set and then
  accessing SPDR, or by the vector; a plain SPDR write no longer clears them. Clearing SPE
  during a transfer drops the byte without SPIF.
- **Watchdog.** After a watchdog reset, or any reset with WDRF set, the watchdog stays on until
  the firmware clears WDRF and then WDE; firmware that never clears WDRF resets every 16 ms.
  Setting WDE alone, with no timed sequence, starts it. `BootloaderClearsReset` models the
  Optiboot behaviour that hid this on a real Uno.
- **ADC.** If ADCL is read and a conversion completes before ADCH is read, the result is lost.
  Clearing ADEN stops a conversion in progress. On the ATmega328P, ADMUX bit 4 no longer
  selects a channel. Auto trigger sources other than free running now start conversions.
- **16-bit timers.** ICRn can only be written in the modes that use it as TOP (8, 10, 12 and
  14): select the mode first, as the datasheet says; a write made earlier is lost. A high byte
  written alone waits in the shared TEMP register until the low byte is written. A timer output
  starts from its own OCnx register (0 after a reset), not from the PORT bit, when COMnx is set.
- **Timers.** Only OCRnx is masked by a fixed TOP: ICRn keeps all 16 bits of a capture in the
  8, 9 and 10-bit modes. TIFRn bits are cleared
  by writing a one and leave the other flags alone.
- **ATtiny85 Timer1.** TOV1 is set by an overflow from 0xFF in normal mode and at OCR1C in PWM
  mode only, not by the CTC1 clear. PLOCK in PLLCSR reads 1 from 100 us after PLLE is set.
- **`SpiPeripheral.SpiMode`** returns the SPI mode number: it had 1 and 2 the wrong way round.
  A slave refuses a write to SPDR in the middle of a byte and sets WCOL.
- **EEPROM.** A reset no longer ends a write in progress: EEPE reads 1 after the reset until
  the programming time is over, and a new write has to wait for it, as firmware that polls
  EEPE does. EEAR and the EEPM bits cannot be changed during a write.
- **SBI and CBI on EIFR, PCIFR and TIFRn** act on the addressed flag only.
- **EEPROM and SPM.** An EEPROM write started during a page erase or page write programs
  nothing and leaves EEPE at zero, and on every chip but the ATmega2560 the EE READY interrupt
  waits for the page operation to end.
- **Analog comparator under PRADC.** On the megas ACME no longer selects an ADC channel while
  PRADC is set (the negative input is AIN1); on the ATtinies ACO and ACI stand still.
- **Watchdog on the ATtinies.** The reserved prescaler values 1010 to 1111 of the ATtiny85 and
  ATtiny24/44/84 select the longest valid time-out (8 s), not longer ones. With WDTON
  programmed the ATtiny85 can still set WDIE, as its datasheet allows. With WDTON unprogrammed
  the ATtiny85 and ATtiny24/44/84 take a new prescaler without the timed sequence, as their
  Table 8-1 says ("No limitations"): a write such as `WDTCR = _BV(WDIE) | _BV(WDP2) |
  _BV(WDP1)`, which left the time-out at 16 ms, now sets one second.
- **Write times on the megas.** OSCCAL now stretches or shortens the EEPROM write, the page
  erase and the page write on the ATmega328P and ATmega2560, by the typical curve of each
  datasheet, as on the ATtinies, and the system clock stays on the crystal. With the low fuse
  set to the calibrated RC oscillator (CKSEL = 0010) OSCCAL moves the megas' system clock as
  well, and the write times stay the same in CPU cycles.
- **ATtiny24/44/84 Timer1.** COM1A1:0 = 01 toggles OC1A in modes 8 and 10 as well, as its table
  says.
- **Reserved bits read as zero** on the presets, in every I/O register: a test that wrote 0xFF
  to SMCR, EIMSK or PORTC of an Uno and read it back gets the bits that exist.
- **Watchdog.** With WDIE and WDE both set, WDIE stays set after the time-out on the megas and
  the ATtiny13A until the WDT vector runs.
- **EEPROM.** EEMPE and EEPE written to EECR in one write start no write: EEMPE has to be set
  first.
- **ADC.** ADCL and ADCH are read-only: a write is ignored.
- **ADC.** A single-ended result is the nearest code, not the one below: a reading can be one
  count higher than before (1.0 V against 5 V reads 205, not 204). Entering idle or ADC noise
  reduction starts a conversion with ADATE set as well. On the ATtiny24/44/84, CBI on ADCSRA
  no longer clears a pending ADIF; SBI still does.
- **TWI.** TWSR shows a new status to the firmware one cycle after TWINT (0xF8 in the cycle
  itself).
- **ATtiny85 Timer1.** A flag written with a one still reads set for three more cycles on the
  system clock, and requests its interrupt for as long: `SEI` followed by the clear takes it.
  PCK follows OSCCAL.
- **ADC.** ADSC written with ADEN clear reads back zero and starts nothing. The temperature
  channel reads 25 °C by its datasheet until the host sets `TemperatureVoltage`: 300 on the
  ATtinies, and 292 on the ATmega328P, where it read 352. A sketch whose formula was fitted to
  one chip shows something else.

## Instructions and memory

- **SPM programs flash** on every preset (on the ATtinies once SELFPRGEN is programmed), and LPM
  right after SIGRD or BLBSET reads the signature, fuses and lock bits instead of flash. SPM is
  still a NOP on a custom board with no self-programming unit.
- **Flash that no image programmed reads 0xFF**, not 0x00, and `WithHex` erases the chip before
  it loads: a second image replaces the first unless it is loaded with `erase: false`.
- **LPM and ELPM past the end of flash wrap** to its start, as the chip does; they threw
  `IndexOutOfRangeException`.
- **The boot lock bits act** once a host programs them (they start at 0xFF): with BLB12, code in
  the boot section takes no interrupt while the vectors are in the application section, and
  the application cannot read the boot section with LPM.
- **A blocked RWW section is not fetched.** After a page erase or write of the application
  section, code there reads as 0xFFFF, and `Cpu.ProgramMemory` shows it blank, until the boot
  loader writes RWWSRE (`boot_rww_enable()`). A boot loader that forgets it no longer reaches
  the application. An EEPROM write in the middle of a page load loses the loaded page,
  except on the ATmega2560, which keeps it.
- **CPC keeps Z when its eight-bit result is zero**, as SBC does: with Z and C set,
  `CPC` of 0x00 and 0xFF left Z clear.
- **The program counter wraps at the end of flash**: a call in the last words stores the
  wrapped return address, and a two-word instruction in the last word takes its second word
  from word 0, where it threw.
- **`MUL` and its five siblings do nothing on the ATtiny presets**, as measured on the chips,
  which have no multiplier. `Cpu.HasMultiplier` turns it on for a custom board.
- **SPH has the bits of the chip**: SP9 and SP8 on the ATtiny25/45/85 and ATtiny24/44/84, none
  on the ATtiny13 (`Cpu.StackPointerBits`); the others read as zero.
- **`SPM Z+` (0x95F8) throws** `AvrUnsupportedInstructionException` on the classic core, as
  `XCH`, `LAC`, `LAS` and `LAT` do. So do `ELPM` on parts without RAMPZ and `EIJMP` and
  `EICALL` on parts without EIND.
- **The stack pointer resets to `Cpu.RamEnd`**, the last SRAM address. On the ATtiny13 and
  ATtiny24 this makes compiled programs start at all; before, they crashed on the first call.
- **`Cpu.Reset()` is a full reset** of the I/O registers and peripheral state.

## The ATtiny presets

The ATtiny13 and ATtiny24/44/84 presets mounted ports only, and the ATtiny85 preset had no ADC,
watchdog, clock prescaler or USI. They now mount the peripherals listed on the
[Peripherals](../peripherals/index.md) page. Registers that were plain memory now act:
`delay()` returns, `analogRead` completes, `wdt_enable` resets the chip and a CLKPR write
changes the clock. A test that relied on one of those writes doing nothing will see the
difference.
