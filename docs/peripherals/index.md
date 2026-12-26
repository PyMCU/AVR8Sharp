# Peripherals

Avr8Sharp emulates the ATmega/ATtiny peripheral set with datasheet-accurate register
behaviour. All peripherals are optional and added through the `AvrTestSimulation` builder
API (or wired up automatically by the board presets).

## Coverage

| Peripheral | Status | Notes |
|---|---|---|
| GPIO (I/O ports) | ✅ | Pin-change and external interrupts |
| USART | ✅ | Baud config, TX/RX, interrupts |
| Timer 0/2 (8-bit) | ✅ | Normal, CTC, Fast PWM, Phase-correct PWM |
| Timer 1/3/4/5 (16-bit) | ✅ | Normal, CTC, Fast PWM, Phase-correct PWM, Input Capture |
| ATtiny85 TC1 (8-bit) | 🟡 | Normal mode; CTC and PWM modes not emulated |
| SPI | ✅ | Master and slave mode by bytes, SPSR/SPCR/SPDR; the SS pin is left to the host |
| TWI (I²C) | ✅ | Master and slave mode by bytes; no arbitration between masters |
| ADC | ✅ | 8 channels, single-conversion mode |
| EEPROM | ✅ | Read/write/erase, EE_RDY interrupt |
| USI | ✅ | Three-wire and two-wire mode |
| Watchdog | ✅ | Prescaler, reset, interrupt mode |

For the mapping between Arduino pin numbers and simulator port/pin properties, see
[Board pin maps](board-maps.md).

```{note}
Per-peripheral reference pages are being filled in. For now, the API surface is documented
via XML-doc comments in the source; see [Reference](../reference/index.md).
```

```{toctree}
:hidden:

board-maps
```

## GPIO

All I/O ports expose `GpioPort`, which mirrors the hardware PIN/DDR/PORT triple:

```csharp
// Drive PB5 high from the test host
uno.PortB.SetPin(5, true);

// Read firmware output
bool isHigh = uno.PortB.GetPinState(5);

// Register a listener for any pin change
uno.PortB.AddListener(pin => Console.WriteLine($"PB{pin} changed"));
```

## USART

```csharp
// Capture all TX bytes in a SerialProbe (done automatically by board presets)
sim.AddUsart(UsartPeripheral.Usart0Config, out var serial);
serial.OnByte = b => Console.Write((char)b);

// Inject a byte into the RX FIFO (simulates host → firmware)
serial.Usart.WriteByte(0x41);   // send 'A'
```

## Timers

Timer peripherals fire output-compare events that toggle OC pins automatically.
You can also hook the compare match callback:

```csharp
sim.AddTimer(TimerPeripheral.Timer1Config, out var timer1);
timer1.OnOutputCompareMatch += channel => Console.WriteLine($"OC1{(char)('A' + channel)}");
```

## EEPROM

```csharp
sim.AddEeprom(EepromPeripheral.EepromConfig, out var eeprom, eepromSize: 1024);

// Pre-load EEPROM content before running firmware
eeprom.Backend.Data[0] = 0xCA;
eeprom.Backend.Data[1] = 0xFE;
```

## ADC

```csharp
sim.AddAdc(AdcPeripheral.AdcConfig, out var adc);

// Set the voltage on channel 0 (in millivolts, 0–5000)
adc.ChannelValues[0] = 2500;   // 2.5 V → mid-scale
```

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
ignored. `runner` is the `AvrRunner`.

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
`Wire.begin(address)` does. Arbitration between two masters and bus errors are not modelled.
