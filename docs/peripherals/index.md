# Peripherals

Avr8Sharp emulates the ATmega/ATtiny peripheral set with datasheet-accurate register
behaviour. All peripherals are optional and added through the `AvrTestSimulation` builder
API (or wired up automatically by the board presets).

## Coverage

| Peripheral | Status | Notes |
|---|---|---|
| GPIO (I/O ports) | ✅ | Pin-change and external interrupts; the host drives and releases input pins |
| USART | ✅ | Baud and frame format, TX/RX with a transmit buffer, interrupts; bytes only, the TX/RX pins are not driven |
| Timer 0/2 (8-bit) | ✅ | Normal, CTC, Fast PWM, Phase-correct PWM; compare outputs drive their pins |
| Timer 1/3/4/5 (16-bit) | ✅ | Normal, CTC, Fast PWM, Phase-correct PWM, Input Capture (from the ICPn pin on the Mega; through `TriggerCapture()` on the Uno) |
| ATtiny85 TC1 (8-bit) | ✅ | Normal, CTC1, PWM1A/PWM1B with OCR1C as TOP, prescalers /1 to /16384 (`AttinyTimer1Peripheral`) |
| SPI | ✅ | Master and slave mode by bytes, SPSR/SPCR/SPDR; the SS pin is left to the host |
| TWI (I²C) | ✅ | Master and slave mode by bytes; no arbitration between masters, no bus errors |
| ADC | ✅ | 8 channels on the ATmega328P, 16 on the ATmega2560; single conversion and free running, other auto-trigger sources through `Trigger()`; inputs in volts |
| EEPROM | ✅ | Read/write/erase, EE_RDY interrupt; the write time scales with the CPU frequency |
| USI | 🟡 | Three-wire and two-wire mode; registers and vectors fixed to the ATtiny85; no preset mounts it |
| Watchdog | ✅ | Prescaler, reset, interrupt mode |
| Analog comparator | ❌ | Not modelled |
| SPM (self-programming) | ❌ | Not modelled |
| PLL, USB | ❌ | Not modelled |

What each preset mounts:

| Preset | Mounted |
|---|---|
| `ArduinoUnoSimulation` | Ports B, C, D; Timer0-2; USART0; EEPROM; SPI; TWI; ADC; watchdog |
| `ArduinoMegaSimulation` | Ports A-L; Timer0-5; USART0-3; EEPROM; SPI; TWI; ADC; watchdog |
| `ATtiny85Simulation` | Port B with INT0 and pin-change interrupts; Timer0; TC1; EEPROM |
| `ATtiny13Simulation` | Port B only |
| `ATtinyX4Simulation` | Ports A and B only |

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
// Drive PD2 low from the test host, as a pressed button would
uno.PortD.SetPinValue(2, false);

// Let it float again: PIN then reads the pull-up (the PORT bit)
uno.PortD.ReleasePin(2);

// Read what the firmware drives: Low, High, Input or InputPullup
bool isHigh = uno.PortB.GetPinState(5) == PinState.High;

// Called when the firmware changes the port's output value or DDR
uno.PortB.AddListener((value, oldValue) =>
    Console.WriteLine($"PORTB 0x{oldValue:X2} -> 0x{value:X2}"));
```

A pin set with `SetPinValue` stays driven until `ReleasePin` is called, even across a CPU
reset.

## USART

Board presets attach a `SerialProbe` to every USART. It records what the firmware sends,
and `InjectByte` delivers a byte to the receiver as if it arrived on RX. The byte arrives
one frame time later. It is dropped if the firmware has not enabled the receiver or if the
previous byte is still arriving:

```csharp
sim.AddUsart(UsartPeripheral.Usart0Config, out var serial);

serial.InjectByte(0x41);   // the firmware receives 'A'
sim.RunMilliseconds(10);
Console.WriteLine(serial.Text);
```

Without the TestKit, use the peripheral itself: `OnByteTransmit` is called for each byte the
firmware sends, and `WriteByte` receives one.

```csharp
var usart = new UsartPeripheral(runner.Cpu, UsartPeripheral.Usart0Config, runner.Speed);
usart.OnByteTransmit = b => Console.Write((char)b);
usart.WriteByte(0x41);
```

## Timers

Compare outputs drive their OC pins on the GPIO port, so a test watches PWM through the
port. There is no compare-match callback. On the Uno, OC1A is PB1:

```csharp
uno.PortB.AddListener((value, oldValue) =>
{
    if (((value ^ oldValue) & 0x02) != 0)
        Console.WriteLine($"OC1A is now {(value >> 1) & 1} at cycle {uno.Cpu.Cycles}");
});
```

`TimerPeripheral` exposes the decoded configuration (`CS`, `WGM`, `TOP`) for inspection.

## EEPROM

The presets and `AddEeprom` keep the EEPROM backend to themselves, so its content can be
neither preloaded nor read from the host. To preload it, create the peripheral with your own
backend instead of calling `AddEeprom`:

```csharp
var backend = new EepromMemoryBackend(1024);
backend.WriteMemory(0, 0xCA);
backend.WriteMemory(1, 0xFE);

var eeprom = new EepromPeripheral(sim.Cpu, backend, EepromPeripheral.EepromConfig, 16_000_000);
```

The last argument is the CPU frequency in Hz, which sets the write time. `backend.ReadMemory`
reads the content back after a run.

## ADC

Channel inputs are in volts. The references default to 5 V and can be changed:

```csharp
uno.Adc.ChannelValues[0] = 2.5;   // 2.5 V on A0: 512 counts against a 5 V reference
uno.Adc.Avcc = 3.3;               // AVCC, the reference for analogReference(DEFAULT)
uno.Adc.Aref = 2.048;             // the AREF pin, for analogReference(EXTERNAL)
```

With a custom simulation, `AddAdc(AdcPeripheral.AdcConfig, out var adc)` returns the same
object.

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
`Wire.begin(address)` does. Arbitration between two masters and bus errors are not modelled.
