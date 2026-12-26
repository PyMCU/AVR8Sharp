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
| `ATtiny13Simulation` | `Avr8Sharp.TestKit.Boards` | ATtiny13 board preset. |
| `ATtinyX4Simulation` | `Avr8Sharp.TestKit.Boards` | ATtiny24/44/84 board preset. |
| `SerialProbe` | `Avr8Sharp.TestKit.Probes` | Captures all bytes transmitted by a USART; `InjectByte` feeds the receiver; `Usart` is the peripheral. |
| `SpiDeviceStub` / `TwiDeviceStub` | `Avr8Sharp.TestKit.Probes` | Scripted SPI and I²C slaves behind the presets' `SpiBus` and `TwiBus`. |
| `Cpu` | `AVR8Sharp.Core` | The core: `Cycles`, `Reset()`, `IsSleeping`, `SleepMode`, `OnSleep`, `OscillatorStartUpCycles`, `CreateClockGate`, `ScheduleClockEvent`. |
| `GpioPort` | `AVR8Sharp.Core.Peripherals` | GPIO port: `SetPinValue`, `ReleasePin`, `GetPinState`, `AddListener`, `AddPinInputListener`, `OpenCollector`. |
| `UsartPeripheral` | `AVR8Sharp.Core.Peripherals` | USART peripheral: `OnByteTransmit`, `OnFrameTransmit`, `OnSpiTransfer`, `WriteByte`. |
| `TimerPeripheral` | `AVR8Sharp.Core.Peripherals` | Timer peripheral: `CS`, `WGM`, `TOP`, `TriggerCapture()`, `OnTimerEvent`, `CrystalFrequency`, `ClockFrequency`. |
| `AttinyTimer1Peripheral` | `AVR8Sharp.Core.Peripherals` | The ATtiny85 TC1 and its PLL. |
| `EepromPeripheral` | `AVR8Sharp.Core.Peripherals` | EEPROM peripheral; `Backend` is an `IEepromBackend` such as `EepromMemoryBackend` (`Load`, `ToArray`). |
| `AdcPeripheral` | `AVR8Sharp.Core.Peripherals` | ADC peripheral: `ChannelValues[]` in volts, `ReadChannelVolts`, `Avcc`, `Aref`. |
| `AnalogComparatorPeripheral` | `AVR8Sharp.Core.Peripherals` | Analog comparator: `Ain0Volts`, `Ain1Volts`, `Update()`, `Output`. |
| `SpiPeripheral` | `AVR8Sharp.Core.Peripherals` | SPI peripheral: `OnTransfer`, `SimulateMasterTransfer`, `OnSlaveSelect`. |
| `TwiPeripheral` | `AVR8Sharp.Core.Peripherals` | TWI (I²C) peripheral: `EventHandler` for master mode, `SimulateIncoming*` for slave mode, `CompleteArbitrationLost`, `SimulateBusError`. |
| `UsiPeripheral` | `AVR8Sharp.Core.Peripherals` | The USI of the ATtiny85 and ATtiny24/44/84. |
| `ClockPeripheral` | `AVR8Sharp.Core.Peripherals` | CLKPR: `Frequency`, `BaseFrequency`, `Ckdiv8`, `FrequencyChanged`. |
| `WatchdogPeripheral` | `AVR8Sharp.Core.Peripherals` | Watchdog and MCUSR: `BootloaderClearsReset`. |
| `PowerReductionPeripheral` | `AVR8Sharp.Core.Peripherals` | PRR: each bit stops one `ClockGate`. |
| `SelfProgrammingPeripheral` | `AVR8Sharp.Core.Peripherals` | SPM, fuses, lock bits, signature, boot section. |
| `IntelHex` | `AVR8Sharp.Core.Utils` | Intel HEX parser: `Parse`, `ParseEeprom`. |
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
