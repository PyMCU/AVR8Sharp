# Serial interfaces on the pins

The USART, the SPI, the TWI and the USI drive and read their pins on the GPIO port, as the
datasheet's alternate port functions describe. A test can measure a waveform on TX, clock a
slave through its pins, or wire two emulated chips to each other. The byte-level calls of the
[Peripherals](index.md) page keep working alongside, and remain the simpler way when the bits
on the wire do not matter.

## USART: TXD and RXD

**Directions.** While the transmitter is enabled (TXEN), TXD is an output driven by the USART,
whatever DDR and PORT hold; it idles high. While the receiver is enabled (RXEN), RXD is an
input, and its PORT bit still selects the pull-up. Disabling the transmitter releases TXD once
the frames in hand are out. The pins are PD0 (RXD) and PD1 (TXD) on the ATmega328P, and PE0/PE1,
PD2/PD3, PH0/PH1 and PJ0/PJ1 for USART0 to USART3 of the ATmega2560.

**Transmit.** TXD carries each frame bit by bit: start bit, data bits least significant first,
parity, stop bits, each level change on its own cycle. This happens only while something
listens to the port, with `AddListener` or `AddPinInputListener`. With no listener TXD stays at
its idle level, which costs nothing; the bytes still reach `OnByteTransmit` and the
`SerialProbe`.

**Receive.** A falling edge on RXD starts a frame. Each bit is decided by majority over samples
8, 9 and 10 of 16 (4, 5 and 6 of 8 at double speed), a start bit that does not hold is
rejected as a noise spike, parity is checked, and a low first stop bit sets FE. The frame goes
into the same receive buffer as `WriteByte` and `InjectByte`, with the same overrun and MPCM
rules.

A custom `UsartConfig` names its pins with `RxdPort`, `RxdPin`, `TxdPort` and `TxdPin`. A
configuration that names none leaves the port alone, as before.

**XCK.** `UsartConfig` also names the clock pin (`XckPort`, `XckPin`: PD4 on the ATmega328P;
PE2, PD5, PH2 and PJ2 on the ATmega2560). In synchronous mode (UMSEL = 01) the direction of XCK
selects the role, as on the chip. As an output the pin carries the baud rate generator at
fosc / (2 (UBRR + 1)) for as long as the mode is on, with the transmitter and the receiver
enabled or not, as the clock generation figure of the datasheet draws it: a frame starts on
the next leading edge, and the receiver samples RXD on every sampling edge, so a master
receives without transmitting. As an input the USART acts on an edge two CPU clocks after it
reaches the pin, the "two CPU clock period delay" of the synchronisation register and the edge
detector, which is why an external XCK has to stay below a quarter of the CPU clock; the
receiver takes the level RXD had when the edge was on the pin, a choice where the datasheet
does not say. UCPOL selects the edge data changes on and the edge it is sampled on. In master
SPI mode (UMSEL = 11) XCK is the clock, TXD is MOSI and RXD is MISO, with UCPOL, UCPHA and
UDORD; XCK runs only during a frame there and idles at the level of UCPOL, and with no
`OnSpiTransfer` handler the byte comes from RXD.

Two chips wired through XCK, in synchronous or in master SPI mode, have to be stepped in slices
shorter than half a period of XCK (UBRR + 1 cycles): the slave's answer to a clock edge reaches
the master one slice late, and a dated edge cannot go back in time.

An external XCK faster than a quarter of the CPU clock is outside what the datasheet allows
and outside the model.

### Measuring TX

```csharp
var uno = new ArduinoUnoSimulation();
uno.WithHex(File.ReadAllText("serial_hello.hex"));

ulong lastEdge = 0;
uno.PortD.AddListener((value, oldValue) =>
{
    if (((value ^ oldValue) & 0x02) == 0) return;   // PD1, TXD
    Console.WriteLine($"TXD {(value >> 1) & 1} after {uno.Cpu.EventCycle - lastEdge} cycles");
    lastEdge = uno.Cpu.EventCycle;
});
uno.RunMilliseconds(20);
```

### Two chips talking to each other

Wire TXD of each chip to RXD of the other, and step both chips in slices. A listener is told
of an edge up to an instruction after it happened (clock events are served between
instructions, and before the register access of a load or store), and a chip that runs second
would get all the edges of a slice at once, at the start of its own. So the host dates each
edge and hands it over with its date:

- `Cpu.EventCycle`, read in a listener, is the cycle from whose start the edge is on the pin:
  the cycle of the clock event that made it (a bit of the USART, a timer's compare match), or
  the cycle after the one in which an instruction wrote the register that moved the pin.
- `SetPinValue(pin, value, atCycle)` makes the pin take the value on that cycle of the
  receiving chip. The dated levels of a port are applied in the order of their cycles,
  whatever the order of the calls, so several chips can drive pins of one port, each handing
  over its own edges of the slice.

```csharp
var a = new ArduinoUnoSimulation();
var b = new ArduinoUnoSimulation();
a.WithHex(File.ReadAllText("sender.hex"));
b.WithHex(File.ReadAllText("receiver.hex"));

// An idle line is high
a.PortD.SetPinValue(0, true);
b.PortD.SetPinValue(0, true);

// TXD of each chip (PD1) drives RXD of the other (PD0): note each edge with its cycle
var fromA = new List<(ulong Cycle, bool Level)>();
var fromB = new List<(ulong Cycle, bool Level)>();
a.PortD.AddPinInputListener(1, level => fromA.Add((a.Cpu.EventCycle, level)));
b.PortD.AddPinInputListener(1, level => fromB.Add((b.Cpu.EventCycle, level)));

const ulong Slice = 500;
for (var now = Slice; now <= 1_600_000; now += Slice)
{
    a.RunCycles((long)(now - a.Cpu.Cycles));
    // B has not run this slice yet: it sees the edges of A on the cycles they happened on
    foreach (var (cycle, level) in fromA) b.PortD.SetPinValue(0, level, cycle);
    fromA.Clear();

    b.RunCycles((long)(now - b.Cpu.Cycles));
    // A is already past these: it sees them one slice late, with their spacing intact
    foreach (var (cycle, level) in fromB) a.PortD.SetPinValue(0, level, cycle + Slice);
    fromB.Clear();
}
Console.WriteLine($"A sent {a.Serial.Text}, B sent {b.Serial.Text}");
```

The slice can be much longer than a bit: 115200 baud, where a bit is 139 cycles, works in
slices of 1000. What a dated edge needs is that the receiving chip has not run past its cycle;
where it has, as from B to A here, the host adds a fixed delay. Run both chips to the same
cycle, as the loop does, not for the same number of cycles: a run ends on an instruction
boundary, and the difference would add up.

Without dates (`SetPinValue(pin, value)` in the listener itself) a level reaches the other
chip up to one slice late, and the slice has to stay well below the receiver's sample period,
the bit time divided by 16: fine at 9600 baud in slices of 16 cycles, hopeless at 115200.

As on the chip, a receiver enabled after the first start bit has gone by picks up the frame in
the middle and reads garbage, so let the receiving firmware start first.

## SPI: SCK, MOSI, MISO and SS

**Directions** follow the datasheet's table of pin overrides. In master mode MISO is an input
and MOSI, SCK and SS are set by DDR. In slave mode MOSI, SCK and SS are inputs and MISO is set
by DDR while SS is low; with SS high the slave releases MISO. The pins are SS PB2, MOSI PB3,
MISO PB4 and SCK PB5 on the ATmega328P, and SS PB0, SCK PB1, MOSI PB2 and MISO PB3 on the
ATmega2560.

**Master.** SCK idles at its CPOL level, and SCK and MOSI move for every bit as CPOL, CPHA,
DORD and the clock rate say. The received byte comes from the byte-level handler `OnTransfer`
when the host has installed one, as before; with none, it is shifted in from the MISO pin on
the sampling edges. A bit can last two CPU cycles, so the per-bit events are produced only when
they can be seen: while something listens to the port, or when MISO has to be sampled.
Otherwise there is one event per byte.

The presets install `OnTransfer` to answer from the scripted `SpiBus`, so on a preset SCK and
MOSI move for a listener but MISO is not read. Set `uno.Spi.OnTransfer = null!` to read MISO
from the pin.

**SS.** In master mode with SS configured as an input, an outside drive of SS low is a mode
fault: MSTR is cleared and SPIF set, by an edge or not: also when the outside starts driving
an SS that already reads low, or when DDRx makes an externally driven SS an input. A floating
SS that merely reads 0 does not cause one. In slave mode, SS high
resets the shift logic and drops a partial byte, and `OnSlaveSelect` reports each change of
its level.

**Slave on the pins.** With SS low, edges on SCK from outside shift MOSI in and MISO out, and
SPIF is set after eight bits, with the buffer rules of `SimulateMasterTransfer`. That call stays
the byte-level way for a host that models SS itself.

Not taken from the datasheet: the delay of the first SCK edge after the SPDR write, and MOSI
keeping its last bit while idle.

### An SPI master and slave on two chips

```csharp
var master = new ArduinoUnoSimulation();
var slave = new ArduinoUnoSimulation();
master.WithHex(File.ReadAllText("spi_master.hex"));
slave.WithHex(File.ReadAllText("spi_slave.hex"));

master.Spi.OnTransfer = null!;    // read MISO from the pin, not from the SpiBus stub
slave.PortB.SetPinValue(2, true); // SS deselected until the master drives it

// ATmega328P: SS PB2, MOSI PB3, MISO PB4, SCK PB5
master.PortB.AddListener((value, _) =>
{
    slave.PortB.SetPinValue(2, (value & 0x04) != 0);
    slave.PortB.SetPinValue(3, (value & 0x08) != 0);
    slave.PortB.SetPinValue(5, (value & 0x20) != 0);
});
slave.PortB.AddListener((value, _) => master.PortB.SetPinValue(4, (value & 0x10) != 0));

for (var i = 0; i < 100_000; i++)
{
    master.RunCycles(4);
    slave.RunCycles(4);
}
```

The slice has to be shorter than half an SCK period: 4 cycles suits fosc/16 and slower. At
fosc/2 and fosc/4 step one cycle at a time.

## TWI: SDA and SCL

With TWEN set the TWI takes SDA and SCL as open-drain pins: PC4 and PC5 on the ATmega328P, PD1
and PD0 on the ATmega2560. It pulls a line low or lets it go; PORT still switches the pull-ups,
which `Wire.begin()` turns on.

**Who has the bus.** The bus is on the pins until a host takes it over, by installing an
`EventHandler` other than `NoopTwiEventHandler` (the presets' `TwiBus` stub does) or by calling
a `SimulateIncoming` method. `BusOnPins` tells which, and a host can set it. While it is false
the slave ignores the pins and the handler answers the master.

**Master.** While `BusOnPins` is true the bus runs on the pins: a START, nine clocks a byte at
the bit rate TWBR and the prescaler give,
a repeated START and a STOP. The master lets SCL go and waits until it reads high, so a slave
that holds it low stretches the clock; it reads ACK and data from SDA; and it loses
arbitration when it sends a one and reads a zero. Both lines have to be pulled up: with SDA and
SCL low the master waits, as the chip does. With a handler attached, as the presets do with
their `TwiBus` stub, the handler answers each byte as before; the pins then show the master's
side while something watches the port.

The times that Table 29-14 (ATmega2560: Table 31-7) gives as minimums for the bus are whole
half periods of SCL, the unit of the bit rate generator, each the smallest number that meets
the minimum at every bit rate the table covers (a half period lasts 5 µs at 100 kHz and 1.25 µs
at 400 kHz, whatever the CPU clock): the set-up time for a STOP (tSU;STO) and for a repeated
START (tSU;STA) and the hold time after a START or a repeated START (tHD;STA) are one half
period, and the bus free time between a STOP and the next START (tBUF) is two, counted from
the last STOP on the bus, the master's own or another master's. The two megas differ in the
low and high periods of SCL. On the ATmega328P they are a half period each, as the frequency
formula has them: no edition of its datasheet that we found (Atmel 7810D, Atmel 42735B, Microchip
DS40002061B) has the ATmega2560's notes on the low period, and the formula and the table's 1.3 µs
minimum for the low period disagree only between 384.6 and 400 kHz, at 16 MHz at TWBR 12 alone
(1.25 µs), which is left so. On the ATmega2560 the low period is two CPU cycles shorter than half
the period and the high period two cycles longer, which is what notes 6 and 7 of its Table 31-7
give ("fCK must be greater than 6MHz for the low time requirement to be strictly met at fSCL =
100kHz", "not be strictly met for fSCL > 308kHz when fCK = 8MHz"); at TWBR 0, a period of 16
cycles, that is 6 cycles low and 10 high. The master moves SDA on the cycle SCL falls, after
it: the table's data hold time has a maximum (3.45 µs up to 100 kHz, 0.9 µs above) that a
number of CPU cycles must meet at the slowest clock each range allows, and only no delay does
(one cycle is 4 µs just above the 250 kHz the table allows, two are 1.25 µs at 1.6 MHz). The data
set-up time is then the whole low period.

**Slave.** It listens to the pins while `BusOnPins` is true: its address (TWAR, TWAMR, the
general call), the ACK from TWEA, data in both directions, a repeated START and a STOP. While
TWINT is set it holds SCL low. An address on the pins wakes the chip from every sleep mode.

Address 0 with the write bit and TWGCE set is the general call (0x70). With the read bit and
TWGCE set it is answered too, and the TWI becomes a slave transmitter with 0xA8 (0xB0 after a
lost arbitration): the Slave Transmitter section has the TWI addressed "by its own slave address
(or the general call address if enabled) followed by the data direction bit", and the Address
Match Unit compares every address with the general call address when TWGCE is set, while Table
22-5 has no row of its own for it. Under TWAMR address 0 also matches the own address like any
other address.

An enabled TWI with TWEA set takes every address byte on the bus into TWDR, its own or
another device's, while TWINT is clear; the data bytes of a transfer between other devices
do not reach TWDR, since the TWI neither sends nor receives them.

TWSR shows a new status to the CPU one cycle after TWINT rises (0xF8 in the cycle itself);
a host reading `Mmio.Data` or `TwiPeripheral.Status` sees it at once.

That hold applies in every state, the two that end a transfer included: after a lost
arbitration (0x38) or a bus error (0x00) the TWI keeps SCL low from its next low period until
the firmware writes TWINT (with TWSTO after a bus error), so the master that won waits for
the loser's interrupt routine. The hold needs no I/O clock: it also takes effect in a sleep
mode that stops it, as the hold after an address match does.

### Two chips on one bus

A line of the bus is low while any chip pulls it low. `TwiPinBus` is that wiring:

```csharp
var master = new ArduinoUnoSimulation();
var slave = new ArduinoUnoSimulation();
master.WithHex(File.ReadAllText("wire_master.hex"));
slave.WithHex(File.ReadAllText("wire_slave.hex"));   // Wire.begin(0x42)

// The presets answer by bytes with a stub, which takes the bus over: take it off both chips
master.Twi.EventHandler = new NoopTwiEventHandler(master.Twi);
slave.Twi.EventHandler = new NoopTwiEventHandler(slave.Twi);

var bus = new TwiPinBus();
bus.Attach(master.PortC, sda: 4, scl: 5);
bus.Attach(slave.PortC, sda: 4, scl: 5);

for (var now = 64L; now <= 16_000_000; now += 64)
{
    master.RunCycles(now - (long)master.Cpu.Cycles);
    slave.RunCycles(now - (long)slave.Cpu.Cycles);
}
Console.WriteLine(master.Serial.Text);
```

Each chip sees the other's edges at once, so the slice only shifts the moment a chip answers:
64 cycles is short against a bit at 100 kHz (160 cycles) and at 400 kHz (40 cycles, where the
clock stretching absorbs it).

Masters with different bit rates synchronise SCL as the datasheet describes: a master whose
SCL is pulled low by another starts its low period at once and counts its high period from
the moment the line really rises, so the clock on the bus has the shorter high period and the
longer low period. Two masters whose STARTs fall on the same cycle both go ahead, and
arbitration decides between them. The datasheet forbids arbitration between a repeated START
or a STOP and a data bit and does not say what happens; nor does the emulator. A START or a
STOP in the middle of an address byte, a data byte or an acknowledge bit is a bus error (0x00
with TWINT) for a TWI with TWEA set, and TWSTO written with TWINT recovers from it without a
STOP on the bus. The 50 ns spike
filter and the slew-rate limiter of the pins have nothing to act on here: a level lasts at
least one CPU clock, which is never shorter than 50 ns.

## USI on the ATtinies

The USI is the serial interface of the ATtiny85 and the ATtiny24/44/84, where SPI and I2C
libraries are built on it. Both presets mount it as `Usi`, and its other side is played
through the pins of the port: DI/SDA PB0, DO PB1 and USCK/SCL PB2 on the ATtiny85, PA6, PA5 and
PA4 on the ATtiny24/44/84.

- In three-wire mode DO overrides its PORT bit; PORTB and DDRB keep their values. The output
  latch follows the datasheet, so a write to USIDR reaches DO at once while the latch is open.
- In two-wire mode the USI pulls SDA low when the data register or the PORT bit is 0, and
  otherwise leaves it to the bus, which reads high unless the host drives it low. The start
  condition detector watches the pins, whoever drives them, and holds SCL low after a start
  condition (and after a counter overflow with USIWM = 11).
- The clock comes from edges on USCK, from USITC strobes, or from Timer/Counter0 compare match,
  as USICS and USICLK select.

The host plays an SPI master in mode 0 by setting DI, reading DO, and raising and lowering USCK:

```csharp
var tiny = new ATtiny85Simulation();
tiny.WithHex(File.ReadAllText("usi_spi_slave.hex"));   // three-wire mode, external clock
tiny.RunMicroseconds(10);

byte sent = 0xA5, received = 0;
for (var bit = 7; bit >= 0; bit--)
{
    tiny.PortB.SetPinValue(0, ((sent >> bit) & 1) != 0);   // DI
    received = (byte)((received << 1) | (tiny.PortB.GetPinState(1) == PinState.High ? 1 : 0));   // DO
    tiny.PortB.SetPinValue(2, true);    // USCK rising: the USI samples DI
    tiny.RunMicroseconds(5);
    tiny.PortB.SetPinValue(2, false);   // USCK falling: DO moves to the next bit
    tiny.RunMicroseconds(5);
}
```

For I2C, drive SDA and SCL low with `SetPinValue(pin, false)`. In the two-wire modes the USI
makes both pins open-drain, as `GpioPort.OpenCollector` does for a host's pins, so while they
are outputs a released line reads high, as with the bus pull-ups. A change of the wire mode
is one change of the port: no pin pulses on the way in or out of two-wire mode. While one is an input it reads only what the host
puts on it: "pull-ups on the SDA and SCL port pin are disabled in Two-wire mode", so a host
that plays the bus drives a released line high with `SetPinValue(pin, true)`, as the pull-up
resistors of a real bus do, where `ReleasePin(pin)` would leave it low.

A custom board passes a `UsiConfig` (`UsiPeripheral.Attiny85UsiConfig`,
`UsiPeripheral.AttinyX4UsiConfig`) to `AvrBuilder.AddUsi` or to the constructor, with Timer0 if
the USI may take its clock from it. The older constructor that takes a port and pin numbers
still works.

When a write to USIDR and a clock land on the same cycle the register keeps the value written
and does not shift, as the datasheet says; the clock is an edge from outside on USCK or a
Timer/Counter0 compare match. A USICLK strobe shifts in DI as it was in the cycle before the
write, so a change of DI that reaches the pin in the strobe's own cycle goes into the next
strobe. The datasheet gives the delay on SDA in front of the start detector only as 50 to
300 ns and no figure for a synchroniser on the USI's inputs: neither is modelled.
