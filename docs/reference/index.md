# Reference

## Key public types

| Type | Namespace | Role |
|---|---|---|
| `AvrRunner` | `AVR8Sharp.Core.Utils` | Low-level runner: CPU, clock, `LoadHex`/`TryLoadHex`, `Run`, `RunUntil`, `Execute()`. |
| `AvrBuilder` | `AVR8Sharp.Core` | Fluent setup of an `AvrRunner` with peripherals and a decoder. |
| `AvrTestSimulation` | `Avr8Sharp.TestKit` | Fluent test harness: `RunUntilSerial`, `RunToBreak`, counters, strict mode. |
| `ArduinoUnoSimulation` | `Avr8Sharp.TestKit.Boards` | Arduino Uno (ATmega328P) board preset. |
| `ArduinoMegaSimulation` | `Avr8Sharp.TestKit.Boards` | Arduino Mega 2560 (ATmega2560) board preset. |
| `ATtiny85Simulation` | `Avr8Sharp.TestKit.Boards` | ATtiny85 board preset. |
| `ATtiny13Simulation` | `Avr8Sharp.TestKit.Boards` | ATtiny13 board preset (GPIO only). |
| `ATtinyX4Simulation` | `Avr8Sharp.TestKit.Boards` | ATtiny24/44/84 board preset (GPIO only). |
| `SerialProbe` | `Avr8Sharp.TestKit.Probes` | Captures all bytes transmitted by a USART; `InjectByte` feeds the receiver. |
| `SpiDeviceStub` / `TwiDeviceStub` | `Avr8Sharp.TestKit.Probes` | Scripted SPI and I²C slaves behind the presets' `SpiBus` and `TwiBus`. |
| `GpioPort` | `AVR8Sharp.Core.Peripherals` | GPIO port: `SetPinValue`, `ReleasePin`, `GetPinState`, listeners. |
| `UsartPeripheral` | `AVR8Sharp.Core.Peripherals` | USART peripheral: `OnByteTransmit`, `WriteByte`. |
| `TimerPeripheral` | `AVR8Sharp.Core.Peripherals` | Timer peripheral: `CS`, `WGM`, `TOP`, `TriggerCapture()`. |
| `AttinyTimer1Peripheral` | `AVR8Sharp.Core.Peripherals` | The ATtiny85 TC1. |
| `EepromPeripheral` | `AVR8Sharp.Core.Peripherals` | EEPROM peripheral over an `IEepromBackend` such as `EepromMemoryBackend`. |
| `AdcPeripheral` | `AVR8Sharp.Core.Peripherals` | ADC peripheral: `ChannelValues[]` in volts, `Avcc`, `Aref`. |
| `SpiPeripheral` | `AVR8Sharp.Core.Peripherals` | SPI peripheral: `OnTransfer`, `SimulateMasterTransfer`. |
| `TwiPeripheral` | `AVR8Sharp.Core.Peripherals` | TWI (I²C) peripheral: `EventHandler` for master mode, `SimulateIncoming*` for slave mode. |
| `LutDecoder` / `NativeLutDecoder` | `AVR8Sharp.Core.Decoders` | Instruction decoders (delegate vs. `delegate*`). |

## Instruction decoders

Three decoders are available; the default is `NativeLutDecoder`:

| Decoder | Speed | Notes |
|---|---|---|
| `NativeLutDecoder` | Fastest | 65 536-entry `delegate*` LUT (unsafe code inside the library) |
| `LutDecoder` | Fast | 65 536-entry `OpcodeAction` delegate LUT — portable |
| `SwitchDecoder` | Baseline | `switch`/`case` — simplest, easiest to read |

The decoder is selected with the `UseNativeLutDecoder` / `UseLutDecoder` /
`UseSwitchDecoder` methods of `AvrBuilder`. `AvrTestSimulation` always uses
`NativeLutDecoder`.

```csharp
var runner = AvrBuilder.Create(flashSize: 0x8000, ramSize: 2048)
    .SetSpeed(16_000_000)
    .UseLutDecoder()
    .Build();
```

## Assertions

See the [Assertions reference](assertions.md) for the full list of `.Should()` methods
available on `Cpu`, GPIO ports, `Memory`, and `SerialProbe`.

## API documentation

The full public API is documented with XML-doc comments in the source. A generated API
reference is planned; until then, browse the
[source on GitHub](https://github.com/PyMCU/avr8sharp/tree/main/src) or rely on
IntelliSense from the NuGet packages.

```{toctree}
:hidden:

assertions
```
