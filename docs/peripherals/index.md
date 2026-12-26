# Peripherals

Avr8Sharp emulates the ATmega/ATtiny peripheral set with datasheet-accurate register
behaviour. All peripherals are optional. The board presets wire them up; a custom simulation
adds them through the `AvrTestSimulation` builder API, or constructs the ones it has no
`Add...` method for (the analog comparator, the USI, PRR, self-programming) on `sim.Cpu`.

## Coverage

| Peripheral | Status | Modelled | Not modelled |
|---|---|---|---|
| GPIO (I/O ports) | ✅ | Pin-change and external interrupts (an INTn edge sets INTFn while EIMSK masks it); PUD; DIDR; open-drain lines; input listeners; the host drives and releases input pins, at once or on a given cycle; the serial peripherals and the timer outputs take their pins over through the port; the input synchroniser in front of PINx and the pin change flags; the RESET, clock and CKOUT pins the fuses take from the ports; the clamp of a masked INTn pin in the deep sleep modes; the INTn edges that need the I/O clock (INT0 of the ATtinies, INT7:4 of the ATmega2560) sampled and passed through an edge detector register, so that the flag rises one clock after PINx shows the level, three cycles after a write, and a pulse shorter than a cycle is not seen, while the asynchronous ones (INT3:0 of the ATmega2560, INT1:0 of the ATmega328P) and every low level act at once | What a change of the sense control bits does by itself: the text says only that an interrupt "can occur" |
| USART | ✅ | Asynchronous, synchronous (master and slave) and master SPI mode; a two-level receive FIFO plus the shift register; MPCM; 9-bit frames; TXD, RXD and XCK on the port, bit by bit; XCK free-running in synchronous master mode and delayed two clocks in slave mode | |
| Timer 0/2 (8-bit) | ✅ | Normal, CTC, fast PWM, phase-correct PWM; compare outputs drive their pins; one free-running prescaler shared by the timers, GTCCR (PSRSYNC, PSRASY, TSM); Timer/Counter2 on a watch crystal (ASSR), with no compare while a write is in transfer and TCNT2 held after a wake-up | On the crystal, what the datasheet leaves open: the start-up time of the crystal ("might take as long as one second"), a write while its busy flag is set, a switch of AS2 ("might be corrupted") |
| Timer 1/3/4/5 (16-bit) | ✅ | As above, plus input capture from the ICPn pin (Uno and Mega) or from the analog comparator (ACIC), the noise canceller (ICNCn), and ICRn as TOP | |
| ATtiny85 TC1 (8-bit) | ✅ | Normal, CTC1, PWM1A/PWM1B with OCR1C as TOP, prescalers /1 to /16384 on a free-running prescaler; the PLL (PLLCSR, PCK at 64 or 32 MHz); the inverted outputs with dead time; the synchronisation registers between the I/O registers and the counter; the ATtiny15 compatibility mode (`AttinyTimer1Peripheral`) | |
| SPI | ✅ | Master and slave; SCK, MOSI, MISO and SS on the port; mode fault; the byte-level calls; a transfer that starts where the SPDR write lands, as measured on a chip (17 cycles from one write to the next at fosc/2) | MOSI keeping its last bit when idle is not taken from the datasheet |
| TWI (I²C) | ✅ | Master and slave, by bytes or on SDA and SCL: clock stretching, arbitration, the clock synchronisation of masters of different speeds, bus errors, the address match in every sleep mode; TWWC | |
| ADC | ✅ | The ATmega328P, ATmega2560 (with the differential channels) and ATtiny layouts; single, free running and auto-triggered conversions on the grid of the ADC clock, which starts with ADEN; the sample-and-hold moment; CKADC2 for the differential channels of the ATmega2560; the ADCL/ADCH lock; inputs in volts | |
| Analog comparator | ✅ | ACSR, the band gap input, the multiplexed negative input, the interrupt edges, ACIC | What the datasheet leaves open: the interrupt that changing ACD or ACIS "can" cause, and the output while the band gap starts up |
| EEPROM | ✅ | Read, write, erase, EE_RDY interrupt; the write time follows the CPU clock; the host loads and reads the contents | |
| USI | ✅ | Three-wire and two-wire mode on its pins, with the pull-ups off in two-wire mode; the start condition detector; clocks from USCK, USITC and Timer0 compare match; a USIDR write winning over a clock on its cycle; USICLK sampling the cycle before (ATtiny85 and ATtiny24/44/84) | What the datasheet gives no whole-cycle figure for: the delay on SDA (50 to 300 ns), a synchroniser on the inputs |
| Watchdog | ✅ | Prescaler, reset and interrupt mode, WDRF holding WDE, the timeout in 128 kHz periods; MCUSR with its four reset causes (the host raises a brown-out reset with `BrownOutReset()`) | |
| Clock prescaler (CLKPR) | ✅ | CLKPR, the CKDIV8 fuse, `FrequencyChanged` | |
| Sleep modes | ✅ | All six modes, with the clocks each one stops | |
| Power reduction (PRR) | ✅ | Each bit stops one peripheral's clock and freezes its registers: a write changes nothing, a read changes nothing | |
| Self-programming (SPM) | ✅ | SPM, SPMCSR, the boot section, BOOTRST, IVSEL, fuses, lock bits, signature, on all five chip families; the CKDIV8 and WDTON fuses act; the boot lock bits disable interrupts and refuse LPM across sections as the datasheet says; a blocked RWW section reads 0xFF to LPM and to the fetch; an EEPROM write loses a loaded page | |
| External memory (ATmega2560) | ✅ | XMCRA and XMCRB: the two sectors and their wait states, XMM, the bus keeper; a 64 KB memory or two callbacks; the bus cycle on AD7:0, A15:8, ALE, RD and WR at whole-cycle resolution; a stack in external memory; an ALE pulse with the address for every access to the internal SRAM, the stack included | |
| USB | ❌ | | Not modelled |

What each preset mounts:

| Preset | Mounted |
|---|---|
| `ArduinoUnoSimulation` | Ports B, C, D; Timer0-2; USART0; EEPROM; SPI; TWI; ADC; analog comparator; watchdog; CLKPR; PRR; self-programming |
| `ArduinoMegaSimulation` | Ports A-L; Timer0-5 with the output compare modulator on PB7; USART0-3; EEPROM; SPI; TWI; ADC; analog comparator; watchdog; CLKPR; PRR0 and PRR1; self-programming; the external memory interface |
| `ATtiny85Simulation` | Port B with INT0 and pin-change interrupts; Timer0; TC1 with its PLL; USI; EEPROM; ADC; analog comparator; watchdog; CLKPR; PRR; self-programming |
| `ATtiny13Simulation` | Port B with INT0 and pin-change interrupts; Timer0; EEPROM (64 bytes); ADC; analog comparator; watchdog; CLKPR; PRR; self-programming |
| `ATtinyX4Simulation` | Ports A and B with INT0 and pin-change interrupts; Timer0; the 16-bit Timer1 (ICP1 on PA7); USI; EEPROM; ADC; analog comparator; watchdog; CLKPR; PRR; self-programming |

For the mapping between Arduino pin numbers and simulator port/pin properties, see
[Board pin maps](board-maps.md). Sleep, clocks and the watchdog are on
[Sleep, clocks and power](power.md), the pins of the serial interfaces on
[Serial interfaces on the pins](serial-pins.md), and SPM and bootloaders on
[Self-programming and bootloaders](self-programming.md).

```{note}
The API surface is documented in XML-doc comments in the source; see
[Reference](../reference/index.md).
```

```{toctree}
:hidden:

board-maps
power
serial-pins
self-programming
```

## GPIO

All I/O ports expose `GpioPort`, which mirrors the hardware PIN/DDR/PORT triple:

```csharp
// Drive PD2 low from the test host, as a pressed button would
uno.PortD.SetPinValue(2, false);

// Let it float again: PIN then reads the pull-up (the PORT bit)
uno.PortD.ReleasePin(2);

// Read what the pin does: Low, High, Input or InputPullup
bool isHigh = uno.PortB.GetPinState(5) == PinState.High;

// Called when the output value or direction of the port changes, whether the firmware wrote
// PORT or DDR or a peripheral drives the pin (a timer output, TXD, SCK)
uno.PortB.AddListener((value, oldValue) =>
    Console.WriteLine($"PORTB 0x{oldValue:X2} -> 0x{value:X2}"));
```

A pin set with `SetPinValue` stays driven until `ReleasePin` is called, even across a CPU
reset.

**Reading a pin back.** PINx is behind a synchroniser, as on the chip: a value the firmware
writes to PORTx or DDRx is read from PINx one clock after the next instruction starts, so
`out PORTB, r16` followed at once by `in r17, PINB` reads the old level, and the datasheet's
`nop` between them the new one. `SBI`, `CBI`, `ST`, `STD` and `STS` write in their second
cycle ("The internal data SRAM access is performed in two clkCPU cycles"), and read back the
same way from there. A level from outside reads from the next cycle, and the pin
change flag rises three clocks after the pin moves. A pin that another register moves (TXEN
taking TXD, a COM bit connecting OCnx, the SPI or the TWI taking its pins) reads back the same
way, from the second cycle after the write. What a host observes is the pin itself:
`GetPinState`, the listeners and `Data[PINx]` change at once, and a listener reads the cycle
after the write in `Cpu.EventCycle`.

### Input listeners

`AddListener` reports what the port drives. `AddPinInputListener` reports what one pin reads
as an input, the level its PINx bit takes, each time that level changes, whatever the cause: the host driving
it, the pull-up, PUD, DIDR, or the chip's own output on that pin. Any number of listeners can
watch one pin, and a change allocates nothing. This is what a host uses to follow a line that
both sides can drive, such as the input of a second chip:

```csharp
uno.PortD.AddPinInputListener(2, level =>
    Console.WriteLine($"PD2 reads {(level ? 1 : 0)} at cycle {uno.Cpu.EventCycle}"));
uno.PortD.SetPinValue(2, false);   // reported: the pin now reads 0
```

A listener dates what it sees with `Cpu.EventCycle`, not with `Cpu.Cycles`: a clock event is
served up to an instruction after the cycle it happened on, and the cycle counter has moved
on by then.

`RemovePinInputListener` takes one away.

### Open-drain lines, PUD and DIDR

- `GpioPort.OpenCollector` is a mask of output pins with an open-drain driver. A high output
  releases the line, `GetPinState` reports it as an input, and PINx reads what the bus holds:
  the host's drive, or 1 when nobody pulls it low. The USI in two-wire mode drives SDA and SCL
  the same way, through a mask of its own, so a released SCL or SDA reads the master's level.
- The PUD bit in MCUCR disables every pull-up (bit 4 on the megas, bit 6 on the ATtinies).
  PINx and `GetPinState` follow it.
- A pin whose bit is set in DIDR0, DIDR1 or DIDR2 reads 0 and its edges reach nothing, unless
  another term of the pin's row in the port tables keeps its input on: its pin change
  interrupt enabled, its external interrupt enabled, or USISIE on the USI's pins. PINx then
  reads the pin, although the DIDR description says the bit reads zero: the row gives the
  pad's logic. The presets name the pins each register
  covers: PC0 to PC5, PD6 and PD7 on the ATmega328P, ports F and K and PE2, PE3 on the
  ATmega2560, PB0 to PB5 on the ATtiny85 and ATtiny13, PA0 to PA7 on the ATtiny24/44/84.

A custom port gives the PUD bit and its DIDR register in `GpioPortConfig`
(`pullUpDisable`, `digitalInputDisable`, `digitalInputDisableMask`,
`digitalInputDisableShift`).

### Pins that several functions drive

A pin that several alternate functions can drive keeps one value override per source: the
timers, the second timer of the ATtiny85, and the serial output. The port combines them as
the chip's override table says. By default that is an OR of the enabled sources: PB3 of the
ATmega328P shows MOSI or OC2A, PB1 of the ATtiny85 shows OC0B or OC1A or the USI's DO, and
PB0 shows OC0A or the inverted OC1A. Where the table gives the pin to the serial function
alone, that function wins: PA5 and PA6 of the ATtiny24/44/84 (`GpioPortConfig.AlternateWins`)
and every clock output pin. In the USI's two-wire mode, whether SDA or SCL is pulled low
depends only on the USI and the PORT bit; a timer output on the same pin gives the level it
is driven to, and a 1 releases the open-drain line.

### Pins the fuses take

The RESET pin and the clock pins belong to the port only when the fuses say so. On the
ATmega328P, PB6 and PB7 with a crystal or an external clock, and PC6 while RSTDISBL is
unprogrammed, read 0 in DDRx, PORTx and PINx whatever the firmware writes ("If PB7 is used as
a clock pin, DDB7, PORTB7 and PINB7 will all read 0"): an Uno reads back 0x3F from port B and
from port C after writing 0xFF. On the ATtinies DDRx and PORTx keep what is written, and each
taken pin follows its own row of the port's override table. The RESET pin (PB5; PB3 on the
ATtiny24/44/84) is not driven and reads 0 in PINx. The clock pins of the ATtiny25/45/85 and
the ATtiny13A lose their driver only ("When used as a clock pin, the pin can not be used as an
I/O pin"): the pull-up and the input stay, and PINx reads the pin. On the ATtiny24/44/84 a
crystal takes PB0 and PB1 whole (no driver, no pull-up, the input off, 0 in PINx), and an
external clock takes PB0's driver and pull-up and leaves its input on in every mode but
power-down. With the CKOUT fuse
programmed the clock output pin (PB0 on the ATmega328P, PE7 on the ATmega2560, PB4 on the
ATtiny85, PB2 on the ATtiny24/44/84) is an output the port does not control, through a reset
too. The clock on it has two edges in every CPU cycle, which is below the cycle the emulator
counts in: the pin reads low and reports no edge, and the frequency on it is
`ClockPeripheral.Frequency`, the system clock after CLKPR. A RESET pin, and TDI, TMS
and TCK with JTAGEN programmed, report an input with pull-up to `GetPinState` and to
listeners, as their override tables say, while PINx reads 0. On the ATtinies the pin of the
external reference loses its driver and its pull-up: PA0 on the ATtiny24/44/84 while ADMUX
selects it, PB0 on the ATtiny85 while ADMUX selects it and ADEN is set ("Voltage reference
and input channel selections will not go into effect until ADEN is set"). A host that changes a fuse
(`LowFuse`, `HighFuse`) gives the pins back or takes them at once, and a level set with
`SetPinValue` on a taken pin, or on one the chip does not have, is not seen.

Two more take-overs need no fuse. Setting AS2 in ASSR hands the oscillator pins of
Timer/Counter2 to its crystal: PB6 and PB7 on the ATmega328P (they read 0 in DDRB, PORTB and
PINB), PG4 and PG3 on the ATmega2560 (disconnected, 0 in PING); clearing AS2 or a reset gives
them back. With EXCLK set as well, the one input pin takes an external clock and the other is
not an oscillator pin: PB7 of the ATmega328P keeps what is written to its registers but has
its driver, pull-up and input off (its row has AS2 alone), PG3 of the ATmega2560 is a port pin
again, and PG4 has its driver and pull-up off and reads the clock on the pin. And with the JTAGEN fuse programmed, which
the Arduino Mega's fuses do not, PF4 to PF7 of the ATmega2560 are the JTAG pins and read 0 in
PINF until the firmware sets JTD in MCUCR, a bit that changes only when the same value is
written twice within four cycles.

## USART

Board presets attach a `SerialProbe` to every USART. It records what the firmware sends,
and `InjectByte` delivers a byte to the receiver as if it arrived on RX. The byte arrives
when its first stop bit has been sampled, as on the pins (about 0.96 of a frame for 8N1; a
second stop bit does not count, since the receiver ignores USBS). It is dropped if the
firmware has not enabled the receiver or if the previous byte is still arriving. Two unread bytes wait in the receive buffer and a third in
the shift register, as on the chip; the next one is an overrun (DOR):

```csharp
sim.AddUsart(UsartPeripheral.Usart0Config, out var serial);

serial.InjectByte(0x41);   // the firmware receives 'A'
sim.RunMilliseconds(10);
Console.WriteLine(serial.Text);
```

Without the TestKit, use the peripheral itself: `OnByteTransmit` is called for each byte the
firmware sends, and `WriteByte` receives one. `SerialProbe.Usart` gives the peripheral behind a
probe.

```csharp
var usart = new UsartPeripheral(runner.Cpu, UsartPeripheral.Usart0Config, runner.Speed);
usart.OnByteTransmit = b => Console.Write((char)b);
usart.WriteByte(0x41);
```

These byte-level calls work whether or not anything watches the pins. TXD and RXD are also
driven and read on the port; see [Serial interfaces on the pins](serial-pins.md).

The transmitter runs on txclk, the baud rate generator divided by 16, 8 or 2. A byte written
to an idle transmitter waits in the buffer, with UDRE clear, until the next tick, and its
start bit begins there; back-to-back bytes follow each other exactly one frame apart. The
datasheet does not say how that divider is phased: here it counts from the last write of
UBRRnL, and the first tick comes one period after that write, since a write loads the
counter and "a clock is generated each time the counter reaches zero". A byte that waits for
its tick still goes out if TXEN is cleared meanwhile. A synchronous master's ticks are the
leading edges of XCK. `OnByteTransmit`, `OnFrameTransmit` and the probe report a byte when
its frame starts. A frame given by the host to a synchronous slave, whose bit time is that
of an external clock, is taken at once. A write of UBRRnH alone takes effect when the count
in progress runs out: the generator keeps its ticks until then and spaces them by the new
value after; only a write of UBRRnL restarts the count.

### Nine-bit frames and master SPI mode

`OnByteTransmit` carries 8 bits. `OnFrameTransmit` is called when a frame starts, with its data
bits and, in 9-bit frames, TXB8 as bit 8, as it was when UDR was written. It is the one to use
for a multi-processor protocol (MPCM), where bit 8 marks an address:

```csharp
uno.Serial.Usart.OnFrameTransmit = frame =>
    Console.WriteLine((frame & 0x100) != 0 ? $"address 0x{frame & 0xFF:X2}" : $"data 0x{frame:X2}");
```

With UMSEL = 11 the USART is an SPI master. Each byte takes eight bit times at
fosc / (2 (UBRR + 1)), and `OnSpiTransfer` supplies the byte the slave sends back; with no
callback the byte is shifted in from RXD. `MasterSpiMode`, `SpiDataOrder` and `SpiMode` report
the configuration. XCK, TXD and RXD carry the transfer: see
[Serial interfaces on the pins](serial-pins.md).

```csharp
uno.Serial.Usart.OnSpiTransfer = sent => (byte)~sent;   // a slave that answers the complement
```

## Timers

Compare outputs drive their OC pins on the GPIO port, so a test watches PWM through the
port. On the Uno, OC1A is PB1:

```csharp
uno.PortB.AddListener((value, oldValue) =>
{
    if (((value ^ oldValue) & 0x02) != 0)
        Console.WriteLine($"OC1A is now {(value >> 1) & 1} at cycle {uno.Cpu.EventCycle}");
});
```

`TimerPeripheral` exposes the decoded configuration (`CS`, `WGM`, `TOP`) for inspection.
`OnTimerEvent` is called on the cycle of every overflow, compare match and input capture,
whether or not its flag was already set or its interrupt is enabled:

```csharp
uno.Timer1.OnTimerEvent = e =>
{
    if (e == TimerEvent.Capture) Console.WriteLine($"ICR1 captured at cycle {uno.Cpu.EventCycle}");
};
```

Each output compare channel has its own OCnx register, cleared by a reset and kept through
mode changes and while COMnx is 0: connecting an output with COMnx shows that register on the
pin, not the PORT bit, and a compare match with the output disconnected leaves it alone. The
16-bit timers reach TCNTn, ICRn and OCRnx through one TEMP register, as the chip does: write
the high byte first, read the low byte first. ICRn can only be written in the modes that use
it as TOP, so firmware selects the mode before it writes ICRn.

A write of TCNTn in a phase correct mode leaves the direction of the count as it is. Two
positions are special, both measured on an ATmega328P in mode 9: written to BOTTOM the counter
counts up, and a double-buffered OCRnx is loaded when the write lands on the point where it is
updated. Written equal to an OCRnA or ICRn that is TOP, the counter misses TOP and runs on to
MAX, as the datasheet warns. Written to a fixed TOP, an 8-bit counter counts down from there
and OCnx takes its up-counting level, as it does when the counter turns at TOP. With TOP at
zero a phase correct counter stays at BOTTOM, sets
TOVn on every timer clock and loads the buffered OCRnx, so firmware that selects mode 9 before
it writes OCR1A starts as it does on the chip.

With COMnA1:0 = 01 the megas toggle OCnA in modes 9 and 11 of the phase correct group, as
their tables say. The table of the ATtiny24/44/84 says "WGM13=1", so on that chip OC1A toggles
in modes 8, 9, 10 and 11.

In phase correct PWM the 8-bit timers keep the output symmetric around BOTTOM: when OCRnx is
changed from MAX, or the counter missed its up-counting match because it started above OCRnx,
the output takes the level of the up-counting match at TOP without a compare match, as the
datasheet's figure shows. The chapters of the 16-bit timers have no such rule.

Timer/Counter1 of the ATtiny85 passes its register writes and its TCNT1 and flags through the
synchronisation registers the datasheet draws. On the system clock a write is in the counter
from the third cycle after the `OUT`, and TCNT1 and the flags read one cycle late: `OUT TCNT1`
followed by `IN` sees the old count, three cycles between them see the written one, and an
interrupt request comes two cycles after the counter clock. On the PLL clock a write takes
effect a cycle later and reads have no whole-cycle delay. A one written to a flag takes the
same way in and out as a TCNT1 write: the flag reads back cleared from the fourth cycle after
the `OUT` on the system clock and from the second on the PLL clock, and a flag the counter
sets from the cycle the clear reaches it on stays set. Its interrupt request lasts as long as
the flag reads set ("When the I-bit in SREG, OCIE1A, and OCF1A are set (one), the
Timer/Counter1 A compare match interrupt is executed"), so `SEI` followed by a one written
to the flag still takes the interrupt.

A software write that leaves TCNT1 equal to OCR1C is no compare match: the counter is not
cleared and TOV1 is not set, and it runs on to $FF and wraps there. What decides is how the
two came to be equal: a counter that counted to OCR1C has its match, whatever is written
afterwards that leaves both as they are. OC1A, OC1B and their
inverted outputs keep their own level, low after a reset and moved only by the actions COM1x
selects: a pin handed to the timer shows that level, not the PORTB bit.

With the low fuse of the ATtiny85 at CKSEL = 0011 the chip is in ATtiny15 compatibility mode.
Timer/Counter1 then has the ATtiny15's clock select table (PCK, PCK/2, PCK/4, PCK/8, then CK
down to CK/1024) with the fast clock at sixteen times the CPU clock; PLLCSR reads PCKE and
PLLE set, which writes cannot clear, and there is no low speed mode; OCR1B and OC1B do
nothing; and neither CLKPR nor CKDIV8 changes the system clock. In PWM mode OC1A takes its
compare match level in the last fast clock of the timer clock in which the counter reaches
OCR1A, so it keeps its BOTTOM level for OCR1A + 1 timer clocks less one fast clock, as the
chapter's duty cycle equation gives; a change inside a CPU cycle shows from the end of that
cycle. Give the board `WithFrequency(1_600_000)`, the chip's frequency in this mode.

With CKSEL = 0001, the PLL as the system clock, PLLCSR reads PLLE and PLOCK set, which writes
cannot clear, and LSM cannot be set.

The synchronous timers count from one free-running prescaler that starts at CPU reset, so a
timer enabled with a prescaler of N takes its first count 1 to N cycles after the write, as
on the chip. GTCCR is modelled: PSRSYNC and PSRASY restart the prescaler, and TSM holds the
timers halted until it is cleared, also one that counts edges on Tn.

Tn and ICPn are sampled once every system clock cycle: a pulse that starts and ends between
two samples is not seen, and several changes on one cycle show the timer one level. An edge
on Tn counts if it reaches the counter, three clocks later, while the external clock is
selected.

### Timer/Counter2 on a watch crystal

With AS2 set in ASSR, Timer/Counter2 counts the 32,768 Hz crystal on TOSC1 instead of the CPU
clock, as a real-time clock does (EXCLK selects an external clock there). Writes to TCNT2,
OCR2x and TCCR2x go through the temporary registers and their busy flags in ASSR, and the timer
keeps running in power-save and ADC noise reduction, where its interrupts wake the CPU. While
a write of TCNT2 or of a channel's OCR2x is in transfer that channel does not compare, so
firmware that sleeps before the busy flag clears misses its wake-up, as the datasheet warns.
After a wake-up TCNT2 reads the value from before the sleep until the next edge of the
crystal, and sleeping again within one crystal period of the interrupt raises it again: wait
for a busy flag to clear first, which is the datasheet's procedure. The ATmega2560 has the
opposite rule: a sleep in power-save or ADC noise reduction entered less than one TOSC1 cycle
after Timer/Counter2 woke the chip, counted from the end of the oscillator's start-up, loses
the timer's interrupts until something else wakes it ("the interrupt will not occur, and the
device will fail to wake up").

The timer needs two frequencies. `CrystalFrequency` is the one on TOSC1, 32,768 Hz by default.
`ClockFrequency` is the CPU clock, which converts crystal periods into CPU cycles; a timer
period is then not a whole number of cycles (488.28 at 16 MHz), and nothing is rounded from
one period to the next. The Uno and Mega presets keep `ClockFrequency` in step with the clock
prescaler; a custom board whose CPU does not run at 16 MHz sets it.

```csharp
var uno = new ArduinoUnoSimulation();
uno.WithHex(File.ReadAllText("rtc.hex"));   // firmware that sets AS2 and counts overflows
uno.Timer2.CrystalFrequency = 32_768;       // the default; another crystal or clock goes here
uno.RunMilliseconds(10_000);
```

## EEPROM

`EepromPeripheral.Backend` holds the contents. The presets and `AddEeprom` use an
`EepromMemoryBackend`, which a host can load before a run and read after it. Erased bytes read
0xFF.

```csharp
var uno = new ArduinoUnoSimulation();
var eeprom = (EepromMemoryBackend)uno.Eeprom.Backend;

// The .eep file avr-objcopy writes for EEMEM data; bytes it does not set stay 0xFF
eeprom.Load(IntelHex.ParseEeprom(File.ReadAllText("sketch.eep"), 1024, out var info));

uno.WithHex(File.ReadAllText("sketch.hex"));
uno.RunMilliseconds(100);
byte[] after = eeprom.ToArray();   // a copy, to compare or to save for the next run
```

`ParseEeprom` reports malformed records and failed checksums in `info.Errors`; pass
`strict: false` to skip them instead. `Load` copies to the start of the EEPROM and leaves the
rest as it was. `new EepromMemoryBackend(bytes)` builds a backend from an image, for a custom
simulation that creates the peripheral itself:

```csharp
var backend = new EepromMemoryBackend(1024);
backend.WriteMemory(0, 0xCA);
backend.WriteMemory(1, 0xFE);

var eeprom = new EepromPeripheral(sim.Cpu, backend, EepromPeripheral.EepromConfig, 16_000_000);
```

The last argument is the CPU frequency in Hz, which sets the write time. When
`EepromPeripheral.Clock` is set, the write time is taken from the clock's frequency when each
write starts instead, so it follows CLKPR and OSCCAL, whose RC oscillator times the write; the presets and `AddEeprom` after `AddClock` set it.

While a write is in progress EEAR and the EEPM bits keep their values whatever is written to
them, and a reset does not cut the write short: it goes on for its programming time, and EECR
reads EEPE and its EEPM bits after the reset until it is done.

## ADC

Channel inputs are in volts. The references default to 5 V and can be changed:

```csharp
uno.Adc.ChannelValues[0] = 2.5;   // 2.5 V on A0: 512 counts against a 5 V reference
uno.Adc.Avcc = 3.3;               // AVCC, the reference for analogReference(DEFAULT)
uno.Adc.Aref = 2.048;             // the AREF pin, for analogReference(EXTERNAL)
```

With a custom simulation, `AddAdc(AdcPeripheral.AdcConfig, out var adc)` returns the same
object.

A single-ended input becomes the nearest code to V × 1024 / VREF, from 0 to 1023: the
transitions of the datasheets' ideal converter, the first at 0.5 LSB and the last 1.5 LSB
below the reference. A differential input is floored, (VPOS − VNEG) × GAIN × 512 / VREF in
bipolar mode and × 1024 in unipolar mode: the accuracy definitions are those of a
single-ended converter, and the worked table of the ATmega2560 fits no single rounding. ADCL
and ADCH are read-only.

The input is sampled at the moment the chip's sample-and-hold takes it: 1.5 ADC clocks after
the start, 13.5 on the first conversion after the ADC is enabled, 2 when auto-triggered
(see "Conversion timing" below for where a conversion starts). A host whose voltage changes
over time supplies it at that moment
through `ReadChannelVolts`, which is called with the channel number (once per side for a
differential input) and replaces `ChannelValues` while it is set. It is called from a clock
event, which is served after the instruction that was running when it fell due, so the moment
is `Cpu.EventCycle`, the cycle of the sample-and-hold; `Cpu.Cycles` may be past it by up to an
instruction, more or less according to the instructions that happen to run:

```csharp
// A 50 Hz sine around 2.5 V on A0
uno.Adc.ReadChannelVolts = channel =>
    channel == 0 ? 2.5 + 2.0 * Math.Sin(2 * Math.PI * 50 * uno.Cpu.EventCycle / 16_000_000.0) : 0.0;
```

**Auto trigger.** With ADATE set, a conversion starts on the rising edge of the interrupt flag
ADTS selects: a timer compare match or overflow, input capture, INT0, a pin change or the
analog comparator, whether or not that interrupt is enabled. Nothing has to be wired by the
host. As on the chip, a flag left set triggers nothing more until the firmware clears it.

**Differential channels.** The ATmega2560 converts its differential pairs at gain 1, 10 and
200 to a two's complement result from -512 to 511. Set the voltage of both pins in
`ChannelValues`. On the ATtinies, BIN selects bipolar or unipolar conversion and IPR swaps the
inputs.

**ATtiny configurations.** `Attiny85AdcConfig`, `AttinyX4AdcConfig` and `Attiny13AdcConfig`
place ADLAR, REFS2, MUX5 and BIN where each chip has them, with its channels, references and
trigger sources. The ATtiny presets mount them. `ChannelValues` is indexed by ADC channel, not
by pin: on the ATtiny85 and ATtiny13, ADC0 is PB5, ADC1 PB2, ADC2 PB4 and ADC3 PB3.

```csharp
tiny.Adc.ChannelValues[1] = 1.2;   // 1.2 V on PB2 (ADC1) of an ATtiny85
```

**Conversion timing.** The ADC prescaler starts when ADEN is set and counts only while the
clock of the ADC runs. A conversion started by ADSC, or by entering idle or ADC noise
reduction, begins at the next rising edge of the ADC clock, 1 to N CPU cycles after the
write for a division by N; it samples 1.5 ADC clocks later and ends 13 clocks after that edge
(13.5 and 25 for the first conversion after ADEN). An auto trigger resets the prescaler three
CPU cycles after its flag rises and samples two ADC clocks later. Free-running conversions
sample 1.5 clocks after the one before ends and take 13 clocks, except on the ATtiny24/44/84,
whose datasheet gives 2.5 and 14. The differential conversions of the ATmega2560 follow
CKADC2, half the ADC clock: one started by the firmware while CKADC2 is high takes 14 clocks
and samples at 2.5, as does every free-running one after the first. On the ATtiny85 and
ATtiny24/44/84 a change of the REFS bits makes the next conversion an extended one of 25
clocks, and on every chip a change of ADLAR rearranges the result that is already in ADCL and
ADCH. The datasheets do not say on which count the prescaler's output rises or what a change
of ADPS does to a conversion in progress: here the clock rises N/2 cycles after the reset of
the prescaler, and a running conversion keeps its timing.

## Analog comparator

`AnalogComparatorPeripheral` compares AIN0 with AIN1 and sets ACO when AIN0 is higher. Every
preset mounts it as `Comparator`. It models ACSR: ACD, ACBG (the band gap replaces AIN0), ACO,
ACI with its interrupt on toggle, falling or rising edge, and ACIE. A new result reaches ACO,
ACI and the input capture two CPU cycles after the inputs change. The synchroniser delays every
change by those two cycles, so a short one still passes, late, on its own cycle; only a change
undone on the same cycle is never seen.

With the ADC shut down by PRADC the megas' comparator cannot use the ADC multiplexer: its
negative input is AIN1 whatever ACME says (the datasheet excludes the multiplexer and names no
other input, so AIN1 is this library's choice); setting or clearing PRADC moves the negative
input, and ACO follows two cycles later. On the ATtinies the comparator "cannot be used" then:
ACO keeps its value and ACI is not set until PRADC is cleared, when it compares again at once.

The comparator does not poll. It compares again when the host sets `Ain0Volts`, `Ain1Volts` or
`BandgapVolts`, when the host calls `Update()`, and when the firmware writes ACSR, ADCSRA,
ADCSRB, ADMUX or PRR (PRR0 on the ATmega2560). Call `Update()` after changing a voltage the comparator reads from elsewhere:
an ADC channel, or the `ReadAin0Volts` and `ReadAin1Volts` callbacks.

```csharp
uno.Comparator.Ain1Volts = 2.5;   // AIN1 (PD7), the negative input
uno.Comparator.Ain0Volts = 3.0;   // AIN0 (PD6) above it: ACO is 1 two cycles later
uno.RunMicroseconds(10);
Assert.That(uno.Comparator.Output, Is.True);

// With ACME set and ADEN clear, ADMUX puts an ADC channel on the negative input
uno.Adc.ChannelValues[3] = 1.0;
uno.Comparator.Update();
```

With ACIC set the comparator output is the input capture source of Timer/Counter1, through its
noise canceller and edge select, and switching the source can cause a capture, as the
datasheet warns. The ATtiny85 and ATtiny13 have no ACIC. ACI can also start an ADC conversion
as its auto trigger.

The datasheets say only that changing ACD or ACIS "can" cause an interrupt, and they give no
output while the band gap starts up (40 µs typically): neither is modelled, because neither is
a behaviour. The ATtiny13 and ATmega2560 configurations take their bits and vectors from the
avr-libc headers; their behaviour is assumed to match the other chips.

## External memory (ATmega2560)

`ExternalMemoryPeripheral` (`ExternalMemory` on the Mega preset) is the external memory
interface. With SRE set in XMCRA, loads and stores above the internal SRAM (0x2200 and up) go
to `Memory`, a 64 KB array a host can fill beforehand, or to the `ReadExternal` and
`WriteExternal` callbacks of a host that models the device. Each byte costs one cycle more
than an internal one plus the wait states of its sector (SRL splits the range, SRW sets the
wait states), and XMM hands the top address pins back to port C.

The interface drives its pins as the timing figures of the datasheet show, at whole-cycle
resolution. With SRE set it owns AD7:0 (port A), A15:8 (port C, less the pins XMM releases),
WR, RD and ALE (PG0 to PG2), whatever DDRx says. T1 is the first cycle of the instruction. In
T2 the address is on A15:8 and AD7:0 with ALE high; from T3 ALE is low and the strobe is low,
one cycle longer per wait state, with the written data on AD7:0. Afterwards A15:8 keep the
address, RD and WR are high and AD7:0 are released; with XMBK set the bus keeper holds the
last byte on them, with or without SRE. A read takes the levels a host drives on AD7:0 at the
rising edge of RD, and `ReadExternal` or `Memory` for the pins it leaves alone, so a latch and
a memory can be modelled from the pins alone:

```csharp
const int PINA = 0x20, PINC = 0x26;
var mega = new ArduinoMegaSimulation();
var sram = new byte[0x8000];
byte latch = 0;
int Address() => (mega.Data[PINC] & 0x7f) << 8 | latch;
// ALE falling: a 74x573 latches the low address
mega.PortG.AddPinInputListener(2, high => { if (!high) latch = mega.Data[PINA]; });
// WR rising: the memory stores the byte on AD7:0
mega.PortG.AddPinInputListener(0, high => { if (high) sram[Address()] = mega.Data[PINA]; });
// RD low: the memory drives AD7:0; RD high: it releases them
mega.PortG.AddPinInputListener(1, high =>
{
    var value = sram[Address()];
    for (byte pin = 0; pin < 8; pin++)
    {
        if (high) mega.PortA.ReleasePin(pin);
        else mega.PortA.SetPinValue(pin, (value & 1 << pin) != 0);
    }
});
```

Loads and stores to the internal SRAM show the address and an ALE pulse without the strobes,
as the datasheet says an internal access does, and so does every byte that PUSH, POP, a call,
a return or an interrupt entry moves on a stack there, one byte per cycle in the last cycles
of the instruction (the datasheet does not place them; this placement is the emulator's).
Accesses to the registers and the I/O space show nothing. With nobody listening on ports A,
C and G only the final levels are set, which is all PINx can see. An `IN`, `SBIC` or `SBIS`
on PINA, PINC or PING right after an access reads the bus as it was the cycle before, by the
rule of the input synchroniser; the one after it reads the pins as the access left them,
which for a write is one cycle before the data has gone from AD7:0.

## SPI and TWI with the firmware as the slave

When the firmware is the slave, the host plays the master and moves whole bytes.

SPI: one call per byte. The slave answers with what its firmware wrote to SPDR or, if it
wrote nothing since the last byte, with the byte it received then. The host decides when the
slave is selected; it calls only while it holds SS low.

```csharp
if (spi.SimulateMasterTransfer(0x10, out var reply))   // false: SPE clear or MSTR set
    Console.WriteLine($"the slave answered 0x{reply:X2}");
```

TWI: the host sends the address, then data or acknowledge bits. After each step the slave
holds SCL low until its firmware has handled the status, so the host runs the CPU until
`IsClockStretched` is false, as a master waits for the clock. An event sent earlier is
ignored. `runner` is the `AvrRunner` and `twi` the `TwiPeripheral` (`uno.Twi` on a
preset).

```csharp
void WaitForSlave() { while (twi.IsClockStretched) runner.RunCycles(16); }

// The master writes one byte to address 0x42
if (twi.SimulateIncomingAddress(0x42, isWrite: true))
{
    WaitForSlave();
    var acknowledged = twi.SimulateIncomingData(0x01);
    WaitForSlave();
    twi.SimulateIncomingStop();   // Wire calls onReceive here
    WaitForSlave();
}

// The master reads two bytes: it acknowledges every byte but the last
if (twi.SimulateIncomingAddress(0x42, isWrite: false))
{
    for (var i = 0; i < 2; i++)
    {
        WaitForSlave();                            // the firmware loads TWDR
        var data = twi.ReadSlaveTransmitByte();
        twi.SimulateIncomingAck(i == 0);
    }
    WaitForSlave();
    twi.SimulateIncomingStop();
}
```

A repeated START is `SimulateIncomingStop`, then the address once the slave has released
the clock. An address sent to a slave that is still addressed does the first half by itself
and returns false; the host sends it again.

An address is acknowledged only while the firmware has TWEN and TWEA set, which
`Wire.begin(address)` does.

To clock the slave through its pins instead, see
[Serial interfaces on the pins](serial-pins.md): the SPI takes SCK, MOSI and SS from the
port, and the TWI listens to SDA and SCL.

## TWI arbitration and bus errors

When the firmware is the master, the host answers each bus event through the
`ITwiEventHandler` it installs in `TwiPeripheral.EventHandler` (`TwiDeviceStub` on a preset).
Two more answers let a test check the firmware's error paths. They are statuses raised on the
host's request, not an electrical model of the bus:

- `CompleteArbitrationLost()` ends the address, data byte or acknowledge bit in flight with
  status 0x38: another master won the bus.
- `CompleteArbitrationLost(address, isWrite)` is for an address in flight. If the winning
  master's address selects this device, the firmware gets 0x68, 0x78 (general call) or 0xB0
  and goes on as an addressed slave; otherwise 0x38.
- `SimulateBusError()` raises 0x00 (a START or STOP at an illegal position) at any time. The
  firmware recovers by writing TWSTO, which sends no STOP.

A handler on which another master always wins the address phase:

```csharp
public sealed class LosingBus(TwiPeripheral twi) : ITwiEventHandler
{
    public void Start(bool repeated) => twi.CompleteStart();
    public void Stop() => twi.CompleteStop();
    public void ConnectToSlave(byte address, bool write) => twi.CompleteArbitrationLost();
    public void WriteByte(byte data) => twi.CompleteWrite(true);
    public void ReadByte(bool ack) => twi.CompleteRead(0xFF);
}
```

Install it with `uno.Twi.EventHandler = new LosingBus(uno.Twi);` in place of the preset's
`TwiBus`.

